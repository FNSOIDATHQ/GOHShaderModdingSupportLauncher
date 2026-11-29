using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace GOHShaderModdingSupportLauncher;

/// <summary>Guided two-step path setup view shown when game or profile folders are not yet configured.</summary>
public sealed class PathSetupGuide : UserControl
{
    private readonly MainWindow main;
    private readonly UiStepBar stepBar = new();
    private readonly TextBlock titleText = new() { Classes = { "pageTitle" } };
    private readonly TextBlock subtitleText = new() { Classes = { "subtitle" } };
    private readonly TextBlock gameStepTitle = new() { Classes = { "sectionTitle" } };
    private readonly TextBlock gameStepDesc = new() { Classes = { "subtitle" } };
    private readonly TextBlock gamePathValue = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Border gameStatusBadge = new();
    private readonly TextBlock gameStatusText = new() { FontSize = 12, FontWeight = FontWeight.Medium };
    private readonly Button browseGameButton = new() { Name = "setupBrowseGame", Classes = { "secondary" } };
    private readonly UiInfoBar gameErrorBar = new() { Severity = UiSeverity.Warning, IsVisible = false };

    private readonly TextBlock profileStepTitle = new() { Classes = { "sectionTitle" } };
    private readonly TextBlock profileStepDesc = new() { Classes = { "subtitle" } };
    private readonly TextBlock profilePathValue = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Border profileStatusBadge = new();
    private readonly TextBlock profileStatusText = new() { FontSize = 12, FontWeight = FontWeight.Medium };
    private readonly Button browseProfileButton = new() { Name = "setupBrowseProfile", Classes = { "secondary" } };
    private readonly UiInfoBar profileErrorBar = new() { Severity = UiSeverity.Warning, IsVisible = false };

    private readonly Button redetectButton = new() { Name = "setupRedetect", Classes = { "secondary" } };
    private readonly Button openSettingsButton = new() { Name = "setupOpenSettings", Classes = { "subtle" } };
    private readonly Button continueButton = new() { Name = "setupContinue", Classes = { "primary" }, IsEnabled = false };

