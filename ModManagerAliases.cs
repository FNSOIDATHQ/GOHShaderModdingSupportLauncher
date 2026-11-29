using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace GOHShaderModdingSupportLauncher;

public partial class ModManager
{
    private void UpdateSelectedModActions()
    {
        var text = LocalizedStrings.Instance;
        var selected = selectedRow.mods ?? [];
        bool single = selected.Count == 1;
        var mod = single ? selected[0] : null;

        // Context summary header
        if (selected.Count == 0)
        {
            selectedModSummary.Text = text.Get("M_NoModSelectedShort");
            selectedModSummary.Foreground = UiThemeBrushes.Resolve("TextMutedBrush", "#8894A6");
            ToolTip.SetTip(selectedModSummary, null);
        }
        else if (single && mod is not null)
        {
            selectedModSummary.Text = string.Format(text.Get("M_SelectedModTarget"), mod.DisplayName);
            selectedModSummary.Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");
            ToolTip.SetTip(selectedModSummary, mod.HasAlias ? $"{mod.DisplayName} ({mod.name})" : mod.DisplayName);
        }
        else
        {
            selectedModSummary.Text = string.Format(text.Get("M_SelectedModCount"), selected.Count);
            selectedModSummary.Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA");
            ToolTip.SetTip(selectedModSummary, null);
        }

        // Transfer & reorder buttons
        int unloadedSelected = unloadedMods.SelectedItems.Count;
        int loadedSelected = loadedMods.SelectedItems.Count;
        loadMod.IsEnabled = unloadedSelected > 0;
        loadModText.Text = unloadedSelected > 1 ? $"{text.M_Load} ({unloadedSelected})" : text.M_Load;
        ToolTip.SetTip(loadMod, unloadedSelected > 0
            ? string.Format(text.Get("M_TipLoadSelected"), unloadedSelected)
            : text.Get("M_TipSelectAvailable"));

        unloadMod.IsEnabled = loadedSelected > 0;
        unloadModText.Text = loadedSelected > 1 ? $"{text.M_Unload} ({loadedSelected})" : text.M_Unload;
        ToolTip.SetTip(unloadMod, loadedSelected > 0
            ? string.Format(text.Get("M_TipUnloadSelected"), loadedSelected)
            : text.Get("M_TipSelectLoaded"));

        var loadedSelectedSet = loadedMods.SelectedItems.Cast<Mod>().ToHashSet();
        bool canMoveUp = false, canMoveDown = false;
        if (loadedSelectedSet.Count > 0 && loadedItems.Count > 1)
        {
            for (int i = 0; i < loadedItems.Count; i++)
            {
                if (!loadedSelectedSet.Contains(loadedItems[i])) continue;
                if (i > 0 && !loadedSelectedSet.Contains(loadedItems[i - 1])) canMoveUp = true;
                if (i < loadedItems.Count - 1 && !loadedSelectedSet.Contains(loadedItems[i + 1])) canMoveDown = true;
            }
        }
        moveModUp.IsEnabled = canMoveUp;
        moveModDown.IsEnabled = canMoveDown;

        // Bottom context action buttons with upfront disabled reasons
        bool hasFolder = mod is { IsMissingReference: false } && !string.IsNullOrWhiteSpace(mod.path) && Directory.Exists(mod.path);
        openModFolder.IsEnabled = hasFolder;
        ToolTip.SetTip(openModFolder, hasFolder ? null
            : !single ? text.Get("M_TipSelectSingleMod") : text.Get("M_TipFolderMissing"));

        bool hasModCache = hasFolder && Directory.Exists(Path.Combine(mod!.path, "resource", "shader", "shader_cache", "dx11.0"));
        loadShaderCache.IsEnabled = hasModCache;
        ToolTip.SetTip(loadShaderCache, hasModCache ? null
            : !single ? text.Get("M_TipSelectSingleMod")
            : !hasFolder ? text.Get("M_TipFolderMissing")
            : Properties.i18n.M_NoCacheToLoad);

        bool canCollect = mod is not null && CanCollectShaderCache(mod) && hasFolder;
        collectShaderCache.IsEnabled = canCollect;
        ToolTip.SetTip(collectShaderCache, canCollect ? null
            : !single ? text.Get("M_TipSelectSingleMod")
            : mod is { Inspection.Source: ModSourceKind.Workshop } ? Properties.i18n.M_TryCollectWorkshopMod
            : !hasFolder ? text.Get("M_TipFolderMissing")
            : Properties.i18n.M_TryCollectWorkshopMod);

        editModAlias.IsEnabled = single;
        ToolTip.SetTip(editModAlias, single ? null : text.Get("M_TipSelectSingleMod"));

        UpdateOriginActions();
        UpdateLocalPreview();
    }

