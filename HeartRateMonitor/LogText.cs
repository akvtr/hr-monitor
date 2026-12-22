using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace HeartRateMonitor
{
    // An exception message has only one language, while the log needs both.
    // The app's own exceptions therefore carry their log text separately.
    internal static class LogText
    {
        private const string EnglishKey = "HeartRateMonitor.LogText", JapaneseKey = "HeartRateMonitor.LogText.Japanese";
        private static readonly Regex StackFrame = new Regex(@"^   \S+ (?=\S+\()", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex RethrowSeparator = new Regex(@"^--- [^\r\n]+ ---(?=\r?$)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        internal static TException WithLogText<TException>(this TException error, string japanese, string english) where TException : Exception
        {
            error.Data[JapaneseKey] = japanese; error.Data[EnglishKey] = english;
            return error;
        }
        // For exceptions whose own message is already Japanese.
        internal static TException WithEnglishLogText<TException>(this TException error, string english) where TException : Exception =>
            error.WithLogText(error.Message, english);
        // For exceptions whose own message is already English.
        internal static TException WithJapaneseLogText<TException>(this TException error, string japanese) where TException : Exception =>
            error.WithLogText(japanese, error.Message);
        internal static LogMessage Message(Exception error) =>
            new LogMessage(error.Data[JapaneseKey] as string ?? error.Message, error.Data[EnglishKey] as string ?? error.Message);
        internal static LogMessage Details(Exception error) => new LogMessage(Details(error, message => message.Japanese), Details(error, message => message.English));
        private static string Details(Exception error, Func<LogMessage, string> language)
        {
            var thread = Thread.CurrentThread;
            var culture = thread.CurrentUICulture;
            string text;
            try {
                thread.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                text = ReplaceMessages(error.ToString(), error, language);
            } finally { thread.CurrentUICulture = culture; }
            // Stack traces captured before a rethrow keep the labels of the Windows display language.
            text = StackFrame.Replace(text, "   at ");
            return RethrowSeparator.Replace(text, "--- End of stack trace from previous location where exception was thrown ---");
        }
        private static string ReplaceMessages(string text, Exception error, Func<LogMessage, string> language)
        {
            string message = language(Message(error));
            if (message != error.Message && error.Message.Length > 0) text = text.Replace(error.Message, message);
            if (error is AggregateException aggregate) {
                foreach (var inner in aggregate.InnerExceptions) text = ReplaceMessages(text, inner, language);
                return text;
            }
            return error.InnerException == null ? text : ReplaceMessages(text, error.InnerException, language);
        }
    }
}
