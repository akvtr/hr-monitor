using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeartRateMonitor
{
    public sealed partial class HeartChart
    {
        public bool RangeSelectionEnabled;
        public TimeWindow SelectedRange { get; private set; }
        public HistorySummary SelectedSummary { get; private set; }
        public int SelectionRevision { get; private set; }
        public event Action<double, int> ZoomRequested;
        public event Action<int> PanRequested;
        public event Action<TimeWindow> AnalysisRequested;
        public event Action SelectionChanged;
        private readonly DispatcherTimer analysisDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private TimeWindow dragView;
        private Point dragOrigin;
        private bool selecting, selectionMoved;
        private string selectionError;
        private double Fraction(double x) => Math.Max(0, Math.Min(1, (x - PlotLeft) / Math.Max(1, PlotWidth)));
        private static readonly Typeface TagFace = new Typeface("Bahnschrift, Segoe UI");
        private void InitializeInteraction()
        {
            Focusable = true;
            analysisDebounce.Tick += (s, e) => RequestAnalysis();
            Unloaded += (s, e) => analysisDebounce.Stop();
            Loaded += (s, e) => { if (SelectedRange != null && SelectedSummary == null) RequestAnalysis(); };
            PreviewMouseWheel += (s, e) => {
                e.Handled = HandleWheel(Fraction(e.GetPosition(this).X), e.Delta, Keyboard.Modifiers);
            };
            MouseLeftButtonDown += (s, e) => {
                var point = e.GetPosition(this);
                if (!RangeSelectionEnabled || To <= From || point.X < PlotLeft || point.X > PlotLeft + PlotWidth || point.Y < PlotTop || point.Y > PlotBottom) return;
                Focus(); selecting = true; selectionMoved = false; dragOrigin = point; dragView = new TimeWindow(From, To);
                CaptureMouse(); e.Handled = true;
            };
            MouseMove += (s, e) => { if (selecting) UpdateSelection(e.GetPosition(this)); };
            MouseLeftButtonUp += (s, e) => { if (selecting) { UpdateSelection(e.GetPosition(this)); FinishSelection(); e.Handled = true; } };
            LostMouseCapture += (s, e) => { if (selecting) FinishSelection(); };
            MouseRightButtonDown += (s, e) => { if (SelectedRange != null || selecting) { ClearSelection(); e.Handled = true; } };
            KeyDown += (s, e) => { if (e.Key == Key.Escape && (SelectedRange != null || selecting)) { ClearSelection(); e.Handled = true; } };
        }
        internal bool HandleWheel(double anchor, int delta, ModifierKeys modifiers)
        {
            if ((modifiers & ModifierKeys.Control) != 0) {
                if (ZoomRequested == null) return false;
                ClearSelection(); ZoomRequested(anchor, delta);
            } else {
                if (PanRequested == null) return false;
                ClearSelection(); PanRequested(delta);
            }
            return true;
        }
        private void UpdateSelection(Point point)
        {
            if (!selectionMoved && Math.Abs(point.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance) return;
            selectionMoved = true;
            var range = HistorySelection.SelectedInterval(dragView, Fraction(dragOrigin.X), Fraction(point.X));
            if (range == null && SelectedRange == null) return;
            if (range != null && SelectedRange != null && SelectedRange.From == range.From && SelectedRange.To == range.To) return;
            SetSelectionRange(range);
        }
        private void SetSelectionRange(TimeWindow range)
        {
            SelectedRange = range; SelectedSummary = null; selectionError = null; SelectionRevision++;
            SelectionChanged?.Invoke();
            analysisDebounce.Stop(); if (range != null) analysisDebounce.Start();
            AutomationProperties.SetHelpText(this, range != null ? SelectionText()
                : (PanRequested == null ? "" : Words.T("ホイールで前後に移動。", "Wheel to move through time. "))
                    + Words.T("Ctrl＋ホイールで拡大・縮小。ドラッグで区間を選択。Esc・右クリックで選択解除。", "Ctrl+wheel to zoom. Drag to select an interval. Escape or right-click clears it."));
            InvalidateVisual();
        }
        private void FinishSelection()
        {
            selecting = false; ReleaseMouseCapture();
            if (!selectionMoved) ClearSelection(); else RequestAnalysis();
        }
        private void RequestAnalysis()
        {
            analysisDebounce.Stop();
            if (SelectedRange == null) return;
            SelectionRevision++; AnalysisRequested?.Invoke(SelectedRange);
        }
        public void ClearSelection()
        {
            selecting = false; ReleaseMouseCapture(); SetSelectionRange(null);
        }
        public void SetSelectionSummary(HistorySummary summary, string error = null)
        {
            if (SelectedRange == null) return;
            SelectedSummary = summary; selectionError = error;
            AutomationProperties.SetHelpText(this, SelectionText()); InvalidateVisual();
        }
        private string SelectionText()
        {
            var range = SelectedRange;
            if (range == null) return "";
            var startTime = DateTimeOffset.FromUnixTimeMilliseconds(range.From).LocalDateTime;
            var endTime = DateTimeOffset.FromUnixTimeMilliseconds(range.To).LocalDateTime;
            string format = range.To - range.From < 60000 ? "HH:mm:ss.fff" : "HH:mm:ss";
            string title = startTime.ToString(format) + DisplayFormat.RangeSeparator + endTime.ToString(format);
            string date = startTime.Date == endTime.Date ? startTime.ToString("MM/dd", Words.DateCulture) : startTime.ToString("MM/dd", Words.DateCulture) + DisplayFormat.RangeSeparator + endTime.ToString("MM/dd", Words.DateCulture);
            var summary = SelectedSummary;
            string stats = selectionError != null ? Words.T("読込エラー: ", "Read failed: ") + selectionError
                : summary == null ? Words.T("平均を計算中…", "Calculating average…")
                : summary.Count == 0 ? Words.T("この区間に有効な心拍データはありません", "No valid heart-rate samples in this interval")
                : Words.T($"平均 {DisplayFormat.HeartRate(summary.Average)} bpm · 最小 {summary.Min} · 最大 {summary.Max} · {summary.Count:N0}件", $"Avg {DisplayFormat.HeartRate(summary.Average)} bpm · Min {summary.Min} · Max {summary.Max} · {summary.Count:N0} samples");
            return title + "\n" + date + " · " + ChartTime.Duration(range.To - range.From) + "\n" + stats + "\n" + Words.T("Esc・右クリックで解除", "Escape / right-click to clear");
        }
        private void DrawSelection(DrawingContext dc, double left, double top, double width, double height, double min, double max)
        {
            if (SelectedRange == null) return;
            double a = left + Math.Max(0, Math.Min(1, (SelectedRange.From - From) / (double)Math.Max(1, To - From))) * width;
            double b = left + Math.Max(0, Math.Min(1, (SelectedRange.To - From) / (double)Math.Max(1, To - From))) * width;
            var tint = accent.CloneCurrentValue(); tint.Opacity = 0.14; tint.Freeze();
            dc.DrawRectangle(tint, null, new Rect(a, top, Math.Max(1, b - a), height));
            var edge = FrozenPen(accent, 1);
            dc.DrawLine(edge, new Point(a, top), new Point(a, top + height)); dc.DrawLine(edge, new Point(b, top), new Point(b, top + height));
            if (SelectedSummary != null && SelectedSummary.Count > 0 && SelectedSummary.Average >= min && SelectedSummary.Average <= max) {
                double y = top + (max - SelectedSummary.Average) / (max - min) * height;
                dc.DrawLine(FrozenPen(accent, 1.5, DashStyles.Dash), new Point(a, y), new Point(b, y));
            }
            string text = SelectionText();
            var label = ChartText.Create(this, text, 12, textBrush);
            label.MaxTextWidth = Math.Max(40, Math.Min(520, width - 24));
            int headline = text.IndexOf('\n');
            if (headline > 0) { label.SetFontSize(18, 0, headline); label.SetFontWeight(FontWeights.SemiBold, 0, headline); }
            double boxWidth = Math.Min(width - 12, label.Width + 20), boxX = Math.Max(left + 6, Math.Min(left + width - boxWidth - 6, a + 8));
            dc.DrawRoundedRectangle(ThemeBrush("SurfaceRaised", Brushes.White), FrozenPen(accent, 1), new Rect(boxX, top + 6, boxWidth, label.Height + 16), 5, 5);
            dc.DrawText(label, new Point(boxX + 10, top + 14));
            Func<string, FormattedText> tag = value => ChartText.Create(this, value, 13, accent, TagFace);
            string startTime = ClockTime(SelectedRange.From), endTime = ClockTime(SelectedRange.To);
            double tagY = top + height + (ShowDateLabels ? 52 : 34);
            var startTag = tag(startTime); var endTag = tag(endTime);
            if (b - a >= startTag.Width + endTag.Width + 16) {
                dc.DrawText(startTag, new Point(a, tagY)); dc.DrawText(endTag, new Point(b - endTag.Width, tagY));
            } else {
                var pair = tag(startTime + DisplayFormat.RangeSeparator + endTime);
                dc.DrawText(pair, new Point(Math.Max(left, Math.Min(left + width - pair.Width, (a + b - pair.Width) / 2)), tagY));
            }
        }
        private static string ClockTime(long time) => DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime.ToString("HH:mm:ss");
    }
}