    private void RefreshAliases()
    {
        foreach (var mod in loadedItems.Concat(unloadedItems).Concat(main.universalVars.modDic.Values).Distinct()) main.ModAliases.Apply(mod);
        RefreshModViews();
    }

    private async void editModAlias_Click(object? sender, RoutedEventArgs e)
    {
        if (selectedRow.mods is not { Count: 1 }) return;
        var mod = selectedRow.mods[0];
        string name = mod.name;
        var context = main.ModDirectoryContext;
        var store = main.ModAliases;
        var item = store.ItemMappingEnabled ? ModAliasItems.ForMod(mod) : null;
        var scope = new ComboBox { Name = "modAliasScope", IsVisible = item is not null,
            ItemsSource = new[] { ModAliasStore.Text("MA_OnlyItem"), ModAliasStore.KindLabel(ModAliasKind.Field) }, SelectedIndex = 0 };
        var input = new TextBox { Name = "modAliasInput", MaxLength = 1024 };
        var error = new TextBlock
        {
            Name = "modAliasError",
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiThemeBrushes.Resolve("SemanticDangerBrush", "#F87171")
        };
        var save = new Button { Name = "saveModAlias", Content = ModAliasStore.Text("MA_Save"), IsDefault = true };
        save.Classes.Add("primary");
        var clear = new Button { Name = "clearModAlias", Content = ModAliasStore.Text("MA_Clear") };
        clear.Classes.Add("danger");
        var cancel = new Button { Content = ModAliasStore.Text("MA_Cancel"), IsCancel = true };
        cancel.Classes.Add("secondary");
        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = ModAliasStore.Text("MA_OriginalName"), FontSize = 13 },
                new TextBox { Text = name, IsReadOnly = true },
                scope,
                new TextBlock { Text = ModAliasStore.Text("MA_Alias"), FontSize = 13 },
                input,
                error
            }
        };
        var dialog = AppDialog.Create(ModAliasStore.Text("MA_EditAlias"), body, [save, clear, cancel], width: 520);
        ModAliasKey SelectedKey() => item is not null && scope.SelectedIndex == 0
            ? new(ModAliasKind.Item, item.Key) : new(ModAliasKind.Field, name);
        void LoadRule()
        {
            var rule = store.Find(SelectedKey());
            input.Text = rule?.Alias ?? "";
            clear.IsEnabled = rule is not null;
            error.Text = "";
        }
        void Commit(bool remove)
        {
            try
            {
                var key = SelectedKey();
                if (context != main.ModDirectoryContext || (key.Kind == ModAliasKind.Item
                    ? !store.ItemMappingEnabled || ModAliasItems.ForMod(mod)?.Key != key.Target
                    : mod.name != name)) throw new FormatException(ModAliasStore.Text("MA_TargetChanged"));
                if (remove) store.Delete(key);
                else store.Save(new(key.Target, input.Text ?? "")
                    { Kind = key.Kind, ItemTitle = key.Kind == ModAliasKind.Item ? item?.Title : null });
                dialog.Close();
            }
            catch (Exception ex) when (ModAliasStore.IsError(ex)) { error.Text = ModAliasStore.Text("MA_SaveError") + "\n" + ex.Message; }
        }
        scope.SelectionChanged += (_, _) => LoadRule();
        LoadRule();
        save.Click += (_, _) => Commit(false);
        clear.Click += (_, _) => Commit(true);
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        await dialog.ShowDialog(main);
    }
}
