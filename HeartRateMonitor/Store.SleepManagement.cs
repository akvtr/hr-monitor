using System;
using System.Linq;

namespace HeartRateMonitor
{
    public sealed partial class Store
    {
        // Only the recording owner calls this at startup or when replacing its tracker.
        public void CloseStaleSleepIntervals() => Execute("UPDATE sleep_management SET ongoing=0 WHERE ongoing<>0;");
        public bool SetSleepExcluded(long id, bool excluded)
        {
            lock (gate) {
                using (var s = new Statement(this, "INSERT OR REPLACE INTO sleep_management(sleep_id,excluded,ongoing) SELECT id,?,0 FROM sleep_intervals WHERE id=? AND NOT EXISTS(SELECT 1 FROM sleep_management WHERE sleep_id=? AND ongoing<>0);", excluded ? 1 : 0, id, id)) {
                    s.Run();
                    return ChangedRows != 0;
                }
            }
        }
        // Boundaries are converted separately, preserving actual elapsed time through DST changes.
        public static long SleepDayBoundary(DateTime day, TimeZoneInfo zone, int boundaryHour)
        {
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            if (boundaryHour < 0 || boundaryHour > 23) throw new ArgumentOutOfRangeException(nameof(boundaryHour));
            DateTime local = DateTime.SpecifyKind(day.Date.AddHours(boundaryHour), DateTimeKind.Unspecified);
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
            if (zone.IsAmbiguousTime(local)) return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).ToUnixTimeMilliseconds();
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone)).ToUnixTimeMilliseconds();
        }
    }
}
