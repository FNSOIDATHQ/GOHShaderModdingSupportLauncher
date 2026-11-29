using System;
using System.Collections.Generic;
using System.IO;

namespace GOHShaderModdingSupportLauncher;

internal enum ProfileAlignmentKind
{
    Unselected,
    AlignedDocumentsDefault,
    AlignedLocalDataDefault,
    AlignedLocalDataWithFlag,
    MismatchDocumentsUnderOneDrive,
    MismatchCustomProfileRoot
}

internal sealed record ProfileAlignmentResult(
    ProfileAlignmentKind Kind,
    string SelectedProfileRoot,
    string ExpectedGameProfileRoot,
    bool UsesLocalDataByDefault,
    bool WillPassUseLocalDataFolder)
{
    internal bool IsMismatch => Kind is ProfileAlignmentKind.MismatchDocumentsUnderOneDrive
        or ProfileAlignmentKind.MismatchCustomProfileRoot;
}

/// <summary>
/// Mirrors call_to_arms.exe's IO::UserDirectory selection rules so the launcher picks the same
/// default profile directory and passes -useLocalDataFolder whenever the LocalAppData profile is selected.
/// </summary>
internal static class GameProfileResolver
{
    internal const string UseLocalDataFolderArg = "-useLocalDataFolder";

    internal static string GetDocumentsProfileRoot(string? myDocumentsPath = null)
    {
        string docs = myDocumentsPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrWhiteSpace(docs) ? "" : Path.Combine(docs, "my games", "gates of hell");
    }

    internal static string GetLocalDataProfileRoot(string? localAppDataPath = null)
    {
        string local = localAppDataPath ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "digitalmindsoft", "gates of hell");
    }

    internal static bool UsesLocalDataByDefault(string? myDocumentsPath = null)
    {
        string docsProfile = GetDocumentsProfileRoot(myDocumentsPath);
        if (string.IsNullOrWhiteSpace(docsProfile)) return true;
        return docsProfile.Replace('\\', '/').Contains("/onedrive/", StringComparison.OrdinalIgnoreCase);
    }

    internal static string[] GetOrderedCandidateRoots(string? myDocumentsPath = null, string? localAppDataPath = null)
    {
        string docs = GetDocumentsProfileRoot(myDocumentsPath);
        string local = GetLocalDataProfileRoot(localAppDataPath);
        string[] ordered = UsesLocalDataByDefault(myDocumentsPath) ? [local, docs] : [docs, local];
        var result = new List<string>(2);
        foreach (string candidate in ordered)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (!result.Exists(existing => PathsEqual(existing, candidate)))
                result.Add(candidate);
        }
        return result.ToArray();
    }

    internal static bool IsLocalDataProfileRoot(string? selectedProfileRoot, string? localAppDataPath = null)
    {
        string local = GetLocalDataProfileRoot(localAppDataPath);
        return !string.IsNullOrWhiteSpace(selectedProfileRoot) &&
               !string.IsNullOrWhiteSpace(local) &&
               PathsEqual(selectedProfileRoot, local);
    }

    internal static bool IsDocumentsProfileRoot(string? selectedProfileRoot, string? myDocumentsPath = null)
    {
        string docs = GetDocumentsProfileRoot(myDocumentsPath);
        return !string.IsNullOrWhiteSpace(selectedProfileRoot) &&
               !string.IsNullOrWhiteSpace(docs) &&
               PathsEqual(selectedProfileRoot, docs);
    }

    internal static bool ShouldPassUseLocalDataFolder(string? selectedProfileRoot, string? localAppDataPath = null) =>
        IsLocalDataProfileRoot(selectedProfileRoot, localAppDataPath);

    internal static string BuildLaunchArguments(
        MainWindow.LauncherVars.LaunchMethod launchMethod,
        bool showAddModInfo,
        string? selectedProfileRoot,
        string? localAppDataPath = null)
    {
        var args = new List<string>(3);
        if (launchMethod == MainWindow.LauncherVars.LaunchMethod.DX101)
            args.Add("-dx 10.1");
        if (showAddModInfo)
            args.Add("-showmodinfo");
        if (ShouldPassUseLocalDataFolder(selectedProfileRoot, localAppDataPath))
            args.Add(UseLocalDataFolderArg);
        return string.Join(" ", args);
    }

    internal static string BuildSafeLaunchArguments(string? selectedProfileRoot, string? localAppDataPath = null)
    {
        var args = new List<string>(2) { "-no_mods" };
        if (ShouldPassUseLocalDataFolder(selectedProfileRoot, localAppDataPath))
            args.Add(UseLocalDataFolderArg);
        return string.Join(" ", args);
    }

    internal static ProfileAlignmentResult EvaluateProfileAlignment(
        string? selectedProfileRoot,
        string? myDocumentsPath = null,
        string? localAppDataPath = null)
    {
        string selected = NormalizePath(selectedProfileRoot);
        string docs = NormalizePath(GetDocumentsProfileRoot(myDocumentsPath));
        string local = NormalizePath(GetLocalDataProfileRoot(localAppDataPath));
        bool localByDefault = UsesLocalDataByDefault(myDocumentsPath);
        bool passFlag = !string.IsNullOrEmpty(selected) && !string.IsNullOrEmpty(local) &&
                        string.Equals(selected, local, StringComparison.OrdinalIgnoreCase);
        string expected = passFlag || localByDefault ? local : docs;

        if (string.IsNullOrEmpty(selected))
            return new(ProfileAlignmentKind.Unselected, selected, expected, localByDefault, false);

        if (passFlag)
            return new(
                localByDefault ? ProfileAlignmentKind.AlignedLocalDataDefault : ProfileAlignmentKind.AlignedLocalDataWithFlag,
                selected, expected, localByDefault, true);

        if (!string.IsNullOrEmpty(docs) && string.Equals(selected, docs, StringComparison.OrdinalIgnoreCase))
            return new(
                localByDefault ? ProfileAlignmentKind.MismatchDocumentsUnderOneDrive : ProfileAlignmentKind.AlignedDocumentsDefault,
                selected, expected, localByDefault, false);

        return new(ProfileAlignmentKind.MismatchCustomProfileRoot, selected, expected, localByDefault, false);
    }

    internal static bool PathsEqual(string? left, string? right) =>
        string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);

    internal static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim())); }
        catch (Exception ex) when (FileManager.IsFileError(ex))
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
