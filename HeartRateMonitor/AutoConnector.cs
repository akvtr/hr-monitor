using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HeartRateMonitor
{
    public interface IHeartRateDiscovery
    {
        event Action<DeviceChoice> Connected;
        Task<List<DeviceChoice>> ScanAsync(CancellationToken token);
        Task ConnectOnceAsync(DeviceChoice choice, CancellationToken token);
    }

    // Orchestrates discovery independently of WinRT, so cancellation and retry behavior are testable.
    public sealed class AutoConnector
    {
        private readonly IHeartRateDiscovery transport;
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private CancellationTokenSource lifetime;
        private Task running = Task.CompletedTask;
        public event Action<LogMessage> Status;
        public event Action<LogEntry> Logged;
        public event Action<List<DeviceChoice>> Discovered;
        public event Action<ConnectionUpdate> StateChanged;
        // A sensor that advertises but cannot be connected to round after round points at the PC's adapter or
        // BLE stack rather than range or power, so the UI switches to the troubleshooting guide at this count.
        internal const int EscalationRounds = 5;
        // Raised with the number of consecutive rounds that reached an advertising sensor without connecting; 0 after a connection.
        internal event Action<int> FailedRoundsChanged;
        public bool Active => !running.IsCompleted;
        public AutoConnector(IHeartRateDiscovery transport, Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            this.transport = transport;
            this.delay = delay ?? ((span, token) => Task.Delay(span, token));
        }

        public static List<DeviceChoice> Candidates(IEnumerable<DeviceChoice> found, ulong preferred)
        {
            return found.Where(d => (d.Address != 0 || !string.IsNullOrEmpty(d.DeviceId) || !string.IsNullOrEmpty(d.ServiceId)) && d.HasHeartRateService)
                .GroupBy(CandidateIdentity).Select(g => g.First())
                .OrderByDescending(d => preferred != 0 && d.Address == preferred)
                .ThenBy(d => d.Address).ToList();
        }
        private static string CandidateIdentity(DeviceChoice choice)
        {
            if (choice.Address != 0) return "address:" + choice.Address;
            if (!string.IsNullOrEmpty(choice.DeviceId)) return "device:" + choice.DeviceId;
            return "service:" + choice.ServiceId;
        }
        private static List<DeviceChoice> SelectCandidates(List<DeviceChoice> found, Settings config, DeviceChoice connected)
        {
            // Once connected, stay on that device until the user stops or chooses another.
            if (connected != null) {
                // The connected choice was found in an earlier scan; only this scan tells whether it still advertises.
                connected.Advertised = found.Any(d => d.Advertised && d.Matches(connected));
                return new List<DeviceChoice> { connected };
            }
            var choices = Candidates(found, config.LastAddress);
            if (!config.LastDeviceVerified || (config.LastAddress == 0 && string.IsNullOrEmpty(config.LastDeviceId))) return choices;

            var saved = new DeviceChoice {
                Address = config.LastAddress, Name = config.LastName, DeviceId = config.LastDeviceId,
                AddressType = config.LastAddressType < 0 ? (Windows.Devices.Bluetooth.BluetoothAddressType?)null : (Windows.Devices.Bluetooth.BluetoothAddressType)config.LastAddressType,
                HasHeartRateService = true
            };
            var previous = found.FirstOrDefault(d => d.Matches(saved)) ?? saved;
            choices.RemoveAll(d => d.Matches(previous));
            choices.Insert(0, previous);
            return choices;
        }
        private async Task<List<DeviceChoice>> DiscoverCandidatesAsync(Func<Settings> settings, DeviceChoice connected, CancellationToken token)
        {
            List<DeviceChoice> found;
            try { found = await transport.ScanAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (UnauthorizedAccessException) { throw; }
            catch (Exception ex) {
                token.ThrowIfCancellationRequested();
                var fallback = SelectCandidates(new List<DeviceChoice>(), settings(), connected);
                if (fallback.Count == 0) throw;
                Log(LogLevel.Warning, Words.Log("検索に失敗しました: ", "Discovery failed: ") + LogText.Message(ex) + Words.Log(" · 前回接続したセンサーへ直接接続します", " · Connecting directly to the verified sensor"), ex);
                return fallback;
            }
            token.ThrowIfCancellationRequested();
            return SelectCandidates(found, settings(), connected);
        }
        public void Start(Func<Settings> settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (Active) return;
            lifetime?.Dispose(); lifetime = new CancellationTokenSource();
            // RunAsync can synchronously notify observers before its first await.
            // Publish the current operation first so reentrant Start/Stop see it.
            var startup = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
            running = startup.Task.Unwrap();
            startup.SetResult(RunAsync(settings, lifetime.Token));
        }
        public async Task StopAsync() { lifetime?.Cancel(); await running; }
        private async Task RunAsync(Func<Settings> settings, CancellationToken token)
        {
            DeviceChoice connected = null;
            int failedRounds = 0;
            bool connectedThisRound = false;
            Action endFailedRounds = () => { if (failedRounds != 0) { failedRounds = 0; FailedRoundsChanged?.Invoke(0); } };
            Action<DeviceChoice> remember = choice => { connected = choice; connectedThisRound = true; endFailedRounds(); };
            transport.Connected += remember;
            try {
                while (!token.IsCancellationRequested) {
                    try {
                        connectedThisRound = false;
                        Status?.Invoke(connected == null ? Words.Log("心拍センサーを検索しています", "Searching for heart-rate sensors") : Words.Log("センサーを再検索しています: ", "Searching again for ") + connected.LogName);
                        StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Searching });
                        var choices = await DiscoverCandidatesAsync(settings, connected, token);
                        Discovered?.Invoke(choices);
                        StateChanged?.Invoke(new ConnectionUpdate { Phase = choices.Count == 0 ? ConnectionPhase.Searching : ConnectionPhase.Detected, Problem = choices.Count == 0 ? ConnectionProblem.NotFound : ConnectionProblem.None });
                        if (choices.Count == 0) Status?.Invoke(Words.Log("心拍センサーが見つかりません · 5秒後に再検索します", "No heart-rate sensor found · Searching again in 5 seconds"));
                        foreach (var choice in choices) {
                            token.ThrowIfCancellationRequested();
                            Status?.Invoke(Words.Log("候補に接続しています: ", "Connecting to candidate ") + choice.LogName);
                            try { await transport.ConnectOnceAsync(choice, token); }
                            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                            catch (UnauthorizedAccessException) { throw; }
                            catch (Exception ex) { token.ThrowIfCancellationRequested(); Log(LogLevel.Warning, choice.LogName + ": " + LogText.Message(ex), ex); }
                            token.ThrowIfCancellationRequested();
                            if (connected != null) {
                                if (!settings().AutoReconnect) { Status?.Invoke(Words.Log("接続が終了しました · 自動再接続は無効です", "Connection ended · Automatic reconnection is off")); return; }
                                Status?.Invoke(Words.Log("接続が切れました · 5秒後に再検索します", "Connection lost · Searching again in 5 seconds"));
                                StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Retrying });
                                break;
                            }
                        }
                        // A round counts once however many candidates failed, and only if one was advertising:
                        // a switched-off saved sensor fails too, but that is not a fault of the PC.
                        // Any other round breaks the run, so only consecutive failures reach the threshold.
                        if (!connectedThisRound && choices.Any(choice => choice.Advertised)) FailedRoundsChanged?.Invoke(++failedRounds);
                        else endFailedRounds();
                    // Windows can finish an outstanding operation with a transport/permission
                    // error after cancellation. That result belongs to the stopped operation.
                    } catch (Exception) when (token.IsCancellationRequested) { break; }
                    catch (UnauthorizedAccessException ex) { Log(LogLevel.Error, Words.Log("自動接続を停止しました: ", "Automatic connection stopped: ") + LogText.Message(ex), ex); StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Error, Problem = ConnectionUpdate.Classify(ex), Detail = ex.Message }); return; }
                    catch (Exception ex) { endFailedRounds(); Log(LogLevel.Warning, Words.Log("自動接続に失敗しました: ", "Automatic connection failed: ") + LogText.Message(ex) + Words.Log(" · 5秒後に再試行します", " · Retrying in 5 seconds"), ex); StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Retrying, Problem = ConnectionUpdate.Classify(ex), Detail = ex.Message }); }
                    await delay(TimeSpan.FromSeconds(5), token);
                }
            } catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { transport.Connected -= remember; }
        }
        private void Log(LogLevel level, LogMessage message, Exception exception) => Logged?.Invoke(new LogEntry(level, LogCategory.Connection, message, exception));
    }
}
