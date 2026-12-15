using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HeartRateMonitor;

internal static partial class Tests
{
    private const string UpdateTestDigest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static string ReleaseJson(string tag, string assets = null, string flags = "\"draft\":false,\"prerelease\":false") =>
        "{\"tag_name\":\"" + tag + "\"," + flags + ",\"body\":\"# Added\\n\\n- Added a test.\",\"assets\":[" + assets + "]}";

    private static string AssetJson(string name = UpdateRelease.PackageName, string state = "uploaded", string size = "1234", string digest = "\"sha256:" + UpdateTestDigest + "\"") =>
        "{\"name\":\"" + name + "\",\"state\":\"" + state + "\",\"size\":" + size + ",\"digest\":" + digest + ",\"browser_download_url\":\"https://example.invalid/other.zip\"}";

    private static void TestUpdateRelease()
    {
        var release = UpdateRelease.Parse(ReleaseJson("v1.2.3", AssetJson("source.zip") + "," + AssetJson()));
        Check(release.Version == "1.2.3" && release.Notes == "# Added\n\n- Added a test." && release.CanInstall && release.PackageBytes == 1234 && release.Sha256 == UpdateTestDigest,
            "release information keeps the version, notes, package size and digest");
        Check(release.PackageUrl == "https://github.com/akvtr/hr-monitor/releases/download/v1.2.3/HeartRateMonitor-win-x64.zip" && release.PageUrl == "https://github.com/akvtr/hr-monitor/releases/tag/v1.2.3",
            "release URLs always stay in the official repository regardless of the response");
        foreach (string assets in new[] { "", AssetJson("other.zip"), AssetJson(state: "starter"), AssetJson(digest: "null"), AssetJson(digest: "\"sha256:12\""), AssetJson(size: "0"), AssetJson(size: "99999999999") })
            Check(!UpdateRelease.Parse(ReleaseJson("v1.2.3", assets)).CanInstall, "a release without a verifiable package only offers a manual update: " + assets);
        foreach (string json in new[] { "", "[]", "{", "{}", ReleaseJson("1.2.3"), ReleaseJson("v1.2"), ReleaseJson("v1.2.3-beta.1"), ReleaseJson("v1.2.3/../../x"),
            ReleaseJson("v1.2.3", flags: "\"draft\":false,\"prerelease\":true"), ReleaseJson("v1.2.3", flags: "\"draft\":true,\"prerelease\":false") })
            Throws<InvalidDataException>(() => UpdateRelease.Parse(json), "invalid, draft and prerelease information is rejected: " + json);
        Check(UpdateRelease.IsNewer("0.24.0", "0.23.2") && UpdateRelease.IsNewer("0.23.10", "0.23.9") && UpdateRelease.IsNewer("1.0.0", "0.99.99"), "newer versions are compared numerically");
        Check(!UpdateRelease.IsNewer("0.23.2", "0.23.2") && !UpdateRelease.IsNewer("0.23.1", "0.23.2"), "the same and older versions are not offered");
        Check(UpdateRelease.IsNewer("0.24.0", "0.24.0-beta.1") && !UpdateRelease.IsNewer("0.23.2", "0.24.0-beta.1"), "a prerelease is replaced by its final version but not by an older release");
    }

    // For windows whose test may start an update check; tests must never contact GitHub.
    private static UpdateService OfflineUpdates(string directory) =>
        new UpdateService(Path.Combine(directory, "app.exe"), "0.0.1", (url, limit, token) => { throw new IOException("ISOLATED OFFLINE"); });

