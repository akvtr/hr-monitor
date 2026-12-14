using System;

namespace HeartRateMonitor
{
    public enum LogLevel { Debug, Info, Warning, Error }
    public enum LogCategory { App, Connection, Recording, Osc, Sleep, History, Settings }
    // Severity and category are chosen where the event happens, so readers never infer them from message text.
    public sealed class LogEntry
    {
        public LogLevel Level { get; }
        public LogCategory Category { get; }
        public LogMessage Text { get; }
        public string Message => Text.English;
        public Exception Exception { get; }
        public LogEntry(LogLevel level, LogCategory category, LogMessage message, Exception exception = null)
        {
            Level = level; Category = category; Text = message ?? ""; Exception = exception;
        }
    }
}
