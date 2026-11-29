using System.Globalization;
using System.Net;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

// Part of the shipped offline UI diagnostic; uses a cancellable synthetic transfer only.
internal static class LauncherUpdateUiSmokeTest
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }

    internal static void Run(string root)
    {
        static void Require(bool ok, string reason)
        { if (!ok) throw new InvalidOperationException("Launcher update UI: " + reason); }
        static Button FindButton(Window dialog, string name) => dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == name);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string directory = Directory.CreateDirectory(Path.Combine(root, "launcher-update-ui")).FullName;
        string preferencesPath = Path.Combine(directory, "ui-preferences.json");
        var preferences = new UiPreferencesStore(preferencesPath);
        Require(preferences.Load().AccelerateLauncherUpdates, "new installations enable update acceleration");
        File.WriteAllText(preferencesPath, """{"version":1,"hideDonationBanner":true}""");
        Require(preferences.Load() is { AccelerateLauncherUpdates: true, HideDonationBanner: true },
            "older preferences inherit the acceleration default");
        string target = Path.Combine(directory, "launcher.exe");
        File.WriteAllText(target, "unchanged launcher");
        var original = LocalizedStrings.Instance.Culture;
        try
        {
            foreach (string language in new[] { "en-US", "zh-CN" })
            {
                LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo(language));
                var limiter = new ModHostLimiter();
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Uri? downloadUrl = null;
                string digest = new string('0', 64);
                string HistoryRelease(string tag) => LauncherUpdateSmokeTest.Json(tag, digest, GitHubLauncherUpdateClient.AssetName);
                string older = HistoryRelease("1.01").Replace("Release notes", "Older notes");
                string history = "[" + string.Join(",", older, HistoryRelease(AppVersion.Current),
                    LauncherUpdateSmokeTest.Json("1.00", digest, "legacy.exe")) + "]";
                int historyRequests = 0;
                using var client = new GitHubLauncherUpdateClient(Path.Combine(directory, language + ".json"),
                    new AnonymousModHttpClient(new Handler((_, _) => Task.FromResult(++historyRequests == 2
                        ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(history, System.Text.Encoding.UTF8, "application/json") })),
                        new ModHttpOptions { HostInterval = TimeSpan.Zero, MaxRetries = 0 }, limiter),
                    new ModFileTransferClient(new Handler(async (request, token) =>
                    {
                        downloadUrl = request.RequestUri;
                        started.TrySetResult();
                        await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                        return new HttpResponseMessage(HttpStatusCode.OK);
                    }), new ModTransferOptions { HostInterval = TimeSpan.Zero, MaxRetries = 0,
                        AllowHost = GitHubLauncherUpdateClient.IsDownloadHost }, limiter));
                var release = new LauncherRelease(AppVersion.Current, "First line\nSecond line", DateTimeOffset.UtcNow,
                    GitHubLauncherUpdateClient.ReleasesPage, LauncherUpdateState.Current);
                var check = new LauncherUpdateCheck(release, DateTimeOffset.UtcNow, false);
                var dialog = new LauncherUpdateDialog(check, client, target);
                dialog.Show();
                try
                {
                    var download = FindButton(dialog, "downloadUpdateButton");
                    Require(dialog.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(AppVersion.Current, StringComparison.Ordinal) == true), "current version");
                    ModActivationSmokeTest.Pump(dialog.PendingHistory);
                    var versions = dialog.GetLogicalDescendants().OfType<ComboBox>().Single();
                    Require(historyRequests == 1 && versions.IsEffectivelyVisible && versions.IsEnabled && versions.ItemCount == 3 &&
                        versions.SelectedIndex == 1 && download.IsEnabled && !FindButton(dialog, "retryHistoryButton").IsVisible &&
                        (string?)download.Content == string.Format(LocalizedStrings.Instance.Get("LU_Reinstall"), AppVersion.Current), "open directly on the checked release with all targets available");
                    versions.SelectedIndex = 2;
                    Require(!download.IsEnabled && FindButton(dialog, "openReleaseButton").IsEnabled, "incompatible history entry");
                    versions.SelectedIndex = 0;
                    Require(download.IsEnabled && (string?)download.Content == string.Format(LocalizedStrings.Instance.Get("LU_DowngradeTo"), "1.01") &&
                        dialog.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Older notes\nSecond line"), "selected downgrade and notes");
                    Click(download);
                    ModActivationSmokeTest.Pump(started.Task);
                    Require(!download.IsEnabled && !versions.IsEnabled && downloadUrl?.AbsolutePath.EndsWith("/1.01/" + GitHubLauncherUpdateClient.AssetName) == true,
                        "selected attachment and locked target during download");
                    Click(FindButton(dialog, "cancelUpdateButton"));
                    ModActivationSmokeTest.Pump(dialog.PendingDownload);
                    Require(download.IsEnabled && versions.IsEnabled && versions.SelectedIndex == 0 &&
                        File.ReadAllText(target) == "unchanged launcher", "cancel and retry preserve selected version and installed file");
                }
                finally { dialog.Close(); }
                var unsupported = new LauncherUpdateDialog(check with { Release = release with
                    { Tag = "1.00", State = LauncherUpdateState.Unsupported, Asset = null, IssueKey = "LU_MissingDigest" } }, client, target);
                unsupported.Show();
                try
                {
                    ModActivationSmokeTest.Pump(unsupported.PendingHistory);
                    var versions = unsupported.GetLogicalDescendants().OfType<ComboBox>().Single();
                    var retry = FindButton(unsupported, "retryHistoryButton");
                    Require(retry.IsEffectivelyVisible && versions.SelectedItem is ComboBoxItem { Content: "1.00" } &&
                        unsupported.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith(LocalizedStrings.Instance.Get("LU_HistoryFailed")) == true),
                        "keep the checked release visible if automatic loading fails");
                    Click(retry);
                    ModActivationSmokeTest.Pump(unsupported.PendingHistory);
                    Require(historyRequests == 3 && !retry.IsVisible && versions.IsEnabled && versions.SelectedIndex == 2, "retry restores the full list");
                    Require(!FindButton(unsupported, "downloadUpdateButton").IsEnabled && FindButton(unsupported, "openReleaseButton").IsEnabled, "manual review for unsupported release");
                }
                finally { unsupported.Close(); }
                var main = new MainWindow(Path.Combine(directory, language + ".conf"))
                    { SuppressSubscriptionActivation = true, SuppressLauncherUpdates = true };
                try
                {
                    var settings = new Settings(main);
                    var accelerate = settings.FindControl<CheckBox>("accelerateLauncherUpdates")!;
                    Require(accelerate.IsChecked == true &&
                        Avalonia.Automation.AutomationProperties.GetName(accelerate) == LocalizedStrings.Instance.S_AccelerateUpdates,
                        "update acceleration defaults on and is localized");
                    accelerate.IsChecked = false;
                    Click(accelerate);
                    Require(!main.InterfacePreferences.AccelerateLauncherUpdates && !preferences.Load().AccelerateLauncherUpdates,
                        "disabling update acceleration survives a reload");
                    accelerate.IsChecked = true;
                    Click(accelerate);
                    Require(preferences.Load().AccelerateLauncherUpdates, "re-enabling update acceleration saves immediately");
                    main.UpdatePathAvailability();
                    var footer = main.FindControl<ListBox>("footerNavigation")!;
                    Require(footer.Items.OfType<ListBoxItem>().Single(i => i.Tag as string == "About").IsEnabled, "About remains enabled without game paths");
                    footer.SelectedIndex = 1;
                    Require(main.FindControl<ContentControl>("pageHost")!.Content is About, "About navigation without game paths");
                    Require(!main.PathsReady, "fixture has no game paths");
                    ModActivationSmokeTest.Pump(main.CheckLauncherUpdateAsync(manual: true));
                }
                finally { main.Close(); }
            }
        }
        finally { LocalizedStrings.Instance.SetCulture(original); }
        AppDiagnostics.Log("Launcher update UI self-test passed: English/Chinese, cancellation, unsupported release and no-game navigation.");
    }
}
