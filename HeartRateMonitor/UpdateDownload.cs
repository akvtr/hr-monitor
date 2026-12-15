using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;

namespace HeartRateMonitor
{
    internal static class UpdateDownload
    {
        private const int DefaultTimeoutMilliseconds = 60000;
        private const int BufferBytes = 81920;
        private const int TooManyRequests = 429;

        internal static byte[] Get(string url, int maximumBytes, CancellationToken token) => Get(url, maximumBytes, DefaultTimeoutMilliseconds, token);

        internal static byte[] Get(string url, int maximumBytes, int timeoutMilliseconds, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // The EXE has no target framework attribute, so .NET may not offer TLS 1.2, which GitHub requires.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            // GitHub rejects API requests without a User-Agent.
            request.UserAgent = "HeartRateMonitor/" + AppVersion.Product;
            request.Accept = "application/vnd.github+json, application/octet-stream";
            request.Timeout = request.ReadWriteTimeout = timeoutMilliseconds;
            long declaredBytes; byte[] body;
            // ReadWriteTimeout is per read; a trickling body otherwise has no total deadline.
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                deadline.CancelAfter(timeoutMilliseconds);
                try {
                    using (deadline.Token.Register(request.Abort))
                    using (var response = (HttpWebResponse)request.GetResponse()) {
                        if (response.ResponseUri.Scheme != request.RequestUri.Scheme)
                            throw Words.Error(message => new InvalidDataException(message), "安全でない転送先のため通信を中止しました。", "The request was stopped because it was redirected to an insecure address.");
                        declaredBytes = response.ContentLength;
                        body = Read(response, maximumBytes, deadline.Token);
                    }
                } catch (Exception ex) when (deadline.IsCancellationRequested) {
                    token.ThrowIfCancellationRequested();
                    throw TimedOut(ex);
                } catch (WebException ex) { throw Describe(ex); }
                // A connection reset while the body is read is no WebException, and its message is in the OS language.
                catch (IOException ex) { throw Interrupted(ex); }
            }
            // .NET Framework ends the body quietly when the connection closes early, so its length is checked.
            if (declaredBytes >= 0 && body.Length != declaredBytes) throw Interrupted(null);
            return body;
        }

        private static Exception Interrupted(Exception inner) => Words.Error(message => new IOException(message, inner),
            "GitHubとの通信が途中で切れました。ネットワーク接続を確認してください。", "The connection to GitHub was interrupted. Check the network connection.");

        private static byte[] Read(HttpWebResponse response, int maximumBytes, CancellationToken token)
        {
            using (var stream = response.GetResponseStream())
            using (var bytes = new MemoryStream()) {
                byte[] buffer = new byte[BufferBytes]; int size;
                while ((size = stream.Read(buffer, 0, buffer.Length)) > 0) {
                    token.ThrowIfCancellationRequested();
                    if (bytes.Length + size > maximumBytes) throw Words.Error(message => new InvalidDataException(message), "GitHubの応答が大きすぎます。", "The GitHub response is too large.");
                    bytes.Write(buffer, 0, size);
                }
                token.ThrowIfCancellationRequested();
                return bytes.ToArray();
            }
        }

        private static Exception TimedOut(Exception inner) => Words.Error(message => new TimeoutException(message, inner),
            "GitHubからの応答が時間内に完了しませんでした。", "GitHub did not respond in time.");

        private static Exception Describe(WebException error)
        {
            if (error.Status == WebExceptionStatus.Timeout) return TimedOut(error);
            using (var response = error.Response as HttpWebResponse) {
                if (response == null) return Words.Error(message => new IOException(message, error),
                    "GitHubに接続できません。ネットワーク接続を確認してください。", "Could not connect to GitHub. Check the network connection.");
                int status = (int)response.StatusCode;
                bool limited = status == TooManyRequests || response.StatusCode == HttpStatusCode.Forbidden && response.Headers["X-RateLimit-Remaining"] == "0";
                if (!limited) return Words.Error(message => new IOException(message, error), $"GitHubがエラーを返しました（HTTP {status}）。", $"GitHub returned an error (HTTP {status}).");
                string time = ResetTime(response.Headers["X-RateLimit-Reset"]);
                return time == null
                    ? Words.Error(message => new IOException(message, error), "GitHub APIの利用制限に達しました。時間をおいて再試行してください。", "The GitHub API rate limit was reached. Try again later.")
                    : Words.Error(message => new IOException(message, error), $"GitHub APIの利用制限に達しました。{time}以降に再試行してください。", $"The GitHub API rate limit was reached. Try again after {time}.");
            }
        }

        private static string ResetTime(string header)
        {
            long seconds;
            if (!long.TryParse(header, NumberStyles.None, CultureInfo.InvariantCulture, out seconds)) return null;
            try { return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture); }
            catch (ArgumentOutOfRangeException) { return null; }
        }
    }
}
