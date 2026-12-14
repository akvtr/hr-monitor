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
                throw Words.Error(advice => new UnauthorizedAccessException(detail + advice), "。Windowsのデバイス利用許可と、他の心拍アプリの接続を確認してください。", ". Check device access permissions in Windows and connections from other heart-rate apps.")
                    .WithLogText(detail + "。Windowsのデバイス利用許可と、他の心拍アプリの接続を確認してください。", (logDetail ?? detail) + ". Check device access permissions in Windows and connections from other heart-rate apps.");
            throw new InvalidOperationException(detail).WithEnglishLogText(logDetail ?? detail);
        }
        public static async Task EnsureAsync(Func<Task<DeviceAccessStatus>> request, Func<Task<GattOpenStatus>> open, Action<LogMessage> log, CancellationToken token)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (open == null) throw new ArgumentNullException(nameof(open));
            token.ThrowIfCancellationRequested();
            var access = await request();
            log?.Invoke(Words.Log("心拍サービスへのアクセス要求: ", "Heart-rate service access request: ") + access.ToString());
            token.ThrowIfCancellationRequested();
            if (access != DeviceAccessStatus.Allowed)
                throw new UnauthorizedAccessException("心拍サービスへのアクセスが許可されませんでした: " + access + "。Windowsのデバイス利用許可と、他の心拍アプリの接続を確認してください。")
                    .WithEnglishLogText("Access to the heart-rate service was not allowed: " + access);
            var status = await open();
            log?.Invoke(Words.Log("心拍サービスの共有オープン: ", "Heart-rate service shared open: ") + status.ToString());
            token.ThrowIfCancellationRequested();
            if (status == GattOpenStatus.AccessDenied)
                throw new UnauthorizedAccessException("心拍サービスを開く権限が拒否されました: AccessDenied。")
                    .WithEnglishLogText("Permission to open the heart-rate service was denied: AccessDenied");
            if (status == GattOpenStatus.SharingViolation)
                throw new UnauthorizedAccessException("心拍サービスが別のアプリに占有されています: SharingViolation。Bekoなどの接続を終了してから再開してください。")
                    .WithEnglishLogText("The heart-rate service is in use by another app: SharingViolation");
            if (status != GattOpenStatus.Success && status != GattOpenStatus.AlreadyOpened)
                throw new InvalidOperationException("心拍サービスを共有モードで開けません: " + status)
                    .WithEnglishLogText("Could not open the heart-rate service in shared mode: " + status);
        }
    }
}
