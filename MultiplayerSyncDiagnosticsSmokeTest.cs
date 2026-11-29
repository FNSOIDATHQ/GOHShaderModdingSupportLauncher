using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace GOHShaderModdingSupportLauncher;

// Part of the shipped offline UI diagnostic; exercises profile resolution, read-only VFS collision detection,
// game.log parsing, teammate report comparison, and the diagnostics window without touching real game files.
internal static class MultiplayerSyncDiagnosticsSmokeTest
{
    internal static void Run(string root)
    {
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Multiplayer sync diagnostics: " + reason);
        }

        VerifyProfileResolver(Require);

        string work = Directory.CreateDirectory(Path.Combine(root, "mp-sync-diag")).FullName;
        string docs = Path.Combine(work, "UserDocs");
        string localAppData = Path.Combine(work, "LocalAppData");
        string profileRoot = GameProfileResolver.GetDocumentsProfileRoot(docs);
        string otherProfileRoot = GameProfileResolver.GetLocalDataProfileRoot(localAppData);
        string gameDir = Directory.CreateDirectory(Path.Combine(work, "Game", "binaries", "x64")).FullName;
        string localModsDir = Directory.CreateDirectory(Path.Combine(work, "Game", "mods")).FullName;
        string workshopDir = Directory.CreateDirectory(Path.Combine(work, "workshop", "400750")).FullName;

        // Mod "alpha": loose files + set.pak (overrides loose set/ on NTFS) + a_base.pak (overridden by loose entity/ on NTFS).
        string alphaDir = Directory.CreateDirectory(Path.Combine(localModsDir, "alpha")).FullName;
        string alphaRes = Directory.CreateDirectory(Path.Combine(alphaDir, "resource")).FullName;
        Directory.CreateDirectory(Path.Combine(alphaRes, "set", "stuff"));
        Directory.CreateDirectory(Path.Combine(alphaRes, "entity"));
        Directory.CreateDirectory(Path.Combine(alphaRes, "shader", "dx10"));
        File.WriteAllText(Path.Combine(alphaRes, "set", "stuff", "rifle.set"), "loose rifle");
        File.WriteAllText(Path.Combine(alphaRes, "set", "readme.txt"), "excluded txt");
        File.WriteAllText(Path.Combine(alphaRes, "entity", "tank.dds"), "excluded dds");
        File.WriteAllText(Path.Combine(alphaRes, "entity", "tank.def"), "loose tank");
        File.WriteAllText(Path.Combine(alphaRes, "shader", "dx10", "custom.fx"), "excluded shader root");

        CreateZip(Path.Combine(alphaRes, "set.pak"),
        [
            ("set/stuff/rifle.set", "pak rifle"),
            ("set/readme.txt", "pak txt"),
            ("entity/tank.dds", "pak dds"),
            ("shader/dx10/custom.fx", "pak shader")
        ]);
        CreateZip(Path.Combine(alphaRes, "a_base.pak"),
        [
            ("entity/tank.def", "pak tank")
        ]);

        // Duplicate Load ID across Local ("mod_777") and Workshop ("777" -> Load ID "mod_777").
        string dupLocal = Directory.CreateDirectory(Path.Combine(localModsDir, "mod_777")).FullName;
        Directory.CreateDirectory(Path.Combine(dupLocal, "resource"));
        Directory.CreateDirectory(Path.Combine(workshopDir, "777", "resource"));
        File.WriteAllText(Path.Combine(workshopDir, "777", "mod.info"), "{mod {name \"Workshop 777\"}}");

        // Empty Workshop residual skeleton ("888") must not count as a duplicate of local "mod_888".
        string nonDupLocal = Directory.CreateDirectory(Path.Combine(localModsDir, "mod_888")).FullName;
        Directory.CreateDirectory(Path.Combine(nonDupLocal, "resource"));
        Directory.CreateDirectory(Path.Combine(workshopDir, "888", "resource"));

