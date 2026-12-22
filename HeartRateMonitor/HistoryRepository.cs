using System;
using System.Collections.Generic;
using System.Linq;

namespace HeartRateMonitor
{
    // Each operation owns its connection so background reads never share a UI-owned Store.
    internal sealed class HistoryRepository
    {
        private readonly string database;

        internal HistoryRepository(string database) { this.database = database; }

        private T WithStore<T>(Func<Store, T> operation)
        {
            using (var store = new Store(database)) return operation(store);
        }
        private T ReadSnapshot<T>(Func<Store, T> read) => WithStore(store => store.ReadSnapshot(() => read(store)));

        internal TimeWindow LoadBounds() => WithStore(store => store.HistoryBounds());

        internal HistoryDetail LoadWindow(TimeWindow range) => ReadSnapshot(store =>
            new HistoryDetail(store.Summary(range.From, range.To), store.Chart(range.From, range.To), store.SleepIntervals(range.From, range.To)));

        internal HistorySummary Summarize(TimeWindow range) => WithStore(store => store.Summary(range.From, range.To));

        internal HistorySleepWindow LoadSleepWindow(TimeWindow range) => ReadSnapshot(store =>
            new HistorySleepWindow(store.HistoryBounds(), store.SleepIntervals(range.From, range.To)));

        internal SleepAnalysis LoadSleepAnalysis(DateTime firstDay, DateTime lastDay, TimeZoneInfo zone, int boundaryHour) =>
            WithStore(store => store.LoadSleepAnalysis(firstDay, lastDay, zone, boundaryHour));

        // Bucketed heart rate per interval id.
        internal Dictionary<long, List<ChartPoint>> LoadSleepTraces(IEnumerable<SleepInterval> intervals, int maximumPoints) =>
            ReadSnapshot(store => intervals.ToDictionary(interval => interval.Id, interval => store.Chart(interval.From, interval.To, maximumPoints)));

        internal bool DeleteSleepInterval(long id) => WithStore(store => store.DeleteSleepInterval(id));

        internal List<DailyActivity> LoadActivity(DateTime month, TimeZoneInfo zone)
        {
            var first = new DateTime(month.Year, month.Month, 1);
            var last = first.AddMonths(1).AddDays(-1);
            return ReadSnapshot(store => store.DailyActivity(first, last, zone));
        }

        internal long Export(string path, TimeWindow range) => WithStore(store => store.Export(path, range.From, range.To));
    }

    internal sealed class HistorySleepWindow
    {
        internal TimeWindow Bounds { get; }
        internal List<SleepInterval> Intervals { get; }
        internal HistorySleepWindow(TimeWindow bounds, List<SleepInterval> intervals) { Bounds = bounds; Intervals = intervals; }
    }

    internal sealed class HistoryDetail
    {
        internal HistorySummary Summary { get; }
        internal List<ChartPoint> Points { get; }
        internal List<SleepInterval> SleepIntervals { get; }

        internal HistoryDetail(HistorySummary summary, List<ChartPoint> points, List<SleepInterval> sleepIntervals = null)
        { Summary = summary; Points = points; SleepIntervals = sleepIntervals ?? new List<SleepInterval>(); }
    }
}
