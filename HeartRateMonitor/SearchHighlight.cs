using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HeartRateMonitor
{
    // Attached properties that show a text with every match of the search query highlighted.
    public static class SearchHighlight
    {
        public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(SearchHighlight), new PropertyMetadata("", Changed));
        public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached("Query", typeof(string), typeof(SearchHighlight), new PropertyMetadata("", Changed));
        public static string GetText(DependencyObject target) => (string)target.GetValue(TextProperty);
        public static void SetText(DependencyObject target, string value) => target.SetValue(TextProperty, value);
        public static string GetQuery(DependencyObject target) => (string)target.GetValue(QueryProperty);
        public static void SetQuery(DependencyObject target, string value) => target.SetValue(QueryProperty, value);

        private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            var block = (TextBlock)target;
            block.Inlines.Clear();
            foreach (var part in Split(GetText(target) ?? "", GetQuery(target) ?? "")) {
                var run = new Run(part.Key);
                if (part.Value) {
                    run.SetResourceReference(TextElement.BackgroundProperty, "SearchMatch");
                    run.SetResourceReference(TextElement.ForegroundProperty, "SearchMatchInk");
                }
                block.Inlines.Add(run);
            }
        }
        // Returns consecutive parts of the text; the value tells whether the part matches the query.
        internal static List<KeyValuePair<string, bool>> Split(string text, string query)
        {
            var parts = new List<KeyValuePair<string, bool>>();
            int start = 0;
            while (query.Length > 0) {
                int match = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (match < 0) break;
                if (match > start) parts.Add(new KeyValuePair<string, bool>(text.Substring(start, match - start), false));
                parts.Add(new KeyValuePair<string, bool>(text.Substring(match, query.Length), true));
                start = match + query.Length;
            }
            if (start < text.Length) parts.Add(new KeyValuePair<string, bool>(text.Substring(start), false));
            return parts;
        }
    }
}
