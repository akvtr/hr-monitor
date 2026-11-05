using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestDatesBeyondOsCalendarRange(string folder)
    {
        RunOnSta(() => {
            var original = Thread.CurrentThread.CurrentCulture;
            // ar-SA defaults to UmAlQuraCalendar, which cannot represent dates after 2077.
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            MainWindow window = null;
            try {
                string directory = Path.Combine(folder, "umalqura-dates");
                new Settings { Language = "en", AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }
                    .Save(Path.Combine(directory, "settings.json"));
                window = new MainWindow(directory);
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                Func<string, object> field = name => typeof(MainWindow).GetField(name, members).GetValue(window);
                Func<string, MethodInfo> method = name => typeof(MainWindow).GetMethod(name, members);

                ((TextBox)field("historyDateInput")).Text = "2100/01/01";
                ((TextBox)field("historyTimeInput")).Text = "23:55";
                method("JumpHistory").Invoke(window, null);
                Check(((TextBlock)field("historyBounds")).Text == "2100/01/01  →  2100/01/02",
                    "history date jump beyond the OS calendar range shows Gregorian bounds instead of throwing");
                WaitForDispatcherTask((Task)method("LoadHistory").Invoke(window, null));
                var chart = (HeartChart)field("historyChart");
                chart.Measure(new Size(800, 300)); chart.Arrange(new Rect(0, 0, 800, 300));
                new RenderTargetBitmap(800, 300, 96, 96, PixelFormats.Pbgra32).Render(chart);
                Check(true, "history chart renders a midnight label beyond the OS calendar range");

                var choice = (ComboBox)field("sleepRangeChoice");
                choice.SelectedIndex = 2;
                ((TextBox)field("sleepFromDate")).Text = "2100/01/01";
                ((TextBox)field("sleepToDate")).Text = "2100/01/07";
                WaitForDispatcherTask((Task)method("ApplySleepRange").Invoke(window, null));
                Check(((TextBlock)field("sleepRhythmRange")).Text == "01/01 – 01/07",
                    "sleep range beyond the OS calendar range shows Gregorian dates instead of throwing");
            } finally {
                Thread.CurrentThread.CurrentCulture = original;
                if (window != null) { window.EndSession(); window.Close(); }
            }
        }, "OS calendar range verification failed");
    }
}
