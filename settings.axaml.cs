using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GOHShaderModdingSupportLauncher.ModSubscriptions;
using GOHShaderModdingSupportLauncher.Properties;


namespace GOHShaderModdingSupportLauncher
{
    public partial class Settings : UserControl
    {
        private MainWindow main;

        private MainWindow.SettingsVars vars;
        private bool updatingLanguage;
        private bool initializingProxy;

        public Settings(MainWindow owner)
        {
            main = owner;

            vars = main.settingsVars;

            InitializeComponent();

            gamePath.Text = main.universalVars.gameDir?.FullName ?? "";

            if (main.universalVars.profileLoc != null)
            {
                gameConfigPath.Text = main.universalVars.profileLoc;
            }

            pathConfirm.IsChecked = main.universalVars.AlwaysConfirm;
            hideDonationBanner.IsChecked = main.InterfacePreferences.HideDonationBanner;
            accelerateLauncherUpdates.IsChecked = main.InterfacePreferences.AccelerateLauncherUpdates;
            rememberWindowPlacement.IsChecked = !main.InterfacePreferences.DisableWindowPlacement;
            clearCache.IsChecked = main.universalVars.NeedClearCache;
            restore.IsChecked = main.universalVars.NeedRestore;
            gameExit.IsChecked = main.universalVars.NeedRedisplay;
            compileWarning.IsChecked = main.universalVars.NeedCompileWarning;
            lockModList.IsChecked = main.universalVars.NeedLockModList;
            autoLoadCache.IsChecked = main.universalVars.NeedAutoLoad;
            refreshCacheWhenModified.IsChecked = main.universalVars.NeedCheckShaderModify;
            SyncLanguageSelector();
            LocalizedStrings.Instance.PropertyChanged += OnLanguageChanged;
            Loaded += (_, _) => UpdatePathIndicators();
            UpdatePathStatus();
            InitializeAliases();
            InitializeProxy();
        }

