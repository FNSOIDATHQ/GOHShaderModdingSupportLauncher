using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GOHShaderModdingSupportLauncher.Properties;


namespace GOHShaderModdingSupportLauncher
{
    public partial class ModManager : UserControl
    {
        private MainWindow main;
        private MainWindow.ModManagerVars vars;
        private bool hasInit = false;
        private readonly ObservableCollection<Mod> loadedItems = new();
        private readonly ObservableCollection<Mod> unloadedItems = new();
        private readonly DataGridCollectionView loadedView;
        private readonly DataGridCollectionView unloadedView;

        private sealed class ModSortComparer(Func<Mod, Mod, int> compare) : IComparer
        {
            public int Compare(object? x, object? y) => compare((Mod)x!, (Mod)y!);
        }

        //user can not select one row in two data grids
        private struct SelectedRow
        {
            public string dataGrid;
            public List<Mod> mods;

            public SelectedRow(string dg, List<Mod> m)
            {
                dataGrid = dg;
                mods = m;
            }
        }
        private SelectedRow selectedRow;

        public ModManager(MainWindow owner)
        {
            main = owner;

            vars = main.modManagerVars;

            InitializeComponent();
            InitializeLocalPreview();
            InitializeSelectedModMenu();
            loadedView = new DataGridCollectionView(loadedItems);
            unloadedView = new DataGridCollectionView(unloadedItems);
            unloadedMods.Columns[0].CustomSortComparer = new ModSortComparer(
                (left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.DisplayName, right.DisplayName));
            unloadedMods.Columns[1].CustomSortComparer = new ModSortComparer(
                (left, right) => left.SourceSortKey.CompareTo(right.SourceSortKey));
            unloadedMods.Columns[2].CustomSortComparer = new ModSortComparer(
                (left, right) => left.FeatureSortKey.CompareTo(right.FeatureSortKey));
            loadedMods.ItemsSource = loadedView;
            unloadedMods.ItemsSource = unloadedView;
            loadedMods.AddHandler(InputElement.PointerPressedEvent, loadedMods_PointerPressed,
                RoutingStrategies.Tunnel, handledEventsToo: true);
            Unloaded += Page_Unloaded;
            DragDrop.SetAllowDrop(loadedMods, true);
            DragDrop.AddDragOverHandler(loadedMods, loadedMods_DragOver);
            DragDrop.AddDragLeaveHandler(loadedMods, loadedMods_DragLeave);
            DragDrop.AddDropHandler(loadedMods, loadedMods_Drop);

            main.EnsureModsScanned();
            UpdateUI();
            main.ModInspectionChanged += InspectionUpdated;
            unloadedMods.Columns[0].Sort(ListSortDirection.Ascending);
            main.ModAliases.Changed += RefreshAliases;
            main.ModOriginsChanged += RefreshModViews;
            LocalizedStrings.Instance.PropertyChanged += OnLanguageChanged;

            hasInit = true;
        }

