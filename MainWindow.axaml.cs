// Copyright 2026 Federation Studio
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Win32;
using GOHShaderModdingSupportLauncher.Properties;
using System.Linq;



namespace GOHShaderModdingSupportLauncher
{
    /// <summary>
    /// Interaction logic for MainWindow.axaml
    /// </summary>
    public partial class MainWindow : Window
    {
        internal sealed record ProfileAccount(string OptionsPath)
        {
            public string ProfileRoot => Directory.GetParent(OptionsPath)!.Parent!.Parent!.FullName;
            public override string ToString() => $"{Directory.GetParent(OptionsPath)!.Name} ({ProfileRoot})";
        }

        internal List<ProfileAccount> ProfileAccounts { get; } = new();
        private string selectedProfileOptions = "";

        private bool HasGetGameRoot, HasGetProfileLoc;
        private bool openSettingsOnStartup;
        private bool settingsOnly;
        internal bool HasGameRoot => HasGetGameRoot;
        internal bool HasProfileLoc => HasGetProfileLoc;
        internal bool PathsReady => HasGetGameRoot && HasGetProfileLoc;
        internal string? ActiveProfileAccountName =>
            string.IsNullOrWhiteSpace(universalVars.optionLoc)
                ? null
                : Directory.GetParent(universalVars.optionLoc)?.Name;
        internal enum PageId { Launcher, ModManager, Converter, Tools, ModSubscriptions, Settings, About, WorkshopPublishing }
        private readonly Dictionary<PageId, UserControl> pages = new();
        private PathSetupGuide? setupGuide;
        private string? availableUpdateTag;
        // UI checks construct every page while keeping all remote services idle.
        internal bool SuppressSubscriptionActivation { get; set; }
        private int subscriptionNoticeCount;
        private bool initialized;
        private readonly string settingsPath;
        internal string LauncherConfigDirectory => Path.GetDirectoryName(Path.GetFullPath(settingsPath))!;
        internal ModAliasStore ModAliases { get; }
        internal LauncherProxyStore ProxyStore { get; }

        //universal vars
        public class UniversalVars
        {
            public DirectoryInfo? gameDir, resourceDir;
            public string profileLoc, cacheLoc, optionLoc;
            public string configLoc;
            public bool NeedRestore, NeedClearCache, NeedRedisplay, NeedCompileWarning, NeedLockModList, NeedAutoLoad, NeedCheckShaderModify, AlwaysConfirm;

            public DirectoryInfo? workshopDir, localDir;
            //option.set name -> mod
            public Dictionary<string, Mod> modDic;
            public List<Mod> modLoaded;
            public bool hasMod;
            //default value of lastShaderHash is 0, means the game is using default shader
            //in this case shader modify check should return true to auto load caches
            public string lastCacheHash, lastShaderHash;
            public UniversalVars()
            {
                profileLoc = "";
                cacheLoc = "";
                optionLoc = "";
                configLoc = "";
                modLoaded = new List<Mod>();
                modDic = new Dictionary<string, Mod>();
                lastCacheHash = "";
                lastShaderHash = "";
            }
        }
        public UniversalVars universalVars;
        //launcher vars
        public class LauncherVars
        {
            public enum LaunchMethod
            {
                FileReplace,
                DX101
            }
            public LaunchMethod lm;
            public bool showAddModInfo;
            public bool runAsAdmin;

            public bool AdminUsed;
        }
        public LauncherVars launcherVars;

        //settings vars
        public class SettingsVars
        {

        }
        public SettingsVars settingsVars;

        //settings vars
        public class ToolsVars
        {

        }
        public ToolsVars toolsVars;

        //mod manager vars
        public class ModManagerVars
        {
            public bool hasMod;
        }
        public ModManagerVars modManagerVars;

        public MainWindow() : this(FileManager.SettingsPath) { }

