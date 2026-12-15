using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace HeartRateMonitor
{
    internal enum ReleaseNoteKind { Heading, ListItem, Paragraph, Code }

    internal sealed class ReleaseNoteSpan
    {
        internal string Text { get; }
        internal bool Strong { get; }
        internal bool Emphasis { get; }
        internal bool Code { get; }
        internal ReleaseNoteSpan(string text, bool strong = false, bool emphasis = false, bool code = false)
        {
            Text = text; Strong = strong; Emphasis = emphasis; Code = code;
        }
    }

    internal sealed class ReleaseNoteBlock
    {
        internal ReleaseNoteKind Kind { get; }
        // The heading level, or the nesting depth of a list item starting at zero.
        internal int Level { get; }
        // "•" for bullets and "1." style text for numbered items.
        internal string Marker { get; }
        internal IReadOnlyList<ReleaseNoteSpan> Spans { get; }
        internal ReleaseNoteBlock(ReleaseNoteKind kind, int level, string marker, IReadOnlyList<ReleaseNoteSpan> spans)
        {
            Kind = kind; Level = level; Marker = marker; Spans = spans;
        }
    }

    // Reads the Markdown subset that GitHub release notes use. Links keep only their text, so notes
    // from the network can never open an address; the release page button is the only way out.
    internal static class ReleaseNotes
    {
        internal const string Bullet = "•";
        private const int TabWidth = 4;
        private const int IndentPerLevel = 2;
        private static readonly Regex Comment = new Regex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        private static readonly Regex Fence = new Regex(@"\A\s*(```|~~~)", RegexOptions.CultureInvariant);
        private static readonly Regex HeadingLine = new Regex(@"\A\s{0,3}(#{1,6})\s+(.*?)(?:\s+#+)?\s*\z", RegexOptions.CultureInvariant);
        private static readonly Regex RuleLine = new Regex(@"\A\s{0,3}([-*_])(?:\s*\1){2,}\s*\z", RegexOptions.CultureInvariant);
        private static readonly Regex BulletLine = new Regex(@"\A(\s*)[-*+]\s+(.*)\z", RegexOptions.CultureInvariant);
        private static readonly Regex NumberedLine = new Regex(@"\A(\s*)([0-9]{1,9})[.)]\s+(.*)\z", RegexOptions.CultureInvariant);
        private static readonly Regex Inline = new Regex(
            @"\\(?<escaped>[\\`*_\[\]()#+\-.!<>])|`(?<code>[^`]+)`|\*\*(?<strong>.+?)\*\*|__(?<strong>.+?)__|" +
            @"\*(?<emphasis>[^*\s](?:[^*]*[^*\s])?)\*|\[(?<link>[^\]]+)\]\([^)\s]+\)|<(?<url>https?://[^>\s]+)>",
            RegexOptions.CultureInvariant);

        internal static IReadOnlyList<ReleaseNoteBlock> Parse(string markdown)
        {
            var blocks = new List<ReleaseNoteBlock>();
            string text = Comment.Replace((markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), "");
            ReleaseNoteKind? openKind = null; int openLevel = 0; string openMarker = null;
            var open = new List<string>();
            Action close = () => {
                if (openKind == null) return;
                string content = string.Join("\n", open);
                if (content.Trim().Length > 0) blocks.Add(new ReleaseNoteBlock(openKind.Value, openLevel, openMarker,
                    openKind == ReleaseNoteKind.Code ? new[] { new ReleaseNoteSpan(content, code: true) } : Spans(content)));
                openKind = null; open.Clear();
            };
            Action<ReleaseNoteKind, int, string, string> start = (kind, level, marker, first) => {
                close(); openKind = kind; openLevel = level; openMarker = marker;
                if (first != null) open.Add(first);
            };
            foreach (string line in text.Split('\n')) {
                if (openKind == ReleaseNoteKind.Code) {
                    if (Fence.IsMatch(line)) close(); else open.Add(line);
                    continue;
                }
                if (Fence.IsMatch(line)) { start(ReleaseNoteKind.Code, 0, null, null); continue; }
                if (line.Trim().Length == 0) { close(); continue; }
                Match match;
                if ((match = HeadingLine.Match(line)).Success) { start(ReleaseNoteKind.Heading, match.Groups[1].Length, null, match.Groups[2].Value); close(); continue; }
                if (RuleLine.IsMatch(line)) { close(); continue; }
                if ((match = BulletLine.Match(line)).Success) { start(ReleaseNoteKind.ListItem, Depth(match.Groups[1].Value), Bullet, match.Groups[2].Value); continue; }
                if ((match = NumberedLine.Match(line)).Success) { start(ReleaseNoteKind.ListItem, Depth(match.Groups[1].Value), match.Groups[2].Value + ".", match.Groups[3].Value); continue; }
                // GitHub shows a line break inside a paragraph or item as a break, so it is kept.
                if (openKind == null) start(ReleaseNoteKind.Paragraph, 0, null, line.Trim());
                else open.Add(line.Trim());
            }
            close();
            return blocks;
        }

        private static int Depth(string indent)
        {
            int width = 0;
            foreach (char character in indent) width += character == '\t' ? TabWidth : 1;
            return width / IndentPerLevel;
        }

        private static IReadOnlyList<ReleaseNoteSpan> Spans(string text)
        {
            var spans = new List<ReleaseNoteSpan>();
            AddSpans(text, false, false, spans);
            return spans;
        }

        private static void AddSpans(string text, bool strong, bool emphasis, List<ReleaseNoteSpan> spans)
        {
            int position = 0;
            foreach (Match match in Inline.Matches(text)) {
                if (match.Index > position) spans.Add(new ReleaseNoteSpan(text.Substring(position, match.Index - position), strong, emphasis));
                if (match.Groups["escaped"].Success) spans.Add(new ReleaseNoteSpan(match.Groups["escaped"].Value, strong, emphasis));
                else if (match.Groups["code"].Success) spans.Add(new ReleaseNoteSpan(match.Groups["code"].Value, strong, emphasis, true));
                else if (match.Groups["strong"].Success) AddSpans(match.Groups["strong"].Value, true, emphasis, spans);
                else if (match.Groups["emphasis"].Success) AddSpans(match.Groups["emphasis"].Value, strong, true, spans);
                else if (match.Groups["link"].Success) AddSpans(match.Groups["link"].Value, strong, emphasis, spans);
                else spans.Add(new ReleaseNoteSpan(match.Groups["url"].Value, strong, emphasis));
                position = match.Index + match.Length;
            }
            if (position < text.Length) spans.Add(new ReleaseNoteSpan(text.Substring(position), strong, emphasis));
        }
    }
}
