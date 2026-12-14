using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private const int SettingsPage = 3, UpdateSettingsCategory = 7;
        private const double UpdateNotesHeight = 120;
        private readonly UpdateService updates;
        private readonly DispatcherTimer updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(24) };
        private UpdateRelease availableUpdate;
        private string announcedUpdate;
        private bool updateBusy;
        private LogMessage updateMessage = "";
        private string updateColor = "TextMuted";
        // Shutdown waits for this so that the EXE is never left half replaced.
        private Task updateWork = Task.CompletedTask;
        private CheckBox autoUpdateCheck;
        private Button updateCheckButton, updateInstallButton, updateNotice;
        private TextBlock updateStatus, updateTitle;
        private TextBox updateNotes;
        private StackPanel updateDetails;
        // App starts the new version after this instance has released its data folder.
        internal bool RestartRequested { get; private set; }

        private UIElement UpdateView()
        {
            autoUpdateCheck = Check(T("新しいバージョンを自動で確認する（起動時と24時間ごと）", "Check for new versions automatically (at startup and every 24 hours)"), settings.AutoUpdateCheck);
            AutomationProperties.SetAutomationId(autoUpdateCheck, "AutoUpdateCheck");
            var privacy = Label(T("確認とダウンロードのためにGitHubへ接続します。心拍数や設定は送信しません。", "Connects to GitHub to check and download. Heart rates and settings are never sent."), 12);
            updateCheckButton = Button(T("今すぐ確認", "Check now"), async (s, e) => await CheckForUpdates(true), id: "CheckForUpdates", width: 150);
            updateStatus = Label("", 12); updateStatus.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetAutomationId(updateStatus, "UpdateStatus");
            AutomationProperties.SetLiveSetting(updateStatus, AutomationLiveSetting.Polite);
            var checkRow = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(updateCheckButton, Dock.Left); checkRow.Children.Add(updateCheckButton); checkRow.Children.Add(updateStatus);

            updateTitle = Label("", 14, "Text"); updateTitle.FontWeight = FontWeights.SemiBold;
            updateNotes = new TextBox {
                IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = UpdateNotesHeight, FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 12)
            };
            AutomationProperties.SetAutomationId(updateNotes, "UpdateNotes"); AutomationProperties.SetName(updateNotes, T("リリース内容", "Release notes"));
            updateInstallButton = Button(T("更新して再起動", "Update & restart"), async (s, e) => await InstallUpdate(), true, "InstallUpdate", width: 168);
            var page = Button(T("リリースページを開く", "Open release page"), OpenReleasePageClicked, id: "OpenReleasePage", width: 188);
            var restartNotice = Label(T("再起動が終わるまで、記録とOSC送信が止まります。設定と記録は引き継がれます。", "Recording and OSC output pause until the restart finishes. Settings and recordings are kept."), 12);
            restartNotice.Margin = new Thickness(0, 8, 0, 0);
            updateDetails = Stack(updateTitle, updateNotes, Horizontal(updateInstallButton, page), restartNotice);
            updateDetails.Margin = new Thickness(0, 16, 0, 0);
            return Stack(Heading(T("アップデート", "Updates")), Label(T("現在のバージョン: ", "Current version: ") + AppVersion.Product, 12, "Text"),
                autoUpdateCheck, privacy, checkRow, updateDetails);
        }

        private Button CreateUpdateNotice()
        {
            updateNotice = Button("", (s, e) => ShowUpdateSettings(), id: "UpdateNotice", width: 0);
            // The text length depends on the version and language.
            updateNotice.Width = double.NaN; updateNotice.Height = 28; updateNotice.HorizontalAlignment = HorizontalAlignment.Left;
            updateNotice.Style = (Style)FindResource("ConnectionAction");
            return updateNotice;
        }

        private void RenderUpdate()
        {
            updateStatus.Text = updateMessage.Text; updateStatus.SetResourceReference(TextBlock.ForegroundProperty, updateColor);
            updateCheckButton.IsEnabled = !updateBusy;
            updateDetails.Visibility = updateNotice.Visibility = availableUpdate == null ? Visibility.Collapsed : Visibility.Visible;
            if (availableUpdate == null) return;
            updateInstallButton.IsEnabled = !updateBusy && availableUpdate.CanInstall;
            updateTitle.Text = T($"バージョン {availableUpdate.Version} の変更内容", $"What's new in version {availableUpdate.Version}");
            updateNotes.Text = availableUpdate.Notes;
            string notice = T($"新しいバージョン {availableUpdate.Version}", $"Version {availableUpdate.Version} available");
            updateNotice.Content = notice; AutomationProperties.SetName(updateNotice, notice);
        }

        private void SetUpdateStatus(LogMessage message, string color = "TextMuted") { updateMessage = message; updateColor = color; RenderUpdate(); }

        private void ShowUpdateSettings() { RestoreWindow(); tabs.SelectedIndex = SettingsPage; NavigateSettings(UpdateSettingsCategory); }

        private void StartUpdateChecks()
        {
            updateTimer.Tick += async (s, e) => await CheckForUpdates(false);
            updateTimer.Start();
            _ = CheckForUpdates(false);
        }

        private async Task CheckForUpdates(bool requested)
        {
            if (closing || updateBusy) return;
            // Unreadable settings may have had the check turned off, so their default must not enable it.
            if (!requested && (!settings.AutoUpdateCheck || settingsLoadFailed)) return;
            var previousMessage = updateMessage; string previousColor = updateColor;
            updateBusy = true; SetUpdateStatus(Words.Log("確認しています…", "Checking…"));
            try {
                var token = closingToken.Token;
                var found = await Task.Run(() => updates.Check(token));
                updateBusy = false;
                if (closing) return;
                availableUpdate = found;
                if (found == null) { SetUpdateStatus(Words.Log("最新のバージョンを使用しています。", "You have the latest version."), "Success"); return; }
                SetUpdateStatus(found.CanInstall ? Words.Log("新しいバージョンがあります。", "A new version is available.")
                    : Words.Log("新しいバージョンがあります。自動では更新できないため、リリースページから更新してください。", "A new version is available, but it cannot be installed automatically. Update from the release page."), "Accent");
                if (announcedUpdate == found.Version) return;
                announcedUpdate = found.Version;
                appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("新しいバージョンがあります: ", "A new version is available: ") + found.Version);
                if (!requested) tray?.AnnounceUpdate(found.Version, () => Ui(ShowUpdateSettings));
            } catch (Exception ex) {
                updateBusy = false;
                if (closing) return;
                appLog.Add(LogLevel.Warning, LogCategory.App, Words.Log("アップデートを確認できませんでした。", "Could not check for updates."), ex);
                // Being offline is normal, so only a check the user asked for reports its failure.
                if (requested) SetUpdateStatus(Words.Log("確認できませんでした: ", "Could not check: ") + LogText.Message(ex), "Danger");
                else SetUpdateStatus(previousMessage, previousColor);
            }
        }

        private async Task InstallUpdate()
        {
            var release = availableUpdate;
            if (closing || updateBusy || release == null || !release.CanInstall) return;
            updateBusy = true; SetUpdateStatus(Words.Log("ダウンロードして更新しています…", "Downloading and installing…"));
            appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("アップデートを開始しました: ", "Update started: ") + release.Version);
            try {
                var token = closingToken.Token;
                var install = Task.Run(() => updates.Install(release, token));
                // Failures are reported below; shutdown only needs to know when the files are settled.
                updateWork = install.ContinueWith(finished => { _ = finished.Exception; }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                await install;
                appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("アップデートを適用しました: ", "Update installed: ") + release.Version);
                if (closing) return;
                RestartRequested = true; ExitApplication();
            } catch (Exception ex) {
                updateBusy = false;
                if (closing) return;
                appLog.Add(LogLevel.Error, LogCategory.App, Words.Log("アップデートに失敗しました。", "Update failed."), ex);
                var message = Words.Log("更新できませんでした: ", "Could not update: ") + LogText.Message(ex);
                if (File.Exists(updates.ExecutablePath)) message += Words.Log(" 現在のバージョンを引き続き使えます。手動で更新するにはリリースページを開いてください。", " You can keep using the current version. To update manually, open the release page.");
                SetUpdateStatus(message, "Danger");
            }
        }

        private void OpenReleasePageClicked(object sender, RoutedEventArgs e)
        {
            try { using (Process.Start(new ProcessStartInfo(availableUpdate.PageUrl) { UseShellExecute = true })) { } }
            catch (Exception ex) {
                appLog.Add(LogLevel.Warning, LogCategory.App, Words.Log("リリースページを開けません。", "Could not open the release page."), ex);
                SetUpdateStatus(Words.Log("リリースページを開けません: ", "Could not open the release page: ") + LogText.Message(ex), "Danger");
            }
        }
    }
}
