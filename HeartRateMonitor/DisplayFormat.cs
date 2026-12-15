namespace HeartRateMonitor
{
    // One way to write dates and spans on screen. Logs and CSV keep their own ISO formats for tools.
    internal static class DisplayFormat
    {
        public const string Date = "yyyy/MM/dd";
        public const string DateTime = "yyyy/MM/dd HH:mm:ss";
        public const string RangeSeparator = " – ";
        // Sensors report whole beats per minute, so an average with a decimal suggests precision the reading does not have.
        public static string HeartRate(double bpm) => bpm.ToString("0", System.Globalization.CultureInfo.CurrentCulture);
    }
}
