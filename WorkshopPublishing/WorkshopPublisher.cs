namespace GOHShaderModdingSupportLauncher.WorkshopPublishing;

internal sealed class SteamWorkshopRejected(int result, bool agreement = false)
    : Exception(string.Format(LocalizedStrings.Instance.Get("WP_Result"), result))
{
    internal bool Agreement { get; } = agreement;
}

internal interface IWorkshopAuthorSession : IDisposable
{
    ulong Owner { get; }
    string? PersonaName { get; }
    void CheckOwner();
    List<WorkshopItem> Published(CancellationToken token);
    WorkshopItem VerifyItem(ulong id, CancellationToken token);
    (ulong Id, bool Agreement) Create(CancellationToken token);
    bool Upload(WorkshopDraft draft, CancellationToken token, Action<int, ulong, ulong> progress);
}

internal sealed class WorkshopPublisher(WorkshopDraftStore journal)
{
    public WorkshopDraft Publish(IWorkshopAuthorSession session, WorkshopDraft draft,
        CancellationToken token, Action<int, ulong, ulong> progress)
    {
        using var writing = journal.Lock(draft.Key);
        token.ThrowIfCancellationRequested();
        session.CheckOwner();
        if (draft.Owner != 0 && draft.Owner != session.Owner) throw WorkshopReview.Error("WP_WrongItem");
        if (draft.Creating) throw WorkshopReview.Error("WP_Recover");
        if (draft.Item == 0)
        {
            // Persist intent before the first network write. A lost callback must never cause a second CreateItem.
            draft = journal.SaveLocked(draft with { Owner = session.Owner, Creating = true, Fields = draft.Changes });
            (ulong Id, bool Agreement) created;
            try { created = session.Create(token); }
            catch (SteamWorkshopRejected)
            {
                journal.SaveLocked(draft with { Creating = false });
                throw;
            }
            draft = journal.SaveLocked(draft with { Item = created.Id, Creating = false, Agreement = created.Agreement });
            if (created.Agreement) return draft;
        }
        else
        {
            var item = session.VerifyItem(draft.Item, token);
            if (item.Id != draft.Item || item.Owner != session.Owner) throw WorkshopReview.Error("WP_WrongItem");
        }
        token.ThrowIfCancellationRequested();
        session.CheckOwner();
        draft = journal.SaveLocked(draft with { Submitting = true });
        bool agreement;
        try { agreement = session.Upload(draft, token, progress); }
        catch (SteamWorkshopRejected ex)
        {
            journal.SaveLocked(draft with { Submitting = false, Agreement = ex.Agreement });
            throw;
        }
        return journal.SaveLocked(draft with { Submitting = false, Agreement = agreement, LastUploaded = DateTimeOffset.UtcNow,
            Fields = WorkshopFields.None, Note = "" });
    }
}
