using System;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private void BindConnectionEvents()
        {
            bluetooth.Status += value => appLog.Add(LogLevel.Info, LogCategory.Connection, value);
            bluetooth.Logged += appLog.Add;
            automatic.Status += value => appLog.Add(LogLevel.Info, LogCategory.Connection, value);
            automatic.Logged += appLog.Add;
            bluetooth.StateChanged += value => Ui(() => SetState(value));
            automatic.StateChanged += value => Ui(() => SetState(value));
            automatic.Discovered += found => Ui(() => UpdateDevices(found));
            automatic.FailedRoundsChanged += count => Ui(() => { failedConnectionRounds = count; RenderConnection(); });
            bluetooth.Connected += choice => Ui(() => {
                deviceTitle.Text = choice.Name;
                settings.LastAddress = choice.Address; settings.LastName = choice.Name;
                settings.LastDeviceVerified = true; settings.LastDeviceId = choice.DeviceId;
                settings.LastAddressType = choice.AddressType.HasValue ? (int)choice.AddressType.Value : -1;
                // Keep the original settings and recovery backup until an explicit save succeeds.
                if (!AutomaticSavesSuspended) {
                    try { settings.Save(settingsPath); }
                    catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.Settings, Words.Log("接続したセンサーを保存できません。", "Could not save the connected sensor."), ex);
                        errorText.Text = T("接続したセンサーを設定に保存できません。接続と記録は続いています: ", "Could not save the connected sensor to settings. The connection and recording continue: ") + ex.Message; }
                }
            });
            bluetooth.Received += engine.Accept;
        }

        private void BindRecordingEvents()
        {
            engine.Logged += appLog.Add;
            engine.Error += message => Ui(() => errorText.Text = T("記録エラー: ", "Recording error: ") + message);
            if (engine.StartupDeletedReadings > 0) appLog.Add(LogLevel.Info, LogCategory.Recording, Words.Log($"起動時に期限切れの測定値を削除しました: {engine.StartupDeletedReadings}件", $"Expired readings deleted at startup: {engine.StartupDeletedReadings}"));
            if (engine.StartupRetentionError != null) {
                string retentionError = T("古い記録の削除に失敗しました: ", "Could not delete expired recordings: ") + engine.StartupRetentionError;
                appLog.Add(LogLevel.Error, LogCategory.Recording, Words.Log("期限切れの記録を削除できません: ", "Could not delete expired recordings: ") + LogText.Message(engine.StartupRetentionFailure), engine.StartupRetentionFailure);
                errorText.Text = retentionError;
            }
            engine.RetentionChanged += () => Ui(() => { sleepManagementDirty = true; if (tabs.SelectedIndex == 1) _ = RefreshHistory(false); });
            engine.OscFailed += message => Ui(() => { oscFailure = message; UpdateOsc(); });
            engine.Transmitted += value => Ui(() => { transmission = value; oscFailure = null; UpdateOsc(); });
            engine.Processed += (row, saved, osc) => Ui(() => Received(row, saved, osc));
        }
    }
}
