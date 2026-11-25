using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GOHShaderModdingSupportLauncher;

internal sealed class LauncherUpdateDialog : Window
{
    private LauncherRelease release;
    private readonly GitHubLauncherUpdateClient client;
    private readonly string? target;
    private readonly Button download, cancel;
    private readonly Button retryHistory = new() { Name = "retryHistoryButton", IsVisible = false, Content = Text("MS_RetryContent") };
    private readonly ComboBox versions = new() { Name = "updateTargetVersion", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel details = new() { Spacing = 10 };
    private readonly TextBlock historyMessage = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock checkTime;
    private readonly ProgressBar progress;
    private CancellationTokenSource? cancellation;
    private CancellationTokenSource? historyCancellation;
    private bool busy, closeRequested, closed;
    private int operation;
    internal Task PendingDownload { get; private set; } = Task.CompletedTask;
    internal Task PendingHistory { get; private set; } = Task.CompletedTask;
    private static string Text(string key) => LocalizedStrings.Instance.Get(key);

    internal LauncherUpdateDialog(LauncherUpdateCheck check, GitHubLauncherUpdateClient client, string? target)
    {
        release = check.Release;
        this.client = client;
        this.target = target;
        Title = Text("Update_Title");
        Width = 620;
        MinWidth = 440;
        MaxHeight = 740;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 14 };
        panel.Children.Add(new TextBlock { Text = Text("LU_CurrentVersion") + " " + AppVersion.Current,
            FontSize = 18, TextWrapping = TextWrapping.Wrap });
        var versionPicker = new StackPanel { Spacing = 4 };
        versionPicker.Children.Add(new Label { Content = Text("LU_TargetVersion"), Target = versions, Padding = new Thickness(0) });
        versionPicker.Children.Add(versions);
        if (release.Tag.Length > 0)
        {
            versions.ItemsSource = new[] { VersionItem(release) };
            versions.SelectedIndex = 0;
        }
        versions.SelectionChanged += (_, _) =>
        {
            if (versions.SelectedItem is ComboBoxItem { Tag: LauncherRelease selected }) ShowRelease(selected);
        };
        panel.Children.Add(versionPicker);
        panel.Children.Add(historyMessage);
        retryHistory.Click += (_, _) => PendingHistory = LoadHistoryAsync();
        panel.Children.Add(retryHistory);
        panel.Children.Add(details);
        checkTime = new TextBlock { Text = Text(check.FromCache ? "LU_CachedCheck" : "LU_LastCheck") + " " +
            check.CheckedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture), Opacity = .7, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(checkTime);
        progress = new ProgressBar { Minimum = 0, Maximum = 100, IsVisible = false };
        panel.Children.Add(progress);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        download = new Button { Name = "downloadUpdateButton", Margin = new Thickness(4) };
        download.Click += async (_, _) => { PendingDownload = DownloadAsync(); await PendingDownload; };
        var open = new Button { Name = "openReleaseButton", Content = Text("LU_OpenRelease"), Margin = new Thickness(4) };
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(release.PageUrl.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { status.Text = Text("LU_Failed") + "\n" + ex.Message; }
        };
        cancel = new Button { Name = "cancelUpdateButton", Content = Text("LU_Close"), Margin = new Thickness(4) };
        cancel.Click += (_, _) => { if (busy) cancellation?.Cancel(); else Close(); };
        buttons.Children.Add(download);
        buttons.Children.Add(open);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = new ScrollViewer { Content = panel, MaxHeight = 700 };
        ShowRelease(release);
        Opened += (_, _) => PendingHistory = LoadHistoryAsync();
        Closed += (_, _) => { closed = true; cancellation?.Cancel(); historyCancellation?.Cancel(); };
    }

    private static ComboBoxItem VersionItem(LauncherRelease release) => new() { Tag = release,
        Content = release.IsPrerelease ? release.Tag + " (" + Text("LU_Prerelease") + ")" : release.Tag };

