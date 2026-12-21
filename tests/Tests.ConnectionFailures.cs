using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Documents;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestFailedConnectionRounds()
    {
        Func<TimeSpan, CancellationToken, Task> quickDelay = (span, token) => Task.Delay(5, token);
        Func<int, DeviceChoice> advertising = address => new DeviceChoice { Address = (ulong)address, Name = "Sensor " + address, HasHeartRateService = true, Advertised = true };
        Func<AutoConnector, List<int>> record = auto => {
            var counts = new List<int>();
            auto.FailedRoundsChanged += count => { lock (counts) counts.Add(count); };
            return counts;
        };
        Func<List<int>, int[]> snapshot = counts => { lock (counts) return counts.ToArray(); };
        var config = new Settings();

        var fake = new FakeDiscovery();
        fake.Search = (n, token) => Task.FromResult(new List<DeviceChoice> { advertising(10) });
        fake.Connect = (d, n, token) => Task.FromException(new TimeoutException("Getting the heart-rate service timed out"));
        var auto = new AutoConnector(fake, quickDelay); var counts = record(auto);
        auto.Start(() => config);
        WaitUntil(() => snapshot(counts).Length >= AutoConnector.EscalationRounds); Stop(auto);
        Check(snapshot(counts).Take(AutoConnector.EscalationRounds).SequenceEqual(Enumerable.Range(1, AutoConnector.EscalationRounds)),
            "each round that reaches an advertising sensor without connecting adds one failed round");

        int quietRound = AutoConnector.EscalationRounds;
        fake = new FakeDiscovery();
        fake.Search = (n, token) => n == quietRound ? Task.FromResult(new List<DeviceChoice>())
            : n == quietRound + 1 ? Task.FromException<List<DeviceChoice>>(new Exception("Radio off"))
            : Task.FromResult(new List<DeviceChoice> { advertising(10) });
        fake.Connect = (d, n, token) => Task.FromException(new TimeoutException("timed out"));
        auto = new AutoConnector(fake, quickDelay); counts = record(auto);
        auto.Start(() => config);
        WaitUntil(() => snapshot(counts).Length >= AutoConnector.EscalationRounds + 1); Stop(auto);
        Check(snapshot(counts).Take(AutoConnector.EscalationRounds + 1).SequenceEqual(Enumerable.Range(1, AutoConnector.EscalationRounds - 1).Concat(new[] { 0, 1 })),
            "a round without an advertising sensor or with a failed scan ends the run, so only consecutive failed rounds count");

        fake = new FakeDiscovery();
        fake.Search = (n, token) => Task.FromResult(Enumerable.Range(1, AutoConnector.EscalationRounds).Select(advertising).ToList());
        fake.Connect = (d, n, token) => Task.FromException(new TimeoutException("timed out"));
        auto = new AutoConnector(fake, quickDelay); counts = record(auto);
        auto.Start(() => config);
        WaitUntil(() => snapshot(counts).Length >= 1); Stop(auto);
        Check(snapshot(counts)[0] == 1 && fake.ConnectCalls >= AutoConnector.EscalationRounds,
            "several nearby sensors failing in one round count as one failed round");

        fake = new FakeDiscovery();
        fake.Search = (n, token) => Task.FromResult(new List<DeviceChoice>());
        fake.Connect = (d, n, token) => Task.FromException(new Exception("Unreachable"));
        auto = new AutoConnector(fake, quickDelay); counts = record(auto);
        auto.Start(() => new Settings { LastAddress = 10, LastName = "HW706", LastDeviceVerified = true });
        WaitUntil(() => fake.ConnectCalls >= AutoConnector.EscalationRounds + 1); Stop(auto);
        Check(snapshot(counts).Length == 0, "a saved sensor that is switched off is not counted as a PC-side failure");

        fake = new FakeDiscovery();
        var connectedFake = fake;
        fake.Search = (n, token) => Task.FromResult(new List<DeviceChoice> { advertising(10) });
        fake.Connect = (d, n, token) => {
            if (n == 3) { connectedFake.ReportConnected(d); return Task.CompletedTask; }
            return n < 3 || n == 4 ? Task.FromException(new TimeoutException("timed out")) : Task.Delay(Timeout.Infinite, token);
        };
        auto = new AutoConnector(fake, quickDelay); counts = record(auto);
        auto.Start(() => config);
        WaitUntil(() => fake.ConnectCalls >= 5); Stop(auto);
        Check(snapshot(counts).SequenceEqual(new[] { 1, 2, 0, 1 }), "a connection ends the failed rounds, and a lost sensor that still advertises starts counting again");

        fake = new FakeDiscovery();
        connectedFake = fake;
        fake.Search = (n, token) => Task.FromResult(n == 1 ? new List<DeviceChoice> { advertising(10) } : new List<DeviceChoice>());
        fake.Connect = (d, n, token) => {
            if (n == 1) { connectedFake.ReportConnected(d); return Task.CompletedTask; }
            return n <= AutoConnector.EscalationRounds + 1 ? Task.FromException(new TimeoutException("timed out")) : Task.Delay(Timeout.Infinite, token);
        };
        auto = new AutoConnector(fake, quickDelay); counts = record(auto);
        auto.Start(() => config);
        WaitUntil(() => fake.ConnectCalls >= AutoConnector.EscalationRounds + 2); Stop(auto);
        Check(snapshot(counts).Length == 0, "reconnecting to a sensor that stopped advertising is not counted, even though it was advertising when first found");
    }

    private static void TestTroubleshootingLink(string folder)
    {
        RunOnSta(() => {
            string directory = Path.Combine(folder, "troubleshooting-link");
            new Settings { AutoConnect = false, CloseToTray = false, OscEnabled = false }.Save(Path.Combine(directory, "settings.json"));
            var window = new MainWindow(directory);
            try {
                const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
                var setState = typeof(MainWindow).GetMethod("SetState", members);
                var rounds = typeof(MainWindow).GetField("failedConnectionRounds", members);
                var render = typeof(MainWindow).GetMethod("RenderConnection", members);
                Action<ConnectionPhase, ConnectionProblem> report = (phase, problem) => setState.Invoke(window, new object[] { new ConnectionUpdate { Phase = phase, Problem = problem } });
                Action<int> failRounds = count => { rounds.SetValue(window, count); render.Invoke(window, null); };
                Func<TextBlock> advice = () => (TextBlock)typeof(MainWindow).GetField("advice", members).GetValue(window);
                Func<Hyperlink> link = () => advice().Inlines.OfType<Hyperlink>().FirstOrDefault();

                report(ConnectionPhase.Error, ConnectionProblem.Timeout);
                failRounds(AutoConnector.EscalationRounds - 1);
                Check(link() == null && advice().Text == ConnectionUpdate.Advice(ConnectionProblem.Timeout), "a few failed rounds keep the advice for that failure");
                failRounds(AutoConnector.EscalationRounds);
                Check(link() != null, "repeated failed rounds link to the troubleshooting page instead of repeating the same advice");
                report(ConnectionPhase.Retrying, ConnectionProblem.None);
                Check(link() != null, "the link stays while the app waits to reconnect");

                typeof(MainWindow).GetMethod("SaveClicked", members).Invoke(window, new object[] { null, null });
                Check(link() != null, "rebuilding the page keeps the troubleshooting link");

                report(ConnectionPhase.Searching, ConnectionProblem.NotFound);
                Check(link() == null && advice().Text == ConnectionUpdate.Advice(ConnectionProblem.NotFound), "a sensor that stopped advertising gets its own advice instead of the link");

                report(ConnectionPhase.AwaitingData, ConnectionProblem.None);
                Check(link() == null && advice().Text == "", "connecting to the sensor removes the troubleshooting link");
            } finally { window.EndSession(); window.Close(); }
        }, "Troubleshooting link verification failed");
    }
}
