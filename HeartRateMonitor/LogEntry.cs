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
        public string Message { get; }
        public Exception Exception { get; }
        public LogEntry(LogLevel level, LogCategory category, string message, Exception exception = null)
        {
            Level = level; Category = category; Message = message ?? ""; Exception = exception;
        }
    }
}
