using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace HeartRateMonitor
{
    public sealed class App : Application
    {
        [STAThread]
        public static int Main(string[] args)
        {
            StartupOptions options;
            try { options = StartupOptions.Parse(args); }
            catch (Exception ex) {
                if (args != null && args.Contains("--smoke-test")) Console.Error.WriteLine(ex.Message);
                else MessageBox.Show(Words.T("起動できませんでした。\n", "Could not start.\n") + ex.Message, "Heart Rate Monitor", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            bool restart;
            int exitCode = Run(options, out restart);
            // The new process must find the instance mutex gone, so it starts only after Run has disposed it.
            return restart ? Restart(options) : exitCode;
        }

        private static int Restart(StartupOptions options)
        {
            string executable = typeof(App).Assembly.Location;
            try {
                using (Process.Start(new ProcessStartInfo(executable, options.RestartArguments) { UseShellExecute = false })) { }
                return 0;
            } catch (Exception ex) {
                var log = new AppLog(options.DataDirectory);
                log.Add(LogLevel.Error, LogCategory.App, Words.Log("更新後のバージョンを起動できませんでした。", "The updated version could not be started."), ex);
                string advice;
                try {
                    UpdateService.Restore(executable);
                    advice = Words.T("元のバージョンに戻しました。もう一度起動してください。", "The previous version was restored. Start the app again.");
                } catch (Exception restoreError) {
                    log.Add(LogLevel.Error, LogCategory.App, Words.Log("元のバージョンに戻せませんでした。", "The previous version could not be restored."), restoreError);
                    string name = Path.GetFileName(executable), backup = name + UpdateService.BackupSuffix;
                    advice = Words.T($"元のバージョンに戻すには、アプリのフォルダーで「{name}」を削除し、「{backup}」の名前を「{name}」に変更してください。",
                        $"To return to the previous version, delete \"{name}\" in the app folder and rename \"{backup}\" to \"{name}\".");
                }
                MessageBox.Show(Words.T("更新後のバージョンを起動できませんでした。\n", "The updated version could not be started.\n") + ex.Message + "\n\n" + advice, "Heart Rate Monitor", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        private static int Run(StartupOptions options, out bool restart)
        {
            restart = false;
            string data = options.DataDirectory, hash = options.InstanceKey;
            bool created;
            using (var mutex = new Mutex(true, "Local\\HeartRateMonitor-" + hash, out created)) {
                if (!created) {
                    try { if (InstanceNotification.TryRestore(hash)) return 0; }
                    catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
                    MessageBox.Show(Words.T("Heart Rate Monitorは起動済みです。タスクトレイから開いてください。", "Heart Rate Monitor is already running. Open it from the system tray."), "Heart Rate Monitor");
                    return 1;
                }
                var log = new AppLog(data);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => log.Add(LogLevel.Error, LogCategory.App, Words.Log("未処理の例外が発生しました。終了: ", "Unhandled exception; terminating: ") + e.IsTerminating.ToString(), e.ExceptionObject as Exception);
                TaskScheduler.UnobservedTaskException += (s, e) => log.Add(LogLevel.Warning, LogCategory.App, Words.Log("処理されなかったタスクの例外がありました。", "Unobserved task exception."), e.Exception);
                try {
                    using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceNotification.EventName(hash))) {
                        Directory.CreateDirectory(data);
                        var app = new App();
                        var window = new MainWindow(data, log);
                        if (options.SmokeTest) window.EnableSmokeTest(Path.Combine(data, "smoke.png"), options.Compact);
                        app.SessionEnding += (s, e) => window.EndSession();
                        var registration = ThreadPool.RegisterWaitForSingleObject(signal, (s, timedOut) => { if (!window.Dispatcher.HasShutdownStarted) window.Dispatcher.BeginInvoke(new Action(window.RestoreWindow)); }, null, -1, false);
                        try { app.Run(window); } finally { registration.Unregister(null); }
                        restart = window.RestartRequested;
                    }
                    log.Add(LogLevel.Info, LogCategory.App, Words.Log("終了しました。", "Exited."));
                    return 0;
                } catch (Exception ex) {
                    log.Add(LogLevel.Error, LogCategory.App, Words.Log("未処理の例外によりアプリが停止しました。", "The app stopped because of an unhandled exception."), ex);
                    if (options.SmokeTest) {
                        Console.Error.WriteLine(ex.ToString());
                        try { File.WriteAllText(Path.Combine(data, "error.txt"), ex.ToString()); }
                        catch (Exception reportError) { Console.Error.WriteLine(reportError.Message); }
                    }
                    else MessageBox.Show(Words.T("起動できませんでした。\n", "Could not start.\n") + ex.Message, "Heart Rate Monitor", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                } finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
