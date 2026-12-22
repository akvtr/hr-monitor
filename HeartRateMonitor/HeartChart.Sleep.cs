using System;
using System.Windows;
using System.Windows.Media;

namespace HeartRateMonitor
{
    public sealed partial class HeartChart
    {
        private void DrawSleepIntervals(DrawingContext dc, double left, double top, double width, double height)
        {
            if (SleepIntervals.Count == 0) return;
            var fill = accent.CloneCurrentValue(); fill.Opacity = 0.08; fill.Freeze();
            var edge = FrozenPen(accent, 2, DashStyles.Dash);
            Brush labelInk = textBrush, labelSurface = surface;
            foreach (var item in SleepIntervals) {
                if (item.From >= To || item.To <= From) continue;
                double start = left + (Math.Max(From, item.From) - From) / (double)Math.Max(1, To - From) * width;
                double end = left + (Math.Min(To, item.To) - From) / (double)Math.Max(1, To - From) * width;
                dc.DrawRectangle(fill, null, new Rect(start, top, Math.Max(1, end - start), height));
                dc.DrawLine(edge, new Point(start, top), new Point(end, top));
                var text = ChartText.Create(this, Words.T("睡眠 · OyasumiVR", "Sleep · OyasumiVR"), 11, labelInk);
                text.MaxTextWidth = Math.Max(1, left + width - start - 4); text.MaxLineCount = 1; text.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawRectangle(labelSurface, null, new Rect(start, top + 1, text.Width + 4, text.Height));
                dc.DrawText(text, new Point(start + 2, top + 1));
            }
        }
    }
}
