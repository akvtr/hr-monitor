using System;
using System.Diagnostics;
using System.Threading;

namespace HeartRateMonitor
{
    internal enum RestoreResult { Restored, Closing, Unavailable }

    internal enum InstanceJoin { Restored, Acquired, StillClosing, AlreadyRunning }

    internal static class InstanceNotification
    {
        // The primary must restore its window on its UI thread before it acknowledges, which can be slow while a page loads.
        internal const int RestoreTimeoutMilliseconds = 5000;
        private const int PollMilliseconds = 25;
        // How often a process waiting for a closing primary checks whether another launch has already taken over.
        private const int ClosingPollMilliseconds = 250;

        internal static string EventName(string key) => "Local\\HeartRateMonitor-Show-" + key;
        internal static string AcknowledgedEventName(string key) => "Local\\HeartRateMonitor-Shown-" + key;
        internal static string ClosingEventName(string key) => "Local\\HeartRateMonitor-Closing-" + key;

        internal static RestoreResult TryRestore(string key, int timeoutMilliseconds = RestoreTimeoutMilliseconds)
        {
            if (timeoutMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            // Another process can observe the mutex before the primary publishes its events.
            var elapsed = Stopwatch.StartNew();
            while (true) {
                EventWaitHandle closing = null, acknowledged = null, show = null;
                try {
                    // The primary creates the show event last, so once it opens the other two exist.
                    if (TryOpen(ClosingEventName(key), out closing)) {
                        if (closing.WaitOne(0)) return RestoreResult.Closing;
                        if (TryOpen(AcknowledgedEventName(key), out acknowledged) && TryOpen(EventName(key), out show)) {
                            show.Set();
                            // Holding the closing handle keeps it readable even if the primary disposes its own copy.
                            // No answer is not a failure: the primary acknowledges only once its window runs, and
                            // requests sent together are restored once and acknowledged once. The request stays queued.
                            return WaitHandle.WaitAny(new WaitHandle[] { acknowledged, closing }, Remaining(elapsed, timeoutMilliseconds)) == 1
                                ? RestoreResult.Closing : RestoreResult.Restored;
                        }
                    }
                    // A version before the closing event publishes only the show event, and a current primary
                    // creates closing before show and disposes it after, so show alone means an earlier version.
                    else if (TryOpen(EventName(key), out show)) { show.Set(); return RestoreResult.Restored; }
                } finally { show?.Dispose(); acknowledged?.Dispose(); closing?.Dispose(); }
                int remaining = Remaining(elapsed, timeoutMilliseconds);
                if (remaining <= 0) return RestoreResult.Unavailable;
                Thread.Sleep(Math.Min(PollMilliseconds, remaining));
            }
        }

        // Called by a process that found the instance mutex taken. A primary that is shutting down
        // ignores restore requests, so this process waits for it to exit and then starts itself.
        internal static InstanceJoin Join(Mutex mutex, string key, int shutdownWaitMilliseconds, int restoreTimeoutMilliseconds = RestoreTimeoutMilliseconds)
        {
            var elapsed = Stopwatch.StartNew();
            RestoreResult result = Restore(key, restoreTimeoutMilliseconds);
            while (result == RestoreResult.Closing) {
                int remaining = Remaining(elapsed, shutdownWaitMilliseconds);
                if (Acquire(mutex, Math.Min(ClosingPollMilliseconds, remaining))) return InstanceJoin.Acquired;
                if (remaining <= ClosingPollMilliseconds) return InstanceJoin.StillClosing;
                // Another launch may have taken the mutex and started; ask it to show its window instead.
                result = Restore(key, restoreTimeoutMilliseconds);
            }
            if (result == RestoreResult.Restored) return InstanceJoin.Restored;
            // An unresponsive primary may also have exited just now, so try the mutex once without waiting.
            return Acquire(mutex, 0) ? InstanceJoin.Acquired : InstanceJoin.AlreadyRunning;
        }

        private static RestoreResult Restore(string key, int timeoutMilliseconds)
        {
            try { return TryRestore(key, timeoutMilliseconds); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return RestoreResult.Unavailable; }
        }

        private static bool Acquire(Mutex mutex, int timeoutMilliseconds)
        {
            // An abandoned mutex is still acquired by this wait.
            try { return mutex.WaitOne(timeoutMilliseconds); }
            catch (AbandonedMutexException) { return true; }
        }

        private static bool TryOpen(string name, out EventWaitHandle handle)
        {
            try { handle = EventWaitHandle.OpenExisting(name); return true; }
            catch (WaitHandleCannotBeOpenedException) { handle = null; return false; }
        }

        private static int Remaining(Stopwatch elapsed, int timeoutMilliseconds) => (int)Math.Max(0, timeoutMilliseconds - elapsed.ElapsedMilliseconds);
    }

    // The primary's side of the restore protocol.
    internal sealed class InstanceHost : IDisposable
    {
        private readonly EventWaitHandle closing, acknowledged, show;

        internal InstanceHost(string key)
        {
            closing = new EventWaitHandle(false, EventResetMode.ManualReset, InstanceNotification.ClosingEventName(key));
            acknowledged = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceNotification.AcknowledgedEventName(key));
            show = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceNotification.EventName(key));
            // A previous primary that released the mutex can still hold these events in their old state.
            // Only the mutex owner creates a host, so clearing them is safe. Closing is cleared last, so a
            // request sent once it reads as open is not cleared with the rest.
            show.Reset(); acknowledged.Reset(); closing.Reset();
        }

        internal WaitHandle RestoreRequested => show;
        internal bool IsClosing => closing.WaitOne(0);

        internal void MarkClosing() => closing.Set();

        // Call on the thread that also marks closing, after handling the request, so the answer matches what happened.
        internal void Acknowledge() { if (!IsClosing) acknowledged.Set(); }

        public void Dispose() { show.Dispose(); acknowledged.Dispose(); closing.Dispose(); }
    }
}