    private static void TestReleaseNotes()
    {
        Func<ReleaseNoteBlock, string> plain = block => string.Concat(block.Spans.Select(span => span.Text));
        Check(ReleaseNotes.Parse(null).Count == 0 && ReleaseNotes.Parse(" \r\n<!-- only a comment -->\r\n---\r\n").Count == 0, "empty notes, comments and rules show nothing");

        var blocks = ReleaseNotes.Parse("<!-- generated\r\nby GitHub -->\r\n# Added ##\r\n\r\n- First item\r\n  continued\r\n  * Nested item\r\n\t+ Tab item\r\n12) Numbered\r\n\r\nLine one\r\nline two\r\n\r\n### Fixed");
        Check(blocks.Count == 7, "each heading, item and paragraph becomes one block");
        Check(blocks[0].Kind == ReleaseNoteKind.Heading && blocks[0].Level == 1 && plain(blocks[0]) == "Added", "a heading keeps its level and drops closing hashes");
        Check(blocks[1].Kind == ReleaseNoteKind.ListItem && blocks[1].Marker == ReleaseNotes.Bullet && blocks[1].Level == 0 && plain(blocks[1]) == "First item\ncontinued",
            "a bullet keeps its continuation line as a line break");
        Check(blocks[2].Level == 1 && plain(blocks[2]) == "Nested item" && blocks[3].Level == 2 && plain(blocks[3]) == "Tab item", "spaces and tabs nest list items");
        Check(blocks[4].Marker == "12." && plain(blocks[4]) == "Numbered", "a numbered item keeps its number");
        Check(blocks[5].Kind == ReleaseNoteKind.Paragraph && plain(blocks[5]) == "Line one\nline two", "a paragraph keeps its line breaks");
        Check(blocks[6].Kind == ReleaseNoteKind.Heading && blocks[6].Level == 3, "a lower heading keeps its level");

        var code = ReleaseNotes.Parse("```powershell\r\n**not bold**\r\n\r\n  indented\r\n```").Single();
        Check(code.Kind == ReleaseNoteKind.Code && code.Spans.Single().Code && plain(code) == "**not bold**\n\n  indented", "a code block is shown verbatim");

        var spans = ReleaseNotes.Parse(@"Use **bold `x`**, *italic*, [the page](https://example.invalid/a), <https://example.invalid/b>, \*stars\* and 5 * 3 * 2.").Single().Spans;
        Check(plain(new ReleaseNoteBlock(ReleaseNoteKind.Paragraph, 0, null, spans)) == "Use bold x, italic, the page, https://example.invalid/b, *stars* and 5 * 3 * 2.",
            "inline Markdown is removed while its text is kept");
        Check(spans.Single(span => span.Text == "bold ").Strong && spans.Single(span => span.Text == "x").Strong && spans.Single(span => span.Text == "x").Code,
            "bold text may contain code");
        Check(spans.Single(span => span.Text == "italic").Emphasis && !spans.Single(span => span.Text == "the page").Strong, "emphasis and links are recognised");
        Check(!plain(new ReleaseNoteBlock(ReleaseNoteKind.Paragraph, 0, null, spans)).Contains("example.invalid/a"), "a link shows only its text, never its address");

        var quotes = ReleaseNotes.Parse("> Plain quote\n> - quoted item\n\n> [!warning]\n> Back up first.\n\n> [!TIP]");
        Check(quotes.Count == 3 && quotes[0].Kind == ReleaseNoteKind.Quote && quotes[0].Alert == null && plain(quotes[0]) == "Plain quote\n" + ReleaseNotes.Bullet + " quoted item",
            "a quote keeps its lines and shows its items with bullets");
        Check(quotes[1].Alert == ReleaseNotes.WarningAlert && plain(quotes[1]) == "Back up first." && quotes[2].Alert == ReleaseNotes.TipAlert && quotes[2].Spans.Count == 0,
            "a GitHub alert keeps its type, in any case, even without text");

        var tables = ReleaseNotes.Parse("| Setting | Default |\n|:--|--:|\n| **Port** | 9000 |\n| Host \\| name |\n| A | B | extra |\nAfter the table\n\nnot | a table\nnext line");
        var table = tables[0];
        Check(tables.Count == 3 && table.Kind == ReleaseNoteKind.Table && table.Rows.Count == 4 && table.Rows.All(row => row.Count == 2), "a table keeps its rows at the header's width");
        Func<int, int, string> cell = (row, column) => string.Concat(table.Rows[row][column].Select(span => span.Text));
        Check(cell(0, 0) == "Setting" && cell(1, 0) == "Port" && table.Rows[1][0].Single().Strong && cell(1, 1) == "9000", "table cells keep their inline formatting");
        Check(cell(2, 0) == "Host | name" && cell(2, 1) == "" && cell(3, 1) == "B", "escaped pipes stay in a cell, and missing and extra cells are evened out");
        Check(plain(tables[1]) == "After the table" && plain(tables[2]) == "not | a table\nnext line", "a table ends at a line without cells, and pipes alone make no table");

        var html = ReleaseNotes.Parse("<details>\n<summary>More</summary>\n\nBody<br>line &amp; ***both*** ![screenshot](https://example.invalid/a.png)![](https://example.invalid/b.png)\n</details>");
        Check(html.Count == 2 && plain(html[0]) == "More" && plain(html[1]) == "Body\nline & both screenshot", "HTML tags are dropped, breaks and entities are kept, and images show their text");
        Check(html[1].Spans.Single(span => span.Text == "both").Strong && html[1].Spans.Single(span => span.Text == "both").Emphasis, "triple asterisks make bold italic text");
    }

