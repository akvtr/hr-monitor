using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HeartRateMonitor;

internal static partial class Tests
{
    private static string ReadLogs(string directory) =>
        string.Concat(Directory.GetFiles(Path.Combine(directory, "logs"), "app-*.log").Select(File.ReadAllText));

    private static void AddInfo(AppLog log, string message) => log.Add(LogLevel.Info, LogCategory.App, message);

    private static Exception Thrown(Exception error)
    {
        try { throw error; }
        catch (Exception ex) { return ex; }
    }

    private static void TestAppLog(string folder)
    {
        string directory = Path.Combine(folder, "app-log");
        var time = new DateTimeOffset(2026, 12, 14, 9, 8, 7, 6, TimeSpan.FromHours(9));
        Func<DateTimeOffset> clock = () => time;
        var log = new AppLog(directory, clock);
        Check(!Directory.Exists(log.Folder), "creating a log performs no file access");
        AddInfo(log, "first");
        string path = Path.Combine(directory, "logs", "app-2026-12-14.log");
        Check(File.ReadAllLines(path).Single() == "2026-12-14 09:08:07.006 +09:00 [INFO] [App] first", "log entries contain the time with its offset, level, category and message");
        Check(File.ReadAllBytes(path).Take(3).SequenceEqual(new UTF8Encoding(true).GetPreamble()), "new log files start with a UTF-8 byte order mark");

        AddInfo(new AppLog(directory, clock), "after restart");
        string[] lines = File.ReadAllLines(path);
        Check(lines.Length == 2 && lines[0].EndsWith("first") && lines[1].EndsWith("after restart"), "a restart appends to the log instead of overwriting the previous session");

        log.Add(LogLevel.Error, LogCategory.Recording, "one\r\ntwo\0", Thrown(new InvalidOperationException("OUTER", new TimeoutException("INNER"))));
        lines = File.ReadAllLines(path).Skip(2).ToArray();
        Check(lines[0].EndsWith("[ERROR] [Recording] one  two "), "log messages stay on one line without control characters");
        Check(lines.Length > 3 && lines.Skip(1).All(line => line.StartsWith("    ")) && lines[1].Contains("HRESULT 0x80131509"), "exception details are indented below their entry and include the HRESULT");
        string detail = string.Join("\n", lines);
        Check(detail.Contains("System.InvalidOperationException: OUTER") && detail.Contains("System.TimeoutException: INNER") && detail.Contains("Thrown("), "exception details keep the type, inner exception and stack trace");
        log.Add(LogLevel.Debug, LogCategory.App, null);
        Check(File.ReadAllLines(path).Last().EndsWith("[DEBUG] [App] "), "debug entries are always written and a missing message is accepted");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) {
            AddInfo(log, "while locked");
            Check(log.WriteError != null, "a failed log write reports the error");
        }
        AddInfo(log, "recovered");
        lines = File.ReadAllLines(path);
        Check(log.WriteError == null && lines[lines.Length - 2].EndsWith("while locked") && lines[lines.Length - 1].EndsWith("recovered"), "entries retained during a storage failure are written once, in order, after recovery");

