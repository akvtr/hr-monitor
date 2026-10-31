using System;

namespace HeartRateMonitor
{
    public sealed class DailyActivity
    {
        public DateTime Date;
        public long Count;
        public static long Midnight(DateTime date, TimeZoneInfo zone) => LocalClock.ToUnixMilliseconds(date.Date, zone);
        public static int Level(long count) => count <= 0 ? 0 : count < 600 ? 1 : count < 3600 ? 2 : count < 10800 ? 3 : 4;
    }
}