    private static string ShownText(DependencyObject element) => element is TextBlock text ? string.Concat(text.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text)) + "\n"
        : string.Concat(LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().Select(ShownText));

    private static void TestUpdateDownload()
    {
        using (var cancelled = new CancellationTokenSource()) {
            cancelled.Cancel();
            Throws<OperationCanceledException>(() => UpdateDownload.Get("http://127.0.0.1:1/", 10, cancelled.Token), "a cancelled download never opens a connection");
        }
        Check(Encoding.ASCII.GetString(ServeOnce("200 OK", "", "content", url => UpdateDownload.Get(url, 7, CancellationToken.None))) == "content", "a response up to the size limit is returned completely");
        Throws<InvalidDataException>(() => ServeOnce("200 OK", "", "content", url => UpdateDownload.Get(url, 6, CancellationToken.None)), "a response above the size limit is rejected");
        string reset = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString();
        string resetTime = DateTimeOffset.FromUnixTimeSeconds(long.Parse(reset)).LocalDateTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        Check(DownloadError("403 Forbidden", "X-RateLimit-Remaining: 0\r\nX-RateLimit-Reset: " + reset + "\r\n").Contains("rate limit was reached. Try again after " + resetTime), "an exhausted rate limit names the time to retry");
        Check(DownloadError("429 Too Many Requests", "").Contains("Try again later"), "a rate limit without a reset time still asks to retry later");
        Check(DownloadError("403 Forbidden", "").Contains("HTTP 403") && DownloadError("404 Not Found", "").Contains("HTTP 404"), "other HTTP failures report their status");

        var dropping = new TcpListener(IPAddress.Loopback, 0); dropping.Start();
        try {
            var server = Task.Run(() => {
                using (var client = dropping.AcceptTcpClient())
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII)) {
                    while (!string.IsNullOrEmpty(reader.ReadLine())) { }
                    // The connection closes before the declared body is complete.
                    byte[] partial = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 100\r\nConnection: close\r\n\r\npartial");
                    stream.Write(partial, 0, partial.Length);
                }
            });
            string url = "http://127.0.0.1:" + ((IPEndPoint)dropping.LocalEndpoint).Port + "/";
            try { UpdateDownload.Get(url, 1000, CancellationToken.None); throw new Exception("Expected an interrupted download."); }
            catch (IOException ex) {
                Check(LogText.Message(ex).English == "The connection to GitHub was interrupted. Check the network connection.", "a body cut short by a dropped connection is rejected in the app's words");
            }
            server.GetAwaiter().GetResult();
        } finally { dropping.Stop(); }

        var silent = new TcpListener(IPAddress.Loopback, 0); silent.Start();
        try {
            string url = "http://127.0.0.1:" + ((IPEndPoint)silent.LocalEndpoint).Port + "/";
            Throws<TimeoutException>(() => UpdateDownload.Get(url, 10, 200, CancellationToken.None), "a server that never answers times out");
            using (var closing = new CancellationTokenSource(200))
                Throws<OperationCanceledException>(() => UpdateDownload.Get(url, 10, 30000, closing.Token), "closing the app cancels a pending download");
        } finally { silent.Stop(); }
    }

    private static string DownloadError(string status, string headers)
    {
        try { ServeOnce(status, headers, "", url => UpdateDownload.Get(url, 100, CancellationToken.None)); }
        catch (IOException ex) { return LogText.Message(ex).English; }
        throw new Exception("Expected an HTTP failure: " + status);
    }

    private static byte[] ServeOnce(string status, string headers, string body, Func<string, byte[]> request)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        try {
            var server = Task.Run(() => {
                using (var client = listener.AcceptTcpClient())
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII)) {
                    while (!string.IsNullOrEmpty(reader.ReadLine())) { }
                    byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\n" + headers + "Content-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body);
                    stream.Write(response, 0, response.Length);
                }
            });
            byte[] result = request("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/");
            server.GetAwaiter().GetResult();
            return result;
        } finally { listener.Stop(); }
    }

    private static byte[] UpdatePackage(string entryName, byte[] content)
    {
        using (var package = new MemoryStream()) {
            using (var archive = new ZipArchive(package, ZipArchiveMode.Create, true))
            using (var entry = archive.CreateEntry(entryName).Open()) entry.Write(content, 0, content.Length);
            return package.ToArray();
        }
    }

    // An archive whose headers claim a one-byte app while the compressed data expands to the given size.
    private static byte[] UnderstatedPackage(int actualBytes)
    {
        const int localSignature = 0x04034b50, centralSignature = 0x02014b50, localSizeOffset = 22, centralSizeOffset = 24;
        byte[] package = UpdatePackage("HeartRateMonitor.exe", new byte[actualBytes]);
        Check(BitConverter.ToInt32(package, 0) == localSignature, "the test archive starts with its local header");
        Array.Copy(BitConverter.GetBytes(1), 0, package, localSizeOffset, sizeof(int));
        int central = Enumerable.Range(0, package.Length - sizeof(int)).Last(index => BitConverter.ToInt32(package, index) == centralSignature);
        Array.Copy(BitConverter.GetBytes(1), 0, package, central + centralSizeOffset, sizeof(int));
        return package;
    }

    private static UpdateRelease ReleaseFor(byte[] package, string version = AppVersion.Product)
    {
        using (var sha = SHA256.Create())
            return new UpdateRelease(version, "ISOLATED UPDATE TEST", package.Length, BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "").ToLowerInvariant());
    }

    private static void TestUpdateInstallation(string folder)
    {
        string directory = Path.Combine(folder, "update-installation"); Directory.CreateDirectory(directory);
        string executable = Path.Combine(directory, "Renamed Monitor.exe"), backup = executable + ".old", staged = executable + ".new";
        byte[] current = Encoding.ASCII.GetBytes("ISOLATED CURRENT EXE"), next = File.ReadAllBytes(typeof(App).Assembly.Location);
        byte[] package = UpdatePackage("HeartRateMonitor.exe", next);
        var release = ReleaseFor(package);
        Action<string> unchanged = name => Check(File.ReadAllBytes(executable).SequenceEqual(current) && !File.Exists(staged), name);
        Func<byte[], Action<string, string>, UpdateService> service = (content, move) => new UpdateService(executable, "0.0.1", (url, limit, token) => content, move);
        File.WriteAllBytes(executable, current);

        byte[] json = Encoding.UTF8.GetBytes(ReleaseJson("v0.0.2", AssetJson()));
        string requested = null;
        Check(new UpdateService(executable, "0.0.1", (url, limit, token) => { requested = url; return json; }).Check(CancellationToken.None).Version == "0.0.2" && requested == UpdateRelease.LatestUrl,
            "an update check asks GitHub for the latest release and reports a newer one");
        Check(new UpdateService(executable, "0.0.2", (url, limit, token) => json).Check(CancellationToken.None) == null, "an update check reports nothing for the current version");

        byte[] corrupted = (byte[])package.Clone(); corrupted[corrupted.Length / 2] ^= 1;
        Throws<IOException>(() => service(corrupted, null).Install(release, CancellationToken.None), "a package with another digest is rejected");
        Throws<IOException>(() => service(package.Take(package.Length - 1).ToArray(), null).Install(release, CancellationToken.None), "a truncated package is rejected");
        byte[] text = Encoding.ASCII.GetBytes("not a zip archive");
        Throws<IOException>(() => service(text, null).Install(ReleaseFor(text), CancellationToken.None), "a verified file that is not an archive is rejected");
        byte[] unrelated = UpdatePackage("Other.exe", next);
        Throws<IOException>(() => service(unrelated, null).Install(ReleaseFor(unrelated), CancellationToken.None), "a package without the app is rejected");
        Throws<IOException>(() => UpdateService.Extract(UnderstatedPackage(UpdateService.MaximumExecutableBytes + 1)), "an app larger than its archive declares is rejected while it is read");
        Throws<IOException>(() => service(package, null).Install(ReleaseFor(package, "9.9.9"), CancellationToken.None), "an app whose version differs from its release is rejected");
        Throws<InvalidOperationException>(() => service(package, null).Install(new UpdateRelease("9.9.9", ""), CancellationToken.None), "a release without a digest is never installed");
        unchanged("rejected packages leave the current app untouched"); Check(!File.Exists(backup), "rejected packages create no backup");

        using (var closing = new CancellationTokenSource()) {
            var cancelling = new UpdateService(executable, "0.0.1", (url, limit, token) => { closing.Cancel(); return package; });
            Throws<OperationCanceledException>(() => cancelling.Install(release, closing.Token), "closing before the replacement cancels the update");
            unchanged("a cancelled update leaves the current app untouched");
        }
        int moves = 0;
        Throws<IOException>(() => service(package, (from, to) => { if (++moves == 2) throw new IOException("ISOLATED MOVE FAILURE"); File.Move(from, to); }).Install(release, CancellationToken.None),
            "a failed replacement is reported");
        Check(moves == 3 && !File.Exists(backup), "a failed replacement puts the previous version back"); unchanged("the restored app is identical");
        moves = 0;
        try { service(package, (from, to) => { if (++moves >= 2) throw new IOException("ISOLATED MOVE FAILURE"); File.Move(from, to); }).Install(release, CancellationToken.None); throw new Exception("Expected a failed restoration."); }
        catch (AggregateException ex) { Check(LogText.Message(ex).English.Contains("rename \"Renamed Monitor.exe.old\" to \"Renamed Monitor.exe\""), "a failed restoration explains how to recover the kept version"); }
        Check(!File.Exists(executable) && File.ReadAllBytes(backup).SequenceEqual(current), "a failed restoration still keeps the previous version");
        File.Move(backup, executable);

        File.WriteAllText(backup, "ISOLATED EARLIER BACKUP");
        using (new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.Read))
            Throws<IOException>(() => service(package, null).Install(release, CancellationToken.None), "a backup still in use stops the update before anything is replaced");
        unchanged("a locked backup leaves the current app untouched");
        service(package, null).Install(release, CancellationToken.None);
        Check(File.ReadAllBytes(executable).SequenceEqual(next) && File.ReadAllBytes(backup).SequenceEqual(current) && !File.Exists(staged), "an update installs the new app and keeps the previous one");
        new UpdateService(executable, "0.0.1", (url, limit, token) => { throw new Exception("Unexpected download."); }).Install(release, CancellationToken.None);
        Check(File.ReadAllBytes(backup).SequenceEqual(current), "a release another copy already installed is not downloaded or replaced again");
        UpdateService.Restore(executable);
        unchanged("restoring returns to the previous version"); Check(!File.Exists(backup), "restoring consumes the backup");
        Throws<FileNotFoundException>(() => UpdateService.Restore(executable), "restoring without a backup keeps the installed app");
        unchanged("a missing backup never deletes the installed app");
    }

    private static void TestUpdatePage(string folder)
    {
        RunOnSta(() => {
            string language = Words.Language, directory = Path.Combine(folder, "update-page"), executable = Path.Combine(directory, "app.exe");
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            Func<string, int, CancellationToken, byte[]> download = null;
            int requests = 0;
            MainWindow window = null;
            Func<string, object> field = name => typeof(MainWindow).GetField(name, members).GetValue(window);
            Func<string, object[], Task> run = (name, arguments) => (Task)typeof(MainWindow).GetMethod(name, members).Invoke(window, arguments);
            Func<string> status = () => ((TextBlock)field("updateStatus")).Text;
            Func<Visibility> notice = () => ((Button)field("updateNotice")).Visibility;
            Action save = () => typeof(MainWindow).GetMethod("SaveClicked", members).Invoke(window, new object[] { null, null });
            // A check started by saving is not returned to the caller, so wait on the dispatcher until it settles.
            Func<Task> idle = () => {
                var settled = new TaskCompletionSource<bool>();
                var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                poll.Tick += (sender, args) => { if (!(bool)field("updateBusy")) { poll.Stop(); settled.TrySetResult(true); } };
                poll.Start();
                return settled.Task;
            };
            Action open = () => window = new MainWindow(directory, new AppLog(directory), new UpdateService(executable, "0.0.1", (url, limit, token) => { requests++; return download(url, limit, token); }));
            try {
                string settingsPath = Path.Combine(directory, "settings.json");
                new Settings { AutoConnect = false, CloseToTray = true, OscEnabled = false, OyasumiEnabled = false, AutoUpdateCheck = false, Language = "en" }.Save(settingsPath);
                File.WriteAllText(executable, "ISOLATED CURRENT EXE");
                open();
                WaitForDispatcherTask(run("CheckForUpdates", new object[] { false }));
                Check(requests == 0 && status() == "", "a disabled automatic check never connects");
                download = (url, limit, token) => { throw new IOException("ISOLATED OFFLINE"); };
                ((CheckBox)field("autoUpdateCheck")).IsChecked = true;
                save(); WaitForDispatcherTask(idle());
                Check(Settings.Load(settingsPath).AutoUpdateCheck && requests == 1, "turning the automatic check on saves it and checks at once");
                Check(status() == "" && ReadLogs(directory).Contains("ISOLATED OFFLINE"), "a failed automatic check is only logged");
                save(); WaitForDispatcherTask(idle());
                Check(requests == 1, "saving with the automatic check already on does not check again");
                WaitForDispatcherTask(run("CheckForUpdates", new object[] { true }));
                Check(status() == "Could not check: ISOLATED OFFLINE" && ((Button)field("updateCheckButton")).IsEnabled, "a failed manual check explains the problem and can be retried");
                download = (url, limit, token) => Encoding.UTF8.GetBytes(ReleaseJson("v0.0.1"));
                WaitForDispatcherTask(run("CheckForUpdates", new object[] { true }));
                Check(status() == "You have the latest version." && notice() == Visibility.Collapsed, "the current version offers no update");
                download = (url, limit, token) => Encoding.UTF8.GetBytes(ReleaseJson("v0.0.2"));
                WaitForDispatcherTask(run("CheckForUpdates", new object[] { true }));
                Check(notice() == Visibility.Visible && !((Button)field("updateInstallButton")).IsEnabled, "an unverifiable release is shown without offering installation");

                byte[] package = UpdatePackage("HeartRateMonitor.exe", File.ReadAllBytes(typeof(App).Assembly.Location));
                var release = ReleaseFor(package);
                string json = ReleaseJson("v" + release.Version, AssetJson(size: release.PackageBytes.ToString(), digest: "\"sha256:" + release.Sha256 + "\""));
                download = (url, limit, token) => url == UpdateRelease.LatestUrl ? Encoding.UTF8.GetBytes(json) : new byte[1];
                WaitForDispatcherTask(run("CheckForUpdates", new object[] { false }));
                string shown = ShownText((StackPanel)field("updateNotes"));
                Check(shown.Contains("Added\n") && shown.Contains(ReleaseNotes.Bullet + "\nAdded a test.") && !shown.Contains("#"), "release notes are shown formatted instead of as Markdown");
                Check(((Button)field("updateInstallButton")).IsEnabled && File.ReadAllText(executable) == "ISOLATED CURRENT EXE",
                    "a newer release shows its notes and waits for the user before installing");
                var notes = (StackPanel)field("updateNotes"); var firstNote = notes.Children[0];
                object foundMessage = field("updateMessage"), foundColor = field("updateColor");
                var setStatus = typeof(MainWindow).GetMethod("SetUpdateStatus", members);
                setStatus.Invoke(window, new object[] { (LogMessage)"ISOLATED STATUS", "TextMuted" });
                Check(ReferenceEquals(notes.Children[0], firstNote), "a status change keeps the shown release notes instead of rebuilding them");
                setStatus.Invoke(window, new[] { foundMessage, foundColor });
                typeof(MainWindow).GetMethod("BuildUi", members).Invoke(window, null);
                Check(notice() == Visibility.Visible && status() == "A new version is available.", "rebuilding the page keeps the found update");
                WaitForDispatcherTask(run("InstallUpdate", null));
                Check(!window.RestartRequested && status().Contains("could not be verified") && status().Contains("keep using the current version") && ((Button)field("updateInstallButton")).IsEnabled,
                    "a failed update keeps the app running, explains what to do and can be retried");

                var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (sender, args) => closed.SetResult(true);
                download = (url, limit, token) => package;
                WaitForDispatcherTask(run("InstallUpdate", null)); WaitForDispatcherTask(closed.Task);
                Check(window.RestartRequested && File.Exists(executable + ".old") && File.ReadAllText(executable + ".old") == "ISOLATED CURRENT EXE", "an installed update closes the app for a restart even when closing goes to the tray");
                window.EndSession(); window = null;

                File.WriteAllText(settingsPath, "{\"Port\":0}"); requests = 0;
                open();
                WaitForDispatcherTask(run("CheckForUpdates", new object[] { false }));
                Check(requests == 0, "unreadable settings never enable the automatic check");
                download = (url, limit, token) => { throw new IOException("ISOLATED OFFLINE"); };
                save(); WaitForDispatcherTask(idle());
                Check(requests == 1, "saving over unreadable settings resumes the automatic check at once");

                // Windows may end the session while files are being replaced.
                using (var entered = new ManualResetEventSlim())
                using (var release2 = new ManualResetEventSlim()) {
                    typeof(MainWindow).GetField("availableUpdate", members).SetValue(window, ReleaseFor(package, "9.9.9"));
                    download = (url, limit, token) => { entered.Set(); release2.Wait(); return package; };
                    _ = run("InstallUpdate", null);
                    Check(entered.Wait(3000), "session shutdown regression starts an update");
                    Task.Delay(200).ContinueWith(_ => release2.Set());
                    window.EndSession();
                    Check(release2.IsSet && ((Task)field("updateWork")).IsCompleted && !window.RestartRequested, "session shutdown waits for the update files and never restarts the app");
                }
            } finally {
                if (window != null) { window.EndSession(); window.Close(); }
                Words.Language = language;
            }
        }, "Update page verification failed");
    }

    private static void TestRestartArguments(string folder)
    {
        Check(StartupOptions.Parse(new string[0]).RestartArguments == "", "a restart of the normal profile needs no arguments");
        string directory = Path.Combine(folder, "restart with spaces");
        Check(StartupOptions.Parse(new[] { "--data-dir", directory + "\\" }, path => path).RestartArguments == "--data-dir \"" + directory + "\"", "a restart keeps a custom data folder with spaces");
        Check(StartupOptions.Parse(new[] { "--data-dir", @"C:\" }, path => path).RestartArguments == "--data-dir \"C:\\\\\"", "a restart escapes the backslash of a volume root");
    }
}
