using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GOHShaderModdingSupportLauncher;

internal sealed record ActiveModSnapshot(
    string LoadId,
    string DisplayName,
    string SourceKind,
    string DirectoryPath,
    bool IsMissing);

internal sealed record MultiplayerSyncDiagnosticsRequest(
    string? GameDirectory,
    string? LocalModsDirectory,
    string? WorkshopModsDirectory,
    string? ProfileRoot,
    string? OptionsPath,
    MainWindow.LauncherVars.LaunchMethod LaunchMethod,
    bool ShowAddModInfo,
    bool RunAsAdmin,
    IReadOnlyList<ActiveModSnapshot> ActiveMods,
    string? MyDocumentsPath = null,
    string? LocalAppDataPath = null,
    IReadOnlyList<string>? DetectedProfileRoots = null,
    bool? ProcessElevated = null);

internal sealed record ModPakDiagnostic(
    string LoadId,
    string RelativePath,
    long SizeBytes,
    int? EntryCount,
    bool Unreadable);

internal enum VfsCollisionKind
{
    LooseVsPak,
    PakVsPak
}

internal sealed record VfsSyncCollision(
    string LoadId,
    string VfsPath,
    VfsCollisionKind Kind,
    string[] Sources,
    string NtfsWinner,
    bool PakOverridesLooseOnNtfs,
    bool NonNtfsRisk);

internal sealed record ActiveModDiagnostic(
    string LoadId,
    string DisplayName,
    string SourceKind,
    string DirectoryPath,
    bool IsMissing,
    string DriveFormat,
    int PakCount,
    int SyncCollisionCount,
    int PakOverridesLooseCount,
    IReadOnlyList<ModPakDiagnostic> Paks,
    IReadOnlyList<VfsSyncCollision> Collisions);

internal sealed record DuplicateLoadIdDiagnostic(
    string LoadId,
    bool IsActive,
    string[] Directories);

internal sealed record AppliedLogMod(string LoadId, int SyncFlag);

internal sealed record GameLogSummary(
    string LogPath,
    bool Exists,
    DateTimeOffset? LastWriteUtc,
    string? ReadError,
    string? NewerOtherLogPath,
    DateTimeOffset? NewerOtherLogLastWriteUtc,
    string? GameVersion,
    string? GameConfigDir,
    string? BaseDir,
    string? RootCrc,
    string? MapsCrc,
    IReadOnlyList<AppliedLogMod> AppliedMods,
    IReadOnlyList<string> ScanningModsLines,
    IReadOnlyList<string> DuplicateModWarnings,
    IReadOnlyList<string> WorkshopOutsideWarnings,
    IReadOnlyList<string> OutOfSyncLines,
    int MountedModZipCount,
    IReadOnlyList<string> MountedModZipSample);

internal sealed record MultiplayerSyncReport(
    DateTimeOffset GeneratedAtUtc,
    string LauncherVersion,
    MainWindow.LauncherVars.LaunchMethod LaunchMethod,
    bool ShowAddModInfo,
    bool RunAsAdmin,
    bool ProcessElevated,
    string GameDirectory,
    string GameDriveFormat,
    string LocalModsDirectory,
    string LocalModsDriveFormat,
    string WorkshopModsDirectory,
    string WorkshopModsDriveFormat,
    ProfileAlignmentResult ProfileAlignment,
    IReadOnlyList<string> DetectedProfileRoots,
    GameLogSummary GameLog,
    IReadOnlyList<ActiveModDiagnostic> ActiveMods,
    IReadOnlyList<DuplicateLoadIdDiagnostic> DuplicateLoadIds)
{
    internal int TotalSyncCollisions => ActiveMods.Sum(mod => mod.SyncCollisionCount);
    internal int TotalPakOverridesLoose => ActiveMods.Sum(mod => mod.PakOverridesLooseCount);
    internal bool HasNonNtfsDrive => IsNonNtfs(GameDriveFormat) ||
        ActiveMods.Any(mod => !mod.IsMissing && IsNonNtfs(mod.DriveFormat));

    internal static bool IsNonNtfs(string? format) =>
        !string.IsNullOrWhiteSpace(format) &&
        !format.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
        !format.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
}

internal sealed record ParsedSyncReport(
    string? LauncherVersion,
    string? GameVersion,
    string? ProfileAlignment,
    bool? PassUseLocalDataFolder,
    string? GameDriveFormat,
    string? RootCrc,
    string? MapsCrc,
    IReadOnlyList<string> AppliedMods,
    IReadOnlyList<ParsedActiveModEntry> ActiveMods,
    IReadOnlyList<ParsedPakEntry> Paks,
    int SyncCollisionCount,
    int PakOverridesLooseCount,
    IReadOnlyList<string> DuplicateLoadIds);

internal sealed record ParsedActiveModEntry(string LoadId, string Source, string DriveFormat, int PakCount, int SyncCollisionCount);

internal sealed record ParsedPakEntry(string LoadId, string RelativePath, long? SizeBytes, int? EntryCount, bool Unreadable);

internal sealed record TeammateComparisonItem(bool IsMatch, bool IsWarning, string Label, string Details);

internal sealed record TeammateComparisonResult(
    bool IsValidReport,
    string? ErrorMessage,
    IReadOnlyList<TeammateComparisonItem> Items)
{
    internal int DifferenceCount => Items.Count(item => !item.IsMatch && !item.IsWarning);
    internal int WarningCount => Items.Count(item => item.IsWarning);
}

/// <summary>
/// Read-only diagnostics for multiplayer desync troubleshooting:
/// profile alignment, drive filesystems, duplicate local/workshop mods,
/// enabled mod loose-vs-.pak VFS collisions (matching resource_syncer.reg),
/// game.log CRC/mod summary extraction, and peer report diffing.
/// </summary>
internal static partial class MultiplayerSyncDiagnostics
{
    internal const string ReportHeader = "# GOH-MP-SYNC-REPORT v1";
    private const int MaxCollisionLinesInReport = 120;
    private const int MaxMountedZipSample = 40;
    private const int MaxEntriesPerPak = 200_000;
    private const int MaxFilesPerMod = 200_000;

    // Exact sync roots from call_to_arms.exe MP::Res::Build (0xd09cc0).
    private static readonly string[] SyncRoots =
    [
        "entity/",
        "fx/",
        "properties/",
        "set/",
        "sound/",
        "map/single/",
        "map/bonus/",
        "map/multi/"
    ];

