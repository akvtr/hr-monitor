using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestLiveStatsIgnoreFutureSamples(string folder)
    {
        RunOnSta(() => {
            string directory = System.IO.Path.Combine(folder, "live-future-samples");
            new Settings { Language = "en", AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }
                .Save(System.IO.Path.Combine(directory, "settings.json"));
            var window = new MainWindow(directory);
            try {
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var cache = (System.Collections.Generic.List<ChartPoint>)typeof(MainWindow).GetField("livePoints", fields).GetValue(window);
                cache.Add(new ChartPoint { UnixMs = now - 1000, Bpm = 60, Min = 60, Max = 60 });
                cache.Add(new ChartPoint { UnixMs = now + 300000, Bpm = 200, Min = 200, Max = 200 });
                typeof(MainWindow).GetMethod("Tick", fields).Invoke(window, null);
                var chart = (HeartChart)typeof(MainWindow).GetField("liveChart", fields).GetValue(window);
                Func<string, string> figure = name => ((System.Windows.Controls.TextBlock)typeof(MainWindow).GetField(name, fields).GetValue(window)).Text;
                Check(chart.Points.Count == 1 && chart.Points[0].Bpm == 60 && chart.Average == 60, "live chart excludes a sample left in the future by a clock change");
                Check(figure("liveMin") == "60" && figure("liveAverage") == "60" && figure("liveMax") == "60", "live statistics match the samples inside the chart window");
                Check(cache.Count == 2, "a future sample stays cached so it appears once the clock catches up");
            } finally { window.EndSession(); window.Close(); }
        }, "Live future-sample verification failed");
    }

    private static void TestChartDragReturnsToOrigin()
    {
        RunOnSta(() => {
            var chart = new HeartChart { From = 1700000000000, To = 1700000600000, RangeSelectionEnabled = true };
            try {
                chart.Measure(new Size(800, 300)); chart.Arrange(new Rect(0, 0, 800, 300));
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(HeartChart).GetField("dragView", members).SetValue(chart, new TimeWindow(chart.From, chart.To));
                typeof(HeartChart).GetField("dragOrigin", members).SetValue(chart, new Point(200, 60));
                typeof(HeartChart).GetField("selecting", members).SetValue(chart, true);
                var update = typeof(HeartChart).GetMethod("UpdateSelection", members);
                update.Invoke(chart, new object[] { new Point(300, 60) });
                var first = chart.SelectedRange;
                Check(first != null && first.To > first.From, "chart drag creates a nonempty interval after crossing the drag threshold");
                chart.SetSelectionSummary(new HistorySummary { Count = 1, Min = 70, Average = 70, Max = 70 });
                int revision = chart.SelectionRevision;
                update.Invoke(chart, new object[] { new Point(200, 60) });
                Check(chart.SelectedRange == null && chart.SelectedSummary == null && chart.SelectionRevision > revision,
                    "returning a chart drag to its origin clears the old interval and invalidates its analysis");
                var debounce = (DispatcherTimer)typeof(HeartChart).GetField("analysisDebounce", members).GetValue(chart);
                Check(!debounce.IsEnabled && (bool)typeof(HeartChart).GetField("selecting", members).GetValue(chart),
                    "zero-width chart selection stops analysis without ending the drag gesture");
                Check(AutomationProperties.GetHelpText(chart).Contains(Words.T("Ctrl＋ホイール", "Ctrl+wheel")),
                    "cleared chart selection restores accessible interaction instructions instead of stale statistics");
                chart.SetSelectionSummary(new HistorySummary { Count = 1, Average = 99 });
                Check(chart.SelectedSummary == null, "analysis completing after the interval disappears cannot restore stale statistics");
                update.Invoke(chart, new object[] { new Point(100, 60) });
                Check(chart.SelectedRange != null && chart.SelectedRange.To == first.From && chart.SelectedRange.From < first.From && debounce.IsEnabled,
                    "the same chart gesture can continue across the origin into a reverse interval");
                chart.ClearSelection();
                Check(chart.SelectedRange == null && !debounce.IsEnabled && !(bool)typeof(HeartChart).GetField("selecting", members).GetValue(chart),
                    "explicit chart selection clearing still ends the gesture and stops pending analysis");
            } finally { chart.ClearSelection(); }
        }, "Chart zero-width drag verification failed");
    }
}
