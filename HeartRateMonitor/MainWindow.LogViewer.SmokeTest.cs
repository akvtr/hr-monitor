using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private async Task VerifyLogViewer(string name)
        {
            const int fillerCount = 60;
            Action<bool, string> require = (condition, message) => { if (!condition) throw new InvalidOperationException("Log viewer: " + message); };
            Func<Task> settle = async () => { await Task.Delay(400); UpdateLayout(); };
            Func<bool> atEnd = () => logScroll != null && logScroll.VerticalOffset >= logScroll.ScrollableHeight - 0.5;

            var levels = new[] { LogLevel.Info, LogLevel.Debug, LogLevel.Info, LogLevel.Warning, LogLevel.Error };
            var categories = (LogCategory[])Enum.GetValues(typeof(LogCategory));
            for (int i = 0; i < fillerCount; i++)
                appLog.Add(levels[i % levels.Length], categories[i % categories.Length], "ISOLATED VIEWER ENTRY " + i + " · the quick brown fox jumps over the lazy dog",
                    levels[i % levels.Length] == LogLevel.Error ? new TimeoutException("ISOLATED DETAIL") : null);
            await settle();
            require(logRows.Count >= fillerCount && logScroll.ScrollableHeight > 0 && logFollowing && atEnd(), "new entries must appear while the page is open and keep the end in view.");
            require(logLatest.Visibility == Visibility.Hidden, "the latest-entries action must be hidden at the end.");
            sleepSmokeCapture(name);

            logScroll.ScrollToVerticalOffset(5); await settle();
            require(!logFollowing && logLatest.Visibility == Visibility.Visible, "scrolling back must stop following.");
            double position = logScroll.VerticalOffset; int count = logRows.Count;
            appLog.Add(LogLevel.Info, LogCategory.App, "ISOLATED WHILE SCROLLED BACK"); await settle();
            require(logRows.Count == count + 1 && logScroll.VerticalOffset == position, "new entries must not move the list while older ones are read.");
            logScroll.ScrollToEnd(); await settle();
            require(logFollowing, "scrolling to the end must resume following.");

            var row = logRows.Last(item => item.Level == LogLevel.Error);
            logList.SelectedItem = row; await settle();
            position = logScroll.VerticalOffset;
            appLog.Add(LogLevel.Info, LogCategory.App, "ISOLATED WHILE SELECTED"); await settle();
            require(ReferenceEquals(logList.SelectedItem, row) && logScroll.VerticalOffset == position, "new entries must not move a selected entry.");
            require(SearchHighlight.GetText(logDetail).Contains("ISOLATED DETAIL") && logCopySelected.IsEnabled, "selecting an entry must show its exception.");

            logSearch.Text = "brown FOX"; logLevelChoice.SelectedIndex = Array.IndexOf(logLevelOptions, LogLevel.Warning); await settle();
            require(logRows.Count > 0 && logRows.All(item => item.Level >= LogLevel.Warning && item.Message.Contains("brown fox")), "search and severity must combine.");
            require((logList.SelectedItem as LogRow)?.Record.Sequence == row.Record.Sequence, "filters must keep the selected entry that still matches.");
            var container = (ListBoxItem)logList.ItemContainerGenerator.ContainerFromItem(logList.SelectedItem);
            require(container != null && container.IsVisible, "filters must keep the selected entry in view.");
            var unselected = logRows.First(item => item.Level == LogLevel.Error);
            logList.ScrollIntoView(unselected); UpdateLayout();
            container = (ListBoxItem)logList.ItemContainerGenerator.ContainerFromItem(unselected);
            require(ReferenceEquals(container.Background, FindResource("DangerSoft")), "errors must use the highlight of the active theme.");
            logList.ScrollIntoView(logList.SelectedItem); UpdateLayout();
            sleepSmokeCapture(name + "-filtered");

            logSearch.Text = "ISOLATED TEXT THAT MATCHES NOTHING"; await settle();
            require(logRows.Count == 0 && logEmpty.IsVisible && !logCopyShown.IsEnabled && !logCopySelected.IsEnabled, "an empty result must be explained.");
            logSearch.Text = ""; logLevelChoice.SelectedIndex = 0; await settle();
            require(logFollowing && atEnd(), "clearing the filters must return to the latest entries.");
            tabs.SelectedIndex = 0; await settle();
            require(!logTimer.IsEnabled, "a hidden page must not poll.");
            appLog.Add(LogLevel.Info, LogCategory.App, "ISOLATED WHILE HIDDEN");
            tabs.SelectedIndex = 4; await settle();
            require(logTimer.IsEnabled && logRows.Last().Message == "ISOLATED WHILE HIDDEN" && atEnd(), "returning to the page must show entries added meanwhile.");
        }
    }
}
