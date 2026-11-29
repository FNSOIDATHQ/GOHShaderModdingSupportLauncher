using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GOHShaderModdingSupportLauncher.WorkshopPublishing;

namespace GOHShaderModdingSupportLauncher;

public partial class WorkshopPublishingPage : UserControl
{
    private readonly MainWindow main;
    private readonly WorkshopDraftStore store;
    private readonly DispatcherTimer heartbeat = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<WorkshopFields, CheckBox> checks;
    private readonly Dictionary<WorkshopFields, (Button Badge, Button Revert)> fieldBadges;
    private readonly Dictionary<WorkshopFields, TextBlock> fieldLabels;
    private readonly Dictionary<ulong, WorkshopItem> onlineBaselines = new();
    private CancellationTokenSource? operation;
    private IWorkshopAuthorSession? session;
    private string Game => main.universalVars.gameDir?.FullName ?? "";
    private enum AuthorTab { Create, Manage, Drafts }
    private AuthorTab tab;
    private WorkshopDraft form;
    private WorkshopDraft createForm;
    private WorkshopDraft? updateForm;
    private readonly Dictionary<ulong, WorkshopDraft> updates = new();
    private readonly WorkshopDraftStore journal;
    private List<WorkshopDraft> publications = [];
    private List<WorkshopItem>? publishedItems;
    private readonly Dictionary<ulong, string> publishedTitles = new();
    private ulong lastOwner;
    private bool EditingWork => tab == AuthorTab.Manage && updateForm is not null;

    private bool active, closed, binding;
    private static string T(string key) => LocalizedStrings.Instance.Get("WP_" + key);