        // Selected profile log + newer log in the alternate profile root.
        Directory.CreateDirectory(Path.Combine(profileRoot, "profiles", "12345"));
        string optionsPath = Path.Combine(profileRoot, "profiles", "12345", "options.set");
        File.WriteAllText(optionsPath, "{options\r\n\t{mods\r\n\t\t\"alpha:0\"\r\n\t\t\"mod_777:0\"\r\n\t}\r\n}\r\n");

        string logDir = Directory.CreateDirectory(Path.Combine(profileRoot, "log")).FullName;
        string logPath = Path.Combine(logDir, "game.log");
        File.WriteAllText(logPath, string.Join("\r\n",
        [
            "Call to Arms - Gates of Hell v1.069.0",
            $"IO: Game config directory: {profileRoot}",
            "Scanning mods in mods/",
            "Warning! Duplicate mod found [mod_777], ignoring second.",
            "Mod 'alpha' applied (s=1)",
            "Mod 'mod_777' applied (s=0)",
            "Mounting ZIP mods/alpha/resource/set.pak",
            "STARTUP stage=multiplayer_resources mod_frame=1 workers=4 build_ms=10.00 hash_ms=20.00 wall_ms=30.00 root_crc=DEADBEEF maps_crc=CAFEBABE"
        ]));
        File.SetLastWriteTimeUtc(logPath, new DateTime(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc));

        string otherLogDir = Directory.CreateDirectory(Path.Combine(otherProfileRoot, "log")).FullName;
        string otherLogPath = Path.Combine(otherLogDir, "game.log");
        File.WriteAllText(otherLogPath, "IO: Game config directory: " + otherProfileRoot);
        File.SetLastWriteTimeUtc(otherLogPath, new DateTime(2026, 11, 29, 2, 0, 0, DateTimeKind.Utc));

        var request = new MultiplayerSyncDiagnosticsRequest(
            gameDir,
            localModsDir,
            workshopDir,
            profileRoot,
            optionsPath,
            MainWindow.LauncherVars.LaunchMethod.FileReplace,
            ShowAddModInfo: true,
            RunAsAdmin: true,
            ActiveMods:
            [
                new ActiveModSnapshot("alpha", "Alpha", "Local", alphaDir, false),
                new ActiveModSnapshot("mod_777", "Dup777", "Local", dupLocal, false)
            ],
            MyDocumentsPath: docs,
            LocalAppDataPath: localAppData,
            DetectedProfileRoots: [profileRoot, otherProfileRoot],
            ProcessElevated: false);

        var report = MultiplayerSyncDiagnostics.Collect(request);
        Require(report.ProfileAlignment.Kind == ProfileAlignmentKind.AlignedDocumentsDefault,
            "expected AlignedDocumentsDefault for non-OneDrive Documents profile");
        Require(report.TotalSyncCollisions == 2,
            $"expected 2 sync-relevant collisions (ignoring .txt/.dds/shader), got {report.TotalSyncCollisions}");
        Require(report.TotalPakOverridesLoose == 1,
            $"expected 1 collision where .pak overrides loose on NTFS (set.pak > set/), got {report.TotalPakOverridesLoose}");
        var alphaDiag = report.ActiveMods.Single(m => m.LoadId == "alpha");
        var setCollision = alphaDiag.Collisions.Single(c => c.VfsPath == "set/stuff/rifle.set");
        Require(setCollision.PakOverridesLooseOnNtfs && setCollision.NtfsWinner == "resource/set.pak",
            "set.pak must win over loose set/stuff/rifle.set under NTFS order");
        var entityCollision = alphaDiag.Collisions.Single(c => c.VfsPath == "entity/tank.def");
        Require(!entityCollision.PakOverridesLooseOnNtfs && entityCollision.NtfsWinner == "loose:resource/entity/tank.def",
            "loose entity/tank.def must win over a_base.pak under NTFS order");
        Require(report.DuplicateLoadIds.Any(d => d.LoadId == "mod_777" && d.IsActive),
            "expected duplicate Load ID mod_777 across Local and Workshop");
        Require(!report.DuplicateLoadIds.Any(d => d.LoadId == "mod_888"),
            "empty Workshop residual skeleton must not trigger a duplicate Load ID");
        Require(report.GameLog.RootCrc == "DEADBEEF" && report.GameLog.MapsCrc == "CAFEBABE",
            "expected root_crc/maps_crc parsed from game.log");
        Require(report.GameLog.AppliedMods.Count == 2 && report.GameLog.AppliedMods[0].LoadId == "alpha",
            "expected applied mods in exact order from game.log");
        Require(report.GameLog.NewerOtherLogPath is not null &&
                GameProfileResolver.PathsEqual(report.GameLog.NewerOtherLogPath, otherLogPath),
            "expected newer game.log in alternate profile root to be reported");

