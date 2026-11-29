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
                MessageBox.Show(main, string.Format(LocalizedStrings.Instance.Get("U_ModSubscriptionCacheResult"),
                    result.BytesFreed, result.FilesDeleted, result.Failures), i18n.Universal_Notice,
                    MessageBoxButton.OK, result.Failures > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDiagnostics.Log("Mod subscription cache clear: " + ex.GetType().Name);
                MessageBox.Show(main, LocalizedStrings.Instance.Get("U_ModSubscriptionCacheFailed"),
                    i18n.Universal_Notice, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { clearingModCache = false; clearModSubscriptionCache.IsEnabled = true; }
        }
        //private void PreCompileAllShader()
        //{
        //    main.ClearCacheWork();

        //    Launcher.ReplaceFile(main.universalVars.resourceDir);
        //    Launcher.ForceChangeSettings(main.universalVars.optionLoc);

        //    //start game with shader cache build
        //    Process game = Process.Start(main.universalVars.gameDir.GetFiles("call_to_arms.exe")[0].ToString(), "-rebuildshadercache");

        //    main.Hide();
        //    game.WaitForExit();

        //    main.CheckCompileWarning();

        //    main.Show();
        //}
        private void clearShaderCache_Click(object sender, RoutedEventArgs e)
        {
            main.ClearCacheWork();
            main.universalVars.lastCacheHash = "-1";
            main.universalVars.lastShaderHash = "0";
            MessageBox.Show(i18n.U_ClearAllCacheSuccessful, i18n.Universal_Notice, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void restore_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.ExtractFile("GOHShaderModdingSupportLauncher.pak.Ori.shader.lzma", main.universalVars.resourceDir + @"\shader.lzma", 358400);
            main.DecompressFileLZMA(main.universalVars.resourceDir + @"\shader.lzma", main.universalVars.resourceDir + @"\shader.pak");
            File.Delete(main.universalVars.resourceDir + @"\shader.lzma");

            // main.CompressFileLZMA(main.universalVars.resourceDir + @"\shader.pak", main.universalVars.resourceDir + @"\shader.lzma");
            
            MessageBox.Show(i18n.U_RestoreSuccessful, i18n.Universal_Notice, MessageBoxButton.OK, MessageBoxImage.Information);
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
                    MessageBox.Show(main, text.Get("U_LauncherLogMissing"), text.U_OpenLauncherLog, image: MessageBoxImage.Warning);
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

        //gate of hell will only recompile files existed in resource/shader.pak/shader_cache
        //which means this mehod is completely useless for now
        private void precompile_Click(object sender, RoutedEventArgs e)
        {
            //manual check
            //string message = "Compile all Shader Cache is EXTREMELY slow. If you do not know what you are doing please press No.";
            //string title = "Manual Check";
            //MessageBoxButton buttons = MessageBoxButton.YesNo;
            //MessageBoxResult result = MessageBox.Show(message, title, buttons);
            //if (result == MessageBoxResult.No)
            //{
                
            //}
            //else
            //{
            //    PreCompileAllShader();
            //}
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
            if (main.universalVars.workshopDir!=null)
            {
                Process.Start("explorer.exe", main.universalVars.workshopDir.FullName);
            }
            else {
                MessageBox.Show(i18n.U_WorkshopNotExist, i18n.Universal_Warning, MessageBoxButton.OK, MessageBoxImage.Warning);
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
