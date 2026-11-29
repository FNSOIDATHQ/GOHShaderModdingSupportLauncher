using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GOHShaderModdingSupportLauncher.Properties;
using GOHShaderModdingSupportLauncher.ModSubscriptions;


namespace GOHShaderModdingSupportLauncher
{
    public partial class Tools : UserControl
    {
        private MainWindow main;

        private MainWindow.ToolsVars vars;
        private bool clearingModCache;
        private MultiplayerSyncDiagnosticsDialog? syncDiagnosticsDialog;
        public Tools(MainWindow owner)
        {
            main = owner;

            vars = main.toolsVars;

            InitializeComponent();
        }

        private async void clearModSubscriptionCache_Click(object? sender, RoutedEventArgs e)
        {
            if (clearingModCache) return;
            clearingModCache = true; clearModSubscriptionCache.IsEnabled = false;
            try
            {
                var result = await main.SubscriptionRuntime.ClearCachesAsync();
                string summary = string.Format(LocalizedStrings.Instance.Get("U_ModSubscriptionCacheResult"),
                    result.BytesFreed, result.FilesDeleted, result.Failures);
                main.ShowToast(summary, result.Failures > 0 ? UiSeverity.Warning : UiSeverity.Success);
            }
            catch (Exception ex)
            {
                AppDiagnostics.Log("Mod subscription cache clear: " + ex.GetType().Name);
                MessageBox.Show(main, LocalizedStrings.Instance.Get("U_ModSubscriptionCacheFailed"),
                    i18n.Universal_Notice, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { clearingModCache = false; clearModSubscriptionCache.IsEnabled = true; }
        }

        private void clearShaderCache_Click(object sender, RoutedEventArgs e)
        {
            main.ClearCacheWork();
            main.universalVars.lastCacheHash = "-1";
            main.universalVars.lastShaderHash = "0";
            main.ShowToast(i18n.U_ClearAllCacheSuccessful, UiSeverity.Success);
        }

        private void restore_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.ExtractFile("GOHShaderModdingSupportLauncher.pak.Ori.shader.lzma", main.universalVars.resourceDir + @"\shader.lzma", 358400);
            main.DecompressFileLZMA(main.universalVars.resourceDir + @"\shader.lzma", main.universalVars.resourceDir + @"\shader.pak");
            File.Delete(main.universalVars.resourceDir + @"\shader.lzma");

            main.ShowToast(i18n.U_RestoreSuccessful, UiSeverity.Success);
        }

        private void openConfig_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", main.universalVars.configLoc);
        }

        private void OpenLauncherLog_Click(object? sender, RoutedEventArgs e) =>
            OpenLauncherLocation(AppDiagnostics.LogPath, folder: false);

        private void OpenLauncherConfigFolder_Click(object? sender, RoutedEventArgs e) =>
            OpenLauncherLocation(main.LauncherConfigDirectory, folder: true);

        private void OpenLauncherLocation(string? path, bool folder)
        {
            var text = LocalizedStrings.Instance;
            try
            {
                if (folder) Directory.CreateDirectory(path!);
                else if (!File.Exists(path))
                {
                    main.ShowToast(text.Get("U_LauncherLogMissing"), UiSeverity.Warning);
                    return;
                }
                Process.Start(new ProcessStartInfo(path!) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (FileManager.IsFileError(ex) || ex is System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(main, string.Format(text.Get("U_OpenLauncherFailed"), ex.Message),
                    folder ? text.U_OpenLauncherConfigFolder : text.U_OpenLauncherLog, image: MessageBoxImage.Error);
            }
        }

        private async void ResetLauncher_Click(object? sender, RoutedEventArgs e)
        {
            if (!resetLauncher.IsEnabled) return;
            resetLauncher.IsEnabled = false;
            var text = LocalizedStrings.Instance;
            try
            {
                if (await MessageBox.ConfirmAsync(main, text.Get("U_ResetConfirm"), text.U_ResetLauncher) != MessageBoxResult.Yes) return;
                LauncherDataReset.StartAfterExit(main.LauncherConfigDirectory, text.Culture.Name);
                main.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(main, string.Format(text.Get("U_ResetFailed"), ex.Message), text.U_ResetLauncher, image: MessageBoxImage.Error);
            }
            finally { resetLauncher.IsEnabled = true; }
        }

        private void openCacheFolder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", main.universalVars.cacheLoc);
        }

        private void openLogFolder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", main.universalVars.profileLoc + "\\log");
        }

        private void openProfileFolder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", main.universalVars.profileLoc + "\\profiles");
        }

        private void openWorkshopModFolder_Click(object sender, RoutedEventArgs e)
        {
            if (main.universalVars.workshopDir != null)
            {
                Process.Start("explorer.exe", main.universalVars.workshopDir.FullName);
            }
            else
            {
                main.ShowToast(i18n.U_WorkshopNotExist, UiSeverity.Warning);
            }
        }

        private void multiplayerSyncDiagnostics_Click(object? sender, RoutedEventArgs e)
        {
            if (syncDiagnosticsDialog is not null)
            {
                syncDiagnosticsDialog.Activate();
                return;
            }
            var dialog = new MultiplayerSyncDiagnosticsDialog(main);
            syncDiagnosticsDialog = dialog;
            dialog.Closed += (_, _) =>
            {
                if (ReferenceEquals(syncDiagnosticsDialog, dialog))
                    syncDiagnosticsDialog = null;
            };
            dialog.Show(main);
        }
    }
}
