using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

internal static class LauncherDataReset
{
    internal const string Command = "--finish-launcher-reset";
    private static readonly NamedWaitHandleOptions Scope = new() { CurrentUserOnly = true, CurrentSessionOnly = false };

    // Each live instance holds a handle. Serialize registration with cleanup so a new
    // instance cannot load old settings or load a native DLL while it is being removed.
    internal static Mutex RegisterSession(string settingsPath) =>
        WithGate(settingsPath, running => new Mutex(false, running, Scope));

    private static T WithGate<T>(string settingsPath, Func<string, T> action)
    {
        string path = Path.GetFullPath(settingsPath).ToUpperInvariant();
        string running = "GOHSMSLauncher." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        using var gate = new Mutex(false, running + ".ResetGate", Scope);
        try { gate.WaitOne(); }
        catch (AbandonedMutexException) { /* This thread now owns the gate. */ }
        try { return action(running); }
        finally { gate.ReleaseMutex(); }
    }

    internal static string SettingsSource(string settingsPath, string installDirectory) =>
        File.Exists(settingsPath) || File.Exists(settingsPath + ".skip-legacy")
            ? settingsPath : Path.Combine(installDirectory, "settings.conf");

    private static string RequestPath(string directory, Guid request) =>
        Path.Combine(directory, $"reset-{request:N}.pending");

    internal static Guid CreateRequest(string directory)
    {
        var request = Guid.NewGuid();
        string marker = RequestPath(directory, request);
        ManagedModFiles.EnsureSafe(marker);
        Directory.CreateDirectory(directory);
        using (new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        return request;
    }

    internal static void StartAfterExit(string directory, string language)
    {
        var request = CreateRequest(directory);
        try
        {
            using var parent = Process.GetCurrentProcess();
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0], AppContext.BaseDirectory));
            start.ArgumentList.Add(Command);
            start.ArgumentList.Add(parent.Id.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(request.ToString("N"));
            start.ArgumentList.Add(language);
            using var worker = Process.Start(start) ?? throw new IOException("Could not start launcher cleanup.");
        }
        catch { File.Delete(RequestPath(directory, request)); throw; }
    }

    internal static int FinishAfterExit(string[] args)
    {
        if (args.Length != 5 || !int.TryParse(args[1], out int pid) || pid <= 0 || pid == Environment.ProcessId ||
            !long.TryParse(args[2], out long started) || !Guid.TryParseExact(args[3], "N", out var request) ||
            args[4] is not ("zh-CN" or "en-US")) return 2;

        var text = LocalizedStrings.Instance;
        text.SetCulture(CultureInfo.GetCultureInfo(args[4]));
        string settings = FileManager.SettingsPath;
        string marker = RequestPath(Path.GetDirectoryName(settings)!, request);
        if (!File.Exists(marker)) return 2;
        string? failure;
        try
        {
            // The old process must release its DLLs and finish all shutdown-time saves.
            try
            {
                using var parent = Process.GetProcessById(pid);
                if (parent.StartTime.ToUniversalTime().Ticks == started) parent.WaitForExit();
            }
            catch (ArgumentException) { /* Parent has already exited. */ }
            catch (InvalidOperationException) { /* Parent exited while obtaining its start time. */ }

            failure = CompleteRequest(request, settings, AppContext.BaseDirectory, Path.Combine(Path.GetTempPath(), "GOHSMSLauncher"));
        }
        catch (Exception ex) { failure = string.Format(text.Get("U_ResetFailed"), ex.Message); }
        AppDiagnostics.ShowMaintenanceResult(failure ?? text.Get("U_ResetDone"), text.U_ResetLauncher, failure is not null);
        return failure is null ? 0 : 1;
    }

    internal static string? CompleteRequest(Guid request, string settingsPath, string installDirectory, string temporaryData) =>
        WithGate(settingsPath, running =>
        {
            string marker = RequestPath(Path.GetDirectoryName(settingsPath)!, request);
            ManagedModFiles.EnsureSafe(marker);
            if (!File.Exists(marker)) throw new FileNotFoundException("Reset request is no longer available.", marker);
            File.Delete(marker);
            var text = LocalizedStrings.Instance;
            if (Mutex.TryOpenExisting(running, Scope, out var other))
            {
                other.Dispose();
                return text.Get("U_ResetBusy");
            }
            var errors = Clear(settingsPath, installDirectory, temporaryData);
            return errors.Count == 0 ? null : string.Format(text.Get("U_ResetFailed"), string.Join(Environment.NewLine, errors));
        });

    private static List<string> Clear(string settingsPath, string installDirectory, string temporaryData)
    {
        string root = Path.GetDirectoryName(Path.GetFullPath(settingsPath))!;
        string subscriptions = Path.Combine(root, "subscriptions");
        var errors = new List<string>();
        // A portable installation may be shared by users. Prevent its legacy settings
        // from being imported again for this user, without editing the installation.
        string legacy = Path.Combine(installDirectory, "settings.conf");
        if (!string.Equals(Path.GetFullPath(settingsPath), Path.GetFullPath(legacy), StringComparison.OrdinalIgnoreCase) && File.Exists(legacy))
        {
            string skip = settingsPath + ".skip-legacy";
            ManagedModFiles.EnsureSafe(skip);
            Directory.CreateDirectory(root);
            using var marker = new FileStream(skip, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        }

        string[] settingsFiles = [Path.GetFileName(settingsPath), "ui-preferences.json", "proxy.conf", "mod-aliases.json", "launcher-update.json"];
        foreach (string name in settingsFiles) Remove(Path.Combine(root, name), false);
        foreach (string name in new[] { "github-settings.json", "translation-settings.json" })
            Remove(Path.Combine(subscriptions, name), false);
        // A crash during an atomic settings write can leave a second copy, including proxy settings.
        RemoveTemporarySettings(root, settingsFiles);
        RemoveTemporarySettings(subscriptions, []);
        foreach (string name in ModCacheMaintenance.CacheDirectories)
            Remove(Path.Combine(subscriptions, name), true);
        foreach (string name in new[] { "mod-inspection-cache", "Updates", "verification", "Native" })
            Remove(Path.Combine(root, name), true);
        Remove(Path.Combine(temporaryData, "Native"), true);
        Remove(Path.Combine(temporaryData, "UpdateDiagnostics"), true);
        return errors;

        void RemoveTemporarySettings(string directory, string[] names)
        {
            try
            {
                ManagedModFiles.EnsureSafe(directory);
                foreach (string path in Directory.EnumerateFiles(directory, "*.tmp"))
                {
                    string stem = Path.GetFileNameWithoutExtension(path);
                    int dot = stem.LastIndexOf('.');
                    if (Guid.TryParseExact(stem[(dot + 1)..], "N", out _) &&
                        (dot < 0 ? names.Length == 0 : names.Contains(stem[..dot], StringComparer.OrdinalIgnoreCase)))
                        Remove(path, false);
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { errors.Add(directory + " — " + ex.Message); }
        }

        void Remove(string path, bool directory)
        {
            try
            {
                if (directory) DeleteCacheDirectory(new DirectoryInfo(path));
                else
                {
                    ManagedModFiles.EnsureSafe(path);
                    File.Delete(path);
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { errors.Add(path + " — " + ex.Message); }
        }
    }

    private static void DeleteCacheDirectory(DirectoryInfo directory)
    {
        ManagedModFiles.EnsureSafe(directory.FullName);
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child && (child.Attributes & FileAttributes.ReparsePoint) == 0)
                DeleteCacheDirectory(child);
            else
                entry.Delete(); // Unlink a nested junction without traversing it.
        }
        directory.Delete();
    }
}
