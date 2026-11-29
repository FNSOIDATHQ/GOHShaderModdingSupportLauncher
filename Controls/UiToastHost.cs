using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GOHShaderModdingSupportLauncher;

/// <summary>Non-blocking floating toast stack anchored at the bottom-right of the window content area.</summary>
public sealed class UiToastHost : UserControl
{
    private readonly StackPanel stack = new()
    {
        Spacing = 8,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom
    };

    public UiToastHost()
    {
        IsHitTestVisible = true;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(16);
        Content = stack;
    }

    public int ActiveCount => stack.Children.Count;

    public void Show(string message, UiSeverity severity = UiSeverity.Info,
        string? actionText = null, Action? onAction = null, TimeSpan? duration = null)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(message, severity, actionText, onAction, duration));
            return;
        }

        var (foreground, _, border, glyph) = UiThemeBrushes.ForSeverity(severity);
        Border? toast = null;
        DispatcherTimer? timer = null;

        void Dismiss()
        {
            timer?.Stop();
            if (toast is not null) stack.Children.Remove(toast);
        }

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 10
        };
        row.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 15,
            Foreground = foreground,
            VerticalAlignment = VerticalAlignment.Center
        });
        var text = new TextBlock
        {
            Text = message,
            FontSize = 13,
            Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 340,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        if (!string.IsNullOrWhiteSpace(actionText) && onAction is not null)
        {
            var action = new Button
            {
                Content = actionText,
                Padding = new Thickness(10, 4),
                CornerRadius = new CornerRadius(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            action.Classes.Add("secondary");
            action.Click += (_, _) =>
            {
                Dismiss();
                onAction();
            };
            Grid.SetColumn(action, 2);
            row.Children.Add(action);
        }

        var close = new Button
        {
            Content = "\uE8BB",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        close.Classes.Add("subtle");
        close.Click += (_, _) => Dismiss();
        Grid.SetColumn(close, 3);
        row.Children.Add(close);

        toast = new Border
        {
            Background = UiThemeBrushes.Resolve("SurfaceElevatedBrush", "#E8262C37"),
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(14, 10),
            MaxWidth = 460,
            Child = row
        };

        var lifetime = duration ?? TimeSpan.FromMilliseconds(3800);
        timer = new DispatcherTimer { Interval = lifetime };
        timer.Tick += (_, _) => Dismiss();
        toast.PointerEntered += (_, _) => timer.Stop();
        toast.PointerExited += (_, _) => timer.Start();

        while (stack.Children.Count >= 4)
            stack.Children.RemoveAt(0);
        stack.Children.Add(toast);
        timer.Start();
    }

    public void Clear() => stack.Children.Clear();
}
