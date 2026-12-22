using System;
using System.Globalization;

namespace HeartRateMonitor
{
    public static class Words
    {
        public static string Language = "ja";
        public static string T(string japanese, string english) => Language == "en" ? english : japanese;
        internal static LogMessage Log(string japanese, string english) => new LogMessage(japanese, english);
        // The message keeps the display language of its creation for the UI; the log needs both languages.
        internal static TException Error<TException>(Func<string, TException> create, string japanese, string english) where TException : Exception =>
            create(T(japanese, english)).WithLogText(japanese, english);
        // For a value the user entered or saved that cannot be used.
        internal static ArgumentException InvalidInput(string japanese, string english) => Error(message => new ArgumentException(message), japanese, english);
        // Dates follow the Gregorian yyyy/MM/dd inputs; OS calendars such as UmAlQura cannot format every accepted date.
        public static CultureInfo DateCulture => CultureInfo.GetCultureInfo(Language == "en" ? "en-US" : "ja-JP");
    }
    public enum ConnectionPhase { Stopped, Searching, Detected, Connecting, AwaitingData, Receiving, NoSignal, Retrying, Error }
    public enum ConnectionProblem { None, NotFound, Adapter, Permission, Busy, Unreachable, Timeout, NoData, OpenFailed, Other }
    public sealed class ConnectionUpdate
    {
        internal const string TroubleshootingUrl = "https://alp.al/works/hr-monitor/troubleshooting";
        public ConnectionPhase Phase;
        public ConnectionProblem Problem;
        public string Detail;
        public static ConnectionProblem Classify(Exception error)
        {
            var text = error?.Message ?? "";
            if (text.Contains("SharingViolation")) return ConnectionProblem.Busy;
            if (error is UnauthorizedAccessException || text.Contains("AccessDenied") || text.Contains("DeniedBy")) return ConnectionProblem.Permission;
            if (text.Contains("Unreachable")) return ConnectionProblem.Unreachable;
            if (error is OperationCanceledException || error is TimeoutException || text.Contains("タイムアウト")) return ConnectionProblem.Timeout;
            if (text.Contains("アダプター")) return ConnectionProblem.Adapter;
            if (text.Contains("20秒")) return ConnectionProblem.NoData;
            if (text.Contains("機器を開けません") || text.Contains("登録済み心拍サービスを開けません")) return ConnectionProblem.OpenFailed;
            return ConnectionProblem.Other;
        }
        public static string Name(ConnectionPhase phase) => LogName(phase).Text;
        internal static LogMessage LogName(ConnectionPhase phase)
        {
            switch (phase) {
                case ConnectionPhase.Searching: return Words.Log("検索中", "Searching");
                case ConnectionPhase.Detected: return Words.Log("センサー検出", "Sensor found");
                case ConnectionPhase.Connecting: return Words.Log("接続中", "Connecting");
                case ConnectionPhase.AwaitingData: return Words.Log("接続済み・受信待ち", "Connected · awaiting data");
                case ConnectionPhase.Receiving: return Words.Log("心拍受信中", "Receiving heart rate");
                case ConnectionPhase.NoSignal: return Words.Log("心拍信号なし", "No heart-rate signal");
                case ConnectionPhase.Retrying: return Words.Log("再接続待ち", "Waiting to reconnect");
                case ConnectionPhase.Error: return Words.Log("接続を確認してください", "Connection needs attention");
                default: return Words.Log("停止中", "Stopped");
            }
        }
        internal static LogMessage LogName(ConnectionProblem problem)
        {
            switch (problem) {
                case ConnectionProblem.None: return Words.Log("問題なし", "None");
                case ConnectionProblem.NotFound: return Words.Log("センサーが見つからない", "NotFound");
                case ConnectionProblem.Adapter: return Words.Log("Bluetoothアダプターの問題", "Adapter");
                case ConnectionProblem.Permission: return Words.Log("利用許可の問題", "Permission");
                case ConnectionProblem.Busy: return Words.Log("別のアプリが使用中", "Busy");
                case ConnectionProblem.Unreachable: return Words.Log("センサーに通信できない", "Unreachable");
                case ConnectionProblem.Timeout: return Words.Log("時間切れ", "Timeout");
                case ConnectionProblem.NoData: return Words.Log("心拍通知なし", "NoData");
                case ConnectionProblem.OpenFailed: return Words.Log("機器を開けない", "OpenFailed");
                default: return Words.Log("その他", "Other");
            }
        }
        public static string Advice(ConnectionProblem problem)
        {
            switch (problem) {
                case ConnectionProblem.NotFound: return Words.T("センサーを装着して電源を入れてください。見つかるまで再検索します。", "Wear and turn on your sensor. Discovery will continue automatically.");
                case ConnectionProblem.Adapter: return Words.T("WindowsのBluetoothを有効にし、BLE対応アダプターを確認してください。", "Enable Bluetooth in Windows and check your BLE adapter.");
                case ConnectionProblem.Permission: return Words.T("Windowsでのデバイス利用許可を確認してください。他の心拍アプリも終了し、再接続してください。", "Check device access permissions in Windows. Exit other heart-rate apps, then reconnect.");
                case ConnectionProblem.Busy: return Words.T("別のアプリが機器を使用しています。Bekoなどをタスクトレイから終了して再接続してください。", "Another app is using the sensor. Exit apps such as Beko from the system tray, then reconnect.");
                case ConnectionProblem.Unreachable: return Words.T("機器に通信できません。電源・距離を確認し、スマホなど別の接続を切ってください。", "The sensor is unreachable. Check power and range, and disconnect it from other devices.");
                case ConnectionProblem.Timeout: return Words.T("接続が時間切れになりました。センサーを近づけ、別アプリの接続を終了してください。", "The connection timed out. Move the sensor closer and disconnect other apps.");
                case ConnectionProblem.NoData: return Words.T("心拍通知が途絶えました。装着とセンサーの電源を確認してください。", "Heart-rate notifications stopped. Check skin contact and sensor power.");
                case ConnectionProblem.OpenFailed: return Words.T("Windowsが機器を開けませんでした。センサーの電源を入れたまま、検索で見つかるまで待ってください。", "Windows could not open the sensor. Keep it on and wait until a scan finds it.");
                case ConnectionProblem.Other: return Words.T("接続ログで失敗した段階を確認できます。再接続を試してください。", "The connection log contains the failed step. Try reconnecting.");
                default: return Words.T("センサーの電源を入れると自動で接続します。", "Turn on your sensor to connect automatically.");
            }
        }
    }
}
