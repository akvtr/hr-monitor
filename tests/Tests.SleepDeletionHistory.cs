using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HeartRateMonitor;

internal static partial class Tests
{
    // Holds posted continuations so a test can decide when a stale UI update runs.
    private sealed class HeldSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<KeyValuePair<SendOrPostCallback, object>> posted = new Queue<KeyValuePair<SendOrPostCallback, object>>();
        public override void Post(SendOrPostCallback callback, object state) { lock (posted) posted.Enqueue(new KeyValuePair<SendOrPostCallback, object>(callback, state)); }
        public bool WaitForPost(int timeoutMs)
        {
            var elapsed = Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < timeoutMs) { lock (posted) if (posted.Count > 0) return true; Thread.Sleep(10); }
            return false;
        }
        public void RunPosted()
        {
            while (true) {
                KeyValuePair<SendOrPostCallback, object> next;
                lock (posted) { if (posted.Count == 0) return; next = posted.Dequeue(); }
                next.Key(next.Value);
            }
        }
    }

    private static void TestSleepDeletionDiscardsStaleHistory(string folder)
    {
        RunOnSta(() => {
            string directory = Path.Combine(folder, "sleep-deletion-stale-history");
            new Settings { Language = "en", AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }
                .Save(Path.Combine(directory, "settings.json"));
            const long minute = 60000;
            long sleepStart = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 2L * 24 * 60 * minute) / minute * minute;
            var interval = new SleepInterval { From = sleepStart, To = sleepStart + 5 * minute };
            using (var store = new Store(Path.Combine(directory, "heartrate.db"))) {
                store.SaveSleepInterval(interval);
                // Readings on both sides keep the history bounds unchanged by the deletion.
                store.Add(new Reading { UnixMs = sleepStart - minute, Bpm = 60, Session = "ISOLATED STALE HISTORY TEST" });
                store.Add(new Reading { UnixMs = sleepStart + 20 * minute, Bpm = 62, Session = "ISOLATED STALE HISTORY TEST" });
            }
            var window = new MainWindow(directory);
            try {
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                Func<string, MethodInfo> method = name => typeof(MainWindow).GetMethod(name, members);
                WaitForDispatcherTask((Task)method("RefreshHistory").Invoke(window, new object[] { false }));
                method("MoveHistoryTo").Invoke(window, new object[] { sleepStart + 8 * minute });
                WaitForDispatcherTask((Task)method("LoadHistory").Invoke(window, null));
                var chart = (HeartChart)typeof(MainWindow).GetField("historyChart", members).GetValue(window);
                Check(chart.SleepIntervals.Count == 1, "history shows the sleep label before deletion");

                typeof(MainWindow).GetField("sleepSelectedId", members).SetValue(window, (long?)interval.Id);
                WaitForDispatcherTask((Task)method("RefreshSleepManagement").Invoke(window, null));
                method("RequestSleepLabelDeletion").Invoke(window, null);

                var dispatcherContext = SynchronizationContext.Current;
                var held = new HeldSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(held);
                Task stale;
                try { stale = (Task)method("LoadHistory").Invoke(window, null); }
                finally { SynchronizationContext.SetSynchronizationContext(dispatcherContext); }
                Check(held.WaitForPost(5000), "history read started before deletion finishes reading its snapshot");

                WaitForDispatcherTask((Task)method("ConfirmSleepLabelDeletion").Invoke(window, null));
                using (var store = new Store(Path.Combine(directory, "heartrate.db")))
                    Check(store.SleepIntervals(0, long.MaxValue).Count == 0, "sleep label deletion is persisted");
                Check(chart.SleepIntervals.Count == 0, "history hides the deleted sleep label after deletion");

                held.RunPosted();
                WaitForDispatcherTask(stale);
                Check(chart.SleepIntervals.Count == 0, "a history read started before deletion cannot redraw the deleted sleep label");
                Check(chart.Points.Count > 0, "a history read started before deletion still shows heart-rate readings");
            } finally { window.EndSession(); window.Close(); }
        }, "Sleep deletion stale history verification failed");
    }
}
