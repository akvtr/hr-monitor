using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace HeartRateMonitor
{
    // Text drawn by the charts, which render their own content instead of using controls.
    internal static class ChartText
    {
        private static readonly Typeface BodyFace = new Typeface("Segoe UI, Yu Gothic UI");

        internal static FormattedText Create(Visual target, string text, double size, Brush brush, Typeface face = null) =>
            new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face ?? BodyFace, size, brush, VisualTreeHelper.GetDpi(target).PixelsPerDip);
    }
}
