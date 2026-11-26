using Avalonia.Controls;
using Avalonia.Interactivity;
using GOHShaderModdingSupportLauncher.WorkshopPublishing;

namespace GOHShaderModdingSupportLauncher;

public partial class WorkshopPublishingPage
{
    private WorkshopDraft? templateForm, savedTemplate;
    private readonly Dictionary<Guid, (Guid Key, long Revision)> loadedDrafts = new();
    private bool syncingDrafts;

    private List<WorkshopDraft> ReloadTemplates()
    {
        var local = store.List(Game).Where(VisibleToAuthor).ToList();
        SyncDraftSelection(local);
        UpdateActions();
        return local;
    }

    private void SyncDraftSelection(List<WorkshopDraft>? items = null)
    {
        syncingDrafts = true;
        try
        {
            if (items is not null) drafts.ItemsSource = items;
            var selection = tab == AuthorTab.Drafts
                ? (Key: savedTemplate?.Key, Revision: savedTemplate?.Revision)
                : loadedDrafts.GetValueOrDefault(form.Key);
            drafts.SelectedItem = drafts.Items.OfType<WorkshopDraft>()
                .FirstOrDefault(d => d.Key == selection.Key && d.Revision == selection.Revision);
        }
        finally { syncingDrafts = false; }
    }

    private void DetachModifiedForm()
    {
        if (!binding && tab != AuthorTab.Drafts && loadedDrafts.Remove(form.Key)) SyncDraftSelection();
    }

    private async void DraftSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (syncingDrafts || binding || operation is not null || closed) return;
        if (drafts.SelectedItem is not WorkshopDraft selected) { SyncDraftSelection(); return; }
        if ((tab == AuthorTab.Manage && !EditingWork) || (tab != AuthorTab.Drafts && form.Creating)) return;
        await RunAsync(async token =>
        {
            if (tab == AuthorTab.Drafts && !await CanReplaceTemplateAsync(token)) return;
            var source = store.List(Game).Find(d => d.Key == selected.Key && VisibleToAuthor(d));
            if (source is null) { ReloadTemplates(); throw WorkshopReview.Error("WP_MissingDraft"); }
            if (tab == AuthorTab.Drafts) EditTemplate(source);
            else
            {
                loadedDrafts[form.Key] = (source.Key, source.Revision);
                Bind(Snapshot().WithContentFrom(source));
                CaptureForm();
            }
        });
        if (!closed) SyncDraftSelection();
    }

    private void SaveAsDraft_Click(object? sender, RoutedEventArgs e)
    {
        if (operation is not null || (tab != AuthorTab.Create && !EditingWork)) return;
        try
        {
            var copy = new WorkshopDraft { Game = Game }.WithContentFrom(Snapshot());
            var names = drafts.Items.OfType<WorkshopDraft>().Select(d => d.DisplayName).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            string name = copy.DisplayName;
            for (int suffix = 2; names.Contains(copy.DisplayName); suffix++)
                copy = copy with { LocalName = $"{name} ({suffix})" };
            var saved = store.Save(copy);
            loadedDrafts[form.Key] = (saved.Key, saved.Revision);
            ReloadTemplates();
            if (drafts.SelectedItem is { } row) drafts.ScrollIntoView(row);
            SetError(null);
        }
        catch (Exception ex) { Report(ex); }
    }

    private async Task<bool> CanReplaceTemplateAsync(CancellationToken token)
    {
        CaptureForm();
        if (templateForm == savedTemplate) return true;
        var answer = await MessageBox.ConfirmAsync(main, T("DiscardTemplate"), T("DraftTab"));
        token.ThrowIfCancellationRequested();
        return answer == MessageBoxResult.Yes;
    }

    private void EditTemplate(WorkshopDraft value)
    {
        templateForm = savedTemplate = value;
        Bind(value);
        ReloadTemplates();
        if (drafts.SelectedItem is { } row) drafts.ScrollIntoView(row);
    }

    private async void NewDraft_Click(object? sender, RoutedEventArgs e)
    {
        if (tab != AuthorTab.Drafts) return;
        await RunAsync(async token =>
        {
            if (!await CanReplaceTemplateAsync(token)) return;
            EditTemplate(store.Save(new WorkshopDraft { Game = Game }));
        });
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (tab != AuthorTab.Drafts || templateForm is null || operation is not null) return;
        try
        {
            if (savedTemplate is { NeedsRecovery: true } legacy) journal.ImportLegacyRecovery(legacy);
            EditTemplate(store.Save(Snapshot()));
            SetError(null);
        }
        catch (WorkshopDraftConflict ex)
        {
            try { ReloadTemplates(); }
            catch (Exception reloadError) { Report(reloadError); return; }
            Report(ex);
        }
        catch (Exception ex) { Report(ex); }
    }

    private async void DeleteDraft_Click(object? sender, RoutedEventArgs e)
    {
        if (tab != AuthorTab.Drafts || drafts.SelectedItem is not WorkshopDraft selected) return;
        await RunAsync(async token =>
        {
            CaptureForm();
            string message = string.Format(T("DeleteConfirm"), selected);
            if (templateForm?.Key == selected.Key && templateForm != savedTemplate) message += "\n" + T("DeleteUnsaved");
            if (await MessageBox.ConfirmAsync(main, message, T("DeleteDraft")) != MessageBoxResult.Yes) return;
            token.ThrowIfCancellationRequested();
            if (selected.NeedsRecovery) journal.ImportLegacyRecovery(selected);
            try { store.Delete(selected); }
            finally { ReloadTemplates(); }
            if (templateForm?.Key == selected.Key)
            {
                templateForm = savedTemplate = null;
                ShowTab(AuthorTab.Drafts);
            }
        });
    }
}
