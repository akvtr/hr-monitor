using System;
using System.IO;
using System.Threading;

namespace HeartRateMonitor
{
    // Lengths declared by a server or an archive cannot be trusted, so the bytes actually read are limited.
    internal static class BoundedStream
    {
        private const int DefaultBufferBytes = 81920;

        internal static byte[] ReadAll(Stream source, int maximumBytes, Func<Exception> tooLarge,
            CancellationToken token = default(CancellationToken), int bufferBytes = DefaultBufferBytes)
        {
            using (var bytes = new MemoryStream()) {
                byte[] buffer = new byte[bufferBytes]; int size;
                while ((size = source.Read(buffer, 0, buffer.Length)) > 0) {
                    token.ThrowIfCancellationRequested();
                    if (bytes.Length + size > maximumBytes) throw tooLarge();
                    bytes.Write(buffer, 0, size);
                }
                token.ThrowIfCancellationRequested();
                return bytes.ToArray();
            }
        }
    }
}
