using System;
using System.Linq;

namespace HeartRateMonitor
{
    internal static class LocalClock
    {
        internal static DateTime FromUnixMilliseconds(long time) => DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime;
        // Convert each wall-clock boundary separately so daylight-saving days need not be 24 hours.
        // A skipped time resolves to the first valid instant; a repeated time to its earlier occurrence.
        internal static long ToUnixMilliseconds(DateTime wallClock, TimeZoneInfo zone)
        {
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            var local = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
            long lastInvalid = local.Ticks;
            // Bracket the first valid time, then refine the final minute without rounding away seconds.
            while (zone.IsInvalidTime(local)) {
                lastInvalid = local.Ticks;
                local = local.AddMinutes(1);
            }
            long firstValid = local.Ticks;
            while (firstValid - lastInvalid > 1) {
                long middle = lastInvalid + (firstValid - lastInvalid) / 2;
                if (zone.IsInvalidTime(new DateTime(middle, DateTimeKind.Unspecified))) lastInvalid = middle;
                else firstValid = middle;
            }
            local = new DateTime(firstValid, DateTimeKind.Unspecified);
            if (zone.IsAmbiguousTime(local)) return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).ToUnixTimeMilliseconds();
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone)).ToUnixTimeMilliseconds();
        }
    }
}
