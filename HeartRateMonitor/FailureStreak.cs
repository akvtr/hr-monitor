using System;

namespace HeartRateMonitor
{
    // A lasting failure can repeat every second. Logging only its first occurrence and the
    // recovery keeps the original cause from being rotated out of the log.
    internal sealed class FailureStreak
    {
        private string message;
        private int count;
        // Returns true when this failure differs from the previous one and should be logged.
        internal bool Record(Exception error)
        {
            bool changed = count == 0 || error.Message != message;
            message = error.Message; count++;
            return changed;
        }
        // Returns the number of failures since the last success.
        internal int Reset()
        {
            int failures = count;
            message = null; count = 0;
            return failures;
        }
    }
}