    internal WorkshopPublishingPage(MainWindow main, string settingsPath)
    {
        this.main = main;
        store = new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "workshop-drafts"));
        journal = new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "workshop-publications"), "WP_PublicationChanged");
        createForm = form = new() { Game = Game };
        InitializeComponent();
        checks = new()
        {
            [WorkshopFields.Content] = useContent,
            [WorkshopFields.Title] = useTitle,
            [WorkshopFields.Description] = useDescription,
            [WorkshopFields.Preview] = usePreview,
            [WorkshopFields.Tags] = useTags,
            [WorkshopFields.Visibility] = useVisibility
        };
        fieldBadges = new()
        {
            [WorkshopFields.Content] = (badgeContent, revertContent),
            [WorkshopFields.Title] = (badgeTitle, revertTitle),
            [WorkshopFields.Description] = (badgeDescription, revertDescription),
            [WorkshopFields.Preview] = (badgePreview, revertPreview),
            [WorkshopFields.Tags] = (badgeTags, revertTags),
            [WorkshopFields.Visibility] = (badgeVisibility, revertVisibility)
        };
        fieldLabels = new()
        {
            [WorkshopFields.Content] = contentLabel,
            [WorkshopFields.Title] = titleLabel,
            [WorkshopFields.Description] = descriptionLabel,
            [WorkshopFields.Preview] = previewLabel,
            [WorkshopFields.Tags] = tagsLabel,
            [WorkshopFields.Visibility] = visibilityLabel
        };
        foreach (var (field, (badge, revert)) in fieldBadges)
        {
            badge.Tag = field;
            revert.Tag = field;
        }
        foreach (var (box, field) in new[] { (folder, useContent), (titleInput, useTitle), (description, useDescription),
                     (preview, usePreview), (tags, useTags) })
            box.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty) return;
                DetachModifiedForm();
                if (!binding && box == preview) RefreshCover();
                if (!binding && EditingWork)
                {
                    field.IsChecked = true;
                    UpdateFieldBadges();
                }
                if (!EditingWork && (box == preview || box == tags || box == description))
                    field.IsChecked = !string.IsNullOrEmpty(box.Text);
            };
        note.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) DetachModifiedForm(); };
        visibility.SelectionChanged += (_, _) =>
        {
            DetachModifiedForm();
            if (!binding && EditingWork)
            {
                useVisibility.IsChecked = true;
                UpdateFieldBadges();
            }
        };
        works.SelectionChanged += (_, _) => UpdateActions();
        works.DoubleTapped += async (_, e) =>
        {
            if (e.Source is Control cell && (cell is DataGridRow || cell.FindAncestorOfType<DataGridRow>() is not null))
                await OpenWorkAsync(link: false);
        };
        works.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || works.SelectedItem is null) return;
            e.Handled = true;
            await OpenWorkAsync(link: false);
        };
        drafts.SelectionChanged += DraftSelectionChanged;
        recoveries.SelectionChanged += (_, _) => UpdateActions();
        modeTabs.SelectionChanged += (_, _) => ChangeMode();
        heartbeat.Tick += (_, _) => CheckSession();
        ApplyLanguage();
        Bind(form);
    }

    internal void ApplyLanguage()
    {
        binding = true;
        int selected = visibility.SelectedIndex;
        visibility.ItemsSource = new[] { T("Public"), T("Friends"), T("Private"), T("Unlisted") };
        visibility.SelectedIndex = selected < 0 ? form.Visibility : selected;
        binding = false;
        pageTitle.Text = T("PageTitle");
        createTab.Content = T("CreateTab");
        manageTab.Content = T("ManageTab");
        backToList.Content = T("BackToList");
        draftTab.Content = T("DraftTab");
        saveAsDraft.Content = T("SaveAsDraft");
        applyDraft.Content = T("ApplyDraft");
        draftPaneHint.Text = T("ApplyDraftHint");
        emptyDrafts.Text = T("NoDrafts");
        emptyDraftEditorText.Text = T("EmptyDraftEditor");
        recoveryLabel.Text = T("PendingPublications");
        recoveryGuide.Text = T("RecoverySteps");
        resumePublication.Content = T("ResumePublication");
        dismissRecovery.Content = T("NoItemCreated");
        works.Columns[0].Header = T("Work");
        works.Columns[1].Header = T("Visibility");
        works.Columns[2].Header = T("ItemStatus");
        works.Columns[3].Header = T("SteamUpdated");
        newDraft.Content = T("New");
        deleteDraft.Content = T("DeleteDraft");
        draftNameLabel.Text = T("LocalName");
        draftName.PlaceholderText = T("LocalNameHint");
        editWork.Content = T("Edit");
        linkWork.Content = T("Link");
        chooseFolder.Content = choosePreview.Content = T("Browse");
        save.Content = T("Save");
        noteLabel.Text = T("Note");
        tags.PlaceholderText = T("TagHint");
        LocalizeCover();
        foreach (var (field, check) in checks)
        {
            string label = T(field.ToString());
            check.Content = label;
            fieldLabels[field].Text = label;
        }
        foreach (var (_, (badge, revert)) in fieldBadges)
        {
            ToolTip.SetTip(badge, T("ClickToToggleUpdate"));
            revert.Content = T("RevertField");
        }
        foreach (var (control, key) in new (Control, string)[] { (works, "Works"), (drafts, "Drafts"),
            (recoveries, "PendingPublications"), (draftName, "LocalName"), (titleInput, "Title"), (description, "Description"), (preview, "Preview"), (folder, "Content"),
            (tags, "Tags"), (visibility, "Visibility"), (note, "Note") })
            AutomationProperties.SetName(control, T(key));
        RenderWorks();
        UpdateActions();
    }

    private void UpdateFieldBadges()
    {
        var accentBg = UiThemeBrushes.Resolve("AccentSurfaceBrush", "#2E0078D4");
        var accentBorder = UiThemeBrushes.Resolve("AccentBorderBrush", "#80198CE6");
        var accentFg = UiThemeBrushes.Resolve("SemanticInfoBrush", "#4CA6FF");
        var subtleBg = UiThemeBrushes.Resolve("SurfaceSubtleBrush", "#A6181D25");
        var subtleBorder = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF");
        var mutedFg = UiThemeBrushes.Resolve("TextMutedBrush", "#8894A6");

        foreach (var (field, (badge, revert)) in fieldBadges)
        {
            bool included = checks[field].IsChecked == true;
            badge.IsVisible = EditingWork;
            revert.IsVisible = EditingWork && included;
            if (!EditingWork) continue;
            badge.Content = T(included ? "WillUpdate" : "Unchanged");
            badge.Background = included ? accentBg : subtleBg;
            badge.BorderBrush = included ? accentBorder : subtleBorder;
            badge.BorderThickness = new Thickness(1);
            badge.Foreground = included ? accentFg : mutedFg;
            badge.FontWeight = included ? FontWeight.SemiBold : FontWeight.Normal;
            badge.Opacity = included ? 1.0 : 0.7;
        }
    }

    private void FieldBadge_Click(object? sender, RoutedEventArgs e)
    {
        if (!EditingWork || sender is not Button { Tag: WorkshopFields field }) return;
        checks[field].IsChecked = checks[field].IsChecked != true;
        UpdateFieldBadges();
    }

    private void RevertField_Click(object? sender, RoutedEventArgs e)
    {
        if (!EditingWork || sender is not Button { Tag: WorkshopFields field }) return;
        onlineBaselines.TryGetValue(form.Item, out var baseline);
        binding = true;
        try
        {
            switch (field)
            {
                case WorkshopFields.Content: folder.Text = ""; break;
                case WorkshopFields.Title: titleInput.Text = baseline?.Title ?? form.Title; break;
                case WorkshopFields.Description: description.Text = baseline?.Description ?? form.Description; break;
                case WorkshopFields.Preview: preview.Text = ""; RefreshCover(); break;
                case WorkshopFields.Tags: tags.Text = baseline?.Tags ?? form.Tags; break;
                case WorkshopFields.Visibility: visibility.SelectedIndex = baseline?.Visibility ?? form.Visibility; break;
            }
            checks[field].IsChecked = false;
        }
        finally { binding = false; }
        UpdateFieldBadges();
    }

    private void UpdateActions()
    {
        bool templates = tab == AuthorTab.Drafts;
        bool listing = tab == AuthorTab.Manage && !EditingWork;
        bool busy = operation is not null;
        bool connected = session is not null;

        accountStatusDot.IsVisible = connected;
        accountStatusGlyph.IsVisible = !connected;
        accountCard.Background = connected
            ? UiThemeBrushes.Resolve("SurfaceCardBrush", "#D61C212A")
            : UiThemeBrushes.Resolve("SemanticWarningSurfaceBrush", "#26F59E0B");
        accountCard.BorderBrush = connected
            ? UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF")
            : UiThemeBrushes.Resolve("SemanticWarningBorderBrush", "#66FBBF24");
        account.Text = connected ? string.Format(T("Account"), AccountLabel(session!)) : T("DisconnectedHint");
        account.FontWeight = connected ? FontWeight.SemiBold : FontWeight.Normal;
        refresh.Content = T(connected ? "RefreshSteam" : "ConnectSteam");
        refresh.Classes.Set("primary", !connected);
        refresh.Classes.Set("secondary", connected);

        target.Text = publishedTitles.TryGetValue(form.Item, out var title) && !string.IsNullOrWhiteSpace(title)
            ? title : T("TitleUnavailable");
        lastUpload.IsVisible = EditingWork && form.LastUploaded.HasValue;
        lastUpload.Text = form.LastUploaded is { } date ? string.Format(T("LastUpload"), date.ToLocalTime().ToString("g")) : null;

        string hintText = templates ? "" : form.Creating ? T("Recover") : form.Submitting ? T("UnknownUpdate") :
            form.Agreement ? T("Agreement") : "";
        fieldHintBar.Message = hintText;
        fieldHintBar.IsVisible = hintText.Length > 0;

        UpdateFieldBadges();

        library.IsVisible = listing;
        formWorkspace.IsVisible = !listing;
        formFields.IsVisible = !templates || templateForm is not null;
        emptyDraftEditor.IsVisible = templates && templateForm is null;
        draftActions.IsVisible = templates;
        applyDraft.IsVisible = !templates && !listing;
        applyDraft.IsEnabled = !templates && !listing && !form.Creating && drafts.SelectedItem is WorkshopDraft;
        ToolTip.SetTip(applyDraft, applyDraft.IsEnabled ? null : T("SelectDraftFirst"));
        draftPaneHint.IsVisible = !templates;
        draftNameSection.IsVisible = draftNameLabel.IsVisible = draftName.IsVisible = templates;
        save.IsVisible = templates && templateForm is not null;
        saveAsDraft.IsVisible = !templates && !listing;
        target.IsVisible = backToList.IsVisible = EditingWork;
        itemPage.IsVisible = EditingWork;
        modeTabs.IsEnabled = library.IsEnabled = formWorkspace.IsEnabled = refresh.IsEnabled = !busy;
        draftPaneTitle.Text = T(templates ? "Drafts" : "LoadDraft");
        drafts.IsEnabled = templates || !form.Creating;
        emptyDrafts.IsVisible = drafts.ItemCount == 0;
        deleteDraft.IsEnabled = drafts.SelectedItem is WorkshopDraft;
        editWork.IsEnabled = connected && works.SelectedItem is WorkshopItemRow;

        bool hasRecovery = connected && recoveries.ItemCount > 0;
        recoveryCard.IsVisible = hasRecovery;
        bool isCreatingRecovery = recoveries.SelectedItem is WorkshopDraft { Creating: true };
        recoveryGuide.IsVisible = isCreatingRecovery;
        linkWork.IsVisible = dismissRecovery.IsVisible = isCreatingRecovery;
        linkWork.IsEnabled = editWork.IsEnabled;
        resumePublication.IsVisible = recoveries.SelectedItem is WorkshopDraft { Item: > 0, Creating: false };

        emptyWorks.IsVisible = publishedItems is not { Count: > 0 };
        emptyWorks.Text = T(publishedItems is not null ? "NoWorks" : busy ? "Connecting" : "RefreshToList");
        publish.Content = T(EditingWork ? "Update" : "Create");
        publish.IsVisible = !templates;
        publish.IsEnabled = !templates && !listing && connected && !form.Creating &&
            (form.Owner == 0 || session!.Owner == form.Owner);
        itemPage.Content = T(form.Agreement ? "OpenAgreement" : "ItemPage");
    }

    private void Bind(WorkshopDraft value)
    {
        if (value.Key != form.Key || value.Item != form.Item) formView.Offset = default;
        form = value;
        binding = true;
        draftName.Text = value.LocalName ?? "";
        titleInput.Text = value.Title;
        description.Text = value.Description;
        folder.Text = value.Content;
        preview.Text = value.Preview;
        tags.Text = value.Tags;
        visibility.SelectedIndex = value.Visibility;
        note.Text = value.Note;
        foreach (var (field, check) in checks) check.IsChecked = value.Changes.HasFlag(field);
        binding = false;
        RefreshCover();
        SyncDraftSelection();
        UpdateActions();
    }

    private WorkshopDraft Snapshot()
    {
        var fields = WorkshopFields.None;
        foreach (var (field, check) in checks)
            if (check.IsChecked == true) fields |= field;
        return form with
        {
            LocalName = tab == AuthorTab.Drafts && !string.IsNullOrWhiteSpace(draftName.Text) ? draftName.Text.Trim() : null,
            Title = titleInput.Text ?? "",
            Description = description.Text ?? "",
            Content = folder.Text?.Trim() ?? "",
            Preview = preview.Text?.Trim() ?? "",
            Tags = tags.Text ?? "",
            Visibility = visibility.SelectedIndex,
            Note = note.Text ?? "",
            Fields = tab == AuthorTab.Drafts ? form.Fields : fields
        };
    }

    private void ReloadLibrary(bool includePublications = false)
    {
        var local = ReloadTemplates();
        if (tab == AuthorTab.Drafts && !includePublications) return;
        publications = journal.List(Game).Where(VisibleToAuthor).ToList();
        var keys = publications.Select(d => d.Key).ToHashSet();
        // Older builds kept both user drafts and in-flight publications in workshop-drafts.
        foreach (var record in local.Where(d => d.NeedsRecovery && !keys.Contains(d.Key)))
            publications.Add(journal.ImportLegacyRecovery(record));
        var pending = publications.Where(d => d.Owner == session?.Owner &&
            (d.NeedsRecovery || (d.Item != 0 && d.Fields != WorkshopFields.None))).ToList();
        var selected = (recoveries.SelectedItem as WorkshopDraft)?.Key;
        recoveries.ItemsSource = pending;
        recoveries.SelectedItem = pending.Find(d => d.Key == selected) ?? pending.FirstOrDefault();
        RenderWorks();
    }

    private bool VisibleToAuthor(WorkshopDraft value) => lastOwner == 0 || value.Owner == 0 || value.Owner == lastOwner;

    private static string AccountLabel(IWorkshopAuthorSession author) =>
        string.IsNullOrWhiteSpace(author.PersonaName) ? author.Owner.ToString() : author.PersonaName;

    private void SetPublishedItems(List<WorkshopItem> items)
    {
        publishedItems = items;
        foreach (var item in items)
        {
            publishedTitles[item.Id] = item.Title;
            onlineBaselines[item.Id] = item;
        }
    }

    private void RenderWorks(ulong? select = null)
    {
        select ??= (works.SelectedItem as WorkshopItemRow)?.Item.Id;
        var byItem = updates.Values.Concat(publications).DistinctBy(d => d.Key).ToLookup(d => (d.Owner, d.Item));
        var rows = publishedItems?.OrderByDescending(item => item.Updated).ThenBy(item => item.Id)
            .Select(item => WorkshopItemRow.From(item, byItem[(item.Owner, item.Id)])).ToArray();
        works.ItemsSource = rows;
        works.SelectedItem = rows?.FirstOrDefault(row => row.Item.Id == select);
        UpdateActions();
    }

    private void CaptureForm()
    {
        switch (tab)
        {
            case AuthorTab.Create: createForm = Snapshot(); break;
            case AuthorTab.Manage when updateForm is not null: updates[form.Item] = updateForm = Snapshot(); break;
            case AuthorTab.Drafts when templateForm is not null: templateForm = Snapshot(); break;
        }
    }

    private void ShowTab(AuthorTab next)
    {
        tab = next;
        binding = true;
        modeTabs.SelectedIndex = (int)tab;
        binding = false;
        Bind((tab switch { AuthorTab.Create => createForm, AuthorTab.Manage => updateForm, _ => templateForm })
            ?? new WorkshopDraft { Game = Game });
    }

    private void ChangeMode()
    {
        if (binding || modeTabs.SelectedIndex < 0 || (int)tab == modeTabs.SelectedIndex) return;
        SetError(null);
        CaptureForm();
        var next = (AuthorTab)modeTabs.SelectedIndex;
        ShowTab(next);
        try { ReloadLibrary(); }
        catch (Exception ex) { Report(ex); }
    }

    private void BackToList_Click(object? sender, RoutedEventArgs e)
    {
        CaptureForm();
        ShowList(form.Item);
    }

    private void ShowList(ulong id)
    {
        updateForm = null;
        ShowTab(AuthorTab.Manage);
        RenderWorks(id);
        if (works.SelectedItem is { } row) works.ScrollIntoView(row, null);
        works.Focus();
    }

    private void SetError(string? message)
    {
        operationErrorBar.Message = message;
        operationErrorBar.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void Report(Exception ex)
    {
        AppDiagnostics.Log("Workshop publishing: " + ex.GetType().Name + ": " + ex.Message);
        SetError(ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException ? T("Interface") : ex.Message);
    }

    internal void Enter()
    {
        active = true;
        GameChanged();
        RefreshCover();
        try { ReloadLibrary(); }
        catch (Exception ex) { Report(ex); }
        heartbeat.Start();
        if (!main.SuppressSubscriptionActivation && operation is null) _ = RunAsync(RefreshAsync);
    }

    internal void Leave()
    {
        active = false;
        ClearCover();
        heartbeat.Stop();
        if (operation is null)
        {
            CaptureForm();
            Disconnect();
        }
    }

    internal void GameChanged()
    {
        if (string.Equals(createForm.Game, Game, StringComparison.OrdinalIgnoreCase)) return;
        if (operation is not null) { operation.Cancel(); return; }
        Disconnect();
        lastOwner = 0;
        ResetForms();
        try { ReloadLibrary(); }
        catch (Exception ex) { Report(ex); }
    }

    private void ResetForms(bool keepUnownedTemplate = false)
    {
        createForm = new() { Game = Game };
        updates.Clear();
        updateForm = null;
        loadedDrafts.Clear();
        publishedTitles.Clear();
        onlineBaselines.Clear();
        if (!keepUnownedTemplate || templateForm?.Owner != 0) templateForm = savedTemplate = null;
        ShowTab(tab);
    }

    internal void Shutdown()
    {
        closed = true;
        Leave();
        operation?.Cancel();
    }

    private void Disconnect()
    {
        session?.Dispose();
        session = null;
        publishedItems = null;
        RenderWorks();
    }

    private void CheckSession()
    {
        if (operation is not null || session is null) return;
        try { session.CheckOwner(); }
        catch (Exception ex)
        {
            Disconnect();
            try { CaptureForm(); ResetForms(keepUnownedTemplate: true); ReloadLibrary(); }
            catch (Exception saveError) { Report(saveError); return; }
            if (tab != AuthorTab.Drafts) Report(ex);
            else AppDiagnostics.Log("Steam author session disconnected.", ex);
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (closed || operation is not null) return;
        SetError(null);
        using var source = new CancellationTokenSource();
        operation = source;
        UpdateActions();
        try { await action(source.Token); }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex) { Report(ex); }
        finally
        {
            operation = null;
            uploadProgress.IsVisible = false;
            if (!active || closed || source.IsCancellationRequested) Disconnect();
            if (!closed) { GameChanged(); CheckSession(); UpdateActions(); }
        }
    }

    private async Task RefreshAsync(CancellationToken token)
    {
        CaptureForm();
        ulong? selected = (works.SelectedItem as WorkshopItemRow)?.Item.Id;
        Disconnect();
        string game = Game;
        var connected = await Task.Run(() => SteamWorkshopSession.Open(game), token);
        session = connected;
        token.ThrowIfCancellationRequested();
        if (lastOwner != 0 && lastOwner != connected.Owner) ResetForms(keepUnownedTemplate: true);
        lastOwner = connected.Owner;
        if (templateForm is not null && !VisibleToAuthor(templateForm)) templateForm = savedTemplate = null;
        ReloadLibrary(includePublications: true);
        if (createForm == new WorkshopDraft { Game = Game, Key = createForm.Key } &&
            publications.FirstOrDefault(d => d.Creating && d.Owner == connected.Owner) is { } pending) createForm = pending;
        ShowTab(tab);
        var items = await Task.Run(() => connected.Published(token), token);
        token.ThrowIfCancellationRequested();
        SetPublishedItems(items);
        RenderWorks(selected);
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);
    private async void EditWork_Click(object? sender, RoutedEventArgs e) => await OpenWorkAsync(link: false);
    private async void LinkWork_Click(object? sender, RoutedEventArgs e) => await OpenWorkAsync(link: true);

    private void ResumePublication_Click(object? sender, RoutedEventArgs e)
    {
        if (tab != AuthorTab.Manage || recoveries.SelectedItem is not WorkshopDraft { Item: > 0 } record ||
            session is not { } connected || record.Owner != connected.Owner) return;
        try { connected.CheckOwner(); ShowPublication(record); }
        catch (Exception ex) { Report(ex); }
    }

    private async Task OpenWorkAsync(bool link)
    {
        if (tab != AuthorTab.Manage || works.SelectedItem is not WorkshopItemRow row || session is not { } connected) return;
        var pending = recoveries.SelectedItem as WorkshopDraft;
        await RunAsync(async token =>
        {
            var item = await Task.Run(() => connected.VerifyItem(row.Item.Id, token), token);
            token.ThrowIfCancellationRequested();
            onlineBaselines[item.Id] = item;
            if (link)
            {
                if (pending is not { Creating: true } || pending.Owner != connected.Owner) throw WorkshopReview.Error("WP_WrongItem");
                if (await MessageBox.ConfirmAsync(main, string.Format(T("ConfirmLink"), pending.DisplayName, item.Title, item.Id), T("Link"))
                    != MessageBoxResult.Yes) return;
                token.ThrowIfCancellationRequested();
                connected.CheckOwner();
                updateForm = journal.Save(pending with { Creating = false, Item = item.Id });
                if (createForm.Key == pending.Key) createForm = new() { Game = Game };
            }
            else
            {
                var previous = publications.Where(d => d.Item == item.Id && d.Owner == item.Owner)
                    .OrderByDescending(d => d.Submitting || d.Agreement).ThenByDescending(d => d.LastUploaded).FirstOrDefault();
                if (updates.TryGetValue(item.Id, out var unsaved) && unsaved.Owner == item.Owner) updateForm = unsaved;
                else if (previous is not null && (previous.Submitting || previous.Agreement || previous.Fields != WorkshopFields.None))
                    updateForm = previous;
                else updateForm = (previous ?? new WorkshopDraft { Game = Game, Owner = item.Owner, Item = item.Id }) with
                {
                    Title = item.Title, Description = item.Description, Tags = item.Tags, Visibility = item.Visibility,
                    Content = "", Preview = "", Note = "", Fields = WorkshopFields.None
                };
            }
            updates[item.Id] = updateForm;
            publishedTitles[item.Id] = item.Title;
            Bind(updateForm);
            ReloadLibrary();
        });
    }

    private async void DismissRecovery_Click(object? sender, RoutedEventArgs e)
    {
        if (recoveries.SelectedItem is not WorkshopDraft { Creating: true } pending ||
            session is not { } connected || pending.Owner != connected.Owner) return;
        await RunAsync(async token =>
        {
            if (await MessageBox.ConfirmAsync(main, string.Format(T("ConfirmNoItem"), pending.Title), T("NoItemCreated"))
                != MessageBoxResult.Yes) return;
            token.ThrowIfCancellationRequested();
            connected.CheckOwner();
            journal.Save(pending with { Creating = false, Fields = WorkshopFields.None });
            if (createForm.Key == pending.Key) createForm = new() { Game = Game };
            ReloadLibrary();
        });
    }

    private async void ChooseFolder_Click(object? sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        var chosen = await main.StorageProvider.OpenFolderPickerAsync(new() { Title = T("Content") });
        token.ThrowIfCancellationRequested();
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        folder.Text = path;
        useContent.IsChecked = true;
        UpdateFieldBadges();
        if (EditingWork) return;
        var metadata = WorkshopReview.ReadMetadata(path);
        if (string.IsNullOrWhiteSpace(titleInput.Text)) titleInput.Text = metadata.Name;
        if (string.IsNullOrWhiteSpace(description.Text)) description.Text = metadata.Description;
    });

    private async void ChoosePreview_Click(object? sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        var chosen = await main.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = T("Preview"),
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });
        token.ThrowIfCancellationRequested();
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        if (preview.Text == path) RefreshCover();
        else preview.Text = path;
        usePreview.IsChecked = true;
        UpdateFieldBadges();
    });

    private async Task<bool> ConfirmPublishAsync(IWorkshopAuthorSession connected, WorkshopDraft request, WorkshopReview review)
    {
        var includedFields = checks.Keys.Where(f => request.Changes.HasFlag(f)).ToArray();
        var body = new StackPanel { Spacing = 12 };

        var primaryBrush = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");
        var secondaryBrush = UiThemeBrushes.Resolve("TextSecondaryBrush", "#B6C1D0");
        var cardBg = UiThemeBrushes.Resolve("SurfaceSubtleBrush", "#A6181D25");
        var borderBrush = UiThemeBrushes.Resolve("SurfaceBorderBrush", "#29FFFFFF");

        static Grid InfoRow(string label, string value, IBrush labelBrush, IBrush valueBrush)
        {
            var row = new Grid { ColumnDefinitions = new("110,*"), ColumnSpacing = 10 };
            row.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = labelBrush, VerticalAlignment = VerticalAlignment.Top });
            var val = new TextBlock { Text = value, FontSize = 13, Foreground = valueBrush, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Medium };
            Grid.SetColumn(val, 1);
            row.Children.Add(val);
            return row;
        }

        // Card 1: Account & Target summary
        var targetStack = new StackPanel { Spacing = 6 };
        targetStack.Children.Add(InfoRow(T("ConfirmAccount"), AccountLabel(connected), secondaryBrush, primaryBrush));
        targetStack.Children.Add(InfoRow(T("ConfirmTarget"),
            request.Item == 0 ? T("NewTarget") : $"#{request.Item}", secondaryBrush, primaryBrush));
        if (!string.IsNullOrWhiteSpace(request.Title))
            targetStack.Children.Add(InfoRow(T("Title"), request.Title, secondaryBrush, primaryBrush));
        if (request.Changes.HasFlag(WorkshopFields.Visibility) && visibility.SelectedItem is string visText)
            targetStack.Children.Add(InfoRow(T("Visibility"), visText, secondaryBrush, primaryBrush));
        body.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10),
            Child = targetStack
        });

        // Card 2: Fields to submit as Sharp Accent Badges
        var fieldsWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var accentBg = UiThemeBrushes.Resolve("AccentSurfaceBrush", "#2E0078D4");
        var accentBorder = UiThemeBrushes.Resolve("AccentBorderBrush", "#80198CE6");
        var accentFg = UiThemeBrushes.Resolve("SemanticInfoBrush", "#4CA6FF");
        foreach (var field in includedFields)
        {
            fieldsWrap.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(0),
                Background = accentBg,
                BorderBrush = accentBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3),
                Child = new TextBlock { Text = T(field.ToString()), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = accentFg }
            });
        }
        body.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = T("ConfirmFields"), FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = secondaryBrush },
                fieldsWrap
            }
        });

        // Card 3: Content package / preview stats
        if (request.Changes.HasFlag(WorkshopFields.Content) || request.Changes.HasFlag(WorkshopFields.Preview))
        {
            var stats = new StackPanel { Spacing = 6 };
            if (request.Changes.HasFlag(WorkshopFields.Content))
            {
                stats.Children.Add(InfoRow(T("ConfirmContent"),
                    string.Format(T("Size"), request.Content, review.Files, review.Bytes), secondaryBrush, primaryBrush));
            }
            if (request.Changes.HasFlag(WorkshopFields.Preview))
            {
                stats.Children.Add(InfoRow(T("Preview"), request.Preview, secondaryBrush, primaryBrush));
            }
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(0),
                Background = cardBg,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10),
                Child = stats
            });
        }

        // Card 4: Restricted files danger warning (EXE/DLL/BAT)
        if (review.Restricted.Length > 0)
        {
            var dangerBg = UiThemeBrushes.Resolve("SemanticDangerSurfaceBrush", "#26EF4444");
            var dangerBorder = UiThemeBrushes.Resolve("SemanticDangerBorderBrush", "#66F87171");
            var dangerFg = UiThemeBrushes.Resolve("SemanticDangerBrush", "#F87171");
            var fileList = new StackPanel { Spacing = 2 };
            foreach (string restricted in review.Restricted)
            {
                fileList.Children.Add(new TextBlock
                {
                    Text = "• " + restricted,
                    FontSize = 12,
                    FontFamily = new FontFamily("Consolas,monospace"),
                    Foreground = dangerFg,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(0),
                Background = dangerBg,
                BorderBrush = dangerBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = T("ConfirmRestrictedTitle"), FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = dangerFg },
                        new TextBlock { Text = T("Restricted"), FontSize = 12.5, Foreground = primaryBrush, TextWrapping = TextWrapping.Wrap },
                        new ScrollViewer { Content = fileList, MaxHeight = 140 }
                    }
                }
            });
        }

        bool confirmed = false;
        var cancelButton = new Button { Content = T("Cancel"), IsCancel = true };
        cancelButton.Classes.Add("secondary");
        var confirmButton = new Button { Content = T("ConfirmPublish"), IsDefault = true };
        confirmButton.Classes.Add("primary");

        var dialog = AppDialog.Create(
            T(request.Item == 0 ? "Create" : "Update"),
            body,
            [cancelButton, confirmButton],
            severity: review.Restricted.Length > 0 ? UiSeverity.Warning : UiSeverity.Info,
            width: 560,
            maxHeight: 660);

        cancelButton.Click += (_, _) => dialog.Close();
        confirmButton.Click += (_, _) => { confirmed = true; dialog.Close(); };

        await dialog.ShowDialog(main);
        return confirmed;
    }

    private async void Publish_Click(object? sender, RoutedEventArgs e)
    {
        if (tab == AuthorTab.Drafts || (tab == AuthorTab.Manage && !EditingWork) || session is not { } connected) return;
        await RunAsync(async token =>
        {
            CaptureForm();
            var request = EditingWork ? updateForm! : createForm;
            var review = await Task.Run(() => WorkshopReview.Inspect(request, token), token);
            token.ThrowIfCancellationRequested();
            if (!await ConfirmPublishAsync(connected, request, review)) return;
            token.ThrowIfCancellationRequested();
            connected.CheckOwner();
            uploadProgress.IsVisible = uploadProgress.IsIndeterminate = true;
            IProgress<(ulong Done, ulong Total)> progress = new Progress<(ulong Done, ulong Total)>(p =>
            {
                if (token.IsCancellationRequested || operation?.Token != token || !uploadProgress.IsVisible) return;
                uploadProgress.IsIndeterminate = p.Total == 0;
                uploadProgress.Value = p.Total == 0 ? 0 : 100d * p.Done / p.Total;
            });
            WorkshopDraft saved;
            try
            {
                saved = await Task.Run(() => new WorkshopPublisher(journal).Publish(connected, request, token,
                    (_, done, total) => progress.Report((done, total))), token);
            }
            catch
            {
                if (!closed && !token.IsCancellationRequested)
                {
                    ReloadLibrary();
                    if (publications.Find(d => d.Key == request.Key) is { } record) ShowPublication(record);
                }
                throw;
            }
            token.ThrowIfCancellationRequested();
            if (saved.LastUploaded is not null && saved.Fields == WorkshopFields.None && request.Changes.HasFlag(WorkshopFields.Title))
                publishedTitles[saved.Item] = request.Title;
            ShowPublication(saved);
            uploadProgress.IsVisible = false;
            ReloadLibrary();
            try
            {
                var items = await Task.Run(() => connected.Published(token), token);
                token.ThrowIfCancellationRequested();
                SetPublishedItems(items);
                if (!saved.Agreement && items.Any(item => item.Id == saved.Item))
                {
                    updates.Remove(saved.Item);
                    loadedDrafts.Remove(saved.Key);
                    ShowList(saved.Item);
                }
                else RenderWorks(saved.Item);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            { AppDiagnostics.Log("Unable to refresh Workshop items after upload.", ex); SetError(T("PublishedRefreshFailed")); }
        });
    }

    private void ShowPublication(WorkshopDraft record)
    {
        if (record.Item == 0) { createForm = record; ShowTab(AuthorTab.Create); return; }
        if (createForm.Key == record.Key) createForm = new() { Game = Game };
        updates[record.Item] = updateForm = record;
        ShowTab(AuthorTab.Manage);
    }

    private void ItemPage_Click(object? sender, RoutedEventArgs e)
    {
        if (form.Item == 0) return;
        try { using var process = Process.Start(new ProcessStartInfo("steam://url/CommunityFilePage/" + form.Item) { UseShellExecute = true }); }
        catch (Exception ex) { Report(ex); }
    }
}
