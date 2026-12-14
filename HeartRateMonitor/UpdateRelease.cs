using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HeartRateMonitor
{
    // The newest published release, as far as the app needs it. URLs are built from the validated
    // version instead of being copied from the response, so a response cannot point the app elsewhere.
    internal sealed class UpdateRelease
    {
        internal const string LatestUrl = "https://api.github.com/repos/akvtr/hr-monitor/releases/latest";
        internal const string ReleasesUrl = "https://github.com/akvtr/hr-monitor/releases";
        internal const string PackageName = "HeartRateMonitor-win-x64.zip";
        internal const int MaximumPackageBytes = 32 * 1024 * 1024;
        private static readonly Regex TagPattern = new Regex(@"\Av([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\z", RegexOptions.CultureInvariant);
        private static readonly Regex DigestPattern = new Regex(@"\Asha256:([0-9a-fA-F]{64})\z", RegexOptions.CultureInvariant);

        internal string Version { get; }
        internal string Notes { get; }
        internal int PackageBytes { get; }
        internal string Sha256 { get; }
        // Without a size and digest the download cannot be verified, so only a manual update is offered.
        internal bool CanInstall => Sha256 != null;
        internal string PageUrl => ReleasesUrl + "/tag/v" + Version;
        internal string PackageUrl => ReleasesUrl + "/download/v" + Version + "/" + PackageName;

        internal UpdateRelease(string version, string notes, int packageBytes = 0, string sha256 = null)
        {
            Version = version; Notes = notes; PackageBytes = packageBytes; Sha256 = sha256;
        }

        internal static UpdateRelease Parse(string json)
        {
            Dictionary<string, object> release;
            try { release = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>; }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { throw Invalid(ex); }
            var tag = TagPattern.Match(Text(release, "tag_name"));
            if (!tag.Success || Flag(release, "draft") || Flag(release, "prerelease")) throw Invalid(null);
            string version = tag.Groups[1].Value, notes = Text(release, "body");
            var package = (Value(release, "assets") as IEnumerable ?? new object[0]).OfType<Dictionary<string, object>>()
                .FirstOrDefault(asset => Text(asset, "name") == PackageName && Text(asset, "state") == "uploaded");
            var digest = DigestPattern.Match(Text(package, "digest"));
            int size = Value(package, "size") as int? ?? 0;
            return digest.Success && size > 0 && size <= MaximumPackageBytes
                ? new UpdateRelease(version, notes, size, digest.Groups[1].Value) : new UpdateRelease(version, notes);
        }

        // A release replaces its own prereleases, so 0.24.0 is newer than 0.24.0-beta.1.
        internal static bool IsNewer(string release, string current)
        {
            string[] parts = current.Split(new[] { '-' }, 2);
            int order = new Version(release).CompareTo(new Version(parts[0]));
            return order > 0 || order == 0 && parts.Length > 1;
        }

        private static object Value(Dictionary<string, object> node, string key)
        {
            object value = null;
            node?.TryGetValue(key, out value);
            return value;
        }
        private static string Text(Dictionary<string, object> node, string key) => Value(node, key) as string ?? "";
        private static bool Flag(Dictionary<string, object> node, string key) => Value(node, key) as bool? ?? false;
        private static Exception Invalid(Exception inner) => Words.Error(message => new InvalidDataException(message, inner),
            "GitHubのリリース情報を読み取れません。", "The GitHub release information could not be read.");
    }
}
