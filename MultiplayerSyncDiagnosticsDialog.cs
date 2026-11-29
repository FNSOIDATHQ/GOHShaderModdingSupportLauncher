using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace GOHShaderModdingSupportLauncher;

internal sealed class MultiplayerSyncDiagnosticsDialog : Window
{
    private readonly Func<MultiplayerSyncDiagnosticsRequest> requestFactory;
    private readonly TabControl tabs = new() { Name = "mpSyncTabs" };
    private readonly TabItem localTab = new() { Name = "mpSyncLocalTab" };
    private readonly TabItem compareTab = new() { Name = "mpSyncCompareTab" };
    private readonly StackPanel summaryPanel = new() { Spacing = 6 };
    private readonly TextBox reportBox = new()
    {
        Name = "mpSyncReportBox",
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Consolas, Courier New, monospace"),
        FontSize = 12
    };
    private readonly TextBlock compareHint = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
    private readonly TextBox teammateInput = new()
    {
        Name = "mpSyncTeammateInput",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        Height = 120,
        FontFamily = new FontFamily("Consolas, Courier New, monospace"),
        FontSize = 12
    };
    private readonly UiInfoBar compareSummaryBar = new() { Name = "mpSyncCompareSummary", IsVisible = false };
    private readonly StackPanel comparisonList = new() { Name = "mpSyncComparisonList", Spacing = 6 };
    private readonly Expander rawComparisonExpander = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsExpanded = false, IsVisible = false };
    private readonly TextBox comparisonBox = new()
    {
        Name = "mpSyncComparisonBox",
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 140,
        FontFamily = new FontFamily("Consolas, Courier New, monospace"),
        FontSize = 12
    };
    private readonly Button pasteCompareButton = new() { Name = "mpSyncPasteCompareButton" };
    private readonly Button runCompareButton = new() { Name = "mpSyncRunCompareButton" };
    private readonly Button clearCompareButton = new() { Name = "mpSyncClearCompareButton" };
    private readonly TextBlock statusText = new() { Name = "mpSyncStatusText", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
    private readonly Button copyButton = new() { Name = "mpSyncCopyButton" };
    private readonly Button saveButton = new() { Name = "mpSyncSaveButton" };
    private readonly Button openCompareButton = new() { Name = "mpSyncOpenCompareButton" };
    private readonly Button rescanButton = new() { Name = "mpSyncRescanButton" };
    private readonly Button closeButton = new() { Name = "mpSyncCloseButton", IsCancel = true };

    private CancellationTokenSource? scanCancellation;
    private MultiplayerSyncReport? currentReport;
    private string currentReportText = "";
    private TeammateComparisonResult? lastComparison;
    private bool scanning, closed;

    internal Task PendingScan { get; private set; } = Task.CompletedTask;

    private static string T(string key) => LocalizedStrings.Instance.Get(key);

    internal MultiplayerSyncDiagnosticsDialog(MainWindow owner)
        : this(() => MultiplayerSyncDiagnostics.CreateRequest(owner)) { }

    internal MultiplayerSyncDiagnosticsDialog(Func<MultiplayerSyncDiagnosticsRequest> requestFactory)
    {
        this.requestFactory = requestFactory;
        Width = 860;
        Height = 720;
        MinWidth = 560;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiThemeBrushes.Resolve("SurfaceDialogBrush", "#1C212A");

        compareHint.Foreground = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0");
        statusText.Foreground = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0");

        pasteCompareButton.Classes.Add("primary");
        runCompareButton.Classes.Add("secondary");
        clearCompareButton.Classes.Add("subtle");
        copyButton.Classes.Add("primary");
        saveButton.Classes.Add("secondary");
        openCompareButton.Classes.Add("secondary");
        rescanButton.Classes.Add("secondary");
        closeButton.Classes.Add("subtle");

        var summaryBorder = new Border
        {
            Padding = new Thickness(14, 11),
            CornerRadius = new CornerRadius(0),
            BorderThickness = new Thickness(1),
            Background = UiThemeBrushes.Resolve("SurfaceCardBrush", "#D61C212A"),
            BorderBrush = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF"),
            Child = summaryPanel
        };

        ScrollViewer.SetHorizontalScrollBarVisibility(reportBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(reportBox, ScrollBarVisibility.Auto);
        localTab.Content = new Border
        {
            Margin = new Thickness(0, 8, 0, 0),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            BorderBrush = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF"),
            Child = reportBox
        };

        ScrollViewer.SetHorizontalScrollBarVisibility(teammateInput, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(teammateInput, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(comparisonBox, ScrollBarVisibility.Auto);

        var compareActions = new WrapPanel
        {
            ItemSpacing = 8,
            LineSpacing = 6,
            Children = { pasteCompareButton, runCompareButton, clearCompareButton }
        };

        rawComparisonExpander.Content = comparisonBox;

        var comparisonScrollContent = new StackPanel
        {
            Spacing = 10,
            Children = { compareSummaryBar, comparisonList, rawComparisonExpander }
        };
        var comparisonScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = comparisonScrollContent
        };

        var compareGrid = new Grid
        {
            Margin = new Thickness(0, 10, 0, 0),
            RowDefinitions = new("Auto,Auto,Auto,*"),
            RowSpacing = 8
        };
        compareGrid.Children.Add(compareHint);
        Grid.SetRow(teammateInput, 1);
        compareGrid.Children.Add(teammateInput);
        Grid.SetRow(compareActions, 2);
        compareGrid.Children.Add(compareActions);
        Grid.SetRow(comparisonScroll, 3);
        compareGrid.Children.Add(comparisonScroll);
        compareTab.Content = compareGrid;

        tabs.Items.Add(localTab);
        tabs.Items.Add(compareTab);

        var footerButtons = new WrapPanel
        {
            ItemSpacing = 8,
            LineSpacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { copyButton, saveButton, openCompareButton, rescanButton, closeButton }
        };

        var root = new Grid
        {
            Margin = new Thickness(18),
            RowDefinitions = new("Auto,*,Auto,Auto"),
            RowSpacing = 12
        };
        root.Children.Add(summaryBorder);
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);
        Grid.SetRow(statusText, 2);
        root.Children.Add(statusText);
        Grid.SetRow(footerButtons, 3);
        root.Children.Add(footerButtons);
        Content = root;

        copyButton.Click += async (_, _) => await CopyReportAsync();
        saveButton.Click += async (_, _) => await SaveReportAsync();
        openCompareButton.Click += (_, _) =>
        {
            tabs.SelectedItem = compareTab;
            teammateInput.Focus(NavigationMethod.Tab);
        };
        rescanButton.Click += (_, _) => PendingScan = RunScanAsync();
        closeButton.Click += (_, _) => Close();
        pasteCompareButton.Click += async (_, _) => await PasteAndCompareAsync();
        runCompareButton.Click += (_, _) => RunComparison();
        clearCompareButton.Click += (_, _) =>
        {
            teammateInput.Text = "";
            lastComparison = null;
            comparisonBox.Text = "";
            comparisonList.Children.Clear();
            compareSummaryBar.IsVisible = false;
            rawComparisonExpander.IsVisible = false;
        };

        Opened += (_, _) => PendingScan = RunScanAsync();
        Closed += (_, _) =>
        {
            closed = true;
            scanCancellation?.Cancel();
            scanCancellation?.Dispose();
            LocalizedStrings.Instance.PropertyChanged -= LanguageChanged;
        };
        LocalizedStrings.Instance.PropertyChanged += LanguageChanged;
        ApplyTexts();
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizedStrings.U_MultiplayerSyncDiagnostics))
            ApplyTexts();
    }

    internal Task RunScanAsync() => ScanCoreAsync();

    private async Task ScanCoreAsync()
    {
        scanCancellation?.Cancel();
        scanCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        scanCancellation = cts;

        scanning = true;
        UpdateButtonStates();
        statusText.Text = T("MSD_Scanning");

        try
        {
            var request = requestFactory();
            var report = await Task.Run(() => MultiplayerSyncDiagnostics.Collect(request, cts.Token), cts.Token);
            if (closed || cts.IsCancellationRequested) return;

            currentReport = report;
            currentReportText = MultiplayerSyncDiagnostics.FormatReport(report);
            reportBox.Text = currentReportText;
            RenderSummary();
            if (!string.IsNullOrWhiteSpace(teammateInput.Text))
                RunComparison();
            statusText.Text = T("MSD_ScanCompleted");
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer scan or window close.
        }
        catch (Exception ex)
        {
            if (closed) return;
            AppDiagnostics.Log("Multiplayer sync diagnostics scan failed.", ex);
            statusText.Text = string.Format(T("MSD_ScanFailed"), ex.Message);
        }
        finally
        {
            if (ReferenceEquals(scanCancellation, cts))
            {
                scanning = false;
                UpdateButtonStates();
            }
        }
    }

    private void ApplyTexts()
    {
        Title = T("MSD_Title");
        localTab.Header = T("MSD_TabLocal");
        compareTab.Header = T("MSD_TabCompare");
        compareHint.Text = T("MSD_CompareHint");
        teammateInput.PlaceholderText = T("MSD_CompareWatermark");
        pasteCompareButton.Content = T("MSD_PasteAndCompare");
        runCompareButton.Content = T("MSD_RunCompare");
        clearCompareButton.Content = T("MSD_ClearCompare");
        rawComparisonExpander.Header = T("MSD_RawComparison");
        copyButton.Content = T("MSD_CopyReport");
        saveButton.Content = T("MSD_SaveReport");
        openCompareButton.Content = T("MSD_CompareTeammate");
        rescanButton.Content = scanning ? T("MSD_Scanning") : T("MSD_Rescan");
        closeButton.Content = T("MSD_Close");
        RenderSummary();
        if (lastComparison is not null && currentReport is not null)
            RunComparison();
    }

    private void UpdateButtonStates()
    {
        bool hasReport = !scanning && currentReport is not null;
        copyButton.IsEnabled = hasReport;
        saveButton.IsEnabled = hasReport;
        openCompareButton.IsEnabled = hasReport;
        pasteCompareButton.IsEnabled = hasReport;
        runCompareButton.IsEnabled = hasReport;
        rescanButton.IsEnabled = !scanning;
        rescanButton.Content = scanning ? T("MSD_Scanning") : T("MSD_Rescan");
    }

    private void RenderSummary()
    {
        summaryPanel.Children.Clear();
        if (currentReport is null)
        {
            summaryPanel.Children.Add(new TextBlock
            {
                Text = T("MSD_Scanning"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0")
            });
            return;
        }

        var r = currentReport;

        // 1. Profile alignment line
        string profileText = r.ProfileAlignment.Kind switch
        {
            ProfileAlignmentKind.AlignedDocumentsDefault => string.Format(T("MSD_SummaryProfileAligned"), r.ProfileAlignment.SelectedProfileRoot),
            ProfileAlignmentKind.AlignedLocalDataDefault => string.Format(T("MSD_SummaryProfileAlignedLocal"), r.ProfileAlignment.SelectedProfileRoot),
            ProfileAlignmentKind.AlignedLocalDataWithFlag => string.Format(T("MSD_SummaryProfileAlignedFlag"), r.ProfileAlignment.SelectedProfileRoot),
            ProfileAlignmentKind.MismatchDocumentsUnderOneDrive => string.Format(T("MSD_SummaryProfileOneDriveMismatch"),
                r.ProfileAlignment.SelectedProfileRoot, r.ProfileAlignment.ExpectedGameProfileRoot),
            ProfileAlignmentKind.MismatchCustomProfileRoot => string.Format(T("MSD_SummaryProfileCustomMismatch"),
                r.ProfileAlignment.SelectedProfileRoot, r.ProfileAlignment.ExpectedGameProfileRoot),
            _ => T("MSD_SummaryProfileUnselected")
        };
        AddSummaryLine(profileText, r.ProfileAlignment.IsMismatch ? UiSeverity.Error
            : r.ProfileAlignment.Kind == ProfileAlignmentKind.Unselected ? UiSeverity.Warning : UiSeverity.Success);

        // 2. Drive FS & Duplicate mods
        if (r.HasNonNtfsDrive)
            AddSummaryLine(string.Format(T("MSD_SummaryNonNtfs"), r.GameDriveFormat, r.LocalModsDriveFormat, r.WorkshopModsDriveFormat), UiSeverity.Warning);
        else
            AddSummaryLine(string.Format(T("MSD_SummaryDriveFsOk"), r.GameDriveFormat), UiSeverity.Success);

        if (r.DuplicateLoadIds.Count > 0)
        {
            int activeDups = r.DuplicateLoadIds.Count(d => d.IsActive);
            AddSummaryLine(string.Format(T("MSD_SummaryDuplicateMods"), r.DuplicateLoadIds.Count, activeDups),
                activeDups > 0 ? UiSeverity.Error : UiSeverity.Warning);
        }

        // 3. VFS collisions
        if (r.TotalSyncCollisions > 0)
            AddSummaryLine(string.Format(T("MSD_SummaryCollisionsFound"), r.TotalSyncCollisions, r.TotalPakOverridesLoose), UiSeverity.Warning);
        else
            AddSummaryLine(string.Format(T("MSD_SummaryCollisionsNone"), r.ActiveMods.Count), UiSeverity.Success);

        // 4. game.log CRC summary
        if (r.GameLog.RootCrc is not null || r.GameLog.MapsCrc is not null)
            AddSummaryLine(string.Format(T("MSD_SummaryLogCrc"), r.GameLog.RootCrc ?? "-", r.GameLog.MapsCrc ?? "-", r.GameLog.AppliedMods.Count), UiSeverity.Success);
        else if (!r.GameLog.Exists)
            AddSummaryLine(string.Format(T("MSD_SummaryLogMissing"), r.GameLog.LogPath), UiSeverity.Warning);
        else
            AddSummaryLine(T("MSD_SummaryLogNoCrc"), UiSeverity.Warning);

        if (!string.IsNullOrEmpty(r.GameLog.NewerOtherLogPath))
            AddSummaryLine(string.Format(T("MSD_SummaryNewerOtherLog"), r.GameLog.NewerOtherLogPath), UiSeverity.Warning);
    }

    private void AddSummaryLine(string text, UiSeverity severity)
    {
        var (fg, surface, border, glyph) = UiThemeBrushes.ForSeverity(severity);
        string tag = severity switch
        {
            UiSeverity.Success => T("MSD_BadgeOk"),
            UiSeverity.Error => T("MSD_BadgeError"),
            _ => T("MSD_BadgeWarn")
        };

        var badge = new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 2),
            MinWidth = 64,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Foreground = fg, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = tag, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };

        var message = new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA"),
            FontWeight = severity == UiSeverity.Success ? FontWeight.Normal : FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10
        };
        row.Children.Add(badge);
        Grid.SetColumn(message, 1);
        row.Children.Add(message);
        summaryPanel.Children.Add(row);
    }

    private async Task CopyReportAsync()
    {
        if (string.IsNullOrEmpty(currentReportText)) return;
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                statusText.Text = T("MSD_ClipboardUnavailable");
                return;
            }
            await clipboard.SetTextAsync(currentReportText);
            statusText.Text = T("MSD_Copied");
        }
        catch (Exception ex)
        {
            AppDiagnostics.Log("Unable to copy multiplayer sync report.", ex);
            statusText.Text = string.Format(T("MSD_CopyFailed"), ex.Message);
        }
    }

    private async Task SaveReportAsync()
    {
        if (string.IsNullOrEmpty(currentReportText)) return;
        try
        {
            var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider is null) return;
            var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("MSD_SaveReport"),
                SuggestedFileName = "goh-mp-sync-report.txt",
                DefaultExtension = "txt",
                FileTypeChoices = [new FilePickerFileType("Text") { Patterns = ["*.txt"] }]
            });
            if (file is null) return;
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            await writer.WriteAsync(currentReportText);
            statusText.Text = string.Format(T("MSD_Saved"), file.Name);
        }
        catch (Exception ex) when (FileManager.IsFileError(ex))
        {
            AppDiagnostics.Log("Unable to save multiplayer sync report.", ex);
            statusText.Text = string.Format(T("MSD_SaveFailed"), ex.Message);
        }
    }

    private async Task PasteAndCompareAsync()
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                statusText.Text = T("MSD_ClipboardUnavailable");
                return;
            }
            string? text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrWhiteSpace(text))
            {
                statusText.Text = T("MSD_ClipboardEmpty");
                return;
            }
            teammateInput.Text = text;
            RunComparison();
        }
        catch (Exception ex)
        {
            AppDiagnostics.Log("Unable to read clipboard for teammate comparison.", ex);
            statusText.Text = string.Format(T("MSD_PasteFailed"), ex.Message);
        }
    }

    internal TeammateComparisonResult? CompareWithText(string text)
    {
        teammateInput.Text = text;
        RunComparison();
        return lastComparison;
    }

    private void RunComparison()
    {
        if (currentReport is null) return;
        var result = MultiplayerSyncDiagnostics.CompareWithTeammateReport(currentReport, teammateInput.Text);
        lastComparison = result;
        comparisonBox.Text = FormatComparisonResult(result);
        RenderComparisonResult(result);
        statusText.Text = !result.IsValidReport
            ? result.ErrorMessage ?? T("MSD_CompareInvalid")
            : result.DifferenceCount == 0
                ? string.Format(T("MSD_CompareAllMatched"), result.WarningCount)
                : string.Format(T("MSD_CompareFoundDiffs"), result.DifferenceCount, result.WarningCount);
    }

    private void RenderComparisonResult(TeammateComparisonResult result)
    {
        comparisonList.Children.Clear();
        compareSummaryBar.IsVisible = true;
        rawComparisonExpander.IsVisible = true;

        if (!result.IsValidReport)
        {
            compareSummaryBar.Severity = UiSeverity.Error;
            compareSummaryBar.Title = null;
            compareSummaryBar.Message = result.ErrorMessage ?? T("MSD_CompareInvalid");
            return;
        }

        compareSummaryBar.Severity = result.DifferenceCount > 0
            ? UiSeverity.Error
            : result.WarningCount > 0 ? UiSeverity.Warning : UiSeverity.Success;
        compareSummaryBar.Title = null;
        compareSummaryBar.Message = result.DifferenceCount == 0
            ? string.Format(T("MSD_CompareAllMatched"), result.WarningCount)
            : string.Format(T("MSD_CompareFoundDiffs"), result.DifferenceCount, result.WarningCount);

        var primary = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");
        var secondary = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0");
        var cardBg = UiThemeBrushes.Resolve("SurfaceSubtleBrush", "#A6181D25");
        var cardBorder = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF");

        foreach (var item in result.Items)
        {
            var severity = item.IsMatch ? UiSeverity.Success : item.IsWarning ? UiSeverity.Warning : UiSeverity.Error;
            var (fg, surface, border, glyph) = UiThemeBrushes.ForSeverity(severity);
            string badgeLabel = item.IsMatch ? T("MSD_BadgeOk") : item.IsWarning ? T("MSD_BadgeWarn") : T("MSD_BadgeDiff");

            var badge = new Border
            {
                CornerRadius = new CornerRadius(0),
                Background = surface,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2),
                MinWidth = 66,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Foreground = fg, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = badgeLabel, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };

            var textStack = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = item.Label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = primary, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = item.Details, FontSize = 12.5, Foreground = secondary, TextWrapping = TextWrapping.Wrap }
                }
            };

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 12
            };
            row.Children.Add(badge);
            Grid.SetColumn(textStack, 1);
            row.Children.Add(textStack);

            comparisonList.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(0),
                Background = cardBg,
                BorderBrush = item.IsMatch ? cardBorder : border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9),
                Child = row
            });
        }
    }

    private static string FormatComparisonResult(TeammateComparisonResult result)
    {
        if (!result.IsValidReport)
            return result.ErrorMessage ?? T("MSD_CompareInvalid");

        var sb = new StringBuilder();
        sb.AppendLine(result.DifferenceCount == 0
            ? string.Format(T("MSD_CompareAllMatched"), result.WarningCount)
            : string.Format(T("MSD_CompareFoundDiffs"), result.DifferenceCount, result.WarningCount));
        sb.AppendLine();

        foreach (var item in result.Items)
        {
            string badge = item.IsMatch ? "[OK]  " : item.IsWarning ? "[WARN]" : "[DIFF]";
            sb.AppendLine($"{badge} {item.Label}: {item.Details}");
        }
        return sb.ToString().TrimEnd();
    }
}
