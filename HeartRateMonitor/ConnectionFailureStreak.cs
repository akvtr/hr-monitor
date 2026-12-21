namespace HeartRateMonitor
{
    // A single timeout usually means range or interference, but the same failure repeating
    // round after round points at the PC's adapter or BLE stack, which the per-failure advice
    // never mentions. Counting attempts lets the UI switch to the troubleshooting page instead.
    internal sealed class ConnectionFailureStreak
    {
        internal const int EscalationThreshold = 5;
        private int count;
        internal int Count => count;
        internal bool Escalated => count >= EscalationThreshold;
        internal static bool Persistent(ConnectionProblem problem) =>
            problem == ConnectionProblem.Timeout || problem == ConnectionProblem.Unreachable || problem == ConnectionProblem.OpenFailed;
        // Each failed attempt reports exactly one Error update; the Retrying updates that follow repeat its problem.
        internal void Observe(ConnectionUpdate update)
        {
            if (update.Phase == ConnectionPhase.AwaitingData || update.Phase == ConnectionPhase.Receiving) count = 0;
            else if (update.Phase == ConnectionPhase.Error && Persistent(update.Problem)) count++;
        }
        internal void Reset() => count = 0;
    }
}
