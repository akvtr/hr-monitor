using System.Windows.Automation;
using System.Windows.Controls;
using System;
using System.Threading.Tasks;
using System.Windows;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private CheckBox oyasumiEnabled;
        private TextBox oyasumiPort;
        private TextBlock sleepSettingsStatus, oyasumiStatus;
        private bool sleepHistoryDirty;
        private bool sleepHistoryLoading;
        // Advanced after a sleep label is deleted so history reads started earlier cannot redraw it.
        private int sleepLabelDeletionRevision;

        private async Task RefreshSleepHistory()
        {
            if (historyWindow == null) return;
            sleepHistoryLoading = true;
            int revision = historyRevision, boundsRevision = historyBoundsRevision, deletionRevision = sleepLabelDeletionRevision;
            var range = historyWindow;
            try {
                var result = await Task.Run(() => history.LoadSleepWindow(range));
                if (closing) return;
                if (revision != historyRevision || boundsRevision != historyBoundsRevision || deletionRevision != sleepLabelDeletionRevision) {
                    sleepHistoryDirty = true; return;
                }
                historyData = result.Bounds;
                var domain = HistoryDomain();
                var clamped = CurrentHistory(domain);
                if (clamped.From != range.From || clamped.To != range.To) {
                    historyWindow = clamped;
                    ScheduleHistory(); await LoadHistory(); return;
                }
                SynchronizeHistoryControls(domain); UpdateHistoryLabels(domain);
                historyChart.SleepIntervals = result.Intervals; historyChart.InvalidateVisual();
                UpdateExportButtons();
            } catch (Exception ex) { appLog.Add(LogLevel.Error, LogCategory.Sleep, Words.Log("睡眠の履歴を更新できません。", "Could not refresh sleep history."), ex); if (!closing && revision == historyRevision) historyStats.Text = T("睡眠の履歴を更新できません: ", "Could not refresh sleep history: ") + ex.Message; }
            finally { sleepHistoryLoading = false; }
        }

        private void UpdateSleepStatus()
        {
            var status = sleepMonitor?.Status;
            string state = status?.State ?? (settings.OyasumiEnabled ? OyasumiSleepState.Waiting : OyasumiSleepState.Disabled);
            bool warning = state == OyasumiSleepState.Error || state == OyasumiSleepState.Unavailable;
            string text = "OyasumiVR · " + (state == OyasumiSleepState.Disabled ? T("連携無効", "Integration disabled")
                : state == OyasumiSleepState.Sleeping ? T("睡眠モード有効 · 睡眠ラベルを自動記録中", "Sleep mode on · recording sleep labels")
                : state == OyasumiSleepState.Awake ? T("睡眠モード無効", "Sleep mode off")
                : state == OyasumiSleepState.Waiting ? T("検出待ち · OyasumiVRのOSCを有効にしてください", "Waiting · enable OSC in OyasumiVR")
                : state == OyasumiSleepState.Unavailable ? T("状態を取得できません · 睡眠は記録しません", "State unavailable · sleep is not recorded")
                : T("連携・保存エラー · 睡眠は記録しません", "Integration/storage error · sleep is not recorded"));
            foreach (var label in new[] { sleepSettingsStatus, oyasumiStatus, sleepManagementConnection }) if (label != null) {
                label.Text = text; label.ToolTip = text + (string.IsNullOrEmpty(status?.Detail) ? "" : "\n" + status.Detail);
                label.SetResourceReference(TextBlock.ForegroundProperty, warning ? "Warning" : state == OyasumiSleepState.Sleeping ? "Accent" : "TextMuted");
            }
            if (sleepManagementConnection != null && sleepStatus != null) {
                sleepManagementConnection.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
                sleepStatus.Visibility = warning ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }
}
