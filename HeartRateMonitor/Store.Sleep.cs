using System;
using System.Collections.Generic;

namespace HeartRateMonitor
{
    public sealed partial class Store
    {
        internal int PrunedSleepIntervals { get; private set; }
        internal TimeWindow HistoryBounds()
        {
            lock (gate) {
                var readings = Bounds();
                using (var s = new Statement(this, "SELECT (SELECT from_ms FROM sleep_intervals WHERE to_ms>from_ms ORDER BY from_ms LIMIT 1),(SELECT to_ms FROM sleep_intervals WHERE to_ms>from_ms ORDER BY to_ms DESC LIMIT 1);")) {
                    s.Read();
                    if (s.IsNull(0)) return readings;
                    long first = s.Integer(0), last = s.Integer(1);
                    return new TimeWindow(Math.Min(readings?.From ?? first, first), Math.Max(readings?.To ?? last, last));
                }
            }
        }
        internal bool SaveSleepInterval(SleepInterval interval)
        {
            if (interval == null) throw new ArgumentNullException(nameof(interval));
            DateTimeOffset.FromUnixTimeMilliseconds(interval.From); DateTimeOffset.FromUnixTimeMilliseconds(interval.To);
            if (interval.To < interval.From) throw new ArgumentException("Sleep interval end must not precede start.");
            return InTransaction(() => {
                if (interval.Id == 0) {
                    ExecuteChange("INSERT INTO sleep_intervals(from_ms,to_ms) VALUES(?,?);", interval.From, interval.To);
                    interval.Id = LastInsertedId;
                }
                // A removed interval must never be resurrected by a stale tracker object.
                else if (ExecuteChange("UPDATE sleep_intervals SET from_ms=?,to_ms=? WHERE id=?;", interval.From, interval.To, interval.Id) == 0) return false;
                long ongoing = interval.IsOngoing ? 1 : 0;
                ExecuteChange("INSERT OR IGNORE INTO sleep_management(sleep_id,excluded,ongoing) VALUES(?,?,?);", interval.Id, interval.Excluded ? 1 : 0, ongoing);
                ExecuteChange("UPDATE sleep_management SET ongoing=? WHERE sleep_id=?;", ongoing, interval.Id);
                return true;
            });
        }
        public List<SleepInterval> SleepIntervals(long from, long to)
        {
            lock (gate) {
                var result = new List<SleepInterval>();
                using (var s = new Statement(this, "SELECT i.id,i.from_ms,i.to_ms,COALESCE(m.excluded,0),COALESCE(m.ongoing,0) FROM sleep_intervals i LEFT JOIN sleep_management m ON m.sleep_id=i.id WHERE i.from_ms<? AND i.to_ms>? AND i.to_ms>i.from_ms AND ?<? ORDER BY i.from_ms,i.id;", to, from, from, to))
                    while (s.Read())
                        result.Add(new SleepInterval { Id = s.Integer(0), From = s.Integer(1), To = s.Integer(2), Excluded = s.Integer(3) != 0, IsOngoing = s.Integer(4) != 0 });
                return result;
            }
        }
    }
}
