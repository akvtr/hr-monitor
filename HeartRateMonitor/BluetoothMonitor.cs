using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace HeartRateMonitor
{
    public sealed partial class BluetoothMonitor : IHeartRateDiscovery
    {
        public event Action<LogMessage> Status;
        public event Action<Reading> Received;
        public event Action<DeviceChoice> Connected;
        public event Action<LogEntry> Logged;
        public event Action<ConnectionUpdate> StateChanged;
        private CancellationTokenSource lifetime;
        private Task running = Task.CompletedTask;
        private readonly ReceptionTimer receptionTimer = new ReceptionTimer();
        private UnauthorizedAccessException accessFailure;
        private int awaitingFirstNotification;
        private readonly FailureStreak notificationFailures = new FailureStreak();
        public bool Active => !running.IsCompleted;

        public void Start(DeviceChoice choice, Func<bool> reconnect)
        {
            if (choice == null) throw new ArgumentNullException(nameof(choice));
            if (reconnect == null) throw new ArgumentNullException(nameof(reconnect));
            if (Active) throw new InvalidOperationException("既に接続処理中です。").WithEnglishLogText("A connection is already in progress.");
            accessFailure = null;
            lifetime?.Dispose(); lifetime = new CancellationTokenSource();
            // Publish the operation before RunAsync can synchronously notify observers.
            var startup = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
            running = startup.Task.Unwrap();
            startup.SetResult(RunAsync(choice, reconnect, lifetime.Token));
        }
        public async Task StopAsync()
        {
            lifetime?.Cancel();
            await running;
        }
        public async Task ConnectOnceAsync(DeviceChoice choice, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Start(choice, () => false);
            using (token.Register(() => lifetime?.Cancel())) await running;
            token.ThrowIfCancellationRequested();
            if (accessFailure != null) throw accessFailure;
        }
        private async Task RunAsync(DeviceChoice choice, Func<bool> reconnect, CancellationToken token)
        {
            string sessionId = Guid.NewGuid().ToString("N");
            // The UI shows lastError, which keeps the message of the exception.
            string lastError = null; LogMessage lastLogError = null;
            var lastProblem = ConnectionProblem.None;
            try {
                do {
                    BluetoothLEDevice device = null; GattDeviceService service = null; GattCharacteristic characteristic = null; GattSession session = null;
                    var stage = Words.Log("機器を開く", "Opening the device");
                    Action<string, string> enter = (japanese, english) => { stage = Words.Log(japanese, english); Log(LogLevel.Debug, stage); };
                    Action<Exception, LogLevel, string, LogMessage> fail = (ex, level, error, logError) => {
                        lastError = error; lastLogError = logError;
                        Log(level, logError, ex);
                        lastProblem = ReportFailure(ex);
                    };
                    Windows.Foundation.TypedEventHandler<GattCharacteristic, GattValueChangedEventArgs> handler = null;
                    try {
                        Status?.Invoke(Words.Log("接続しています · ", "Connecting · ") + choice.LogName);
                        StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Connecting });
                        Log(LogLevel.Debug, Words.Log("接続先: ", "Connection target: ") + choice.LogName + Words.Log(", アドレス=", ", address=") + $"{choice.Address:X12} (" + (choice.AddressType?.ToString() ?? Words.Log("種別不明", "unknown type")) +
                            Words.Log("), 機器ID=", "), device ID=") + (!string.IsNullOrEmpty(choice.DeviceId)).ToString() + Words.Log(", サービスID=", ", service ID=") + (!string.IsNullOrEmpty(choice.ServiceId)).ToString());
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                            timeout.CancelAfter(TimeSpan.FromSeconds(25));
                            if (!string.IsNullOrEmpty(choice.ServiceId)) {
                                enter("登録済み心拍サービスを開く", "Opening the registered heart-rate service");
                                service = await GattDeviceService.FromIdAsync(choice.ServiceId, GattSharingMode.SharedReadAndWrite).AsTask(timeout.Token);
                                if (service == null) throw new InvalidOperationException("登録済み心拍サービスを開けません。").WithEnglishLogText("Could not open the registered heart-rate service.");
                                device = await BluetoothLEDevice.FromIdAsync(service.Session.DeviceId.Id).AsTask(timeout.Token);
                            } else if (!string.IsNullOrEmpty(choice.DeviceId)) {
                                // A device ID also names the local adapter and pairing, so a saved one stops resolving
                                // after the pairing is removed or the adapter is reinstalled; the address still does.
                                // Windows reports that as null or, for some IDs, as an exception.
                                try { device = await BluetoothLEDevice.FromIdAsync(choice.DeviceId).AsTask(timeout.Token); }
                                catch (Exception ex) when (choice.Address != 0 && !(ex is OperationCanceledException) && !(ex is UnauthorizedAccessException)) {
                                    Log(LogLevel.Debug, Words.Log("機器IDで機器を開けません: ", "Could not open the device by its device ID: ") + LogText.Message(ex), ex);
                                }
                                if (device == null && choice.Address != 0) {
                                    enter("機器IDで開けないため、アドレスで機器を開く", "Opening the device by address because its device ID did not resolve");
                                    device = await OpenByAddressAsync(choice, timeout.Token);
                                }
                            } else device = await OpenByAddressAsync(choice, timeout.Token);
                            if (device == null) throw new InvalidOperationException("機器を開けません。電源とBluetoothの利用許可を確認してください。").WithEnglishLogText("Could not open the device. Check its power and the Bluetooth permission.");
                            choice.Address = device.BluetoothAddress; choice.DeviceId = device.DeviceId;
                            if (!string.IsNullOrWhiteSpace(device.Name)) choice.Name = device.Name;
                            enter("接続セッションを確立", "Establishing the connection session");
                            session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId).AsTask(timeout.Token);
                            if (session?.CanMaintainConnection == true) session.MaintainConnection = true;
                            enter("心拍サービスを取得", "Getting the heart-rate service");
                            if (service == null) {
                                var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.HeartRate, BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                                string detail = "心拍サービスに接続できません: " + services.Status + ", 件数=" + services.Services.Count + ", ATT=" + services.ProtocolError;
                                string logDetail = "Could not connect to the heart-rate service: " + services.Status + ", count=" + services.Services.Count + ", ATT=" + services.ProtocolError;
                                GattAccess.EnsureCommunication(services.Status, detail, logDetail);
                                if (services.Services.Count == 0) throw new InvalidOperationException(detail).WithEnglishLogText(logDetail);
                                service = services.Services[0];
                                for (int i = 1; i < services.Services.Count; i++) {
                                    var unused = services.Services[i];
                                    Release(() => unused.Dispose(), Words.Log("使わないサービスの解放", "Releasing an unused service"));
                                }
                            }
                            enter("心拍サービスのアクセス許可・共有オープン", "Requesting access to the heart-rate service");
                            await GattAccess.EnsureAsync(
                                () => service.RequestAccessAsync().AsTask(timeout.Token),
                                () => service.OpenAsync(GattSharingMode.SharedReadAndWrite).AsTask(timeout.Token),
                                message => Log(LogLevel.Debug, message), timeout.Token);
                            enter("心拍通知の特性を取得", "Getting the heart-rate characteristic");
                            var characteristics = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.HeartRateMeasurement, BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                            string characteristicDetail = "心拍通知を取得できません: " + characteristics.Status + ", ATT=" + characteristics.ProtocolError;
                            string characteristicLogDetail = "Could not get the heart-rate characteristic: " + characteristics.Status + ", ATT=" + characteristics.ProtocolError;
                            GattAccess.EnsureCommunication(characteristics.Status, characteristicDetail, characteristicLogDetail);
                            if (characteristics.Characteristics.Count == 0) throw new InvalidOperationException(characteristicDetail).WithEnglishLogText(characteristicLogDetail);
                            characteristic = characteristics.Characteristics[0];
                            // Some sensors do not advertise the service, so it is only confirmed here.
                            choice.HasHeartRateService = true;
                            Interlocked.Exchange(ref awaitingFirstNotification, 1);
                            handler = (s, e) => HandleNotification(e, choice, sessionId, token);
                            characteristic.ValueChanged += handler;
                            enter("心拍通知を有効化", "Enabling heart-rate notifications");
                            var result = await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(timeout.Token);
                            GattAccess.EnsureCommunication(result, "通知を有効にできません: " + result, "Could not enable notifications: " + result);
                        }
                        receptionTimer.Reset();
                        lastError = null; lastLogError = null;
                        lastProblem = ConnectionProblem.None;
                        Status?.Invoke(Words.Log("接続しました · ", "Connected · ") + choice.LogName + Words.Log(" · 心拍通知を待っています", " · Waiting for heart-rate notifications"));
                        Connected?.Invoke(choice);
                        StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.AwaitingData });
                        stage = Words.Log("心拍通知を受信", "Receiving heart-rate notifications");
                        while (!token.IsCancellationRequested) {
                            await Task.Delay(1000, token);
                            if (device.ConnectionStatus == BluetoothConnectionStatus.Disconnected) throw new InvalidOperationException("Bluetooth接続が切れました。").WithEnglishLogText("The Bluetooth connection was lost.");
                            if (receptionTimer.ElapsedSeconds > 20) throw new InvalidOperationException("20秒間通知がありません。装着と電源を確認してください。").WithEnglishLogText("No notifications for 20 seconds.");
                        }
                    } catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                    catch (UnauthorizedAccessException ex) { accessFailure = ex; fail(ex, LogLevel.Error, stage.Japanese + ": " + ex.Message, stage + ": " + LogText.Message(ex)); break; }
                    catch (OperationCanceledException ex) { fail(ex, LogLevel.Warning, stage.Japanese + "でタイムアウトしました。", stage + Words.Log("でタイムアウトしました。", ": timed out")); }
                    catch (Exception ex) { fail(ex, LogLevel.Warning, stage.Japanese + ": " + ex.Message, stage + ": " + LogText.Message(ex)); }
                    finally {
                        Release(() => { if (characteristic != null && handler != null) characteristic.ValueChanged -= handler; }, Words.Log("通知の受信解除", "Removing the notification handler"));
                        Release(() => { if (session?.CanMaintainConnection == true) session.MaintainConnection = false; }, Words.Log("接続維持の解除", "Releasing the maintained connection"));
                        Release(() => session?.Dispose(), Words.Log("セッションの解放", "Releasing the session"));
                        Release(() => service?.Dispose(), Words.Log("サービスの解放", "Releasing the service"));
                        Release(() => device?.Dispose(), Words.Log("機器の解放", "Releasing the device"));
                    }
                    if (!reconnect() || token.IsCancellationRequested) break;
                    Status?.Invoke(lastLogError + Words.Log(" · 5秒後に再接続します", " · Reconnecting in 5 seconds"));
                    StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Retrying, Problem = lastProblem, Detail = lastError });
                    await Task.Delay(5000, token);
                } while (!token.IsCancellationRequested);
            } catch (OperationCanceledException) { }
            finally { Status?.Invoke(token.IsCancellationRequested || lastLogError == null ? Words.Log("停止しました", "Stopped") : Words.Log("停止しました · ", "Stopped · ") + lastLogError); }
        }
        private static Task<BluetoothLEDevice> OpenByAddressAsync(DeviceChoice choice, CancellationToken token) =>
            (choice.AddressType.HasValue ? BluetoothLEDevice.FromBluetoothAddressAsync(choice.Address, choice.AddressType.Value) : BluetoothLEDevice.FromBluetoothAddressAsync(choice.Address)).AsTask(token);
        private void HandleNotification(GattValueChangedEventArgs value, DeviceChoice choice, string sessionId, CancellationToken token)
        {
            if (token.IsCancellationRequested) return;
            try {
                var bytes = new byte[value.CharacteristicValue.Length];
                using (var reader = DataReader.FromBuffer(value.CharacteristicValue)) reader.ReadBytes(bytes);
                var measurement = Measurement.Parse(bytes);
                receptionTimer.Reset();
                notificationFailures.Reset();
                if (Interlocked.Exchange(ref awaitingFirstNotification, 0) == 1) Log(LogLevel.Info, Words.Log("心拍通知を受信しています · ", "Receiving heart-rate notifications · ") + choice.LogName);
                Received?.Invoke(new Reading {
                    UnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Session = sessionId,
                    Device = choice.ToString(), Bpm = measurement.Bpm, Contact = measurement.Contact,
                    Rr = string.Join(";", measurement.RrMilliseconds.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))), Energy = measurement.Energy
                });
            } catch (Exception ex) { if (notificationFailures.Record(ex)) Log(LogLevel.Warning, Words.Log("通知を読み取れません: ", "Could not read a notification: ") + LogText.Message(ex), ex); }
        }
        private void Release(Action cleanup, LogMessage stage)
        {
            try { cleanup(); } catch (Exception ex) { Log(LogLevel.Warning, stage + ": " + LogText.Message(ex), ex); }
        }
        private void Log(LogLevel level, LogMessage message, Exception exception = null) => Logged?.Invoke(new LogEntry(level, LogCategory.Connection, message, exception));
        private ConnectionProblem ReportFailure(Exception ex)
        {
            var problem = ConnectionUpdate.Classify(ex);
            StateChanged?.Invoke(new ConnectionUpdate { Phase = ConnectionPhase.Error, Problem = problem, Detail = ex.Message });
            return problem;
        }
    }
}