        string blocked = Path.Combine(folder, "blocked-log");
        File.WriteAllText(blocked, "");
        var bounded = new AppLog(blocked, clock);
        for (int i = 0; i < 251; i++) AddInfo(bounded, "entry-" + i.ToString("D3"));
        Check(bounded.WriteError != null, "unavailable log storage is reported");
        File.Delete(blocked);
        AddInfo(bounded, "storage restored");
        lines = File.ReadAllLines(Path.Combine(bounded.Folder, "app-2026-12-14.log"));
        Check(bounded.WriteError == null && lines.Length == 250 && lines[0].EndsWith("entry-002") && lines[248].EndsWith("entry-250") && lines[249].EndsWith("storage restored"),
            "logging resumes with exactly the newest 250 entries and clears the error after storage returns");
    }

    private static void TestAppLogFiles(string folder)
    {
        const int fileLimit = 1000, totalLimit = 3000;
        string directory = Path.Combine(folder, "app-log-files"), logs = Path.Combine(directory, "logs");
        Directory.CreateDirectory(logs);
        var time = new DateTimeOffset(2026, 12, 14, 23, 59, 0, TimeSpan.Zero);
        Func<string[]> names = () => Directory.GetFiles(logs).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        foreach (string name in new[] { "app-2026-11-30.log", "app-2026-12-01.log", "app-2026-13-99.log", "app-notes.log", "other.log" })
            File.WriteAllText(Path.Combine(logs, name), "x");
        var log = new AppLog(directory, () => time, fileLimit, totalLimit);
        AddInfo(log, "day one");
        Check(names().SequenceEqual(new[] { "app-2026-12-01.log", "app-2026-12-14.log", "app-2026-13-99.log", "app-notes.log", "other.log" }),
            "startup deletes only its own logs older than 14 days and leaves unrelated files");
        time = time.AddMinutes(2);
        AddInfo(log, "day two");
        Check(File.ReadAllText(Path.Combine(logs, "app-2026-12-15.log")).Contains("day two") && !File.ReadAllText(Path.Combine(logs, "app-2026-12-14.log")).Contains("day two"),
            "entries move to a new file when the date changes");
        Check(!names().Contains("app-2026-12-01.log"), "a date change deletes the log that became older than 14 days");

        string padding = new string('p', 300);
        for (int i = 0; i < 40; i++) AddInfo(log, "n" + i + " " + padding);
        var files = new DirectoryInfo(logs).GetFiles("app-2026-12-1*.log");
        Check(files.All(file => file.Length <= fileLimit) && files.Length > 1, "a full daily log continues in numbered files within the size limit");
        Check(files.Sum(file => file.Length) <= totalLimit, "numbered files keep the total log size within its limit");
        string remaining = string.Concat(files.Select(file => File.ReadAllText(file.FullName)));
        Check(remaining.Contains("n39 ") && !remaining.Contains("n0 ") && !File.Exists(Path.Combine(logs, "app-2026-12-14.log")), "the size limit removes the oldest entries first");

        string newest = files.OrderByDescending(file => int.Parse(file.Name.Split('.').Length > 2 ? file.Name.Split('.')[1] : "0")).First().FullName;
        AddInfo(new AppLog(directory, () => time, fileLimit, totalLimit), "resumed");
        Check(File.ReadAllText(newest).Contains("resumed"), "a restart continues the newest numbered file, ordered numerically");

        string expired = Path.Combine(logs, "app-2026-01-01.log");
        File.WriteAllText(expired, "x");
        using (new FileStream(expired, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            log = new AppLog(directory, () => time, fileLimit, totalLimit);
            AddInfo(log, "cleanup blocked");
            string written = ReadLogs(directory);
            Check(log.WriteError == null && written.Contains("cleanup blocked") && written.Contains("app-2026-01-01.log"), "an old log that cannot be deleted is reported without stopping new entries");
        }
    }

    private static void TestAppLogCultureInvariance(string folder)
    {
        var original = Thread.CurrentThread.CurrentCulture;
        try {
            foreach (string name in new[] { "th-TH", "ar-SA", "fa-IR" }) {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(name);
                string directory = Path.Combine(folder, "log-culture-" + name);
                AddInfo(new AppLog(directory, () => new DateTimeOffset(2026, 11, 7, 1, 2, 3, TimeSpan.Zero)), "culture");
                string path = Path.Combine(directory, "logs", "app-2026-11-07.log");
                Check(File.Exists(path) && File.ReadAllText(path).StartsWith("2026-11-07 01:02:03.000 +00:00 "), "log names and times use the Gregorian calendar under " + name);
            }
        } finally { Thread.CurrentThread.CurrentCulture = original; }
    }

    private static void TestLogRedaction(string folder)
    {
        const string profile = @"C:\Users\Jane Doe";
        Func<string, string> redact = text => LogRedaction.Apply(text, profile);
        Check(redact(@"'c:\users\jane doe\a.db' and C:\Users\Jane Doe") == @"'%USERPROFILE%\a.db' and %USERPROFILE%", "logs replace the current user folder regardless of case");
        Check(redact(@"'C:\Users\other name\a.db' D:\Users\someone") == @"'C:\Users\***\a.db' D:\Users\***", "logs mask other user folders");
        Check(redact(@"C:\Users\Jane Doe.smith\a C:\Users\Jane Doe Jr\a") == @"C:\Users\***\a C:\Users\***\a", "logs mask the whole name of a user folder that starts with the current one");
        Check(redact(@"'C:\Users\O'Brien\a' 'C:\Users\O'Brien' is denied") == @"'C:\Users\***\a' 'C:\Users\***' is denied", "logs mask user folder names containing an apostrophe");
        Check(redact(@"C:\Users\Mary Ann") == @"C:\Users\***", "logs mask a user folder name with spaces at the end of a path");
        Check(redact(@"C:\Users\Mary Ann, D:\Users\Bob 'C:\Users\Al' or 'C:\Users\Bo'") == @"C:\Users\***D:\Users\***C:\Users\***' or 'C:\Users\***'", "logs mask every user folder in a message");
        Check(LogRedaction.Apply(@"D:\Profiles\jane\a, D:\Profiles\jane", @"D:\Profiles\jane") == @"%USERPROFILE%\a, %USERPROFILE%", "logs mask a profile outside the Users folder");
        Check(redact("HW706 · A1B2C3D4E5F6") == "HW706 · ********E5F6", "logs keep the sensor name and only the end of a compact Bluetooth address");
        Check(redact("BluetoothLE#BluetoothLE00:1a:7d:da:71:13-f0:a1:b2:c3:d4:e5") == "BluetoothLE#BluetoothLE**:**:**:**:71:13-**:**:**:**:d4:e5", "logs mask both addresses inside a Windows device ID");
        Check(redact("A1-B2-C3-D4-E5-F6") == "**-**-**-**-E5-F6", "logs mask hyphenated Bluetooth addresses");
        Check(redact(@"BTHLEDevice#{0000180d-0000-1000-8000-00805f9b34fb}_Dev_f0a1b2c3d4e5#8") == @"BTHLEDevice#{0000180d-0000-1000-8000-00805f9b34fb}_Dev_********d4e5#8", "logs mask the address in a service ID but keep the service UUID");
        const string ordinary = "2026-12-14 09:08:07.006 127.0.0.1:9000 0x80070005 1234567890123";
        Check(redact(ordinary) == ordinary && redact(null) == "", "redaction leaves times, endpoints, error codes and timestamps unchanged");

        string directory = Path.Combine(folder, "log-redaction");
        var log = new AppLog(directory);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        log.Add(LogLevel.Error, LogCategory.App, "message A1B2C3D4E5F6", new IOException(Path.Combine(home, "secret.db") + " A1B2C3D4E5F6"));
        string output = ReadLogs(directory);
        Check(!output.Contains("A1B2C3D4E5F6") && output.IndexOf(home, StringComparison.OrdinalIgnoreCase) < 0 && output.Contains(@"%USERPROFILE%\secret.db"),
            "messages and exception details are redacted in the log");

        const string savedAddress = "264567890123456";
        string settingsPath = Path.Combine(directory, "settings.json");
        foreach (string json in new[] { "{\"LastAddress\":" + savedAddress + ",\"LastName\":\"Sensor\"", "{\"LastAddress\":\"" + savedAddress + "x\"}" }) {
            File.WriteAllText(settingsPath, json);
            Exception failure = null;
            try { Settings.Load(settingsPath); } catch (Exception ex) { failure = ex; }
            Check(failure != null && failure.ToString().Contains(savedAddress), "a damaged settings file reports the quoted content to the caller");
            log.Add(LogLevel.Error, LogCategory.Settings, LogText.Message(failure), failure);
            output = ReadLogs(directory) + string.Concat(log.RecordsAfter(0).Select(record => record.Message.Japanese + record.Detail.Japanese));
            Check(!output.Contains(savedAddress) && output.Contains("The settings file could not be parsed."),
                "a damaged settings file never exposes the saved Bluetooth address in the log");
        }
    }

    private static void TestRecordingLogEntries(string folder)
    {
        string database = Path.Combine(folder, "engine-log.db");
        var entries = new ConcurrentQueue<LogEntry>();
        bool failSending = false;
        var engine = new RecordingEngine(database, new Settings { OscZeroOnTimeout = false, Port = 9011 }, TimeSpan.FromMinutes(1),
            transmit: (sender, config, values) => { if (Volatile.Read(ref failSending)) throw new InvalidOperationException("ISOLATED OSC FAILURE"); });
        engine.Logged += entries.Enqueue;
        int processed = 0;
        engine.Processed += (row, saved, osc) => Interlocked.Increment(ref processed);
        Action<int> accept = number => {
            int target = Volatile.Read(ref processed) + number;
            for (int i = 0; i < number; i++) engine.Accept(new Reading { UnixMs = 1000 + i, Bpm = 173, Session = "ISOLATED LOG TEST" });
            WaitUntil(() => Volatile.Read(ref processed) == target);
        };
        Func<LogCategory, LogEntry[]> of = category => entries.Where(entry => entry.Category == category).ToArray();
        try {
            accept(3);
            Check(of(LogCategory.Recording).Length == 1 && of(LogCategory.Osc).Length == 1 && entries.All(entry => entry.Level == LogLevel.Info),
                "recording and OSC log their start once rather than once per reading");
            Volatile.Write(ref failSending, true);
            accept(3);
            var failure = of(LogCategory.Osc).Skip(1).Single();
            Check(failure.Level == LogLevel.Error && failure.Exception?.Message == "ISOLATED OSC FAILURE", "a lasting OSC failure is logged once with its exception");
            Volatile.Write(ref failSending, false);
            accept(1);
            Check(of(LogCategory.Osc).Last().Level == LogLevel.Info && of(LogCategory.Osc).Last().Message.Contains("3"), "OSC recovery logs the number of failed transmissions");

            ExecuteIsolatedSql(database, "CREATE TRIGGER reject_insert BEFORE INSERT ON readings BEGIN SELECT RAISE(ABORT,'ISOLATED SAVE FAILURE'); END;");
            accept(3);
            failure = of(LogCategory.Recording).Skip(1).Single();
            Check(failure.Level == LogLevel.Error && failure.Exception != null && failure.Message.Contains("ISOLATED SAVE FAILURE"), "a lasting storage failure is logged once with its exception");
            ExecuteIsolatedSql(database, "DROP TRIGGER reject_insert;");
            accept(1);
            Check(of(LogCategory.Recording).Last().Level == LogLevel.Info && of(LogCategory.Recording).Last().Message.Contains("3"), "storage recovery logs the number of unsaved readings");
            Check(entries.All(entry => !entry.Message.Contains("173")), "log entries never contain heart-rate values");
        } finally { engine.StopAsync().GetAwaiter().GetResult(); }
    }

    private static void TestConnectionLogEntries()
    {
        var entries = new ConcurrentQueue<LogEntry>();
        var scanFailure = new IOException("ISOLATED SCAN FAILURE");
        var auto = new AutoConnector(new FakeDiscovery { Search = (number, token) => Task.FromException<List<DeviceChoice>>(scanFailure) });
        auto.Logged += entries.Enqueue;
        auto.Start(() => new Settings()); WaitUntil(() => !entries.IsEmpty); Stop(auto);
        var entry = entries.First();
        Check(entry.Level == LogLevel.Warning && entry.Category == LogCategory.Connection && entry.Exception == scanFailure, "a failed discovery is logged as a warning with its exception");

        var results = BluetoothMonitor.DescribeResults(new List<DeviceChoice> {
            new DeviceChoice { Address = 1, Name = "HW706", HasHeartRateService = true }, new DeviceChoice { Address = 2, Name = "Jane's laptop" }
        });
        Check(results.English.Contains("2 devices, 1 heart-rate sensors") && results.English.Contains("HW706") && !(results.English + results.Japanese).Contains("Jane"), "discovery results name heart-rate sensors and only count other nearby devices");

        var monitor = new BluetoothMonitor();
        entries = new ConcurrentQueue<LogEntry>();
        var denied = new UnauthorizedAccessException("ISOLATED DENIAL");
        monitor.Logged += entries.Enqueue;
        // Abort before any WinRT call, keeping this test hardware-free.
        var statuses = new ConcurrentQueue<LogMessage>();
        monitor.Status += message => { statuses.Enqueue(message); if (entries.IsEmpty) throw denied; };
        monitor.Start(new DeviceChoice { Address = 1, Name = "Jane's laptop" }, () => false);
        monitor.StopAsync().GetAwaiter().GetResult();
        Check(statuses.First().English.StartsWith("Connecting") && statuses.All(message => !(message.English + message.Japanese).Contains("Jane")), "connecting to a device not confirmed as a heart-rate sensor does not log its name");
        Check(entries.Count == 1 && entries.Single().Level == LogLevel.Error && entries.Single().Exception == denied, "a denied connection is logged exactly once as an error with its exception");
    }

    private static void TestLogLanguage(string folder)
    {
        string language = Words.Language;
        var uiCulture = Thread.CurrentThread.CurrentUICulture;
        Func<string, bool> english = text => text.All(value => value < 0x3000);
        try {
            Words.Language = "ja";
            Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("ja-JP");
            string directory = Path.Combine(folder, "log-language");
            var log = new AppLog(directory);
            Exception invalid = null, denied = null;
            try { new Settings { Port = 0 }.Validate(); } catch (Exception ex) { invalid = ex; }
            try { GattAccess.EnsureAsync(() => Task.FromResult(Windows.Devices.Enumeration.DeviceAccessStatus.DeniedByUser), () => null, null, CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception ex) { denied = ex; }
            Check(!english(invalid.Message) && !english(denied.Message), "Japanese UI messages stay Japanese");
            Check(ConnectionUpdate.Classify(denied) == ConnectionProblem.Permission, "attaching log text keeps the connection problem category");
            log.Add(LogLevel.Error, LogCategory.App, LogText.Message(invalid), new AggregateException("OUTER", Thrown(new InvalidOperationException("WRAPPER", invalid)), denied));
            string text = ReadLogs(directory);
            Check(english(text), "logs are English under a Japanese display language and Windows language");
            Check(text.Contains("Port must be between 1 and 65535.") && text.Contains("Access to the heart-rate service was not allowed: DeniedByUser") && text.Contains("   at HeartRateMonitor."),
                "nested exceptions keep their English text and stack frames in the log");
            Check(Thread.CurrentThread.CurrentUICulture.Name == "ja-JP", "writing a log entry restores the thread UI culture");
            Check(new DeviceChoice { Name = DeviceChoice.UnnamedSensor }.LogName.English == "(unnamed heart-rate sensor)" && new DeviceChoice { Name = "心拍計", HasHeartRateService = true }.LogName.English == "心拍計",
                "only the app's own placeholder names are translated in logs");
        } finally { Words.Language = language; Thread.CurrentThread.CurrentUICulture = uiCulture; }
    }

    private static void TestErrorBar(string folder)
    {
        RunOnSta(() => {
            string directory = Path.Combine(folder, "error-bar");
            new Settings { AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }.Save(Path.Combine(directory, "settings.json"));
            var window = new MainWindow(directory);
            try {
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                var error = (TextBlock)typeof(MainWindow).GetField("errorText", members).GetValue(window);
                var tabs = (TabControl)typeof(MainWindow).GetField("tabs", members).GetValue(window);
                var bar = (DockPanel)error.Parent;
                Func<string, Button> action = id => bar.Children.OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id);
                Check(bar.Visibility == Visibility.Collapsed, "the error bar takes no space while there is no error");
                string message = string.Concat(Enumerable.Repeat("ISOLATED LONG ERROR. ", 40));
                error.Text = message;
                Check(bar.Visibility == Visibility.Visible && (string)error.ToolTip == message, "an error shows the bar and keeps its full text in the tooltip");
                Check(error.TextTrimming == TextTrimming.CharacterEllipsis && error.MaxHeight >= 3 * error.LineHeight, "a long error ends in an ellipsis after whole lines instead of being cut mid-line");
                action("ErrorViewLogs").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(tabs.SelectedIndex == 4 && error.Text == message, "View logs opens the log page and keeps the error in view");
                action("DismissError").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(error.Text == "" && bar.Visibility == Visibility.Collapsed, "dismissing the error hides the bar");
            } finally { window.EndSession(); window.Close(); }
        }, "Error bar verification failed");
    }

    private static void TestLogFolderControl(string folder)
    {
        RunOnSta(() => {
            string directory = Path.Combine(folder, "log-folder-control");
            new Settings { AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }.Save(Path.Combine(directory, "settings.json"));
            string legacy = Path.Combine(directory, "connection.log");
            File.WriteAllText(legacy, "ISOLATED LEGACY LOG");
            var window = new MainWindow(directory);
            try {
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                var log = (AppLog)typeof(MainWindow).GetField("appLog", members).GetValue(window);
                Check(log.Folder == Path.Combine(directory, "logs") && ReadLogs(directory).Contains("Heart Rate Monitor " + AppVersion.Product), "startup is logged with the app version in the data folder");
                Check(ReadLogs(directory).Contains("[DEBUG] [Settings] "), "startup logs the active settings");
                Check(File.ReadAllText(legacy) == "ISOLATED LEGACY LOG", "the log of earlier versions is neither changed nor deleted");
                var status = (TextBlock)typeof(MainWindow).GetField("settingsStatus", members).GetValue(window);
                // Call the reporting step directly because the button would open Explorer here.
                var report = typeof(MainWindow).GetMethod("ReportLogStorage", members);
                using (new FileStream(Directory.GetFiles(log.Folder, "app-*.log").Single(), FileMode.Open, FileAccess.Read, FileShare.None)) {
                    AddInfo(log, "ISOLATED RETAINED ENTRY");
                    report.Invoke(window, null);
                    Check(log.WriteError != null && status.Text == Words.T("ログを保存できていません: ", "Logs are not being saved: ") + log.WriteError, "a log that cannot be written is reported in Settings");
                }
                report.Invoke(window, null);
                Check(status.Text == "" && ReadLogs(directory).Contains("ISOLATED RETAINED ENTRY"), "requesting the log folder saves retained entries and clears the error after storage returns");
                // A file in place of the folder exercises the failure path without opening Explorer.
                Directory.Delete(log.Folder, true); File.WriteAllText(log.Folder, "");
                typeof(MainWindow).GetMethod("OpenLogFolderClicked", members).Invoke(window, new object[] { null, null });
                Check(status.Text.StartsWith(Words.T("ログフォルダーを開けません: ", "Could not open the log folder: ")), "a log folder that cannot be opened is reported in Settings");
            } finally { window.EndSession(); window.Close(); }
        }, "Log folder control verification failed");
    }
}
