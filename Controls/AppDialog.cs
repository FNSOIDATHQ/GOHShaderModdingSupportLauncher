using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GOHShaderModdingSupportLauncher;

/// <summary>Unified dark-themed modal dialog shell supporting structured content and semantic header icons.</summary>
internal static class AppDialog
{
    internal static Window Create(string title, Control body, IReadOnlyList<Button> actions,
        UiSeverity? severity = null, double width = 520, double maxHeight = 620)
    {
        var dialog = new Window
        {
            Title = title,
            Width = width,
            MinHeight = 160,
            MaxHeight = maxHeight,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Background = UiThemeBrushes.Resolve("SurfaceDialogBrush", "#1F242D"),
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var root = new Grid
        {
            Margin = new Thickness(20),
            RowDefinitions = new RowDefinitions("*,Auto"),
            RowSpacing = 18
        };

        var contentHost = new ScrollViewer
        {
            MaxHeight = Math.Max(180, maxHeight - 120),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };

        if (severity is { } level)
        {
            var (foreground, surface, border, glyph) = UiThemeBrushes.ForSeverity(level);
            var headerRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 14
            };
            var iconBadge = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(0),
                Background = surface,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 17,
                    Foreground = foreground,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            headerRow.Children.Add(iconBadge);
            Grid.SetColumn(body, 1);
            headerRow.Children.Add(body);
            contentHost.Content = headerRow;
        }
        else
        {
            contentHost.Content = body;
        }

        root.Children.Add(contentHost);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        foreach (var button in actions) footer.Children.Add(button);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);

        dialog.Content = root;
        return dialog;
    }
}