    private void ShowRelease(LauncherRelease selected)
    {
        release = selected;
        details.Children.Clear();
        if (release.PublishedAt is { } published)
            details.Children.Add(new TextBlock { Text = Text("LU_Published") + " " + published.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) });
        if (release.Asset is { } asset)
            details.Children.Add(new TextBlock { Text = Text("LU_DownloadSize") + " " + (asset.Size / 1048576d).ToString("0.0", CultureInfo.CurrentCulture) + " MiB" });
        string key = release.State switch
        {
            _ when release.Asset != null => "LU_InstallSelected",
            LauncherUpdateState.Current => "LU_Current",
            LauncherUpdateState.LocalNewer => "LU_LocalNewer",
            LauncherUpdateState.NoRelease => "LU_NoRelease",
            _ => release.IssueKey ?? "LU_UnsupportedRelease"
        };
        status.Text = Text(key);
        details.Children.Add(status);
        if (release.Notes.Length > 0)
        {
            details.Children.Add(new TextBlock { Text = Text("LU_Notes"), FontWeight = FontWeight.Bold });
            details.Children.Add(new ScrollViewer { MaxHeight = 260,
                Content = new TextBlock { Text = release.Notes, TextWrapping = TextWrapping.Wrap } });
        }
        progress.IsVisible = false;
        string action = release.State switch
        {
            LauncherUpdateState.LocalNewer => "LU_DowngradeTo",
            LauncherUpdateState.Current => "LU_Reinstall",
            _ => "LU_InstallVersion"
        };
        download.Content = release.Tag.Length > 0 ? string.Format(CultureInfo.CurrentCulture, Text(action), release.Tag) : Text("LU_Download");
        download.IsEnabled = release.Asset != null;
        if (download.IsEnabled && (target is null || !Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(target).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)))
        { download.IsEnabled = false; status.Text = Text("LU_UnsupportedTarget"); }
    }

    private async Task LoadHistoryAsync()
    {
        if (historyCancellation != null) return;
        using var source = new CancellationTokenSource();
        historyCancellation = source;
        retryHistory.IsVisible = false;
        historyMessage.Text = Text("LU_LoadingHistory");
        historyMessage.IsVisible = true;
        try
        {
            var releases = await client.GetHistoryAsync(AppVersion.Current, source.Token);
            // Keep the active download's target and progress visible until the transfer finishes.
            while (busy) await PendingDownload;
            if (closed) return;
            if (releases.Count == 0)
            {
                historyMessage.Text = Text("LU_EmptyHistory");
                return;
            }
            var items = releases.Select(VersionItem).ToArray();
            var selected = items.FirstOrDefault(i => i.Tag is LauncherRelease r && r.Tag == release.Tag) ?? items[0];
            historyMessage.IsVisible = false;
            checkTime.IsVisible = false;
            versions.ItemsSource = items;
            versions.SelectedItem = selected;
            versions.IsEnabled = items.Length > 1;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex)
        {
            AppDiagnostics.Log("Unable to load launcher release history.", ex);
            if (!closed)
            {
                historyMessage.Text = FailureMessage("LU_HistoryFailed", ex);
                retryHistory.IsVisible = true;
            }
        }
        finally { historyCancellation = null; }
    }

    private static string FailureMessage(string key, Exception ex)
    {
        string message = Text(key) + "\n" + ex.Message;
        if (ex is ModSubscriptions.ModSourceException { Failure.RetryAfter: { } after })
            message += "\n" + Text("LU_RetryAfter") + " " + after.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        return message;
    }

    private async Task DownloadAsync()
    {
        if (busy || !download.IsEnabled || target is null) return;
        busy = true;
        int current = ++operation;
        cancellation = new();
        var token = cancellation.Token;
        download.IsEnabled = false;
        versions.IsEnabled = false;
        cancel.Content = Text("LU_CancelDownload");
        progress.IsVisible = true;
        progress.Value = 0;
        status.Text = Text("LU_Downloading");
        LauncherUpdate.Candidate? candidate = null;
        LauncherUpdate.Prepared? ready = null;
        try
        {
            candidate = await client.DownloadAsync(release, target, (received, total) => Dispatcher.UIThread.Post(() =>
            {
                if (closed || !busy || operation != current || token.IsCancellationRequested) return;
                progress.Value = total is > 0 ? 100d * received / total.Value : 0;
                status.Text = Text("LU_Downloading") + " " + (received / 1048576d).ToString("0.0", CultureInfo.CurrentCulture) +
                    " / " + ((total ?? 0) / 1048576d).ToString("0.0", CultureInfo.CurrentCulture) + " MiB";
            }), token);
            status.Text = Text("LU_Preparing");
            ready = await Task.Run(() => LauncherUpdate.Prepare(candidate), token);
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { status.Text = Text("LU_Cancelled"); }
        catch (Exception ex)
        {
            AppDiagnostics.Log("Launcher update download/preparation failed.", ex);
            status.Text = FailureMessage("LU_Failed", ex);
        }
        finally
        {
            if (candidate is not null) client.CleanDownload(candidate);
            busy = false;
            download.IsEnabled = true;
            versions.IsEnabled = versions.ItemCount > 1;
            cancel.Content = Text("LU_Close");
            if (ready is not null)
            {
                if (token.IsCancellationRequested || closeRequested || closed)
                {
                    try { LauncherUpdate.Discard(ready); }
                    catch (Exception ex) when (FileManager.IsFileError(ex)) { AppDiagnostics.Log("Unable to discard cancelled update.", ex); }
                }
                else Close(ready);
            }
            cancellation.Dispose();
            cancellation = null;
            if (closeRequested && !closed) Close();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!busy) return;
        e.Cancel = true;
        closeRequested = true;
        cancellation?.Cancel();
    }
}
