using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;

namespace HeartRateMonitor
{
    public static class GattAccess
    {
        internal static void EnsureCommunication(GattCommunicationStatus status, string detail, string logDetail = null)
        {
            if (status == GattCommunicationStatus.Success) return;
            if (status == GattCommunicationStatus.AccessDenied)
                throw new UnauthorizedAccessException(detail + Words.T("。Windowsのデバイス利用許可と、他の心拍アプリの接続を確認してください。", ". Check device access permissions in Windows and connections from other heart-rate apps."))
                    .WithLogText((logDetail ?? detail) + ". Check device access permissions in Windows and connections from other heart-rate apps.");
            throw new InvalidOperationException(detail).WithLogText(logDetail ?? detail);
        }
        public static async Task EnsureAsync(Func<Task<DeviceAccessStatus>> request, Func<Task<GattOpenStatus>> open, Action<string> log, CancellationToken token)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (open == null) throw new ArgumentNullException(nameof(open));
            token.ThrowIfCancellationRequested();
            var access = await request();
            log?.Invoke("Heart-rate service access request: " + access);
            token.ThrowIfCancellationRequested();
            if (access != DeviceAccessStatus.Allowed)
                throw new UnauthorizedAccessException("心拍サービスへのアクセスが許可されませんでした: " + access + "。Windowsのデバイス利用許可と、他の心拍アプリの接続を確認してください。")
                    .WithLogText("Access to the heart-rate service was not allowed: " + access);
            var status = await open();
            log?.Invoke("Heart-rate service shared open: " + status);
            token.ThrowIfCancellationRequested();
            if (status == GattOpenStatus.AccessDenied)
                throw new UnauthorizedAccessException("心拍サービスを開く権限が拒否されました: AccessDenied。")
                    .WithLogText("Permission to open the heart-rate service was denied: AccessDenied");
            if (status == GattOpenStatus.SharingViolation)
                throw new UnauthorizedAccessException("心拍サービスが別のアプリに占有されています: SharingViolation。Bekoなどの接続を終了してから再開してください。")
                    .WithLogText("The heart-rate service is in use by another app: SharingViolation");
            if (status != GattOpenStatus.Success && status != GattOpenStatus.AlreadyOpened)
                throw new InvalidOperationException("心拍サービスを共有モードで開けません: " + status)
                    .WithLogText("Could not open the heart-rate service in shared mode: " + status);
        }
    }
}
