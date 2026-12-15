using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace HeartRateMonitor
{
    // Finds, verifies and installs a release. Windows cannot overwrite a running EXE but can rename it,
    // so the current one is kept beside the new one and is put back if the replacement fails.
    internal sealed class UpdateService
    {
        internal const string BackupSuffix = ".old";
        private const string StagedSuffix = ".new";
        private const string PackagedExecutable = "HeartRateMonitor.exe";
        private const string ProductName = "Heart Rate Monitor";
        private const int MaximumReleaseBytes = 1024 * 1024;
        internal const int MaximumExecutableBytes = 64 * 1024 * 1024;
        private const int ExtractBufferBytes = 81920;

        private readonly string currentVersion;
        private readonly Func<string, int, CancellationToken, byte[]> download;
        private readonly Action<string, string> move;
        internal string ExecutablePath { get; }

        internal UpdateService(string executablePath = null, string currentVersion = AppVersion.Product,
            Func<string, int, CancellationToken, byte[]> download = null, Action<string, string> move = null)
        {
            ExecutablePath = executablePath ?? typeof(UpdateService).Assembly.Location;
            this.currentVersion = currentVersion;
            this.download = download ?? UpdateDownload.Get; this.move = move ?? File.Move;
        }

        // Returns null when the running version is the newest one.
        internal UpdateRelease Check(CancellationToken token)
        {
            var release = UpdateRelease.Parse(new UTF8Encoding(false, true).GetString(download(UpdateRelease.LatestUrl, MaximumReleaseBytes, token)));
            return UpdateRelease.IsNewer(release.Version, currentVersion) ? release : null;
        }

        internal void Install(UpdateRelease release, CancellationToken token)
        {
            if (!release.CanInstall) throw new InvalidOperationException("The release cannot be verified.");
            // Another running copy that shares this EXE may have installed the release already.
            if (ReadVersion(ExecutablePath) == release.Version) return;
            byte[] package = download(release.PackageUrl, release.PackageBytes, token);
            Verify(package, release);
            byte[] executable = Extract(package);
            string staged = ExecutablePath + StagedSuffix;
            try {
                File.WriteAllBytes(staged, executable);
                if (ReadVersion(staged) != release.Version) throw InvalidPackage();
                token.ThrowIfCancellationRequested();
                RemoveBackup();
                Replace(staged);
            } catch (UnauthorizedAccessException ex) {
                throw Words.Error(message => new IOException(message, ex), "アプリのフォルダーに書き込めません。", "The app folder is not writable.");
            } finally {
                // A leftover is harmless and is overwritten by the next attempt.
                try { File.Delete(staged); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }

        internal static void Restore(string executablePath)
        {
            string backup = executablePath + BackupSuffix;
            if (!File.Exists(backup)) throw new FileNotFoundException("The previous version was not found.", backup);
            File.Delete(executablePath);
            File.Move(backup, executablePath);
        }

        private void RemoveBackup()
        {
            try { File.Delete(ExecutablePath + BackupSuffix); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                throw Words.Error(message => new IOException(message, ex),
                    "前回の更新で残した旧バージョンを削除できません。ほかに起動中のHeart Rate Monitorがあれば終了してください。",
                    "The previous version kept by the last update could not be deleted. Exit any other running copy of Heart Rate Monitor.");
            }
        }

        private void Replace(string staged)
        {
            string backup = ExecutablePath + BackupSuffix;
            move(ExecutablePath, backup);
            try { move(staged, ExecutablePath); }
            catch (Exception replaceError) {
                try { move(backup, ExecutablePath); }
                catch (Exception restoreError) {
                    string name = Path.GetFileName(ExecutablePath);
                    throw Words.Error(message => new AggregateException(message, replaceError, restoreError),
                        $"元のバージョンに戻せませんでした。アプリのフォルダーで「{name}{BackupSuffix}」の名前を「{name}」に変更してください。",
                        $"The previous version could not be put back. In the app folder, rename \"{name}{BackupSuffix}\" to \"{name}\".");
                }
                throw;
            }
        }

        private static void Verify(byte[] package, UpdateRelease release)
        {
            using (var sha = SHA256.Create()) {
                string hash = BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "");
                if (package.Length != release.PackageBytes || !string.Equals(hash, release.Sha256, StringComparison.OrdinalIgnoreCase)) throw InvalidPackage();
            }
        }

        internal static byte[] Extract(byte[] package)
        {
            try {
                using (var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read)) {
                    var entry = archive.GetEntry(PackagedExecutable);
                    if (entry == null || entry.Length > MaximumExecutableBytes) throw InvalidPackage();
                    using (var source = entry.Open())
                    using (var executable = new MemoryStream()) {
                        // The declared length comes from the archive itself, so the bytes actually read are limited too.
                        byte[] buffer = new byte[ExtractBufferBytes]; int size;
                        while ((size = source.Read(buffer, 0, buffer.Length)) > 0) {
                            if (executable.Length + size > MaximumExecutableBytes) throw InvalidPackage();
                            executable.Write(buffer, 0, size);
                        }
                        return executable.ToArray();
                    }
                }
            } catch (InvalidDataException ex) { throw InvalidPackage(ex); }
        }

        private static string ReadVersion(string path)
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductName == ProductName ? info.ProductVersion : null;
        }

        private static IOException InvalidPackage(Exception inner = null) => Words.Error(message => new IOException(message, inner),
            "ダウンロードしたファイルを検証できませんでした。", "The downloaded file could not be verified.");
    }
}
