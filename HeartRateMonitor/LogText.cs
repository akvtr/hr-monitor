using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace HeartRateMonitor
{
    // Logs are always English, while exception messages shown in the UI follow the display language.
    // The app's own exceptions therefore carry a separate English text for the log.
    internal static class LogText
    {
        private const string EnglishKey = "HeartRateMonitor.LogText";
        private static readonly Regex StackFrame = new Regex(@"^   \S+ (?=\S+\()", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex RethrowSeparator = new Regex(@"^--- [^\r\n]+ ---(?=\r?$)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        internal static TException WithLogText<TException>(this TException error, string english) where TException : Exception
        {
            error.Data[EnglishKey] = english;
            return error;
        }
        internal static string Message(Exception error) => error.Data[EnglishKey] as string ?? error.Message;
        internal static string Details(Exception error)
        {
            var thread = Thread.CurrentThread;
            var culture = thread.CurrentUICulture;
            string text;
            try {
                thread.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                text = ReplaceMessages(error.ToString(), error);
            } finally { thread.CurrentUICulture = culture; }
            // Stack traces captured before a rethrow keep the labels of the Windows display language.
            text = StackFrame.Replace(text, "   at ");
            return RethrowSeparator.Replace(text, "--- End of stack trace from previous location where exception was thrown ---");
        }
        private static string ReplaceMessages(string text, Exception error)
        {
            string english = Message(error);
            if (english != error.Message && error.Message.Length > 0) text = text.Replace(error.Message, english);
            if (error is AggregateException aggregate) {
                foreach (var inner in aggregate.InnerExceptions) text = ReplaceMessages(text, inner);
                return text;
            }
            return error.InnerException == null ? text : ReplaceMessages(text, error.InnerException);
        }
    }
}
