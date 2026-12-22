using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using HeartRateMonitor;
using Microsoft.Win32;

internal static partial class Tests
{
    private const int SleepTab = 2;

    private static void TestTimeZoneChange(string folder)
    {
        RunOnSta(() => {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            string directory = Path.Combine(folder, "time-zone-change");
            new Settings { AutoConnect = false, CloseToTray = false, OscEnabled = false }.Save(Path.Combine(directory, "settings.json"));
            // The previous zone is 13 hours away, so it places this midday reading on another day.
            var actualTime = new DateTime(2024, 5, 15, 12, 0, 0);
            using (var store = new Store(Path.Combine(directory, "heartrate.db")))
                store.Add(new Reading { UnixMs = new DateTimeOffset(actualTime).ToUnixTimeMilliseconds(), Bpm = 70, Session = "ISOLATED TIME ZONE TEST" });
            var actualOffset = TimeZoneInfo.Local.GetUtcOffset(actualTime);
            var previousZone = TimeZoneInfo.CreateCustomTimeZone("Previous", actualOffset + TimeSpan.FromHours(actualOffset > TimeSpan.Zero ? -13 : 13), "Previous", "Previous");
            MainWindow window = null;
            try {
                CacheLocalTimeZone(previousZone);
                window = new MainWindow(directory);
                Func<string, object> field = name => typeof(MainWindow).GetField(name, members).GetValue(window);
                Func<string, object, Task> refresh = (name, argument) => (Task)typeof(MainWindow).GetMethod(name, members).Invoke(window, new[] { argument });
                WaitForDispatcherTask(refresh("RefreshHistory", false));
                WaitForDispatcherTask(refresh("RefreshActivity", true));
                var calendar = (ActivityCalendar)field("activityCalendar");
                var range = (TimeWindow)field("historyWindow");
                string previousLabel = ((TextBlock)field("historyRange")).Text;
                Check(RecordedDay(calendar).HasValue && RecordedDay(calendar) != actualTime.Date, "time zone regression starts with the calendar in the previous zone");
                ((TabControl)field("tabs")).SelectedIndex = SleepTab;
                WaitForDispatcherTask(PollAsync(() => !(bool)field("sleepManagementLoading")));
                var rhythm = (SleepRhythmChart)field("sleepRhythm");
                Check(rhythm.Zone.Id == previousZone.Id, "time zone regression starts with sleep days in the previous zone");

                RaiseSystemTimeChanged();
                Check(TimeZoneInfo.Local.Id != previousZone.Id, "a system time change discards the cached time zone");
                WaitForDispatcherTask(PollAsync(() => RecordedDay(calendar) == actualTime.Date && rhythm.Zone.Id == TimeZoneInfo.Local.Id));
                Check(true, "a time zone change regroups the calendar and sleep days without a restart");
                Check(ReferenceEquals(field("historyWindow"), range), "a time zone change keeps the displayed history range");
                var start = DateTimeOffset.FromUnixTimeMilliseconds(range.From).LocalDateTime;
                Check(((TextBlock)field("historyRange")).Text != previousLabel && ((TextBox)field("historyDateInput")).Text == DisplayFormat.DateInput(start),
                    "a time zone change rewrites the history times and date input");

                var dateInput = (TextBox)field("historyDateInput");
                dateInput.Text = "2020/02/29";
                RaiseSystemTimeChanged();
                WaitForDispatcherTask(window.Dispatcher.InvokeAsync(() => { }).Task);
                Check(dateInput.Text == "2020/02/29", "a clock correction in the same time zone keeps a date being entered");

                window.EndSession();
                CacheLocalTimeZone(previousZone);
                RaiseSystemTimeChanged();
                Check(TimeZoneInfo.Local.Id == previousZone.Id, "shutdown stops listening for system time changes");
            } finally {
                TimeZoneInfo.ClearCachedData();
                if (window != null) { window.EndSession(); window.Close(); }
            }
        }, "Time zone change verification failed");
    }

    private static void TestTimeZoneChangeDuringExport(string folder)
    {
        // Enough rows to pass the writer's buffer, so the zone changes while rows remain.
        const int rows = 200;
        var zone = TimeZoneInfo.CreateCustomTimeZone("Export start", TimeSpan.FromHours(3), "Export start", "Export start");
        var changed = TimeZoneInfo.CreateCustomTimeZone("Export change", TimeSpan.FromHours(-3), "Export change", "Export change");
        using (var store = new Store(Path.Combine(folder, "time-zone-export.db")))
        using (var stream = new ZoneChangingStream(changed)) {
            for (int i = 0; i < rows; i++) store.Add(new Reading { UnixMs = i, Bpm = 70 });
            try {
                CacheLocalTimeZone(zone);
                typeof(Store).GetMethod("WriteCsv", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(store, new object[] { stream, 0L, (long)rows });
                Check(TimeZoneInfo.Local.Id == changed.Id, "export regression changes the time zone while rows are written");
            } finally { TimeZoneInfo.ClearCachedData(); }
            var lines = Encoding.UTF8.GetString(stream.ToArray()).Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            Check(lines.Count == rows && lines.All(line => line.Contains(",\"1970-01-01 03:00:00.")), "a CSV export keeps one time zone when Windows changes it part way through");
        }
    }

    private sealed class ZoneChangingStream : MemoryStream
    {
        private readonly TimeZoneInfo zone;
        internal ZoneChangingStream(TimeZoneInfo zone) { this.zone = zone; }
        public override void Write(byte[] buffer, int offset, int count) { CacheLocalTimeZone(zone); base.Write(buffer, offset, count); }
    }

    private static DateTime? RecordedDay(ActivityCalendar calendar) =>
        calendar.Children.OfType<Grid>().Single().Children.OfType<Button>()
            .Where(day => ((string)day.Content).Contains("•")).Select(day => (DateTime?)day.Tag).SingleOrDefault();

    // Stands in for the zone read before the change, without altering the Windows setting.
    private static void CacheLocalTimeZone(TimeZoneInfo zone)
    {
        TimeZoneInfo.ClearCachedData();
        var cache = typeof(TimeZoneInfo).GetField("s_cachedData", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        cache.GetType().GetField("m_localTimeZone", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cache, zone);
    }

    private static void RaiseSystemTimeChanged()
    {
        const BindingFlags members = BindingFlags.Static | BindingFlags.NonPublic;
        object key = typeof(SystemEvents).GetField("OnTimeChangedEvent", members).GetValue(null);
        typeof(SystemEvents).GetMethod("RaiseEvent", members, null, new[] { typeof(object), typeof(object[]) }, null)
            .Invoke(null, new[] { key, new object[] { null, EventArgs.Empty } });
    }

    private static async Task PollAsync(Func<bool> condition) { while (!condition()) await Task.Delay(10); }
}
