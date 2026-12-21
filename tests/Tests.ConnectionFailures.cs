using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Documents;
using HeartRateMonitor;

internal static partial class Tests
{
    private static void TestConnectionFailureStreak()
    {
        var streak = new ConnectionFailureStreak();
        Action<ConnectionPhase, ConnectionProblem> observe = (phase, problem) => streak.Observe(new ConnectionUpdate { Phase = phase, Problem = problem });
        for (int i = 1; i < ConnectionFailureStreak.EscalationThreshold; i++) {
            observe(ConnectionPhase.Error, ConnectionProblem.Timeout);
            observe(ConnectionPhase.Retrying, ConnectionProblem.Timeout);
        }
        Check(streak.Count == ConnectionFailureStreak.EscalationThreshold - 1 && !streak.Escalated, "retry updates that repeat a failure are not counted as another attempt");
        observe(ConnectionPhase.Error, ConnectionProblem.Unreachable);
        Check(streak.Escalated, "timeouts and unreachable failures together reach the escalation threshold");
        observe(ConnectionPhase.AwaitingData, ConnectionProblem.None);
        Check(streak.Count == 0, "a connection that reaches the sensor ends the failure streak");

        observe(ConnectionPhase.Error, ConnectionProblem.Permission);
        observe(ConnectionPhase.Error, ConnectionProblem.Busy);
        observe(ConnectionPhase.Error, ConnectionProblem.NoData);
        Check(streak.Count == 0, "failures with their own specific advice do not escalate to the troubleshooting page");
        for (int i = 0; i < ConnectionFailureStreak.EscalationThreshold; i++) observe(ConnectionPhase.Error, ConnectionProblem.OpenFailed);
        Check(streak.Escalated, "a device that repeatedly cannot be opened escalates");
        streak.Reset();
        Check(!streak.Escalated, "a new connection attempt by the user starts a new streak");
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
                Action<ConnectionPhase, ConnectionProblem> report = (phase, problem) => setState.Invoke(window, new object[] { new ConnectionUpdate { Phase = phase, Problem = problem } });
                Func<TextBlock> advice = () => (TextBlock)typeof(MainWindow).GetField("advice", members).GetValue(window);
                Func<Hyperlink> link = () => advice().Inlines.OfType<Hyperlink>().FirstOrDefault();

                for (int i = 1; i < ConnectionFailureStreak.EscalationThreshold; i++) { report(ConnectionPhase.Error, ConnectionProblem.Timeout); report(ConnectionPhase.Retrying, ConnectionProblem.None); }
                Check(link() == null && advice().Text == ConnectionUpdate.Advice(ConnectionProblem.Timeout), "a few failures keep the advice for that failure");
                report(ConnectionPhase.Error, ConnectionProblem.Timeout);
                Check(link() != null, "repeated failures link to the troubleshooting page instead of repeating the same advice");
                report(ConnectionPhase.Retrying, ConnectionProblem.None);
                Check(link() != null, "the link stays while the app waits to reconnect");

                typeof(MainWindow).GetMethod("SaveClicked", members).Invoke(window, new object[] { null, null });
                Check(link() != null, "rebuilding the page keeps the troubleshooting link");

                report(ConnectionPhase.AwaitingData, ConnectionProblem.None);
                Check(link() == null && advice().Text == "", "connecting to the sensor removes the troubleshooting link");
            } finally { window.EndSession(); window.Close(); }
        }, "Troubleshooting link verification failed");
    }
}
