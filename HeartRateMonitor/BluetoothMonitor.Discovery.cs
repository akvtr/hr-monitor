using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;

namespace HeartRateMonitor
{
    public sealed partial class BluetoothMonitor
    {
        private const string ServiceContainerIdProperty = "System.Devices.ContainerId";
        private const string EndpointContainerIdProperty = "System.Devices.Aep.ContainerId";
        public async Task<List<DeviceChoice>> ScanAsync(CancellationToken token)
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(token);
            if (adapter == null || !adapter.IsLowEnergySupported) throw new InvalidOperationException("Bluetooth LE対応アダプターが見つかりません。").WithLogText("No Bluetooth LE adapter was found.");
            var found = new Dictionary<ulong, DeviceChoice>();
            Log(LogLevel.Debug, "Scan started: BLE advertisements and devices registered in Windows");
            string stoppedError = null, stoppedLogError = null;
            var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            watcher.Received += (s, e) => {
                string name = e.Advertisement.LocalName;
                bool heart = e.Advertisement.ServiceUuids.Contains(GattServiceUuids.HeartRate);
                if (!heart && string.IsNullOrWhiteSpace(name)) return;
                lock (found) {
                    DeviceChoice existing;
                    found.TryGetValue(e.BluetoothAddress, out existing);
                    found[e.BluetoothAddress] = new DeviceChoice {
                        Address = e.BluetoothAddress,
                        Name = string.IsNullOrWhiteSpace(name) ? (existing?.Name ?? DeviceChoice.UnnamedSensor) : name,
                        HasHeartRateService = heart || existing?.HasHeartRateService == true,
                        AddressType = e.BluetoothAddressType
                    };
                }
            };
            watcher.Stopped += (s, e) => { if (e.Error == BluetoothError.Success) return; stoppedLogError = "Bluetooth scan stopped: " + e.Error; stoppedError = "Bluetooth検索: " + e.Error + "。WindowsのBluetooth設定を確認してください。"; };
            async Task ListenAsync()
            {
                try { watcher.Start(); await Task.Delay(8000, token); }
                finally { watcher.Stop(); }
            }
            // Stop the watcher promptly on cancellation, but observe both searches before returning.
            var registeredTask = RegisteredDevicesAsync(token);
            await Task.WhenAll(ListenAsync(), registeredTask);
            var registered = await registeredTask;
            if (stoppedError != null) Log(LogLevel.Warning, stoppedLogError);
            List<DeviceChoice> results;
            lock (found) {
                foreach (var entry in registered.Where(d => d.Address != 0)) {
                    DeviceChoice advertisement;
                    if (found.TryGetValue(entry.Address, out advertisement)) {
                        entry.HasHeartRateService |= advertisement.HasHeartRateService;
                        entry.AddressType = advertisement.AddressType;
                        if (string.IsNullOrWhiteSpace(entry.Name)) entry.Name = advertisement.Name;
                    }
                    found[entry.Address] = entry;
                }
                results = found.Values.Concat(registered.Where(d => d.Address == 0)).OrderByDescending(d => d.HasHeartRateService).ThenBy(d => d.Name).ToList();
            }
            Log(LogLevel.Debug, DescribeResults(results));
            if (stoppedError != null && results.Count == 0) throw new InvalidOperationException(stoppedError).WithLogText(stoppedLogError);
            return results;
        }
        // Other nearby devices often carry their owner's name, so only heart-rate sensors are named in the log.
        internal static string DescribeResults(List<DeviceChoice> results)
        {
            var sensors = results.Where(d => d.HasHeartRateService).ToList();
            return "Scan results: " + results.Count + " devices, " + sensors.Count + " heart-rate sensors" + string.Concat(sensors.Select(d =>
                "; " + d.LogName + " [registered=" + (!string.IsNullOrEmpty(d.DeviceId) || !string.IsNullOrEmpty(d.ServiceId)) + "]"));
        }
        private async Task<List<DeviceChoice>> RegisteredDevicesAsync(CancellationToken token)
        {
            var results = new List<DeviceChoice>();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(6));
                try {
                    var services = await DeviceInformation.FindAllAsync(GattDeviceService.GetDeviceSelectorFromUuid(GattServiceUuids.HeartRate), new[] { ServiceContainerIdProperty }).AsTask(timeout.Token);
                    foreach (var service in services) results.Add(new DeviceChoice { Name = string.IsNullOrWhiteSpace(service.Name) ? DeviceChoice.UnnamedWindowsSensor : service.Name, ServiceId = service.Id, HasHeartRateService = true, ContainerId = ReadContainerId(service, ServiceContainerIdProperty) });
                    Log(LogLevel.Debug, "Heart-rate services registered in Windows: " + services.Count);
                } catch (Exception ex) { if (token.IsCancellationRequested) return results; Log(LogLevel.Warning, "Could not list heart-rate services: " + LogText.Message(ex), ex); }
                try {
                    var devices = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), new[] { "System.Devices.Aep.DeviceAddress", EndpointContainerIdProperty }, DeviceInformationKind.AssociationEndpoint).AsTask(timeout.Token);
                    foreach (var device in devices) {
                        object raw; ulong address = 0;
                        if (device.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out raw)) ulong.TryParse((raw?.ToString() ?? "").Replace(":", "").Replace("-", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
                        results.Add(new DeviceChoice { Name = device.Name, DeviceId = device.Id, Address = address, ContainerId = ReadContainerId(device, EndpointContainerIdProperty) });
                    }
                    Log(LogLevel.Debug, "BLE devices paired in Windows: " + devices.Count);
                } catch (Exception ex) { if (token.IsCancellationRequested) return results; Log(LogLevel.Warning, "Could not list paired devices: " + LogText.Message(ex), ex); }
            }
            return MergeRegisteredServices(results);
        }
        private static Guid? ReadContainerId(DeviceInformation information, string property)
        {
            object raw;
            return information.Properties.TryGetValue(property, out raw) && raw is Guid container && container != Guid.Empty ? container : (Guid?)null;
        }
        // Windows lists a paired sensor both as a heart-rate service interface (without an address)
        // and as a paired endpoint. Fold the service into its endpoint so one sensor is one candidate
        // and a failing sensor is attempted once per discovery round.
        internal static List<DeviceChoice> MergeRegisteredServices(List<DeviceChoice> registered)
        {
            var endpoints = registered.Where(d => string.IsNullOrEmpty(d.ServiceId) && d.ContainerId.HasValue).ToList();
            var results = new List<DeviceChoice>();
            foreach (var entry in registered) {
                var endpoint = string.IsNullOrEmpty(entry.ServiceId) || !entry.ContainerId.HasValue ? null
                    : endpoints.FirstOrDefault(d => d.ContainerId == entry.ContainerId && string.IsNullOrEmpty(d.ServiceId));
                if (endpoint == null) { results.Add(entry); continue; }
                endpoint.ServiceId = entry.ServiceId;
                endpoint.HasHeartRateService = true;
                if (string.IsNullOrWhiteSpace(endpoint.Name)) endpoint.Name = entry.Name;
            }
            return results;
        }
    }
}