    // Exact excludeMasks from resource\gamelogic.pak -> set/registry/resource_syncer.reg:
    // "*.scc;*.txt;*.backup;*.bak;*.org;*.s_*;*.msg;*.lng;*.dds;*.ebm;*.bmp;*.tga;*.wav"
    private static readonly HashSet<string> ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".scc", ".txt", ".backup", ".bak", ".org", ".msg", ".lng", ".dds", ".ebm", ".bmp", ".tga", ".wav"
    };

    [GeneratedRegex(@"Mod\s+'([^']+)'\s+applied\s+\(s=(\d+)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppliedModRegex();

    [GeneratedRegex(@"STARTUP\s+stage=multiplayer_resources\b.*?\broot_crc=([0-9A-Fa-f]+)\b.*?\bmaps_crc=([0-9A-Fa-f]+)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StartupCrcRegex();

    [GeneratedRegex(@"(?:Call\s+to\s+Arms.*?v?\s*|Game\s+version[:=\s]+|Version[:=\s]+)(\d+\.\d+(?:\.\d+){0,2})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GameVersionRegex();

    internal static MultiplayerSyncDiagnosticsRequest CreateRequest(MainWindow main)
    {
        var uv = main.universalVars;
        var active = new List<ActiveModSnapshot>();
        if (uv.modLoaded.Count > 0)
        {
            foreach (var mod in uv.modLoaded)
            {
                string source = mod.Inspection?.Source switch
                {
                    ModSourceKind.Workshop => "Workshop",
                    ModSourceKind.Local => "Local",
                    _ => IsWithinDirectory(mod.path, uv.workshopDir?.FullName) ? "Workshop" : "Local"
                };
                active.Add(new ActiveModSnapshot(
                    mod.LoadId ?? mod.folderName,
                    mod.DisplayName,
                    source,
                    mod.path ?? "",
                    mod.IsMissingReference));
            }
        }
        else if (!string.IsNullOrWhiteSpace(uv.optionLoc) && File.Exists(uv.optionLoc))
        {
            try
            {
                using var reader = File.OpenText(uv.optionLoc);
                foreach (string id in FileManager.ReadLoadedModNames(reader))
                {
                    if (active.Exists(item => item.LoadId.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
                    string? localPath = TryResolveModDirectory(uv.localDir?.FullName, id, isWorkshop: false);
                    if (localPath is not null)
                    {
                        active.Add(new ActiveModSnapshot(id, id, "Local", localPath, false));
                        continue;
                    }
                    string? workshopPath = TryResolveModDirectory(uv.workshopDir?.FullName, id, isWorkshop: true);
                    if (workshopPath is not null)
                    {
                        active.Add(new ActiveModSnapshot(id, id, "Workshop", workshopPath, false));
                        continue;
                    }
                    active.Add(new ActiveModSnapshot(id, id, "Missing", "", true));
                }
            }
            catch (Exception ex) when (FileManager.IsFileError(ex))
            {
                AppDiagnostics.Log($"Unable to read active mods from options.set: {uv.optionLoc}", ex);
            }
        }

        var detectedRoots = main.ProfileAccounts
            .Select(account => account.ProfileRoot)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new MultiplayerSyncDiagnosticsRequest(
            uv.gameDir?.FullName,
            uv.localDir?.FullName,
            uv.workshopDir?.FullName,
            uv.profileLoc,
            uv.optionLoc,
            main.launcherVars.lm,
            main.launcherVars.showAddModInfo,
            main.launcherVars.runAsAdmin,
            active,
            DetectedProfileRoots: detectedRoots.Length > 0 ? detectedRoots : null);
    }

    private static bool IsWithinDirectory(string? path, string? root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        string normalizedPath = GameProfileResolver.NormalizePath(path);
        string normalizedRoot = GameProfileResolver.NormalizePath(root);
        return normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryResolveModDirectory(string? root, string loadId, bool isWorkshop)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
        string folder = isWorkshop && loadId.StartsWith("mod_", StringComparison.OrdinalIgnoreCase)
            ? loadId[4..]
            : loadId;
        if (string.IsNullOrWhiteSpace(folder)) return null;
        if (isWorkshop && !SteamWorkshopCatalog.IsInstalledWorkshopMod(root, folder)) return null;
        string candidate = Path.Combine(root, folder);
        return Directory.Exists(candidate) ? candidate : null;
    }

    internal static MultiplayerSyncReport Collect(
        MultiplayerSyncDiagnosticsRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string myDocs = request.MyDocumentsPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string localAppData = request.LocalAppDataPath ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var alignment = GameProfileResolver.EvaluateProfileAlignment(request.ProfileRoot, myDocs, localAppData);
        var detectedRoots = request.DetectedProfileRoots?.ToArray() ??
            DetectExistingProfileRoots(request.ProfileRoot, myDocs, localAppData);

        string gameDir = GameProfileResolver.NormalizePath(request.GameDirectory);
        string localModsDir = GameProfileResolver.NormalizePath(request.LocalModsDirectory);
        string workshopModsDir = GameProfileResolver.NormalizePath(request.WorkshopModsDirectory);

        string gameFs = GetDriveFormat(gameDir);
        string localFs = GetDriveFormat(localModsDir);
        string workshopFs = GetDriveFormat(workshopModsDir);

        var activeIds = new HashSet<string>(
            request.ActiveMods.Select(mod => mod.LoadId),
            StringComparer.OrdinalIgnoreCase);

        var duplicates = FindDuplicateLoadIds(localModsDir, workshopModsDir, activeIds, cancellationToken);
        var activeModDiagnostics = new List<ActiveModDiagnostic>(request.ActiveMods.Count);
        foreach (var mod in request.ActiveMods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            activeModDiagnostics.Add(InspectActiveMod(mod, cancellationToken));
        }

        var logSummary = ReadGameLogSummary(request.ProfileRoot, detectedRoots, myDocs, localAppData, cancellationToken);

        return new MultiplayerSyncReport(
            DateTimeOffset.UtcNow,
            AppVersion.Current,
            request.LaunchMethod,
            request.ShowAddModInfo,
            request.RunAsAdmin,
            request.ProcessElevated ?? IsCurrentProcessElevated(),
            gameDir,
            gameFs,
            localModsDir,
            localFs,
            workshopModsDir,
            workshopFs,
            alignment,
            detectedRoots,
            logSummary,
            activeModDiagnostics,
            duplicates);
    }

    internal static bool IsSyncRelevantVfsPath(string? relativeResourcePath)
    {
        string normalized = NormalizeVfsPath(relativeResourcePath);
        if (normalized.Length == 0) return false;

        bool underRoot = false;
        foreach (string root in SyncRoots)
        {
            if (normalized.StartsWith(root, StringComparison.Ordinal))
            {
                underRoot = true;
                break;
            }
        }
        if (!underRoot) return false;

        int slash = normalized.LastIndexOf('/');
        string fileName = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        if (fileName.Length == 0) return false;

        int dot = fileName.LastIndexOf('.');
        if (dot >= 0)
        {
            string ext = fileName[dot..];
            if (ExcludedExtensions.Contains(ext)) return false;
            if (ext.StartsWith(".s_", StringComparison.Ordinal)) return false;
        }
        return true;
    }

    internal static string NormalizeVfsPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string normalized = path.Replace('\\', '/').Trim().TrimStart('/');
        while (normalized.Contains("//", StringComparison.Ordinal))
            normalized = normalized.Replace("//", "/", StringComparison.Ordinal);
        return normalized.ToLowerInvariant();
    }

    // Approximates NTFS $UpCase case-insensitive UTF-16 lexicographical order used by FindFirstFileW.
    internal static int CompareNtfsOrder(string left, string right)
    {
        int len = Math.Min(left.Length, right.Length);
        for (int i = 0; i < len; i++)
        {
            char a = char.ToUpperInvariant(left[i]);
            char b = char.ToUpperInvariant(right[i]);
            if (a != b) return a.CompareTo(b);
        }
        return left.Length.CompareTo(right.Length);
    }

    private sealed record VfsCandidateSource(
        string DisplayName,
        bool IsPak,
        string[] DiskPathSegments);

    internal static ActiveModDiagnostic InspectActiveMod(ActiveModSnapshot mod, CancellationToken cancellationToken = default)
    {
        if (mod.IsMissing || string.IsNullOrWhiteSpace(mod.DirectoryPath) || !Directory.Exists(mod.DirectoryPath))
        {
            return new ActiveModDiagnostic(
                mod.LoadId, mod.DisplayName, mod.SourceKind, mod.DirectoryPath ?? "", true, "Unknown",
                0, 0, 0, [], []);
        }

        string dir = GameProfileResolver.NormalizePath(mod.DirectoryPath);
        string driveFs = GetDriveFormat(dir);
        bool nonNtfs = MultiplayerSyncReport.IsNonNtfs(driveFs);
        string resourceDir = Path.Combine(dir, "resource");
        if (!Directory.Exists(resourceDir))
        {
            return new ActiveModDiagnostic(
                mod.LoadId, mod.DisplayName, mod.SourceKind, dir, false, driveFs,
                0, 0, 0, [], []);
        }

        var paks = new List<ModPakDiagnostic>();
        var vfsSources = new Dictionary<string, List<VfsCandidateSource>>(StringComparer.Ordinal);
        int scannedFiles = 0;

        try
        {
            var stack = new Stack<(string FullPath, string RelativeDir)>();
            stack.Push((resourceDir, ""));
            while (stack.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (currentFull, relDir) = stack.Pop();
                IEnumerable<string> subDirs;
                IEnumerable<string> files;
                try
                {
                    subDirs = Directory.EnumerateDirectories(currentFull);
                    files = Directory.EnumerateFiles(currentFull);
                }
                catch (Exception ex) when (FileManager.IsFileError(ex)) { continue; }

                foreach (string sub in subDirs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(sub);
                    string nextRel = relDir.Length == 0 ? name : relDir + "/" + name;
                    stack.Push((sub, nextRel));
                }

                foreach (string file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++scannedFiles > MaxFilesPerMod) break;

                    string name = Path.GetFileName(file);
                    string relPath = relDir.Length == 0 ? name : relDir + "/" + name;
                    if (name.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
                    {
                        long size = 0;
                        try { size = new FileInfo(file).Length; }
                        catch (Exception ex) when (FileManager.IsFileError(ex)) { }

                        var entries = FileManager.TryReadPakEntries(file, cancellationToken, MaxEntriesPerPak);
                        if (entries is null)
                        {
                            paks.Add(new ModPakDiagnostic(mod.LoadId, "resource/" + relPath, size, null, true));
                            continue;
                        }

                        paks.Add(new ModPakDiagnostic(mod.LoadId, "resource/" + relPath, size, entries.Length, false));
                        string[] pakSegments = SplitSegments(relPath);
                        string pakLabel = "resource/" + relPath;
                        var seenInThisPak = new HashSet<string>(StringComparer.Ordinal);

                        foreach (var entry in entries)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            string combined = relDir.Length == 0 ? entry.FullName : relDir + "/" + entry.FullName;
                            string vfsPath = NormalizeVfsPath(combined);
                            if (!IsSyncRelevantVfsPath(vfsPath) || !seenInThisPak.Add(vfsPath)) continue;
                            AddSource(vfsSources, vfsPath, new VfsCandidateSource(pakLabel, true, pakSegments));
                        }
                    }
                    else
                    {
                        string vfsPath = NormalizeVfsPath(relPath);
                        if (!IsSyncRelevantVfsPath(vfsPath)) continue;
                        AddSource(vfsSources, vfsPath, new VfsCandidateSource("loose:resource/" + relPath, false, SplitSegments(relPath)));
                    }
                }
            }
        }
        catch (Exception ex) when (FileManager.IsFileError(ex))
        {
            AppDiagnostics.Log($"Multiplayer sync scan failed for mod {mod.LoadId}: {dir}", ex);
        }

        paks.Sort((a, b) => CompareNtfsOrder(a.RelativePath, b.RelativePath));

        var collisions = new List<VfsSyncCollision>();
        int pakOverridesLoose = 0;
        foreach (var (vfsPath, list) in vfsSources.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (list.Count < 2) continue;

            var ordered = list.OrderBy(item => item, Comparer<VfsCandidateSource>.Create(CompareMountOrderOnNtfs)).ToArray();
            var winner = ordered[^1];
            bool hasLoose = ordered.Any(item => !item.IsPak);
            bool hasPak = ordered.Any(item => item.IsPak);
            var kind = hasLoose && hasPak ? VfsCollisionKind.LooseVsPak : VfsCollisionKind.PakVsPak;
            bool pakWinsOverLoose = kind == VfsCollisionKind.LooseVsPak && winner.IsPak;
            if (pakWinsOverLoose) pakOverridesLoose++;

            collisions.Add(new VfsSyncCollision(
                mod.LoadId,
                vfsPath,
                kind,
                ordered.Select(item => item.DisplayName).ToArray(),
                winner.DisplayName,
                pakWinsOverLoose,
                nonNtfs));
        }

        return new ActiveModDiagnostic(
            mod.LoadId,
            mod.DisplayName,
            mod.SourceKind,
            dir,
            false,
            driveFs,
            paks.Count,
            collisions.Count,
            pakOverridesLoose,
            paks,
            collisions);
    }

    private static void AddSource(Dictionary<string, List<VfsCandidateSource>> map, string vfsPath, VfsCandidateSource source)
    {
        if (!map.TryGetValue(vfsPath, out var list))
        {
            list = new List<VfsCandidateSource>(2);
            map[vfsPath] = list;
        }
        list.Add(source);
    }

    private static string[] SplitSegments(string relativePath) =>
        relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);

    // Compares two files/archives mounted under resource/ by their first differing directory-entry name,
    // matching VFS::Mount's recursive FindFirstFileW enumeration order on NTFS (later entry wins).
    private static int CompareMountOrderOnNtfs(VfsCandidateSource left, VfsCandidateSource right)
    {
        int min = Math.Min(left.DiskPathSegments.Length, right.DiskPathSegments.Length);
        for (int i = 0; i < min; i++)
        {
            int cmp = CompareNtfsOrder(left.DiskPathSegments[i], right.DiskPathSegments[i]);
            if (cmp != 0) return cmp;
        }
        return left.DiskPathSegments.Length.CompareTo(right.DiskPathSegments.Length);
    }

    internal static GameLogSummary ReadGameLogSummary(
        string? profileRoot,
        IReadOnlyList<string> detectedProfileRoots,
        string? myDocumentsPath = null,
        string? localAppDataPath = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedProfile = GameProfileResolver.NormalizePath(profileRoot);
        string logPath = string.IsNullOrEmpty(normalizedProfile)
            ? ""
            : Path.Combine(normalizedProfile, "log", "game.log");

        bool exists = !string.IsNullOrEmpty(logPath) && File.Exists(logPath);
        DateTimeOffset? lastWrite = null;
        if (exists)
        {
            try { lastWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(logPath), TimeSpan.Zero); }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { }
        }

        // Check whether any other standard/detected profile root has a newer game.log.
        string? newerOtherPath = null;
        DateTimeOffset? newerOtherWrite = null;
        var candidateRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in detectedProfileRoots)
            if (!string.IsNullOrWhiteSpace(root)) candidateRoots.Add(GameProfileResolver.NormalizePath(root));
        foreach (string root in GameProfileResolver.GetOrderedCandidateRoots(myDocumentsPath, localAppDataPath))
            if (!string.IsNullOrWhiteSpace(root)) candidateRoots.Add(GameProfileResolver.NormalizePath(root));

        foreach (string root in candidateRoots)
        {
            if (GameProfileResolver.PathsEqual(root, normalizedProfile)) continue;
            string otherLog = Path.Combine(root, "log", "game.log");
            if (!File.Exists(otherLog)) continue;
            try
            {
                var otherWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(otherLog), TimeSpan.Zero);
                bool isNewerThanSelected = !lastWrite.HasValue || otherWrite > lastWrite.Value;
                bool isNewestOther = !newerOtherWrite.HasValue || otherWrite > newerOtherWrite.Value;
                if (isNewerThanSelected && isNewestOther)
                {
                    newerOtherPath = otherLog;
                    newerOtherWrite = otherWrite;
                }
            }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { }
        }

        if (!exists)
        {
            return new GameLogSummary(
                logPath, false, null, null, newerOtherPath, newerOtherWrite,
                null, null, null, null, null, [], [], [], [], [], 0, []);
        }

        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return ParseGameLog(reader, logPath, lastWrite, newerOtherPath, newerOtherWrite, cancellationToken);
        }
        catch (Exception ex) when (FileManager.IsFileError(ex))
        {
            return new GameLogSummary(
                logPath, true, lastWrite, ex.Message, newerOtherPath, newerOtherWrite,
                null, null, null, null, null, [], [], [], [], [], 0, []);
        }
    }

    internal static GameLogSummary ParseGameLog(
        TextReader reader,
        string logPath,
        DateTimeOffset? lastWriteUtc,
        string? newerOtherLogPath,
        DateTimeOffset? newerOtherLogLastWriteUtc,
        CancellationToken cancellationToken = default)
    {
        string? gameVersion = null;
        string? gameConfigDir = null;
        string? baseDir = null;
        string? rootCrc = null;
        string? mapsCrc = null;
        var appliedMods = new List<AppliedLogMod>();
        var scanningMods = new List<string>();
        var duplicateWarnings = new List<string>();
        var outsideWarnings = new List<string>();
        var outOfSyncLines = new List<string>();
        var mountedZipSample = new List<string>();
        int mountedZipCount = 0;

        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            if (gameVersion is null)
            {
                var versionMatch = GameVersionRegex().Match(line);
                if (versionMatch.Success)
                    gameVersion = versionMatch.Groups[1].Value;
            }

            int configIdx = line.IndexOf("IO: Game config directory:", StringComparison.OrdinalIgnoreCase);
            if (configIdx >= 0)
            {
                gameConfigDir = line[(configIdx + "IO: Game config directory:".Length)..].Trim();
                continue;
            }

            int baseIdx = line.IndexOf("IO: Base directory:", StringComparison.OrdinalIgnoreCase);
            if (baseIdx >= 0)
            {
                baseDir = line[(baseIdx + "IO: Base directory:".Length)..].Trim();
                continue;
            }

            if (line.Contains("Scanning mods in ", StringComparison.OrdinalIgnoreCase))
            {
                if (scanningMods.Count < 16) scanningMods.Add(line);
                continue;
            }

            if (line.Contains("Duplicate mod found", StringComparison.OrdinalIgnoreCase))
            {
                if (duplicateWarnings.Count < 32) duplicateWarnings.Add(line);
                continue;
            }

            if (line.Contains("outside of standard location", StringComparison.OrdinalIgnoreCase))
            {
                if (outsideWarnings.Count < 32) outsideWarnings.Add(line);
                continue;
            }

            var appliedMatch = AppliedModRegex().Match(line);
            if (appliedMatch.Success)
            {
                int syncFlag = int.TryParse(appliedMatch.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
                appliedMods.Add(new AppliedLogMod(appliedMatch.Groups[1].Value, syncFlag));
                continue;
            }

            var crcMatch = StartupCrcRegex().Match(line);
            if (crcMatch.Success)
            {
                rootCrc = crcMatch.Groups[1].Value.ToUpperInvariant();
                mapsCrc = crcMatch.Groups[2].Value.ToUpperInvariant();
                continue;
            }

            if (line.Contains("out of sync", StringComparison.OrdinalIgnoreCase))
            {
                if (outOfSyncLines.Count < 16) outOfSyncLines.Add(line);
                continue;
            }

            if (line.Contains(".pak", StringComparison.OrdinalIgnoreCase) &&
                (line.Contains("mount", StringComparison.OrdinalIgnoreCase) || line.Contains("zip", StringComparison.OrdinalIgnoreCase)) &&
                (line.Contains("mods", StringComparison.OrdinalIgnoreCase) || line.Contains("workshop", StringComparison.OrdinalIgnoreCase)))
            {
                mountedZipCount++;
                if (mountedZipSample.Count < MaxMountedZipSample) mountedZipSample.Add(line);
            }
        }

        return new GameLogSummary(
            logPath, true, lastWriteUtc, null, newerOtherLogPath, newerOtherLogLastWriteUtc,
            gameVersion, gameConfigDir, baseDir, rootCrc, mapsCrc,
            appliedMods, scanningMods, duplicateWarnings, outsideWarnings, outOfSyncLines,
            mountedZipCount, mountedZipSample);
    }

    internal static string FormatReport(MultiplayerSyncReport report)
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine(ReportHeader);
        sb.AppendLine($"GeneratedAtUtc={report.GeneratedAtUtc:O}");
        sb.AppendLine();

        sb.AppendLine("[ENVIRONMENT]");
        sb.AppendLine($"LauncherVersion={report.LauncherVersion}");
        sb.AppendLine($"LaunchMethod={report.LaunchMethod}");
        sb.AppendLine($"ShowAddModInfo={report.ShowAddModInfo}");
        sb.AppendLine($"RunAsAdmin={report.RunAsAdmin}");
        sb.AppendLine($"ProcessElevated={report.ProcessElevated}");
        sb.AppendLine($"GameDirectory={report.GameDirectory}");
        sb.AppendLine($"GameDriveFS={report.GameDriveFormat}");
        sb.AppendLine($"LocalModsDirectory={report.LocalModsDirectory}");
        sb.AppendLine($"LocalModsDriveFS={report.LocalModsDriveFormat}");
        sb.AppendLine($"WorkshopModsDirectory={report.WorkshopModsDirectory}");
        sb.AppendLine($"WorkshopModsDriveFS={report.WorkshopModsDriveFormat}");
        sb.AppendLine($"ProfileRoot={report.ProfileAlignment.SelectedProfileRoot}");
        sb.AppendLine($"ProfileAlignment={report.ProfileAlignment.Kind}");
        sb.AppendLine($"ExpectedGameProfileRoot={report.ProfileAlignment.ExpectedGameProfileRoot}");
        sb.AppendLine($"UsesLocalDataByDefault={report.ProfileAlignment.UsesLocalDataByDefault}");
        sb.AppendLine($"PassUseLocalDataFolder={report.ProfileAlignment.WillPassUseLocalDataFolder}");
        sb.AppendLine($"DetectedProfileRootCount={report.DetectedProfileRoots.Count}");
        for (int i = 0; i < report.DetectedProfileRoots.Count; i++)
            sb.AppendLine($"DetectedProfileRoot[{i + 1}]={report.DetectedProfileRoots[i]}");
        sb.AppendLine();

        sb.AppendLine("[GAME_LOG]");
        var log = report.GameLog;
        sb.AppendLine($"LogPath={log.LogPath}");
        sb.AppendLine($"LogExists={log.Exists}");
        if (log.LastWriteUtc is { } written)
            sb.AppendLine($"LogLastWriteUtc={written:O}");
        if (!string.IsNullOrEmpty(log.ReadError))
            sb.AppendLine($"LogReadError={log.ReadError}");
        if (!string.IsNullOrEmpty(log.NewerOtherLogPath))
            sb.AppendLine($"NewerOtherLog={log.NewerOtherLogPath} ({log.NewerOtherLogLastWriteUtc:O})");
        if (!string.IsNullOrEmpty(log.GameVersion))
            sb.AppendLine($"GameVersion={log.GameVersion}");
        if (!string.IsNullOrEmpty(log.GameConfigDir))
            sb.AppendLine($"GameConfigDir={log.GameConfigDir}");
        if (!string.IsNullOrEmpty(log.BaseDir))
            sb.AppendLine($"BaseDir={log.BaseDir}");
        sb.AppendLine($"RootCRC={log.RootCrc ?? "(not found)"}");
        sb.AppendLine($"MapsCRC={log.MapsCrc ?? "(not found)"}");
        sb.AppendLine($"AppliedModCount={log.AppliedMods.Count}");
        for (int i = 0; i < log.AppliedMods.Count; i++)
            sb.AppendLine($"AppliedMod[{i + 1}]={log.AppliedMods[i].LoadId} (s={log.AppliedMods[i].SyncFlag})");
        foreach (string warning in log.DuplicateModWarnings)
            sb.AppendLine($"LogDuplicateModWarning={warning}");
        foreach (string warning in log.WorkshopOutsideWarnings)
            sb.AppendLine($"LogWorkshopOutsideWarning={warning}");
        foreach (string line in log.OutOfSyncLines)
            sb.AppendLine($"LogOutOfSync={line}");
        sb.AppendLine($"MountedModZipCount={log.MountedModZipCount}");
        for (int i = 0; i < log.MountedModZipSample.Count; i++)
            sb.AppendLine($"MountedModZip[{i + 1}]={log.MountedModZipSample[i]}");
        sb.AppendLine();

        sb.AppendLine("[ACTIVE_MODS]");
        sb.AppendLine($"ActiveModCount={report.ActiveMods.Count}");
        for (int i = 0; i < report.ActiveMods.Count; i++)
        {
            var mod = report.ActiveMods[i];
            string source = mod.IsMissing ? "Missing" : mod.SourceKind;
            sb.AppendLine($"ActiveMod[{i + 1}]={mod.LoadId} | Source={source} | DriveFS={mod.DriveFormat} | Paks={mod.PakCount} | SyncCollisions={mod.SyncCollisionCount}");
        }
        sb.AppendLine($"DuplicateLoadIdCount={report.DuplicateLoadIds.Count}");
        foreach (var dup in report.DuplicateLoadIds)
            sb.AppendLine($"DuplicateLoadId={dup.LoadId} | Active={dup.IsActive} | Paths={string.Join("; ", dup.Directories)}");
        sb.AppendLine();

        sb.AppendLine("[ACTIVE_MOD_PAKS]");
        var allPaks = report.ActiveMods.SelectMany(mod => mod.Paks).ToArray();
        sb.AppendLine($"ActiveModPakCount={allPaks.Length}");
        foreach (var pak in allPaks)
        {
            string entryPart = pak.Unreadable ? "Unreadable" : pak.EntryCount?.ToString(CultureInfo.InvariantCulture) ?? "0";
            sb.AppendLine($"Pak={pak.LoadId} | {pak.RelativePath} | Bytes={pak.SizeBytes} | Entries={entryPart}");
        }
        sb.AppendLine();

        sb.AppendLine("[VFS_COLLISIONS]");
        var allCollisions = report.ActiveMods.SelectMany(mod => mod.Collisions).ToArray();
        sb.AppendLine($"SyncCollisionCount={allCollisions.Length}");
        sb.AppendLine($"PakOverridesLooseCount={report.TotalPakOverridesLoose}");
        int emitted = 0;
        foreach (var collision in allCollisions)
        {
            if (emitted >= MaxCollisionLinesInReport)
            {
                sb.AppendLine($"TruncatedCollisions={allCollisions.Length - emitted}");
                break;
            }
            sb.AppendLine(
                $"Collision={collision.LoadId} | Path={collision.VfsPath} | Kind={collision.Kind} | " +
                $"WinnerNTFS={collision.NtfsWinner} | PakOverridesLoose={collision.PakOverridesLooseOnNtfs} | " +
                $"NonNtfsRisk={collision.NonNtfsRisk} | Sources={string.Join(", ", collision.Sources)}");
            emitted++;
        }

        return sb.ToString().TrimEnd();
    }

    internal static ParsedSyncReport? ParseReport(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        bool sawHeader = false;
        string? launcherVersion = null;
        string? gameVersion = null;
        string? profileAlignment = null;
        bool? passFlag = null;
        string? gameDriveFs = null;
        string? rootCrc = null;
        string? mapsCrc = null;
        var appliedMods = new List<string>();
        var activeMods = new List<ParsedActiveModEntry>();
        var paks = new List<ParsedPakEntry>();
        var duplicates = new List<string>();
        int syncCollisionCount = 0;
        int pakOverridesLooseCount = 0;

        using var reader = new StringReader(text);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("# GOH-MP-SYNC-REPORT", StringComparison.OrdinalIgnoreCase))
            {
                sawHeader = true;
                continue;
            }
            if (line.StartsWith('[') && line.EndsWith(']')) continue;

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();

            if (key.Equals("LauncherVersion", StringComparison.OrdinalIgnoreCase)) launcherVersion = value;
            else if (key.Equals("GameVersion", StringComparison.OrdinalIgnoreCase)) gameVersion = value;
            else if (key.Equals("ProfileAlignment", StringComparison.OrdinalIgnoreCase)) profileAlignment = value;
            else if (key.Equals("PassUseLocalDataFolder", StringComparison.OrdinalIgnoreCase) && bool.TryParse(value, out bool flag)) passFlag = flag;
            else if (key.Equals("GameDriveFS", StringComparison.OrdinalIgnoreCase)) gameDriveFs = value;
            else if (key.Equals("RootCRC", StringComparison.OrdinalIgnoreCase)) rootCrc = NormalizeCrcValue(value);
            else if (key.Equals("MapsCRC", StringComparison.OrdinalIgnoreCase)) mapsCrc = NormalizeCrcValue(value);
            else if (key.Equals("SyncCollisionCount", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sc)) syncCollisionCount = sc;
            else if (key.Equals("PakOverridesLooseCount", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int po)) pakOverridesLooseCount = po;
            else if (key.StartsWith("AppliedMod[", StringComparison.OrdinalIgnoreCase)) appliedMods.Add(value);
            else if (key.StartsWith("ActiveMod[", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseActiveModEntry(value) is { } parsed) activeMods.Add(parsed);
            }
            else if (key.Equals("Pak", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParsePakEntry(value) is { } parsedPak) paks.Add(parsedPak);
            }
            else if (key.Equals("DuplicateLoadId", StringComparison.OrdinalIgnoreCase))
            {
                int pipe = value.IndexOf('|');
                duplicates.Add(pipe >= 0 ? value[..pipe].Trim() : value);
            }
        }

        if (!sawHeader) return null;

        return new ParsedSyncReport(
            launcherVersion, gameVersion, profileAlignment, passFlag, gameDriveFs,
            rootCrc, mapsCrc, appliedMods, activeMods, paks,
            syncCollisionCount, pakOverridesLooseCount, duplicates);
    }

    internal static TeammateComparisonResult CompareWithTeammateReport(
        MultiplayerSyncReport local,
        string? teammateReportText,
        Func<string, string>? getText = null)
    {
        Func<string, string> T = getText ?? LocalizedStrings.Instance.Get;
        var peer = ParseReport(teammateReportText);
        if (peer is null)
            return new TeammateComparisonResult(false, T("MSD_CompareInvalid"), []);

        var items = new List<TeammateComparisonItem>();

        // 1. RootCRC
        string? localRoot = NormalizeCrcValue(local.GameLog.RootCrc);
        string? peerRoot = NormalizeCrcValue(peer.RootCrc);
        if (localRoot is not null && peerRoot is not null)
        {
            bool match = string.Equals(localRoot, peerRoot, StringComparison.OrdinalIgnoreCase);
            items.Add(new(match, false, "RootCRC",
                match ? localRoot : string.Format(T("MSD_ComparePair"), localRoot, peerRoot)));
        }
        else
        {
            items.Add(new(false, true, "RootCRC",
                string.Format(T("MSD_ComparePair"), localRoot ?? T("MSD_MissingValue"), peerRoot ?? T("MSD_MissingValue"))));
        }

        // 2. MapsCRC
        string? localMaps = NormalizeCrcValue(local.GameLog.MapsCrc);
        string? peerMaps = NormalizeCrcValue(peer.MapsCrc);
        if (localMaps is not null && peerMaps is not null)
        {
            bool match = string.Equals(localMaps, peerMaps, StringComparison.OrdinalIgnoreCase);
            items.Add(new(match, false, "MapsCRC",
                match ? localMaps : string.Format(T("MSD_ComparePair"), localMaps, peerMaps)));
        }
        else
        {
            items.Add(new(false, true, "MapsCRC",
                string.Format(T("MSD_ComparePair"), localMaps ?? T("MSD_MissingValue"), peerMaps ?? T("MSD_MissingValue"))));
        }

        // 3. GameVersion (when both logs recorded it)
        if (!string.IsNullOrWhiteSpace(local.GameLog.GameVersion) || !string.IsNullOrWhiteSpace(peer.GameVersion))
        {
            string lv = local.GameLog.GameVersion ?? T("MSD_MissingValue");
            string pv = peer.GameVersion ?? T("MSD_MissingValue");
            bool bothPresent = !string.IsNullOrWhiteSpace(local.GameLog.GameVersion) && !string.IsNullOrWhiteSpace(peer.GameVersion);
            bool match = bothPresent && string.Equals(lv, pv, StringComparison.OrdinalIgnoreCase);
            items.Add(new(match, !bothPresent, T("MSD_CompareGameVersion"),
                match ? lv : string.Format(T("MSD_ComparePair"), lv, pv)));
        }

        // 4. Applied mods in game.log
        var localApplied = local.GameLog.AppliedMods.Select(m => $"{m.LoadId} (s={m.SyncFlag})").ToArray();
        var peerApplied = peer.AppliedMods.ToArray();
        bool appliedMatch = localApplied.SequenceEqual(peerApplied, StringComparer.OrdinalIgnoreCase);
        items.Add(new(appliedMatch, false, T("MSD_CompareAppliedMods"),
            appliedMatch
                ? string.Format(T("MSD_CompareModCountMatch"), localApplied.Length)
                : DescribeSequenceDifference(localApplied, peerApplied, T)));

        // 5. Active mods in options.set (order + source)
        var localActiveIds = local.ActiveMods.Select(m => m.LoadId).ToArray();
        var peerActiveIds = peer.ActiveMods.Select(m => m.LoadId).ToArray();
        bool activeOrderMatch = localActiveIds.SequenceEqual(peerActiveIds, StringComparer.OrdinalIgnoreCase);
        items.Add(new(activeOrderMatch, false, T("MSD_CompareActiveMods"),
            activeOrderMatch
                ? string.Format(T("MSD_CompareModCountMatch"), localActiveIds.Length)
                : DescribeSequenceDifference(localActiveIds, peerActiveIds, T)));

        // Source differences for shared active mods (e.g., Local vs Workshop)
        var peerActiveById = peer.ActiveMods
            .GroupBy(m => m.LoadId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var sourceDiffs = new List<string>();
        foreach (var mod in local.ActiveMods)
        {
            if (!peerActiveById.TryGetValue(mod.LoadId, out var peerMod)) continue;
            string localSource = mod.IsMissing ? "Missing" : mod.SourceKind;
            if (!string.Equals(localSource, peerMod.Source, StringComparison.OrdinalIgnoreCase))
                sourceDiffs.Add($"{mod.LoadId}: {string.Format(T("MSD_ComparePair"), localSource, peerMod.Source)}");
        }
        if (sourceDiffs.Count > 0)
            items.Add(new(false, true, T("MSD_CompareModSources"), string.Join("; ", sourceDiffs)));

        // 6. Active mod .pak comparison (names, byte sizes, entry counts)
        var localPaks = local.ActiveMods.SelectMany(m => m.Paks)
            .ToDictionary(p => $"{p.LoadId}|{p.RelativePath}", p => p, StringComparer.OrdinalIgnoreCase);
        var peerPaks = peer.Paks
            .GroupBy(p => $"{p.LoadId}|{p.RelativePath}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var pakDiffs = new List<string>();
        foreach (string key in localPaks.Keys.Union(peerPaks.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            bool hasLocal = localPaks.TryGetValue(key, out var lp);
            bool hasPeer = peerPaks.TryGetValue(key, out var pp);
            if (hasLocal && !hasPeer)
                pakDiffs.Add(string.Format(T("MSD_CompareOnlyLocal"), key));
            else if (!hasLocal && hasPeer)
                pakDiffs.Add(string.Format(T("MSD_CompareOnlyPeer"), key));
            else if (hasLocal && hasPeer)
            {
                bool sizeDiff = pp!.SizeBytes.HasValue && lp!.SizeBytes != pp.SizeBytes.Value;
                bool entryDiff = lp!.Unreadable != pp.Unreadable || (lp.EntryCount != pp.EntryCount);
                if (sizeDiff || entryDiff)
                {
                    string lDesc = $"{lp.SizeBytes} B / {(lp.Unreadable ? "Unreadable" : lp.EntryCount?.ToString(CultureInfo.InvariantCulture) ?? "?")}";
                    string pDesc = $"{pp.SizeBytes?.ToString(CultureInfo.InvariantCulture) ?? "?"} B / {(pp.Unreadable ? "Unreadable" : pp.EntryCount?.ToString(CultureInfo.InvariantCulture) ?? "?")}";
                    pakDiffs.Add($"{key}: {string.Format(T("MSD_ComparePair"), lDesc, pDesc)}");
                }
            }
        }
        items.Add(new(pakDiffs.Count == 0, false, T("MSD_ComparePaks"),
            pakDiffs.Count == 0
                ? string.Format(T("MSD_ComparePakCountMatch"), localPaks.Count)
                : string.Join("; ", pakDiffs.Take(12)) + (pakDiffs.Count > 12 ? $" (+{pakDiffs.Count - 12})" : "")));

        // 7. Filesystem & collision warnings
        bool fsDiff = !string.IsNullOrWhiteSpace(peer.GameDriveFormat) &&
            !string.Equals(local.GameDriveFormat, peer.GameDriveFormat, StringComparison.OrdinalIgnoreCase);
        bool anyNonNtfs = local.HasNonNtfsDrive ||
            MultiplayerSyncReport.IsNonNtfs(peer.GameDriveFormat) ||
            peer.ActiveMods.Any(m => MultiplayerSyncReport.IsNonNtfs(m.DriveFormat));
        if (fsDiff || anyNonNtfs)
            items.Add(new(false, true, T("MSD_CompareDriveFs"),
                string.Format(T("MSD_ComparePair"), local.GameDriveFormat, peer.GameDriveFormat ?? T("MSD_MissingValue"))));

        if (local.TotalPakOverridesLoose > 0 || peer.PakOverridesLooseCount > 0)
            items.Add(new(false, true, T("MSD_CompareCollisions"),
                string.Format(T("MSD_ComparePair"), local.TotalPakOverridesLoose, peer.PakOverridesLooseCount)));

        return new TeammateComparisonResult(true, null, items);
    }

    private static string DescribeSequenceDifference(string[] local, string[] peer, Func<string, string> T)
    {
        var onlyLocal = local.Except(peer, StringComparer.OrdinalIgnoreCase).ToArray();
        var onlyPeer = peer.Except(local, StringComparer.OrdinalIgnoreCase).ToArray();
        var parts = new List<string>();
        if (onlyLocal.Length > 0) parts.Add(string.Format(T("MSD_CompareOnlyLocal"), string.Join(", ", onlyLocal.Take(8))));
        if (onlyPeer.Length > 0) parts.Add(string.Format(T("MSD_CompareOnlyPeer"), string.Join(", ", onlyPeer.Take(8))));
        if (parts.Count == 0)
            parts.Add(string.Format(T("MSD_CompareOrderDiff"), local.Length));
        return string.Join(" | ", parts);
    }

    private static string? NormalizeCrcValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('(')) return null;
        return value.Trim().ToUpperInvariant();
    }

    private static ParsedActiveModEntry? TryParseActiveModEntry(string value)
    {
        string[] parts = value.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0])) return null;
        string loadId = parts[0];
        string source = "Unknown";
        string driveFs = "Unknown";
        int paks = 0, collisions = 0;
        foreach (string part in parts.Skip(1))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string k = part[..eq].Trim();
            string v = part[(eq + 1)..].Trim();
            if (k.Equals("Source", StringComparison.OrdinalIgnoreCase)) source = v;
            else if (k.Equals("DriveFS", StringComparison.OrdinalIgnoreCase)) driveFs = v;
            else if (k.Equals("Paks", StringComparison.OrdinalIgnoreCase)) int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out paks);
            else if (k.Equals("SyncCollisions", StringComparison.OrdinalIgnoreCase)) int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out collisions);
        }
        return new ParsedActiveModEntry(loadId, source, driveFs, paks, collisions);
    }

    private static ParsedPakEntry? TryParsePakEntry(string value)
    {
        string[] parts = value.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1])) return null;
        long? bytes = null;
        int? entries = null;
        bool unreadable = false;
        foreach (string part in parts.Skip(2))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string k = part[..eq].Trim();
            string v = part[(eq + 1)..].Trim();
            if (k.Equals("Bytes", StringComparison.OrdinalIgnoreCase) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long b))
                bytes = b;
            else if (k.Equals("Entries", StringComparison.OrdinalIgnoreCase))
            {
                if (v.Equals("Unreadable", StringComparison.OrdinalIgnoreCase)) unreadable = true;
                else if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int e)) entries = e;
            }
        }
        return new ParsedPakEntry(parts[0], parts[1], bytes, entries, unreadable);
    }

    private static List<DuplicateLoadIdDiagnostic> FindDuplicateLoadIds(
        string localModsDir,
        string workshopModsDir,
        HashSet<string> activeIds,
        CancellationToken cancellationToken)
    {
        var byId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        AddRoot(localModsDir, isWorkshop: false);
        AddRoot(workshopModsDir, isWorkshop: true);

        return byId
            .Where(pair => pair.Value.Count > 1)
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new DuplicateLoadIdDiagnostic(pair.Key, activeIds.Contains(pair.Key), pair.Value.ToArray()))
            .ToList();

        void AddRoot(string rootPath, bool isWorkshop)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath)) return;
            try
            {
                WorkshopManifestSnapshot workshopManifest = default;
                if (isWorkshop)
                {
                    workshopManifest = SteamWorkshopCatalog.ReadManifest(rootPath);
                    if (workshopManifest.State == WorkshopManifestState.NoneInstalled) return;
                }
                foreach (string child in Directory.EnumerateDirectories(rootPath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(child);
                    if (name.Equals(".gohsms", StringComparison.OrdinalIgnoreCase)) continue;
                    if (isWorkshop &&
                        !SteamWorkshopCatalog.ShouldIncludeWorkshopDirectory(new DirectoryInfo(child), workshopManifest, cancellationToken))
                        continue;
                    string id = isWorkshop ? "mod_" + name : name.ToLowerInvariant();
                    if (!byId.TryGetValue(id, out var list))
                    {
                        list = new List<string>(2);
                        byId[id] = list;
                    }
                    list.Add(child);
                }
            }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { }
        }
    }

    private static string[] DetectExistingProfileRoots(string? selectedRoot, string myDocumentsPath, string localAppDataPath)
    {
        var roots = new List<string>();
        foreach (string candidate in GameProfileResolver.GetOrderedCandidateRoots(myDocumentsPath, localAppDataPath))
        {
            try
            {
                if (FileManager.FindOptionsFiles(candidate).Length > 0 &&
                    !roots.Exists(existing => GameProfileResolver.PathsEqual(existing, candidate)))
                    roots.Add(candidate);
            }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { }
        }
        if (!string.IsNullOrWhiteSpace(selectedRoot) &&
            !roots.Exists(existing => GameProfileResolver.PathsEqual(existing, selectedRoot)))
            roots.Add(GameProfileResolver.NormalizePath(selectedRoot));
        return roots.ToArray();
    }

    internal static string GetDriveFormat(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Unknown";
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrWhiteSpace(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return "Unknown";
            return new DriveInfo(root).DriveFormat;
        }
        catch (Exception ex) when (FileManager.IsFileError(ex) || ex is NotSupportedException)
        {
            return "Unknown";
        }
    }

    private static bool IsCurrentProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
