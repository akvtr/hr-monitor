using System;
using System.Threading.Tasks;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private void ConfigureChartInteraction(HeartChart chart, bool isHistory)
        {
            chart.ShowDateLabels = isHistory;
            chart.RangeSelectionEnabled = true; chart.ClearSelection();
            if (isHistory) {
                chart.SelectionChanged += UpdateExportButtons;
                chart.PanRequested += PanHistory;
            }
            chart.AnalysisRequested += async range => {
                int revision = chart.SelectionRevision;
                // The selection may change, or the UI may be rebuilt, while the summary loads.
                Func<bool> isCurrent = () => !closing && revision == chart.SelectionRevision && (chart == liveChart || chart == historyChart);
                try {
                    if (!isHistory) { chart.SetSelectionSummary(ChartAnalysis.SummarizeRaw(livePoints, range)); return; }
                    var summary = await Task.Run(() => history.Summarize(range));
                    if (isCurrent()) chart.SetSelectionSummary(summary);
                } catch (Exception ex) {
                    appLog.Add(LogLevel.Error, LogCategory.History, Words.Log("選択した区間を集計できません。", "Could not summarise the selected interval."), ex);
                    if (isCurrent()) chart.SetSelectionSummary(null, ex.Message);
                }
            };
            chart.ZoomRequested += (anchor, delta) => {
                if (isHistory) {
                    ZoomHistory(anchor, delta);
                } else {
                    liveChart.ClearSelection();
                    var domain = new TimeWindow(0, LiveMaximumWidth);
                    var zoom = HistorySelection.Zoom(domain, new TimeWindow(LiveMaximumWidth - liveWidth, LiveMaximumWidth), delta, 1);
                    liveWidth = zoom.To - zoom.From;
                    Tick();
                }
            };
        }
        private void PanHistory(int delta)
        {
            if (historyData == null || delta == 0) return;
            var current = CurrentHistory();
            var moved = HistorySelection.Scroll(HistoryDomain(), current, delta);
            if (moved.From == current.From && moved.To == current.To) return;
            historyWindow = moved; ScheduleHistory();
        }
        private void ZoomHistory(double anchor, int delta)
        {
            if (historyData == null) return;
            var current = CurrentHistory();
            var zoom = HistorySelection.Zoom(HistoryDomain(), current, delta, anchor);
            if (zoom.From == current.From && zoom.To == current.To) return;
            historyWindow = zoom; historyWidth = zoom.To - zoom.From; ScheduleHistory();
        }
    }
}
