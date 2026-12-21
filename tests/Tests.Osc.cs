using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestPresentationAndOsc(string folder)
    {
        Check(ConnectionUpdate.Classify(new UnauthorizedAccessException("AccessDenied")) == ConnectionProblem.Permission, "permission failure has actionable category");
        Check(ConnectionUpdate.Classify(new UnauthorizedAccessException("SharingViolation")) == ConnectionProblem.Busy, "sharing violation differs from permission denial");
        Check(ConnectionUpdate.Classify(new Exception("Unreachable")) == ConnectionProblem.Unreachable, "unreachable category");
        Check(ConnectionUpdate.Classify(new OperationCanceledException()) == ConnectionProblem.Timeout, "timeout category");
        Check(ConnectionUpdate.Classify(new TimeoutException("ISOLATED TIMEOUT")) == ConnectionProblem.Timeout, "timeout exceptions are classified by type independently of localized message text");
        Check(ConnectionUpdate.Classify(new InvalidOperationException("機器を開けません。電源とBluetoothの利用許可を確認してください。")) == ConnectionProblem.OpenFailed, "a device that Windows cannot open has its own category");
        Check(ConnectionUpdate.Classify(new InvalidOperationException("登録済み心拍サービスを開けません。")) == ConnectionProblem.OpenFailed, "a registered service that Windows cannot open has the same category");
        Check(ConnectionUpdate.Classify(new InvalidOperationException("心拍サービスを共有モードで開けません: Unknown")) == ConnectionProblem.Other, "a service that opened but refused shared mode is not an open failure");
        Words.Language = "en";
        Check(ConnectionUpdate.Name(ConnectionPhase.AwaitingData).Contains("awaiting") && ConnectionUpdate.Name(ConnectionPhase.Receiving).Contains("Receiving"), "service connection differs from actual samples in English");
        Check(ConnectionUpdate.Advice(ConnectionProblem.Permission).Contains("permissions"), "English recovery advice");
        Words.Language = "ja";
        var config = new Settings { Language = "en", CloseToTray = false };
        var path = Path.Combine(folder, "language.json"); config.Save(path);
        Check(Settings.Load(path).Language == "en" && !Settings.Load(path).CloseToTray, "language and tray preference survive restart");
        config.Language = "xx"; Throws(config.Validate, "unsupported language rejected"); config.Language = "ja";
        var database = Path.Combine(folder, "osc-test-isolation.db");
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            receiver.Client.ReceiveTimeout = 2000;
            config.Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port;
            var engine = new RecordingEngine(database, config);
            OscTransmission sent = null; engine.Transmitted += value => sent = value;
            engine.TestAsync(80).GetAwaiter().GetResult();
            IPEndPoint remote = null;
            var integer = receiver.Receive(ref remote); var percent = receiver.Receive(ref remote);
            Check(Type(integer) == 'i' && Bits(integer) == 80 && Type(percent) == 'f' && Bits(percent) == BitConverter.ToInt32(BitConverter.GetBytes(0.4f), 0), "one-shot test sends configured Int and Float datagrams");
            Check(sent != null && sent.Test && sent.Integer == 80 && sent.Percent == 0.4f && sent.Endpoint.EndsWith(":" + config.Port), "OSC status reports actual test payload and endpoint");
            using (var store = new Store(database)) Check(store.Bounds() == null && store.Query(0, long.MaxValue).Count == 0, "OSC test never creates a stored measurement");
            config.OscEnabled = false; engine.Configure(config);
            Throws(() => engine.TestAsync(90).GetAwaiter().GetResult(), "OSC test respects disabled output");
            Check(receiver.Available == 0, "disabled OSC test sends no datagram");
            engine.Accept(new Reading { UnixMs = 1000, Bpm = 75, Device = "isolated test", Session = "test" });
            engine.Accept(new Reading { UnixMs = 2000, Bpm = 76, Device = "isolated test", Session = "test" });
            engine.StopAsync().GetAwaiter().GetResult();
            using (var store = new Store(database)) { var bounds = store.Bounds(); Check(bounds.From == 1000 && bounds.To == 2001, "history bounds include final sample in half-open window"); }
        }
    }

    private static void TestCustomOscTransmission(string folder)
    {
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            receiver.Client.ReceiveTimeout = 2000;
            var config = new Settings {
                Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port,
                IntParameter = "Custom/Bpm", FloatParameter = "/avatar/parameters/Custom/Percent",
                PercentMin = 100, PercentMax = 300
            };
            var engine = new RecordingEngine(Path.Combine(folder, "custom-osc.db"), config);
            OscTransmission sent = null;
            engine.Transmitted += value => sent = value;
            try {
                engine.TestAsync(175).GetAwaiter().GetResult();
                IPEndPoint remote = null;
                var integer = receiver.Receive(ref remote);
                var floating = receiver.Receive(ref remote);
                Check(sent != null && sent.Test && sent.IntAddress == Address(integer) && sent.FloatAddress == Address(floating) &&
                    sent.Integer == Bits(integer) && sent.Percent == BitConverter.ToSingle(BitConverter.GetBytes(Bits(floating)), 0),
                    "custom OSC status matches the actual transmitted addresses and payloads");
                Check(Address(integer) == "/avatar/parameters/Custom/Bpm" && Type(integer) == 'i' && Bits(integer) == 175 &&
                    Address(floating) == "/avatar/parameters/Custom/Percent" && Type(floating) == 'f' && sent.Percent == 0.375f,
                    "custom OSC transmission preserves configured names, types and conversion bounds");
            } finally { engine.StopAsync().GetAwaiter().GetResult(); }
        }
    }

    private static void TestOscReceiveTimeout(string folder)
    {
        string legacyPath = Path.Combine(folder, "osc-timeout-legacy.json");
        File.WriteAllText(legacyPath, "{\"OscEnabled\":true}");
        var legacy = Settings.Load(legacyPath);
        Check(new Settings().OscZeroOnTimeout, "new settings default to sending both OSC values as zero on timeout");
        Check(legacy.OscZeroOnTimeout && legacy.OscTimeoutSeconds == 5, "settings without an OSC timeout mode default to zeros after five seconds");
        Check(legacy.OscTimeoutInt == 0 && legacy.OscTimeoutFloat == 0, "legacy settings preserve zero fallback payloads");
        foreach (int integer in new[] { -1, 256 })
            Throws(() => new Settings { OscTimeoutInt = integer }.Validate(), "invalid timeout Int fallback: " + integer);
        foreach (float floating in new[] { -0.01f, 1.01f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Throws(() => new Settings { OscTimeoutFloat = floating }.Validate(), "invalid timeout Float fallback: " + floating);
        new Settings { OscTimeoutInt = 255, OscTimeoutFloat = 1 }.Validate();
        File.WriteAllText(legacyPath, "{\"OscZeroOnTimeout\":false,\"OscTimeoutSeconds\":12}");
        var savedKeepLast = Settings.Load(legacyPath);
        Check(!savedKeepLast.OscZeroOnTimeout && savedKeepLast.OscTimeoutSeconds == 12, "an explicitly saved keep-last mode and interval are preserved");
        foreach (int seconds in new[] { 0, -1, 3601 }) {
            var invalid = new Settings { OscTimeoutSeconds = seconds };
            Throws(invalid.Validate, "invalid OSC receive timeout: " + seconds);
        }
        new Settings { OscTimeoutSeconds = 1 }.Validate();
        new Settings { OscTimeoutSeconds = 3600 }.Validate();
        string configPath = Path.Combine(folder, "osc-timeout-settings.json");
        new Settings { OscZeroOnTimeout = true, OscTimeoutSeconds = 12, OscTimeoutInt = 42, OscTimeoutFloat = 0.75f }.Save(configPath);
        var loaded = Settings.Load(configPath);
        Check(loaded.OscZeroOnTimeout && loaded.OscTimeoutSeconds == 12, "OSC timeout settings survive save and reload");
        Check(loaded.OscTimeoutInt == 42 && loaded.OscTimeoutFloat == 0.75f, "custom fallback values survive save and reload");

        string database = Path.Combine(folder, "osc-timeout.db");
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            receiver.Client.ReceiveTimeout = 3000;
            var config = new Settings { Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port, OscZeroOnTimeout = false, OscTimeoutSeconds = 1, PercentMin = 40, PercentMax = 200,
                IntParameter = "Timeout/Int", FloatParameter = "Timeout/Float" };
            var transmissions = new System.Collections.Concurrent.ConcurrentQueue<OscTransmission>();
            var engine = new RecordingEngine(database, config);
            engine.Transmitted += transmissions.Enqueue;
            Action<int, float> receive = (integer, percent) => {
                IPEndPoint remote = null;
                byte[] a = receiver.Receive(ref remote), b = receiver.Receive(ref remote);
                Check(Address(a) == Settings.Address(config.IntParameter) && Type(a) == 'i' && Bits(a) == integer &&
                    Address(b) == Settings.Address(config.FloatParameter) && Type(b) == 'f' && Bits(b) == BitConverter.ToInt32(BitConverter.GetBytes(percent), 0),
                    "timeout pipeline emits both configured addresses, correct types and exact values");
            };
            try {
                engine.TestAsync(80).GetAwaiter().GetResult(); receive(80, 0.25f);
                Thread.Sleep(1200);
                Check(receiver.Available == 0, "keep-last mode leaves the receiver unchanged after the interval");
                config.OscZeroOnTimeout = true; engine.Configure(config);
                receive(0, 0);
                WaitUntil(() => transmissions.Any(t => t.Timeout));
                Check(transmissions.Last().Timeout && !transmissions.Last().Test, "startup silence produces an explicitly identified timeout transmission");
                using (var store = new Store(database)) Check(store.Bounds() == null, "timeout zeros do not fabricate a stored reading");
                Thread.Sleep(1200);
                Check(receiver.Available == 0, "a silent period sends zeros once without repeated packets");
                config.OscTimeoutInt = 42; config.OscTimeoutFloat = 0.75f; engine.Configure(config);
                receive(42, 0.75f);
                WaitUntil(() => transmissions.Last().Integer == 42);
                Check(transmissions.Last().Timeout && transmissions.Last().Percent == 0.75f, "changing fallback during silence sends raw configured values and matching timeout status");
                engine.Configure(config);
                Thread.Sleep(200);
                Check(receiver.Available == 0, "saving unchanged fallback values does not rearm timeout transmission");
                engine.Accept(new Reading { UnixMs = 1000, Bpm = 80 }); receive(80, 0.25f);
                Thread.Sleep(600);
                engine.Accept(new Reading { UnixMs = 2000, Bpm = 0, Contact = false });
                Thread.Sleep(600);
                Check(receiver.Available == 0, "even a no-contact notification restarts the receive timer without sending a live value");
                receive(42, 0.75f);
                engine.Accept(new Reading { UnixMs = 3000, Bpm = 120 }); receive(120, 0.5f);
                WaitUntil(() => transmissions.Last().Integer == 120);
                Check(!transmissions.Last().Timeout, "valid reception resumes normal output after timeout zeros");
                config.OscZeroOnTimeout = false; engine.Configure(config);
                Thread.Sleep(1200);
                Check(receiver.Available == 0, "switching to keep-last cancels the pending timeout");
                config.OscEnabled = false; config.OscZeroOnTimeout = true; engine.Configure(config);
                Thread.Sleep(1200);
                Check(receiver.Available == 0, "disabled OSC suppresses timeout zeros");
                config.OscEnabled = true; engine.Configure(config); receive(42, 0.75f);
                engine.TestAsync(80).GetAwaiter().GetResult(); receive(80, 0.25f); receive(42, 0.75f);
                Check(transmissions.Count(t => t.Test) == 2, "one-shot tests stay separate and do not restart the receive timer");
            } finally { engine.StopAsync().GetAwaiter().GetResult(); }
            using (var store = new Store(database)) Check(store.Query(0, long.MaxValue).Count == 3, "only the three real notifications are stored across timeout and test transmissions");
        }
    }

    private const int TransmitNormally = 0, FailBeforeSending = 1, FailAfterSending = 2;

    private static void TestOscTimeoutRetry(string folder)
    {
        string database = Path.Combine(folder, "osc-timeout-retry.db");
        var retryDelay = TimeSpan.FromMilliseconds(200);
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            receiver.Client.ReceiveTimeout = 3000;
            var config = new Settings { Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port, OscZeroOnTimeout = true, OscTimeoutSeconds = 1,
                OscTimeoutInt = 42, OscTimeoutFloat = 0.75f, IntParameter = "Retry/Int", FloatParameter = "Retry/Float" };
            int mode = FailBeforeSending;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var attempts = new System.Collections.Concurrent.ConcurrentQueue<TimeSpan>();
            var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var engine = new RecordingEngine(database, config, TimeSpan.FromMinutes(1), timeoutRetryDelay: retryDelay, transmit: (sender, settings, values) => {
                attempts.Enqueue(clock.Elapsed);
                int current = Volatile.Read(ref mode);
                if (current == FailBeforeSending) throw new SocketException((int)SocketError.NetworkUnreachable);
                sender.Send(settings, values);
                if (current == FailAfterSending) throw new SocketException((int)SocketError.NetworkUnreachable);
            });
            engine.OscFailed += failures.Enqueue;
            Action receiveFallback = () => {
                IPEndPoint remote = null;
                byte[] a = receiver.Receive(ref remote), b = receiver.Receive(ref remote);
                Check(Bits(a) == 42 && Bits(b) == BitConverter.ToInt32(BitConverter.GetBytes(0.75f), 0), "a timeout retry sends both fallback values");
            };
            try {
                WaitUntil(() => attempts.Count >= 3);
                var times = attempts.ToArray();
                Check(failures.Count >= 3 && receiver.Available == 0, "each failed timeout send is reported and sends nothing");
                Check(times[1] - times[0] >= retryDelay - TimeSpan.FromMilliseconds(20) && times[2] - times[1] >= retryDelay + retryDelay - TimeSpan.FromMilliseconds(20),
                    "failed timeout sends are retried with a doubling delay instead of every poll");

                Volatile.Write(ref mode, TransmitNormally);
                receiveFallback();
                int afterRecovery = attempts.Count;
                Thread.Sleep(1200);
                Check(receiver.Available == 0 && attempts.Count == afterRecovery, "a successful retry ends retries for the silent period");

                engine.Accept(new Reading { UnixMs = 1000, Bpm = 80 });
                IPEndPoint live = null;
                Check(Bits(receiver.Receive(ref live)) == 80, "a reading is sent normally after recovery"); receiver.Receive(ref live);
                Volatile.Write(ref mode, FailAfterSending);
                receiveFallback();
                int failuresBeforeResend = failures.Count;
                Volatile.Write(ref mode, TransmitNormally);
                receiveFallback();
                Thread.Sleep(600);
                Check(failuresBeforeResend > 0 && receiver.Available == 0, "values sent before an exception are resent together once, then not repeated");

                engine.Accept(new Reading { UnixMs = 2000, Bpm = 80 });
                receiver.Receive(ref live); receiver.Receive(ref live);
                Volatile.Write(ref mode, FailBeforeSending);
                int failuresBeforeSilence = failures.Count;
                WaitUntil(() => failures.Count > failuresBeforeSilence);
                config.OscEnabled = false; engine.Configure(config);
                Thread.Sleep(300);
                int afterDisable = attempts.Count;
                Thread.Sleep(1200);
                Check(attempts.Count == afterDisable, "disabling OSC stops pending timeout retries");
                Volatile.Write(ref mode, TransmitNormally);
                config.OscEnabled = true; engine.Configure(config);
                receiveFallback();
            } finally { engine.StopAsync().GetAwaiter().GetResult(); }
            using (var store = new Store(database)) Check(store.Query(0, long.MaxValue).Count == 2, "timeout retries create no stored readings");
        }
    }

    private static void TestOscClearOnExit(string folder)
    {
        foreach (bool keepLast in new[] { true, false }) {
            string database = Path.Combine(folder, "osc-exit-" + keepLast + ".db");
            using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
                receiver.Client.ReceiveTimeout = 2000;
                var config = new Settings { Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port, OscZeroOnTimeout = !keepLast, OscTimeoutSeconds = 3600,
                    OscTimeoutInt = 42, OscTimeoutFloat = 0.75f, IntParameter = "Exit/Int", FloatParameter = "Exit/Float" };
                var transmissions = new System.Collections.Concurrent.ConcurrentQueue<OscTransmission>();
                var engine = new RecordingEngine(database, config);
                engine.Transmitted += transmissions.Enqueue;
                engine.Accept(new Reading { UnixMs = 1000, Bpm = 80 });
                engine.Accept(new Reading { UnixMs = 2000, Bpm = 90 });
                engine.StopAsync().GetAwaiter().GetResult();
                IPEndPoint remote = null;
                var received = new System.Collections.Generic.List<byte[]>();
                for (int i = 0; i < 6; i++) received.Add(receiver.Receive(ref remote));
                Check(Bits(received[0]) == 80 && Bits(received[2]) == 90, "queued readings are sent before the exit clear; keepLast=" + keepLast);
                Check(Address(received[4]) == Settings.Address(config.IntParameter) && Type(received[4]) == 'i' && Bits(received[4]) == 0 &&
                    Address(received[5]) == Settings.Address(config.FloatParameter) && Type(received[5]) == 'f' && Bits(received[5]) == BitConverter.ToInt32(BitConverter.GetBytes(0f), 0),
                    "exit clears both configured parameters to zero regardless of fallback values; keepLast=" + keepLast);
                Check(receiver.Available == 0 && transmissions.Count == 2, "exit clear is sent once and is not reported as a live transmission; keepLast=" + keepLast);
                using (var store = new Store(database)) Check(store.Query(0, long.MaxValue).Count == 2, "exit clear creates no stored reading; keepLast=" + keepLast);
            }
        }

        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            var config = new Settings { Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port, OscEnabled = false };
            new RecordingEngine(Path.Combine(folder, "osc-exit-disabled.db"), config).StopAsync().GetAwaiter().GetResult();
            Thread.Sleep(50);
            Check(receiver.Available == 0, "disabled OSC sends no exit clear");
        }

        string failureDatabase = Path.Combine(folder, "osc-exit-failure.db");
        var failing = new RecordingEngine(failureDatabase, new Settings { OscEnabled = false });
        var failures = new System.Collections.Generic.List<string>();
        failing.OscFailed += failures.Add;
        failing.Accept(new Reading { UnixMs = 1000, Bpm = 80 });
        // Validation rejects unusable endpoints, so reach the send failure by replacing the applied snapshot.
        typeof(RecordingEngine).GetField("settings", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(failing, new Settings { Host = "invalid", OscZeroOnTimeout = false });
        failing.StopAsync().GetAwaiter().GetResult();
        Check(failures.Count > 0, "a failed exit clear is reported instead of being treated as sent");
        using (var store = new Store(failureDatabase)) Check(store.Query(0, long.MaxValue).Count == 1, "a failed exit clear does not lose accepted readings");

        RunOnSta(() => {
            foreach (bool sessionEnding in new[] { false, true }) {
                string directory = Path.Combine(folder, "osc-exit-window-" + sessionEnding);
                using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
                    receiver.Client.ReceiveTimeout = 2000;
                    new Settings { AutoConnect = false, CloseToTray = false, OyasumiEnabled = false, OscZeroOnTimeout = false, Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port }
                        .Save(Path.Combine(directory, "settings.json"));
                    var window = new MainWindow(directory);
                    try {
                        if (sessionEnding) window.EndSession();
                        else {
                            var closed = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                            window.Closed += (sender, args) => closed.SetResult(true);
                            window.Close();
                            WaitForDispatcherTask(closed.Task);
                        }
                        IPEndPoint remote = null;
                        Check(Bits(receiver.Receive(ref remote)) == 0 && Bits(receiver.Receive(ref remote)) == 0, "window shutdown clears OSC values; sessionEnding=" + sessionEnding);
                    } finally { window.EndSession(); window.Close(); }
                }
            }
        }, "OSC exit clear window verification failed");
    }

    private static void TestOscSenderLifecycle()
    {
        using (var first = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var second = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var sender = new OscSender()) {
            first.Client.ReceiveTimeout = 2000; second.Client.ReceiveTimeout = 2000;
            var config = new Settings { Port = ((IPEndPoint)first.Client.LocalEndPoint).Port, PercentMin = 40, PercentMax = 200 };
            Check(config.Percent(int.MinValue) == 0 && config.Percent(int.MaxValue) == 1, "percent conversion clamps extreme integers without subtraction overflow");
            sender.Send(config, int.MinValue);
            IPEndPoint remote = null;
            Check(Bits(first.Receive(ref remote)) == 0 && Bits(first.Receive(ref remote)) == 0,
                "OSC negative extreme sends consistent zero integer and percent values");
            config.Port = ((IPEndPoint)second.Client.LocalEndPoint).Port;
            sender.Send(config, int.MaxValue);
            Check(Bits(second.Receive(ref remote)) == 255 && Bits(second.Receive(ref remote)) == BitConverter.ToInt32(BitConverter.GetBytes(1f), 0) && first.Available == 0,
                "OSC endpoint change routes both clamped values only to the new destination");
            config.Host = "invalid";
            Throws<FormatException>(() => sender.Send(config, 80), "OSC reports invalid endpoint configuration");
            config.Host = "127.0.0.1";
            sender.Send(config, 80);
            Check(Bits(second.Receive(ref remote)) == 80 && Bits(second.Receive(ref remote)) == BitConverter.ToInt32(BitConverter.GetBytes(0.25f), 0),
                "OSC sender recovers after an endpoint configuration failure");
            sender.Dispose(); sender.Dispose();
            config.Port = ((IPEndPoint)first.Client.LocalEndPoint).Port;
            Throws<ObjectDisposedException>(() => sender.Send(config, 80), "disposed OSC sender cannot reopen a socket for a changed endpoint");
            config.OscEnabled = false;
            Throws<ObjectDisposedException>(() => sender.Send(config, 80), "disabled output does not hide use of a disposed OSC sender");
            Throws<ObjectDisposedException>(() => sender.Send(config, new OscValues(config, 80)), "recording payloads also reject a disposed OSC sender");
            Check(first.Available == 0 && second.Available == 0, "disposed OSC sender emits no datagrams");
        }
    }

    private static void TestOscPacketBoundaries()
    {
        Check(OscSender.Packet("/", 'i', int.MaxValue).SequenceEqual(new byte[] { 47, 0, 0, 0, 44, 105, 0, 0, 127, 255, 255, 255 }),
            "OSC root address and maximum integer retain exact padding and network byte order");
        Check(OscSender.Packet("/xx", 'i', int.MinValue).SequenceEqual(new byte[] { 47, 120, 120, 0, 44, 105, 0, 0, 128, 0, 0, 0 }),
            "OSC address terminator aligns at the end of a block and preserves a negative integer");
        Check(OscSender.Packet("/xxx", 'f', 0x3F800000).SequenceEqual(new byte[] { 47, 120, 120, 120, 0, 0, 0, 0, 44, 102, 0, 0, 63, 128, 0, 0 }),
            "OSC address ending on a block boundary receives a complete terminator block");
        Check(OscSender.Packet("/xxxx", 'i', -1).SequenceEqual(new byte[] { 47, 120, 120, 120, 120, 0, 0, 0, 44, 105, 0, 0, 255, 255, 255, 255 }),
            "OSC address padding and all-one payload bytes remain exact");
        foreach (char type in new[] { 'c', 'r', 'm' }) {
            byte[] packet = OscSender.Packet("/x", type, 0x11223344);
            Check(Type(packet) == type && Bits(packet) == 0x11223344, "OSC retains existing fixed-width extension type " + type);
        }
        Throws<ArgumentNullException>(() => OscSender.Packet(null, 'i', 0), "OSC packet rejects a missing address explicitly");
        foreach (string address in new[] { "", "x", "/x\0tail", "/x y", "/心拍", "/x\n" })
            Throws<ArgumentException>(() => OscSender.Packet(address, 'i', 0), "OSC packet rejects malformed address " + address.Replace("\0", "\\0").Replace("\n", "\\n"));
        foreach (char type in new[] { 's', 'h', 'T', '\0', '\u0100' })
            Throws<ArgumentOutOfRangeException>(() => OscSender.Packet("/x", type, 0), "OSC packet rejects type tags that cannot encode one 32-bit argument: " + (int)type);
    }

    private static void TestOscPackets()
    {
        var settings = new Settings();
        var packet = OscSender.Packet("/x", 'i', 72);
        Check(packet.SequenceEqual(new byte[] { 47, 120, 0, 0, 44, 105, 0, 0, 0, 0, 0, 72 }), "OSC byte-for-byte encoding and alignment");
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var sender = new OscSender()) {
            settings.Port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port; receiver.Client.ReceiveTimeout = 2000;
            sender.Send(settings, 100); IPEndPoint remote = null;
            var a = receiver.Receive(ref remote); var b = receiver.Receive(ref remote);
            Check(Address(a) == "/avatar/parameters/VRCOSC/Heartrate/Value" && Type(a) == 'i' && Bits(a) == 100, "UDP Int address, type and value");
            Check(Address(b) == "/avatar/parameters/HRPercent" && Type(b) == 'f' && BitConverter.ToSingle(BitConverter.GetBytes(Bits(b)), 0) == 0.5f, "UDP Float address, type and value");
            sender.Send(settings, 300); a = receiver.Receive(ref remote); b = receiver.Receive(ref remote);
            Check(Bits(a) == 255 && BitConverter.ToSingle(BitConverter.GetBytes(Bits(b)), 0) == 1, "VRChat Int and Float range limits");
            settings.OscEnabled = false; sender.Send(settings, 80); Thread.Sleep(50); Check(receiver.Available == 0, "OSC disabled emits no datagrams");
        }
    }
}
