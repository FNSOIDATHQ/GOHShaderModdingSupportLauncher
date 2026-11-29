using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GOHShaderModdingSupportLauncher;

public enum UiStepState
{
    Pending,
    Current,
    Completed
}

public sealed record UiStepItem(string Title, UiStepState State);

/// <summary>Visual step indicator replacing prose workflow instructions; collapses cleanly on narrow widths.</summary>
public sealed class UiStepBar : UserControl
{
    private readonly StackPanel fullPanel = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border compactPanel;
    private readonly TextBlock compactBadgeText;
    private readonly TextBlock compactTitleText;
    private IReadOnlyList<UiStepItem> items = [];

    public UiStepBar()
    {
        compactBadgeText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        };
        var badge = new Border
        {
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(8, 2),
            Background = UiThemeBrushes.Resolve("AccentBrush", "#0078D4"),
            Child = compactBadgeText
        };
        compactTitleText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var compactStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        compactStack.Children.Add(badge);
        compactStack.Children.Add(compactTitleText);
        compactPanel = new Border { IsVisible = false, Child = compactStack };

        var host = new Grid();
        host.Children.Add(fullPanel);
        host.Children.Add(compactPanel);
        Content = host;
    }

    public void SetSteps(IReadOnlyList<UiStepItem> steps)
    {
        items = steps;
        Rebuild();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateResponsiveMode();
    }

    private void UpdateResponsiveMode()
    {
        bool compact = items.Count > 2 && Bounds.Width is > 0 and < 520;
        fullPanel.IsVisible = !compact;
        compactPanel.IsVisible = compact;
    }

    private void Rebuild()
    {
        fullPanel.Children.Clear();
        var accent = UiThemeBrushes.Resolve("AccentBrush", "#3B82F6");
        var success = UiThemeBrushes.Resolve("SemanticSuccessBrush", "#34D399");
        var successBg = UiThemeBrushes.Resolve("SemanticSuccessSurfaceBrush", "#2610B981");
        var primaryText = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");
        var mutedText = UiThemeBrushes.Resolve("TextMutedBrush", "#8491A4");
        var borderBrush = UiThemeBrushes.Resolve("SurfaceBorderStrongBrush", "#47FFFFFF");

        int currentIndex = -1;
        for (int i = 0; i < items.Count; i++)
        {
            var step = items[i];
            if (step.State == UiStepState.Current && currentIndex < 0) currentIndex = i;

            var node = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };

            var circle = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Background = step.State switch
                {
                    UiStepState.Completed => successBg,
                    UiStepState.Current => accent,
                    _ => Brushes.Transparent
                },
                BorderBrush = step.State switch
                {
                    UiStepState.Completed => success,
                    UiStepState.Current => accent,
                    _ => borderBrush
                },
                Child = new TextBlock
                {
                    Text = step.State == UiStepState.Completed ? "\uE73E" : (i + 1).ToString(),
                    FontFamily = step.State == UiStepState.Completed
                        ? new FontFamily("Segoe MDL2 Assets")
                        : FontFamily.Default,
                    FontSize = step.State == UiStepState.Completed ? 11 : 12,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = step.State switch
                    {
                        UiStepState.Completed => success,
                        UiStepState.Current => Brushes.White,
                        _ => mutedText
                    },
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var label = new TextBlock
            {
                Text = step.Title,
                FontSize = 13,
                FontWeight = step.State == UiStepState.Current ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = step.State == UiStepState.Pending ? mutedText : primaryText,
                VerticalAlignment = VerticalAlignment.Center
            };
            node.Children.Add(circle);
            node.Children.Add(label);
            fullPanel.Children.Add(node);

            if (i < items.Count - 1)
            {
                fullPanel.Children.Add(new Border
                {
                    Width = 24,
                    Height = 1.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = step.State == UiStepState.Completed ? success : borderBrush
                });
            }
        }

        if (items.Count > 0)
        {
            int active = currentIndex >= 0 ? currentIndex : items.Count - 1;
            compactBadgeText.Text = $"{active + 1}/{items.Count}";
            compactTitleText.Text = items[active].Title;
        }
        UpdateResponsiveMode();
    }
}
