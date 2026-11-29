// Copyright 2026 Federation Studio
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GOHShaderModdingSupportLauncher.Properties;


namespace GOHShaderModdingSupportLauncher
{
    public partial class Converter : UserControl
    {
        private readonly MainWindow main;
        private string targetPath = "";
        private bool running;

        public Converter(MainWindow owner)
        {
            main = owner;
            InitializeComponent();
        }

        private void convertPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            targetPath = (convertPath.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                convertPathStatus.IsVisible = false;
                return;
            }
            bool exists = Directory.Exists(targetPath);
            convertPathStatus.IsVisible = true;
            convertPathStatus.Text = LocalizedStrings.Instance.Get(exists ? "C_PathReady" : "C_PathNotFound");
            convertPathStatus.Foreground = UiThemeBrushes.Resolve(
                exists ? "SemanticSuccessBrush" : "SemanticWarningBrush",
                exists ? "#34D399" : "#FBBF24");
        }

        private async void viewPath_Click(object sender, RoutedEventArgs e)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                AllowMultiple = false,
                Title = i18n.C_ViewPath
            });
            if (folders.Count == 0) return;
            targetPath = folders[0].Path.LocalPath;
            convertPath.Text = targetPath;
        }

        private void clearConsole_Click(object? sender, RoutedEventArgs e) => console.Text = "";

        internal static bool EnableEnvInMTLFile(ref string mtl)
        {
            mtl = mtl.Replace("{material simple", "{material bump", StringComparison.Ordinal);

            if (mtl.Contains("{material bump") == true)
            {
                //a special vanilla goh material,or have enabled environment map
                if (mtl.Contains("{height") || mtl.Contains("{lightmap"))
                {
                    return false;
                }

                int lastBracket = mtl.LastIndexOf('}');
                if (lastBracket < 0) return false;
                mtl = mtl.Insert(lastBracket, "\t{height \"$/envmap/env\"}\r\n\t{lightmap \"$/dummyTex/white\"}\r\n\t{parallax_scale 1000}\r\n");
#if DEBUG
                Trace.WriteLine("modified mtl=" + mtl);
#endif
                return true;
            }
            else
            {
                return false;
            }
        }

        private async void enableEnvMaps_Click(object sender, RoutedEventArgs e)
        {
            if (running) return;
            if (string.IsNullOrWhiteSpace(targetPath) || !Directory.Exists(targetPath))
            {
                main.ShowToast(i18n.C_PathNotFound, UiSeverity.Warning);
                return;
            }

            string confirmText = string.Format(LocalizedStrings.Instance.Get("C_ConfirmRun"), targetPath);
            if (await MessageBox.ConfirmAsync(main, confirmText, i18n.C_EnableEnvMaps) != MessageBoxResult.Yes)
                return;

            running = true;
            enableEnvMaps.IsEnabled = false;
            convertPath.IsEnabled = false;
            viewPath.IsEnabled = false;
            convertProgressPanel.IsVisible = true;
            convertProgressBar.IsIndeterminate = true;
            convertProgressBar.Value = 0;
            convertProgressText.Text = LocalizedStrings.Instance.Get("C_ScanningFiles");
            console.Text = "";

            string folder = targetPath;
            string pakLabel0 = i18n.C_PakMtl0;
            string pakLabel1 = i18n.C_PakMtl1;
            string normalLabel = i18n.C_NormalMtl;
            string updatedLabel = i18n.C_MtlUpdated;

            try
            {
                var (updatedCount, logOutput) = await Task.Run(() =>
                {
                    var log = new StringBuilder();
                    int modified = 0;
                    var target = new DirectoryInfo(folder);
                    var paks = target.GetFiles("*.pak", SearchOption.AllDirectories);
                    var looseMtls = target.GetFiles("*.mtl", SearchOption.AllDirectories);
                    int total = Math.Max(1, paks.Length + looseMtls.Length);
                    int processed = 0;

                    void Report(string itemName)
                    {
                        processed++;
                        int current = processed;
                        Dispatcher.UIThread.Post(() =>
                        {
                            convertProgressBar.IsIndeterminate = false;
                            convertProgressBar.Maximum = total;
                            convertProgressBar.Value = current;
                            convertProgressText.Text = string.Format(LocalizedStrings.Instance.Get("C_ProgressStatus"), current, total, itemName);
                        });
                    }

                    foreach (var obj in paks)
                    {
                        Report(obj.Name);
                        using var curPak = ZipFile.Open(obj.FullName, ZipArchiveMode.Update);
                        var mtls = new Dictionary<string, string>();
                        foreach (var file in curPak.Entries)
                        {
                            if (file.Name.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase))
                            {
                                using var reader = new StreamReader(file.Open());
                                string mtl = reader.ReadToEnd();
                                if (EnableEnvInMTLFile(ref mtl))
                                {
                                    log.AppendLine($"[{DateTime.Now}] {pakLabel0} {obj.Name} {pakLabel1} {file.FullName} {updatedLabel}");
                                    mtls[file.FullName] = mtl;
                                    modified++;
                                }
                            }
                        }

                        foreach (var mtl in mtls)
                        {
                            var ori = curPak.GetEntry(mtl.Key);
                            ori?.Delete();
                            using var writer = new StreamWriter(curPak.CreateEntry(mtl.Key).Open());
                            writer.Write(mtl.Value);
                        }
                    }

                    foreach (var file in looseMtls)
                    {
                        Report(file.Name);
                        string mtl = File.ReadAllText(file.FullName);
                        if (EnableEnvInMTLFile(ref mtl))
                        {
                            log.AppendLine($"[{DateTime.Now}] {normalLabel} {file.FullName} {updatedLabel}");
                            File.WriteAllText(file.FullName, mtl);
                            modified++;
                        }
                    }

                    return (modified, log.ToString());
                });

                console.Text = string.IsNullOrEmpty(logOutput)
                    ? LocalizedStrings.Instance.Get("C_NoFilesModified")
                    : logOutput;
                main.ShowToast(string.Format(LocalizedStrings.Instance.Get("C_CompleteToast"), updatedCount), UiSeverity.Success);
            }
            catch (Exception ex) when (FileManager.IsFileError(ex) || ex is InvalidDataException)
            {
                AppDiagnostics.Log("Material environment map conversion failed.", ex);
                MessageBox.Show(main, string.Format(LocalizedStrings.Instance.Get("C_ConvertFailed"), ex.Message),
                    i18n.Universal_Warning, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                running = false;
                enableEnvMaps.IsEnabled = true;
                convertPath.IsEnabled = true;
                viewPath.IsEnabled = true;
                convertProgressPanel.IsVisible = false;
            }
        }
    }
}
