using System;
using Windows.Devices.Bluetooth;

namespace HeartRateMonitor
{
    public sealed class DeviceChoice
    {
        internal const string UnnamedSensor = "心拍センサー";
        internal const string UnnamedWindowsSensor = "Windowsの心拍センサー";
        // Other devices often carry their owner's name, so the log names only heart-rate sensors.
        internal LogMessage LogName => Name == UnnamedSensor || Name == UnnamedWindowsSensor ? Words.Log("（名称不明の心拍センサー）", "(unnamed heart-rate sensor)") :
            HasHeartRateService ? Name : Words.Log("（心拍センサーと確認できていない機器）", "(device not confirmed as a heart-rate sensor)");
        public ulong Address { get; set; }
        public string Name { get; set; }
        public bool HasHeartRateService { get; set; }
        public string DeviceId { get; set; }
        public string ServiceId { get; set; }
        public BluetoothAddressType? AddressType { get; set; }
        // Windows device container shared by a paired sensor's endpoint and its service interfaces.
        internal Guid? ContainerId { get; set; }
        // Received in the current scan, so the sensor is on and nearby; a paired or saved entry alone says neither.
        internal bool Advertised { get; set; }
        internal bool Matches(DeviceChoice other)
        {
            return other != null && ((Address != 0 && Address == other.Address) ||
                (!string.IsNullOrEmpty(DeviceId) && DeviceId == other.DeviceId) ||
                (!string.IsNullOrEmpty(ServiceId) && ServiceId == other.ServiceId));
        }
        public override string ToString() => Address == 0 ? Name + Words.T(" · Windows登録済み", " · Registered in Windows") : $"{Name}  ·  {Address:X12}";
    }
}