        // Report serialization, round-trip parsing, and teammate comparison.
        string formatted = MultiplayerSyncDiagnostics.FormatReport(report);
        Require(formatted.StartsWith(MultiplayerSyncDiagnostics.ReportHeader, StringComparison.Ordinal),
            "formatted report missing header");
        var selfCompare = MultiplayerSyncDiagnostics.CompareWithTeammateReport(report, formatted);
        Require(selfCompare.IsValidReport && selfCompare.DifferenceCount == 0,
            "identical report comparison should report zero differences");

        string tampered = formatted
            .Replace("RootCRC=DEADBEEF", "RootCRC=11223344", StringComparison.Ordinal)
            .Replace("AppliedMod[1]=alpha (s=1)", "AppliedMod[1]=beta (s=1)", StringComparison.Ordinal)
            .Replace("Source=Local | DriveFS=", "Source=Workshop | DriveFS=", StringComparison.Ordinal)
            .Replace("resource/set.pak | Bytes=", "resource/set.pak | Bytes=999999", StringComparison.Ordinal);
        var diffCompare = MultiplayerSyncDiagnostics.CompareWithTeammateReport(report, tampered);
        Require(diffCompare.IsValidReport && diffCompare.DifferenceCount >= 3 && diffCompare.WarningCount >= 1,
            $"expected >=3 diffs and >=1 warning on tampered teammate report, got diffs={diffCompare.DifferenceCount}, warnings={diffCompare.WarningCount}");

        var invalidCompare = MultiplayerSyncDiagnostics.CompareWithTeammateReport(report, "not a report");
        Require(!invalidCompare.IsValidReport, "invalid text must be rejected by teammate comparison");