    public PathSetupGuide(MainWindow main)
    {
        this.main = main;
        gameStatusBadge.Child = gameStatusText;
        profileStatusBadge.Child = profileStatusText;

        browseGameButton.Click += async (_, _) => await BrowseGameAsync();
        browseProfileButton.Click += async (_, _) => await BrowseProfileAsync();
        redetectButton.Click += async (_, _) => await RedetectAsync();
        openSettingsButton.Click += (_, _) => main.OpenSettingsPage();
        continueButton.Click += (_, _) => main.OpenLauncherIfReady();

        var container = new StackPanel
        {
            MaxWidth = 700,
            Spacing = 14,
            Margin = new Thickness(24, 24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(titleText);
        header.Children.Add(subtitleText);
        container.Children.Add(header);
        container.Children.Add(stepBar);

        container.Children.Add(BuildStepCard("1", gameStepTitle, gameStepDesc, gameStatusBadge, gamePathValue, browseGameButton, gameErrorBar));
        container.Children.Add(BuildStepCard("2", profileStepTitle, profileStepDesc, profileStatusBadge, profilePathValue, browseProfileButton, profileErrorBar));

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
        footer.Children.Add(redetectButton);
        Grid.SetColumn(openSettingsButton, 2);
        footer.Children.Add(openSettingsButton);
        Grid.SetColumn(continueButton, 3);
        footer.Children.Add(continueButton);
        container.Children.Add(footer);

        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = container
        };

        AttachedToVisualTree += (_, _) =>
        {
            LocalizedStrings.Instance.PropertyChanged += OnLanguageChanged;
            RefreshState();
        };
        DetachedFromVisualTree += (_, _) => LocalizedStrings.Instance.PropertyChanged -= OnLanguageChanged;
        RefreshState();
    }

    private static Border BuildStepCard(string number, TextBlock title, TextBlock description, Border statusBadge,
        TextBlock pathValue, Button browseButton, UiInfoBar errorBar)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        head.Children.Add(new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(0),
            Background = UiThemeBrushes.Resolve("AccentSurfaceBrush", "#2E0078D4"),
            BorderBrush = UiThemeBrushes.Resolve("AccentBorderBrush", "#80198CE6"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = number,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiThemeBrushes.Resolve("SemanticInfoBrush", "#4CA6FF"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        var titleBlock = new StackPanel { Spacing = 2 };
        titleBlock.Children.Add(title);
        titleBlock.Children.Add(description);
        Grid.SetColumn(titleBlock, 1);
        head.Children.Add(titleBlock);
        Grid.SetColumn(statusBadge, 2);
        head.Children.Add(statusBadge);
        browseButton.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(browseButton, 3);
        head.Children.Add(browseButton);

        var pathBox = new Border
        {
            Background = UiThemeBrushes.Resolve("SurfaceSubtleBrush", "#A6181D25"),
            BorderBrush = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(10, 8),
            Child = pathValue
        };

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(head);
        stack.Children.Add(pathBox);
        stack.Children.Add(errorBar);

        return new Border { Classes = { "card" }, Child = stack };
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizedStrings.Title)) RefreshState();
    }

    internal void RefreshState()
    {
        var t = LocalizedStrings.Instance;
        titleText.Text = t.Get("Setup_Title");
        subtitleText.Text = t.Get("Setup_Subtitle");
        gameStepTitle.Text = t.Get("Setup_StepGame");
        gameStepDesc.Text = t.Get("Setup_GameDesc");
        profileStepTitle.Text = t.Get("Setup_StepProfile");
        profileStepDesc.Text = t.Get("Setup_ProfileDesc");
        browseGameButton.Content = t.S_Browse;
        browseProfileButton.Content = t.S_Browse;
        redetectButton.Content = t.Get("Setup_Redetect");
        openSettingsButton.Content = t.Get("Setup_OpenSettings");
        continueButton.Content = t.Get("Setup_Continue");

        bool hasGame = main.HasGameRoot;
        bool hasProfile = main.HasProfileLoc;

        gamePathValue.Text = hasGame ? main.universalVars.gameDir!.FullName : t.Get("Setup_NotSet");
        gamePathValue.Foreground = hasGame
            ? UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA")
            : UiThemeBrushes.Resolve("TextMutedBrush", "#8491A4");
        ApplyBadge(gameStatusBadge, gameStatusText, hasGame, t);

        profilePathValue.Text = hasProfile ? main.universalVars.profileLoc : t.Get("Setup_NotSet");
        profilePathValue.Foreground = hasProfile
            ? UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA")
            : UiThemeBrushes.Resolve("TextMutedBrush", "#8491A4");
        ApplyBadge(profileStatusBadge, profileStatusText, hasProfile, t);

        stepBar.SetSteps([
            new UiStepItem(t.Get("Setup_StepGame"), hasGame ? UiStepState.Completed : UiStepState.Current),
            new UiStepItem(t.Get("Setup_StepProfile"), hasProfile ? UiStepState.Completed : hasGame ? UiStepState.Current : UiStepState.Pending),
            new UiStepItem(t.Get("Setup_StepDone"), hasGame && hasProfile ? UiStepState.Current : UiStepState.Pending)
        ]);

        continueButton.IsEnabled = hasGame && hasProfile;
    }

    private static void ApplyBadge(Border badge, TextBlock text, bool verified, LocalizedStrings t)
    {
        var (fg, bg, border, _) = UiThemeBrushes.ForSeverity(verified ? UiSeverity.Success : UiSeverity.Warning);
        badge.CornerRadius = new CornerRadius(0);
        badge.Padding = new Thickness(8, 3);
        badge.BorderThickness = new Thickness(1);
        badge.VerticalAlignment = VerticalAlignment.Center;
        badge.Background = bg;
        badge.BorderBrush = border;
        text.Foreground = fg;
        text.Text = verified ? t.Get("Setup_Detected") : t.Get("Setup_NotSet");
    }

    private async Task BrowseGameAsync()
    {
        gameErrorBar.IsVisible = false;
        string? folder = await PickFolderAsync(LocalizedStrings.Instance.S_GamePath);
        if (folder is null) return;
        if (!main.TrySetManualGameDirectory(folder))
        {
            gameErrorBar.Message = LocalizedStrings.Instance.Get("S_InvalidGamePath");
            gameErrorBar.IsVisible = true;
            return;
        }
        RefreshState();
    }

    private async Task BrowseProfileAsync()
    {
        profileErrorBar.IsVisible = false;
        string? folder = await PickFolderAsync(LocalizedStrings.Instance.S_GameConfigPath);
        if (folder is null) return;
        if (!main.TrySetManualProfileDirectory(folder))
        {
            profileErrorBar.Message = LocalizedStrings.Instance.Get("S_InvalidProfilePath");
            profileErrorBar.IsVisible = true;
            return;
        }
        RefreshState();
    }

    private async Task RedetectAsync()
    {
        gameErrorBar.IsVisible = false;
        profileErrorBar.IsVisible = false;
        redetectButton.IsEnabled = false;
        try
        {
            await main.RedetectPathsAsync();
            RefreshState();
        }
        finally
        {
            redetectButton.IsEnabled = true;
        }
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return null;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = title
        });
        return folders.Count > 0 ? folders[0].Path.LocalPath : null;
    }
}
