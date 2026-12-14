using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HeartRateMonitor
{
    // Appends every entry to a daily file. Writing never throws: a storage failure must not
    // interrupt recording, so unwritten entries stay in memory and are retried with the next one.
    internal sealed class AppLog
    {
        private const int MaximumRecentEntries = 250;
        private const int RetentionDays = 14;
        private const long DefaultMaximumFileBytes = 10L * 1024 * 1024;
        private const long DefaultMaximumTotalBytes = 50L * 1024 * 1024;
        private const string DayFormat = "yyyy-MM-dd";
        private const string ContinuationIndent = "    ";
        private static readonly Regex FileNamePattern = new Regex(@"^app-([0-9]{4}-[0-9]{2}-[0-9]{2})(?:\.([0-9]{1,6}))?\.log$", RegexOptions.CultureInvariant);
        private static readonly Encoding FileEncoding = new UTF8Encoding(true);

        private sealed class LogFile
        {
            internal FileInfo Info;
            internal DateTime Day;
            internal int Part;
        }

        private readonly object gate = new object();
        private readonly Queue<string> recent = new Queue<string>();
        private readonly Queue<string> unwritten = new Queue<string>();
        private readonly Func<DateTimeOffset> clock;
        private readonly long maximumFileBytes, maximumTotalBytes;
        private DateTime? currentDay;
        private int currentPart;
        internal string Folder { get; }
        internal string WriteError { get; private set; }

        internal AppLog(string dataFolder, Func<DateTimeOffset> clock = null, long maximumFileBytes = DefaultMaximumFileBytes, long maximumTotalBytes = DefaultMaximumTotalBytes)
        {
            Folder = Path.Combine(dataFolder, "logs");
            this.clock = clock ?? (() => DateTimeOffset.Now);
            this.maximumFileBytes = maximumFileBytes; this.maximumTotalBytes = maximumTotalBytes;
        }
        internal void Add(LogLevel level, LogCategory category, string message, Exception exception = null) => Add(new LogEntry(level, category, message, exception));
        internal void Add(LogEntry entry)
        {
            lock (gate) {
                var now = clock();
                Remember(Format(now, entry));
                try {
                    SelectFile(now);
                    byte[] content = EncodeUnwritten();
                    using (var stream = new FileStream(FilePath(now.Date, currentPart), FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete)) {
                        if (stream.Length == 0) {
                            byte[] preamble = FileEncoding.GetPreamble();
                            stream.Write(preamble, 0, preamble.Length);
                        }
                        stream.Write(content, 0, content.Length);
                    }
                    unwritten.Clear();
                    WriteError = null;
                }
                catch (Exception ex) { WriteError = LogRedaction.Apply(ex.Message); }
            }
        }
        internal string Snapshot()
        {
            lock (gate) return string.Join(Environment.NewLine, recent) + (WriteError == null ? "" :
                Environment.NewLine + Words.T("ログファイル保存失敗: ", "Could not save log file: ") + WriteError);
        }
        private static string Format(DateTimeOffset time, LogEntry entry)
        {
            // The invariant culture keeps Gregorian years under Thai, Arabic and Persian regional settings.
            var text = new StringBuilder(time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
                .Append(" [").Append(entry.Level.ToString().ToUpperInvariant()).Append("] [").Append(entry.Category).Append("] ")
                .Append(ReplaceControlCharacters(LogRedaction.Apply(entry.Message)));
            if (entry.Exception != null) {
                string detail = "HRESULT 0x" + entry.Exception.HResult.ToString("X8", CultureInfo.InvariantCulture) + "\n" + entry.Exception;
                foreach (string line in LogRedaction.Apply(detail).Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries))
                    text.Append(Environment.NewLine).Append(ContinuationIndent).Append(line);
            }
            return text.ToString();
        }
        // Sensor names come from radio advertisements and may contain line breaks or NUL characters.
        private static string ReplaceControlCharacters(string text) => new string(text.Select(value => char.IsControl(value) ? ' ' : value).ToArray());
        private void Remember(string text)
        {
            foreach (var entries in new[] { recent, unwritten }) {
                entries.Enqueue(text);
                while (entries.Count > MaximumRecentEntries) entries.Dequeue();
            }
        }
        private byte[] EncodeUnwritten() => FileEncoding.GetBytes(string.Concat(unwritten.Select(text => text + Environment.NewLine)));
        private string FilePath(DateTime day, int part) => Path.Combine(Folder,
            "app-" + day.ToString(DayFormat, CultureInfo.InvariantCulture) + (part == 0 ? "" : "." + part.ToString(CultureInfo.InvariantCulture)) + ".log");
        private void SelectFile(DateTimeOffset now)
        {
            Directory.CreateDirectory(Folder);
            if (currentDay != now.Date) {
                // Continue today's newest file after a restart.
                currentPart = ExistingFiles().Where(file => file.Day == now.Date).Select(file => file.Part).DefaultIfEmpty(0).Max();
                currentDay = now.Date;
                RemoveOldFiles(now);
            }
            var current = new FileInfo(FilePath(now.Date, currentPart));
            if (!current.Exists || current.Length == 0 || current.Length + EncodeUnwritten().Length <= maximumFileBytes) return;
            currentPart++;
            RemoveOldFiles(now);
        }
        private List<LogFile> ExistingFiles()
        {
            var files = new List<LogFile>();
            foreach (var info in new DirectoryInfo(Folder).GetFiles("app-*.log")) {
                var match = FileNamePattern.Match(info.Name);
                DateTime day;
                // Only files this class created may be deleted later.
                if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) continue;
                files.Add(new LogFile { Info = info, Day = day, Part = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 0 });
            }
            return files;
        }
        private void RemoveOldFiles(DateTimeOffset now)
        {
            var oldestKept = now.Date.AddDays(1 - RetentionDays);
            // Reserve room for the current file to reach its own limit.
            long available = maximumTotalBytes - maximumFileBytes;
            foreach (var file in ExistingFiles().Where(file => file.Day != now.Date || file.Part != currentPart).OrderByDescending(file => file.Day).ThenByDescending(file => file.Part)) {
                available -= file.Info.Length;
                if (file.Day >= oldestKept && available >= 0) continue;
                try { file.Info.Delete(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                    Remember(Format(now, new LogEntry(LogLevel.Warning, LogCategory.App, Words.T("古いログを削除できません: ", "Could not delete an old log: ") + file.Info.Name, ex)));
                }
            }
        }
    }
}
