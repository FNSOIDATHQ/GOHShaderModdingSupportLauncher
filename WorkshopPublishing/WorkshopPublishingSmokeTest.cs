using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace GOHShaderModdingSupportLauncher.WorkshopPublishing;

// Part of --self-test-ui. All writes target the self-test fixture and an in-memory Steam author.
internal static class WorkshopPublishingSmokeTest
{
    internal static void Run(string fixture)
    {
        SteamWorkshopSession.CheckAbi();
        string game = Path.Combine(fixture, "author-game");
        CheckGameOnlyNavigation(game);
        var source = Directory.CreateDirectory(Path.Combine(game, "mods", "sample"));
        File.WriteAllText(Path.Combine(source.FullName, "mod.info"), "{mod {name \"My map\"} {desc \"Mission\"}}");
        File.WriteAllBytes(Path.Combine(source.FullName, "example.dll"), [1]);
        var templates = new WorkshopDraftStore(Path.Combine(fixture, "author-drafts"));
        var store = new WorkshopDraftStore(Path.Combine(fixture, "author-publications"));
        var template = templates.Save(new() { Game = game, Content = source.FullName, Title = "My map", Note = "First upload",
            LocalName = "Reusable map", Item = 999, Owner = 44, Fields = WorkshopFields.Description });
        var draft = new WorkshopDraft { Game = game }.WithContentFrom(template);
        Require(draft.Key != template.Key && draft is { Item: 0, Owner: 0, Revision: 0, LocalName: null });
        var review = WorkshopReview.Inspect(draft, default);
        Require(review.Files == 2 && review.Bytes > 1 && review.Restricted.SequenceEqual(["example.dll"]) &&
            WorkshopReview.ReadMetadata(source.FullName).Name == "My map" && store.List(game + "2").Count == 0);
        var session = new TestSession();
        var publisher = new WorkshopPublisher(store);
        WorkshopDraft Publish(WorkshopDraft value) => publisher.Publish(session, value, default, (_, _, _) => { });
        WorkshopDraft Read(Guid key) => store.List(game).Single(d => d.Key == key);

        session.OnUpload = d =>
        {
            var onDisk = Read(d.Key);
            Require(onDisk is { Item: 123, Owner: 44, Creating: false, Submitting: true } && d.Visibility == 2);
            throw new IOException("Simulated transfer interruption");
        };
        Expect<IOException>(() => Publish(draft));
        var retry = Read(draft.Key);
        session.OnUpload = _ => false;
        var uploaded = Publish(retry);
        Require(session.Creates == 1 && session.Verified == 1 && uploaded is { Item: 123, Submitting: false,
            LastUploaded: not null, Fields: WorkshopFields.None });
        var edited = store.Save(uploaded with { Description = "修订", Fields = WorkshopFields.Description });
        session.OnUpload = d => { Require(d.Fields == WorkshopFields.Description && d.Description == "修订"); return false; };
        Require(Publish(edited).Item == 123 && session.Creates == 1);
        Expect<WorkshopDraftConflict>(() => store.Save(edited));
        session.Owner = 99;
        Expect<InvalidOperationException>(() => Publish(Read(draft.Key)));
        session.Owner = 44;
        var pending = store.Save(draft with { Revision = 0, Key = Guid.NewGuid() });
        session.OnCreate = () => throw new IOException("Simulated missing create callback");
        Expect<IOException>(() => Publish(pending));
        Require(Read(pending.Key).Creating);
        Expect<InvalidOperationException>(() => Publish(Read(pending.Key)));
        Require(session.Creates == 2);
        pending = store.Save(draft with { Revision = 0, Key = Guid.NewGuid() });
        session.OnCreate = () => throw new SteamWorkshopRejected(15);
        Expect<SteamWorkshopRejected>(() => Publish(pending));
        Require(!Read(pending.Key).Creating);
        session.OnCreate = () => (456, true);
        var agreement = Publish(Read(pending.Key));
        Require(agreement is { Item: 456, Agreement: true, LastUploaded: null });
        // A legacy draft without a local name still opens with its Workshop title.
        var old = templates.Save(uploaded with { Key = Guid.NewGuid(), Revision = 0 });
        Require(old.LocalName is null && old.DisplayName == old.Title);
        var renamed = templates.Save(old with { LocalName = "Local release notes" });
        Require(templates.List(game).Contains(renamed) && renamed.Title == old.Title && renamed.Item == old.Item &&
            renamed.Fields == WorkshopFields.None && renamed.DisplayName == "Local release notes");
        Expect<WorkshopDraftConflict>(() => templates.Delete(old));
        using (templates.Lock(renamed.Key))
            Expect<IOException>(() => templates.Delete(renamed));
        templates.Delete(renamed);
        templates.Delete(renamed);
        Expect<WorkshopDraftConflict>(() => templates.Save(renamed));
        Require(templates.List(game).Single() == template && Read(agreement.Key) == agreement &&
            File.Exists(Path.Combine(source.FullName, "mod.info")));
        var legacy = templates.Save(template with { Key = Guid.NewGuid(), Revision = 0, Item = 0, Creating = true });
        var recovered = store.ImportLegacyRecovery(legacy);
        var resolved = store.Save(recovered with { Item = 321, Creating = false });
        Require(store.ImportLegacyRecovery(legacy) == resolved && templates.List(game).Contains(legacy));
        var target = resolved.WithContentFrom(template);
        Require(target.Key == resolved.Key && target.Item == 321 && target.Owner == resolved.Owner &&
            target.Revision == resolved.Revision && target.Fields == WorkshopFields.None && !target.Creating);
        AppDiagnostics.Log("Workshop author self-test passed: draft isolation, content review, ABI, field selection, account change, retries, concurrent edits and agreement.");
    }

