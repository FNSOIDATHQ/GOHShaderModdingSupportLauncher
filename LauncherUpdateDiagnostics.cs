namespace GOHShaderModdingSupportLauncher;

internal static class LauncherUpdateDiagnostics
{
    // Public metadata only: never downloads, replaces or starts a release attachment.
    internal static async Task<int> RunAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "GOHSMSLauncher", "UpdateDiagnostics", Guid.NewGuid().ToString("N"));
        string cache = Path.Combine(directory, "check.json");
        try
        {
            string settingsDirectory = Path.GetDirectoryName(Path.GetFullPath(FileManager.SettingsPath))!;
            UiPreferences preferences;
            try { preferences = new UiPreferencesStore(Path.Combine(settingsDirectory, "ui-preferences.json")).Load(); }
            catch (Exception ex) when (FileManager.IsFileError(ex) || ex is System.Text.Json.JsonException)
            {
                AppDiagnostics.Log("Ignoring invalid/unreadable interface preferences.", ex);
                preferences = new();
            }
            using var client = new GitHubLauncherUpdateClient(cache, accelerateUpdates: () => preferences.AccelerateLauncherUpdates);
            var result = await client.CheckAsync(AppVersion.Current, force: true).ConfigureAwait(false);
            var history = await client.GetHistoryAsync(AppVersion.Current, CancellationToken.None).ConfigureAwait(false);
            AppDiagnostics.Log($"Launcher release metadata read successfully. Current={AppVersion.Current}; tag={result.Release.Tag}; " +
                $"state={result.Release.State}; issue={result.Release.IssueKey ?? "none"}; public releases={history.Count}; " +
                $"eligible history targets={string.Join(", ", history.Where(r => r.Asset != null).Select(r => r.Tag))}. No attachment downloaded or applied.");
            return 0;
        }
        catch (Exception ex) { AppDiagnostics.Log("Launcher release metadata check failed.", ex); return 1; }
        finally
        {
            try { File.Delete(cache); if (Directory.Exists(directory)) Directory.Delete(directory); }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { AppDiagnostics.Log("Unable to clean launcher release diagnostic.", ex); }
        }
    }
}
