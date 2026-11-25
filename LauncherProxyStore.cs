using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

internal sealed class LauncherProxyStore(string settingsPath)
{
    private readonly string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "proxy.conf");

    internal LauncherProxySettings Load()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 2048) throw new InvalidDataException();
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Trim() switch
            {
                "system" => LauncherProxySettings.SystemProxy,
                "direct" => LauncherProxySettings.Direct,
                var address => LauncherProxySettings.FromAddress(address) ?? throw new InvalidDataException()
            };
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (FileManager.IsFileError(ex) || ex is InvalidDataException)
        {
            AppDiagnostics.Log("Unable to read launcher proxy settings. Using the Windows proxy settings.");
        }
        return LauncherProxySettings.SystemProxy;
    }

    internal void Save(LauncherProxySettings settings)
    {
        string value = settings.Address?.GetLeftPart(UriPartial.Authority)
            ?? (settings == LauncherProxySettings.Direct ? "direct" : "system");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        FileManager.WriteTextAtomically(path, value, overwrite: true);
    }
}
