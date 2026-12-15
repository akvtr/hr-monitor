using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HeartRateMonitor
{
    internal sealed class StartupOptions
    {
        private const int InitialPathCapacity = 260;

        internal string DataDirectory { get; }
        internal string InstanceKey { get; }
        internal bool SmokeTest { get; }
        internal bool Compact { get; }
        // A restarted instance must keep using the same data folder.
        internal string RestartArguments { get; }

        private StartupOptions(string directory, bool explicitDirectory, bool smokeTest, bool compact)
        {
            // The trailing backslash of a volume root would escape the closing quote.
            RestartArguments = explicitDirectory ? "--data-dir \"" + directory + (directory.EndsWith("\\", StringComparison.Ordinal) ? "\\" : "") + "\"" : "";
            DataDirectory = directory; SmokeTest = smokeTest; Compact = compact;
            using (var sha = SHA256.Create())
                InstanceKey = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(directory.ToUpperInvariant()))).Replace("-", "");
        }

        internal static StartupOptions Parse(string[] args) => Parse(args, ReadLongPath);

        internal static StartupOptions Parse(string[] args, Func<string, string> readLongPath)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            string normal = NormalizeDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeartRateMonitor"), readLongPath);
            string directory = normal;
            bool explicitDirectory = false, smokeTest = false, compact = false;
            for (int i = 0; i < args.Length; i++) {
                switch (args[i]) {
                    case "--data-dir":
                        if (explicitDirectory) throw new ArgumentException(Words.T("--data-dir は一度だけ指定してください。", "Specify --data-dir only once."));
                        if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))
                            throw new ArgumentException(Words.T("--data-dir の後に保存先を指定してください。", "--data-dir requires a directory path."));
                        directory = NormalizeDirectory(args[i], readLongPath); explicitDirectory = true;
                        break;
                    case "--smoke-test": smokeTest = true; break;
                    case "--compact": compact = true; break;
                    default: throw new ArgumentException(Words.T("不明な引数: ", "Unknown argument: ") + args[i]);
                }
            }
            if (smokeTest && (!explicitDirectory || string.Equals(directory, normal, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException(Words.T("スモークテストには --data-dir で通常と異なる保存先を指定してください。", "Smoke tests require --data-dir pointing to an isolated directory."));
            return new StartupOptions(directory, explicitDirectory, smokeTest, compact);
        }

        private static string NormalizeDirectory(string path, Func<string, string> readLongPath)
        {
            string full = Path.GetFullPath(path);
            int rootLength = Path.GetPathRoot(full).Length;
            int length = full.Length;
            while (length > rootLength && (full[length - 1] == Path.DirectorySeparatorChar || full[length - 1] == Path.AltDirectorySeparatorChar)) length--;
            return ExpandShortNames(full.Substring(0, length), readLongPath);
        }

        // The data directory may not exist yet, and Windows only expands existing paths,
        // so expand the deepest existing ancestor and keep the missing part as written.
        private static string ExpandShortNames(string path, Func<string, string> readLongPath)
        {
            string missing = "";
            for (string existing = path; existing != null; existing = Path.GetDirectoryName(existing)) {
                string expanded = readLongPath(existing);
                if (expanded != null) return Path.Combine(expanded, missing);
                missing = Path.Combine(Path.GetFileName(existing), missing);
            }
            return path;
        }

        private static string ReadLongPath(string path)
        {
            var buffer = new StringBuilder(InitialPathCapacity);
            int length = GetLongPathNameW(path, buffer, buffer.Capacity);
            if (length >= buffer.Capacity) {
                buffer.Capacity = length + 1;
                length = GetLongPathNameW(path, buffer, buffer.Capacity);
            }
            return length > 0 && length < buffer.Capacity ? buffer.ToString() : null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetLongPathNameW(string shortPath, StringBuilder longPath, int capacity);
    }
}
