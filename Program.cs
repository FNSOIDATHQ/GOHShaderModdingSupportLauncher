using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Win32;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.FirstOrDefault() == LauncherDataReset.Command) return LauncherDataReset.FinishAfterExit(args);
        bool diagnosticMode = Array.Exists(args, arg =>
            arg.Equals("--validate-native-bundle", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--self-test-ui", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-workshop-author", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-moddb", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-launcher-update", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-google-translation", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-transmart-translation", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-mymemory-translation", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--check-moddb-images", StringComparison.OrdinalIgnoreCase));
        AppDiagnostics.Initialize();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppDiagnostics.ReportFatal("Unhandled exception", e.ExceptionObject);
        try
        {
            using var session = LauncherDataReset.RegisterSession(FileManager.SettingsPath);
            return RunApplication(args);
        }
        catch (Exception ex)
        {
            if (diagnosticMode)
                AppDiagnostics.Log("Launcher diagnostic failed", ex);
            else AppDiagnostics.ReportFatal("Application startup / run", ex);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApplication(string[] args)
    {
        int workshopCheck = Array.FindIndex(args, arg => arg.Equals("--check-workshop-author", StringComparison.OrdinalIgnoreCase));
        if (workshopCheck >= 0)
            return WorkshopPublishing.SteamWorkshopSession.CheckInstallation(args.ElementAtOrDefault(workshopCheck + 1));
        ModSubscriptions.ModAnonymousTransport.ProxySettings = new LauncherProxyStore(FileManager.SettingsPath).Load();
        if (Array.Exists(args, arg => arg.Equals("--check-launcher-update", StringComparison.OrdinalIgnoreCase)))
            return LauncherUpdateDiagnostics.RunAsync().GetAwaiter().GetResult();
        if (Array.Exists(args, arg => arg.Equals("--check-transmart-translation", StringComparison.OrdinalIgnoreCase)))
            return ModSourceDiagnostics.RunTranslationAsync(ModTranslationProviders.TranSmart).GetAwaiter().GetResult();
        if (Array.Exists(args, arg => arg.Equals("--check-mymemory-translation", StringComparison.OrdinalIgnoreCase)))
            return ModSourceDiagnostics.RunTranslationAsync(ModTranslationProviders.MyMemory).GetAwaiter().GetResult();
        if (Array.Exists(args, arg => arg.Equals("--check-google-translation", StringComparison.OrdinalIgnoreCase)))
            return ModSourceDiagnostics.RunTranslationAsync(ModTranslationProviders.Google).GetAwaiter().GetResult();
        if (Array.Exists(args, arg => arg.Equals("--check-moddb", StringComparison.OrdinalIgnoreCase)))
            return ModSourceDiagnostics.RunAsync().GetAwaiter().GetResult();
        NativeBundle.Initialize();
        if (Array.Exists(args, arg => arg.Equals("--validate-native-bundle", StringComparison.OrdinalIgnoreCase)))
            return NativeBundle.IsEmbedded ? 0 : 2;
        var builder = AppBuilder.Configure<App>().UsePlatformDetect();
        if (Array.Exists(args, arg => arg.Equals("--software-rendering", StringComparison.OrdinalIgnoreCase)))
        {
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Software]
            });
            AppDiagnostics.Log("Software rendering enabled.");
        }
        if (Array.Exists(args, arg => arg.Equals("--self-test-ui", StringComparison.OrdinalIgnoreCase)))
        {
            builder.SetupWithoutStarting();
            return UiSmokeTest.Run();
        }
        if (Array.Exists(args, arg => arg.Equals("--check-moddb-images", StringComparison.OrdinalIgnoreCase)))
        {
            builder.SetupWithoutStarting();
            return ModSourceDiagnostics.RunImagesAsync().GetAwaiter().GetResult();
        }
        return builder.StartWithClassicDesktopLifetime(args);
    }
}
