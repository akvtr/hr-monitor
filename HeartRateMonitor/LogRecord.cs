using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HeartRateMonitor
{
    // One written log entry. Everything here is already redacted, so it can be displayed or copied as it is.
    internal sealed class LogRecord
    {
        private const string ContinuationIndent = "    ";
        internal long Sequence { get; }
        internal DateTimeOffset Time { get; }
        internal LogLevel Level { get; }
        internal LogCategory Category { get; }
        internal string Message { get; }
        internal string Detail { get; }
        internal string FileText { get; }

        internal LogRecord(long sequence, DateTimeOffset time, LogEntry entry)
        {
            Sequence = sequence; Time = time; Level = entry.Level; Category = entry.Category;
            Message = ReplaceControlCharacters(LogRedaction.Apply(entry.Message));
            string[] detail = DetailLines(entry.Exception);
            Detail = string.Join(Environment.NewLine, detail);
            // The invariant culture keeps Gregorian years under Thai, Arabic and Persian regional settings.
            var text = new StringBuilder(time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
                .Append(" [").Append(Level.ToString().ToUpperInvariant()).Append("] [").Append(Category).Append("] ").Append(Message);
            foreach (string line in detail) text.Append(Environment.NewLine).Append(ContinuationIndent).Append(line);
            FileText = text.ToString();
        }
        private static string[] DetailLines(Exception exception)
        {
            if (exception == null) return new string[0];
            string detail = "HRESULT 0x" + exception.HResult.ToString("X8", CultureInfo.InvariantCulture) + "\n" + LogText.Details(exception);
            return LogRedaction.Apply(detail).Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
        }
        // Sensor names come from radio advertisements and may contain line breaks or NUL characters.
        private static string ReplaceControlCharacters(string text) => new string(text.Select(value => char.IsControl(value) ? ' ' : value).ToArray());
    }
}
