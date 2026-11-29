using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private static IBrush ReadingBrush(string part) => (IBrush)Application.Current!.Resources["ModReading" + part + "Brush"]!;

    private static IBrush ThemeBrush(string key, string fallbackHex) => UiThemeBrushes.Resolve(key, fallbackHex);

    // Keep the surface outside the scroller so it also fills empty and loading readers.
    private static Border ReadingSurface(Control reader) => new()
    {
        Name = reader.Name + "Surface",
        Background = ReadingBrush("Background"),
        BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(16),
        CornerRadius = new CornerRadius(0),
        Child = reader
    };

    private static Border SharpBadge(string text, IBrush surface, IBrush border, IBrush foreground, string? name = null, string? tooltip = null)
    {
        var badge = new Border
        {
            Name = name,
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(7, 2),
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                Foreground = foreground,
                FontSize = 11.5,
                FontWeight = FontWeight.Medium
            }
        };
        if (!string.IsNullOrWhiteSpace(tooltip)) ToolTip.SetTip(badge, tooltip);
        return badge;
    }

    private static Border MetricCard(string label, string value, IBrush accentBrush) => new()
    {
        CornerRadius = new CornerRadius(0),
        Background = ThemeBrush("SurfaceCardBrush", "#D61C212A"),
        BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(14, 10),
        MinWidth = 150,
        Child = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = label, FontSize = 12, Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0") },
                new TextBlock { Text = value, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = accentBrush }
            }
        }
    };
}
