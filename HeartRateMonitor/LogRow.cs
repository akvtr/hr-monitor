using System.Globalization;
using System.Windows.Media;

namespace HeartRateMonitor
{
    // The display form of a log record in the current language. Data binding requires public properties.
    public sealed class LogRow
    {
        private static readonly Geometry DebugIcon = Icon("M8,5.5 A2.5,2.5 0 1 1 8,10.5 A2.5,2.5 0 1 1 8,5.5");
        private static readonly Geometry InfoIcon = Icon("M8,1.5 A6.5,6.5 0 1 1 8,14.5 A6.5,6.5 0 1 1 8,1.5 M8,7.5 L8,11.5 M8,4.5 L8,5");
        private static readonly Geometry WarningIcon = Icon("M8,1.5 L15,14 1,14 Z M8,6 L8,10 M8,11.8 L8,12.2");
        private static readonly Geometry ErrorIcon = Icon("M8,1.5 A6.5,6.5 0 1 1 8,14.5 A6.5,6.5 0 1 1 8,1.5 M5.5,5.5 L10.5,10.5 M10.5,5.5 L5.5,10.5");
        private static readonly Geometry AppIcon = Icon("M1.5,3 L14.5,3 14.5,13 1.5,13 Z M1.5,6 L14.5,6");
        private static readonly Geometry ConnectionIcon = Icon("M4,5 L12,11 8,14.5 8,1.5 12,5 4,11");
        private static readonly Geometry RecordingIcon = Icon("M2,4 A6,2.5 0 1 1 14,4 A6,2.5 0 1 1 2,4 M2,4 L2,12 A6,2.5 0 0 0 14,12 L14,4");
        private static readonly Geometry OscIcon = Icon("M1.5,7.5 L14.5,1.5 9,14.5 7,9 Z M7,9 L14.5,1.5");
        private static readonly Geometry SleepIcon = Icon("M10,1 A7,7 0 1 0 14,11 A6,6 0 0 1 10,1");
        private static readonly Geometry HistoryIcon = Icon("M2,2 L2,14 15,14 M5,10 L8,6 11,8 15,3");
        private static readonly Geometry SettingsIcon = Icon("M2,4 L14,4 M2,12 L14,12 M6,1 L6,7 M10,9 L10,15");

        internal LogRecord Record { get; }
        public LogLevel Level => Record.Level;
        public string Message => Record.Message.Text;
        public string Query { get; }
        public string LevelName { get; }
        public string CategoryName { get; }
        public Geometry LevelIcon => IconOf(Level);
        public Geometry CategoryIcon => IconOf(Record.Category);
        public string Time => Record.Time.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        public string AccessibleText => LevelName + " · " + Time + " · " + CategoryName + " · " + Message;

        internal LogRow(LogRecord record, string query)
        {
            Record = record; Query = query; LevelName = NameOf(record.Level); CategoryName = NameOf(record.Category);
        }
        internal static string NameOf(LogLevel level)
        {
            switch (level) {
                case LogLevel.Error: return Words.T("エラー", "Error");
                case LogLevel.Warning: return Words.T("警告", "Warning");
                case LogLevel.Info: return Words.T("情報", "Info");
                default: return Words.T("デバッグ", "Debug");
            }
        }
        internal static string NameOf(LogCategory category)
        {
            switch (category) {
                case LogCategory.Connection: return Words.T("接続", "Connection");
                case LogCategory.Recording: return Words.T("記録・保存", "Recording");
                case LogCategory.Osc: return Words.T("OSC送信", "OSC");
                case LogCategory.Sleep: return "OyasumiVR";
                case LogCategory.History: return Words.T("履歴・CSV", "History & CSV");
                case LogCategory.Settings: return Words.T("設定", "Settings");
                default: return Words.T("アプリ", "App");
            }
        }
        private static Geometry IconOf(LogLevel level)
        {
            switch (level) {
                case LogLevel.Error: return ErrorIcon;
                case LogLevel.Warning: return WarningIcon;
                case LogLevel.Info: return InfoIcon;
                default: return DebugIcon;
            }
        }
        private static Geometry IconOf(LogCategory category)
        {
            switch (category) {
                case LogCategory.Connection: return ConnectionIcon;
                case LogCategory.Recording: return RecordingIcon;
                case LogCategory.Osc: return OscIcon;
                case LogCategory.Sleep: return SleepIcon;
                case LogCategory.History: return HistoryIcon;
                case LogCategory.Settings: return SettingsIcon;
                default: return AppIcon;
            }
        }
        private static Geometry Icon(string data) { var icon = Geometry.Parse(data); icon.Freeze(); return icon; }
    }
}
