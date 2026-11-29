using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GOHShaderModdingSupportLauncher;

public enum UiSeverity
{
    Info,
    Success,
    Warning,
    Error
}

internal static class UiThemeBrushes
{
    internal static IBrush Resolve(string key, string fallbackHex) =>
        Application.Current?.TryFindResource(key, out var resource) == true && resource is IBrush brush
            ? brush
            : Brush.Parse(fallbackHex);

    internal static (IBrush Foreground, IBrush Surface, IBrush Border, string Glyph) ForSeverity(UiSeverity severity) =>
        severity switch
        {
            UiSeverity.Success => (
                Resolve("SemanticSuccessBrush", "#34D399"),
                Resolve("SemanticSuccessSurfaceBrush", "#2610B981"),
                Resolve("SemanticSuccessBorderBrush", "#6634D399"),
                "\uE73E"),
            UiSeverity.Warning => (
                Resolve("SemanticWarningBrush", "#FBBF24"),
                Resolve("SemanticWarningSurfaceBrush", "#26F59E0B"),
                Resolve("SemanticWarningBorderBrush", "#66FBBF24"),
                "\uE7BA"),
            UiSeverity.Error => (
                Resolve("SemanticDangerBrush", "#F87171"),
                Resolve("SemanticDangerSurfaceBrush", "#26EF4444"),
                Resolve("SemanticDangerBorderBrush", "#66F87171"),
                "\uEA39"),
            _ => (
                Resolve("SemanticInfoBrush", "#60A5FA"),
                Resolve("SemanticInfoSurfaceBrush", "#263B82F6"),
                Resolve("SemanticInfoBorderBrush", "#6660A5FA"),
                "\uE946")
        };
}

/// <summary>Compact semantic status bar with icon, concise text, optional inline action and dismiss button.</summary>
public sealed class UiInfoBar : UserControl
{
    public static readonly StyledProperty<UiSeverity> SeverityProperty =
        AvaloniaProperty.Register<UiInfoBar, UiSeverity>(nameof(Severity), UiSeverity.Info);
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<UiInfoBar, string?>(nameof(Title));
    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<UiInfoBar, string?>(nameof(Message));
    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<UiInfoBar, string?>(nameof(ActionText));
    public static readonly StyledProperty<bool> IsClosableProperty =
        AvaloniaProperty.Register<UiInfoBar, bool>(nameof(IsClosable));

    public UiSeverity Severity { get => GetValue(SeverityProperty); set => SetValue(SeverityProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }
    public string? ActionText { get => GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public bool IsClosable { get => GetValue(IsClosableProperty); set => SetValue(IsClosableProperty, value); }

    public event EventHandler? ActionClicked;
    public event EventHandler? Closed;

    private readonly Border container;
    private readonly TextBlock icon;
    private readonly TextBlock titleText;
    private readonly TextBlock messageText;
    private readonly Button actionButton;
    private readonly Button closeButton;

    public UiInfoBar()
    {
        icon = new TextBlock
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };
        titleText = new TextBlock
        {
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        messageText = new TextBlock
        {
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(titleText);
        textStack.Children.Add(messageText);

        actionButton = new Button
        {
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(0)
        };
        actionButton.Classes.Add("secondary");
        actionButton.Click += (_, _) => ActionClicked?.Invoke(this, EventArgs.Empty);

        closeButton = new Button
        {
            IsVisible = false,
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            Content = "\uE8BB",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        closeButton.Classes.Add("subtle");
        closeButton.Click += (_, _) =>
        {
            IsVisible = false;
            Closed?.Invoke(this, EventArgs.Empty);
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 10
        };
        grid.Children.Add(icon);
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);
        Grid.SetColumn(actionButton, 2);
        grid.Children.Add(actionButton);
        Grid.SetColumn(closeButton, 3);
        grid.Children.Add(closeButton);

        container = new Border
        {
            CornerRadius = new CornerRadius(0),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10),
            Child = grid
        };
        Content = container;
        ApplyVisuals();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SeverityProperty || change.Property == TitleProperty ||
            change.Property == MessageProperty || change.Property == ActionTextProperty ||
            change.Property == IsClosableProperty)
        {
            ApplyVisuals();
        }
    }

    private void ApplyVisuals()
    {
        var (foreground, surface, border, glyph) = UiThemeBrushes.ForSeverity(Severity);
        container.Background = surface;
        container.BorderBrush = border;
        icon.Text = glyph;
        icon.Foreground = foreground;

        titleText.Text = Title ?? "";
        titleText.IsVisible = !string.IsNullOrWhiteSpace(Title);
        titleText.Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");

        messageText.Text = Message ?? "";
        messageText.IsVisible = !string.IsNullOrWhiteSpace(Message);
        messageText.Foreground = string.IsNullOrWhiteSpace(Title)
            ? UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA")
            : UiThemeBrushes.Resolve("TextSecondaryBrush", "#B5C0CF");

        actionButton.Content = ActionText ?? "";
        actionButton.IsVisible = !string.IsNullOrWhiteSpace(ActionText);
        if (!string.IsNullOrWhiteSpace(ActionText))
            AutomationProperties.SetName(actionButton, ActionText);

        closeButton.IsVisible = IsClosable;
        AutomationProperties.SetName(closeButton, LocalizedStrings.Instance.Get("LU_Close"));
    }
}