        // UI dialog smoke check across en-US and zh-CN.
        var originalCulture = LocalizedStrings.Instance.Culture;
        try
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
            var dialog = new MultiplayerSyncDiagnosticsDialog(() => request);
            Pump(dialog.RunScanAsync());
            var reportBox = dialog.GetLogicalDescendants().OfType<TextBox>().Single(b => b.Name == "mpSyncReportBox");
            Require(reportBox.Text?.Contains("RootCRC=DEADBEEF", StringComparison.Ordinal) == true,
                "dialog report box did not display scanned report");
            var uiCompare = dialog.CompareWithText(tampered);
            var compareList = dialog.GetLogicalDescendants().OfType<StackPanel>().Single(p => p.Name == "mpSyncComparisonList");
            var compareSummary = dialog.GetLogicalDescendants().OfType<UiInfoBar>().Single(b => b.Name == "mpSyncCompareSummary");
            Require(uiCompare is { IsValidReport: true } && uiCompare.DifferenceCount >= 3 &&
                    compareList.Children.Count == uiCompare.Items.Count && compareSummary.IsVisible,
                "dialog teammate comparison did not render structured differences");
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("zh-CN"));
            Require(dialog.Title == LocalizedStrings.Instance.Get("MSD_Title") &&
                    dialog.Title?.Contains("联机", StringComparison.Ordinal) == true,
                "dialog title did not update when switching to zh-CN");
            dialog.Close();
        }
        finally
        {
            LocalizedStrings.Instance.SetCulture(originalCulture);
        }
    }

    private static void VerifyProfileResolver(Action<bool, string> require)
    {
        string normalDocs = @"C:\Users\Player\Documents";
        string oneDriveDocs = @"C:\Users\Player\OneDrive\Documents";
        string localAppData = @"C:\Users\Player\AppData\Local";
        string docsRoot = GameProfileResolver.GetDocumentsProfileRoot(normalDocs);
        string oneDriveRoot = GameProfileResolver.GetDocumentsProfileRoot(oneDriveDocs);
        string localRoot = GameProfileResolver.GetLocalDataProfileRoot(localAppData);

        require(!GameProfileResolver.UsesLocalDataByDefault(normalDocs),
            "standard Documents path should not default to LocalAppData");
        require(GameProfileResolver.UsesLocalDataByDefault(oneDriveDocs),
            "OneDrive Documents path should default to LocalAppData");

        var normalOrder = GameProfileResolver.GetOrderedCandidateRoots(normalDocs, localAppData);
        require(normalOrder.Length == 2 && GameProfileResolver.PathsEqual(normalOrder[0], docsRoot),
            "non-OneDrive candidate order must prefer Documents over LocalAppData");

        var oneDriveOrder = GameProfileResolver.GetOrderedCandidateRoots(oneDriveDocs, localAppData);
        require(oneDriveOrder.Length == 2 && GameProfileResolver.PathsEqual(oneDriveOrder[0], localRoot),
            "OneDrive candidate order must prefer LocalAppData over Documents");

        require(GameProfileResolver.BuildLaunchArguments(MainWindow.LauncherVars.LaunchMethod.FileReplace, true, docsRoot, localAppData) == "-showmodinfo",
            "Documents profile should not append -useLocalDataFolder");
        require(GameProfileResolver.BuildLaunchArguments(MainWindow.LauncherVars.LaunchMethod.FileReplace, true, localRoot, localAppData) == "-showmodinfo -useLocalDataFolder",
            "LocalAppData profile must append -useLocalDataFolder");
        require(GameProfileResolver.BuildLaunchArguments(MainWindow.LauncherVars.LaunchMethod.DX101, false, localRoot, localAppData) == "-dx 10.1 -useLocalDataFolder",
            "DX101 with LocalAppData profile must pass both flags");
        require(GameProfileResolver.BuildSafeLaunchArguments(localRoot, localAppData) == "-no_mods -useLocalDataFolder",
            "safe launch with LocalAppData profile must pass -useLocalDataFolder");
        require(GameProfileResolver.BuildSafeLaunchArguments(docsRoot, localAppData) == "-no_mods",
            "safe launch with Documents profile should only pass -no_mods");

        require(GameProfileResolver.EvaluateProfileAlignment(localRoot, normalDocs, localAppData).Kind == ProfileAlignmentKind.AlignedLocalDataWithFlag,
            "LocalAppData selected on non-OneDrive machine should align via -useLocalDataFolder");
        require(GameProfileResolver.EvaluateProfileAlignment(localRoot, oneDriveDocs, localAppData).Kind == ProfileAlignmentKind.AlignedLocalDataDefault,
            "LocalAppData selected on OneDrive machine should be AlignedLocalDataDefault");
        require(GameProfileResolver.EvaluateProfileAlignment(oneDriveRoot, oneDriveDocs, localAppData).Kind == ProfileAlignmentKind.MismatchDocumentsUnderOneDrive,
            "Documents selected under OneDrive must be flagged as mismatch");
        require(GameProfileResolver.EvaluateProfileAlignment(@"D:\CustomProfile", normalDocs, localAppData).Kind == ProfileAlignmentKind.MismatchCustomProfileRoot,
            "custom profile root outside standard locations must be flagged as mismatch");
    }

    private static void CreateZip(string path, (string EntryName, string Content)[] entries)
    {
        using var stream = File.Create(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }

    private static void Pump(Task task)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!task.IsCompleted && !timeout.IsCancellationRequested)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        if (!task.IsCompleted)
            throw new TimeoutException("Multiplayer sync diagnostics smoke test timed out.");
        task.GetAwaiter().GetResult();
    }
}
