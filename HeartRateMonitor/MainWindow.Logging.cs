using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private static LogMessage DescribeSettings(Settings value) => Words.Log(
            $"表示言語={value.Language}, テーマ={value.Theme}, 自動接続={value.AutoConnect}, 自動再接続={value.AutoReconnect}, トレイに格納={value.CloseToTray}, 更新の自動確認={value.AutoUpdateCheck}, " +
            $"OSC={value.OscEnabled} ({value.Host}:{value.Port}, {value.IntParameter}, {value.FloatParameter}), 換算範囲={value.PercentMin}-{value.PercentMax}, " +
            $"無受信時の代替値={value.OscZeroOnTimeout} ({value.OscTimeoutSeconds}秒), OyasumiVR={value.OyasumiEnabled} (ポート {value.OyasumiQueryPort}), " +
            $"睡眠の一日の開始={value.SleepDayBoundaryHour}時, 保存日数={value.RetentionDays}, 保存済みセンサー={value.LastDeviceVerified}",
            $"Language={value.Language}, Theme={value.Theme}, AutoConnect={value.AutoConnect}, AutoReconnect={value.AutoReconnect}, CloseToTray={value.CloseToTray}, AutoUpdateCheck={value.AutoUpdateCheck}, " +
            $"OSC={value.OscEnabled} ({value.Host}:{value.Port}, {value.IntParameter}, {value.FloatParameter}), PercentRange={value.PercentMin}-{value.PercentMax}, " +
            $"OscTimeout={value.OscZeroOnTimeout} ({value.OscTimeoutSeconds}s), OyasumiVR={value.OyasumiEnabled} (port {value.OyasumiQueryPort}), " +
            $"SleepDayBoundary={value.SleepDayBoundaryHour}, RetentionDays={value.RetentionDays}, SavedSensor={value.LastDeviceVerified}");
        private UIElement LogStorageControls()
        {
            var open = Button(T("ログフォルダーを開く", "Open log folder"), OpenLogFolderClicked, false, "OpenLogFolder", width: 188);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            var help = Label(T("診断ログは14日間、合計約50MBまで保存します。Bluetoothアドレスとユーザー名は伏せますが、センサー名などは残ります。共有する前に内容を確認してください。",
                "Diagnostic logs are kept for 14 days, up to about 50 MB in total. Bluetooth addresses and the user name are masked, but details such as the sensor name remain. Review them before sharing."), 12);
            help.Margin = new Thickness(0, 4, 0, 10);
            AutomationProperties.SetHelpText(open, help.Text);
            return Stack(Label(T("診断ログ", "Diagnostic logs"), 12, "Text"), help, open);
        }
        private void ReportLogStorage()
        {
            // Adding an entry retries the retained ones, so the reported state is current.
            appLog.Add(LogLevel.Info, LogCategory.App, Words.Log("ログフォルダーを開く操作を受け付けました。", "Log folder requested."));
            string error = appLog.WriteError;
            ShowOutcome(settingsStatus, Outcome.Failure, error == null ? "" : T("ログを保存できていません: ", "Logs are not being saved: ") + error);
        }
        // Opens a folder or web page with the application Windows associates with it.
        private static void OpenInShell(string target) { using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { } }
        private void OpenLogFolderClicked(object sender, RoutedEventArgs e)
        {
            ReportLogStorage();
            try {
                Directory.CreateDirectory(appLog.Folder);
                OpenInShell(appLog.Folder);
            } catch (Exception ex) {
                appLog.Add(LogLevel.Warning, LogCategory.App, Words.Log("ログフォルダーを開けません。", "Could not open the log folder."), ex);
                ShowOutcome(settingsStatus, Outcome.Failure, T("ログフォルダーを開けません: ", "Could not open the log folder: ") + ex.Message);
            }
        }
    }
}
