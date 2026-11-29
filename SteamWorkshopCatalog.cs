using System.Globalization;
using System.Text;

namespace GOHShaderModdingSupportLauncher;

internal enum WorkshopManifestState
{
    NotApplicable,
    InstalledSet,
    NoneInstalled,
    UnreadableFallback
}

internal readonly record struct WorkshopManifestSnapshot(
    WorkshopManifestState State,
    HashSet<string>? InstalledIds,
    string? ManifestPath);

/// <summary>
/// Filters Steam Workshop content directories using Steam's appworkshop manifest (when inside a
/// standard Steam library) and ignores empty residual directory skeletons left behind by Steam.
/// </summary>
internal static class SteamWorkshopCatalog
{
    private const long MaxManifestBytes = 16 * 1024 * 1024;
    private const int MaxManifestDepth = 32;
    private const int MaxDirectoryDepth = 64;
    private const int MaxEmptyDirectories = 20_000;

    internal static bool TryGetSteamManifestPaths(
        string? workshopDirectory,
        out string appId,
        out string appManifestPath,
        out string workshopManifestPath)
    {
        appId = "";
        appManifestPath = "";
        workshopManifestPath = "";
        if (string.IsNullOrWhiteSpace(workshopDirectory)) return false;

        try
        {
            var dir = new DirectoryInfo(Path.GetFullPath(workshopDirectory));
            if (!IsNumericItemId(dir.Name)) return false;

            var contentDir = dir.Parent;
            if (contentDir is null || !contentDir.Name.Equals("content", StringComparison.OrdinalIgnoreCase))
                return false;

            var workshopRoot = contentDir.Parent;
            if (workshopRoot is null || !workshopRoot.Name.Equals("workshop", StringComparison.OrdinalIgnoreCase))
                return false;

            var steamAppsDir = workshopRoot.Parent;
            if (steamAppsDir is null || !steamAppsDir.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
                return false;

            appId = dir.Name;
            appManifestPath = Path.Combine(steamAppsDir.FullName, $"appmanifest_{appId}.acf");
            workshopManifestPath = Path.Combine(workshopRoot.FullName, $"appworkshop_{appId}.acf");
            return true;
        }
        catch (Exception ex) when (FileManager.IsFileError(ex) || ex is NotSupportedException)
        {
            return false;
        }
    }

    internal static WorkshopManifestSnapshot ReadManifest(string? workshopDirectory)
    {
        if (!TryGetSteamManifestPaths(workshopDirectory, out string appId, out string appManifestPath, out string workshopManifestPath))
            return new(WorkshopManifestState.NotApplicable, null, null);

        bool manifestExists;
        try
        {
            var attributes = File.GetAttributes(workshopManifestPath);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                AppDiagnostics.Log($"Ignoring non-regular Steam workshop manifest: {workshopManifestPath}");
                return new(WorkshopManifestState.UnreadableFallback, null, workshopManifestPath);
            }
            manifestExists = true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            manifestExists = false;
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            AppDiagnostics.Log($"Unable to inspect Steam workshop manifest: {workshopManifestPath}", ex);
            return new(WorkshopManifestState.UnreadableFallback, null, workshopManifestPath);
        }

        if (!manifestExists)
        {
            try
            {
                var appAttributes = File.GetAttributes(appManifestPath);
                if ((appAttributes & FileAttributes.Directory) == 0)
                    return new(WorkshopManifestState.NoneInstalled, null, workshopManifestPath);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception ex) when (IsReadError(ex))
            {
                AppDiagnostics.Log($"Unable to inspect Steam app manifest: {appManifestPath}", ex);
            }
            return new(WorkshopManifestState.NotApplicable, null, workshopManifestPath);
        }

        try
        {
            if (HasLinkAncestor(new DirectoryInfo(Path.GetDirectoryName(workshopManifestPath)!)))
            {
                AppDiagnostics.Log($"Ignoring Steam workshop manifest behind a reparse point: {workshopManifestPath}");
                return new(WorkshopManifestState.UnreadableFallback, null, workshopManifestPath);
            }

            using var stream = new FileStream(
                workshopManifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxManifestBytes)
            {
                AppDiagnostics.Log($"Steam workshop manifest exceeds size limit: {workshopManifestPath}");
                return new(WorkshopManifestState.UnreadableFallback, null, workshopManifestPath);
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string text = reader.ReadToEnd();
            if (TryParseInstalledItemIds(text, appId, out var installedIds))
                return new(WorkshopManifestState.InstalledSet, installedIds, workshopManifestPath);

            AppDiagnostics.Log($"Unable to parse Steam workshop manifest; falling back to disk scan: {workshopManifestPath}");
            return new(WorkshopManifestState.UnreadableFallback, null, workshopManifestPath);
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            AppDiagnostics.Log($"Unable to read Steam workshop manifest; falling back to disk scan: {workshopManifestPath}", ex);
            return new(WorkshopManifestState.UnreadableFallback, null, workshopManifestPath);
        }
    }

    internal static bool ShouldIncludeWorkshopDirectory(
        DirectoryInfo directory,
        WorkshopManifestSnapshot manifest,
        CancellationToken cancellationToken = default)
    {
        if (directory.Name.Equals(".gohsms", StringComparison.OrdinalIgnoreCase)) return false;

        switch (manifest.State)
        {
            case WorkshopManifestState.NoneInstalled:
                return false;
            case WorkshopManifestState.InstalledSet:
                if (manifest.InstalledIds is null || !manifest.InstalledIds.Contains(directory.Name))
                    return false;
                break;
        }

        return HasAnyFileOrUnreadable(directory, cancellationToken);
    }

    internal static bool IsInstalledWorkshopMod(
        string? workshopDirectory,
        string itemId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(workshopDirectory) || string.IsNullOrWhiteSpace(itemId)) return false;

        var manifest = ReadManifest(workshopDirectory);
        if (manifest.State == WorkshopManifestState.NoneInstalled) return false;
        if (manifest.State == WorkshopManifestState.InstalledSet &&
            (manifest.InstalledIds is null || !manifest.InstalledIds.Contains(itemId)))
            return false;

        try
        {
            var candidate = new DirectoryInfo(Path.Combine(workshopDirectory, itemId));
            if (!candidate.Exists) return false;
            return HasAnyFileOrUnreadable(candidate, cancellationToken);
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            return false;
        }
    }

