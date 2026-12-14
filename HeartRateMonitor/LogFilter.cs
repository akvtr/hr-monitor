using System;

namespace HeartRateMonitor
{
    internal sealed class LogFilter
    {
        internal LogLevel MinimumLevel = LogLevel.Debug;
        internal LogCategory? Category;
        internal string Query = "";

        internal bool Matches(LogRecord record) => record.Level >= MinimumLevel && (Category == null || record.Category == Category) &&
            (Contains(record.Message) || Contains(record.Detail));
        private bool Contains(string text) => text.IndexOf(Query, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
