using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Tasks;

namespace HeartRateMonitor
{
    public sealed class RecordingEngine
    {
        private const int IdleWaitMilliseconds = 30000;
        private const int MinimumWaitMilliseconds = 1;
        private const int DefaultRetentionBatchRows = 5000;
        private const int ExitClearBpm = 0;
        private static readonly TimeSpan DefaultOscRetryDelay = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan MaximumOscRetryDelay = TimeSpan.FromSeconds(60);
        private enum WorkKind { Reading, OscTest, Retention, Configure }
        private sealed class Work
        {
            public WorkKind Kind;
            public Reading Reading;
            public int TestBpm;
            public TaskCompletionSource<bool> Completion;
            public Settings Configuration;
        }
        private readonly BlockingCollection<Work> queue = new BlockingCollection<Work>(4096);
        private readonly Task worker;
        private readonly object stopGate = new object();
        private Task stopping;
        private volatile Settings settings;
        private readonly ReceptionTimer receptionTimer = new ReceptionTimer();
        private bool timeoutSent;
        private Settings timeoutConfiguration;
        private readonly Stopwatch timeoutRetryClock = Stopwatch.StartNew();
        private readonly TimeSpan initialTimeoutRetryDelay;
        private TimeSpan timeoutRetryDelay;
        private TimeSpan? timeoutRetryAt;
        private readonly Action<OscSender, Settings, OscValues> transmit;
        private readonly int retentionBatchRows;
        private TimeSpan nextRetention;
        private bool retentionDeleted;
        private int retentionDeletedReadings;
        private readonly FailureStreak storageFailures = new FailureStreak(), oscFailures = new FailureStreak(), retentionFailures = new FailureStreak();
        private string recordedSession, activeOscEndpoint;
        public event Action<Reading, string, string> Processed;
        public event Action<OscTransmission> Transmitted;
        public event Action<string> Error;
        public event Action<string> OscFailed;
        public event Action RetentionChanged;
        public event Action<LogEntry> Logged;
        public string StartupRetentionError => StartupRetentionFailure?.Message;
        internal Exception StartupRetentionFailure { get; private set; }
        internal int StartupDeletedReadings { get; private set; }
        public RecordingEngine(string database, Settings initial)
            : this(database, initial, TimeSpan.FromMinutes(1)) { }
        internal RecordingEngine(string database, Settings initial, TimeSpan retentionInterval, int retentionBatchRows = DefaultRetentionBatchRows,
            TimeSpan? timeoutRetryDelay = null, Action<OscSender, Settings, OscValues> transmit = null)
        {
            if (retentionInterval <= TimeSpan.Zero || retentionInterval > TimeSpan.FromMinutes(1)) throw new ArgumentOutOfRangeException(nameof(retentionInterval));
            if (retentionBatchRows < 1) throw new ArgumentOutOfRangeException(nameof(retentionBatchRows));
            if (timeoutRetryDelay <= TimeSpan.Zero || timeoutRetryDelay > MaximumOscRetryDelay) throw new ArgumentOutOfRangeException(nameof(timeoutRetryDelay));
            if (initial == null) throw new ArgumentNullException(nameof(initial));
            this.retentionBatchRows = retentionBatchRows;
            initialTimeoutRetryDelay = timeoutRetryDelay ?? DefaultOscRetryDelay;
            this.timeoutRetryDelay = initialTimeoutRetryDelay;
            this.transmit = transmit ?? ((sender, config, values) => sender.Send(config, values));
            settings = initial.Copy();
            settings.Validate();
            var store = new Store(database);
            var retentionClock = Stopwatch.StartNew();
            try { StartupDeletedReadings = DeleteExpired(store); }
            catch (Exception ex) { StartupRetentionFailure = ex; }
            worker = Task.Run(() => RunWorker(store, retentionClock, retentionInterval));
        }
        private void RunWorker(Store store, Stopwatch retentionClock, TimeSpan retentionInterval)
        {
            using (store)
            using (var osc = new OscSender()) {
                nextRetention = retentionInterval;
                while (true) {
                    if (!queue.IsCompleted) CheckOscTimeout(osc);
                    if (retentionClock.Elapsed >= nextRetention) {
                        // One bounded batch per pass: queued readings and OSC run between batches,
                        // so a large cleanup cannot silence the avatar or block other database writers.
                        bool moreExpired = PruneExpiredBatch(store);
                        nextRetention = retentionClock.Elapsed + (moreExpired ? TimeSpan.Zero : retentionInterval);
                    }
                    double remaining = (nextRetention - retentionClock.Elapsed).TotalMilliseconds;
                    Work work;
                    int waitMilliseconds = (int)Math.Ceiling(Math.Max(0, Math.Min(SilenceWaitMilliseconds(), remaining)));
                    if (!queue.TryTake(out work, waitMilliseconds)) {
                        if (queue.IsCompleted) break;
                        continue;
                    }
                    ProcessWork(store, osc, work);
                }
                ClearOscOnExit(osc);
            }
        }
        // The receiver would otherwise show the last heart rate indefinitely. This runs after the
        // queue drains so no reading can overwrite it, and applies in every timeout mode because
        // those modes describe silence while the app is running. It is neither a reading nor a
        // fallback, so it raises no Transmitted event for the closing UI.
        private void ClearOscOnExit(OscSender osc)
        {
            var current = settings;
            if (!current.OscEnabled) return;
            try {
                osc.Send(current, new OscValues(current, ExitClearBpm));
                Log(LogLevel.Debug, LogCategory.Osc, Words.Log("終了時のクリア値をUDPで送信しました", "Exit clear value sent via UDP"));
            }
            catch (Exception ex) { ReportOscFailure(ex); }
        }
        private void ProcessWork(Store store, OscSender osc, Work work)
        {
            switch (work.Kind) {
                case WorkKind.Reading: ProcessReading(store, osc, work.Reading); break;
                case WorkKind.OscTest: ProcessOscTest(osc, work); break;
                case WorkKind.Retention: nextRetention = TimeSpan.Zero; break;
                case WorkKind.Configure: break;
                default: throw new InvalidOperationException("Unknown recording work kind.");
            }
        }
        private void ProcessOscTest(OscSender osc, Work work)
        {
            try {
                Send(osc, work.Configuration, work.TestBpm, true);
                RearmOscTimeout();
                work.Completion.SetResult(true);
            } catch (Exception ex) {
                // A requested test is always logged, even when it repeats a known failure.
                Log(LogLevel.Error, LogCategory.Osc, Words.Log("OSCのテスト送信に失敗しました: ", "OSC test failed: ") + LogText.Message(ex), ex);
                NotifyObservers(OscFailed, handler => handler(ex.Message));
                work.Completion.SetException(ex);
            }
        }
        private void ProcessReading(Store store, OscSender osc, Reading reading)
        {
            RearmOscTimeout();
            string storage = SaveReading(store, reading);
            string sending = SendReading(osc, reading);
            NotifyObservers(Processed, handler => handler(reading, storage, sending));
        }
        private string SaveReading(Store store, Reading reading)
        {
            try {
                store.Add(reading);
                int failures = storageFailures.Reset();
                if (failures > 0) Log(LogLevel.Info, LogCategory.Recording, Words.Log($"保存を再開しました · 保存できなかった通知: {failures}件", $"Saving resumed · notifications that failed to save: {failures}"));
                else if (reading.Session != recordedSession) Log(LogLevel.Info, LogCategory.Recording, Words.Log("記録を開始しました", "Recording started"));
                recordedSession = reading.Session;
                return "saved";
            }
            catch (Exception ex) {
                LogNewFailure(storageFailures, LogCategory.Recording, Words.Log("測定値を保存できません: ", "Could not save a reading: "), ex);
                NotifyObservers(Error, handler => handler(ex.Message), reportErrors: false);
                return ex.Message;
            }
        }
        private void ReportOscFailure(Exception ex)
        {
            LogNewFailure(oscFailures, LogCategory.Osc, Words.Log("OSC送信に失敗しました: ", "OSC transmission failed: "), ex);
            NotifyObservers(OscFailed, handler => handler(ex.Message));
        }
        private void LogNewFailure(FailureStreak failures, LogCategory category, LogMessage description, Exception ex)
        {
            if (failures.Record(ex)) Log(LogLevel.Error, category, description + LogText.Message(ex), ex);
        }
        private void Log(LogLevel level, LogCategory category, LogMessage message, Exception exception = null)
        {
            var entry = new LogEntry(level, category, message, exception);
            NotifyObservers(Logged, handler => handler(entry), reportErrors: false);
        }
        private string SendReading(OscSender osc, Reading reading)
        {
            var current = settings;
            try {
                if (!current.OscEnabled) { activeOscEndpoint = null; return "disabled"; }
                if (reading.Bpm <= 0 || reading.Contact == false) return "waiting";
                Send(osc, current, reading.Bpm, false);
                return "sent";
            } catch (Exception ex) { ReportOscFailure(ex); return "error"; }
        }
        // Returns true when a full batch suggests more expired rows remain.
        private bool PruneExpiredBatch(Store store)
        {
            try {
                var cutoff = CurrentRetentionCutoff();
                if (cutoff.HasValue) {
                    int deleted = store.DeleteBefore(cutoff.Value, retentionBatchRows);
                    retentionDeletedReadings += deleted;
                    retentionDeleted |= deleted > 0 || store.PrunedSleepIntervals > 0;
                    if (deleted == retentionBatchRows) return true;
                }
                if (retentionFailures.Reset() > 0) Log(LogLevel.Info, LogCategory.Recording, Words.Log("期限切れの記録の削除を再開しました", "Deleting expired recordings resumed"));
            }
            catch (Exception ex) {
                LogNewFailure(retentionFailures, LogCategory.Recording, Words.Log("期限切れの記録を削除できません: ", "Could not delete expired recordings: "), ex);
                NotifyObservers(Error, handler => handler(Words.T("古い記録の削除に失敗しました: ", "Could not delete expired recordings: ") + ex.Message), reportErrors: false);
            }
            // Observers reload history, so notify once per cleanup rather than once per batch.
            if (retentionDeleted) {
                Log(LogLevel.Debug, LogCategory.Recording, Words.Log($"期限切れの測定値を削除しました: {retentionDeletedReadings}件", $"Expired readings deleted: {retentionDeletedReadings}"));
                retentionDeleted = false; retentionDeletedReadings = 0;
                NotifyObservers(RetentionChanged, handler => handler());
            }
            return false;
        }
        private long? CurrentRetentionCutoff() => settings.RetentionCutoff(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        private int DeleteExpired(Store store)
        {
            var cutoff = CurrentRetentionCutoff();
            return cutoff.HasValue ? store.DeleteBefore(cutoff.Value) : 0;
        }
        private void CheckOscTimeout(OscSender osc)
        {
            var current = settings;
            var previous = timeoutConfiguration;
            if (previous == null || previous.OscEnabled != current.OscEnabled || previous.OscZeroOnTimeout != current.OscZeroOnTimeout ||
                previous.OscTimeoutSeconds != current.OscTimeoutSeconds || previous.Host != current.Host || previous.Port != current.Port ||
                previous.OscTimeoutInt != current.OscTimeoutInt || previous.OscTimeoutFloat != current.OscTimeoutFloat ||
                previous.IntParameter != current.IntParameter || previous.FloatParameter != current.FloatParameter)
                RearmOscTimeout();
            timeoutConfiguration = current;
            if (!current.OscEnabled || !current.OscZeroOnTimeout || timeoutSent || queue.Count > 0) return;
            if (receptionTimer.ElapsedSeconds < current.OscTimeoutSeconds) return;
            if (timeoutRetryAt.HasValue && timeoutRetryClock.Elapsed < timeoutRetryAt.Value) return;
            // One successful send per silent period; a new reading or relevant configuration change rearms it.
            // Both values are resent after a failure because the Int datagram may have gone out alone.
            try {
                Send(osc, current, 0, false, true);
                timeoutSent = true;
                timeoutRetryAt = null;
            } catch (Exception ex) {
                // Back off so a lasting failure neither spins the worker nor floods the log.
                timeoutRetryAt = timeoutRetryClock.Elapsed + timeoutRetryDelay;
                timeoutRetryDelay = TimeSpan.FromTicks(Math.Min(timeoutRetryDelay.Ticks * 2, MaximumOscRetryDelay.Ticks));
                ReportOscFailure(ex);
            }
        }
        private void RearmOscTimeout()
        {
            timeoutSent = false;
            timeoutRetryAt = null;
            timeoutRetryDelay = initialTimeoutRetryDelay;
        }
        // Sleep until the silence deadline instead of polling. Every event that can move the
        // deadline (a notification, a one-shot test, a configuration change) wakes the queue wait.
        private double SilenceWaitMilliseconds()
        {
            var current = settings;
            if (!current.OscEnabled || !current.OscZeroOnTimeout || timeoutSent) return IdleWaitMilliseconds;
            double remaining = (current.OscTimeoutSeconds - receptionTimer.ElapsedSeconds) * 1000;
            if (timeoutRetryAt.HasValue) remaining = Math.Max(remaining, (timeoutRetryAt.Value - timeoutRetryClock.Elapsed).TotalMilliseconds);
            return Math.Max(MinimumWaitMilliseconds, Math.Min(IdleWaitMilliseconds, remaining));
        }
        private void Send(OscSender sender, Settings config, int bpm, bool test, bool timeout = false)
        {
            if (!config.OscEnabled) throw Words.Error(message => new InvalidOperationException(message), "設定でOSC送信を有効にして保存してください。", "Enable OSC in Settings and save first.");
            var values = new OscValues(config, bpm, timeout);
            transmit(sender, config, values);
            LogTransmission(config.Endpoint, test, timeout);
            var transmission = new OscTransmission { Endpoint = config.Endpoint, IntAddress = values.IntAddress, FloatAddress = values.FloatAddress, Integer = values.Integer, Percent = values.Percent, Test = test, Timeout = timeout };
            NotifyObservers(Transmitted, handler => handler(transmission));
        }
        // Log changes of transmission state rather than every packet.
        private void LogTransmission(string endpoint, bool test, bool timeout)
        {
            if (test) { Log(LogLevel.Info, LogCategory.Osc, Words.Log("OSCのテスト値をUDPで送信しました · ", "OSC test sent via UDP · ") + endpoint); return; }
            int failures = oscFailures.Reset();
            if (failures > 0) Log(LogLevel.Info, LogCategory.Osc, Words.Log($"OSC送信が復旧しました · 失敗: {failures}回", $"OSC transmission recovered · failures: {failures}"));
            if (timeout) {
                Log(LogLevel.Info, LogCategory.Osc, Words.Log("無受信時の代替値をUDPで送信しました · ", "Timeout fallback sent via UDP · ") + endpoint);
                activeOscEndpoint = null;
            } else if (activeOscEndpoint != endpoint) {
                Log(LogLevel.Info, LogCategory.Osc, Words.Log("心拍数のUDP送信を開始しました · ", "Started sending heart rate via UDP · ") + endpoint);
                activeOscEndpoint = endpoint;
            }
        }
        private void NotifyObservers<THandler>(THandler observers, Action<THandler> notify, bool reportErrors = true) where THandler : Delegate
        {
            if (observers == null) return;
            foreach (THandler observer in observers.GetInvocationList()) {
                try { notify(observer); }
                catch (Exception ex) {
                    // Error observers are isolated too; do not recursively report their failures.
                    if (!reportErrors) continue;
                    Log(LogLevel.Error, LogCategory.Recording, Words.Log("通知処理に失敗しました: ", "Notification handler failed: ") + LogText.Message(ex), ex);
                    NotifyObservers(Error, handler => handler(Words.T("通知処理に失敗しました: ", "Notification handler failed: ") + ex.Message), reportErrors: false);
                }
            }
        }
        public Task TestAsync(int bpm)
        {
            if (bpm < 1 || bpm > 65535) throw new ArgumentOutOfRangeException(nameof(bpm));
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = new Work { Kind = WorkKind.OscTest, TestBpm = bpm, Completion = completion, Configuration = settings.Copy() };
            try { if (!queue.TryAdd(work)) completion.SetException(new InvalidOperationException("Queue is full.")); }
            catch (InvalidOperationException ex) { completion.SetException(ex); }
            return completion.Task;
        }
        public void Configure(Settings value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var next = value.Copy();
            next.Validate();
            bool retentionChanged = settings.RetentionDays != next.RetentionDays;
            settings = next;
            // Both work kinds wake the writer. A policy change also prunes expired readings.
            // If the queue is full, its regular deadline still applies within one minute.
            try { queue.TryAdd(new Work { Kind = retentionChanged ? WorkKind.Retention : WorkKind.Configure }); }
            catch (InvalidOperationException) { }
        }
        public void Accept(Reading reading)
        {
            if (reading == null) throw new ArgumentNullException(nameof(reading));
            receptionTimer.Reset();
            try {
                if (queue.TryAdd(new Work { Kind = WorkKind.Reading, Reading = reading.Copy() })) return;
                var message = Words.Log("保存キューが満杯です。この通知は保存できませんでした。", "The recording queue is full. This notification was not saved.");
                Log(LogLevel.Error, LogCategory.Recording, message);
                NotifyObservers(Error, handler => handler(message.Text), reportErrors: false);
            }
            catch (InvalidOperationException) { }
        }
        public Task StopAsync()
        {
            lock (stopGate) {
                if (stopping == null) {
                    queue.CompleteAdding();
                    stopping = DrainAsync();
                }
                return stopping;
            }
        }
        private async Task DrainAsync()
        {
            try { await worker.ConfigureAwait(false); }
            finally { queue.Dispose(); }
        }
    }
}
