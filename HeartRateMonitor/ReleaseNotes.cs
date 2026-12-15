using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace HeartRateMonitor
{
    internal enum ReleaseNoteKind { Heading, ListItem, Paragraph, Code, Quote, Table }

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
        // The GitHub alert of a quote, such as "NOTE" or "WARNING", or null for a plain quote.
        internal string Alert { get; }
        // The cells of a table, header row first; null for other blocks.
        internal IReadOnlyList<IReadOnlyList<IReadOnlyList<ReleaseNoteSpan>>> Rows { get; }
        internal ReleaseNoteBlock(ReleaseNoteKind kind, int level, string marker, IReadOnlyList<ReleaseNoteSpan> spans,
            string alert = null, IReadOnlyList<IReadOnlyList<IReadOnlyList<ReleaseNoteSpan>>> rows = null)
        {
            Kind = kind; Level = level; Marker = marker; Spans = spans; Alert = alert; Rows = rows;
        }
    }

    // Reads the Markdown subset that GitHub release notes use. Links and images keep only their text, so
    // notes from the network can never open or load an address; the release page button is the only way out.
    internal static class ReleaseNotes
    {
        internal const string Bullet = "•";
        // GitHub alert types other than NOTE, as reported in ReleaseNoteBlock.Alert.
        internal const string TipAlert = "TIP", ImportantAlert = "IMPORTANT", WarningAlert = "WARNING", CautionAlert = "CAUTION";
        private const int TabWidth = 4;
        private const int IndentPerLevel = 2;
        private static readonly Regex Comment = new Regex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        private static readonly Regex Fence = new Regex(@"\A\s*(```|~~~)", RegexOptions.CultureInvariant);
        private static readonly Regex HeadingLine = new Regex(@"\A\s{0,3}(#{1,6})\s+(.*?)(?:\s+#+)?\s*\z", RegexOptions.CultureInvariant);
        private static readonly Regex RuleLine = new Regex(@"\A\s{0,3}([-*_])(?:\s*\1){2,}\s*\z", RegexOptions.CultureInvariant);
        private static readonly Regex BulletLine = new Regex(@"\A(\s*)[-*+]\s+(.*)\z", RegexOptions.CultureInvariant);
        private static readonly Regex NumberedLine = new Regex(@"\A(\s*)([0-9]{1,9})[.)]\s+(.*)\z", RegexOptions.CultureInvariant);
        private static readonly Regex QuoteLine = new Regex(@"\A(?:\s{0,3}>\s?)+(.*)\z", RegexOptions.CultureInvariant);
        private static readonly Regex QuoteBullet = new Regex(@"\A[-*+]\s+", RegexOptions.CultureInvariant);
        private static readonly Regex AlertLine = new Regex(@"\A\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex DelimiterCell = new Regex(@"\A:?-+:?\z", RegexOptions.CultureInvariant);
        private static readonly Regex CellSeparator = new Regex(@"(?<!\\)\|", RegexOptions.CultureInvariant);
        private static readonly Regex Inline = new Regex(
            @"\\(?<escaped>[\\`*_\[\]()#+\-.!<>|])|`(?<code>[^`]+)`|\*\*\*(?<both>.+?)\*\*\*|\*\*(?<strong>.+?)\*\*|__(?<strong>.+?)__|" +
            @"\*(?<emphasis>[^*\s](?:[^*]*[^*\s])?)\*|!\[(?<image>[^\]]*)\]\([^)\s]+\)|\[(?<link>[^\]]+)\]\([^)\s]+\)|<(?<url>https?://[^>\s]+)>|" +
            @"(?<break><(?i:br)\s*/?>)|(?<tag></?[A-Za-z][A-Za-z0-9-]*(?:\s[^<>]*)?/?>)",
            RegexOptions.CultureInvariant);

        internal static IReadOnlyList<ReleaseNoteBlock> Parse(string markdown)
        {
            var blocks = new List<ReleaseNoteBlock>();
            string[] lines = Comment.Replace((markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), "").Split('\n');
            ReleaseNoteKind? openKind = null; int openLevel = 0; string openMarker = null;
            var open = new List<string>();
            Action close = () => {
                if (openKind == null) return;
                var block = Build(openKind.Value, openLevel, openMarker, open);
                if (block != null) blocks.Add(block);
                openKind = null; open.Clear();
            };
            Action<ReleaseNoteKind, int, string, string> start = (kind, level, marker, first) => {
                close(); openKind = kind; openLevel = level; openMarker = marker;
                if (first != null) open.Add(first);
            };
            for (int index = 0; index < lines.Length; index++) {
                string line = lines[index];
                if (openKind == ReleaseNoteKind.Code) {
                    if (Fence.IsMatch(line)) close(); else open.Add(line);
                    continue;
                }
                if (Fence.IsMatch(line)) { start(ReleaseNoteKind.Code, 0, null, null); continue; }
                if (line.Trim().Length == 0) { close(); continue; }
                Match match;
                if ((match = HeadingLine.Match(line)).Success) { start(ReleaseNoteKind.Heading, match.Groups[1].Length, null, match.Groups[2].Value); close(); continue; }
                if (RuleLine.IsMatch(line)) { close(); continue; }
                var header = Cells(line);
                if (header != null && index + 1 < lines.Length && IsDelimiterRow(lines[index + 1], header.Count)) {
                    close();
                    index = ReadTable(lines, index, header, blocks);
                    continue;
                }
                if ((match = QuoteLine.Match(line)).Success) {
                    if (openKind != ReleaseNoteKind.Quote) start(ReleaseNoteKind.Quote, 0, null, null);
                    open.Add(match.Groups[1].Value.Trim());
                    continue;
                }
                if ((match = BulletLine.Match(line)).Success) { start(ReleaseNoteKind.ListItem, Depth(match.Groups[1].Value), Bullet, match.Groups[2].Value); continue; }
                if ((match = NumberedLine.Match(line)).Success) { start(ReleaseNoteKind.ListItem, Depth(match.Groups[1].Value), match.Groups[2].Value + ".", match.Groups[3].Value); continue; }
                // GitHub shows a line break inside a paragraph, item or quote as a break, so it is kept.
                if (openKind == null) start(ReleaseNoteKind.Paragraph, 0, null, line.Trim());
                else open.Add(line.Trim());
            }
            close();
            return blocks;
        }

        private static ReleaseNoteBlock Build(ReleaseNoteKind kind, int level, string marker, List<string> lines)
        {
            if (kind == ReleaseNoteKind.Code) {
                string code = string.Join("\n", lines);
                return code.Trim().Length == 0 ? null : new ReleaseNoteBlock(kind, level, marker, new[] { new ReleaseNoteSpan(code, code: true) });
            }
            string alert = null; var content = lines;
            if (kind == ReleaseNoteKind.Quote) {
                var first = lines.Count > 0 ? AlertLine.Match(lines[0]) : Match.Empty;
                if (first.Success) alert = first.Groups[1].Value.ToUpperInvariant();
                // A quote may hold a short list; its items keep a bullet instead of the Markdown marker.
                content = lines.Skip(first.Success ? 1 : 0).Select(line => QuoteBullet.Replace(line, Bullet + " ")).ToList();
            }
            // Lines made only of HTML tags, such as <details>, would leave empty lines behind.
            var spans = Spans(string.Join("\n", content.Where(line => !IsBlank(Spans(line)))));
            return alert == null && IsBlank(spans) ? null : new ReleaseNoteBlock(kind, level, marker, spans, alert);
        }

        private static int ReadTable(string[] lines, int headerIndex, IReadOnlyList<string> header, List<ReleaseNoteBlock> blocks)
        {
            var rows = new List<IReadOnlyList<IReadOnlyList<ReleaseNoteSpan>>> { Row(header, header.Count) };
            int index = headerIndex + 2;
            for (; index < lines.Length; index++) {
                var cells = lines[index].Trim().Length == 0 ? null : Cells(lines[index]);
                if (cells == null) break;
                rows.Add(Row(cells, header.Count));
            }
            blocks.Add(new ReleaseNoteBlock(ReleaseNoteKind.Table, 0, null, new ReleaseNoteSpan[0], rows: rows));
            // The caller's loop moves past the last table line.
            return index - 1;
        }

        // GitHub fills missing cells and drops extra ones, so every row has the header's width.
        private static IReadOnlyList<IReadOnlyList<ReleaseNoteSpan>> Row(IReadOnlyList<string> cells, int width) =>
            Enumerable.Range(0, width).Select(column => Spans(column < cells.Count ? cells[column] : "")).ToList();

        // Returns null for a line that is not a table row.
        private static IReadOnlyList<string> Cells(string line)
        {
            string row = line.Trim();
            if (CellSeparator.Matches(row).Count == 0) return null;
            if (row.StartsWith("|", StringComparison.Ordinal)) row = row.Substring(1);
            if (row.EndsWith("|", StringComparison.Ordinal) && !row.EndsWith("\\|", StringComparison.Ordinal)) row = row.Substring(0, row.Length - 1);
            return CellSeparator.Split(row).Select(cell => cell.Trim()).ToList();
        }

        private static bool IsDelimiterRow(string line, int width)
        {
            var cells = Cells(line);
            return cells != null && cells.Count == width && cells.All(cell => DelimiterCell.IsMatch(cell));
        }

        private static int Depth(string indent)
        {
            int width = 0;
            foreach (char character in indent) width += character == '\t' ? TabWidth : 1;
            return width / IndentPerLevel;
        }

        private static bool IsBlank(IReadOnlyList<ReleaseNoteSpan> spans) => spans.All(span => span.Text.Trim().Length == 0);

        private static IReadOnlyList<ReleaseNoteSpan> Spans(string text)
        {
            var spans = new List<ReleaseNoteSpan>();
            AddSpans(text, false, false, spans);
            return spans;
        }

        private static void AddSpans(string text, bool strong, bool emphasis, List<ReleaseNoteSpan> spans)
        {
            int position = 0;
            Action<string> plain = value => spans.Add(new ReleaseNoteSpan(WebUtility.HtmlDecode(value), strong, emphasis));
            foreach (Match match in Inline.Matches(text)) {
                if (match.Index > position) plain(text.Substring(position, match.Index - position));
                if (match.Groups["escaped"].Success) spans.Add(new ReleaseNoteSpan(match.Groups["escaped"].Value, strong, emphasis));
                else if (match.Groups["code"].Success) spans.Add(new ReleaseNoteSpan(match.Groups["code"].Value, strong, emphasis, true));
                else if (match.Groups["both"].Success) AddSpans(match.Groups["both"].Value, true, true, spans);
                else if (match.Groups["strong"].Success) AddSpans(match.Groups["strong"].Value, true, emphasis, spans);
                else if (match.Groups["emphasis"].Success) AddSpans(match.Groups["emphasis"].Value, strong, true, spans);
                else if (match.Groups["image"].Success) AddSpans(match.Groups["image"].Value, strong, emphasis, spans);
                else if (match.Groups["link"].Success) AddSpans(match.Groups["link"].Value, strong, emphasis, spans);
                else if (match.Groups["url"].Success) spans.Add(new ReleaseNoteSpan(match.Groups["url"].Value, strong, emphasis));
                else if (match.Groups["break"].Success) spans.Add(new ReleaseNoteSpan("\n", strong, emphasis));
                // Other HTML tags are dropped and only their text remains.
                position = match.Index + match.Length;
            }
            if (position < text.Length) plain(text.Substring(position));
        }
    }
}