    private static void CheckGameOnlyNavigation(string game)
    {
        var bin = Directory.CreateDirectory(Path.Combine(game, "binaries", "x64"));
        Directory.CreateDirectory(Path.Combine(game, "resource"));
        File.WriteAllBytes(Path.Combine(bin.FullName, "call_to_arms.exe"), []);
        string original = Environment.CurrentDirectory;
        try
        {
            var main = new MainWindow(Path.Combine(game, "settings.conf")) { SuppressSubscriptionActivation = true };
            Require(main.TrySetManualGameDirectory(bin.FullName) && !main.PathsReady);
            var nav = main.FindControl<ListBox>("primaryNavigation")!;
            var item = nav.Items.OfType<ListBoxItem>().Single(i => i.Tag as string == "WorkshopPublishing");
            Require(nav.IsEnabled && item.IsEnabled && nav.Items.OfType<ListBoxItem>().Where(i => i != item).All(i => !i.IsEnabled));
            nav.SelectedItem = item;
            var page = main.FindControl<ContentControl>("pageHost")!.Content as WorkshopPublishingPage;
            Require(page is not null);
            page!.Shutdown();
        }
        finally { Environment.CurrentDirectory = original; }
    }

    internal static void CheckOfflinePage(WorkshopPublishingPage page)
    {
        var tabs = page.FindControl<TabStrip>("modeTabs")!;
        var grid = page.FindControl<DataGrid>("works")!;
        T Find<T>(string name) where T : Control => page.FindControl<T>(name)!;
        void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var title = Find<TextBox>("titleInput");
        var names = Find<ListBox>("drafts");
        Require(tabs.ItemCount == 3 && tabs.SelectedIndex == 0 && grid.Columns.Count == 4 &&
            Grid.GetRow(Find<Grid>("accountBar")) < Grid.GetRow(tabs) &&
            Find<Border>("accountCard") is not null && Find<UiInfoBar>("operationErrorBar") is not null &&
            Find<UiInfoBar>("fieldHintBar") is not null && Find<Button>("badgeTitle") is not null &&
            Find<Button>("revertTitle") is not null && Find<Button>("applyDraft").IsVisible &&
            Find<Button>("saveAsDraft").IsEnabled && !Find<WrapPanel>("draftActions").IsVisible &&
            !Find<Button>("save").IsVisible && !Find<TextBox>("draftName").IsVisible);
        title.Text = "Author form";
        Click("saveAsDraft");
        var copy = (WorkshopDraft)names.SelectedItem!;
        Require(copy is { Title: "Author form", Item: 0 } && tabs.SelectedIndex == 0 && title.Text == copy.Title);
        tabs.SelectedIndex = 2;
        Require(Find<WrapPanel>("draftActions").IsVisible && !Find<Button>("applyDraft").IsVisible &&
            Find<TextBlock>("account").IsVisible &&
            Find<Button>("refresh").IsVisible && !Find<Button>("saveAsDraft").IsVisible && !Find<Button>("publish").IsVisible);
        names.SelectedItem = names.Items.OfType<WorkshopDraft>().Single(d => d.Key == copy.Key);
        Require(title.Text == copy.Title && Find<StackPanel>("formFields").IsVisible);
        title.Text = "Reusable template";
        Find<TextBox>("draftName").Text = "Local name";
        Click("save");
        var saved = (WorkshopDraft)names.SelectedItem!;
        Require(saved is { Title: "Reusable template", LocalName: "Local name" });
        tabs.SelectedIndex = 0;
        Require(title.Text == "Author form");
        names.SelectedItem = names.Items.OfType<WorkshopDraft>().Single(d => d.Key == saved.Key);
        Require(title.Text == "Author form" && Find<Button>("applyDraft").IsEnabled);
        Click("applyDraft");
        Require(title.Text == saved.Title && !Find<Button>("publish").IsEnabled);
        title.Text = "Working copy";
        tabs.SelectedIndex = 1;
        Require(Find<Grid>("library").IsVisible && !Find<Grid>("formWorkspace").IsVisible);
        tabs.SelectedIndex = 2;
        Require(title.Text == saved.Title && names.Items.OfType<WorkshopDraft>().Single(d => d.Key == saved.Key) == saved);
        Click("newDraft");
        Require(string.IsNullOrEmpty(title.Text) && names.SelectedItem is WorkshopDraft { Revision: 1 } fresh &&
            fresh.Key != saved.Key && Find<Button>("deleteDraft").IsEnabled);
        tabs.SelectedIndex = 0;
        Require(title.Text == "Working copy");

        var item = new WorkshopItem(1, 2, "Sample", "", "", 2, 1700000000);
        var row = WorkshopItemRow.From(item, []);
        string Label(string key) => LocalizedStrings.Instance.Get("WP_" + key);
        Require(row.StatusText == Label("PublishedItem") && row.VisibilityText == Label("Private") && row.UpdatedText != "—");
        var edit = new WorkshopDraft { Game = "sample", Owner = 2, Item = 1, Fields = WorkshopFields.Title };
        Require(WorkshopItemRow.From(item, [edit]).StatusText == Label("PendingChanges"));
        var attention = WorkshopItemRow.From(item with { Banned = true, Updated = 0 },
            [edit with { Submitting = true, Agreement = true }]);
        Require(attention.StatusText.Contains(Label("Banned")) && attention.StatusText.Contains(Label("NeedsAgreement")) &&
            attention.StatusText.Contains(Label("NeedsVerification")) && attention.UpdatedText == "—");
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Workshop author self-test failed.");
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Workshop author self-test expected {typeof(T).Name}.");
    }

    private sealed class TestSession : IWorkshopAuthorSession
    {
        public ulong Owner { get; set; } = 44;
        public string? PersonaName => "Map author";
        public int Creates, Verified;
        public Func<(ulong, bool)> OnCreate = () => (123, false);
        public Func<WorkshopDraft, bool> OnUpload = _ => false;
        public void CheckOwner() { }
        public List<WorkshopItem> Published(CancellationToken token) => [];
        public WorkshopItem VerifyItem(ulong id, CancellationToken token)
        { Verified++; return new(id, Owner, "My map", "", "", 2); }
        public (ulong Id, bool Agreement) Create(CancellationToken token) { Creates++; return OnCreate(); }
        public bool Upload(WorkshopDraft draft, CancellationToken token, Action<int, ulong, ulong> progress) => OnUpload(draft);
        public void Dispose() { }
    }
}
