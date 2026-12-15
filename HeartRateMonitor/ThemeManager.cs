using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace HeartRateMonitor
{
    public static class ThemeManager
    {
        public static void Initialize(Window window)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HeartRateMonitor.Theme.xaml"))
                window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
        }
        public static bool IsDark(string mode)
        {
            if (mode != "System") return mode == "Dark";
            try { using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return (int)(key?.GetValue("AppsUseLightTheme", 1) ?? 1) == 0; }
            catch { return false; }
        }
        public static bool CanAnimate => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        public static void Apply(Window window, string mode, bool animate = false, Action completed = null)
        {
            bool highContrast = SystemParameters.HighContrast;
            bool dark = !highContrast && IsDark(mode);
            // One graphite ramp for every surface; the single green accent comes from the bedside-monitor
            // trace and keeps its hue in both themes. Colour is reserved for heart-rate data and selection.
            var colors = new Dictionary<string, string[]> {
                { "Background", new[] { "#FAFAFA", "#141415" } },
                { "Sidebar", new[] { "#F4F4F5", "#0F0F10" } },
                { "Surface", new[] { "#FFFFFF", "#19191B" } },
                { "SurfaceRaised", new[] { "#FFFFFF", "#232325" } },
                { "SurfaceAlt", new[] { "#F4F4F5", "#232325" } },
                { "Input", new[] { "#FFFFFF", "#1C1C1E" } },
                { "Text", new[] { "#171717", "#EDEDED" } },
                { "TextMuted", new[] { "#525252", "#A1A1A6" } },
                { "TextFaint", new[] { "#6E6E6E", "#85858B" } },
                { "Line", new[] { "#E4E4E7", "#2A2A2D" } },
                { "ChartGrid", new[] { "#ECECEE", "#232326" } },
                { "ChartPaper", new[] { "#EAF1F0", "#1A211F" } },
                { "ChartPaperMajor", new[] { "#D1E3E0", "#223834" } },
                { "SleepBar", new[] { "#D4E8E3", "#24463F" } },
                { "Hover", new[] { "#EDEDEF", "#1F1F21" } },
                { "Focus", new[] { "#167868", "#5CC8B0" } },
                { "Accent", new[] { "#167868", "#5CC8B0" } },
                { "AccentSoft", new[] { "#E6F2EF", "#1B2D29" } },
                { "AccentInk", new[] { "#FFFFFF", "#0F0F10" } },
                { "Success", new[] { "#1F7A3A", "#74D39A" } },
                { "Warning", new[] { "#8A5A00", "#E5B567" } },
                { "Danger", new[] { "#C0392B", "#F07070" } },
                { "DangerSoft", new[] { "#FDECEC", "#3A1E1F" } },
                { "WarningSoft", new[] { "#FFF6E0", "#33291A" } },
                { "SearchMatch", new[] { "#FFD966", "#E5B93C" } },
                { "SearchMatchInk", new[] { "#171717", "#141415" } }
            };
            if (highContrast) {
                var system = new Dictionary<string, Brush> {
                    { "Background", SystemColors.WindowBrush }, { "Sidebar", SystemColors.WindowBrush }, { "Surface", SystemColors.WindowBrush }, { "SurfaceRaised", SystemColors.WindowBrush },
                    { "SurfaceAlt", SystemColors.ControlBrush }, { "Input", SystemColors.WindowBrush }, { "Text", SystemColors.WindowTextBrush },
                    { "TextMuted", SystemColors.ControlTextBrush }, { "TextFaint", SystemColors.ControlTextBrush }, { "Line", SystemColors.WindowTextBrush }, { "ChartGrid", SystemColors.GrayTextBrush },
                    { "ChartPaper", SystemColors.WindowBrush }, { "ChartPaperMajor", SystemColors.GrayTextBrush }, { "SleepBar", SystemColors.ControlBrush },
                    { "Hover", SystemColors.ControlBrush }, { "Focus", SystemColors.HighlightBrush }, { "Accent", SystemColors.HighlightBrush },
                    { "AccentSoft", SystemColors.ControlBrush }, { "AccentInk", SystemColors.HighlightTextBrush },
                    { "Success", SystemColors.WindowTextBrush }, { "Warning", SystemColors.WindowTextBrush },
                    { "Danger", SystemColors.WindowTextBrush }, { "DangerSoft", SystemColors.ControlBrush },
                    { "WarningSoft", SystemColors.ControlBrush },
                    { "SearchMatch", SystemColors.HighlightBrush }, { "SearchMatchInk", SystemColors.HighlightTextBrush }
                };
                foreach (var pair in system) window.Resources[pair.Key] = pair.Value;
            } else foreach (var pair in colors) {
                    var target = (Color)ColorConverter.ConvertFromString(pair.Value[dark ? 1 : 0]);
                    var previous = window.Resources[pair.Key] as SolidColorBrush;
                    var from = previous == null ? target : previous.Color;
                    // Stop interrupted clocks. Only small shared brushes animate; no screen captures.
                    if (previous != null && !previous.IsFrozen) previous.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    var brush = new SolidColorBrush(target);
                    if (animate && CanAnimate && from != target) {
                        string key = pair.Key;
                        var transition = new ColorAnimation(from, target, TimeSpan.FromMilliseconds(360)) {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop
                        };
                        transition.Completed += (s, e) => {
                            if (!ReferenceEquals(window.Resources[key], brush)) return;
                            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                            brush.Freeze();
                            // Resource replacement refreshes charts whose pens use frozen snapshots.
                            window.Resources[key] = brush.CloneCurrentValue().GetAsFrozen();
                            if (key == "Background") completed?.Invoke();
                        };
                        brush.BeginAnimation(SolidColorBrush.ColorProperty, transition);
                        // Start before publishing: WPF can freeze a resource when a style first uses it.
                        window.Resources[key] = brush;
                    } else { brush.Freeze(); window.Resources[pair.Key] = brush; }
            }
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero) {
                int flag = dark ? 1 : 0;
                if (DwmSetWindowAttribute(handle, 20, ref flag, sizeof(int)) != 0) DwmSetWindowAttribute(handle, 19, ref flag, sizeof(int));
            }
        }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
