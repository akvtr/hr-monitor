using System;

namespace HeartRateMonitor
{
    internal static class ChartBuckets
    {
        internal const int MaximumPoints = 14400;
        internal const int DefaultPoints = 400;
        internal const long MinimumGapMilliseconds = 15000;
        private const long MinimumWidthMilliseconds = 1000;

        internal static long Width(long from, long to, int maximumPoints)
        {
            if (maximumPoints < 1 || maximumPoints > MaximumPoints) throw new ArgumentOutOfRangeException(nameof(maximumPoints));
            long span = checked(to - from);
            // Divide before rounding up so a valid interval near Int64.MaxValue cannot overflow.
            long width = span / maximumPoints + (span % maximumPoints > 0 ? 1 : 0);
            return Math.Max(MinimumWidthMilliseconds, width);
        }

        // Longer gaps break the trace instead of bridging time with no samples. Two default
        // buckets of tolerance keep adjacent aggregated points connected in wide windows.
        internal static long GapMilliseconds(long span) => Math.Max(MinimumGapMilliseconds, span / DefaultPoints * 2);
    }
}
