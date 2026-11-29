using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private sealed record FileEntry(string Key, RemoteModFile? File, ModFileGroup? Group);
    private FileEntry[] fileEntries = [];
    private ReadingSession? renderedFileSession;
    private string? renderedFileKey;
    private bool fileImageExpanded;
    private int fileGeneration;

    private void SaveFileReadingPosition()
    {
        if (session is not { } current || renderedFileSession != current) return;
        if (fileNavigationScroll.IsVisible) current.FileNavigationPosition = fileNavigationScroll.Offset;
        if (fileImageExpanded || !fileContent.IsVisible || !fileReadingSurface.IsVisible || renderedFileKey is null) return;
        current.FilePosition = fileScroll.Offset;
        current.FilePositions[renderedFileKey] = fileScroll.Offset;
    }

    private void RestoreFilePosition(Vector position)
    {
        var expected = session;
        int generation = fileGeneration;
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed || session != expected || generation != fileGeneration || !fileContent.IsVisible || !fileReadingSurface.IsVisible || fileImageExpanded) return;
            fileScroll.Offset = position;
        }, DispatcherPriority.Loaded);
    }

    private void RenderFiles(RemoteMod mod, CancellationToken token)
    {
        if (session is not { } current || current.Mod.Id != mod.Id) return;
        SaveFileReadingPosition();
        var chosen = fileChoices.Count > 0 ? fileChoices.Where(pair => pair.Value.IsChecked == true)
            .Select(pair => (pair.Key.Id, pair.Key.Revision)).ToHashSet() : current.Chosen.ToHashSet();
        if (snapshotFresh && snapshot is not null)
        {
            int removed = chosen.RemoveWhere(key => !snapshot.Files.Any(file => (file.Id, file.Revision) == key && file.CanDownload));
            if (removed > 0) ReportNotice(string.Format(T("FileChoicesChanged"), removed), key: "fileChoices", attention: true);
        }
        current.Chosen.Clear(); current.Chosen.UnionWith(chosen);
        var navigationPosition = renderedFileSession == current && fileNavigationScroll.IsVisible ? fileNavigationScroll.Offset : current.FileNavigationPosition;
        files.Children.Clear(); fileChoices.Clear(); fileNotice.Children.Clear();
        AddPageNotice(mod, token);
        var subscription = Subscription(mod);
        var notices = subscription is not null ? ModUpdateCheckService.GetNotices(subscription) : [];
        var displayed = (snapshot?.Files ?? []).Concat(notices.Select(item => item.File))
            .Concat(subscription?.Downloads.Select(item => item.File) ?? []).DistinctBy(file => file.Id).ToArray();
        var groups = ModUpdateCheckService.MergeGroups(subscription?.Files.Groups ?? [], snapshot?.Groups ?? []);
        var entries = new List<FileEntry>();
        foreach (var group in groups)
        {
            var members = displayed.Where(file => file.GroupId == group.Id).ToArray();
            if (snapshot?.Groups.Any(item => item.Id == group.Id) == true && !snapshot.Files.Any(file => file.GroupId == group.Id))
                entries.Add(new("group:" + group.Id, null, group));
            foreach (var file in members) entries.Add(new("file:" + file.Id, file, group));
        }
        entries.AddRange(displayed.Where(file => !entries.Any(entry => entry.File?.Id == file.Id))
            .Select(file => new FileEntry("file:" + file.Id, file, null)));
        fileEntries = entries.ToArray();
        if (!entries.Any(entry => entry.Key == current.File))
        { current.File = entries.FirstOrDefault()?.Key; fileImageExpanded = false; current.FileImage = null; if (details.SelectedIndex == 1) SetReadingContext(FileContext()); }
        string? previousGroup = null;
        foreach (var entry in entries)
        {
            if (entry.File is not null && entry.Group is { } version && version.Id != previousGroup)
            {
                var heading = Text(version.Title, 13);
                heading.FontWeight = FontWeight.SemiBold;
                heading.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
                heading.Margin = new Thickness(2, previousGroup is null ? 0 : 8, 0, 2);
                files.Children.Add(heading);
            }
            previousGroup = entry.Group?.Id;
            bool isSelected = entry.Key == current.File;
            var row = new Grid { ColumnDefinitions = new("Auto,*") };
            var file = entry.File;
            var presentation = file is null ? null : ModFilePresentation.From(file, mod.Id.Provider);
            string caption = presentation?.Title ?? entry.Group!.Title;

            var label = Column(); label.Spacing = 4;
            var name = Text(caption, 13.5); name.Name = "subscriptionFileName";
            name.FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Normal;
            name.Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA");
            name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxLines = 1;
            label.Children.Add(name);

            // Compact single-row metadata strip (Date · Size · Source Host · Update badge)
            var metaRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 3, VerticalAlignment = VerticalAlignment.Center };
            if ((file?.PublishedAt ?? file?.UpdatedAt ?? (file is null ? entry.Group?.PublishedAt : null)) is { } date)
            {
                var dateLabel = new TextBlock
                {
                    Name = "subscriptionFileDate",
                    Text = date.ToLocalTime().ToString("d"),
                    FontSize = 11.5,
                    Foreground = ThemeBrush("TextMutedBrush", "#8894A6"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                metaRow.Children.Add(dateLabel);
            }
            if (file?.SizeBytes is { } size)
            {
                var sizeLabel = new TextBlock
                {
                    Name = "subscriptionFileSize",
                    Text = FormatBytes(size),
                    FontSize = 11.5,
                    Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                metaRow.Children.Add(sizeLabel);
            }
            if (presentation?.Host is { } host)
            {
                var hostLabel = new TextBlock
                {
                    Name = "subscriptionFileHost",
                    Text = string.Format(T("FileDownloadHost"), host),
                    FontSize = 11.5,
                    Foreground = ThemeBrush("SemanticInfoBrush", "#4CA6FF"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                metaRow.Children.Add(hostLabel);
            }
            if (file is null)
            {
                metaRow.Children.Add(new TextBlock
                {
                    Text = T("ReleaseWithoutFiles"),
                    FontSize = 11.5,
                    Foreground = ThemeBrush("TextMutedBrush", "#8894A6"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            if (file is not null && notices.FirstOrDefault(item => item.File.Id == file.Id && item.File.Revision == file.Revision) is { } notice)
            {
                var badgeText = new TextBlock
                {
                    Name = "subscriptionFileNotice",
                    Text = T(notice.Kind == FileUpdateKind.NewFile ? "NewFile" : "ChangedFile"),
                    FontSize = 11,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = ThemeBrush("SemanticInfoBrush", "#4CA6FF")
                };
                metaRow.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(0),
                    Padding = new Thickness(5, 1),
                    Background = ThemeBrush("AccentSurfaceBrush", "#2E0078D4"),
                    BorderBrush = ThemeBrush("AccentBorderBrush", "#80198CE6"),
                    BorderThickness = new Thickness(1),
                    Child = badgeText
                });
            }
            if (metaRow.Children.Count > 0) label.Children.Add(metaRow);

            var button = new Button
            {
                Tag = entry.Key,
                Content = label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(0)
            };
            button.Click += (_, _) => SelectFile(entry.Key);
            if (isSelected) button.FontWeight = FontWeight.Bold;
            ToolTip.SetTip(button, caption);
            Avalonia.Automation.AutomationProperties.SetName(button, caption);

            if (file is not null)
            {
                bool available = snapshot?.Files.Any(item => item.Id == file.Id && item.Revision == file.Revision && item.CanDownload) == true;
                var choice = new CheckBox
                {
                    Name = "subscriptionFileChoice",
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0),
                    IsEnabled = available && subscription?.State is not (SubscriptionState.RemovalPending or SubscriptionState.RemovalFailed),
                    IsChecked = available && chosen.Contains((file.Id, file.Revision))
                };
                ToolTip.SetTip(choice, T("SelectForDownload") + " " + caption);
                choice.IsCheckedChanged += (_, _) =>
                {
                    if (choice.IsChecked == true) current.Chosen.Add((file.Id, file.Revision));
                    else current.Chosen.Remove((file.Id, file.Revision));
                    UpdateFileSelection();
                };
                fileChoices.Add(file, choice);
                var checkZone = new Border
                {
                    Padding = new Thickness(10, 6, 8, 6),
                    BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
                    BorderThickness = new Thickness(0, 0, 1, 0),
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Child = choice
                };
                row.Children.Add(checkZone);
            }
            Grid.SetColumn(button, 1); row.Children.Add(button);

            var rowCard = new Border
            {
                CornerRadius = new CornerRadius(0),
                Background = isSelected
                    ? ThemeBrush("AccentSurfaceBrush", "#2E0078D4")
                    : ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
                BorderBrush = isSelected
                    ? ThemeBrush("AccentBorderBrush", "#80198CE6")
                    : ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
                BorderThickness = new Thickness(1),
                Child = row
            };
            files.Children.Add(rowCard);
        }
        if (entries.Count == 0 && snapshot is not null) files.Children.Add(Text(T("Empty")));
        UpdateFileSelection(); UpdateFileNavigationLayout(); RenderSelectedFile();
        RestorePosition(fileNavigationScroll, navigationPosition);
    }

    private void UpdateFileSelection()
    {
        int count = fileChoices.Count(pair => pair.Value.IsEnabled && pair.Value.IsChecked == true);
        selectedFileCount.Text = string.Format(T("SelectedFileCount"), count);
        downloadSelected.Content = count > 0 ? string.Format(T("SubscribeDownloadCount"), count) : T("SubscribeDownload");
        downloadSelected.IsEnabled = count > 0 && !operationBusy;
        ToolTip.SetTip(downloadSelected, count == 0 ? T("SelectFilesFirstTip") : null);
        downloadSelected.IsVisible = Subscription()?.State is not (SubscriptionState.RemovalPending or SubscriptionState.RemovalFailed);
    }

    private void SelectFile(string key)
    {
        if (session is not { } current || !fileEntries.Any(entry => entry.Key == key)) return;
        CancelLinkNavigation();
        bool restoreFocus = fileNavigationToggle.IsVisible && fileNavigationScroll.IsKeyboardFocusWithin;
        CancelRefresh(); CancelTranslation();
        SaveFileReadingPosition(); fileImageExpanded = false; current.File = key; current.FileNavigationOnly = false; readerGeneration++;
        current.FileImage = null; SetReadingContext(FileContext());
        RenderFiles(current.Mod, DetailToken);
        if (restoreFocus) fileNavigationToggle.Focus(Avalonia.Input.NavigationMethod.Tab);
    }

    private void RenderSelectedFile()
    {
        if (session is not { } current) return;
        if (fileImageExpanded && renderedFileSession == current && renderedFileKey == current.File) return;
        fileGeneration++; renderedFileSession = current; renderedFileKey = current.File; fileImageExpanded = false;
        fileReader.Children.Clear();
        pageStatus.Remove("fileDownload"); RenderStatus();
        if (fileEntries.FirstOrDefault(entry => entry.Key == current.File) is not { } entry) { RefreshTasks(); return; }
        var file = entry.File;
        var group = entry.Group;
        var fileDocument = file is null ? new ModReadingDocument() : ReadingDocument(file.Document, file.Description, file.BrowserUrl ?? file.PageUrl);
        var groupDocument = group is null ? new ModReadingDocument() : ReadingDocument(group.Document, group.Description, group.PageUrl);
        if (details.SelectedIndex == 1) PrepareTranslationSource(fileDocument, groupDocument);
        if (file is not null)
        {
            if (file.IsSourceSnapshot)
                fileReader.Children.Add(new UiInfoBar { Severity = UiSeverity.Info, Message = T("SourceSnapshot") });
            bool present = snapshot?.Files.Any(item => item.Id == file.Id && item.Revision == file.Revision) == true;
            if (!present)
                fileReader.Children.Add(new UiInfoBar { Severity = UiSeverity.Warning, Message = T("FileUnavailable") });
            else if (!file.CanDownload)
            {
                fileReader.Children.Add(new UiInfoBar { Severity = UiSeverity.Warning, Message = T("DownloadUnavailable") });
                if (!string.IsNullOrWhiteSpace(file.DownloadUnavailableReason))
                {
                    var diagnostic = BeginStatus("fileDownload", "Completed", ModFilePresentation.From(file, current.Mod.Id.Provider).Title);
                    EndStatus(diagnostic, ModPageOperationState.Succeeded, file.DownloadUnavailableReason);
                }
            }
            if (string.IsNullOrWhiteSpace(file.Description) && (!ModDocumentParser.HasDocument(file.Document) || file.Document!.Blocks.Length == 0))
            {
                var emptyNote = Text(T("NoFileDescription"), 13);
                emptyNote.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
                fileReader.Children.Add(emptyNote);
            }
            else AddContextDocument(fileReader, fileDocument, FileContext());
            AddFileAcknowledgements(current.Mod, file);
        }
        if (group is not null)
        {
            var context = new ReadingContext("release", group.PageUrl);
            var heading = Text(T("SharedVersionNotes"), 15.5);
            heading.FontWeight = FontWeight.SemiBold;
            heading.Margin = new Thickness(0, 6, 0, 0);
            BindReadingContext(heading, context); fileReader.Children.Add(heading);
            if (file is null)
                fileReader.Children.Add(new UiInfoBar { Severity = UiSeverity.Info, Message = T("ReleaseWithoutFiles") });
            AddContextDocument(fileReader, groupDocument, context);
            if (group.InstallationInstructions.Length > 0)
                fileReader.Children.Add(new UiInfoBar { Severity = UiSeverity.Info, Message = T("InstallationInOverview") });
        }
        if (details.SelectedIndex == 1 && !operation.IsVisible)
        {
            if (current.Context is null || current.Context.Kind == "file") SetReadingContext(FileContext());
            else if (current.Context.Kind == "release") SetReadingContext(group is null ? FileContext() : new("release", group.PageUrl));
        }
        RefreshTasks();
        RestoreFilePosition(current.FilePositions.GetValueOrDefault(entry.Key));
    }

    private void AddFileAcknowledgements(RemoteMod mod, RemoteModFile file)
    {
        if (Subscription(mod) is not { } sub || !ModUpdateCheckService.GetNotices(sub).Any(item => item.File.Id == file.Id && item.File.Revision == file.Revision)) return;
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var state in new[] { FileNoticeState.Read, FileNoticeState.Ignored })
        {
            var button = Action(T(state == FileNoticeState.Read ? "MarkRead" : "Ignore"), async () =>
            {
                var expected = session; var token = DetailToken;
                await Task.Run(() => runtime!.Updates.Acknowledge(sub.Id, file.Id, file.Revision, state), token);
                await runtime!.RefreshLibraryAsync(token);
                if (expected is null || !IsCurrent(expected, token)) return;
                runtime.NotifyChanged(); RefreshTracking(); RenderFiles(mod, token);
            });
            button.Classes.Add("secondary");
            actions.Children.Add(button);
        }
        fileReader.Children.Add(actions);
    }
}
