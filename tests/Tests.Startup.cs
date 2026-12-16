using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestInstanceNotification()
    {
        string key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        Check(InstanceNotification.TryRestore(key, 0) == RestoreResult.Unavailable, "restore notification reports a missing primary without an unbounded wait");
        Throws<ArgumentOutOfRangeException>(() => InstanceNotification.TryRestore(key, -1), "restore notification rejects a negative wait timeout");
        using (var ready = new ManualResetEventSlim())
        {
            Task<RestoreResult> pending = Task.Run(() => { ready.Set(); return InstanceNotification.TryRestore(key, 3000); });
            Check(ready.Wait(1000), "second-instance notification starts before the primary creates its events");
            Thread.Sleep(50);
            Check(!pending.IsCompleted, "restore request waits while the primary events are not available yet");
            using (var host = new InstanceHost(key)) {
                Check(host.RestoreRequested.WaitOne(3000), "restore notification reaches events created during primary startup");
                Check(!pending.IsCompleted, "restore request waits for the primary to answer");
                host.Acknowledge();
                Check(pending.Wait(3000) && pending.Result == RestoreResult.Restored, "restore request reports a window the primary restored");
                Check(!host.RestoreRequested.WaitOne(0), "restore notification is consumed once by the primary");

                // A request that arrives while the window is open but is handled after shutdown began.
                pending = Task.Run(() => InstanceNotification.TryRestore(key, 3000));
                Check(host.RestoreRequested.WaitOne(3000), "restore request reaches a primary that is about to close");
                host.MarkClosing(); host.Acknowledge();
                Check(pending.Wait(3000) && pending.Result == RestoreResult.Closing, "a request queued before shutdown is answered as closing rather than restored");
                Check(InstanceNotification.TryRestore(key, 3000) == RestoreResult.Closing && !host.RestoreRequested.WaitOne(0),
                    "a closing primary is reported at once without being sent a restore request it would ignore");
            }
        }
        Check(InstanceNotification.TryRestore(key, 25) == RestoreResult.Unavailable, "restore notification times out when the primary events have been disposed");

        key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        Check(InstanceNotification.TryRestore(key, 0) == RestoreResult.Unavailable, "a fresh key has no primary");
        using (var primaryOwns = new ManualResetEventSlim())
        using (var beginClosing = new ManualResetEventSlim())
        using (var primaryClosing = new ManualResetEventSlim()) {
            // A mutex belongs to the thread that acquired it, so the isolated primary runs on its own thread.
            var primary = new Thread(() => {
                using (var mutex = new Mutex(true, "Local\\HeartRateMonitor-" + key))
                using (var host = new InstanceHost(key)) {
                    primaryOwns.Set(); beginClosing.Wait();
                    host.MarkClosing(); primaryClosing.Set();
                    Thread.Sleep(200);
                    mutex.ReleaseMutex();
                }
            });
            primary.Start();
            Check(primaryOwns.Wait(3000), "isolated primary holds the instance mutex");
            bool created;
            using (var second = new Mutex(true, "Local\\HeartRateMonitor-" + key, out created)) {
                Check(!created, "second process finds the instance mutex taken");
                Check(InstanceNotification.Join(second, key, 5000, 100) == InstanceJoin.Restored, "a request to an open primary that has not answered yet stays queued and counts as restored");
                beginClosing.Set();
                Check(primaryClosing.Wait(3000), "isolated primary starts shutting down");
                Check(InstanceNotification.Join(second, key, 0, 1000) == InstanceJoin.StillClosing, "second process reports a primary that is still shutting down after its wait");
                var waited = Stopwatch.StartNew();
                Check(InstanceNotification.Join(second, key, 5000, 1000) == InstanceJoin.Acquired && waited.ElapsedMilliseconds >= 100,
                    "second process waits for the closing primary to release the mutex and then starts itself");
                second.ReleaseMutex();
            }
            primary.Join();
        }

        // A primary that holds the mutex but has not published its events yet.
        key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        using (var starting = new Mutex(true, "Local\\HeartRateMonitor-" + key)) {
            InstanceJoin result = Task.Run(() => {
                using (var mutex = new Mutex(false, "Local\\HeartRateMonitor-" + key)) return InstanceNotification.Join(mutex, key, 5000, 100);
            }).Result;
            Check(result == InstanceJoin.AlreadyRunning, "second process reports a running primary whose events cannot be found");
            starting.ReleaseMutex();
        }

        // Requests sent together reach the primary as one, which acknowledges once.
        key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        using (var host = new InstanceHost(key)) {
            var together = new[] { Task.Run(() => InstanceNotification.TryRestore(key, 500)), Task.Run(() => InstanceNotification.TryRestore(key, 500)) };
            Check(host.RestoreRequested.WaitOne(3000), "the primary receives requests sent together");
            Thread.Sleep(100);
            host.Acknowledge();
            Check(Task.WaitAll(together, 3000) && together[0].Result == RestoreResult.Restored && together[1].Result == RestoreResult.Restored,
                "every request sent together counts as restored even though only one is acknowledged");
        }

        // A version before the closing event creates only the show event.
        key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        using (var legacy = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceNotification.EventName(key)))
            Check(InstanceNotification.TryRestore(key, 1000) == RestoreResult.Restored && legacy.WaitOne(1000), "an earlier version's primary is still asked to restore its window");

        // The previous primary releases the mutex before it disposes its events, so the next one can open them still marked closing.
        key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        using (var previous = new InstanceHost(key)) {
            previous.MarkClosing();
            using (var next = new InstanceHost(key)) {
                Check(!next.IsClosing, "a primary taking over from a closing one starts open for restore requests");
                Task<RestoreResult> pending = Task.Run(() => InstanceNotification.TryRestore(key, 3000));
                Check(next.RestoreRequested.WaitOne(3000), "the new primary receives restore requests while the old events are still open");
                next.Acknowledge();
                Check(pending.Wait(3000) && pending.Result == RestoreResult.Restored, "the new primary restores instead of being reported as closing");
            }
        }

        // Two launches during one shutdown: whichever takes over is restored by the other instead of it waiting out its timeout.
        key = "ISOLATED-TEST-" + Guid.NewGuid().ToString("N");
        using (var oldOwns = new ManualResetEventSlim())
        using (var newStarted = new ManualResetEventSlim())
        using (var restored = new ManualResetEventSlim())
        using (var launchesWaiting = new CountdownEvent(2)) {
            var old = new Thread(() => {
                using (var mutex = new Mutex(true, "Local\\HeartRateMonitor-" + key))
                using (var host = new InstanceHost(key)) {
                    host.MarkClosing(); oldOwns.Set();
                    launchesWaiting.Wait(3000); Thread.Sleep(100);
                    mutex.ReleaseMutex();
                    // Keep the old events alive while the next primary starts.
                    newStarted.Wait(3000);
                }
            });
            old.Start();
            Check(oldOwns.Wait(3000), "isolated old primary is shutting down while it holds the mutex");
            var results = new InstanceJoin[2];
            var waited = new long[2];
            var launches = new Thread[2];
            for (int i = 0; i < launches.Length; i++) {
                int index = i;
                launches[i] = new Thread(() => {
                    bool created;
                    using (var mutex = new Mutex(false, "Local\\HeartRateMonitor-" + key, out created)) {
                        var elapsed = Stopwatch.StartNew();
                        launchesWaiting.Signal();
                        results[index] = InstanceNotification.Join(mutex, key, 5000, 1000);
                        waited[index] = elapsed.ElapsedMilliseconds;
                        if (results[index] != InstanceJoin.Acquired) { restored.Set(); return; }
                        using (var host = new InstanceHost(key)) {
                            newStarted.Set();
                            if (host.RestoreRequested.WaitOne(5000)) host.Acknowledge();
                            restored.Wait(5000);
                        }
                        mutex.ReleaseMutex();
                    }
                });
                launches[i].Start();
            }
            foreach (var launch in launches) launch.Join();
            old.Join();
            Check(Array.IndexOf(results, InstanceJoin.Acquired) >= 0 && Array.IndexOf(results, InstanceJoin.Restored) >= 0,
                "one launch during shutdown takes over and the other restores it: " + string.Join(", ", results));
            Check(waited[Array.IndexOf(results, InstanceJoin.Restored)] < 4000, "the restoring launch does not wait out its shutdown timeout");
        }
    }

    private static void TestStartupOptions(string folder)
    {
        var normal = StartupOptions.Parse(new string[0]);
        Check(Path.IsPathRooted(normal.DataDirectory) && !normal.SmokeTest && !normal.Compact, "normal startup uses the default absolute data directory without test flags");
        string directory = Path.Combine(folder, "startup-options");
        var expected = StartupOptions.Parse(new[] { "--data-dir", directory });
        foreach (string variant in new[] { directory, directory + "\\", directory + "/", Path.Combine(directory, "."), directory.ToUpperInvariant() }) {
            var options = StartupOptions.Parse(new[] { "--data-dir", variant });
            Check(options.InstanceKey == expected.InstanceKey && string.Equals(options.DataDirectory, expected.DataDirectory, StringComparison.OrdinalIgnoreCase),
                "startup shares one instance identity across equivalent directory spelling: " + variant);
        }
        var root = StartupOptions.Parse(new[] { "--data-dir", Path.GetPathRoot(directory) });
        Check(root.DataDirectory == Path.GetPathRoot(directory), "startup normalization preserves the volume root separator");
        var smoke = StartupOptions.Parse(new[] { "--compact", "--smoke-test", "--data-dir", directory });
        Check(smoke.SmokeTest && smoke.Compact && smoke.DataDirectory == expected.DataDirectory, "startup parses test flags independently of argument order");
        foreach (var invalid in new[] {
            new[] { "--data-dir" }, new[] { "--data-dir", "" }, new[] { "--data-dir", (string)null },
            new[] { "--data-dir", "--smoke-test" }, new[] { "--unknown" },
            new[] { "--data-dir", directory, "--data-dir", directory }, new[] { "--smoke-test" },
            new[] { "--smoke-test", "--data-dir", normal.DataDirectory + "\\" }
        }) Throws<ArgumentException>(() => StartupOptions.Parse(invalid), "invalid startup arguments are rejected: " + string.Join(" ", invalid));
        Check(!Directory.Exists(directory), "startup option validation never creates directories or opens a database");

        string blocker = Path.Combine(folder, "not-a-directory.txt");
        File.WriteAllText(blocker, "preserve this file");
        foreach (string arguments in new[] { "--smoke-test --data-dir", "--smoke-test --data-dir \"" + blocker + "\"" }) {
            var info = new ProcessStartInfo(typeof(App).Assembly.Location, arguments) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            using (var process = Process.Start(info)) {
                Check(process.WaitForExit(5000) && process.ExitCode == 1, "invalid smoke startup exits cleanly without opening the normal profile: " + arguments);
                Check(!string.IsNullOrWhiteSpace(process.StandardError.ReadToEnd()), "smoke startup errors remain observable even when error.txt cannot be written");
            }
        }
        Check(File.ReadAllText(blocker) == "preserve this file", "failed smoke startup preserves the invalid data-directory target");
        TestStartupShortPathAliases(folder);
    }

    private static void TestStartupShortPathAliases(string folder)
    {
        const string alias = @"C:\HR-ALI~1", longName = @"C:\hr-alias-long-name";
        Func<string, string> resolver = path => path == alias ? longName : path == @"C:\" ? path : null;
        foreach (string variant in new[] { alias, alias + "\\" })
            Check(StartupOptions.Parse(new[] { "--data-dir", variant }, resolver).DataDirectory == longName, "startup expands a short directory alias: " + variant);
        Check(StartupOptions.Parse(new[] { "--data-dir", alias + @"\missing\child" }, resolver).DataDirectory == longName + @"\missing\child",
            "startup expands the existing ancestor and keeps directories that do not exist yet");
        Check(StartupOptions.Parse(new[] { "--data-dir", alias }, path => null).DataDirectory == alias, "startup keeps the written path when Windows cannot expand any part of it");

        // The fake alias keeps this check away from the real normal profile on disk.
        string normalDirectory = StartupOptions.Parse(new string[0]).DataDirectory;
        Func<string, string> normalAlias = path => path == alias ? normalDirectory : path;
        var normal = StartupOptions.Parse(new string[0], normalAlias);
        Check(StartupOptions.Parse(new[] { "--data-dir", alias }, normalAlias).InstanceKey == normal.InstanceKey, "a short alias of the normal profile shares its instance identity");
        Throws<ArgumentException>(() => StartupOptions.Parse(new[] { "--smoke-test", "--data-dir", alias }, normalAlias), "smoke startup rejects a short alias of the normal profile");

        // Real aliases depend on the volume's 8.3 setting, so this part only runs where one exists.
        string directory = Path.Combine(folder, "startup directory with a long name");
        Directory.CreateDirectory(directory);
        var shortName = new StringBuilder(ShortPathCapacity);
        int length = GetShortPathNameW(directory, shortName, shortName.Capacity);
        Check(length > 0 && length < shortName.Capacity, "the test can read the short form of an isolated directory");
        if (string.Equals(shortName.ToString(), directory, StringComparison.OrdinalIgnoreCase)) return;
        foreach (string suffix in new[] { "", @"\missing\child" }) {
            var fromLong = StartupOptions.Parse(new[] { "--data-dir", directory + suffix });
            var fromShort = StartupOptions.Parse(new[] { "--data-dir", shortName + suffix });
            Check(fromShort.InstanceKey == fromLong.InstanceKey && string.Equals(fromShort.DataDirectory, fromLong.DataDirectory, StringComparison.OrdinalIgnoreCase),
                "long and real 8.3 paths share one instance identity: " + shortName + suffix);
        }
    }

    private const int ShortPathCapacity = 1024;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetShortPathNameW(string longPath, StringBuilder shortPath, int capacity);
}
