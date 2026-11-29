#if DEBUG
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GOHShaderModdingSupportLauncher;

internal sealed class ModInspectionDialog : Window
{
    private readonly MainWindow owner;
    private readonly string? directory;
    private Mod? mod;
    private readonly Border summaryCard = new() { CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(1), Padding = new Thickness(14, 12) };
    private readonly StackPanel summaryContent = new() { Spacing = 8 };
    private readonly Expander detailsExpander = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsExpanded = false };
    private readonly SelectableTextBlock description = new() { Name = "modInspectionDescription", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
    private readonly Border legendCard = new() { CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(1), Padding = new Thickness(14, 12) };
    private readonly StackPanel legendContent = new() { Spacing = 10 };
    private readonly Expander rulesExpander = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsExpanded = false };
    private readonly SelectableTextBlock help = new() { Name = "modInspectionHelp", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button folder = new() { Name = "inspectionOpenFolder" };
    private readonly Button refresh = new() { Name = "inspectionRefresh" };
    private readonly Button close = new() { Name = "inspectionClose", IsCancel = true, IsDefault = true };
    private readonly CancellationTokenSource lifetime = new();
    private bool busy, closed;

    internal ModInspectionDialog(MainWindow owner, Mod? mod)
    {
        this.owner = owner;
        this.mod = mod;
        directory = mod?.path;
        Width = 720; Height = 660; MinWidth = 400; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiThemeBrushes.Resolve("SurfaceDialogBrush", "#1C212A");

        summaryCard.Background = UiThemeBrushes.Resolve("SurfaceCardBrush", "#D61C212A");
        summaryCard.BorderBrush = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF");
        summaryCard.Child = summaryContent;

        legendCard.Background = UiThemeBrushes.Resolve("SurfaceCardBrush", "#D61C212A");
        legendCard.BorderBrush = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF");
        legendCard.Child = legendContent;

        detailsExpander.Content = description;
        rulesExpander.Content = help;
        error.Foreground = UiThemeBrushes.Resolve("SemanticDangerBrush", "#F87171");

        folder.Classes.Add("secondary");
        refresh.Classes.Add("secondary");
        close.Classes.Add("primary");

        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { folder, refresh, close } };
        var reader = new StackPanel { Spacing = 12, Children = { summaryCard, detailsExpander, legendCard, rulesExpander } };
        var grid = new Grid { Margin = new Thickness(18), RowDefinitions = new("*,Auto,Auto"), RowSpacing = 12 };
        grid.Children.Add(new ScrollViewer { Content = reader, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Grid.SetRow(error, 1); grid.Children.Add(error);
        Grid.SetRow(buttons, 2); grid.Children.Add(buttons); Content = grid;

        folder.Click += (_, _) => OpenFolder();
        refresh.Click += async (_, _) => await RefreshAsync();
        close.Click += (_, _) => Close();
        Opened += (_, _) => close.Focus(NavigationMethod.Tab);
        Closed += (_, _) => { closed = true; lifetime.Cancel(); LocalizedStrings.Instance.PropertyChanged -= LanguageChanged; };
        LocalizedStrings.Instance.PropertyChanged += LanguageChanged;
        Render();
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(LocalizedStrings.MI_Features)) Render(); }

    private void Render()
    {
        Title = ModInspectionPresentation.Text("HelpTitle");
        bool hasMod = directory is not null;
        summaryCard.IsVisible = hasMod;
        detailsExpander.IsVisible = hasMod;
        description.IsVisible = hasMod;
        detailsExpander.Header = ModInspectionPresentation.Text("Details");
        description.Text = ModInspectionPresentation.Details(mod);

        RenderSummary();
        RenderLegend();

        rulesExpander.Header = LocalizedStrings.Instance.Get("MI_RulesBoundary");
        help.Text = string.Join("\n\n", new[] { "HelpMixed", "HelpDisable", "HelpLimits" }
            .Select(ModInspectionPresentation.Text));
        folder.Content = ModInspectionPresentation.Text("OpenFolder");
        refresh.Content = ModInspectionPresentation.Text(busy ? "Checking" : "Recheck");
        close.Content = ModInspectionPresentation.Text("Close");
        folder.IsVisible = refresh.IsVisible = hasMod;
        folder.IsEnabled = hasMod && Directory.Exists(directory);
        refresh.IsEnabled = !busy;
        error.IsVisible = !string.IsNullOrWhiteSpace(error.Text);
        AutomationProperties.SetName(description, ModInspectionPresentation.Text("Details"));
    }

    private void RenderSummary()
    {
        summaryContent.Children.Clear();
        if (mod is null) return;
        var primary = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");
        var secondary = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0");
        summaryContent.Children.Add(new TextBlock { Text = mod.DisplayName, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = primary, TextWrapping = TextWrapping.Wrap });
        if (mod.Inspection is { } result)
        {
            var kv = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, RowSpacing = 6 };
            void AddRow(string label, Control value)
            {
                int row = kv.RowDefinitions.Count;
                kv.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var keyBlock = new TextBlock { Text = label, FontSize = 12.5, Foreground = secondary, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(keyBlock, row);
                kv.Children.Add(keyBlock);
                Grid.SetRow(value, row);
                Grid.SetColumn(value, 1);
                kv.Children.Add(value);
            }
            AddRow(ModInspectionPresentation.Text("Source"), new TextBlock { Text = mod.SourceLabel, FontSize = 13, Foreground = primary });
            var (fg, surface, border, glyph) = UiThemeBrushes.ForSeverity(result.CanActivate ? UiSeverity.Success : UiSeverity.Warning);
            AddRow(ModInspectionPresentation.Text("Features"), new ModFeaturesView { Mod = mod });
            AddRow(LocalizedStrings.Instance.Get("MI_StatusLabel"), new Border
            {
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(8, 2),
                Background = surface,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = fg, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = ModInspectionPresentation.Qualification(result), FontSize = 12, Foreground = fg, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            });
            summaryContent.Children.Add(kv);
        }
        else
        {
            summaryContent.Children.Add(new TextBlock
            {
                Text = ModInspectionPresentation.Text(mod.IsInspectionPending ? "Checking" : "NotInspected"),
                FontSize = 13,
                Foreground = secondary
            });
        }
    }

    private void RenderLegend()
    {
        legendContent.Children.Clear();
        legendContent.Children.Add(new TextBlock
        {
            Text = ModInspectionPresentation.Text("Features"),
            FontSize = 14.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA")
        });
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, RowSpacing = 8 };
        for (int i = 0; i < ModFeatureHintView.FeatureKeys.Length; i++)
        {
            string key = ModFeatureHintView.FeatureKeys[i];
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var badge = ModFeatureBadge.Create(key);
            badge.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(badge, i);
            grid.Children.Add(badge);
            var desc = new TextBlock
            {
                Text = ModInspectionPresentation.Text("FeatureHint" + key).TrimStart('：', ':', ' ', '—', '-'),
                FontSize = 12.5,
                Foreground = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(desc, i);
            Grid.SetColumn(desc, 1);
            grid.Children.Add(desc);
        }
        legendContent.Children.Add(grid);
    }

    private void OpenFolder()
    {
        if (directory is null) return;
        try { Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true }); }
        catch (Exception ex) when (FileManager.IsFileError(ex) || ex is Win32Exception)
        {
            error.Text = ModInspectionPresentation.Text("OpenFailed") + "\n" + ex.Message;
            error.IsVisible = true;
        }
    }

    internal async Task RefreshAsync()
    {
        if (busy || directory is null) return;
        busy = true; error.Text = ""; Render();
        try
        {
            bool applied = await owner.CheckModsAsync(() =>
                owner.FindInspectedLocalMod(directory) is { } candidate ? [candidate] : [],
                lifetime.Token, force: true, protectOptions: false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (closed) return;
                mod = owner.FindInspectedLocalMod(directory);
                if (!applied || mod is null) error.Text = ModInspectionPresentation.Text("SnapshotUnavailable");
            });
        }
        catch (Exception ex) when (FileManager.IsFileError(ex))
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            { if (!closed) { mod = null; error.Text = ModInspectionPresentation.Text("CheckFailed") + "\n" + ex.Message; } });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => { busy = false; if (!closed) Render(); });
        }
    }
}
#endif
