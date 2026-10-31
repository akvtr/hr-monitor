using System;

namespace HeartRateMonitor
{
    public sealed class DailyActivity
    {
        public DateTime Date;
        public long Count;
        public static long Midnight(DateTime date, TimeZoneInfo zone) => LocalClock.ToUnixMilliseconds(date.Date, zone);
    }
}
