using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LineSimulator.App;

/// Colors, type and small building blocks from design/style-guide.md.
internal static class Ui
{
    public static readonly FontFamily Display = new("Bahnschrift, Segoe UI"), Text = new("Segoe UI");
    public static readonly Brush White = Brushes.White, Ink = Brush("#1b252c"), Muted = Brush("#4f5d66"), Line = Brush("#b9c3c9"), Control = Brush("#75838c"),
        Face = Brush("#e9edef"), Panel = Brush("#f7f9f9"), Action = Brush("#0b5a86"), ActionSoft = Brush("#e2eff6"),
        Limit = Brush("#f5b83d"), LimitEdge = Brush("#8a5a00"), LimitSoft = Brush("#fff5dc"), Error = Brush("#a3261c"), ErrorSoft = Brush("#fdeeec"),
        Simulated = Brush("#4b3f8f"), SimulatedSoft = Brush("#f3f1fb"), Wire = Brush("#59666e"), Dots = Dotted();

    public static Brush Brush(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        return b;
    }
    private static Brush Tile(Size size, params GeometryDrawing[] drawings)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new(size))));
        foreach (var d in drawings) group.Children.Add(d);
        var b = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new(size), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new(size), ViewboxUnits = BrushMappingMode.Absolute };
        b.Freeze();
        return b;
    }
    private static Brush Dotted() => Tile(new(16, 16), new GeometryDrawing(Brush("#cfd7db"), null, new EllipseGeometry(new(8, 8), 1, 1)));

    /// How a station spends its time, always in this order.
    public static readonly (string Name, Brush Fill)[] TimeKinds =
    [
        ("Working", Brush("#2b7567")),
        ("Broken down", Tile(new(5, 5), new GeometryDrawing(Brush("#a3261c"), null, new RectangleGeometry(new(0, 0, 3, 5))))),
        ("Changeover", Tile(new(4, 4), new GeometryDrawing(Brush("#356db0"), null, new RectangleGeometry(new(0, 0, 4, 2))))),
        ("Waiting for parts", Brushes.White),
        ("Blocked", Tile(new(6, 6), new GeometryDrawing(null, new Pen(Brush("#59666e"), 1.6), Geometry.Parse("M-1 7L7 -1M-1 1L1 -1M5 7L7 5")))),
    ];

    public static TextBlock Say(string text, double size = 14, Brush? color = null, bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = color ?? Ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
    public static TextBlock Heading(string text, double size = 16)
    {
        var t = Say(text, size, bold: true);
        t.FontFamily = Display;
        return t;
    }
    public static T With<T>(this T element, Thickness margin) where T : FrameworkElement { element.Margin = margin; return element; }
    public static StackPanel Stack(params UIElement[] children) => Fill(new StackPanel(), children);
    public static StackPanel Row(params UIElement[] children) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, children);
    private static StackPanel Fill(StackPanel panel, UIElement[] children)
    {
        foreach (var c in children) panel.Children.Add(c);
        return panel;
    }
    public static Border SimulatedTag() => new()
    {
        BorderBrush = Simulated, BorderThickness = new(1), CornerRadius = new(3), Background = White, Padding = new(6, 0, 6, 1), Margin = new(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center, Child = Say("Simulated", 12, Simulated, true)
    };
    public static Button Button(string text, Action click, string? style = null)
    {
        var b = new Button { Content = text };
        if (style != null) b.Style = (Style)Application.Current.FindResource(style);
        b.Click += (_, _) => click();
        return b;
    }
}
