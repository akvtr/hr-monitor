using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HeartRateMonitor
{
    // Every control that pages through time (months, history windows, sleep weeks) uses this one line chevron,
    // drawn like the navigation icons rather than as a text arrow whose shape depends on the font.
    internal static class PagingIcon
    {
        public const double ButtonSize = 32;
        private const string BackGeometry = "M 10,3 L 5,8 10,13", ForwardGeometry = "M 6,3 L 11,8 6,13";

        public static Path Chevron(bool forward)
        {
            var icon = new Path { Data = Geometry.Parse(forward ? ForwardGeometry : BackGeometry), Width = 16, Height = 16, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center, Focusable = false, IsHitTestVisible = false };
            // Follows the button's text colour, including its disabled state.
            icon.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            return icon;
        }

        // A labelled pager keeps its words and puts the chevron on the side it moves toward.
        public static StackPanel Labelled(string text, bool forward)
        {
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            var icon = Chevron(forward); icon.Margin = forward ? new Thickness(4, 0, -4, 0) : new Thickness(-4, 0, 4, 0);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (forward) { content.Children.Add(label); content.Children.Add(icon); }
            else { content.Children.Add(icon); content.Children.Add(label); }
            return content;
        }
    }
}
