using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestLogRecords(string folder)
    {
        string directory = Path.Combine(folder, "log-records");
        var log = new AppLog(directory);
        log.Add(LogLevel.Error, LogCategory.Osc, "first A1B2C3D4E5F6", Thrown(new InvalidOperationException("DETAIL A1B2C3D4E5F6")));
        log.Add(LogLevel.Info, LogCategory.App, "second");
        var records = log.RecordsAfter(0);
        Check(records.Count == 2 && records[0].Level == LogLevel.Error && records[0].Category == LogCategory.Osc && records[1].Message.English == "second", "log records keep the level, category and order");
        Check(records[0].Message.Japanese == "first ********E5F6" && records[0].Detail.Japanese.Contains("DETAIL ********E5F6") && !records[0].FileText.Contains("A1B2C3D4E5F6"), "log records are redacted before they can be displayed or copied");
        Check(ReadLogs(directory).TrimStart('﻿') == string.Concat(records.Select(record => record.FileText + Environment.NewLine)), "log records produce exactly the text of the log file");
        Check(log.RecordsAfter(records[0].Sequence).Single() == records[1] && log.RecordsAfter(records[1].Sequence).Count == 0, "log records can be read incrementally");

        // A file in place of the folder keeps this bound independent of disk speed.
        string blocked = Path.Combine(folder, "log-records-blocked");
        File.WriteAllText(blocked, "");
        log = new AppLog(blocked);
        for (int i = 0; i <= AppLog.MaximumRecentRecords; i++) AddInfo(log, "entry-" + i);
        records = log.RecordsAfter(0);
        Check(records.Count == AppLog.MaximumRecentRecords && records[0].Message.English == "entry-1" && log.WriteError != null, "only the newest log records stay in memory, even while files cannot be written");
    }

    private static void TestLogRecordLanguage(string folder)
    {
        string language = Words.Language;
        try {
            string directory = Path.Combine(folder, "log-record-language");
            var log = new AppLog(directory);
            Words.Language = "ja";
            var failure = Words.Error(message => new InvalidOperationException(message), "原因", "CAUSE");
            log.Add(LogLevel.Error, LogCategory.App, Words.Log("失敗: ", "Failed: ") + LogText.Message(failure), Thrown(failure));
            var record = log.RecordsAfter(0).Single();
            var filter = new LogFilter { Query = "失敗: 原因" };
            Check(record.Message.Text == "失敗: 原因" && record.Detail.Text.Contains("InvalidOperationException: 原因") && record.DisplayText.Contains("[ERROR] [App] 失敗: 原因") && filter.Matches(record), "logs are shown, searched and copied in Japanese");
            Words.Language = "en";
            Check(record.Message.Text == "Failed: CAUSE" && record.Detail.Text.Contains("InvalidOperationException: CAUSE") && record.DisplayText == record.FileText && !filter.Matches(record), "an existing log entry follows a change to English");
            Check(ReadLogs(directory).TrimStart('\uFEFF') == record.FileText + Environment.NewLine, "the log file stays English regardless of the display language");
        } finally { Words.Language = language; }
    }

    private static void TestLogFilter()
    {
        var record = new LogRecord(1, DateTimeOffset.Now, new LogEntry(LogLevel.Warning, LogCategory.Osc, "Transmission failed", new TimeoutException("INNER CAUSE")));
        Func<LogLevel, LogCategory?, string, bool> matches = (level, category, query) => new LogFilter { MinimumLevel = level, Category = category, Query = query }.Matches(record);
        Check(new LogFilter().Matches(record) && matches(LogLevel.Warning, LogCategory.Osc, "FAILED"), "severity, category and case-insensitive search combine");
        Check(!matches(LogLevel.Error, LogCategory.Osc, "failed") && !matches(LogLevel.Warning, LogCategory.App, "failed") && !matches(LogLevel.Warning, LogCategory.Osc, "absent"), "each log filter excludes entries on its own");
        Check(matches(LogLevel.Debug, null, "inner cause"), "log search includes exception details");

        Func<string, string, string> split = (text, query) => string.Concat(SearchHighlight.Split(text, query).Select(part => part.Value ? "[" + part.Key + "]" : part.Key));
        Check(split("OSC osc xOsC", "osc") == "[OSC] [osc] x[OsC]" && split("aaa", "aa") == "[aa]a", "every search match is highlighted with its original case");
        Check(split("text", "") == "text" && split("text", "none") == "text" && split("", "a") == "", "text without a match is not highlighted");
    }

    private static void TestClipboardRetry()
    {
        int attempts = 0, delays = 0;
        Func<Task> delay = () => { delays++; return Task.CompletedTask; };
        string written = null;
        ClipboardText.CopyAsync("log", text => { if (++attempts < 3) throw new COMException("ISOLATED CLIPBOARD BUSY"); written = text; }, delay).GetAwaiter().GetResult();
        Check(written == "log" && attempts == 3 && delays == 2, "copying retries while another process holds the clipboard");
        attempts = delays = 0;
        Throws<ExternalException>(() => ClipboardText.CopyAsync("log", text => { attempts++; throw new COMException("ISOLATED CLIPBOARD BUSY"); }, delay).GetAwaiter().GetResult(), "copying reports a clipboard that stays busy");
        Check(attempts == ClipboardText.MaximumAttempts && delays == attempts - 1, "copying stops after a limited number of attempts");
    }

    private static void TestLogViewerPage(string folder)
    {
        RunOnSta(() => {
            string language = Words.Language;
            string directory = Path.Combine(folder, "log-viewer");
            new Settings { AutoConnect = false, CloseToTray = false, OscEnabled = false, OyasumiEnabled = false }.Save(Path.Combine(directory, "settings.json"));
            var window = new MainWindow(directory);
            try {
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                Func<string, object> field = name => typeof(MainWindow).GetField(name, members).GetValue(window);
                Action<string> call = name => typeof(MainWindow).GetMethod(name, members).Invoke(window, null);
                Func<ObservableCollection<LogRow>> rows = () => (ObservableCollection<LogRow>)field("logRows");
                var log = (AppLog)field("appLog");
                var pages = ((TabControl)field("tabs")).Items.Cast<TabItem>().ToArray();
                Check(pages.Length == 5 && ReferenceEquals(pages[4].Content, field("logPage")), "the log page follows Settings");

                log.Add(LogLevel.Error, LogCategory.Osc, "ISOLATED VIEWER ERROR", new TimeoutException("ISOLATED VIEWER DETAIL"));
                string before = ReadLogs(directory);
                call("RefreshLogs");
                Check(rows().Last().Message == "ISOLATED VIEWER ERROR", "the log page shows entries written after it was opened");
                ((ComboBox)field("logLevelChoice")).SelectedIndex = 3;
                ((TextBox)field("logSearch")).Text = "viewer detail";
                Check(rows().Count == 1, "the log page combines severity and search");
                var list = (ListBox)field("logList");
                list.SelectedItem = rows()[0];
                Check(SearchHighlight.GetText((TextBlock)field("logDetail")).Contains("ISOLATED VIEWER DETAIL"), "selecting a log entry shows its exception");
                Check(ReadLogs(directory) == before, "viewing, filtering and selecting never change the log files");

                Check(rows()[0].LevelName == "エラー" && SearchHighlight.GetText((TextBlock)field("logDetail")).Length > 0, "the log page starts in Japanese");
                Words.Language = "en"; call("BuildUi");
                Check(((ListBox)field("logList")).SelectedItem == rows().Single() && rows()[0].LevelName == "Error" && ((TextBox)field("logSearch")).Text == "viewer detail",
                    "changing the language keeps the log filters and selection");

                for (int i = 0; i <= AppLog.MaximumRecentRecords; i++) log.Add(LogLevel.Error, LogCategory.App, "viewer detail");
                call("RefreshLogs");
                Check(rows().Count == AppLog.MaximumRecentRecords && ((ListBox)field("logList")).SelectedItem == null && !((Button)field("logCopySelected")).IsEnabled,
                    "the log page keeps its entry limit and clears a selected entry that expired");

                var error = (TextBlock)field("logWriteError");
                Check(error.Visibility == Visibility.Collapsed, "working log storage shows no error");
                using (new FileStream(Directory.GetFiles(log.Folder, "app-*.log").Single(), FileMode.Open, FileAccess.Read, FileShare.None)) {
                    AddInfo(log, "ISOLATED UNSAVED ENTRY");
                    call("RefreshLogs");
                    Check(error.Visibility == Visibility.Visible && error.Text == "Logs are not being saved to a file: " + log.WriteError, "the log page reports logs that cannot be saved");
                }
                AddInfo(log, "ISOLATED SAVED ENTRY");
                call("RefreshLogs");
                Check(error.Visibility == Visibility.Collapsed, "the log page clears the storage error after recovery");
            } finally { window.EndSession(); window.Close(); Words.Language = language; }
        }, "Log viewer verification failed");
    }
}
