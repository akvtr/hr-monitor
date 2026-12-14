using System;
using System.Collections.Generic;
using System.IO;

namespace HeartRateMonitor
{
    // Windows 10+ ships the SQLite C API in winsqlite3.dll. All parameters are bound.
    public sealed partial class Store : IDisposable
    {
        private const string ValidReadingCondition = "bpm>0 AND (contact IS NULL OR contact=1)";
        private const int UnlimitedRows = -1;
        // Every open applies these, so each statement must be safe against existing user databases.
        private static readonly string[] Schema = {
            "PRAGMA journal_mode=WAL;",
            "PRAGMA synchronous=FULL;",
            "CREATE TABLE IF NOT EXISTS readings (id INTEGER PRIMARY KEY AUTOINCREMENT, utc_ms INTEGER NOT NULL, session TEXT NOT NULL, device TEXT NOT NULL, bpm INTEGER NOT NULL, contact INTEGER, rr_ms TEXT NOT NULL, energy INTEGER);",
            "CREATE INDEX IF NOT EXISTS readings_time ON readings(utc_ms);",
            // Lets statistics, charts and the calendar read valid samples without visiting each table row.
            // The first open of an existing database builds it once; later opens find it immediately.
            "CREATE INDEX IF NOT EXISTS readings_valid_time ON readings(utc_ms,bpm) WHERE " + ValidReadingCondition + ";",
            "CREATE TABLE IF NOT EXISTS sleep_intervals (id INTEGER PRIMARY KEY AUTOINCREMENT, from_ms INTEGER NOT NULL, to_ms INTEGER NOT NULL CHECK(to_ms>=from_ms));",
            "CREATE INDEX IF NOT EXISTS sleep_intervals_end ON sleep_intervals(to_ms);",
            "CREATE INDEX IF NOT EXISTS sleep_intervals_start ON sleep_intervals(from_ms) WHERE to_ms>from_ms;",
            "CREATE TABLE IF NOT EXISTS sleep_management(sleep_id INTEGER PRIMARY KEY,excluded INTEGER NOT NULL DEFAULT 0,ongoing INTEGER NOT NULL DEFAULT 0);",
            "CREATE TRIGGER IF NOT EXISTS sleep_management_cleanup AFTER DELETE ON sleep_intervals BEGIN DELETE FROM sleep_management WHERE sleep_id=OLD.id; END;"
        };
        private readonly string databasePath;
        private readonly object gate = new object();
        public Store(string path)
        {
            databasePath = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath));
            try {
                OpenDatabase();
                foreach (string statement in Schema) Execute(statement);
            } catch { Dispose(); throw; }
        }
        // Keep related history queries consistent while other connections record or prune data.
        internal T ReadSnapshot<T>(Func<T> read) => InTransaction(read);
        private T InTransaction<T>(Func<T> body)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            lock (gate) {
                // Nested work joins the outer transaction, which keeps the rollback responsibility.
                if (InsideTransaction) return body();
                Execute("BEGIN;");
                try {
                    T result = body();
                    Execute("COMMIT;");
                    return result;
                } catch (Exception failure) {
                    try { RollbackActiveTransaction(); }
                    catch (Exception rollbackError) {
                        throw Words.Error(message => new AggregateException(message, failure, rollbackError), "データベース処理とロールバックに失敗しました。", "The database operation and its rollback both failed.");
                    }
                    throw;
                }
            }
        }
        public void Add(Reading row)
        {
            if (row == null) throw new ArgumentNullException(nameof(row));
            lock (gate) {
                using (var s = new Statement(this, "INSERT INTO readings(utc_ms,session,device,bpm,contact,rr_ms,energy) VALUES(?,?,?,?,?,?,?);")) {
                    s.Bind(1, row.UnixMs); s.Bind(2, row.Session); s.Bind(3, row.Device); s.Bind(4, row.Bpm);
                    if (row.Contact.HasValue) s.Bind(5, row.Contact.Value ? 1 : 0);
                    s.Bind(6, row.Rr); if (row.Energy.HasValue) s.Bind(7, row.Energy.Value);
                    s.Run();
                    row.Id = LastInsertedId;
                }
            }
        }
        public int DeleteBefore(long utcMs) => DeleteBefore(utcMs, UnlimitedRows);
        // Deletes the oldest expired readings first. A bounded count keeps each write transaction short.
        internal int DeleteBefore(long utcMs, int maximumRows)
        {
            return InTransaction(() => {
                using (var prune = new Statement(this, "DELETE FROM sleep_intervals WHERE to_ms<=?;", utcMs)) {
                    prune.Run();
                    PrunedSleepIntervals = ChangedRows;
                }
                using (var s = new Statement(this, "DELETE FROM readings WHERE id IN (SELECT id FROM readings WHERE utc_ms<? ORDER BY utc_ms,id LIMIT ?);", utcMs, maximumRows)) {
                    s.Run();
                    return ChangedRows;
                }
            });
        }
        private static Reading Row(Statement s) => new Reading {
            Id = s.Integer(0), UnixMs = s.Integer(1), Session = s.Text(2), Device = s.Text(3), Bpm = (int)s.Integer(4),
            Contact = s.IsNull(5) ? (bool?)null : s.Integer(5) != 0,
            Rr = s.Text(6), Energy = s.IsNull(7) ? (int?)null : (int)s.Integer(7)
        };
        public List<Reading> Query(long from, long to, int limit = 1000)
        {
            if (limit < 0) throw new ArgumentOutOfRangeException(nameof(limit));
            lock (gate) {
                var result = new List<Reading>();
                using (var s = new Statement(this, "SELECT id,utc_ms,session,device,bpm,contact,rr_ms,energy FROM readings WHERE utc_ms>=? AND utc_ms<? ORDER BY utc_ms DESC,id DESC LIMIT ?;", from, to, limit))
                    while (s.Read()) result.Add(Row(s));
                return result;
            }
        }
        public HistorySummary Summary(long from, long to)
        {
            lock (gate) {
                using (var s = new Statement(this, "SELECT COUNT(*),MIN(bpm),AVG(bpm),MAX(bpm) FROM readings WHERE utc_ms>=? AND utc_ms<? AND " + ValidReadingCondition + ";", from, to)) {
                    s.Read();
                    return new HistorySummary { Count = s.Integer(0), Min = (int)s.Integer(1), Average = s.Real(2), Max = (int)s.Integer(3) };
                }
            }
        }
        public List<DailyActivity> DailyActivity(DateTime firstDay, DateTime lastDay, TimeZoneInfo zone)
        {
            firstDay = firstDay.Date; lastDay = lastDay.Date;
            if (lastDay < firstDay || (lastDay - firstDay).Days > 366) throw new ArgumentOutOfRangeException(nameof(lastDay));
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            lock (gate) {
                var result = new List<DailyActivity>();
                using (var s = new Statement(this, "SELECT COUNT(*) FROM readings WHERE utc_ms>=? AND utc_ms<? AND " + ValidReadingCondition + ";")) {
                    long from = HeartRateMonitor.DailyActivity.Midnight(firstDay, zone);
                    for (var date = firstDay; date <= lastDay; date = date.AddDays(1)) {
                        long to = HeartRateMonitor.DailyActivity.Midnight(date.AddDays(1), zone);
                        s.Bind(1, from); s.Bind(2, to);
                        s.Read();
                        result.Add(new DailyActivity { Date = date, Count = s.Integer(0) });
                        s.Reset();
                        from = to;
                    }
                }
                return result;
            }
        }
        public TimeWindow Bounds()
        {
            lock (gate) {
                // Read both ends of readings_time instead of aggregating every indexed row.
                using (var s = new Statement(this, "SELECT (SELECT utc_ms FROM readings ORDER BY utc_ms LIMIT 1),(SELECT utc_ms FROM readings ORDER BY utc_ms DESC LIMIT 1);")) {
                    s.Read();
                    return s.IsNull(0) ? null : new TimeWindow(s.Integer(0), s.Integer(1) + 1);
                }
            }
        }
        public List<ChartPoint> Chart(long from, long to, int maximumPoints = ChartBuckets.DefaultPoints)
        {
            long bucket = ChartBuckets.Width(from, to, maximumPoints);
            return InTransaction(() => {
                var points = new List<ChartPoint>();
                // One indexed range per bucket reads rows in time order. A single GROUP BY on the
                // computed bucket would first sort every row in the window through a temporary B-tree.
                using (var s = new Statement(this, "SELECT MIN(utc_ms),AVG(bpm),MIN(bpm),MAX(bpm) FROM readings WHERE utc_ms>=? AND utc_ms<? AND " + ValidReadingCondition + ";")) {
                    for (long start = from; start < to;) {
                        // Compare the remaining span first so a bucket near Int64.MaxValue cannot overflow.
                        long end = to - start <= bucket ? to : start + bucket;
                        s.Bind(1, start); s.Bind(2, end);
                        s.Read();
                        if (!s.IsNull(0)) points.Add(new ChartPoint { UnixMs = s.Integer(0), Bpm = s.Real(1), Min = s.Real(2), Max = s.Real(3) });
                        s.Reset();
                        start = end;
                    }
                }
                return points;
            });
        }
    }
}
