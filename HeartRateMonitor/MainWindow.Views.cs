using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private TextBlock connection, deviceTitle, advice, bpmText, lastText, oscText, oscDetail, errorText, settingsStatus, testStatus;
        private HeartChart liveChart, historyChart;
        private ComboBox devices, themeChoice, languageChoice, retentionChoice, oscTimeoutMode;
        private TextBox host, port, intName, floatName, percentMin, percentMax, testBpm, oscTimeoutSeconds, oscTimeoutInt, oscTimeoutFloat;
        private CheckBox oscEnabled, autoConnect, autoReconnect, closeToTray;
        private Button scanButton, connectButton, autoButton, stopButton, retryButton, testButton;
        private Popup connectionPopup;
        private Ellipse connectionDot;
        private TabControl tabs;
        private readonly System.Collections.Generic.List<RadioButton> livePresets = new System.Collections.Generic.List<RadioButton>();
        private const long LiveMaximumWidth = 3600000;
        // Match the TabControl template's first column and page margin in Theme.xaml.
        private const double SidebarWidth = 208, PagePadding = 32, StatusBarHeight = 28, PageTitleSize = 28;
        private const int LogsPage = 4;
        // Up to three lines of the latest error; longer text ends in an ellipsis and stays whole in the tooltip and the log.
        private const double ErrorLineHeight = 16; private const int ErrorVisibleLines = 3;
        // Figures use an instrument-style face; meta text such as times uses a monospace face.
        private const string FigureFont = "Bahnschrift, Segoe UI", MetaFont = "Cascadia Mono, Consolas, Yu Gothic UI";
        private const double LiveFigureSize = 104, StatFigureSize = 28, StatColumnWidth = 88, LiveSpanPickerWidth = 200;
        // Monitors show dashes when there is no reading; an em dash in the figure face reads as a bar.
        private const string NoReading = "--";
        private TextBlock liveMin, liveAverage, liveMax;
        private static TextBlock Figure()
        {
            var figure = Label(NoReading, StatFigureSize, "Text"); figure.FontFamily = new FontFamily(FigureFont);
            System.Windows.Documents.Typography.SetNumeralAlignment(figure, FontNumeralAlignment.Tabular); return figure;
        }
        private static readonly long[] livePresetWidths = { 600000, 1800000, LiveMaximumWidth };
        private long liveWidth = 600000;
        private TimeSpanPicker liveSpanPicker;
        private static TextBlock Label(string text, double size = 14, string color = "TextMuted")
        {
            var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, color); return label;
        }
        private enum Outcome { Progress, Success, Warning, Failure }
        private static readonly System.Collections.Generic.Dictionary<Outcome, string> OutcomeColors = new System.Collections.Generic.Dictionary<Outcome, string> {
            { Outcome.Progress, "TextMuted" }, { Outcome.Success, "Success" }, { Outcome.Warning, "Warning" }, { Outcome.Failure, "Danger" }
        };
        // A success must not look like a failure, so an action's result takes the colour of its outcome.
        // The colour only reinforces the words: every message states its outcome in text as well.
        private static void ShowOutcome(TextBlock target, Outcome outcome, string text)
        {
            target.Text = text; target.SetResourceReference(TextBlock.ForegroundProperty, OutcomeColors[outcome]);
        }
        private static TextBlock Heading(string text)
        {
            var label = Label(text, 18, "Text"); label.FontWeight = FontWeights.Medium;
            label.Margin = new Thickness(0, 0, 0, 10); return label;
        }
        // Every page opens with its navigation name at one size; hierarchy comes from size, not weight.
        private static TextBlock PageTitle(string text)
        {
            var title = Label(text, PageTitleSize, "Text"); title.FontWeight = FontWeights.Normal;
            title.TextWrapping = TextWrapping.NoWrap; title.VerticalAlignment = VerticalAlignment.Center; return title;
        }
        private static TextBox Input(string text = "") => new TextBox { Text = text, Margin = new Thickness(0, 5, 0, 14), MinWidth = 90 };
        private static Button Button(string text, RoutedEventHandler handler, bool primary = false, string id = null, bool compact = false, double? width = null)
        {
            double standardWidth = compact ? 48 : width ?? 136;
            var button = new Button { Content = text, Width = standardWidth, MinWidth = standardWidth, Height = 36, Padding = new Thickness(12, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            if (primary) { button.SetResourceReference(Control.BackgroundProperty, "Accent"); button.SetResourceReference(Control.ForegroundProperty, "AccentInk"); button.SetResourceReference(Control.BorderBrushProperty, "Accent"); }
            if (id != null) AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, text);
            button.Click += handler; return button;
        }
        // A quieter button for an action that belongs to one section or row.
        private Button ActionButton(string text, RoutedEventHandler handler, string id, double width, double height, Thickness margin = default(Thickness))
        {
            var button = Button(text, handler, id: id, width: width);
            button.Height = height; button.Margin = margin; button.Style = (Style)FindResource("ConnectionAction");
            return button;
        }
        private RadioButton SegmentOption(string text, string group, bool selected) =>
            new RadioButton { Content = text, GroupName = group, IsChecked = selected, Style = (Style)FindResource("TimeRangeOption") };
        private RadioButton TimeSpanOption(string text, string group, bool selected, string id)
        {
            var option = SegmentOption(text, group, selected);
            AutomationProperties.SetAutomationId(option, id); AutomationProperties.SetName(option, T("表示幅 ", "Time span ") + text);
            return option;
        }
        // Page sections sit on the page itself, divided by a hairline, instead of a grid of boxed cards.
        // Only the vertical padding is kept, so section content lines up with the page edge.
        // A page's first section has nothing above it to divide from, so it takes no hairline.
        private static Border Card(UIElement child, Thickness? padding = null, bool first = false)
        {
            var inner = padding ?? new Thickness(22);
            var section = new Border { Child = child, Padding = new Thickness(0, first ? 0 : inner.Top, 0, inner.Bottom), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
            section.SetResourceReference(Border.BorderBrushProperty, "Line"); return section;
        }
        // Something that floats over the page, such as a popup, still needs its own surface.
        private static Border FloatingCard(UIElement child, Thickness padding)
        {
            var card = new Border { CornerRadius = new CornerRadius(12), Padding = padding, Child = child, BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "Surface"); card.SetResourceReference(Border.BorderBrushProperty, "Line"); return card;
        }
        private static Grid TwoColumns(UIElement left, UIElement right, double gap = 18)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(left); Grid.SetColumn(right, 2); grid.Children.Add(right);
            return grid;
        }
        // The right element keeps its size; the other one fills the remaining width.
        private static DockPanel RightDocked(UIElement right, UIElement rest, Thickness margin = default(Thickness))
        {
            var row = new DockPanel { Margin = margin };
            DockPanel.SetDock(right, Dock.Right); row.Children.Add(right); row.Children.Add(rest);
            return row;
        }
        // The body takes the height left by the header.
        private static Grid HeaderOverBody(UIElement header, UIElement body, double minimumBodyHeight = 0)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { MinHeight = minimumBodyHeight });
            grid.Children.Add(header); Grid.SetRow(body, 1); grid.Children.Add(body);
            return grid;
        }
        // Time-span presets read as one segmented control: raised segment on a recessed track.
        private static Border Segmented(Panel options)
        {
            var track = new Border { Child = options, Padding = new Thickness(2), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            track.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt"); track.SetResourceReference(Border.BorderBrushProperty, "Line");
            return track;
        }
        private static StackPanel Stack(params UIElement[] children) { var stack = new StackPanel(); foreach (var child in children) stack.Children.Add(child); return stack; }
        private static StackPanel Horizontal(params UIElement[] children) { var stack = Stack(children); stack.Orientation = Orientation.Horizontal; return stack; }
        private static CheckBox Check(string text, bool value) => new CheckBox { Content = text, IsChecked = value, MinHeight = 36, Margin = new Thickness(0, 0, 0, 4), VerticalContentAlignment = VerticalAlignment.Center };
        private static ComboBox Choice(string[] options, int selected, double width = 150)
        {
            var combo = new ComboBox { Width = width, Height = 36, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var option in options) combo.Items.Add(option); combo.SelectedIndex = selected; return combo;
        }
        private static UIElement Field(string name, Control control, string helper = null)
        {
            AutomationProperties.SetName(control, name);
            var stack = new StackPanel();
            var label = Label(name, 12, "TextMuted"); label.Margin = new Thickness(0, 0, 0, 2);
            AutomationProperties.SetLabeledBy(control, label);
            stack.Children.Add(label); stack.Children.Add(control);
            if (!string.IsNullOrWhiteSpace(helper)) { var note = Label(helper, 11); note.Margin = new Thickness(0, -8, 0, 12); stack.Children.Add(note); }
            return stack;
        }
        private void BuildUi()
        {
            if (connectionPopup != null) connectionPopup.IsOpen = false;
            int selectedPage = Math.Max(0, tabs?.SelectedIndex ?? 0);
            sleepManagementRevision++; sleepDetailRevision++;
            historyRevision++; historyBoundsRevision++; historyDebounce.Stop();
            connection = Label(""); deviceTitle = Label(string.IsNullOrWhiteSpace(settings.LastName) ? T("心拍センサー", "Heart-rate sensor") : settings.LastName, 16, "Text");
            advice = Label("", 12); errorText = Label("", 12, "Danger");
            bpmText = Label(NoReading, 56, "Text"); lastText = Label("", 12);
            oscText = Label("", 14, "Text"); oscText.FontWeight = FontWeights.SemiBold;
            oscDetail = Label("", 12); oscDetail.FontFamily = new FontFamily(MetaFont);
            testStatus = Label("", 12); settingsStatus = Label("", 13);
            liveChart = new HeartChart { MinHeight = 210 }; historyChart = new HeartChart { MinHeight = 260 };
            ConfigureChartInteraction(liveChart, false); ConfigureChartInteraction(historyChart, true);
            var previousDevices = devices;
            devices = new ComboBox { MinWidth = 250, MaxWidth = 420, Height = 44, Margin = new Thickness(0, 0, 10, 0) };
            AutomationProperties.SetName(devices, T("接続する心拍センサー", "Heart-rate sensor to connect"));
            if (previousDevices != null) {
                foreach (var device in previousDevices.Items) devices.Items.Add(device);
                devices.SelectedItem = previousDevices.SelectedItem;
            }
            devices.SelectionChanged += (s, e) => { if (connectButton != null) connectButton.IsEnabled = !IsConnecting && !scanning && devices.SelectedItem != null; };

            // The sidebar runs the full height beside the pages and the error line, so it is its own column.
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SidebarWidth) }); root.ColumnDefinitions.Add(new ColumnDefinition());
            root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var sidebar = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
            sidebar.SetResourceReference(Border.BackgroundProperty, "Sidebar"); sidebar.SetResourceReference(Border.BorderBrushProperty, "Line");
            Grid.SetRowSpan(sidebar, 2); root.Children.Add(sidebar);

            autoButton = Button(T("接続", "Connect"), (s, e) => StartAutomatic(), false, "AutoConnect", width: 0);
            stopButton = Button(T("停止", "Stop"), StopClicked, false, "StopConnection", width: 0);
            var choose = Button(T("詳細", "Details"), (s, e) => connectionPopup.IsOpen = true, id: "ChooseSensor", width: 0);
            choose.ToolTip = T("機器選択・再接続を開く", "Show sensor selection and reconnect");
            retryButton = Button(T("再接続", "Reconnect"), RetryClicked, id: "Reconnect", width: 108);
            scanButton = Button(T("再検索", "Scan"), ScanClicked, width: 96);
            connectButton = Button(T("選択した機器に接続", "Connect selected"), ConnectClicked, width: 188);
            foreach (var action in new[] { autoButton, stopButton, choose, retryButton, scanButton, connectButton }) { action.Height = 36; action.Style = (Style)FindResource("ConnectionAction"); }
            devices.Height = 36;

            // The sensor's state and its actions stay in view on every page, each action labelled in words.
            // Connect and Stop share a row; Details takes the full width below so every label fits in English too.
            var primaryActions = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            primaryActions.ColumnDefinitions.Add(new ColumnDefinition()); primaryActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) }); primaryActions.ColumnDefinitions.Add(new ColumnDefinition());
            primaryActions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); primaryActions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            foreach (var action in new[] { autoButton, stopButton, choose }) { action.Width = double.NaN; action.MinWidth = 0; action.Height = 32; action.Padding = new Thickness(0); action.Margin = new Thickness(0); primaryActions.Children.Add(action); }
            Grid.SetColumn(stopButton, 2); Grid.SetRow(choose, 1); Grid.SetColumnSpan(choose, 3); choose.Margin = new Thickness(0, 8, 0, 0);
            connectionDot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            connection.FontSize = 13;
            var status = Horizontal(connectionDot, connection); status.HorizontalAlignment = HorizontalAlignment.Left; status.Margin = new Thickness(0, 4, 0, 0);
            deviceTitle.FontSize = 14; deviceTitle.TextWrapping = TextWrapping.NoWrap; deviceTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            var sensorLabel = Label(T("センサー", "Sensor"), 12, "TextFaint"); sensorLabel.Margin = new Thickness(0, 0, 0, 8);
            advice.Margin = new Thickness(0, 4, 0, 0);
            var sensorPanel = new Border { Child = Stack(sensorLabel, deviceTitle, status, advice, primaryActions), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 24, 12, 16), Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Bottom };
            sensorPanel.SetResourceReference(Border.BorderBrushProperty, "Line");
            AutomationProperties.SetAutomationId(sensorPanel, "SensorPanel"); AutomationProperties.SetName(sensorPanel, T("センサー", "Sensor"));
            Grid.SetRowSpan(sensorPanel, 2); root.Children.Add(sensorPanel);
            var closeDetails = ActionButton(T("閉じる", "Close"), (s, e) => { connectionPopup.IsOpen = false; choose.Focus(); }, "CloseConnectionDetails", 88, 36, new Thickness(16, 0, 0, 0));
            var detailHeader = RightDocked(closeDetails, Label(T("接続の詳細", "Connection details"), 16, "Text"), new Thickness(0, 0, 0, 16));
            devices.MaxWidth = double.PositiveInfinity; devices.HorizontalAlignment = HorizontalAlignment.Stretch;
            devices.Margin = new Thickness(0, 5, 0, 12);
            var manualControls = Horizontal(scanButton, connectButton);
            manualControls.Margin = new Thickness(0, 0, 0, 12);
            var detailCard = FloatingCard(Stack(detailHeader, Field(T("心拍センサー", "Heart-rate sensor"), devices), manualControls, Horizontal(retryButton)), new Thickness(20));
            detailCard.Width = 480;
            KeyboardNavigation.SetTabNavigation(detailCard, KeyboardNavigationMode.Cycle);
            // Opens upward from the sidebar's Details button, over the page rather than off the window's edge.
            connectionPopup = new Popup { Child = detailCard, PlacementTarget = choose, Placement = PlacementMode.Top,
                VerticalOffset = -8, StaysOpen = false, AllowsTransparency = true };
            AutomationProperties.SetAutomationId(detailCard, "ConnectionDetails");
            AutomationProperties.SetName(detailCard, T("接続の詳細", "Connection details"));
            connectionPopup.Opened += (s, e) => devices.Focus();
            detailCard.PreviewKeyDown += (s, e) => {
                if (e.Key == Key.Escape) { connectionPopup.IsOpen = false; choose.Focus(); e.Handled = true; }
            };
            choose.IsVisibleChanged += (s, e) => { if (!choose.IsVisible) connectionPopup.IsOpen = false; };
            // The details popup is outside layout and cannot resize the page.
            root.Children.Add(connectionPopup);

            tabs = new TabControl { TabStripPlacement = Dock.Left, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
            AutomationProperties.SetAutomationId(tabs, "MainTabs");
            var views = new[] { LiveView(), HistoryView(), SleepManagementView(), SettingsView(), LogView() };
            var names = new[] { T("ライブ", "Live"), T("履歴", "History"), T("睡眠", "Sleep"), T("設定", "Settings"), T("ログ", "Logs") };
            var descriptions = new[] { T("ライブ心拍", "Live heart rate"), T("履歴・CSV出力", "History & CSV export"), T("睡眠管理", "Sleep management"), T("設定", "Settings"), T("診断ログ", "Diagnostic logs") };
            var ids = new[] { "Tab0", "Tab1", "SleepTab", "Tab2", "LogsTab" };
            var icons = new[] {
                "M 1,8 L 4,8 6,3 9,13 11,8 15,8",
                "M 2,2 L 2,14 15,14 M 5,10 L 8,6 11,8 15,3",
                "M 11,1 A 7,7 0 1 0 15,11 A 6,6 0 0 1 11,1",
                "M 2,4 L 14,4 M 2,12 L 14,12 M 6,1 L 6,7 M 10,9 L 10,15",
                "M 1,3 L 2,3 M 5,3 L 15,3 M 1,8 L 2,8 M 5,8 L 15,8 M 1,13 L 2,13 M 5,13 L 15,13"
            };
            for (int i = 0; i < views.Length; i++) {
                var icon = new Path { Data = Geometry.Parse(icons[i]), Width = 16, Height = 16, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Focusable = false };
                icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(TabItem), 1) });
                var label = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center };
                var tab = new TabItem { Header = Horizontal(icon, label), Content = views[i], ToolTip = descriptions[i] };
                AutomationProperties.SetAutomationId(tab, ids[i]); AutomationProperties.SetName(tab, descriptions[i]); tabs.Items.Add(tab);
            }
            tabs.SelectionChanged += async (s, e) => {
                if (e.Source != tabs) return;
                if (tabs.SelectedIndex == 1) await RefreshHistory(false);
                if (tabs.SelectedIndex == 2) await RefreshSleepManagement();
            };
            // The tab strip draws into the sidebar column; pages fill the rest.
            Grid.SetColumnSpan(tabs, 2); root.Children.Insert(1, tabs);
            root.Children.Add(CreateErrorBar());
            var shell = new DockPanel();
            var toolbar = CreateWindowToolbar(); DockPanel.SetDock(toolbar, Dock.Top);
            var statusBar = CreateStatusBar(); DockPanel.SetDock(statusBar, Dock.Bottom);
            shell.Children.Add(toolbar); shell.Children.Add(statusBar); shell.Children.Add(root);
            Content = shell; tabs.SelectedIndex = Math.Min(selectedPage, tabs.Items.Count - 1);
            RenderConnection(); RenderUpdate(); Tick();
        }
        // Only the latest error fits below the pages; every error is also in the log, which keeps the full text and earlier ones.
        private UIElement CreateErrorBar()
        {
            errorText.MaxHeight = ErrorLineHeight * ErrorVisibleLines; errorText.LineHeight = ErrorLineHeight;
            errorText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; errorText.TextTrimming = TextTrimming.CharacterEllipsis;
            errorText.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("Text") { RelativeSource = System.Windows.Data.RelativeSource.Self });
            AutomationProperties.SetAutomationId(errorText, "ErrorText"); AutomationProperties.SetLiveSetting(errorText, AutomationLiveSetting.Assertive);
            var viewLogs = Button(T("ログを見る", "View logs"), (s, e) => tabs.SelectedIndex = LogsPage, id: "ErrorViewLogs", width: 0);
            var dismiss = Button(T("閉じる", "Dismiss"), (s, e) => errorText.Text = "", id: "DismissError", width: 0);
            foreach (var action in new[] { viewLogs, dismiss }) {
                action.Width = double.NaN; action.MinWidth = 0; action.Height = 32; action.Style = (Style)FindResource("ConnectionAction");
                action.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(action, Dock.Right);
            }
            viewLogs.Margin = new Thickness(16, 0, 0, 0); dismiss.Margin = new Thickness(8, 0, 0, 0);
            var bar = new DockPanel { Margin = new Thickness(PagePadding, 0, PagePadding, 12) };
            // Dock order puts Dismiss at the far right edge, after View logs.
            bar.Children.Add(dismiss); bar.Children.Add(viewLogs); bar.Children.Add(errorText);
            var hiddenWhenEmpty = new DataTrigger { Binding = new System.Windows.Data.Binding("Text") { Source = errorText }, Value = "" };
            hiddenWhenEmpty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            var style = new Style(typeof(DockPanel)); style.Triggers.Add(hiddenWhenEmpty); bar.Style = style;
            AutomationProperties.SetAutomationId(bar, "ErrorBar");
            Grid.SetRow(bar, 1); Grid.SetColumn(bar, 1); return bar;
        }
        // Facts that hold on every page, such as the retention policy and the OyasumiVR link, sit in one quiet bar.
        private UIElement CreateStatusBar()
        {
            var retention = Label(RetentionNotice(settings.RetentionDays), 12, "TextFaint");
            AutomationProperties.SetAutomationId(retention, "RetentionNotice");
            oyasumiStatus = Label("", 12, "TextFaint"); oyasumiStatus.TextWrapping = TextWrapping.NoWrap; oyasumiStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            oyasumiStatus.Margin = new Thickness(24, 0, 0, 0); AutomationProperties.SetAutomationId(oyasumiStatus, "OyasumiStatus");
            var items = new DockPanel { VerticalAlignment = VerticalAlignment.Center, LastChildFill = true };
            DockPanel.SetDock(retention, Dock.Left); items.Children.Add(retention); items.Children.Add(oyasumiStatus);
            var bar = new Border { Child = items, Height = StatusBarHeight, Padding = new Thickness(16, 0, 16, 0), BorderThickness = new Thickness(0, 1, 0, 0) };
            bar.SetResourceReference(Border.BackgroundProperty, "Sidebar"); bar.SetResourceReference(Border.BorderBrushProperty, "Line");
            AutomationProperties.SetAutomationId(bar, "StatusBar");
            UpdateSleepStatus();
            return bar;
        }
        private void ChangeLiveWidth(long width) { liveWidth = width; liveChart.ClearSelection(); Tick(); }
        private UIElement LiveView()
        {
            livePresets.Clear();
            // The current reading leads the page, set like a bedside monitor's figure.
            bpmText.FontFamily = new FontFamily(FigureFont); bpmText.FontWeight = FontWeights.Normal; bpmText.FontSize = LiveFigureSize;
            // The face's default leading leaves a large gap above the digits; one line is exactly the figure.
            bpmText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; bpmText.LineHeight = LiveFigureSize;
            AutomationProperties.SetAutomationId(bpmText, "LiveHeartRate");
            // Bahnschrift's baseline sits about a fifth of the line above its bottom; the unit rests on it.
            var unit = Label("bpm", 20, "TextMuted"); unit.VerticalAlignment = VerticalAlignment.Bottom; unit.Margin = new Thickness(12, 0, 0, 16);
            var bpmLine = Horizontal(bpmText, unit); bpmLine.Margin = new Thickness(0, 4, 0, 4);
            lastText.FontFamily = new FontFamily(MetaFont); lastText.SetResourceReference(TextBlock.ForegroundProperty, "TextFaint");
            var current = Stack(Label(T("現在の心拍数", "Current heart rate"), 13, "TextMuted"), bpmLine, lastText);
            // Minimum, average and maximum of the visible span, as figures rather than a sentence.
            var stats = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
            var statNames = new[] { T("最小", "Min"), T("平均", "Avg"), T("最大", "Max") };
            liveMin = Figure(); liveAverage = Figure(); liveMax = Figure();
            var statValues = new[] { liveMin, liveAverage, liveMax };
            for (int i = 0; i < statNames.Length; i++) {
                stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StatColumnWidth) });
                var name = Label(statNames[i], 12, "TextFaint"); var cell = Stack(name, statValues[i]);
                AutomationProperties.SetName(statValues[i], statNames[i]);
                Grid.SetColumn(cell, i); stats.Children.Add(cell);
            }
            AutomationProperties.SetAutomationId(stats, "LiveStatistics");
            var figureRow = RightDocked(stats, current, new Thickness(0, 0, 0, 24));
            var title = PageTitle(T("ライブ", "Live")); title.VerticalAlignment = VerticalAlignment.Top;

            var presets = new StackPanel { Orientation = Orientation.Horizontal };
            var labels = new[] { T("10分", "10 min"), T("30分", "30 min"), T("1時間", "1 hour") };
            for (int i = 0; i < livePresetWidths.Length; i++) {
                long width = livePresetWidths[i];
                var option = TimeSpanOption(labels[i], "LiveTimeSpan", liveWidth == width, "LiveScale" + i);
                option.Checked += (s, e) => ChangeLiveWidth(width);
                presets.Children.Add(option); livePresets.Add(option);
            }
            liveSpanPicker = new TimeSpanPicker("LiveSpanSlider") { Width = LiveSpanPickerWidth, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            liveSpanPicker.WidthChanged += ChangeLiveWidth;
            var scale = Horizontal(Segmented(presets), liveSpanPicker); scale.Margin = new Thickness(24, 0, 0, 0); scale.VerticalAlignment = VerticalAlignment.Top;
            var chartHeader = Stack(RightDocked(scale, title, new Thickness(0, 0, 0, 8)), figureRow);
            liveChart.GapMs = ChartBuckets.MinimumGapMilliseconds;
            liveChart.MinHeight = 180; AutomationProperties.SetAutomationId(liveChart, "LiveChart");
            var grid = new Grid { MinHeight = 360 }; grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(Card(HeaderOverBody(chartHeader, liveChart, 180), new Thickness(20), first: true));
            var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.SizeChanged += (s, e) => grid.MinHeight = Math.Max(360, scroll.ActualHeight);
            return scroll;
        }
    }
}
