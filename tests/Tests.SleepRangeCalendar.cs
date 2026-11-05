using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestSleepRangeUsesGregorianInput(string folder)
    {
        var japaneseEra = (CultureInfo)CultureInfo.GetCultureInfo("ja-JP").Clone();
        japaneseEra.DateTimeFormat.Calendar = new JapaneseCalendar();
        var cultures = new[] { japaneseEra, CultureInfo.GetCultureInfo("th-TH") };
        RunOnSta(() => {
            var original = Thread.CurrentThread.CurrentCulture;
            try {
                foreach (var culture in cultures) {
                    Thread.CurrentThread.CurrentCulture = culture;
                    string directory = Path.Combine(folder, "sleep-range-calendar-" + culture.Name);
                    new Settings { Language = "en", AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }
                        .Save(Path.Combine(directory, "settings.json"));
                    var window = new MainWindow(directory);
                    try {
                        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                        Func<string, object> field = name => typeof(MainWindow).GetField(name, members).GetValue(window);
                        var apply = typeof(MainWindow).GetMethod("ApplySleepRange", members);
                        var today = DateTime.Now.Date;
                        string calendar = culture.DateTimeFormat.Calendar.GetType().Name;
                        Check(((TextBox)field("sleepFromDate")).Text == today.AddDays(-6).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                            "sleep range input shows a Gregorian first day; calendar=" + calendar);
                        WaitForDispatcherTask((Task)apply.Invoke(window, null));
                        Check((DateTime?)field("sleepCustomFrom") == today.AddDays(-6) && (DateTime?)field("sleepCustomTo") == today,
                            "the prefilled sleep range applies as the intended Gregorian days; calendar=" + calendar);

                        typeof(MainWindow).GetMethod("BuildUi", members).Invoke(window, null);
                        Check(((TextBox)field("sleepToDate")).Text == today.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                            "a rebuilt sleep page keeps the applied range in Gregorian input; calendar=" + calendar);
                        WaitForDispatcherTask((Task)typeof(MainWindow).GetMethod("ApplySleepRange", members).Invoke(window, null));
                        Check((DateTime?)field("sleepCustomFrom") == today.AddDays(-6) && (DateTime?)field("sleepCustomTo") == today,
                            "reapplying after a rebuild keeps the same sleep range; calendar=" + calendar);
                    } finally { window.EndSession(); window.Close(); }
                }
            } finally { Thread.CurrentThread.CurrentCulture = original; }
        }, "Sleep range calendar verification failed");
    }
}
