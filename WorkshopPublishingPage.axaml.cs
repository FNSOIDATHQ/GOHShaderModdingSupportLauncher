using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        checks = new() { [WorkshopFields.Content] = useContent, [WorkshopFields.Title] = useTitle,
            [WorkshopFields.Description] = useDescription, [WorkshopFields.Preview] = usePreview,
            [WorkshopFields.Tags] = useTags, [WorkshopFields.Visibility] = useVisibility };
        foreach (var (box, field) in new[] { (folder, useContent), (titleInput, useTitle), (description, useDescription),
                     (preview, usePreview), (tags, useTags) })
            box.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty) return;
                DetachModifiedForm();
                if (!binding && box == preview) RefreshCover();
                if (!binding && EditingWork) field.IsChecked = true;
                if (!EditingWork && (box == preview || box == tags || box == description))
                    field.IsChecked = !string.IsNullOrEmpty(box.Text);
            };
        note.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) DetachModifiedForm(); };
        visibility.SelectionChanged += (_, _) =>
        {
            DetachModifiedForm();
            if (!binding && EditingWork) useVisibility.IsChecked = true;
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
        createTab.Content = T("CreateTab");
        manageTab.Content = T("ManageTab");
        backToList.Content = T("BackToList");
        draftTab.Content = T("DraftTab");
        saveAsDraft.Content = T("SaveAsDraft");
        emptyDrafts.Text = T("NoDrafts");
        recoveryLabel.Text = T("PendingPublications");
        resumePublication.Content = T("ResumePublication");
        dismissRecovery.Content = T("NoItemCreated");
        works.Columns[0].Header = T("Work");
        works.Columns[1].Header = T("Visibility");
        works.Columns[2].Header = T("ItemStatus");
        works.Columns[3].Header = T("SteamUpdated");
        refresh.Content = T("Connect");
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
        foreach (var (field, check) in checks) check.Content = T(field.ToString());
        foreach (var (control, key) in new (Control, string)[] { (works, "Works"), (drafts, "Drafts"),
            (recoveries, "PendingPublications"), (draftName, "LocalName"), (titleInput, "Title"), (description, "Description"), (preview, "Preview"), (folder, "Content"),
            (tags, "Tags"), (visibility, "Visibility"), (note, "Note") })
            AutomationProperties.SetName(control, T(key));
        RenderWorks();
        UpdateActions();
    }

    private void UpdateActions()
    {
        bool templates = tab == AuthorTab.Drafts;
        bool listing = tab == AuthorTab.Manage && !EditingWork;
        bool busy = operation is not null;
        account.Text = session is null ? T("Disconnected") : string.Format(T("Account"), AccountLabel(session));
        target.Text = publishedTitles.TryGetValue(form.Item, out var title) && !string.IsNullOrWhiteSpace(title)
            ? title : T("TitleUnavailable");
        lastUpload.IsVisible = EditingWork && form.LastUploaded.HasValue;
        lastUpload.Text = form.LastUploaded is { } date ? string.Format(T("LastUpload"), date.ToLocalTime().ToString("g")) : null;
        fieldHint.Text = templates ? "" : form.Creating ? T("Recover") : form.Submitting ? T("UnknownUpdate") :
            form.Agreement ? T("Agreement") : EditingWork ? T("SelectFields") : "";
        fieldHint.IsVisible = fieldHint.Text.Length > 0;
        editor.Classes.Set("editingItem", EditingWork);
        foreach (var check in checks.Values) check.IsVisible = EditingWork;
        library.IsVisible = listing;
        formWorkspace.IsVisible = !listing;
        formFields.IsVisible = !templates || templateForm is not null;
        draftActions.IsVisible = templates;
        draftNameLabel.IsVisible = draftName.IsVisible = templates;
        save.IsVisible = templates && templateForm is not null;
        saveAsDraft.IsVisible = !templates && !listing;
        target.IsVisible = backToList.IsVisible = EditingWork;
        itemPage.IsVisible = EditingWork;
        modeTabs.IsEnabled = library.IsEnabled = formWorkspace.IsEnabled = refresh.IsEnabled = !busy;
        draftPaneTitle.Text = T(templates ? "Drafts" : "LoadDraft");
        drafts.IsEnabled = templates || !form.Creating;
        emptyDrafts.IsVisible = drafts.ItemCount == 0;
        deleteDraft.IsEnabled = drafts.SelectedItem is WorkshopDraft;
        editWork.IsEnabled = session is not null && works.SelectedItem is WorkshopItemRow;
        recoveryBar.IsVisible = session is not null && recoveries.ItemCount > 0;
        linkWork.IsVisible = dismissRecovery.IsVisible = recoveries.SelectedItem is WorkshopDraft { Creating: true };
        linkWork.IsEnabled = editWork.IsEnabled;
        resumePublication.IsVisible = recoveries.SelectedItem is WorkshopDraft { Item: > 0, Creating: false };
        emptyWorks.IsVisible = publishedItems is not { Count: > 0 };
        emptyWorks.Text = T(publishedItems is not null ? "NoWorks" : busy ? "Connecting" : "RefreshToList");
        publish.Content = T(EditingWork ? "Update" : "Create");
        publish.IsVisible = !templates;
        publish.IsEnabled = !templates && !listing && session is not null && !form.Creating &&
            (form.Owner == 0 || session.Owner == form.Owner);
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
        return form with { LocalName = tab == AuthorTab.Drafts && !string.IsNullOrWhiteSpace(draftName.Text) ? draftName.Text.Trim() : null,
            Title = titleInput.Text ?? "", Description = description.Text ?? "",
            Content = folder.Text?.Trim() ?? "", Preview = preview.Text?.Trim() ?? "", Tags = tags.Text ?? "",
            Visibility = visibility.SelectedIndex, Note = note.Text ?? "", Fields = tab == AuthorTab.Drafts ? form.Fields : fields };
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
        foreach (var item in items) publishedTitles[item.Id] = item.Title;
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
        operationError.Text = message;
        operationError.IsVisible = message is not null;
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
        if (EditingWork) return;
        var metadata = WorkshopReview.ReadMetadata(path);
        if (string.IsNullOrWhiteSpace(titleInput.Text)) titleInput.Text = metadata.Name;
        if (string.IsNullOrWhiteSpace(description.Text)) description.Text = metadata.Description;
    });
    private async void ChoosePreview_Click(object? sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        var chosen = await main.StorageProvider.OpenFilePickerAsync(new() { Title = T("Preview"),
            FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        token.ThrowIfCancellationRequested();
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        if (preview.Text == path) RefreshCover();
        else preview.Text = path;
        usePreview.IsChecked = true;
    });

    private async void Publish_Click(object? sender, RoutedEventArgs e)
    {
        if (tab == AuthorTab.Drafts || (tab == AuthorTab.Manage && !EditingWork) || session is not { } connected) return;
        await RunAsync(async token =>
        {
            CaptureForm();
            var request = EditingWork ? updateForm! : createForm;
            var review = await Task.Run(() => WorkshopReview.Inspect(request, token), token);
            token.ThrowIfCancellationRequested();
            string fields = string.Join(", ", checks.Keys.Where(f => request.Changes.HasFlag(f)).Select(f => T(f.ToString())));
            string summary = string.Format(T("Review"), AccountLabel(connected), request.Item == 0 ? T("NewTarget") : request.Item,
                request.Title, fields);
            if (request.Changes.HasFlag(WorkshopFields.Content))
                summary += "\n" + string.Format(T("Size"), request.Content, review.Files, review.Bytes);
            if (request.Changes.HasFlag(WorkshopFields.Preview)) summary += "\n" + T("Preview") + " · " + request.Preview;
            if (request.Changes.HasFlag(WorkshopFields.Visibility)) summary += "\n" + T("Visibility") + " · " + visibility.SelectedItem;
            if (review.Restricted.Length > 0) summary += "\n\n" + T("Restricted") + "\n" + string.Join("\n", review.Restricted);
            if (await MessageBox.ConfirmAsync(main, summary, T(request.Item == 0 ? "Create" : "Update")) != MessageBoxResult.Yes) return;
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
