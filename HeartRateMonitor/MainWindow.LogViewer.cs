using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private static readonly LogLevel[] logLevelOptions = { LogLevel.Debug, LogLevel.Info, LogLevel.Warning, LogLevel.Error };
        private static readonly LogCategory?[] logCategoryOptions = {
            null, LogCategory.Connection, LogCategory.Recording, LogCategory.Osc, LogCategory.Sleep, LogCategory.History, LogCategory.Settings, LogCategory.App
        };
        // Polling only while the page is visible keeps the threads that write logs independent of the UI.
        private readonly DispatcherTimer logTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly LogFilter logFilter = new LogFilter();
        private ObservableCollection<LogRow> logRows = new ObservableCollection<LogRow>();
        private long logLastSequence;
        private long? logSelectedSequence;
        private bool logFollowing = true, logListUpdating;
        private Grid logPage;
        private ListBox logList;
        private ScrollViewer logScroll;
        private TextBox logSearch;
        private ComboBox logLevelChoice, logCategoryChoice;
        private TextBlock logCount, logEmpty, logWriteError, logDetailHeader, logDetail, logActionStatus;
        private Button logLatest, logCopyShown, logCopySelected;

        private UIElement LogView()
        {
            var page = new Grid();
            logPage = page;
            // The selected tab passes its semibold weight to its content, which would hide the emphasis on warnings and errors.
            TextElement.SetFontWeight(page, FontWeights.Normal);
            var sections = new[] { LogHeader(), LogFilters(), LogWriteErrorNotice(), LogListCard(), LogDetailCard(), LogScopeNotice() };
            for (int i = 0; i < sections.Length; i++) {
                page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(sections[i], i); page.Children.Add(sections[i]);
            }
            // The detail area keeps its height, so selecting an entry never moves the list.
            page.RowDefinitions[3].Height = new GridLength(2, GridUnitType.Star);
            page.RowDefinitions[4].Height = new GridLength(1, GridUnitType.Star);
            page.IsVisibleChanged += (s, e) => {
                // Rebuilding the UI hides the previous page after its replacement exists.
                if (page != logPage || closing) return;
                if (page.IsVisible) { RefreshLogs(); logTimer.Start(); } else logTimer.Stop();
            };
            ApplyLogFilter();
            return page;
        }
        private UIElement LogHeader()
        {
            logCopyShown = LogButton(T("表示中をコピー", "Copy shown"), async (s, e) => await CopyLogs(logRows), "LogCopyShown", 130);
            DescribeLogCopy(logCopyShown);
            logCount = Label("", 12); AutomationProperties.SetAutomationId(logCount, "LogCount");
            logActionStatus = Label("", 12); logActionStatus.Margin = new Thickness(16, 0, 12, 0); logActionStatus.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetAutomationId(logActionStatus, "LogActionStatus");
            AutomationProperties.SetLiveSetting(logActionStatus, AutomationLiveSetting.Polite);
            var title = PageTitle(T("ログ", "Logs")); title.Margin = new Thickness(0, 0, 12, 0);
            var titleGroup = Horizontal(title, logCount);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(logCopyShown, Dock.Right); header.Children.Add(logCopyShown);
            DockPanel.SetDock(titleGroup, Dock.Left); header.Children.Add(titleGroup);
            header.Children.Add(logActionStatus);
            return header;
        }
        private UIElement LogFilters()
        {
            logSearch = Input(logFilter.Query); logSearch.Width = 250;
            logLevelChoice = Choice(new[] { T("すべて", "All"), T("情報以上", "Info and above"), T("警告以上", "Warning and above"), T("エラーのみ", "Errors only") },
                Array.IndexOf(logLevelOptions, logFilter.MinimumLevel), 180);
            logCategoryChoice = Choice(logCategoryOptions.Select(value => value == null ? T("すべて", "All") : LogRow.NameOf(value.Value)).ToArray(),
                Array.IndexOf(logCategoryOptions, logFilter.Category), 150);
            foreach (var control in new Control[] { logSearch, logLevelChoice, logCategoryChoice }) { control.Height = 36; control.Margin = new Thickness(0); }
            logSearch.Padding = new Thickness(12, 0, 12, 0);
            AutomationProperties.SetAutomationId(logSearch, "LogSearch");
            AutomationProperties.SetAutomationId(logLevelChoice, "LogLevelFilter");
            AutomationProperties.SetAutomationId(logCategoryChoice, "LogCategoryFilter");
            logSearch.TextChanged += (s, e) => { logFilter.Query = logSearch.Text.Trim(); ApplyLogFilter(); };
            logLevelChoice.SelectionChanged += (s, e) => { logFilter.MinimumLevel = logLevelOptions[logLevelChoice.SelectedIndex]; ApplyLogFilter(); };
            logCategoryChoice.SelectionChanged += (s, e) => { logFilter.Category = logCategoryOptions[logCategoryChoice.SelectedIndex]; ApplyLogFilter(); };
            var filters = Horizontal(Field(T("キーワード検索", "Search"), logSearch), Field(T("重要度", "Severity"), logLevelChoice), Field(T("種類", "Category"), logCategoryChoice));
            foreach (FrameworkElement field in filters.Children) field.Margin = new Thickness(0, 0, 12, 0);
            logLatest = LogButton(T("最新のログへ", "Latest entries"), (s, e) => ShowLatestLogs(), "LogLatest", 130);
            logLatest.VerticalAlignment = VerticalAlignment.Bottom;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(logLatest, Dock.Right); row.Children.Add(logLatest); row.Children.Add(filters);
            return row;
        }
        private UIElement LogWriteErrorNotice()
        {
            logWriteError = Label("", 12, "Danger"); logWriteError.Margin = new Thickness(0, 0, 0, 8);
            AutomationProperties.SetAutomationId(logWriteError, "LogWriteError");
            AutomationProperties.SetLiveSetting(logWriteError, AutomationLiveSetting.Polite);
            return logWriteError;
        }
        private UIElement LogListCard()
        {
            logScroll = null;
            var list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ItemContainerStyle = (Style)FindResource("LogItem"), ItemTemplate = (DataTemplate)FindResource("LogTemplate") };
            logList = list;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            AutomationProperties.SetAutomationId(list, "LogList");
            AutomationProperties.SetName(list, T("診断ログ、古い順", "Diagnostic logs, oldest first"));
            list.SelectionChanged += (s, e) => { if (!logListUpdating) SelectLog(list.SelectedItem as LogRow); };
            list.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && list.SelectedItem != null) { list.SelectedItem = null; e.Handled = true; } };
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(LogListScrolled));
            // A rebuilt list starts at the top; return once to the entry that was being read.
            RoutedEventHandler showSelection = null;
            showSelection = (s, e) => { list.Loaded -= showSelection; if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem); };
            list.Loaded += showSelection;
            logEmpty = Label(T("条件に一致するログはありません。", "No logs match these filters."), 13); logEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetAutomationId(logEmpty, "LogEmpty");
            var content = new Grid(); content.Children.Add(list); content.Children.Add(logEmpty);
            var card = Card(content, new Thickness(6)); card.Margin = new Thickness(0, 0, 0, 8);
            return card;
        }
        private UIElement LogDetailCard()
        {
            logCopySelected = LogButton(T("この項目をコピー", "Copy this entry"), async (s, e) => await CopyLogs(new[] { (LogRow)logList.SelectedItem }), "LogCopySelected", 140);
            DescribeLogCopy(logCopySelected);
            logDetailHeader = Label("", 12); AutomationProperties.SetAutomationId(logDetailHeader, "LogDetailHeader");
            logDetail = Label("", 12, "Text"); logDetail.VerticalAlignment = VerticalAlignment.Top;
            logDetail.FontFamily = new FontFamily("Cascadia Mono, Consolas, Yu Gothic UI");
            AutomationProperties.SetAutomationId(logDetail, "LogDetail");
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(logCopySelected, Dock.Right); header.Children.Add(logCopySelected); header.Children.Add(logDetailHeader);
            var scroll = new ScrollViewer { Content = logDetail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); content.RowDefinitions.Add(new RowDefinition());
            content.Children.Add(header); Grid.SetRow(scroll, 1); content.Children.Add(scroll);
            return Card(content, new Thickness(14, 10, 14, 10));
        }
        private static UIElement LogScopeNotice()
        {
            var notice = Label(T($"今回の起動中の直近{AppLog.MaximumRecentRecords}件を表示します。以前のログは「設定 → データ保存 → ログフォルダーを開く」で確認できます。",
                $"Shows the latest {AppLog.MaximumRecentRecords} entries since startup. For earlier logs, use Settings → Data storage → Open log folder."), 11);
            notice.Margin = new Thickness(2, 8, 0, 0);
            return notice;
        }
        private Button LogButton(string text, RoutedEventHandler handler, string id, double width)
        {
            var button = Button(text, handler, id: id, width: width);
            button.Height = 32; button.Margin = new Thickness(0); button.Style = (Style)FindResource("ConnectionAction");
            return button;
        }
        private static void DescribeLogCopy(Button button)
        {
            string privacy = T("センサー名などが含まれます。共有する前に内容を確認してください。", "Includes details such as the sensor name. Review it before sharing.");
            button.ToolTip = privacy; AutomationProperties.SetHelpText(button, privacy);
        }
        private void ApplyLogFilter()
        {
            var records = appLog.RecordsAfter(0);
            logLastSequence = records.Count == 0 ? 0 : records[records.Count - 1].Sequence;
            logRows = new ObservableCollection<LogRow>(records.Where(logFilter.Matches).Select(record => new LogRow(record, logFilter.Query)));
            var selected = logRows.FirstOrDefault(row => row.Record.Sequence == logSelectedSequence);
            // Without the entry being read there is no position to keep.
            logFollowing = selected == null;
            UpdateLogList(() => { logList.ItemsSource = logRows; logList.SelectedItem = selected; });
            if (selected != null) logList.ScrollIntoView(selected);
            ShowLogDetail(selected); UpdateLogStatus();
        }
        private void RefreshLogs()
        {
            var records = appLog.RecordsAfter(logLastSequence);
            if (records.Count > 0) {
                logLastSequence = records[records.Count - 1].Sequence;
                double offset = logScroll?.VerticalOffset ?? 0;
                int removed = 0;
                UpdateLogList(() => {
                    foreach (var record in records.Where(logFilter.Matches)) logRows.Add(new LogRow(record, logFilter.Query));
                    for (; logRows.Count > AppLog.MaximumRecentRecords; removed++) logRows.RemoveAt(0);
                });
                if (removed > 0 && !logFollowing) {
                    // The list scrolls by rows, so this keeps the entries being read in place.
                    if (logScroll != null) UpdateLogList(() => logScroll.ScrollToVerticalOffset(Math.Max(0, offset - removed)));
                    if (logSelectedSequence != null && logList.SelectedItem == null) SelectLog(null);
                }
            }
            UpdateLogStatus();
        }
        private void UpdateLogList(Action change)
        {
            logListUpdating = true;
            try {
                change();
                logList.UpdateLayout();
                if (logFollowing && logScroll != null) { logScroll.ScrollToEnd(); logList.UpdateLayout(); }
            } finally { logListUpdating = false; }
        }
        private void LogListScrolled(object sender, ScrollChangedEventArgs e)
        {
            // The previous list can still raise events after the UI was rebuilt.
            if (sender != logList) return;
            logScroll = (ScrollViewer)e.OriginalSource;
            if (logListUpdating) return;
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) { if (logFollowing) logScroll.ScrollToEnd(); }
            else if (e.VerticalChange != 0) UpdateLogFollowing();
        }
        private void UpdateLogFollowing()
        {
            // A selected entry is being read, even at the end of the list.
            logFollowing = logList.SelectedItem == null && (logScroll == null || logScroll.VerticalOffset >= logScroll.ScrollableHeight - 0.5);
            UpdateLogStatus();
        }
        private void ShowLatestLogs()
        {
            logList.SelectedItem = null;
            logFollowing = true;
            RefreshLogs();
            UpdateLogList(() => { });
        }
        private void SelectLog(LogRow row) { logActionStatus.Text = ""; ShowLogDetail(row); UpdateLogFollowing(); }
        private void ShowLogDetail(LogRow row)
        {
            logSelectedSequence = row?.Record.Sequence;
            logCopySelected.IsEnabled = row != null;
            logDetailHeader.Text = row == null ? T("ログを選択すると、例外などの詳細を表示します。", "Select an entry to see details such as exceptions.") :
                row.LevelName + " · " + row.CategoryName + " · " + row.Record.Time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
            SearchHighlight.SetQuery(logDetail, logFilter.Query);
            SearchHighlight.SetText(logDetail, row == null ? "" : row.Record.Detail.Text.Length == 0 ? row.Message : row.Message + Environment.NewLine + row.Record.Detail.Text);
        }
        private void UpdateLogStatus()
        {
            logCount.Text = T($"{logRows.Count}件", logRows.Count == 1 ? "1 entry" : $"{logRows.Count} entries");
            logEmpty.Visibility = logRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            logLatest.Visibility = logFollowing ? Visibility.Hidden : Visibility.Visible;
            logCopyShown.IsEnabled = logRows.Count > 0;
            string error = appLog.WriteError;
            logWriteError.Text = error == null ? "" : T("ログをファイルに保存できていません: ", "Logs are not being saved to a file: ") + error;
            logWriteError.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        }
        private async Task CopyLogs(IEnumerable<LogRow> rows)
        {
            string text = string.Join(Environment.NewLine, rows.Select(row => row.Record.DisplayText));
            try { await ClipboardText.CopyAsync(text); ShowOutcome(logActionStatus, Outcome.Success, T("コピーしました。", "Copied.")); }
            catch (Exception ex) {
                appLog.Add(LogLevel.Warning, LogCategory.App, Words.Log("ログをコピーできません。", "Could not copy logs."), ex);
                ShowOutcome(logActionStatus, Outcome.Failure, T("コピーできません。別のアプリがクリップボードを使用している可能性があります。", "Could not copy. Another app may be using the clipboard."));
            }
        }
    }
}