        private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LocalizedStrings.Nav_Language))
                SyncLanguageSelector();
        }

        private void SyncLanguageSelector()
        {
            updatingLanguage = true;
            try
            {
                interfaceLanguage.SelectedItem = LocalizedStrings.Instance.Culture.Name == "zh-CN"
                    ? langChinese
                    : langEnglish;
            }
            finally { updatingLanguage = false; }
        }

        private void interfaceLanguage_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (updatingLanguage) return;
            if (interfaceLanguage.SelectedItem is ComboBoxItem { Tag: string code })
                main.SelectLanguage(code);
        }

        private LauncherProxySettings? savedProxy;

        private void InitializeProxy()
        {
            initializingProxy = true;
            try
            {
                savedProxy = main.ProxyStore.Load();
                proxyAddress.Text = savedProxy.Address?.GetLeftPart(UriPartial.Authority);
                proxyMode.SelectedItem = savedProxy.Address != null ? customProxy
                    : savedProxy == LauncherProxySettings.Direct ? directProxy : systemProxy;
            }
            finally { initializingProxy = false; }
            UpdateProxyEditor(persistIfValid: false);
        }

        private LauncherProxySettings? ProxyDraft() => proxyMode.SelectedItem == customProxy
            ? LauncherProxySettings.FromAddress(proxyAddress.Text)
            : proxyMode.SelectedItem == directProxy ? LauncherProxySettings.Direct : LauncherProxySettings.SystemProxy;

        private void ProxyDraftChanged(object? sender, RoutedEventArgs e)
        {
            if (savedProxy != null && !initializingProxy) UpdateProxyEditor(persistIfValid: true);
        }

        private void UpdateProxyEditor(bool persistIfValid)
        {
            var draft = ProxyDraft();
            proxyAddress.IsVisible = proxyMode.SelectedItem == customProxy;
            proxyInvalid.IsVisible = draft == null;
            if (persistIfValid && draft != null && draft != savedProxy)
            {
                try
                {
                    main.ProxyStore.Save(draft);
                    savedProxy = draft;
                }
                catch (Exception ex) when (FileManager.IsFileError(ex))
                {
                    AppDiagnostics.Log("Unable to save proxy settings immediately.", ex);
                }
            }
            bool needsRestart = draft != null && draft != ModAnonymousTransport.ProxySettings;
            proxyRestart.IsVisible = needsRestart;
            proxyRestartBanner.IsVisible = needsRestart;
        }

        internal void SaveProxyIfChanged()
        {
            if (ProxyDraft() is not { } draft || draft == savedProxy) return;
            main.ProxyStore.Save(draft);
            savedProxy = draft;
        }

        private bool updatingAccounts;

        internal void UpdatePathStatus()
        {
            pathStatus.IsVisible = !main.PathsReady;
            UpdatePathIndicators();
            updatingAccounts = true;
            try
            {
                profileAccount.ItemsSource = main.ProfileAccounts.ToArray();
                profileAccount.SelectedItem = main.ProfileAccounts.Find(account =>
                    string.Equals(account.OptionsPath, main.universalVars.optionLoc, StringComparison.OrdinalIgnoreCase));
                profileAccount.IsEnabled = main.ProfileAccounts.Count > 0;
                gameConfigPath.Text = main.universalVars.profileLoc;
                gamePath.Text = main.universalVars.gameDir?.FullName ?? "";
            }
            finally { updatingAccounts = false; }
        }

        private void UpdatePathIndicators()
        {
            var okBrush = UiThemeBrushes.Resolve("SemanticSuccessBrush", "#34D399");
            var warnBrush = UiThemeBrushes.Resolve("SemanticWarningBrush", "#FBBF24");

            bool gameReady = main.HasGameRoot && main.universalVars.gameDir is { Exists: true };
            gamePathStatusIcon.Text = gameReady ? "\uE73E" : "\uE7BA";
            gamePathStatusIcon.Foreground = gameReady ? okBrush : warnBrush;

            bool profileReady = main.HasProfileLoc && !string.IsNullOrWhiteSpace(main.universalVars.profileLoc) && Directory.Exists(main.universalVars.profileLoc);
            gameConfigPathStatusIcon.Text = profileReady ? "\uE73E" : "\uE7BA";
            gameConfigPathStatusIcon.Foreground = profileReady ? okBrush : warnBrush;
        }

        private void profileAccount_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (updatingAccounts || profileAccount.SelectedItem is not MainWindow.ProfileAccount account) return;
            if (!main.TrySelectProfileAccount(account)) UpdatePathStatus();
        }

        private void gamePath_TextChanged(object? sender, TextChangedEventArgs e)
        {
            if (!updatingAccounts && gamePathError.IsVisible)
                gamePathError.IsVisible = false;
        }

        private void gamePath_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SetGamePath(gamePath.Text);
                e.Handled = true;
            }
        }

        private void gamePath_LostFocus(object sender, RoutedEventArgs e)
        {
            SetGamePath(gamePath.Text);
        }

        private void SetGamePath(string? path)
        {
            string trimmed = (path ?? "").Trim();
            if (string.Equals(trimmed, main.universalVars.gameDir?.FullName, StringComparison.OrdinalIgnoreCase))
            {
                gamePathError.IsVisible = false;
                return;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(trimmed) && main.TrySetManualGameDirectory(trimmed))
                {
                    gamePath.Text = main.universalVars.gameDir!.FullName;
                    gamePathError.IsVisible = false;
                    UpdatePathIndicators();
                    main.ShowToast(LocalizedStrings.Instance.Get("S_PathSaved"), UiSeverity.Success);
                    return;
                }
            }
            catch (Exception ex) when (FileManager.IsFileError(ex))
            {
                AppDiagnostics.Log("Unable to use selected game directory.", ex);
            }

            gamePathError.Text = i18n.S_InvalidGamePath;
            gamePathError.IsVisible = true;
            UpdatePathIndicators();
        }

        private void gameConfigPath_TextChanged(object? sender, TextChangedEventArgs e)
        {
            if (!updatingAccounts && gameConfigPathError.IsVisible)
                gameConfigPathError.IsVisible = false;
        }

        private void gameConfigPath_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SetGameConfigPath(gameConfigPath.Text);
                e.Handled = true;
            }
        }

        private void gameConfigPath_LostFocus(object sender, RoutedEventArgs e)
        {
            SetGameConfigPath(gameConfigPath.Text);
        }

        private void SetGameConfigPath(string? path)
        {
            string trimmed = (path ?? "").Trim();
            if (string.Equals(trimmed, main.universalVars.profileLoc, StringComparison.OrdinalIgnoreCase))
            {
                gameConfigPathError.IsVisible = false;
                return;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(trimmed) && main.TrySetManualProfileDirectory(trimmed))
                {
                    gameConfigPath.Text = main.universalVars.profileLoc;
                    gameConfigPathError.IsVisible = false;
                    UpdatePathIndicators();
                    main.ShowToast(LocalizedStrings.Instance.Get("S_PathSaved"), UiSeverity.Success);
                    return;
                }
            }
            catch (Exception ex) when (FileManager.IsFileError(ex))
            {
                AppDiagnostics.Log("Unable to use selected game profile directory.", ex);
            }

            gameConfigPathError.Text = i18n.S_InvalidProfilePath;
            gameConfigPathError.IsVisible = true;
            UpdatePathIndicators();
        }

        private async void browseGamePath_Click(object sender, RoutedEventArgs e)
        {
            string? path = await SelectFolderAsync(i18n.S_GamePath);
            if (path == null) return;

            gamePath.Text = path;
            SetGamePath(path);
        }

        private async void browseGameConfigPath_Click(object sender, RoutedEventArgs e)
        {
            string? path = await SelectFolderAsync(i18n.S_GameConfigPath);
            if (path == null) return;

            gameConfigPath.Text = path;
            SetGameConfigPath(path);
        }

        private async Task<string?> SelectFolderAsync(string title)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return null;

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                AllowMultiple = false,
                Title = title
            });
            return folders.Count > 0 ? folders[0].Path.LocalPath : null;
        }

        private void pathConfirm_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.AlwaysConfirm = pathConfirm.IsChecked == true;
        }

        private void hideDonationBanner_Click(object sender, RoutedEventArgs e) =>
            main.SetDonationBannerHidden(hideDonationBanner.IsChecked == true);

        private void accelerateLauncherUpdates_Click(object sender, RoutedEventArgs e) =>
            main.SetUpdateAcceleration(accelerateLauncherUpdates.IsChecked == true);

        private void rememberWindowPlacement_Click(object sender, RoutedEventArgs e) =>
            main.SetRememberWindowPlacement(rememberWindowPlacement.IsChecked == true);

        private void autoLoadCache_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedAutoLoad = autoLoadCache.IsChecked == true;
        }

        private void refreshCacheWhenModified_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedCheckShaderModify = refreshCacheWhenModified.IsChecked == true;
        }

        private void restore_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedRestore = restore.IsChecked == true;
#if DEBUG
            Trace.WriteLine(restore.IsChecked + "  " + main.universalVars.NeedRestore);
#endif
        }

        private void clearCache_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedClearCache = clearCache.IsChecked == true;
#if DEBUG
            Trace.WriteLine(clearCache.IsChecked + "  " + main.universalVars.NeedClearCache);
#endif
        }

        private void gameExit_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedRedisplay = gameExit.IsChecked == true;
        }

        private void compileWarning_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedCompileWarning = compileWarning.IsChecked == true;
        }

        private void lockModList_Click(object sender, RoutedEventArgs e)
        {
            main.universalVars.NeedLockModList = lockModList.IsChecked == true;
        }
    }
}
