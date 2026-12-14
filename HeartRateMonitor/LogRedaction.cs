using System;
using System.Text.RegularExpressions;

namespace HeartRateMonitor
{
    // Logs are attached to public bug reports, so identifying values are masked before they reach memory or disk.
    internal static class LogRedaction
    {
        private const string ProfilePlaceholder = "%USERPROFILE%";
        private static readonly string CurrentProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // Folder names may contain spaces and apostrophes. Without a separator or closing quote the end of
        // the name is ambiguous, so mask up to the next path or the end of the line.
        private const string FolderName = @"(?:(?![A-Z]:[\\/])[^\\/:*?""<>|\r\n])+";
        private static readonly Regex OtherProfile = new Regex(
            @"\b([A-Z]:[\\/]Users[\\/])(?:" + FolderName + @"(?=[\\/""])|" + FolderName + @"(?='(?!\w))|" + FolderName + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex SeparatedAddress = new Regex(
            @"[0-9A-F]{2}([:-])[0-9A-F]{2}(?:\1[0-9A-F]{2}){2}\1([0-9A-F]{2}\1[0-9A-F]{2})(?![0-9A-F])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // The final group of a UUID also has twelve digits; it identifies a GATT service, not a device.
        private static readonly Regex CompactAddress = new Regex(
            @"(?<![0-9A-Z]|[0-9A-F]{4}-)[0-9A-F]{8}([0-9A-F]{4})(?![0-9A-Z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string Apply(string text) => Apply(text, CurrentProfile);
        internal static string Apply(string text, string profile)
        {
            if (string.IsNullOrEmpty(text)) return "";
            // Another user's folder may start with the current one, such as "jane" and "jane.smith".
            text = ReplaceProfile(text, profile, @"(?=[\\/""\r\n]|'(?!\w)|$)");
            text = OtherProfile.Replace(text, "$1***");
            // Profiles outside the Users folder are not covered by the pattern above.
            text = ReplaceProfile(text, profile, @"(?!\w)");
            text = SeparatedAddress.Replace(text, "**$1**$1**$1**$1$2");
            return CompactAddress.Replace(text, "********$1");
        }
        private static string ReplaceProfile(string text, string profile, string boundary) => string.IsNullOrEmpty(profile) ? text :
            Regex.Replace(text, Regex.Escape(profile) + boundary, ProfilePlaceholder, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
