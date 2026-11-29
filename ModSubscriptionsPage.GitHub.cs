using Avalonia;
using Avalonia.Controls;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private TextBox githubTopics = null!, githubRepository = null!;
    private ComboBox githubMatch = null!;
    private TextBlock githubSettingsStatus = null!;
    private string SelectedProvider => source.SelectedIndex switch { 1 => "github", 2 => "mowportal", _ => "moddb" };

    private IModSource SourceForProvider(string provider) => runtime!.ResolveSource(provider)
        ?? throw new InvalidOperationException(T("UnsupportedSource"));

    private void UpdateSortOptions()
    {
        int selection = Math.Max(0, sort.SelectedIndex);
        sort.ItemsSource = new object[] { T("Updated"),
            new ComboBoxItem { Content = T("Newest"), IsEnabled = source.SelectedIndex == 0 },
            new ComboBoxItem { Content = T("Popular"), IsEnabled = source.SelectedIndex != 2 },
            new ComboBoxItem { Content = T("Name"), IsEnabled = source.SelectedIndex != 2 } };
        sort.SelectedIndex = source.SelectedIndex == 2 || source.SelectedIndex == 1 && selection == 1 ? 0 : selection;
    }

    private Control BuildGitHubOptions()
    {
        var panel = Column(); panel.Margin = new Thickness(0, 6, 0, 0);
        panel.Name = "subscriptionGitHubOptions";
        var topics = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        var topicsLabel = Text(T("GitHubTopics"), 13);
        topicsLabel.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        topics.Children.Add(topicsLabel);
        var topicsInfo = SharpBadge("ⓘ", ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"), ThemeBrush("TextSecondaryBrush", "#B6C1D0"),
            tooltip: T("TopicsBoundary"));
        topics.Children.Add(topicsInfo);
        githubTopics = new TextBox { Name = "subscriptionGitHubTopics", Width = 280, MaxLength = 1024,
            PlaceholderText = "gates-of-hell, cta-goh" };
        ToolTip.SetTip(githubTopics, T("TopicsBoundary"));
        topics.Children.Add(githubTopics);
        githubMatch = new ComboBox { Name = "subscriptionGitHubMatch", ItemsSource = new[] { T("MatchAny"), T("MatchAll") }, SelectedIndex = 0 };
        topics.Children.Add(githubMatch);
        var saveTopics = Action(T("SaveTopics"), SaveGitHubOptionsAsync);
        saveTopics.Classes.Add("secondary");
        topics.Children.Add(saveTopics);
        panel.Children.Add(topics);
        githubSettingsStatus = Text("", 12.5);
        githubSettingsStatus.Foreground = ThemeBrush("SemanticDangerBrush", "#F87171");
        githubSettingsStatus.IsVisible = false;
        panel.Children.Add(githubSettingsStatus);
        var repository = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        githubRepository = new TextBox { Name = "subscriptionGitHubRepository", Width = 360, MaxLength = 512,
            PlaceholderText = "https://github.com/owner/repository" };
        repository.Children.Add(githubRepository);
        var addRepo = Action(T("AddRepository"), AddGitHubRepositoryAsync);
        addRepo.Classes.Add("secondary");
        repository.Children.Add(addRepo);
        panel.Children.Add(repository);
        return panel;
    }

    private void LoadGitHubOptions()
    {
        try
        {
            var settings = runtime!.GitHubSettings.Snapshot();
            githubTopics.Text = string.Join(", ", settings.Topics);
            githubMatch.SelectedIndex = settings.MatchAll ? 1 : 0;
            githubSettingsStatus.IsVisible = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or ArgumentException)
        {
            githubTopics.Text = ""; githubMatch.SelectedIndex = 0;
            githubSettingsStatus.Text = T("GitHubSettingsInvalid");
            githubSettingsStatus.IsVisible = true;
        }
    }

    private async Task SaveGitHubOptionsAsync()
    {
        string[] topics = (githubTopics.Text ?? "").Split([',', ';', ' ', '\r', '\n', '\t'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool matchAll = githubMatch.SelectedIndex == 1;
        await Task.Run(() => runtime!.GitHubSettings.Save(topics, matchAll), lifetime.Token);
        LoadGitHubOptions(); browsePage = 1;
        CancelRefresh(); listCancellation?.Cancel();
        await ApplySearchAsync();
    }

    private async Task AddGitHubRepositoryAsync()
    {
        if (!Uri.TryCreate(githubRepository.Text?.Trim(), UriKind.Absolute, out var url) ||
            url.Scheme != "https" || !url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            url.UserInfo.Length != 0 || !url.IsDefaultPort || url.Query.Length != 0 || url.Fragment.Length != 0 ||
            url.AbsolutePath.Trim('/').Split('/').Length != 2)
        { ReportNotice(T("RepositoryUrlRequired")); return; }
        CancelLinkNavigation();
        CancelRefresh();
        listCancellation?.Cancel(); listCancellation?.Dispose();
        listCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = listCancellation.Token;
        int generation = ++listGeneration;
        listLoading = false; UpdatePaging();
        var progress = BeginStatus("repository", "Fetch", T("AddRepository"));
        try
        {
            var response = await Task.Run(() => SourceForProvider("github").GetModAsync(url, cancellationToken: token), token);
            if (generation != listGeneration || disposed) return;
            ReportResult(progress, response, AddGitHubRepositoryAsync);
            if (response.Content is not { } mod) return;
            await Task.Run(() => runtime!.Store.SaveMod(mod), lifetime.Token);
            await runtime!.RefreshLibraryAsync(lifetime.Token);
            if (generation != listGeneration || disposed) return;
            if (view.SelectedIndex == 0)
            {
                browseItems = [mod, .. browseItems.Where(item => item.Id != mod.Id)];
                RenderModList(browseItems);
            }
            var content = ReadingState(mod);
            content.ManualRepository = true;
            content.Mod = mod; content.Overview.Result = response; content.Overview.Attempted = true;
            await OpenModCoreAsync(mod, refresh: false);
            if (generation != listGeneration || disposed || selected?.Id != mod.Id) return;
            var completed = BeginStatus("repository", "Completed", T("AddRepository")); ReportResult(completed, response, AddGitHubRepositoryAsync);
            runtime.NotifyChanged();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { EndStatus(progress, ModPageOperationState.Cancelled); }
        catch (Exception ex) { EndStatus(progress, ModPageOperationState.Failed, T("Failed") + ": " + ex.Message, retry: AddGitHubRepositoryAsync); }
    }

    private void ShowSummary(RemoteMod mod)
    {
        AddDocument(summary, renderedDocument ?? ReadingDocument(mod.Document, mod.Summary, mod.PageUrl));
    }
}