        internal MainWindow(string settingsPath, bool? showDonationBanner = null)
        {
            this.settingsPath = settingsPath;
            ProxyStore = new LauncherProxyStore(settingsPath);
            modInspector = new ModInspectionService(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "mod-inspection-cache"));
            ShowDonationBannerThisSession = showDonationBanner ?? Random.Shared.Next(4) == 0;
            ModAliases = new ModAliasStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "mod-aliases.json"));
            uiPreferencesStore = new UiPreferencesStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "ui-preferences.json"));
            InterfacePreferences = LoadInterfacePreferences();
            LocalizedStrings.Instance.SetCulture(LoadSavedLanguage(settingsPath));
            AppDiagnostics.Log("Loading main window XAML.");
            InitializeComponent();
            RestoreWindowPlacement();
            universalVars = new UniversalVars();
            launcherVars = new LauncherVars();
            settingsVars = new SettingsVars();
            toolsVars = new ToolsVars();
            modManagerVars = new ModManagerVars();
            UpdateLanguageIndicator();
            languageButton.IsEnabled = false;
            PropertyChanged += (_, change) =>
            {
                if (change.Property == WindowStateProperty)
                {
                    UpdateWindowChrome();
                    TrackWindowState();
                }
                else if (change.Property == OffScreenMarginProperty || change.Property == IsActiveProperty)
                {
                    UpdateWindowChrome();
                }
            };
            PositionChanged += (_, _) => ScheduleWindowPlacementCapture();
            Resized += (_, _) => ScheduleWindowPlacementCapture();
            Closing += (_, _) => CaptureNormalWindowPlacement();
            UpdateWindowChrome();
            UpdateNavigationLayout();
            Opened += OnOpened;
        }

        private static string SettingsSource(string path) =>
            LauncherDataReset.SettingsSource(path, AppContext.BaseDirectory);

        private static CultureInfo LoadSavedLanguage(string path)
        {
            var fallback = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"
                ? CultureInfo.GetCultureInfo("zh-CN")
                : CultureInfo.GetCultureInfo("en-US");
            var source = SettingsSource(path);
            if (!File.Exists(source)) return fallback;

            try
            {
                var lines = FileManager.ReadSettings(source);
                return lines.Length is 14 or 16 or 17 ? CultureInfo.GetCultureInfo(lines[FileManager.LanguageSettingIndex]) : fallback;
            }
            catch (Exception ex) when (FileManager.IsFileError(ex) || ex is FormatException)
            {
                AppDiagnostics.Log($"Ignoring invalid/unreadable language in settings: {source}", ex);
                return fallback;
            }
        }

        internal void ShowToast(string message, UiSeverity severity = UiSeverity.Info,
            string? actionText = null, Action? onAction = null) =>
            toastHost?.Show(message, severity, actionText, onAction);

        private void UpdateWindowChrome()
        {
            if (windowLayout is not null)
                windowLayout.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
            if (titleBarContent is not null)
                titleBarContent.Opacity = IsActive ? 1.0 : 0.72;
            HideDefaultDrawnTitle();
        }

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            base.OnApplyTemplate(e);
            Dispatcher.UIThread.Post(HideDefaultDrawnTitle, DispatcherPriority.Loaded);
        }

        private void HideDefaultDrawnTitle()
        {
            foreach (var decorations in this.GetLogicalDescendants().OfType<WindowDrawnDecorations>())
            {
                // Keep Window.Title for taskbar/Alt+Tab and preserve the standard 3 Windows caption buttons
                // (Minimize/Maximize/Close), while hiding the duplicate drawn title text and extra fullscreen button.
                foreach (var layer in new Control?[] { decorations.Content?.Overlay, decorations.Content?.Underlay }.OfType<Control>())
                {
                    foreach (var text in layer.GetVisualDescendants().OfType<TextBlock>())
                    {
                        if (text.FindAncestorOfType<Button>() is null)
                            text.IsVisible = false;
                    }
                    foreach (var button in layer.GetVisualDescendants().OfType<Button>())
                    {
                        if (button.Name is "PART_FullScreenButton" or "PART_PopoverFullScreenButton")
                            button.IsVisible = false;
                    }
                }
            }
        }

        private void UpdateLanguageIndicator()
        {
            if (languageShortLabel is null) return;
            languageShortLabel.Text = LocalizedStrings.Instance.Culture.Name == "zh-CN" ? "中文" : "EN";
        }

        internal void UpdateTitleBarUpdateBadge(string? tag)
        {
            availableUpdateTag = string.IsNullOrWhiteSpace(tag) ? null : tag;
            if (updateBadgeButton is null || updateBadgeText is null) return;
            if (availableUpdateTag is null)
            {
                updateBadgeButton.IsVisible = false;
                return;
            }
            var t = LocalizedStrings.Instance;
            updateBadgeText.Text = string.Format(t.Get("Nav_UpdateBadge"), availableUpdateTag);
            ToolTip.SetTip(updateBadgeButton, string.Format(t.Get("Nav_UpdateBadgeTip"), availableUpdateTag));
            updateBadgeButton.IsVisible = true;
        }

        internal void OpenEnvironmentSettings()
        {
            if (!PathsReady) ShowPathSetupGuide();
            else OpenSettingsPage();
        }

        private async void UpdateBadgeButton_Click(object? sender, RoutedEventArgs e) =>
            await CheckLauncherUpdateAsync(manual: true);

        internal void OpenSettingsPage() => SelectNavigationPage(PageId.Settings);

        internal void OpenLauncherIfReady()
        {
            if (PathsReady) SelectNavigationPage(PageId.Launcher);
        }

        internal void ShowPathSetupGuide()
        {
            setupGuide ??= new PathSetupGuide(this);
            setupGuide.RefreshState();
            primaryNavigation.SelectedIndex = -1;
            footerNavigation.SelectedIndex = -1;
            if (pageHost.Content is WorkshopPublishingPage previous) previous.Leave();
            pageHost.Content = setupGuide;
        }

        internal void RefreshLauncherSummary()
        {
            if (pages.TryGetValue(PageId.Launcher, out var page) && page is Launcher launcher)
                launcher.RefreshSummary();
        }

        internal async Task RedetectPathsAsync()
        {
            if (!HasGetProfileLoc) GetProfileLoc();
            if (!HasGetGameRoot) await GetGameRootAsync(showToastOnDetect: false);
            if (PathsReady) BeginModRefresh();
            UpdatePathAvailability();
            SaveSettings();
        }

        private async void OnOpened(object? sender, EventArgs e)
        {
            CaptureNormalWindowPlacement();
            HideDefaultDrawnTitle();
            if (initialized) return;
            initialized = true;
            try
            {
                await InitBasicDataAsync();
                languageButton.IsEnabled = true;
                if (!PathsReady) ShowPathSetupGuide();
                else SelectNavigationPage(openSettingsOnStartup ? PageId.Settings : PageId.Launcher);
                AppDiagnostics.Log("Main window rendered.");
                if (!SuppressSubscriptionActivation) StartSubscriptionRuntime();
                _ = CheckLauncherUpdateAsync();
            }
            catch (Exception ex)
            {
                AppDiagnostics.ReportFatal("Main window initialization", ex);
                if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.Shutdown(1);
            }
        }

        private async Task InitBasicDataAsync()
        {
            HasGetGameRoot = false;
            HasGetProfileLoc = false;
            settingsOnly = true;
            primaryNavigation.IsEnabled = false;
            FindNavigationItem(PageId.About).IsEnabled = true;

            AppDiagnostics.Log("Loading settings.");
            LoadConfigFromFile();
            bool usingCachedGamePath = HasGetGameRoot;

            AppDiagnostics.Log("Finding game profiles.");
            GetProfileLoc();

            if (HasGetGameRoot == false)
            {
                AppDiagnostics.Log("Finding game installation.");
                await GetGameRootAsync();
            }

            if (usingCachedGamePath && universalVars.AlwaysConfirm &&
                await MessageBox.ConfirmAsync(this,
                    $"{i18n.S_ConfirmSavedGamePath}\n\n{universalVars.gameDir}",
                    i18n.Main_MaunalCheck) != MessageBoxResult.Yes)
            {
                openSettingsOnStartup = true;
            }

            openSettingsOnStartup |= !PathsReady;
            if (PathsReady) BeginModRefresh();
            UpdatePathAvailability();

            SaveSettings();
            AppDiagnostics.Log("Startup data initialized.");
        }

        internal void LoadConfigFromFile()
        {
            SetDefaultSettings();
            universalVars.configLoc = settingsPath;
            string source = SettingsSource(settingsPath);
            if (!File.Exists(source)) return;

            string[] lines;
            try
            {
                lines = FileManager.ReadSettings(source);
            }
            catch (Exception ex) when (FileManager.IsFileError(ex) || ex is FormatException)
            {
                AppDiagnostics.Log($"Ignoring invalid/unreadable settings: {source}", ex);
                MessageBox.Show(i18n.Main_ErrorReadConfig, i18n.Universal_Warning, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            launcherVars.lm = Enum.Parse<LauncherVars.LaunchMethod>(lines[0]);
            launcherVars.showAddModInfo = bool.Parse(lines[1]);
            launcherVars.runAsAdmin = launcherVars.AdminUsed = bool.Parse(lines[2]);
            universalVars.NeedRestore = bool.Parse(lines[3]);
            universalVars.NeedClearCache = bool.Parse(lines[4]);
            universalVars.NeedRedisplay = bool.Parse(lines[5]);
            universalVars.NeedCompileWarning = bool.Parse(lines[6]);
            universalVars.NeedLockModList = bool.Parse(lines[7]);
            universalVars.AlwaysConfirm = bool.Parse(lines[8]);
            universalVars.NeedAutoLoad = bool.Parse(lines[9]);
            universalVars.NeedCheckShaderModify = bool.Parse(lines[10]);
            universalVars.lastCacheHash = lines[11];
            universalVars.lastShaderHash = lines[12];

            if (lines.Length == 17) selectedProfileOptions = lines[14];
            if (lines.Length is not (15 or 16 or 17)) return;
            int pathIndex = lines.Length - 2;

            try { HasGetGameRoot = TrySetGameDirectory(lines[pathIndex]); }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { AppDiagnostics.Log("Cached game path is unavailable.", ex); }

            try { HasGetProfileLoc = TrySetProfileDirectory(lines[pathIndex + 1]); }
            catch (Exception ex) when (FileManager.IsFileError(ex)) { AppDiagnostics.Log("Cached profile path is unavailable.", ex); }
        }

        private void SetDefaultSettings()
        {
            launcherVars.lm = LauncherVars.LaunchMethod.FileReplace;
            launcherVars.showAddModInfo = true;
            launcherVars.runAsAdmin = true;
            launcherVars.AdminUsed = true;
            universalVars.NeedRedisplay = true;
            universalVars.NeedCompileWarning = true;
            universalVars.NeedCheckShaderModify = true;
            universalVars.lastCacheHash = "-1";
            universalVars.lastShaderHash = "0";
        }

        private bool TrySetGameDirectory(string path)
        {
            if (FileManager.IsGameDirectory(path) == false) return false;

            var game = new DirectoryInfo(path);
            var root = game.Parent!.Parent!;
            var local = new DirectoryInfo(Path.Combine(root.FullName, "mods"));
            var workshop = new DirectoryInfo(
                                    Path.GetFullPath(
                                                Path.Combine(root.FullName, "..", "..", "workshop", "content", WorkshopAppId)
                                                )
                                            );

            Environment.CurrentDirectory = game.FullName;
            universalVars.gameDir = game;
            universalVars.resourceDir = new DirectoryInfo(Path.Combine(root.FullName, "resource"));
            universalVars.localDir = local;
            universalVars.workshopDir = workshop;

            return true;
        }

        private bool TrySetProfileDirectory(string path)
        {
            var accounts = FileManager.FindOptionsFiles(path);
            foreach (var optionsPath in accounts)
                if (!ProfileAccounts.Any(account => string.Equals(account.OptionsPath, optionsPath, StringComparison.OrdinalIgnoreCase)))
                    ProfileAccounts.Add(new ProfileAccount(optionsPath));
            var options = accounts.FirstOrDefault(option => string.Equals(option, selectedProfileOptions, StringComparison.OrdinalIgnoreCase))
                ?? accounts.FirstOrDefault();
            if (options == null) return false;
            ApplyProfileAccount(new ProfileAccount(options));
            return true;
        }

        private void ApplyProfileAccount(ProfileAccount account)
        {
            universalVars.profileLoc = account.ProfileRoot;
            universalVars.cacheLoc = Path.Combine(account.ProfileRoot, "shader_cache");
            universalVars.optionLoc = account.OptionsPath;
            selectedProfileOptions = account.OptionsPath;
        }

        internal bool TrySelectProfileAccount(ProfileAccount account)
        {
            if (!ProfileAccounts.Contains(account) || !File.Exists(account.OptionsPath)) return false;
            ApplyProfileAccount(account);
            HasGetProfileLoc = true;
            OnManualPathChanged();
            SaveSettings();
            return true;
        }

        internal bool TrySetManualGameDirectory(string path)
        {
            if (!TrySetGameDirectory(path)) return false;
            HasGetGameRoot = true;
            OnManualPathChanged();
            SaveSettings();
            return true;
        }
        internal bool TrySetManualProfileDirectory(string path)
        {
            if (!TrySetProfileDirectory(path)) return false;
            HasGetProfileLoc = true;
            OnManualPathChanged();
            SaveSettings();
            return true;
        }

        private void OnManualPathChanged()
        {
            CancelModScan();
            if (PathsReady) BeginModRefresh();
            UpdatePathAvailability();
            RefreshModPage();
            if (!SuppressSubscriptionActivation) ChangeSubscriptionGame();
            if (!SuppressSubscriptionActivation && pages.TryGetValue(PageId.ModSubscriptions, out var page))
                ((ModSubscriptionsPage)page).OnGameChanged();
            if (pages.TryGetValue(PageId.WorkshopPublishing, out var workshop))
                ((WorkshopPublishingPage)workshop).GameChanged();
        }

        internal void UpdatePathAvailability()
        {
            settingsOnly = !PathsReady;
            primaryNavigation.IsEnabled = HasGetGameRoot;
            foreach (var item in primaryNavigation.Items.OfType<ListBoxItem>())
                item.IsEnabled = PathsReady || (HasGetGameRoot && item.Tag as string == nameof(PageId.WorkshopPublishing));
            UpdateNavigationTooltips();
            FindNavigationItem(PageId.About).IsEnabled = true;
            if (settingsOnly &&
                pageHost.Content is not (Settings or About or PathSetupGuide) &&
                !(HasGetGameRoot && pageHost.Content is WorkshopPublishingPage))
            {
                primaryNavigation.SelectedIndex = -1;
                ShowPathSetupGuide();
            }
            if (pages.TryGetValue(PageId.Settings, out var page) && page is Settings settings)
                settings.UpdatePathStatus();
            setupGuide?.RefreshState();
            RefreshLauncherSummary();
        }

        private void UpdateNavigationTooltips()
        {
            if (primaryNavigation is null) return;
            string disabledHint = LocalizedStrings.Instance.Get("Nav_DisabledPathHint");
            foreach (var item in primaryNavigation.Items.OfType<ListBoxItem>())
            {
                if (item.Tag as string is { } tag && tag != nameof(PageId.ModSubscriptions))
                {
                    string baseLabel = LocalizedStrings.Instance.Get("Tab_" + tag);
                    ToolTip.SetTip(item, item.IsEnabled ? baseLabel : $"{baseLabel} · {disabledHint}");
                }
            }
        }

        private void GetProfileLoc()
        {
            var candidates = GameProfileResolver.GetOrderedCandidateRoots();

            string preferred = selectedProfileOptions;
            foreach (string candidate in candidates)
            {
                try
                {
                    foreach (string options in FileManager.FindOptionsFiles(candidate))
                        if (!ProfileAccounts.Any(account => string.Equals(account.OptionsPath, options, StringComparison.OrdinalIgnoreCase)))
                            ProfileAccounts.Add(new ProfileAccount(options));
                }
                catch (Exception ex) when (FileManager.IsFileError(ex))
                {
                    AppDiagnostics.Log($"Unable to inspect profile: {candidate}", ex);
                }
            }
            var selected = ProfileAccounts.FirstOrDefault(account => string.Equals(account.OptionsPath, preferred, StringComparison.OrdinalIgnoreCase))
                ?? ProfileAccounts.FirstOrDefault();
            if (selected != null)
            {
                ApplyProfileAccount(selected);
                HasGetProfileLoc = true;
            }
            else AppDiagnostics.Log("Game profile was not found; manual selection is required.");
        }

        private Task<bool> GetGameRootAsync(bool showToastOnDetect = true)
        {
            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Shortcuts can start in an unrelated working directory
            foreach (var start in new[] {
                AppContext.BaseDirectory
                , Directory.GetCurrentDirectory()
                })
            {
                for (DirectoryInfo? dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    if (dir.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
                    {
                        libraries.Add(dir.FullName);
                    }
                }
            }

            var steamPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[] {
                RegistryHive.CurrentUser
                , RegistryHive.LocalMachine
            })
            {
                foreach (var view in new[] {
                    RegistryView.Registry64
                    , RegistryView.Registry32
                })
                {
                    try
                    {
                        using var registry = RegistryKey.OpenBaseKey(hive, view);
                        using var steam = registry.OpenSubKey(@"SOFTWARE\Valve\Steam");
                        var location = steam?.GetValue(hive == RegistryHive.CurrentUser ? "SteamPath" : "InstallPath") as string;

                        if (string.IsNullOrWhiteSpace(location) == false) steamPaths.Add(location);
                    }
                    catch (Exception ex) when (FileManager.IsFileError(ex))
                    {
                        AppDiagnostics.Log("Unable to read a Steam registry location.", ex);
                    }
                }
            }

            foreach (string steamPath in steamPaths)
            {
                string steamApps = Path.Combine(steamPath, "steamapps");
                libraries.Add(steamApps);
                try
                {
                    string vdf = Path.Combine(steamApps, "libraryfolders.vdf");
                    if (File.Exists(vdf))
                    {
                        foreach (string library in FileManager.ReadLibraryPaths(vdf))
                        {
                            libraries.Add(Path.Combine(library, "steamapps"));
                        }
                    }
                }
                catch (Exception ex) when (FileManager.IsFileError(ex))
                {
                    AppDiagnostics.Log("Unable to read Steam libraries; trying the known locations.", ex);
                }
            }

            foreach (string library in libraries)
            {
                try
                {
                    if (TrySetGameDirectory(Path.Combine(library, "common", "Call to Arms - Gates of Hell", "binaries", "x64")))
                    {
                        HasGetGameRoot = true;
                        break;
                    }
                }
                catch (Exception ex) when (FileManager.IsFileError(ex))
                {
                    AppDiagnostics.Log($"Unable to inspect Steam library: {library}", ex);
                }
            }

            if (HasGetGameRoot == false)
            {
                AppDiagnostics.Log("Game installation was not found; manual selection is required.");
                return Task.FromResult(false);
            }

            if (HasGetProfileLoc) ClearCacheWork();
            if (showToastOnDetect)
                ShowToast(LocalizedStrings.Instance.Get("Setup_AutoDetectedToast"), UiSeverity.Success);
            return Task.FromResult(true);
        }

        public void ClearCacheWork()
        {

            if (Directory.Exists(universalVars.cacheLoc) == true)
            {
                Directory.Delete(universalVars.cacheLoc, true);
            }

        }

        public void CheckCompileWarning()
        {
            using (StreamReader log = File.OpenText(universalVars.profileLoc + @"\log\game.log"))
            {
                while (log.EndOfStream != true)
                {
                    string line;
                    line = log.ReadLine();

                    if (line.IndexOf("compile error:") != -1)
                    {
                        string errorMsg = line + "\n\n";
                        bool hasError = false;
                        while (!string.IsNullOrEmpty(line = log.ReadLine()))
                        {
                            errorMsg += line + "\n\n";
                            if (line.Contains("error") == false)
                            {
                                hasError = true;
                            }
                        }

                        string errorMessage = $"{i18n.Main_ShaderCompileErrorMessage1}\n\n\n\n";
                        errorMessage += errorMsg;

                        if (hasError == true)
                        {
                            MessageBox.Show($"{i18n.Main_ShaderCompileErrorMessage0}\n\n" + errorMessage, i18n.Main_ShaderCompileErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                        else
                        {
                            MessageBox.Show($"{i18n.Main_ShaderCompileErrorMessage2}\n\n" + errorMessage, i18n.Main_ShaderCompileErrorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                        }

                        break;
                    }
                }

                log.Close();
            }
        }

        public void ReadLoadedMods()
        {
            using var options = File.OpenText(universalVars.optionLoc);
            ReadLoadedMods(options);
        }

        private void ReadLoadedMods(TextReader options)
        {
            foreach (string modName in FileManager.ReadLoadedModNames(options))
            {
                var mod = universalVars.modDic.GetValueOrDefault(modName) ??
                    new Mod(modName, "", "", modName, false) { IsMissingReference = true };
                if (mod.hasLoad == false && !universalVars.modLoaded.Any(item => item.folderName == modName))
                {
                    mod.hasLoad = true;
                    universalVars.modLoaded.Add(mod);
                }
            }
        }

        internal void verifyLoadedMods() => RestoreLockedModList(universalVars.modLoaded.ToArray());

        //reference https://juejin.cn/post/6989143365862293534
        public static void ExtractFile(String resource, String path, int batch)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using var source = assembly.GetManifestResourceStream(resource)
                ?? throw new FileNotFoundException($"Embedded resource is missing: {resource}");
            using var output = new FileStream(path, FileMode.Create, FileAccess.Write);
            source.CopyTo(output, batch);
        }

        //reference https://stackoverflow.com/questions/7646328/how-to-use-the-7z-sdk-to-compress-and-decompress-a-file
        public void CompressFileLZMA(string inFile, string outFile)
        {
            SevenZip.Compression.LZMA.Encoder coder = new SevenZip.Compression.LZMA.Encoder();
            using FileStream input = new FileStream(inFile, FileMode.Open);
            using FileStream output = new FileStream(outFile, FileMode.Create);

            // Write the encoder properties
            coder.WriteCoderProperties(output);

            // Write the decompressed file size.
            output.Write(BitConverter.GetBytes(input.Length), 0, 8);

            // Encode the file.
            coder.Code(input, output, input.Length, -1, null);
            output.Flush();
        }

        public void DecompressFileLZMA(string inFile, string outFile)
        {
            SevenZip.Compression.LZMA.Decoder coder = new SevenZip.Compression.LZMA.Decoder();
            using FileStream input = new FileStream(inFile, FileMode.Open);
            using FileStream output = new FileStream(outFile, FileMode.Create);

            // Read the decoder properties
            byte[] properties = new byte[5];
            input.ReadExactly(properties);

            // Read in the decompress file size.
            byte[] fileLengthBytes = new byte[8];
            input.ReadExactly(fileLengthBytes);
            long fileLength = BitConverter.ToInt64(fileLengthBytes, 0);

            coder.SetDecoderProperties(properties);
            coder.Code(input, output, input.Length, fileLength, null);
            output.Flush();
        }

        public void SaveSettings()
        {
            if (
                AppDiagnostics.IsFatal
                || string.IsNullOrWhiteSpace(universalVars.configLoc)
                ) return;

            string saveTarget = universalVars.configLoc;
            try
            {
                var lines = new List<string>{
                    launcherVars.lm.ToString()
                    , launcherVars.showAddModInfo.ToString()
                    , launcherVars.runAsAdmin.ToString()
                    , universalVars.NeedRestore.ToString()
                    , universalVars.NeedClearCache.ToString()
                    , universalVars.NeedRedisplay.ToString()
                    , universalVars.NeedCompileWarning.ToString()
                    , universalVars.NeedLockModList.ToString()
                    , universalVars.AlwaysConfirm.ToString()
                    , universalVars.NeedAutoLoad.ToString()
                    , universalVars.NeedCheckShaderModify.ToString()
                    , FileManager.NormalizeCacheHash(universalVars.lastCacheHash)
                    , FileManager.NormalizeShaderHash(universalVars.lastShaderHash)
                    , LocalizedStrings.Instance.Culture.Name
                };
                lines.Add(selectedProfileOptions);
                lines.Add(HasGetGameRoot ? universalVars.gameDir!.FullName : "");
                lines.Add(HasGetProfileLoc ? universalVars.profileLoc : "");
                FileManager.WriteSettings(saveTarget, lines);
                if (pages.TryGetValue(PageId.Settings, out var page) && page is Settings settings)
                {
                    saveTarget = LocalizedStrings.Instance.S_Proxy;
                    settings.SaveProxyIfChanged();
                }
            }
            catch (Exception ex) when (FileManager.IsFileError(ex))
            {
                AppDiagnostics.Log("Unable to save launcher settings.", ex);
                MessageBox.Show($"{saveTarget}\n\n{ex.Message}", i18n.Universal_Warning, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        internal void SelectLanguage(string code)
        {
            var culture = CultureInfo.GetCultureInfo(code);
            if (LocalizedStrings.Instance.Culture.Name == culture.Name) return;

            LocalizedStrings.Instance.SetCulture(culture);
            UpdateLanguageIndicator();
            if (pages.TryGetValue(PageId.WorkshopPublishing, out var workshop))
                ((WorkshopPublishingPage)workshop).ApplyLanguage();
            UpdateSubscriptionBadge(subscriptionNoticeCount);
            UpdateNavigationLayout();
            UpdateNavigationTooltips();
            UpdateTitleBarUpdateBadge(availableUpdateTag);
            setupGuide?.RefreshState();
            RefreshModOrigins();
            RefreshLauncherSummary();

            SaveSettings();
        }

        private void PrimaryNavigation_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!TryGetPageId(primaryNavigation, out var pageId)) return;
            footerNavigation.SelectedIndex = -1;
            Navigate(pageId);
        }

        private void FooterNavigation_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!TryGetPageId(footerNavigation, out var pageId)) return;
            primaryNavigation.SelectedIndex = -1;
            Navigate(pageId);
        }

        private static bool TryGetPageId(ListBox navigation, out PageId pageId)
        {
            pageId = default;
            return navigation.SelectedItem is ListBoxItem { Tag: string tag } &&
                Enum.TryParse(tag, out pageId) && Enum.IsDefined(pageId);
        }

        private ListBoxItem FindNavigationItem(PageId pageId) =>
            primaryNavigation.Items.Concat(footerNavigation.Items).OfType<ListBoxItem>()
                .Single(item => item.Tag as string == pageId.ToString());

        private void SelectNavigationPage(PageId pageId)
        {
            var item = FindNavigationItem(pageId);
            var navigation = primaryNavigation.Items.Contains(item) ? primaryNavigation : footerNavigation;
            navigation.SelectedItem = item;
        }

        internal void OpenDonationSidebar()
        {
            SelectNavigationPage(PageId.About);
            if (pageHost.Content is About about) about.OpenDonationSidebar();
        }

        internal void UpdateSubscriptionBadge(int count)
        {
            subscriptionNoticeCount = Math.Max(0, count);
            string label = LocalizedStrings.Instance.Tab_ModSubscriptions + (subscriptionNoticeCount > 0 ? $" ({subscriptionNoticeCount})" : "");
            subscriptionNavigationLabel.Text = label;
            var item = FindNavigationItem(PageId.ModSubscriptions);
            string accessibleLabel = label + " · " + LocalizedStrings.Instance.Tab_ModSubscriptionsBeta;
            ToolTip.SetTip(item, accessibleLabel);
            Avalonia.Automation.AutomationProperties.SetName(item, accessibleLabel);
            subscriptionCompactBadge.IsVisible = !mainView.IsPaneOpen && subscriptionNoticeCount > 0;
        }

        private void Navigate(PageId pageId)
        {
            if (settingsOnly && pageId is not (PageId.Settings or PageId.About) &&
                !(pageId == PageId.WorkshopPublishing && HasGetGameRoot))
            {
                primaryNavigation.SelectedIndex = -1;
                SelectNavigationPage(PageId.Settings);
                return;
            }
            if (!pages.TryGetValue(pageId, out var page))
            {
                page = pageId switch
                {
                    PageId.Launcher => new Launcher(this),
                    PageId.ModManager => new ModManager(this),
                    PageId.Converter => new Converter(this),
                    PageId.Tools => new Tools(this),
                    PageId.ModSubscriptions => new ModSubscriptionsPage(this),
                    PageId.WorkshopPublishing => new WorkshopPublishingPage(this, settingsPath),
                    PageId.Settings => new Settings(this),
                    PageId.About => new About(),
                    _ => throw new ArgumentOutOfRangeException(nameof(pageId))
                };
                pages.Add(pageId, page);
            }
            if (pageHost.Content is WorkshopPublishingPage previous && previous != page) previous.Leave();
            pageHost.Content = page;
            if (page is WorkshopPublishingPage workshop) workshop.Enter();
            if (page is Launcher launcher) launcher.RefreshSummary();
            if (page is ModManager manager) { EnsureModsScanned(); manager.RefreshView(); }
            if (!SuppressSubscriptionActivation && !openingInstalledSubscription && page is ModSubscriptionsPage subscriptions) subscriptions.Activate();
        }

        public void RefreshModPage()
        {
            if (pages.TryGetValue(PageId.ModManager, out var page) && page is ModManager manager)
                manager.RefreshView();
            RefreshLauncherSummary();
        }

        //when manually close by user, only store the settings
        private void OnClosed(object sender, EventArgs e)
        {
            SaveWindowPlacement();
            StopLauncherUpdates();
            StopTrackingMods();
            CancelModScan();
            DisposeSubscriptionRuntime();
            if (pages.TryGetValue(PageId.WorkshopPublishing, out var workshop))
                ((WorkshopPublishingPage)workshop).Shutdown();
            if (pages.TryGetValue(PageId.ModSubscriptions, out var page))
                ((ModSubscriptionsPage)page).Dispose();
            SaveSettings();
        }

    }
}
