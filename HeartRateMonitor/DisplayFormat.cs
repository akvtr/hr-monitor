using System.Globalization;

namespace HeartRateMonitor
{
    // One way to write dates and spans on screen. Logs and CSV keep their own ISO formats for tools.
    internal static class DisplayFormat
    {
        public const string Date = "yyyy/MM/dd";
        public const string DateTime = "yyyy/MM/dd HH:mm:ss";
        public const string Time = "HH:mm:ss";
        public const string RangeSeparator = " – ";
        private static readonly string[] DateInputs = { Date, "yyyy-MM-dd" };
        // Typed dates are Gregorian whatever calendar the OS uses.
        public static bool TryParseDate(string text, out System.DateTime date) =>
            System.DateTime.TryParseExact(text.Trim(), DateInputs, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        public static string DateInput(System.DateTime date) => date.ToString(Date, CultureInfo.InvariantCulture);
        // Sensors report whole beats per minute, so an average with a decimal suggests precision the reading does not have.
        public static string HeartRate(double bpm) => bpm.ToString("0", CultureInfo.CurrentCulture);
    }
}
