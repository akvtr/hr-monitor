using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HeartRateMonitor
{
    public sealed partial class MainWindow
    {
        private FrameworkElement[] settingsSections;
        private RadioButton[] settingsLinks;
        private ScrollViewer settingsScroll;
        private bool updatingSettingsNavigation;
        private int settingsCategory;
        // The offset a jump scrolled to; scrolling that lands there is the jump itself, not the reader.
        private double settingsScrollTarget = double.NaN;
        // A section counts as the one being read once its top passes this far below the page top.
        private const double SettingsReadingLine = 48;
        // Layout rounding can leave the end of the page a fraction of a pixel short of the scrollable height.
        private const double SettingsPageEndTolerance = 0.5;

        // Settings is one page; these links jump to its sections and follow the reader while scrolling.
        private UIElement CreateSettingsNavigation()
        {
            var titles = new[] {
                T("一般", "General"), T("心拍センサー", "Heart-rate sensor"),
                T("データ保存", "Data storage"), T("OyasumiVR連携", "OyasumiVR integration"),
                T("送信先とパラメーター", "Destination & parameters"), T("送信値と無受信時の動作", "Values & timeout behavior"),
                T("送信状況とテスト", "Transmission & test"), T("アップデート", "Updates")
            };
            // Short labels keep all eight links on one line in the smallest window.
            var labels = new[] {
                T("一般", "General"), T("センサー", "Sensor"), T("データ", "Data"), T("OyasumiVR", "OyasumiVR"),
                T("送信先", "Destination"), T("送信値", "Values"), T("送信テスト", "Test send"), T("アップデート", "Updates")
            };
            var items = new WrapPanel();
            settingsLinks = new RadioButton[titles.Length];
            for (int i = 0; i < titles.Length; i++) {
                int index = i;
                var link = new RadioButton {
                    Content = labels[i], GroupName = "SettingsCategories", Style = (Style)FindResource("SettingsNavigationItem"),
                    IsChecked = i == settingsCategory, Margin = new Thickness(0, 0, 4, 0)
                };
                AutomationProperties.SetAutomationId(link, "SettingsCategory" + i);
                AutomationProperties.SetName(link, titles[i]);
                link.Click += (s, e) => NavigateSettings(index);
                link.Checked += (s, e) => { if (!updatingSettingsNavigation) NavigateSettings(index); };
                settingsLinks[i] = link; items.Children.Add(link);
            }
            AutomationProperties.SetAutomationId(items, "SettingsCategories");
            AutomationProperties.SetName(items, T("設定の項目", "Settings sections"));
            return items;
        }

        private ScrollViewer CreateSettingsScroll(UIElement sections)
        {
            settingsScroll = new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            AutomationProperties.SetAutomationId(settingsScroll, "SettingsScroll");
            // Tab content is created again whenever Settings is shown, so the jump is repeated then.
            settingsScroll.Loaded += (s, e) => QueueSettingsScroll(settingsCategory);
            settingsScroll.ScrollChanged += (s, e) => {
                // Only the reader's own scrolling moves the highlight; layout and jumps do not.
                if (e.VerticalChange == 0 || e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) return;
                if (!double.IsNaN(settingsScrollTarget) && Math.Abs(settingsScroll.VerticalOffset - settingsScrollTarget) < 1) return;
                settingsScrollTarget = double.NaN;
                int reading = 0;
                for (int i = 0; i < settingsSections.Length; i++)
                    if (SettingsSectionTop(i) <= settingsScroll.VerticalOffset + SettingsReadingLine) reading = i;
                // The last sections are too short to reach the reading line, so the end of the page selects the last one;
                // otherwise a rebuild after Save would jump back to an earlier section.
                if (settingsScroll.VerticalOffset >= settingsScroll.ScrollableHeight - SettingsPageEndTolerance) reading = settingsSections.Length - 1;
                if (reading != settingsCategory) { settingsCategory = reading; SelectSettingsLink(reading); }
            };
            return settingsScroll;
        }

        private void NavigateSettings(int index)
        {
            settingsCategory = index;
            SelectSettingsLink(index);
            QueueSettingsScroll(index);
        }

        private void SelectSettingsLink(int index)
        {
            updatingSettingsNavigation = true;
            try { settingsLinks[index].IsChecked = true; }
            finally { updatingSettingsNavigation = false; }
        }

        // Right after a tab switch or a rebuild the page has no layout yet, so the jump waits for it.
        private void QueueSettingsScroll(int index)
        {
            Dispatcher.BeginInvoke(new Action(() => {
                if (settingsScroll == null || index != settingsCategory || !settingsScroll.IsLoaded) return;
                settingsScrollTarget = Math.Min(SettingsSectionTop(index), settingsScroll.ScrollableHeight);
                settingsScroll.ScrollToVerticalOffset(settingsScrollTarget);
            }), DispatcherPriority.Loaded);
        }

        // The top of a section's frame, including the hairline above it, within the scrolled content.
        // Both points are inside the content, so the result does not depend on the scroll offset.
        private double SettingsSectionTop(int index)
        {
            var frame = (settingsSections[index].Parent as FrameworkElement) ?? settingsSections[index];
            return frame.TranslatePoint(new Point(), (UIElement)settingsScroll.Content).Y;
        }
    }
}