        private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LocalizedStrings.M_Available))
            {
                UpdateCountsAndSearchUi();
                UpdateSelectedModActions();
            }
        }

        private void InitializeSelectedModMenu()
        {
            var menu = new ContextMenu();
            foreach (var button in selectedModActions.Children.OfType<Button>())
            {
                var item = new MenuItem();
                item.Bind(MenuItem.HeaderProperty, button.GetObservable(ContentControl.ContentProperty));
                item.Bind(IsVisibleProperty, button.GetObservable(IsVisibleProperty));
                item.Bind(IsEnabledProperty, button.GetObservable(IsEnabledProperty));
                item.Click += (_, _) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                menu.Items.Add(item);
            }

            foreach (var grid in new[] { loadedMods, unloadedMods })
            {
                grid.ContextRequested += ModGrid_ContextRequested;
                grid.ContextMenu = menu;
            }
        }

        private void ModGrid_ContextRequested(object? sender, ContextRequestedEventArgs e)
        {
            if (sender is not DataGrid grid) return;
            if (e.TryGetPosition(null, out _))
            {
                if (RowItem(e.Source) is not { } mod)
                {
                    e.Handled = true;
                    return;
                }
                if (!grid.SelectedItems.Contains(mod)) grid.SelectedItem = mod;
            }
            e.Handled = grid.SelectedItems.Count == 0;
        }

        private void UpdateUI()
        {
            foreach (var mod in main.universalVars.modDic.Values.Concat(main.universalVars.modLoaded).Distinct()) main.ModAliases.Apply(mod);
            loadedItems.Clear();
            unloadedItems.Clear();
            foreach (var mod in main.universalVars.modDic.Values)
            {
                if (mod.hasLoad == true)
                {
                    //do nothing, because we must maintain order of loaded mods
                }
                else
                {
                    mod.SetLoadOrderIndex(0);
                    unloadedItems.Add(mod);
                }
            }

            int order = 1;
            foreach (var mod in main.universalVars.modLoaded)
            {
                mod.SetLoadOrderIndex(order++);
                loadedItems.Add(mod);
            }

            vars.hasMod = loadedItems.Count != 0 || unloadedItems.Count != 0;
            if (loadedView.Count != 0)
            {
                loadedMods.SelectedIndex = 0;
                selectedRow = new SelectedRow("loadedMods", loadedMods.SelectedItems.Cast<Mod>().ToList());
            }
            else if (unloadedView.Count != 0)
            {
                unloadedMods.SelectedIndex = 0;
                selectedRow = new SelectedRow("unloadedMods", unloadedMods.SelectedItems.Cast<Mod>().ToList());
            }
            else
            {
                selectedRow = new SelectedRow("", new List<Mod>());
            }
            UpdateCountsAndSearchUi();
            UpdateSelectedModActions();
        }

        private void UpdateCountsAndSearchUi()
        {
            string query = (modSearch.Text ?? "").Trim();
            bool filtering = query.Length > 0;
            clearModSearch.IsVisible = !string.IsNullOrEmpty(modSearch.Text);
            availableCountText.Text = filtering
                ? $"{unloadedView.Count} / {unloadedItems.Count}"
                : unloadedItems.Count.ToString();
            loadedCountText.Text = filtering
                ? $"{loadedView.Count} / {loadedItems.Count}"
                : loadedItems.Count.ToString();
            if (filtering)
            {
                int matches = unloadedView.Count + loadedView.Count;
                int total = unloadedItems.Count + loadedItems.Count;
                modSearchCount.Text = string.Format(LocalizedStrings.Instance.Get("M_SearchMatches"), matches, total);
                modSearchCount.IsVisible = true;
            }
            else
            {
                modSearchCount.IsVisible = false;
            }
        }

        private void clearModSearch_Click(object? sender, RoutedEventArgs e)
        {
            modSearch.Text = "";
            modSearch.Focus();
        }

        private void modSearch_TextChanging(object? sender, TextChangingEventArgs e)
        {
            if (!hasInit) return;
            var terms = (modSearch.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            Func<object, bool>? filter = terms.Length == 0 ? null : item => item is Mod mod &&
                terms.All(term => mod.DisplayName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                    mod.HasAlias && mod.name.Contains(term, StringComparison.CurrentCultureIgnoreCase));
            RefreshModViews(() =>
            {
                loadedView.Filter = filter;
                unloadedView.Filter = filter;
            });
            UpdateCountsAndSearchUi();
        }

        private void RefreshModViews()
        {
            if (!hasInit) return;
            var scroll = unloadedMods.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            var offset = scroll?.Offset;
            RefreshModViews(() =>
            {
                unloadedView.Refresh();
                if (loadedView.Filter is not null) loadedView.Refresh();
            });
            UpdateCountsAndSearchUi();
            if (offset is { } position && scroll is not null) scroll.Offset = position;
        }

        private void RefreshModViews(Action refresh)
        {
            var selected = selectedRow.mods.Select(mod => mod.DiscoveryId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string grid = selectedRow.dataGrid;
            isSyncingSelection = true;
            try { refresh(); }
            finally { isSyncingSelection = false; }
            RestoreSelection(grid, selected, clearIfMissing: true);
        }

        private void CommitLoadedMods(List<Mod> mods, bool validateAll = false, string? expectedOptions = null)
        {
            var enabled = main.universalVars.modLoaded.Select(mod => mod.DiscoveryId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ModActivationGuard.RequireRegular(validateAll ? mods : mods.Where(mod => !enabled.Contains(mod.DiscoveryId)));
            if (!FileManager.TryWriteLoadedMods(main.universalVars.optionLoc, mods, expectedOptions)) throw new OperationCanceledException();
            main.ModListWritten();
            foreach (var mod in main.universalVars.modDic.Values) mod.hasLoad = false;
            foreach (var mod in mods) mod.hasLoad = true;
            main.universalVars.modLoaded = mods;
            UpdateUI();
        }

        private async void loadMod_Click(object sender, RoutedEventArgs e)
        {
            var selected = unloadedMods.SelectedItems.Cast<Mod>().ToList();
            if (selected.Count == 0)
            {
                if (loadedMods.SelectedItems.Count == 0)
                    main.ShowToast(i18n.M_NoModSelected, UiSeverity.Info);
                return;
            }
            try { PendingActivation = ActivateModsAsync(selected); await PendingActivation; }
            catch (ModActivationRejectedException ex) { main.ShowModActivationFailure(ex); }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (IsPresetError(ex)) { ShowPresetError(ex); }
        }

        private void unloadMod_Click(object sender, RoutedEventArgs e)
        {
            var selected = loadedMods.SelectedItems.Cast<Mod>().ToList();
            if (selected.Count == 0)
            {
                if (unloadedMods.SelectedItems.Count == 0)
                    main.ShowToast(i18n.M_NoModSelected, UiSeverity.Info);
                return;
            }
            try { CommitLoadedMods(loadedItems.Except(selected).ToList()); }
            catch (Exception ex) when (IsPresetError(ex)) { ShowPresetError(ex); }
        }

        private void unloadedMods_DoubleTapped(object? sender, TappedEventArgs e)
        {
            if (RowItem(e.Source) is not { } mod) return;
            unloadedMods.SelectedItem = mod;
            loadMod_Click(loadMod, new RoutedEventArgs(Button.ClickEvent));
        }

        private void loadedMods_DoubleTapped(object? sender, TappedEventArgs e)
        {
            if (RowItem(e.Source) is not { } mod) return;
            loadedMods.SelectedItem = mod;
            unloadMod_Click(unloadMod, new RoutedEventArgs(Button.ClickEvent));
        }

        private void loadedMods_KeyDown(object? sender, KeyEventArgs e)
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
            if (e.Key == Key.Up)
            {
                MoveSelectedLoadedMods(-1);
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                MoveSelectedLoadedMods(1);
                e.Handled = true;
            }
        }

        private void moveModUp_Click(object? sender, RoutedEventArgs e) => MoveSelectedLoadedMods(-1);

        private void moveModDown_Click(object? sender, RoutedEventArgs e) => MoveSelectedLoadedMods(1);

        internal bool MoveSelectedLoadedMods(int delta)
        {
            if (delta == 0) return false;
            var selected = loadedMods.SelectedItems.Cast<Mod>().ToHashSet();
            if (selected.Count == 0) return false;

            var next = loadedItems.ToList();
            bool moved = false;
            if (delta < 0)
            {
                for (int i = 1; i < next.Count; i++)
                {
                    if (selected.Contains(next[i]) && !selected.Contains(next[i - 1]))
                    {
                        (next[i - 1], next[i]) = (next[i], next[i - 1]);
                        moved = true;
                    }
                }
            }
            else
            {
                for (int i = next.Count - 2; i >= 0; i--)
                {
                    if (selected.Contains(next[i]) && !selected.Contains(next[i + 1]))
                    {
                        (next[i + 1], next[i]) = (next[i], next[i + 1]);
                        moved = true;
                    }
                }
            }
            if (!moved) return false;

            var ids = selected.Select(mod => mod.DiscoveryId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            try
            {
                CommitLoadedMods(next);
                RestoreSelection("loadedMods", ids);
                return true;
            }
            catch (Exception ex) when (IsPresetError(ex))
            {
                ShowPresetError(ex);
                return false;
            }
        }

        private void openModFolder_Click(object sender, RoutedEventArgs e)
        {
            if (selectedRow.mods.Count == 0)
            {
                main.ShowToast(i18n.M_NoModSelected, UiSeverity.Info);
                return;
            }

            if (vars.hasMod == true)
            {
                if (Directory.Exists(selectedRow.mods[0].path)) Process.Start("explorer.exe", selectedRow.mods[0].path);
            }
        }

        private void loadShaderCache_Click(object sender, RoutedEventArgs e)
        {
            if (selectedRow.mods.Count == 0)
            {
                main.ShowToast(i18n.M_NoModSelected, UiSeverity.Info);
                return;
            }

            string cachePath = selectedRow.mods[0].path + "/resource/shader/shader_cache/dx11.0";
            string hashFile = selectedRow.mods[0].path + "/resource/shader/shader_cache/dx11.0/hash";

            if (Directory.Exists(cachePath) == true)
            {
                if (File.Exists(hashFile) == true)
                {
                    string cacheHash = File.ReadAllText(hashFile);
                    if (cacheHash == main.universalVars.lastCacheHash)
                    {
                        main.ShowToast(i18n.M_CacheHasBeenLoaded, UiSeverity.Info);
                    }
                    else
                    {
                        main.universalVars.lastCacheHash = cacheHash;
                        main.ClearCacheWork();
                        Directory.CreateDirectory(main.universalVars.cacheLoc + "/dx11.0/");
                        foreach (var file in new DirectoryInfo(cachePath).GetFiles())
                        {
                            if (file.Name != "hash")
                            {
                                file.CopyTo(main.universalVars.cacheLoc + "/dx11.0/" + file.Name);
                            }
                        }
                        main.ShowToast(i18n.M_LoadCacheSuccessful, UiSeverity.Success);
                    }
                }
                else
                {
                    main.universalVars.lastCacheHash = "-1";
                    main.ClearCacheWork();
                    Directory.CreateDirectory(main.universalVars.cacheLoc + "/dx11.0/");
                    foreach (var file in new DirectoryInfo(cachePath).GetFiles())
                    {
                        if (file.Name != "hash")
                        {
                            file.CopyTo(main.universalVars.cacheLoc + "/dx11.0/" + file.Name);
                        }
                    }
                    main.ShowToast(i18n.M_LoadCacheSuccessful, UiSeverity.Success);
                }
            }
            else
            {
                main.ShowToast(i18n.M_NoCacheToLoad, UiSeverity.Warning);
            }
        }

        private void collectShaderCache_Click(object sender, RoutedEventArgs e)
        {
            if (selectedRow.mods.Count == 0)
            {
                main.ShowToast(i18n.M_NoModSelected, UiSeverity.Info);
                return;
            }

            if (CanCollectShaderCache(selectedRow.mods[0]))
            {
                string modCachePath = selectedRow.mods[0].path + "/resource/shader/shader_cache/dx11.0";
                string gameCachePath = main.universalVars.cacheLoc + "/dx11.0";

                HMACSHA512 hmac = new HMACSHA512(Encoding.UTF8.GetBytes("CacheCheck"));

                if (Directory.Exists(gameCachePath) == true)
                {
                    List<FileInfo> files = new DirectoryInfo(gameCachePath).GetFiles("*", SearchOption.TopDirectoryOnly).OrderBy(p => p.FullName).ToList();
                    if (files.Count > 0)
                    {
                        if (Directory.Exists(modCachePath) == true)
                        {
                            Directory.Delete(modCachePath, true);
                        }
                        Directory.CreateDirectory(modCachePath);

                        for (int i = 0; i < files.Count && (files[i] is var file); i++)
                        {
                            byte[] curF = File.ReadAllBytes(file.FullName);
                            File.WriteAllBytes(modCachePath + "/" + file.Name, curF);
                            if (i == files.Count - 1)
                            {
                                hmac.TransformFinalBlock(curF, 0, curF.Length);
                            }
                            else
                            {
                                hmac.TransformBlock(curF, 0, curF.Length, curF, 0);
                            }
                        }

                        byte[] hash = hmac.Hash!;

                        File.WriteAllText(modCachePath + "/hash", Convert.ToBase64String(hash));
                        main.ShowToast(i18n.M_CollectCacheSuccessful, UiSeverity.Success);
                        UpdateSelectedModActions();
                    }
                    else
                    {
                        main.ShowToast(i18n.M_NoCacheToCollect, UiSeverity.Warning);
                    }
                }
                else
                {
                    main.ShowToast(i18n.M_NoCacheToCollect, UiSeverity.Warning);
                }
            }
            else
            {
                main.ShowToast(i18n.M_TryCollectWorkshopMod, UiSeverity.Warning);
            }
        }

        private bool isSyncingSelection = false;

        private void unloadedMods_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isSyncingSelection) return;
            try
            {
                isSyncingSelection = true;
                selectedRow = new SelectedRow("unloadedMods", unloadedMods.SelectedItems.Cast<Mod>().ToList());
                loadedMods.SelectedIndex = -1;
            }
            finally
            {
                isSyncingSelection = false;
            }
            UpdateSelectedModActions();
        }

        private void loadedMods_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isSyncingSelection) return;
            try
            {
                isSyncingSelection = true;
                selectedRow = new SelectedRow("loadedMods", loadedMods.SelectedItems.Cast<Mod>().ToList());
                unloadedMods.SelectedIndex = -1;
            }
            finally
            {
                isSyncingSelection = false;
            }
            UpdateSelectedModActions();
        }

        private async void refresh_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!await main.RefreshModsAsync()) return;
                UpdateUI();
                UpdateLocalPreview(refresh: true);
                RefreshPresets();
            }
            catch (Exception ex) when (IsPresetError(ex)) { ShowPresetError(ex); }
        }

        private static readonly DataFormat<string> LoadedModDragFormat =
            DataFormat.CreateStringApplicationFormat("gohshaderlauncher-loaded-mod");
        private Point startPoint;
        private PointerPressedEventArgs? dragStartEvent;
        private Mod? draggedItem;
        private string? dragToken;
        private bool dragInProgress;
        private TopLevel? dragRoot;

        private static Mod? RowItem(object? source)
        {
            if (source is DataGridRow row) return row.DataContext as Mod;
            return (source as Visual)?.GetVisualAncestors().OfType<DataGridRow>()
                .FirstOrDefault()?.DataContext as Mod;
        }

        private void loadedMods_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (dragInProgress || !e.GetCurrentPoint(loadedMods).Properties.IsLeftButtonPressed) return;
            draggedItem = RowItem(e.Source);
            dragStartEvent = draggedItem is null ? null : e;
            startPoint = e.GetPosition(loadedMods);
        }

        private async void loadedMods_PointerMoved(object? sender, PointerEventArgs e)
        {
            var trigger = dragStartEvent;
            if (dragInProgress || draggedItem is null || trigger is null) return;
            if (!e.GetCurrentPoint(loadedMods).Properties.IsLeftButtonPressed)
            {
                dragStartEvent = null;
                draggedItem = null;
                return;
            }
            var position = e.GetPosition(loadedMods);
            if (Math.Abs(position.X - startPoint.X) <= 5 &&
                Math.Abs(position.Y - startPoint.Y) <= 5) return;

            dragInProgress = true;
            dragToken = Guid.NewGuid().ToString("N");
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(LoadedModDragFormat, dragToken));
            e.Handled = true;
            try
            {
                await DragDrop.DoDragDropAsync(trigger, data, DragDropEffects.Move);
            }
            catch (Exception ex)
            {
                AppDiagnostics.Log("Loaded mod drag failed.", ex);
            }
            finally
            {
                dragInProgress = false;
                dragStartEvent = null;
                draggedItem = null;
                dragToken = null;
                HideDragIndicator();
            }
        }

        private void HideDragIndicator()
        {
            if (dragInsertIndicator is not null)
                dragInsertIndicator.IsVisible = false;
        }

        private void loadedMods_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (dragInProgress) return;
            dragStartEvent = null;
            draggedItem = null;
        }

        private bool IsCurrentDrag(DragEventArgs e) =>
            dragInProgress && draggedItem is not null && dragToken is not null &&
            e.DataTransfer.TryGetValue(LoadedModDragFormat) == dragToken;

        private (Mod? Target, double IndicatorY) LoadedModDropInfo(Point position)
        {
            if (position.X < 0 || position.Y < 0 ||
                position.X >= loadedMods.Bounds.Width || position.Y >= loadedMods.Bounds.Height)
                return (null, 0);

            Mod? last = null;
            var lastBottom = double.NegativeInfinity;
            foreach (var row in loadedMods.GetVisualDescendants().OfType<DataGridRow>())
            {
                if (!row.IsVisible || row.DataContext is not Mod mod) continue;
                var top = row.TranslatePoint(new Point(0, 0), loadedMods)?.Y;
                if (top is null) continue;
                var bottom = top.Value + row.Bounds.Height;
                if (position.Y >= top.Value && position.Y < bottom)
                {
                    int oldIdx = draggedItem is not null ? loadedItems.IndexOf(draggedItem) : -1;
                    int newIdx = loadedItems.IndexOf(mod);
                    double lineY = (oldIdx >= 0 && newIdx > oldIdx) ? bottom - 1 : top.Value;
                    return (mod, Math.Max(0, lineY));
                }
                if (bottom > lastBottom)
                {
                    lastBottom = bottom;
                    last = mod;
                }
            }
            // A drop in the unused area below the rows moves the mod to the end.
            return position.Y >= lastBottom ? (last, Math.Max(0, lastBottom - 1)) : (null, 0);
        }

        private void loadedMods_DragOver(object? sender, DragEventArgs e)
        {
            var (target, lineY) = IsCurrentDrag(e) ? LoadedModDropInfo(e.GetPosition(loadedMods)) : (null, 0);
            bool valid = target is not null && target != draggedItem;
            e.DragEffects = valid ? DragDropEffects.Move : DragDropEffects.None;
            if (valid)
            {
                dragInsertIndicator.Margin = new Thickness(0, lineY, 0, 0);
                dragInsertIndicator.IsVisible = true;
            }
            else
            {
                HideDragIndicator();
            }
            e.Handled = true;
        }

        private void loadedMods_DragLeave(object? sender, DragEventArgs e) => HideDragIndicator();

        private void loadedMods_Drop(object? sender, DragEventArgs e)
        {
            HideDragIndicator();
            var moved = draggedItem;
            var (target, _) = IsCurrentDrag(e) ? LoadedModDropInfo(e.GetPosition(loadedMods)) : (null, 0);
            if (moved is null || target is null || !MoveLoadedMod(moved, target))
            {
                e.DragEffects = DragDropEffects.None;
                e.Handled = true;
                return;
            }

            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
            // Refresh after the native drop finishes so the visible rows follow the saved order.
            Dispatcher.UIThread.Post(() =>
            {
                if (!loadedView.Contains(moved)) return;
                loadedMods.ItemsSource = null;
                loadedMods.ItemsSource = loadedView;
                loadedMods.SelectedItem = moved;
            }, DispatcherPriority.Background);
        }

        internal bool MoveLoadedMod(Mod moved, Mod target)
        {
            int oldIndex = loadedItems.IndexOf(moved);
            int newIndex = loadedItems.IndexOf(target);
            if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex) return false;
            var next = loadedItems.ToList();
            next.RemoveAt(oldIndex);
            next.Insert(newIndex, moved);
            try { CommitLoadedMods(next); return true; }
            catch (Exception ex) when (IsPresetError(ex)) { ShowPresetError(ex); return false; }
        }

        private void AttachDragRoot()
        {
            var root = TopLevel.GetTopLevel(this);
            if (root == dragRoot) return;
            DetachDragRoot();
            dragRoot = root;
            dragRoot?.AddHandler(InputElement.PointerMovedEvent, loadedMods_PointerMoved,
                RoutingStrategies.Tunnel, handledEventsToo: true);
            dragRoot?.AddHandler(InputElement.PointerReleasedEvent, loadedMods_PointerReleased,
                RoutingStrategies.Tunnel, handledEventsToo: true);
        }

        private void DetachDragRoot()
        {
            if (dragRoot is null) return;
            dragRoot.RemoveHandler(InputElement.PointerMovedEvent, loadedMods_PointerMoved);
            dragRoot.RemoveHandler(InputElement.PointerReleasedEvent, loadedMods_PointerReleased);
            dragRoot = null;
            dragStartEvent = null;
            draggedItem = null;
            HideDragIndicator();
        }

        private void Page_Unloaded(object? sender, RoutedEventArgs e)
        {
            DetachDragRoot();
            localPreview.SetActive(false);
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            AttachDragRoot();
            RefreshPresets();
            if (hasInit == true)
            {
#if DEBUG
                Trace.WriteLine("mod manager page loaded!");
#endif
                //this should work when game exit and mod data instances have been refreshed
                UpdateUI();
            }
            UpdateLocalPreviewLayout();
            localPreview.SetActive(localPreviewPane.IsVisible);
        }

        public void RefreshView()
        {
            if (!hasInit) return;
            var selected = selectedRow.mods?.Select(mod => mod.DiscoveryId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string grid = selectedRow.dataGrid;
            UpdateUI();
            if (selected is null || selected.Count == 0) return;
            RestoreSelection(grid, selected);
        }

        internal IEnumerable<Mod> VisibleInspectionRows() =>
            (selectedRow.mods ?? []).Concat(this.GetVisualDescendants().OfType<DataGridRow>()
                .Select(row => row.DataContext).OfType<Mod>());
    }
}
