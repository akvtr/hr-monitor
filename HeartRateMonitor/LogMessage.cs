namespace HeartRateMonitor
{
    // A log text in both languages. The file always uses English; the log page follows the display language,
    // including for entries written before the language was changed.
    public sealed class LogMessage
    {
        public string Japanese { get; }
        public string English { get; }
        internal string Text => Words.T(Japanese, English);

        internal LogMessage(string japanese, string english) { Japanese = japanese ?? ""; English = english ?? ""; }
        // Names, codes and numbers are the same in both languages.
        public static implicit operator LogMessage(string text) => new LogMessage(text, text);
        public static LogMessage operator +(LogMessage left, LogMessage right) => new LogMessage(left?.Japanese + right?.Japanese, left?.English + right?.English);
    }
}
