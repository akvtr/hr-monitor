using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow : Window
    {
        private readonly string folder, database, settingsPath;
        private readonly HistoryRepository history;
        private Settings settings;
        private bool settingsLoadFailed;
        // A rejected saved destination keeps the original file on disk until an explicit save, like a load failure.
        private bool savedHostRejected;
        private bool AutomaticSavesSuspended => settingsLoadFailed || savedHostRejected;
        private readonly BluetoothMonitor bluetooth = new BluetoothMonitor();
        private readonly AutoConnector automatic;
        private readonly AppLog appLog;
        private readonly RecordingEngine engine;
        private readonly OyasumiSleepMonitor sleepMonitor;
        private readonly CancellationTokenSource closingToken = new CancellationTokenSource();
        private const double ReadingRefreshCoverSeconds = 1.5;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly ReceptionTimer readingRefresh = new ReceptionTimer();
        private readonly List<ChartPoint> livePoints = new List<ChartPoint>();
        private TrayHost tray;
        private ConnectionUpdate state = new ConnectionUpdate();
        private int failedConnectionRounds;
        private OscTransmission transmission;
        private string oscFailure;
        private Reading latest;
        private bool closing, canClose, exitRequested, smokeTest, scanning, stopping;
        private CancellationTokenSource scanCancellation;
        private Task manualSearch = Task.CompletedTask;
        private bool IsConnecting => automatic.Active || bluetooth.Active;
        private static string T(string ja, string en) => Words.T(ja, en);

        public MainWindow(string dataFolder) : this(dataFolder, new AppLog(dataFolder)) { }
        internal MainWindow(string dataFolder, AppLog appLog, UpdateService updates = null)
        {
            this.appLog = appLog; this.updates = updates ?? new UpdateService();
            folder = dataFolder; database = Path.Combine(folder, "heartrate.db"); settingsPath = Path.Combine(folder, "settings.json");
            history = new HistoryRepository(database);
            appLog.Add(LogLevel.Info, LogCategory.App, AppVersion.Name + " " + AppVersion.Product + Words.Log(" / 起動 · ", " / startup · ") + Environment.OSVersion.ToString());
            string warning = null; Exception settingsFailure = null;
            try { settings = Settings.Load(settingsPath); }
            catch (Exception ex) { settings = new Settings { OscEnabled = false }; settingsLoadFailed = true; settingsFailure = ex; warning = "Settings could not be loaded. OSC disabled. " + ex.Message; }
            Words.Language = settings.Language;
            if (warning != null) appLog.Add(LogLevel.Error, LogCategory.Settings, Words.Log("設定を読み込めないため、OSC送信を無効にしました。", "Settings could not be loaded. OSC disabled. ") + LogText.Message(settingsFailure), settingsFailure);
            if (settings.RejectedHost != null) {
                savedHostRejected = true;
                string ja = $"保存されていた送信先「{settings.RejectedHost}」は使えない形式のため、OSC送信を無効にし、送信先を{Settings.DefaultHost}に戻しました。設定で正しいIPアドレスを入力し、OSC送信を有効にしてください。";
                string en = $"The saved destination \"{settings.RejectedHost}\" is not a valid address, so OSC was disabled and the destination was reset to {Settings.DefaultHost}. Enter the correct IP address in Settings and enable OSC.";
                appLog.Add(LogLevel.Warning, LogCategory.Settings, Words.Log(ja, en));
                warning = T(ja, en);
            }
            appLog.Add(LogLevel.Debug, LogCategory.Settings, DescribeSettings(settings));
            automatic = new AutoConnector(bluetooth);
            Title = AppVersion.Name + " " + AppVersion.Product + " · BLE / VRChat";
            Icon = ProductIcon.CreateWindowIcon();
            Width = 1200; Height = 880; MinWidth = 1020; MinHeight = 760;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            InitializeWindowChrome();
            StateChanged += (s, e) => UpdateWindowControls();
            ThemeManager.Initialize(this); ThemeManager.Apply(this, settings.Theme);
            SetResourceReference(BackgroundProperty, "Background"); SetResourceReference(ForegroundProperty, "Text");
            FontFamily = new FontFamily("Segoe UI, Yu Gothic UI"); FontSize = 14;
            BuildUi();
            engine = new RecordingEngine(database, settings);
            try { using (var store = new Store(database)) store.CloseStaleSleepIntervals(); }
            catch (Exception ex) {
                string message = T("睡眠記録の再開準備に失敗しました: ", "Could not prepare sleep recording: ") + ex.Message;
                appLog.Add(LogLevel.Error, LogCategory.Sleep, Words.Log("睡眠記録の再開準備に失敗しました: ", "Could not prepare sleep recording: ") + LogText.Message(ex), ex); errorText.Text = message;
            }
            sleepMonitor = new OyasumiSleepMonitor(database, settings);
            sleepMonitor.DataChanged += () => Ui(() => { sleepHistoryDirty = true; sleepManagementDirty = true; });
            sleepMonitor.StatusChanged += status => {
                var level = status.State == OyasumiSleepState.Error ? LogLevel.Error : status.State == OyasumiSleepState.Unavailable ? LogLevel.Warning : LogLevel.Info;
                LogMessage detail = status.Failure == null ? status.Detail : LogText.Message(status.Failure);
                appLog.Add(level, LogCategory.Sleep, "OyasumiVR: " + OyasumiSleepState.LogName(status.State) + (detail.English.Length == 0 ? "" : " / " + detail), status.Failure);
                Ui(UpdateSleepStatus);
            };
            BindConnectionEvents();
            BindRecordingEvents();
            // Readings refresh the page themselves; the timer only keeps it moving between them.
            timer.Tick += (s, e) => { if (readingRefresh.ElapsedSeconds >= ReadingRefreshCoverSeconds) Tick(); };
            timer.Start();
            logTimer.Tick += (s, e) => RefreshLogs();
            Closing += OnClosing;
            SourceInitialized += (s, e) => ApplyTheme();
            SystemEvents.UserPreferenceChanged += SystemThemeChanged;
            SystemEvents.TimeChanged += SystemTimeChanged;
            Loaded += (s, e) => {
                tray = new TrayHost(() => Ui(RestoreWindow), () => Ui(StartAutomatic), () => Ui(() => StopClicked(null, null)), () => Ui(ExitApplication));
                if (!smokeTest && settings.AutoConnect) StartAutomatic();
                if (!smokeTest) sleepMonitor.Start();
                if (!smokeTest) StartUpdateChecks();
            };
            if (warning != null) errorText.Text = warning;
            Tick();
        }
        private void Ui(Action action) { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => { if (!closing) action(); })); }
        public void RestoreWindow()
        {
            // A second-instance notification can already be queued when shutdown starts.
            if (closing) return;
            Show(); WindowState = RestoredWindowState(WindowState); Activate();
        }
        internal static WindowState RestoredWindowState(WindowState current) => current == WindowState.Minimized ? WindowState.Normal : current;
        public void ExitApplication() { exitRequested = true; Close(); }
        // Raised on the UI thread when shutdown begins; a later restore request is then ignored.
        public event Action ShutdownStarted;
        private void BeginShutdown()
        {
            closing = true; ShutdownStarted?.Invoke(); closingToken.Cancel(); scanCancellation?.Cancel(); timer.Stop(); logTimer.Stop(); historyDebounce.Stop(); updateTimer.Stop();
            _ = sleepMonitor.StopAsync();
            SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
            SystemEvents.TimeChanged -= SystemTimeChanged;
        }
        public void EndSession()
        {
            BeginShutdown(); RestartRequested = false;
            appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("Windowsの終了に伴う終了処理を開始しました。", "Session shutdown started."));
            bluetooth.Received -= engine.Accept;
            // Discovery continuations may need the UI dispatcher. Do not synchronously
            // wait for them during Windows session shutdown; only wait for independent disk work.
            _ = automatic.StopAsync(); _ = bluetooth.StopAsync();
            try { Task.Run(() => Task.WhenAll(engine.StopAsync(), sleepMonitor.StopAsync(), historyExport, sleepLabelWrite, updateWork)).GetAwaiter().GetResult(); }
            catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.App, Words.Log("Windowsの終了に伴う終了処理に失敗しました: ", "Session shutdown: ") + LogText.Message(ex), ex); }
            appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("Windowsの終了に伴う終了処理が完了しました。", "Session shutdown completed."));
            tray?.Dispose(); canClose = true;
        }
        private void ApplyTheme() { ApplyThemeTransition(false); }
        private void ApplyThemeTransition(bool animate) { ThemeManager.Apply(this, settings.Theme, animate, InvalidateCharts); UpdateThemeIcon(animate); InvalidateCharts(); }
        private void InvalidateCharts() { liveChart.InvalidateVisual(); historyChart.InvalidateVisual(); sleepRhythm?.InvalidateVisual(); sleepDetailChart?.InvalidateVisual(); }
        private void SystemThemeChanged(object sender, UserPreferenceChangedEventArgs e) { Ui(ApplyTheme); }
        // Windows raises this for time-zone changes as well as clock changes. .NET keeps using the zone it
        // first read until the cache is cleared, which would otherwise last as long as the app stays in the tray.
        private void SystemTimeChanged(object sender, EventArgs e)
        {
            var previous = TimeZoneInfo.Local;
            TimeZoneInfo.ClearCachedData();
            // A clock correction must not overwrite a date being entered on the history page.
            if (!previous.Equals(TimeZoneInfo.Local)) Ui(RefreshLocalTimes);
        }
        private void RefreshLocalTimes()
        {
            if (historyWindow != null) UpdateHistoryLabels(HistoryDomain());
            // Forced, so a load already running with the previous zone cannot supply the result.
            _ = RefreshActivity(true);
            // Opening the sleep page always reloads it.
            if (tabs.SelectedIndex == 2) _ = RefreshSleepManagement();
            InvalidateCharts(); Tick();
        }
        private void SetState(ConnectionUpdate value)
        {
            if (stopping || closing) return;
            if (value.Problem == ConnectionProblem.None && (value.Phase == ConnectionPhase.Searching || value.Phase == ConnectionPhase.Detected || value.Phase == ConnectionPhase.Connecting || value.Phase == ConnectionPhase.Retrying))
                value = new ConnectionUpdate { Phase = value.Phase, Problem = state.Problem, Detail = state.Detail };
            if (value.Phase != state.Phase || value.Problem != state.Problem) appLog.Add(LogLevel.Debug, LogCategory.Connection, Words.Log("状態: " + ConnectionUpdate.LogName(value.Phase).Japanese, "State: " + value.Phase) + " / " + ConnectionUpdate.LogName(value.Problem));
            state = value; RenderConnection();
        }
        private void RenderConnection()
        {
            connection.Text = ConnectionUpdate.Name(state.Phase);
            string statusColor = state.Phase == ConnectionPhase.Receiving ? "Success" :
                state.Phase == ConnectionPhase.NoSignal || state.Phase == ConnectionPhase.Retrying ? "Warning" :
                state.Phase == ConnectionPhase.Error ? "Danger" :
                state.Phase == ConnectionPhase.Stopped ? "TextMuted" : "Accent";
            connection.SetResourceReference(TextBlock.ForegroundProperty, statusColor);
            if (connectionDot != null) connectionDot.SetResourceReference(System.Windows.Shapes.Ellipse.FillProperty, statusColor);
            advice.SetResourceReference(TextBlock.ForegroundProperty, state.Phase == ConnectionPhase.Error ? "Danger" :
                state.Phase == ConnectionPhase.NoSignal || state.Problem != ConnectionProblem.None ? "Warning" : "TextMuted");
            // NotFound means the sensor stopped advertising, which its own advice covers better than the guide.
            if (failedConnectionRounds >= AutoConnector.EscalationRounds && state.Problem != ConnectionProblem.None && state.Problem != ConnectionProblem.NotFound) ShowTroubleshootingLink();
            else advice.Text = state.Problem != ConnectionProblem.None ? ConnectionUpdate.Advice(state.Problem) :
                state.Phase == ConnectionPhase.NoSignal ? T("装着状態とセンサーの電源を確認してください。", "Check skin contact and sensor power.") : "";
            connection.ToolTip = state.Detail;
        }
        // The fixes for a lasting failure (other BLE tools on the adapter, pairing, reinstalling the adapter)
        // change with Windows and drivers, so the guide page holds them rather than the app.
        private void ShowTroubleshootingLink()
        {
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(T("困ったときは", "Troubleshooting"))) { ToolTip = ConnectionUpdate.TroubleshootingUrl };
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
            link.Click += OpenTroubleshootingClicked;
            advice.Inlines.Clear();
            advice.Inlines.Add(T("接続の失敗が続いています。案内ページの「", "Connection keeps failing. See "));
            advice.Inlines.Add(link);
            advice.Inlines.Add(T("」を確認してください。", " on the guide page."));
        }
        private void OpenTroubleshootingClicked(object sender, RoutedEventArgs e)
        {
            try { OpenInShell(ConnectionUpdate.TroubleshootingUrl); }
            catch (Exception ex) { appLog.Add(LogLevel.Warning, LogCategory.Connection, Words.Log("案内ページを開けません。", "Could not open the guide page."), ex); }
        }
        private void StartAutomatic()
        {
            if (closing || stopping || scanning || IsConnecting) return;
            latest = null; state = new ConnectionUpdate(); failedConnectionRounds = 0;
            SetState(new ConnectionUpdate { Phase = ConnectionPhase.Searching });
            automatic.Start(() => settings.Copy()); Tick();
        }
        private async void RetryClicked(object sender, RoutedEventArgs e) { await StopConnection(); StartAutomatic(); }
        private void UpdateDevices(List<DeviceChoice> found)
        {
            var selected = devices.SelectedItem as DeviceChoice ?? new DeviceChoice { Address = settings.LastAddress, DeviceId = settings.LastDeviceId };
            devices.Items.Clear(); foreach (var device in found) devices.Items.Add(device);
            devices.SelectedItem = found.FirstOrDefault(d => d.Matches(selected)) ?? found.FirstOrDefault(); Tick();
        }
        private async void ScanClicked(object sender, RoutedEventArgs e) { manualSearch = SearchManually(); await manualSearch; }
        private async Task SearchManually()
        {
            scanCancellation?.Dispose(); scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(closingToken.Token);
            scanning = true; Tick(); SetState(new ConnectionUpdate { Phase = ConnectionPhase.Searching });
            try {
                var found = await bluetooth.ScanAsync(scanCancellation.Token); UpdateDevices(found);
                SetState(new ConnectionUpdate { Phase = found.Count == 0 ? ConnectionPhase.Error : ConnectionPhase.Detected, Problem = found.Count == 0 ? ConnectionProblem.NotFound : ConnectionProblem.None });
                if (found.Count == 0) advice.Text = T("電源と他のアプリの接続を確認し、再検索してください。", "Check sensor power and other app connections, then scan again.");
            } catch (OperationCanceledException) { }
            catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.Connection, Words.Log("手動検索に失敗しました。", "Manual scan failed."), ex); SetState(new ConnectionUpdate { Phase = ConnectionPhase.Error, Problem = ConnectionUpdate.Classify(ex), Detail = ex.Message }); }
            finally { scanning = false; Tick(); }
        }
        private void ConnectClicked(object sender, RoutedEventArgs e)
        {
            var choice = devices.SelectedItem as DeviceChoice; if (choice == null) return;
            latest = null; failedConnectionRounds = 0; deviceTitle.Text = choice.Name; bluetooth.Start(choice, () => settings.AutoReconnect); Tick();
        }
        private async void StopClicked(object sender, RoutedEventArgs e) { await StopConnection(); }
        private async Task StopConnection()
        {
            if (stopping || closing) return;
            stopping = true; Tick();
            appLog.Add(LogLevel.Info, LogCategory.Connection, Words.Log("接続の停止を要求しました。", "Connection stop requested."));
            try {
                scanCancellation?.Cancel();
                await Task.WhenAll(automatic.StopAsync(), bluetooth.StopAsync(), manualSearch);
                latest = null;
            }
            catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.Connection, Words.Log("接続を正常に停止できませんでした。", "Could not stop the connection cleanly."), ex);
                errorText.Text = T("接続を正常に停止できませんでした。センサーがまだ接続されたままなら、アプリを終了して起動し直してください: ", "Could not stop the connection cleanly. If the sensor still appears connected, exit and restart the app: ") + ex.Message; }
            finally { stopping = false; state = new ConnectionUpdate(); RenderConnection(); Tick(); }
        }
        private void Received(Reading row, string saved, string osc)
        {
            latest = row;
            bool valid = row.Bpm > 0 && row.Contact != false;
            if (valid) livePoints.Add(new ChartPoint { UnixMs = row.UnixMs, Bpm = row.Bpm, Min = row.Bpm, Max = row.Bpm });
            if (!stopping && IsConnecting) SetState(new ConnectionUpdate { Phase = valid ? ConnectionPhase.Receiving : ConnectionPhase.NoSignal });
            readingRefresh.Reset();
            Tick();
        }
        private void Tick()
        {
            UpdateSleepStatus();
            if (!closing && tabs.SelectedIndex == 2 && !sleepManagementLoading && DateTime.UtcNow >= sleepManagementRefreshAt && (sleepManagementDirty || DateTime.UtcNow >= sleepManagementNextMinute)) _ = RefreshSleepManagement();
            if (sleepHistoryDirty && tabs.SelectedIndex == 1 && historyLoaded) {
                if (!sleepHistoryLoading) { sleepHistoryDirty = false; _ = RefreshSleepHistory(); }
            }
            if (!closing && tabs.SelectedIndex == 1 && DateTime.UtcNow >= activityRefreshAt) _ = RefreshActivity();
            liveSpanPicker?.Update(liveWidth, LiveMaximumWidth);
            for (int i = 0; i < livePresets.Count; i++) livePresets[i].IsChecked = liveWidth == livePresetWidths[i];
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            livePoints.RemoveAll(p => p.UnixMs < now - LiveMaximumWidth);
            // A backward clock change can leave cached samples in the future. The chart does not
            // draw them, so the statistics must not count them until the clock catches up.
            var visible = livePoints.Where(p => p.UnixMs >= now - liveWidth && p.UnixMs <= now).ToList();
            liveChart.Average = visible.Count > 0 ? (double?)visible.Average(p => p.Bpm) : null;
            liveChart.Points = visible; liveChart.From = now - liveWidth; liveChart.To = now; liveChart.InvalidateVisual();
            if (liveChart.SelectedRange != null && liveChart.SelectedRange.To <= liveChart.From) liveChart.ClearSelection();
            // Heart rates are whole beats per minute, so the average is shown the same way as its neighbours.
            liveMin.Text = visible.Count > 0 ? visible.Min(p => p.Bpm).ToString("0") : NoReading;
            liveAverage.Text = visible.Count > 0 ? DisplayFormat.HeartRate(liveChart.Average.Value) : NoReading;
            liveMax.Text = visible.Count > 0 ? visible.Max(p => p.Bpm).ToString("0") : NoReading;
            bool fresh = latest != null && now - latest.UnixMs <= 5000 && IsConnecting && !stopping;
            bpmText.Text = fresh && latest.Bpm > 0 && latest.Contact != false ? latest.Bpm.ToString() : NoReading;
            lastText.Text = latest == null ? T("受信待ち", "Awaiting samples") : fresh ? LocalClock.FromUnixMilliseconds(latest.UnixMs).ToString("HH:mm:ss") + " · " + (latest.Contact == false ? T("未装着", "No contact") : T("受信", "Received")) : T($"最終受信から {(now - latest.UnixMs) / 1000} 秒", $"Last sample {(now - latest.UnixMs) / 1000}s ago");
            if (!fresh && state.Phase == ConnectionPhase.Receiving) SetState(new ConnectionUpdate { Phase = ConnectionPhase.NoSignal, Problem = ConnectionProblem.NoData });
            scanButton.IsEnabled = !closing && !stopping && !scanning && !IsConnecting;
            devices.IsEnabled = scanButton.IsEnabled; connectButton.IsEnabled = scanButton.IsEnabled && devices.SelectedItem != null;
            autoButton.IsEnabled = scanButton.IsEnabled; retryButton.IsEnabled = !closing && !stopping;
            stopButton.IsEnabled = !closing && !stopping && (IsConnecting || scanning);
            UpdateOsc(); tray?.SetStatus(bpmText.Text == NoReading ? ConnectionUpdate.Name(state.Phase) : bpmText.Text + " bpm");
        }
        private void UpdateOsc()
        {
            string status = !settings.OscEnabled ? T("無効", "Disabled") : oscFailure != null ? T("送信エラー: ", "Send failed: ") + oscFailure :
                transmission == null ? T("送信待ち", "Waiting to send") : (transmission.Timeout ? T("無受信のため代替値をUDP送信済み", "Timeout fallback sent via UDP") : transmission.Test ? T("テストUDP送信済み", "Test UDP sent") : T("UDP送信済み", "UDP sent")) + " · " + transmission.Time.ToLocalTime().ToString("HH:mm:ss");
            oscText.Text = status;
            oscText.SetResourceReference(TextBlock.ForegroundProperty, !settings.OscEnabled ? "TextMuted" : oscFailure != null ? "Danger" : transmission != null ? "Success" : "Accent");
            oscDetail.Text = settings.Endpoint + "\nInt   " + Settings.Address(settings.IntParameter) + "\nFloat " + Settings.Address(settings.FloatParameter);
            if (transmission != null) oscDetail.Text += "\n" + T("最後の送信: ", "Last sent: ") + $"Int {transmission.Integer} / Float {transmission.Percent:0.000} → {transmission.Endpoint}";
            testButton.IsEnabled = settings.OscEnabled && !closing && !testingOsc;
        }
        private bool testingOsc;
        private async void TestOscClicked(object sender, RoutedEventArgs e)
        {
            int value;
            if (!int.TryParse(testBpm.Text, out value) || value < 1 || value > 65535) { ShowOutcome(testStatus, Outcome.Warning, T("1〜65535の整数を入力してください。", "Enter an integer from 1 to 65535.")); return; }
            testingOsc = true; UpdateOsc();
            try { await engine.TestAsync(value); ShowOutcome(testStatus, Outcome.Success, T("テスト送信しました。記録には保存しません。", "Test sent. Nothing was added to recordings.")); }
            catch (Exception ex) { ShowOutcome(testStatus, Outcome.Failure, T("テスト送信できません: ", "Could not send the test: ") + ex.Message); }
            finally { testingOsc = false; UpdateOsc(); }
        }
        private async void OnClosing(object sender, CancelEventArgs e)
        {
            if (canClose) return;
            e.Cancel = true;
            if (!exitRequested && !smokeTest && settings.CloseToTray && tray != null) { Hide(); tray.ExplainHidden(); return; }
            if (closing) return;
            BeginShutdown(); IsEnabled = false;
            appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("終了処理を開始しました。", "Shutdown started."));
            try { await Task.WhenAll(automatic.StopAsync(), bluetooth.StopAsync(), manualSearch); }
            catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.Connection, Words.Log("接続の終了処理に失敗しました: ", "Connection shutdown: ") + LogText.Message(ex), ex); }
            try { await Task.WhenAll(historyExport, sleepLabelWrite, updateWork); }
            catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.App, Words.Log("データ処理の終了に失敗しました: ", "Data operation shutdown: ") + LogText.Message(ex), ex); }
            // Drain accepted readings even when a connection or discovery task failed to stop.
            try { await Task.WhenAll(engine.StopAsync(), sleepMonitor.StopAsync()); }
            catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.Recording, Words.Log("記録の終了処理に失敗しました: ", "Recording shutdown: ") + LogText.Message(ex), ex); }
            tray?.Dispose(); canClose = true;
            // Stop tasks can complete synchronously inside the original Closing event.
            // Let its cancellation finish before requesting the final close.
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }
}