    internal static bool HasAnyFileOrUnreadable(DirectoryInfo root, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var rootAttrs = File.GetAttributes(root.FullName);
            if ((rootAttrs & FileAttributes.ReparsePoint) != 0) return true;
            if ((rootAttrs & FileAttributes.Directory) == 0) return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            return true;
        }

        var stack = new Stack<(DirectoryInfo Dir, int Depth)>();
        stack.Push((root, 0));
        int visitedDirectories = 0;

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (current, depth) = stack.Pop();
            IEnumerable<FileSystemInfo> children;
            try
            {
                children = current.EnumerateFileSystemInfos();
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
            {
                continue;
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                return true;
            }

            try
            {
                foreach (var item in children)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (item is DirectoryInfo && item.Name.Equals(".gohsms", StringComparison.OrdinalIgnoreCase))
                        continue;

                    FileAttributes attrs;
                    try { attrs = item.Attributes; }
                    catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { continue; }
                    catch (Exception ex) when (IsReadError(ex)) { return true; }

                    if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                    if ((attrs & FileAttributes.Directory) == 0) return true;

                    if (depth >= MaxDirectoryDepth || ++visitedDirectories > MaxEmptyDirectories)
                        return true;
                    stack.Push(((DirectoryInfo)item, depth + 1));
                }
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
            {
                continue;
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TryParseInstalledItemIds(string text, string expectedAppId, out HashSet<string> installedIds)
    {
        installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parser = new VdfParser(text, expectedAppId, installedIds);
        return parser.Parse();
    }

    private static bool IsNumericItemId(string value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) && id != 0;

    private static bool HasLinkAncestor(DirectoryInfo root)
    {
        for (DirectoryInfo? item = root; item is not null; item = item.Parent)
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        return false;
    }

    private static bool IsReadError(Exception ex) => FileManager.IsFileError(ex) || ex is NotSupportedException;

    private sealed class VdfParser(string text, string expectedAppId, HashSet<string> installedIds)
    {
        private enum TokenKind { Open, Close, Text, End, Invalid }
        private readonly record struct Token(TokenKind Kind, string Value);

        private int position;

        public bool Parse()
        {
            var rootKey = Next();
            if (rootKey.Kind != TokenKind.Text || !rootKey.Value.Equals("AppWorkshop", StringComparison.OrdinalIgnoreCase))
                return false;
            if (Next().Kind != TokenKind.Open) return false;

            bool sawAppId = false;
            while (true)
            {
                var key = Next();
                if (key.Kind == TokenKind.Close) break;
                if (key.Kind != TokenKind.Text) return false;

                var value = Next();
                if (value.Kind == TokenKind.Open)
                {
                    if (key.Value.Equals("WorkshopItemsInstalled", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!ReadInstalledBlock(1)) return false;
                    }
                    else
                    {
                        if (!SkipBlock(1)) return false;
                    }
                }
                else if (value.Kind == TokenKind.Text)
                {
                    if (key.Value.Equals("appid", StringComparison.OrdinalIgnoreCase))
                    {
                        sawAppId = true;
                        if (!value.Value.Equals(expectedAppId, StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                }
                else
                {
                    return false;
                }
            }

            return sawAppId && Next().Kind == TokenKind.End;
        }

        private bool ReadInstalledBlock(int depth)
        {
            if (depth > MaxManifestDepth) return false;
            while (true)
            {
                var key = Next();
                if (key.Kind == TokenKind.Close) return true;
                if (key.Kind != TokenKind.Text) return false;

                var value = Next();
                if (value.Kind != TokenKind.Open) return false;

                if (IsNumericItemId(key.Value))
                    installedIds.Add(key.Value);

                if (!SkipBlock(depth + 1)) return false;
            }
        }

        private bool SkipBlock(int depth)
        {
            if (depth > MaxManifestDepth) return false;
            while (true)
            {
                var key = Next();
                if (key.Kind == TokenKind.Close) return true;
                if (key.Kind != TokenKind.Text) return false;

                var value = Next();
                if (value.Kind == TokenKind.Open)
                {
                    if (!SkipBlock(depth + 1)) return false;
                }
                else if (value.Kind != TokenKind.Text)
                {
                    return false;
                }
            }
        }

        private Token Next()
        {
            while (position < text.Length)
            {
                char c = text[position];
                if (char.IsWhiteSpace(c) || c == '\uFEFF') { position++; continue; }
                if (c == '/' && position + 1 < text.Length && text[position + 1] == '/')
                {
                    while (position < text.Length && text[position] != '\n') position++;
                    continue;
                }

                position++;
                if (c == '{') return new(TokenKind.Open, "{");
                if (c == '}') return new(TokenKind.Close, "}");
                if (c == '"')
                {
                    var builder = new StringBuilder();
                    while (position < text.Length)
                    {
                        c = text[position++];
                        if (c == '"') return new(TokenKind.Text, builder.ToString());
                        if (c == '\\' && position < text.Length)
                        {
                            char next = text[position++];
                            builder.Append(next switch
                            {
                                'n' => '\n',
                                't' => '\t',
                                'r' => '\r',
                                _ => next
                            });
                            continue;
                        }
                        builder.Append(c);
                    }
                    return new(TokenKind.Invalid, "");
                }

                int start = position - 1;
                while (position < text.Length &&
                    !char.IsWhiteSpace(text[position]) &&
                    text[position] is not ('{' or '}' or '"') &&
                    !(text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/'))
                {
                    position++;
                }
                return new(TokenKind.Text, text[start..position]);
            }
            return new(TokenKind.End, "");
        }
    }
}
