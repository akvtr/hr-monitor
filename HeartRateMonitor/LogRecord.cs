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
        internal LogMessage Message { get; }
        internal LogMessage Detail { get; }
        internal string FileText => Format(Message.English, Detail.English);
        internal string DisplayText => Format(Message.Text, Detail.Text);

        internal LogRecord(long sequence, DateTimeOffset time, LogEntry entry)
        {
            Sequence = sequence; Time = time; Level = entry.Level; Category = entry.Category;
            Message = new LogMessage(CleanMessage(entry.Text.Japanese), CleanMessage(entry.Text.English));
            Detail = Details(entry.Exception);
        }
        private string Format(string message, string detail)
        {
            // The invariant culture keeps Gregorian years under Thai, Arabic and Persian regional settings.
            var text = new StringBuilder(Time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
                .Append(" [").Append(Level.ToString().ToUpperInvariant()).Append("] [").Append(Category).Append("] ").Append(message);
            foreach (string line in Lines(detail)) text.Append(Environment.NewLine).Append(ContinuationIndent).Append(line);
            return text.ToString();
        }
        private static LogMessage Details(Exception exception)
        {
            if (exception == null) return "";
            var detail = "HRESULT 0x" + exception.HResult.ToString("X8", CultureInfo.InvariantCulture) + "\n" + LogText.Details(exception);
            return new LogMessage(CleanDetail(detail.Japanese), CleanDetail(detail.English));
        }
        private static string CleanDetail(string detail) => string.Join(Environment.NewLine, Lines(LogRedaction.Apply(detail)));
        private static string[] Lines(string text) => text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
        // Sensor names come from radio advertisements and may contain line breaks or NUL characters.
        private static string CleanMessage(string text) => new string(LogRedaction.Apply(text).Select(value => char.IsControl(value) ? ' ' : value).ToArray());
    }
}
