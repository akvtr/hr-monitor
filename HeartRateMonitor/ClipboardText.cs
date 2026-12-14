using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HeartRateMonitor
{
    internal static class ClipboardText
    {
        internal const int MaximumAttempts = 10;
        private const int RetryDelayMilliseconds = 50;

        // Clipboard monitors hold the clipboard open briefly, so a single attempt often fails.
        internal static async Task CopyAsync(string text, Action<string> write = null, Func<Task> delay = null)
        {
            write = write ?? Write;
            delay = delay ?? (() => Task.Delay(RetryDelayMilliseconds));
            for (int attempt = 1; ; attempt++) {
                try { write(text); return; }
                catch (ExternalException) when (attempt < MaximumAttempts) { }
                await delay();
            }
        }
        // The WPF clipboard blocks the UI thread while it retries internally; this overload tries only once.
        private static void Write(string text) => System.Windows.Forms.Clipboard.SetDataObject(text, true, 0, 0);
    }
}
