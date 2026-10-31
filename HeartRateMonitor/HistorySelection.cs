using System;

namespace HeartRateMonitor
{
    public static class HistorySelection
    {
        public const long MinimumWidth = 60000;
        public static TimeWindow Zoom(TimeWindow domain, TimeWindow selection, int wheelDelta, double anchor)
        {
            selection = Clamp(domain, selection);
            anchor = Math.Max(0, Math.Min(1, anchor));
            long oldWidth = selection.To - selection.From;
            double proposed = oldWidth * Math.Pow(0.8, wheelDelta / 120.0);
            long width = (long)Math.Round(Math.Min(domain.To - domain.From, Math.Max(Math.Min(MinimumWidth, domain.To - domain.From), proposed)));
            long from = selection.From + (long)Math.Round((oldWidth - width) * anchor);
            return Clamp(domain, new TimeWindow(from, from + width));
        }
        public static TimeWindow Scroll(TimeWindow domain, TimeWindow selection, int wheelDelta)
        {
            selection = Clamp(domain, selection);
            // One wheel notch moves by a tenth of the visible duration; positive goes earlier.
            long shift = (long)Math.Round(-(selection.To - selection.From) * (wheelDelta / 120.0) / 10);
            return Move(domain, selection, shift);
        }
        public static TimeWindow SelectedInterval(TimeWindow view, double start, double end)
        {
            start = Math.Max(0, Math.Min(1, start)); end = Math.Max(0, Math.Min(1, end));
            long from = view.From + (long)((view.To - view.From) * Math.Min(start, end));
            long to = view.From + (long)((view.To - view.From) * Math.Max(start, end));
            return to > from ? new TimeWindow(from, to) : null;
        }
        public static TimeWindow Clamp(TimeWindow domain, TimeWindow selection)
        {
            long width = Math.Min(domain.To - domain.From, Math.Max(MinimumWidth, selection.To - selection.From));
            long from = Math.Max(domain.From, Math.Min(domain.To - width, selection.From));
            return new TimeWindow(from, from + width);
        }
        public static TimeWindow Move(TimeWindow domain, TimeWindow selection, long delta)
        {
            selection = Clamp(domain, selection);
            long width = selection.To - selection.From;
            // Bound the shift before adding it so extreme deltas cannot wrap the timestamp.
            long shift = Math.Max(domain.From - selection.From, Math.Min(domain.To - width - selection.From, delta));
            long from = selection.From + shift;
            return new TimeWindow(from, from + width);
        }
    }
}
