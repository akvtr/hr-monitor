using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private const int SettingsPage = 3, UpdateSettingsCategory = 7;
        // The notes fill the space the window leaves; this is all the smallest window has room for.
        private const double UpdateNotesMinHeight = 112;
        private const double NotesCornerRadius = 8, NotesTextSize = 12, NotesHeadingSize = 14, NotesSubheadingSize = 13;
        private const double NotesBlockGap = 4, NotesHeadingGap = 10, NotesListIndent = 16, NotesMarkerWidth = 14, NotesMarkerGap = 4, NotesQuoteBar = 3;
        private const string NotesCodeFont = "Cascadia Mono, Consolas, Yu Gothic UI";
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
        private StackPanel updateNotes;
        private DockPanel updateDetails;
        private Border settingsForm;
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
            updateNotes = new StackPanel { Margin = new Thickness(12, 8, 12, 10) };
            // Focusable so that keyboard users can scroll long notes.
            var notesScroller = new ScrollViewer { Content = updateNotes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true };
            AutomationProperties.SetAutomationId(notesScroller, "UpdateNotes"); AutomationProperties.SetName(notesScroller, T("リリース内容", "Release notes"));
            var notesFrame = new Border { Child = notesScroller, MinHeight = UpdateNotesMinHeight, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(NotesCornerRadius), Margin = new Thickness(0, 8, 0, 12) };
            notesFrame.SetResourceReference(Border.BackgroundProperty, "Input"); notesFrame.SetResourceReference(Border.BorderBrushProperty, "Line");
            updateInstallButton = Button(T("更新して再起動", "Update & restart"), async (s, e) => await InstallUpdate(), true, "InstallUpdate", width: 168);
            var page = Button(T("リリースページを開く", "Open release page"), OpenReleasePageClicked, id: "OpenReleasePage", width: 188);
            var restartNotice = Label(T("再起動が終わるまで、記録とOSC送信が止まります。設定と記録は引き継がれます。", "Recording and OSC output pause until the restart finishes. Settings and recordings are kept."), 12);
            restartNotice.Margin = new Thickness(0, 8, 0, 0);
            var actions = Stack(Horizontal(updateInstallButton, page), restartNotice);
            // The notes are added last so that they take whatever height the title and actions leave.
            updateDetails = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            DockPanel.SetDock(updateTitle, Dock.Top); DockPanel.SetDock(actions, Dock.Bottom);
            updateDetails.Children.Add(updateTitle); updateDetails.Children.Add(actions); updateDetails.Children.Add(notesFrame);
            var settingsArea = Stack(Heading(T("アップデート", "Updates")), Label(T("現在のバージョン: ", "Current version: ") + AppVersion.Product, 12, "Text"),
                autoUpdateCheck, privacy, checkRow);
            var view = new DockPanel();
            DockPanel.SetDock(settingsArea, Dock.Top); view.Children.Add(settingsArea); view.Children.Add(updateDetails);
            return view;
        }

        // Only a shown update needs the card to reach the footer; every other page keeps its natural height.
        private void FitSettingsForm()
        {
            if (settingsForm != null)
                settingsForm.VerticalAlignment = settingsCategory == UpdateSettingsCategory && availableUpdate != null ? VerticalAlignment.Stretch : VerticalAlignment.Top;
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
            FitSettingsForm();
            if (availableUpdate == null) return;
            updateInstallButton.IsEnabled = !updateBusy && availableUpdate.CanInstall;
            updateTitle.Text = T($"バージョン {availableUpdate.Version} の変更内容", $"What's new in version {availableUpdate.Version}");
            RenderReleaseNotes(availableUpdate.Notes);
            string notice = T($"新しいバージョン {availableUpdate.Version}", $"Version {availableUpdate.Version} available");
            updateNotice.Content = notice; AutomationProperties.SetName(updateNotice, notice);
        }

        private void RenderReleaseNotes(string markdown)
        {
            // Status changes re-render the page; the notes are rebuilt only when they differ.
            if (Equals(updateNotes.Tag, markdown)) return;
            updateNotes.Tag = markdown;
            updateNotes.Children.Clear();
            foreach (var block in ReleaseNotes.Parse(markdown)) {
                var text = NoteText(block.Spans);
                double top = updateNotes.Children.Count == 0 ? 0 : NotesBlockGap;
                switch (block.Kind) {
                    case ReleaseNoteKind.Heading:
                        text.FontWeight = FontWeights.SemiBold;
                        text.FontSize = block.Level <= 2 ? NotesHeadingSize : NotesSubheadingSize;
                        if (updateNotes.Children.Count > 0) top = NotesHeadingGap;
                        text.Margin = new Thickness(0, top, 0, 0); updateNotes.Children.Add(text);
                        break;
                    case ReleaseNoteKind.ListItem:
                        // MinWidth keeps short markers aligned while long numbers such as "100." still fit.
                        var marker = new TextBlock { Text = block.Marker, FontSize = NotesTextSize, MinWidth = NotesMarkerWidth, Margin = new Thickness(0, 0, NotesMarkerGap, 0) };
                        marker.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
                        DockPanel.SetDock(marker, Dock.Left);
                        var item = new DockPanel { Margin = new Thickness(block.Level * NotesListIndent, top, 0, 0) };
                        item.Children.Add(marker); item.Children.Add(text); updateNotes.Children.Add(item);
                        break;
                    case ReleaseNoteKind.Code:
                        // Wrapped, because the notes only scroll vertically.
                        text.FontFamily = new FontFamily(NotesCodeFont);
                        var code = new Border { Child = text, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(4), Margin = new Thickness(0, top, 0, 0) };
                        code.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt"); updateNotes.Children.Add(code);
                        break;
                    case ReleaseNoteKind.Quote:
                        string color = block.Alert == null ? "Line" : AlertColor(block.Alert);
                        var quoted = new StackPanel();
                        if (block.Alert != null) {
                            var label = new TextBlock { Text = AlertLabel(block.Alert), FontSize = NotesTextSize, FontWeight = FontWeights.SemiBold };
                            label.SetResourceReference(TextBlock.ForegroundProperty, color); quoted.Children.Add(label);
                        }
                        if (block.Alert == null) text.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
                        quoted.Children.Add(text);
                        var quote = new Border { Child = quoted, BorderThickness = new Thickness(NotesQuoteBar, 0, 0, 0), Padding = new Thickness(10, 2, 0, 2), Margin = new Thickness(0, top, 0, 0) };
                        quote.SetResourceReference(Border.BorderBrushProperty, color); updateNotes.Children.Add(quote);
                        break;
                    case ReleaseNoteKind.Table:
                        var table = NoteTable(block.Rows); table.Margin = new Thickness(0, top, 0, 0); updateNotes.Children.Add(table);
                        break;
                    default:
                        text.Margin = new Thickness(0, top, 0, 0); updateNotes.Children.Add(text);
                        break;
                }
            }
        }

        private static TextBlock NoteText(IEnumerable<ReleaseNoteSpan> spans)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = NotesTextSize };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            foreach (var span in spans) text.Inlines.Add(NoteRun(span));
            return text;
        }

        // Columns share the width equally and cells wrap, because the notes only scroll vertically.
        private static Grid NoteTable(IReadOnlyList<IReadOnlyList<IReadOnlyList<ReleaseNoteSpan>>> rows)
        {
            var table = new Grid();
            for (int column = 0; column < rows[0].Count; column++) table.ColumnDefinitions.Add(new ColumnDefinition());
            for (int row = 0; row < rows.Count; row++) {
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int column = 0; column < rows[row].Count; column++) {
                    var text = NoteText(rows[row][column]);
                    if (row == 0) text.FontWeight = FontWeights.SemiBold;
                    var cell = new Border { Child = text, Padding = new Thickness(6, 4, 6, 4), BorderThickness = new Thickness(0, 0, 0, 1) };
                    cell.SetResourceReference(Border.BorderBrushProperty, "Line");
                    if (row == 0) cell.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
                    Grid.SetRow(cell, row); Grid.SetColumn(cell, column); table.Children.Add(cell);
                }
            }
            return table;
        }

        // GitHub alert types mapped to the theme's status colours; NOTE and IMPORTANT use the accent.
        private static string AlertColor(string alert) =>
            alert == ReleaseNotes.WarningAlert ? "Warning" : alert == ReleaseNotes.CautionAlert ? "Danger" : alert == ReleaseNotes.TipAlert ? "Success" : "Accent";

        private static string AlertLabel(string alert) =>
            alert == ReleaseNotes.WarningAlert ? T("警告", "Warning") : alert == ReleaseNotes.CautionAlert ? T("注意", "Caution")
            : alert == ReleaseNotes.TipAlert ? T("ヒント", "Tip") : alert == ReleaseNotes.ImportantAlert ? T("重要", "Important") : T("注記", "Note");

        private static Run NoteRun(ReleaseNoteSpan span)
        {
            var run = new Run(span.Text);
            if (span.Strong) run.FontWeight = FontWeights.SemiBold;
            if (span.Emphasis) run.FontStyle = FontStyles.Italic;
            if (span.Code) {
                run.FontFamily = new FontFamily(NotesCodeFont);
                run.SetResourceReference(TextElement.BackgroundProperty, "SurfaceAlt");
            }
            return run;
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
