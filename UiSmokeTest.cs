using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using GOHShaderModdingSupportLauncher.Properties;
using GOHShaderModdingSupportLauncher.ModSubscriptions;
using System.ComponentModel;
using System.Globalization;

namespace GOHShaderModdingSupportLauncher;

internal static class UiSmokeTest
{
    // RAR5 (store), containing shader/dx10/example.fx with the text "fixture".
    internal static byte[] CreateRarShaderFixture() => Convert.FromBase64String(
        "UmFyIRoHAQAzkrXlCgEFBgAFAQGAgAAGX6fjMgIDC4cABIcAIO5A5QWAAAAWc2hhZGVyL2R4MTAvZXhhbXBsZS5meAoDAm5YEHghWt0BZml4dHVyZWcIMVwhAgMLAAEAEIAAAAtzaGFkZXIvZHgxMAoDAm5YEHghWt0BSKlEohwCAwsAAQAQgAAABnNoYWRlcgoDAjCVD3ghWt0BHXdWUQMFBAA=");

    /// <summary>
    /// Exercises compiled AXAML and DataGrid under the actual desktop platform without touching game files.
    /// </summary>
    public static int Run()
    {
        var fixture = Path.Combine(Path.GetTempPath(), "GOHSMSLauncher-UiCheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            if (Application.Current?.Styles.Count != 3 ||
                Application.Current.TryFindResource("AppChromeBrush", out _) != true)
                throw new InvalidOperationException("Avalonia theme, DataGrid, or shared UI design styles did not load.");
            CheckSharedUiComponents();
            CheckSubscriptionMedia();
            CheckLauncherDataReset(fixture);
            WorkshopPublishing.WorkshopPublishingSmokeTest.Run(fixture);
            ModSubscriptionWorkflowSmokeTest.Run(fixture);
            ModOriginSmokeTest.Run(fixture);
            LauncherUpdateSmokeTest.Run(fixture);
            LauncherUpdateUiSmokeTest.Run(fixture);
            DonationUiSmokeTest.Run(fixture);
            CheckSubscriptionCache(fixture);
            ModTranslationUiSmokeTest.Run(fixture);
            ModInspectionSmokeTest.Run(fixture);
            ModInspectionCacheSmokeTest.Run(fixture);
            ModInspectionUiSmokeTest.Run(fixture);
            MultiplayerSyncDiagnosticsSmokeTest.Run(fixture);
            var mods = Directory.CreateDirectory(Path.Combine(fixture, "mods"));
            foreach (var name in new[] { "alpha", "beta", "zeta", "gamma" })
            {
                var directory = Directory.CreateDirectory(Path.Combine(mods.FullName, name));
                File.WriteAllText(Path.Combine(directory.FullName, "mod.info"), "{mod {name \"" + name + "\"}}\n");
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(directory.FullName, "resource")).FullName, "content.set"), "fixture");
                if (name == "gamma")
                {
                    var resource = Directory.CreateDirectory(Path.Combine(directory.FullName, "resource"));
                    var pak = Path.Combine(resource.FullName, "shader.pak");
                    File.WriteAllBytes(pak, CreateRarShaderFixture());
                    if (FileManager.TryReadPakEntries(pak) is not [{ FullName: "shader/dx10/example.fx", Length: 7 }])
                        throw new InvalidOperationException("RAR pak metadata did not load.");
                }
            }
            var workshop = Directory.CreateDirectory(Path.Combine(fixture, "workshop"));
            var workshopMod = Directory.CreateDirectory(Path.Combine(workshop.FullName, "123"));
            File.WriteAllText(Path.Combine(workshopMod.FullName, "mod.info"), "{mod {name \"omega\"}}\n");
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(workshopMod.FullName, "resource")).FullName, "content.set"), "fixture");
            var options = Path.Combine(fixture, "options.set");
            File.WriteAllText(options, "{mods\r\n\"alpha:0\"\r\n\"beta:0\"\r\n}\r\n");

            var settingsPath = Path.Combine(fixture, "settings.conf");
            string[] settings =
            [
                "FileReplace", "True", "True", "False", "False", "True", "True",
                "False", "False", "False", "True", "-1", "0", "en-US"
            ];
            FileManager.WriteSettings(settingsPath, [.. settings, fixture, fixture]);
            if (FileManager.ReadSettings(settingsPath).Length != 16)
                throw new InvalidOperationException("Settings with language and cached paths were rejected.");
            settings[13] = "fr-FR";
            FileManager.WriteSettings(settingsPath, settings);
            var invalidLanguageRejected = false;
            try { FileManager.ReadSettings(settingsPath); }
            catch (FormatException) { invalidLanguageRejected = true; }
            if (!invalidLanguageRejected)
                throw new InvalidOperationException("Unsupported settings language was accepted.");
            settings[13] = "en-US";
            FileManager.WriteSettings(settingsPath, settings);
            var window = new MainWindow(settingsPath) { SuppressSubscriptionActivation = true, SuppressLauncherUpdates = true };
            window.universalVars.configLoc = settingsPath;
            var layout = window.FindControl<Grid>("windowLayout")
                ?? throw new InvalidOperationException("Main window layout is missing.");
            var titleBar = window.FindControl<Border>("titleBar")
                ?? throw new InvalidOperationException("Extended title bar is missing.");
            var titleBarContent = window.FindControl<Grid>("titleBarContent")
                ?? throw new InvalidOperationException("Title bar content grid is missing.");
            var languageButton = window.FindControl<Button>("languageButton")
                ?? throw new InvalidOperationException("Title bar language button is missing.");
            var toastHost = window.FindControl<UiToastHost>("toastHost")
                ?? throw new InvalidOperationException("Window toast host is missing.");
            var splitView = window.FindControl<SplitView>("mainView")
                ?? throw new InvalidOperationException("Navigation sidebar is missing.");
            if (splitView.DisplayMode != SplitViewDisplayMode.CompactInline || splitView.OpenPaneLength != 228 || splitView.CompactPaneLength != 52 ||
                window.WindowDecorations != WindowDecorations.Full ||
                !window.ExtendClientAreaToDecorationsHint ||
                window.ExtendClientAreaTitleBarHeightHint != 42 ||
                Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(titleBar) != Avalonia.Input.WindowDecorationsElementRole.TitleBar ||
                !window.CanResize ||
                window.FindControl<Grid>("resizeGrips") is not null ||
                window.FindControl<Button>("environmentStatusButton") is not null ||
                layout.RowDefinitions[0].Height.Value != 42 ||
                layout.Background is not ImageBrush
                {
                    Stretch: Stretch.UniformToFill,
                    AlignmentX: AlignmentX.Left,
                    AlignmentY: AlignmentY.Top,
                    Source: not null
                } ||
                titleBar.Background is not SolidColorBrush titleBrush ||
                splitView.PaneBackground is not SolidColorBrush paneBrush ||
                titleBrush.Color != paneBrush.Color || titleBrush.Color.A == 255 ||
                window.FindControl<Border>("backdropScrim") is null ||
                !languageButton.IsVisible ||
                titleBarContent.Margin.Right < 130)
                throw new InvalidOperationException("Window background, native extended title bar, or sidebar layout is incorrect.");
            window.WindowState = WindowState.Maximized;
            if (window.WindowState != WindowState.Maximized || !titleBar.IsVisible ||
                window.FindControl<Button>("navigationToggle")?.IsVisible != true)
                throw new InvalidOperationException("Maximizing broke the native extended title bar controls.");
            window.WindowState = WindowState.Normal;
            if (window.WindowState != WindowState.Normal || !titleBar.IsVisible)
                throw new InvalidOperationException("Restoring the window did not restore its title bar.");
            window.ShowToast("Phase 1 toast check", UiSeverity.Success);
            if (toastHost.ActiveCount != 1)
                throw new InvalidOperationException("Toast host did not show a toast notification.");
            toastHost.Clear();
            window.UpdateTitleBarUpdateBadge("v9.99");
            if (window.FindControl<Button>("updateBadgeButton")?.IsVisible != true)
                throw new InvalidOperationException("Title bar update badge did not appear.");
            window.UpdateTitleBarUpdateBadge(null);
            if (window.FindControl<Button>("updateBadgeButton")?.IsVisible != false)
                throw new InvalidOperationException("Title bar update badge did not clear.");
            window.ShowPathSetupGuide();
            if (window.FindControl<ContentControl>("pageHost")?.Content is not PathSetupGuide)
                throw new InvalidOperationException("Guided two-step path setup view failed to open.");
            var material = "{material simple\r\n}\r\n";
            if (!Converter.EnableEnvInMTLFile(ref material) ||
                !material.Contains("{material bump", StringComparison.Ordinal) ||
                !material.Contains("{parallax_scale 1000}", StringComparison.Ordinal) ||
                Converter.EnableEnvInMTLFile(ref material))
                throw new InvalidOperationException("Material converter failed.");
            var lzma = Path.Combine(fixture, "shader.lzma");
            var restoredPak = Path.Combine(fixture, "shader.pak");
            MainWindow.ExtractFile("GOHShaderModdingSupportLauncher.pak.Ori.shader.lzma", lzma, 358400);
            window.DecompressFileLZMA(lzma, restoredPak);
            if (new FileInfo(restoredPak).Length <= 7 * 1048576)
                throw new InvalidOperationException("Original game shader resource did not restore.");
            window.universalVars.gameDir = new DirectoryInfo(fixture);
            window.universalVars.resourceDir = new DirectoryInfo(fixture);
            window.universalVars.localDir = mods;
            window.universalVars.workshopDir = workshop;
            window.universalVars.profileLoc = fixture;
            window.universalVars.cacheLoc = Path.Combine(fixture, "shader_cache");
            window.universalVars.optionLoc = options;
            var primary = window.FindControl<ListBox>("primaryNavigation")
                ?? throw new InvalidOperationException("Primary navigation is missing.");
            var footer = window.FindControl<ListBox>("footerNavigation")
                ?? throw new InvalidOperationException("Footer navigation is missing.");
            var host = window.FindControl<ContentControl>("pageHost")
                ?? throw new InvalidOperationException("Page host is missing.");
            if (primary.Items.Count != 6 || footer.Items.Count != 2)
                throw new InvalidOperationException("Eight navigation entries were expected.");
            Type[] expected = [typeof(Launcher), typeof(ModManager), typeof(ModSubscriptionsPage),
                typeof(WorkshopPublishingPage), typeof(Converter), typeof(Tools), typeof(Settings), typeof(About)];
            for (var i = 0; i < expected.Length; i++)
            {
                if (i < primary.Items.Count) primary.SelectedIndex = i;
                else footer.SelectedIndex = i - primary.Items.Count;
                if (host.Content?.GetType() != expected[i])
                    throw new InvalidOperationException($"Navigation page {i} failed to load.");
                if (host.Content is Settings settingsPage) CheckProxySettings(settingsPage, window);
                if (host.Content is WorkshopPublishingPage authorPage) WorkshopPublishing.WorkshopPublishingSmokeTest.CheckOfflinePage(authorPage);
                if (i == 1)
                {
                    var manager = (ModManager)host.Content;
                    ModActivationSmokeTest.Pump(window.PendingModRefresh);
                    manager.RefreshView();
                    var grid = manager.FindControl<DataGrid>("loadedMods");
                    if (grid?.Columns.Count != 4 || grid.ItemsSource?.Cast<Mod>().Count() != 2 ||
                        manager.FindControl<Button>("moveModUp") is null ||
                        manager.FindControl<Button>("moveModDown") is null ||
                        manager.FindControl<Button>("clearModSearch") is null ||
                        manager.FindControl<TextBlock>("selectedModSummary") is null)
                        throw new InvalidOperationException("Compiled mod table or Phase 2 controls failed to load.");
                    grid.ApplyTemplate();
                    grid.Measure(new Size(760, 500));
                    grid.Arrange(new Rect(0, 0, 760, 500));
                    Dispatcher.UIThread.RunJobs();
                    var unloaded = manager.FindControl<DataGrid>("unloadedMods")!;
                    var search = manager.FindControl<TextBox>("modSearch")!;
                    var beforeSearch = File.ReadAllText(options);
                    search.Text = "  A   ET  ";
                    if (search.PlaceholderText != "Search mods" ||
                        grid.ItemsSource!.Cast<Mod>().Single().name != "beta" ||
                        unloaded.ItemsSource!.Cast<Mod>().Single().name != "zeta")
                        throw new InvalidOperationException("Mod search did not match all terms in either order in both tables.");
                    grid.SelectedItem = window.universalVars.modLoaded[1];
                    search.Text = "ET ALP";
                    if (grid.ItemsSource!.Cast<Mod>().Any() || unloaded.ItemsSource!.Cast<Mod>().Any() ||
                        grid.SelectedItems.Count != 0 || manager.FindControl<Button>("editModAlias")!.IsEnabled ||
                        window.universalVars.modLoaded.Count != 2 ||
                        window.universalVars.modLoaded.Any(mod => !mod.hasLoad) || File.ReadAllText(options) != beforeSearch)
                        throw new InvalidOperationException("Mod search matched terms from different rows, changed the loaded state, or kept a hidden selection.");
                    search.Text = "ALP";
                    grid.SelectedItems.Clear();
                    grid.SelectedItems.Add(window.universalVars.modLoaded[0]);
                    var unload = manager.FindControl<Button>("unloadMod")!;
                    unload.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (window.universalVars.modLoaded is not [{ name: "beta", hasLoad: true }] ||
                        grid.ItemsSource!.Cast<Mod>().Any() || unloaded.ItemsSource!.Cast<Mod>().Single().name != "alpha" ||
                        !FileManager.ReadLoadedModNames(new StringReader(File.ReadAllText(options))).SequenceEqual(new[] { "beta" }))
                        throw new InvalidOperationException("Unloading a filtered Mod did not preserve the hidden loaded Mod.");
                    search.Text = "   ";
                    if (grid.ItemsSource!.Cast<Mod>().Single().name != "beta")
                        throw new InvalidOperationException("Whitespace-only Mod search did not restore the hidden row.");
                    unloaded.ApplyTemplate();
                    unloaded.Measure(new Size(760, 500));
                    unloaded.Arrange(new Rect(0, 0, 760, 500));
                    Dispatcher.UIThread.RunJobs();
                    var sortEventCount = 0;
                    unloaded.Sorting += (_, _) => sortEventCount++;
                    if (!unloaded.CanUserSortColumns || grid.CanUserSortColumns ||
                        unloaded.Columns.Any(column => !column.CanUserSort) ||
                        unloaded.ItemsSource is not DataGridCollectionView || unloaded.ItemsSource.Cast<Mod>().Count() != 4)
                        throw new InvalidOperationException($"Mod table sort configuration failed: enabled={unloaded.CanUserSortColumns}, count={unloaded.ItemsSource?.Cast<Mod>().Count()}.");
                    foreach (var columnIndex in new[] { 0, 1, 2 })
                    {
                        Comparison<Mod> compare = columnIndex switch
                        {
                            0 => (left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.name, right.name),
                            1 => (left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.type, right.type),
                            _ => (left, right) => left.FeatureSortKey.CompareTo(right.FeatureSortKey)
                        };
                        unloaded.Columns[columnIndex].Sort(ListSortDirection.Ascending);
                        Dispatcher.UIThread.RunJobs();
                        var ascending = unloaded.ItemsSource!.Cast<Mod>().ToArray();
                        unloaded.Columns[columnIndex].Sort(ListSortDirection.Descending);
                        Dispatcher.UIThread.RunJobs();
                        var descending = unloaded.ItemsSource!.Cast<Mod>().ToArray();
                        if (ascending.Length != 4 || descending.Length != 4 ||
                            ascending.Zip(ascending.Skip(1)).Any(pair => compare(pair.First, pair.Second) > 0) ||
                            descending.Zip(descending.Skip(1)).Any(pair => compare(pair.First, pair.Second) < 0) ||
                            compare(ascending[0], descending[0]) >= 0)
                            throw new InvalidOperationException($"Unloaded mod column {columnIndex} did not sort both ways: ascending={string.Join(',', ascending.Select(mod => mod.name))}, descending={string.Join(',', descending.Select(mod => mod.name))}.");
                    }
                    if (sortEventCount != 6)
                        throw new InvalidOperationException($"Column header sorting raised {sortEventCount} events instead of six.");
                    var toLoad = unloaded.ItemsSource!.Cast<Mod>().First();
                    search.Text = toLoad.name;
                    unloaded.SelectedItem = toLoad;
                    manager.FindControl<Button>("loadMod")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ModActivationSmokeTest.Pump(manager.PendingActivation);
                    if (window.universalVars.modLoaded.Count != 2 || grid.ItemsSource!.Cast<Mod>().Single() != toLoad)
                        throw new InvalidOperationException($"Mod load failed: loaded={window.universalVars.modLoaded.Count}, unloaded selection={unloaded.SelectedIndex}, loaded selection={grid.SelectedIndex}.");
                    var hiddenMod = window.universalVars.modDic["beta"];
                    if (!manager.SelectInstalledDirectory(hiddenMod.path) || search.Text != "" || grid.SelectedItem != hiddenMod)
                        throw new InvalidOperationException("Locating an installed Mod did not reveal its filtered row.");
                    if (!manager.MoveLoadedMod(window.universalVars.modLoaded[1], window.universalVars.modLoaded[0]))
                        throw new InvalidOperationException("Mod reorder failed.");
                    grid.SelectedItem = window.universalVars.modLoaded[0];
                    if (!manager.MoveSelectedLoadedMods(1))
                        throw new InvalidOperationException("Mod move-down button reorder failed.");
                    if (!manager.MoveSelectedLoadedMods(-1))
                        throw new InvalidOperationException("Mod move-up button reorder failed.");
                    using var optionReader = File.OpenText(options);
                    var names = FileManager.ReadLoadedModNames(optionReader).ToArray();
                    if (!names.SequenceEqual(window.universalVars.modLoaded.Select(mod => mod.folderName)))
                        throw new InvalidOperationException("Reordered mods were not saved to options.set.");
                    optionReader.Dispose();
                    PresetUiSmokeTest.Run(manager, window, fixture);
                    ModAliasUiSmokeTest.Run(manager, window, fixture);
                }
                if (host.Content is Converter converter)
                {
                    var tabs = converter.FindControl<TabControl>("Tabs");
                    var pathBox = converter.FindControl<TextBox>("convertPath")!;
                    if (tabs?.TabStripPlacement != Dock.Left || !double.IsNaN(pathBox.Width) ||
                        tabs.Items.OfType<TabItem>().Any(tab => tab.Content is null))
                        throw new InvalidOperationException("Converter tabs, adaptive path bar, or placeholder content failed.");
                    pathBox.Text = "keep this path";
                }
                if (host.Content is Tools tools)
                {
                    var tabs = tools.FindControl<TabControl>("toolsTabs")!;
                    static IEnumerable<string?> Actions(TabItem tab) => ((Control)tab.Content!)
                        .GetLogicalDescendants().OfType<Button>().Select(button => button.Name);

                    if (tabs.Items.Count != 2 || tabs.SelectedIndex != 0 ||
                        tabs.SelectedItem is not TabItem launcherTab || launcherTab.Header as string != "Launcher" ||
                        !Actions(launcherTab).SequenceEqual(["openConfig", "openLauncherConfigFolder", "openLauncherLog",
                            "clearModSubscriptionCache", "resetLauncher"]))
                        throw new InvalidOperationException("Launcher utilities are missing or grouped incorrectly.");
                    if (tools.FindControl<Button>("clearModSubscriptionCache")?.Content as string != LocalizedStrings.Instance.U_ClearModSubscriptionCache ||
                        tools.FindControl<TextBlock>("modSubscriptionCacheResult") is not null)
                        throw new InvalidOperationException("Subscription cache cleanup tool did not load.");

                    tabs.SelectedIndex = 1;
                    if (tabs.SelectedItem is not TabItem gameTab || gameTab.Header as string != "Game" ||
                        !Actions(gameTab).SequenceEqual(["openProfileFolder", "openLogFolder", "openCacheFolder",
                            "openWorkshopModFolder", "multiplayerSyncDiagnostics", "clearShaderCache", "restore"]))
                        throw new InvalidOperationException("Game utilities are missing or grouped incorrectly.");
                }
            }
            // Routing follows stable tags even if an entry moves in the sidebar.
            var subscriptionsItem = primary.Items.OfType<ListBoxItem>()
                .Single(item => item.Tag as string == "ModSubscriptions");
            var subscriptionsPage = default(ModSubscriptionsPage);
            primary.SelectedItem = subscriptionsItem;
            subscriptionsPage = host.Content as ModSubscriptionsPage
                ?? throw new InvalidOperationException("Subscriptions page was not cached.");
            var navigationToggle = window.FindControl<Button>("navigationToggle")!;
            navigationToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (splitView.IsPaneOpen || !window.InterfacePreferences.NavigationCollapsed ||
                !ReferenceEquals(host.Content, subscriptionsPage) ||
                !window.FindControl<Button>("languageButton")!.IsVisible ||
                string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(navigationToggle)))
                throw new InvalidOperationException("Collapsing the sidebar lost its route or accessible controls.");
            var restoredPreferences = new UiPreferencesStore(Path.Combine(fixture, "ui-preferences.json")).Load();
            if (!restoredPreferences.NavigationCollapsed)
                throw new InvalidOperationException("Sidebar preference did not persist.");
            navigationToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!splitView.IsPaneOpen || window.InterfacePreferences.NavigationCollapsed)
                throw new InvalidOperationException("Sidebar did not expand again.");
            // Inspect both tab contents explicitly: the desktop presenter attaches only the active tab.
            var readingSurfaces = subscriptionsPage.GetLogicalDescendants().OfType<TabControl>().Single()
                .Items.OfType<TabItem>().Select(item => item.Content).OfType<Control>()
                .SelectMany(content => content.GetLogicalDescendants()).OfType<Border>()
                .Where(control => control.Name is "subscriptionReaderSurface" or "subscriptionFileReadingSurface").ToArray();
            if (readingSurfaces.Length != 2 || readingSurfaces.Any(surface => surface.Padding.Left != 16 || surface.Padding.Right != 16 ||
                surface.Padding.Top is not (8 or 16) || surface.Padding.Bottom != surface.Padding.Top ||
                surface.Background is not SolidColorBrush { Color: { R: 36, G: 42, B: 51, A: 255 } }))
                throw new InvalidOperationException($"Subscription readers did not load their shared opaque surface: found {readingSurfaces.Length}.");
            CheckSubscriptionDocument(subscriptionsPage);
            var subscriptionViews = subscriptionsPage.GetLogicalDescendants().OfType<ComboBox>()
                .Single(control => control.Name == "subscriptionView");
            var subscriptionTabs = subscriptionsPage.GetLogicalDescendants().OfType<TabControl>()
                .Single(control => control.Name == "subscriptionDetails");
            var subscriptionSources = subscriptionsPage.GetLogicalDescendants().OfType<Avalonia.Controls.Primitives.TabStrip>()
                .Single(control => control.Name == "subscriptionSource");
            if (subscriptionViews.Items.Count != 4 || subscriptionTabs.Items.Count != 2 || subscriptionSources.Items.Count != 3 ||
                primary.Items.IndexOf(subscriptionsItem) != primary.Items.OfType<ListBoxItem>().ToList().FindIndex(item => item.Tag as string == "ModManager") + 1 ||
                subscriptionsPage.GetLogicalDescendants().OfType<TextBlock>().Single(control => control.Name == "subscriptionStatus").Text != LocalizedStrings.Instance.Get("MS_Ready") ||
                subscriptionsPage.GetLogicalDescendants().OfType<Button>().Single(control => control.Name == "subscriptionUnsubscribe").IsVisible)
                throw new InvalidOperationException("Subscriptions views or detail tabs did not load.");
            primary.Items.Remove(subscriptionsItem);
            primary.Items.Insert(0, subscriptionsItem);
            primary.SelectedItem = subscriptionsItem;
            if (!ReferenceEquals(host.Content, subscriptionsPage))
                throw new InvalidOperationException("Moving a navigation item changed its page route.");
            primary.Items.Remove(subscriptionsItem);
            primary.Items.Insert(2, subscriptionsItem);
            window.UpdateSubscriptionBadge(2);
            var previous = i18n.Culture;
            try
            {
                i18n.Culture = CultureInfo.GetCultureInfo("en-US");
                var english = i18n.M_Load;
                i18n.Culture = CultureInfo.GetCultureInfo("zh-CN");
                if (english == i18n.M_Load || string.IsNullOrWhiteSpace(i18n.M_Load))
                    throw new InvalidOperationException("Embedded Chinese strings did not load.");
            }
            finally { i18n.Culture = previous; }
            var languageShortLabel = window.FindControl<TextBlock>("languageShortLabel")
                ?? throw new InvalidOperationException("Title bar language indicator is missing.");
            if (languageShortLabel.Text != "EN")
                throw new InvalidOperationException("Saved English language was not reflected in title bar.");
            window.SelectLanguage("zh-CN");
            Dispatcher.UIThread.RunJobs();
            if (window.Title != i18n.Title || window.Title is null ||
                languageShortLabel.Text != "中文" ||
                NavigationLabel((ListBoxItem)primary.Items[0]!) != i18n.Tab_Launcher ||
                NavigationLabel((ListBoxItem)footer.Items[0]!) != i18n.Tab_Settings ||
                NavigationLabel(subscriptionsItem) != LocalizedStrings.Instance.Tab_ModSubscriptions + " (2)" ||
                (FileManager.ReadSettings(settingsPath).Length != 17 || FileManager.ReadSettings(settingsPath)[13] != "zh-CN"))
                throw new InvalidOperationException($"Chinese language did not update or persist: title={window.Title}, expectedTitle={i18n.Title}, nav={((ListBoxItem)primary.Items[0]!).Content}, expectedNav={i18n.Tab_Launcher}, footer={((ListBoxItem)footer.Items[0]!).Content}, expectedFooter={i18n.Tab_Settings}, saved={FileManager.ReadSettings(settingsPath)[13]}.");
            primary.SelectedIndex = 0;
            var launcherPage = (Launcher)host.Content!;
            var gameButton = launcherPage.FindControl<Button>("game")!;
            if (gameButton.Content as string != i18n.L_Main ||
                launcherPage.FindControl<Border>("loadoutSummaryCard") is null ||
                launcherPage.FindControl<Button>("manageModsShortcut") is not null ||
                launcherPage.FindControl<Button>("summaryAccountButton") is null ||
                string.IsNullOrWhiteSpace(launcherPage.FindControl<TextBlock>("summaryModCount")?.Text) ||
                string.IsNullOrWhiteSpace(launcherPage.FindControl<TextBlock>("launchMethodDescription")?.Text))
                throw new InvalidOperationException("Cached launcher dashboard did not update language or summary.");
            primary.SelectedIndex = 1;
            var modManager = (ModManager)host.Content!;
            var modGrid = modManager.FindControl<DataGrid>("unloadedMods")!;
            if (modGrid.Columns[0].Header as string != i18n.M_GridName ||
                modManager.FindControl<TextBox>("modSearch")!.PlaceholderText != "搜索Mod" ||
                window.universalVars.modDic["alpha"].type != i18n.Main_ModLocal ||
                window.universalVars.modDic["mod_123"].type != i18n.Main_ModWorkshop)
                throw new InvalidOperationException("Cached Mod manager labels did not change language.");
            primary.SelectedItem = primary.Items.OfType<ListBoxItem>().Single(item => item.Tag as string == "Converter");
            var conversionPath = ((Converter)host.Content!).FindControl<TextBox>("convertPath")!;
            if (conversionPath.Text != "keep this path")
                throw new InvalidOperationException("Language switching discarded converter input.");
            var restoredWindow = new MainWindow(settingsPath);
            if (restoredWindow.FindControl<TextBlock>("languageShortLabel")?.Text != "中文" ||
                restoredWindow.Title != i18n.Title)
                throw new InvalidOperationException("A new window did not restore the selected language.");
            primary.SelectedIndex = 1;
            window.SelectLanguage("en-US");
            Dispatcher.UIThread.RunJobs();
            if ((FileManager.ReadSettings(settingsPath).Length != 17 || FileManager.ReadSettings(settingsPath)[13] != "en-US") ||
                languageShortLabel.Text != "EN" ||
                gameButton.Content as string != i18n.L_Main ||
                window.universalVars.modDic["alpha"].type != i18n.Main_ModLocal ||
                window.universalVars.modDic["mod_123"].type != i18n.Main_ModWorkshop)
                throw new InvalidOperationException("Switching the visible mod page back to English failed.");
            Directory.CreateDirectory(window.universalVars.cacheLoc);
            File.WriteAllText(Path.Combine(window.universalVars.cacheLoc, "fixture.txt"), "cache");
            window.ClearCacheWork();
            if (Directory.Exists(window.universalVars.cacheLoc))
                throw new InvalidOperationException("Shader cache tool failed.");
            var manualGameRoot = Directory.CreateDirectory(Path.Combine(fixture, "manual-game"));
            var manualGame = Directory.CreateDirectory(Path.Combine(manualGameRoot.FullName, "binaries", "x64"));
            Directory.CreateDirectory(Path.Combine(manualGameRoot.FullName, "resource"));
            File.WriteAllText(Path.Combine(manualGame.FullName, "call_to_arms.exe"), "fixture");
            var manualProfile = Directory.CreateDirectory(Path.Combine(fixture, "manual-profile"));
            var manualAccount = Directory.CreateDirectory(Path.Combine(manualProfile.FullName, "profiles", "account"));
            File.WriteAllText(Path.Combine(manualAccount.FullName, "options.set"), "{mods\n}\n");
            var originalDirectory = Environment.CurrentDirectory;
            try
            {
                if (!window.TrySetManualGameDirectory(manualGame.FullName) ||
                    !window.TrySetManualProfileDirectory(manualProfile.FullName) ||
                    window.TrySetManualGameDirectory(fixture) ||
                    window.TrySetManualProfileDirectory(fixture))
                    throw new InvalidOperationException("Manual path validation rejected a valid folder or accepted an invalid one.");
                var savedPaths = FileManager.ReadSettings(settingsPath);
                if (savedPaths.Length != 17 || savedPaths[^2] != manualGame.FullName ||
                    savedPaths[^1] != manualProfile.FullName ||
                    window.universalVars.gameDir?.FullName != manualGame.FullName ||
                    window.universalVars.profileLoc != manualProfile.FullName)
                    throw new InvalidOperationException("A rejected manual path replaced the saved game or profile folder.");
                var secondAccount = Directory.CreateDirectory(Path.Combine(manualProfile.FullName, "profiles", "second-account"));
                var secondOptions = Path.Combine(secondAccount.FullName, "options.set");
                File.WriteAllText(secondOptions, "{mods\n}\n");
                if (!window.TrySetManualProfileDirectory(manualProfile.FullName))
                    throw new InvalidOperationException("Profile rescan failed.");
                footer.SelectedIndex = 0;
                var accountSelector = ((Settings)host.Content!).FindControl<ComboBox>("profileAccount")
                    ?? throw new InvalidOperationException("Profile account selector is missing.");
                if (accountSelector.Items.Count != 2)
                    throw new InvalidOperationException("Profile scan did not retain both valid accounts.");
                accountSelector.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                savedPaths = FileManager.ReadSettings(settingsPath);
                if (window.universalVars.optionLoc != secondOptions || savedPaths[14] != secondOptions)
                    throw new InvalidOperationException("Profile account selection did not update or persist.");
                savedPaths[8] = bool.TrueString;
                FileManager.WriteSettings(settingsPath, savedPaths);
                var reopened = new MainWindow(settingsPath);
                reopened.LoadConfigFromFile();
                if (!reopened.universalVars.AlwaysConfirm ||
                    reopened.universalVars.gameDir?.FullName != manualGame.FullName ||
                    reopened.universalVars.profileLoc != manualProfile.FullName ||
                    reopened.universalVars.optionLoc != secondOptions)
                    throw new InvalidOperationException("Restart ignored the selected profile account or a valid manual path when confirmation was enabled.");
            }
            finally
            {
                Environment.CurrentDirectory = originalDirectory;
            }
            subscriptionsPage.Dispose();
            AppDiagnostics.Log("Desktop UI self-test passed: eight pages with stable collapsible navigation and persisted preferences, shared reading surfaces, subscription notices, two languages, mod presets, load/unload/reorder and column sorting, left converter tabs, matching translucent title bar and sidebar, fitted background, resource restore, cache cleanup, and profile account selection/persistence.");
            return 0;
        }
        finally
        {
            var temporaryRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(fixture).StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("UI fixture path escaped the temporary directory.");
            Directory.Delete(fixture, recursive: true);
        }
    }

    private static void CheckSharedUiComponents()
    {
        bool actionFired = false;
        bool closedFired = false;
        var infoBar = new UiInfoBar
        {
            Severity = UiSeverity.Warning,
            Title = "Warning",
            Message = "Check path",
            ActionText = "Fix",
            IsClosable = true
        };
        infoBar.ActionClicked += (_, _) => actionFired = true;
        infoBar.Closed += (_, _) => closedFired = true;
        var buttons = infoBar.GetLogicalDescendants().OfType<Button>().ToArray();
        if (buttons.Length != 2)
            throw new InvalidOperationException("UiInfoBar did not render action and close buttons.");
        buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!actionFired || !closedFired || infoBar.IsVisible)
            throw new InvalidOperationException("UiInfoBar action or dismiss interaction failed.");

        var stepBar = new UiStepBar();
        stepBar.SetSteps([
            new UiStepItem("Step 1", UiStepState.Completed),
            new UiStepItem("Step 2", UiStepState.Current),
            new UiStepItem("Step 3", UiStepState.Pending)
        ]);
        stepBar.Measure(new Size(640, 40));
        stepBar.Arrange(new Rect(0, 0, 640, 40));
        stepBar.Measure(new Size(320, 40));
        stepBar.Arrange(new Rect(0, 0, 320, 40));

        var dialog = MessageBox.Create("Warning details", "Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (dialog.GetLogicalDescendants().OfType<Button>().Count() != 2 ||
            !dialog.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text == "\uE7BA"))
            throw new InvalidOperationException("Upgraded MessageBox did not render semantic warning icon and actions.");
    }

    private static string? NavigationLabel(ListBoxItem item) => item.GetLogicalDescendants().OfType<TextBlock>()
        .Single(control => control.Classes.Contains("navigationLabel")).Text;

    private static void CheckProxySettings(Settings page, MainWindow window)
    {
        var mode = page.FindControl<ComboBox>("proxyMode")!;
        var address = page.FindControl<TextBox>("proxyAddress")!;
        var invalid = page.FindControl<TextBlock>("proxyInvalid")!;
        if (mode.SelectedItem != page.FindControl<ComboBoxItem>("directProxy") || address.IsVisible)
            throw new InvalidOperationException("Expected a direct connection by default.");
        mode.SelectedItem = page.FindControl<ComboBoxItem>("customProxy");
        address.Text = "http://user:password@localhost:7890";
        Dispatcher.UIThread.RunJobs();
        if (!address.IsVisible || !invalid.IsVisible)
            throw new InvalidOperationException("The proxy editor accepted a credentialed address.");
        address.Text = "127.0.0.1:7890";
        Dispatcher.UIThread.RunJobs();
        var saved = window.ProxyStore.Load();
        if (invalid.IsVisible || saved.Address != new Uri("http://127.0.0.1:7890") ||
            page.FindControl<TextBlock>("proxyRestart")?.IsVisible != true)
            throw new InvalidOperationException("Valid custom proxy settings did not persist immediately.");
        var footer = window.FindControl<ListBox>("footerNavigation")!;
        footer.SelectedIndex = 1; // Save while another page is open.
        window.SaveSettings();
        if (window.ProxyStore.Load().Address != new Uri("http://127.0.0.1:7890"))
            throw new InvalidOperationException("Custom proxy settings did not stay persisted after SaveSettings.");
        var reopened = new Settings(window);
        if (reopened.FindControl<TextBox>("proxyAddress") is not { IsVisible: true, Text: "http://127.0.0.1:7890" } ||
            reopened.FindControl<ComboBox>("interfaceLanguage") is null)
            throw new InvalidOperationException("The proxy editor or interface language selector did not restore cleanly.");
        footer.SelectedIndex = 0;
        address.Text = "";
        Dispatcher.UIThread.RunJobs();
        var confirm = page.FindControl<CheckBox>("pathConfirm")!;
        bool original = window.universalVars.AlwaysConfirm;
        confirm.IsChecked = !original;
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.SaveSettings();
        if (window.ProxyStore.Load() != saved || bool.Parse(FileManager.ReadSettings(window.universalVars.configLoc)[8]) == original)
            throw new InvalidOperationException("An incomplete proxy address interfered with saving other settings.");
        confirm.IsChecked = original;
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        mode.SelectedItem = page.FindControl<ComboBoxItem>("directProxy");
        Dispatcher.UIThread.RunJobs();
        if (address.IsVisible || window.ProxyStore.Load() != LauncherProxySettings.Direct)
            throw new InvalidOperationException("Direct connection settings did not persist immediately.");
        mode.SelectedItem = page.FindControl<ComboBoxItem>("systemProxy");
        Dispatcher.UIThread.RunJobs();
        if (window.ProxyStore.Load() != LauncherProxySettings.SystemProxy)
            throw new InvalidOperationException("Restoring Windows proxy settings immediately failed.");
    }

    private static void CheckSubscriptionCache(string fixture)
    {
        using var asset = Avalonia.Platform.AssetLoader.Open(new("avares://GOHShaderModdingSupportLauncher/img/logo.png"));
        using var bytes = new MemoryStream(); asset.CopyTo(bytes);
        var payload = new ModImagePayload(bytes.ToArray(), new("https://media.moddb.com/cache-check.png"), "image/png");
        Task.Run(async () =>
        {
            string root = Path.Combine(fixture, "subscription-cache-check");
            Directory.CreateDirectory(root);
            string library = Path.Combine(root, "library.json");
            File.WriteAllText(library, "user data");
            var maintenance = new ModCacheMaintenance(root);
            var media = new ModMediaCache(maintenance);
            int requests = 0;
            Task<ModImagePayload> Fetch(ModImagePayload? _, CancellationToken ct)
            { ct.ThrowIfCancellationRequested(); requests++; return Task.FromResult(payload); }
            Task Validate(ModImagePayload value, CancellationToken ct)
            { using var bitmap = ModImageDecoder.Decode(value, 64, ModMediaOperation.Thumbnail, ct); return Task.CompletedTask; }
            await media.GetAsync(payload.FinalUri, "moddb", Fetch, Validate, CancellationToken.None);
            media.ClearMemory();
            var restarted = new ModMediaCache(new(root));
            await restarted.GetAsync(payload.FinalUri, "moddb", (_, _) => throw new IOException("Unexpected network request"), Validate, CancellationToken.None);
            if (requests != 1) throw new InvalidOperationException("Persistent image cache missed after restart.");
            foreach (string name in new[] { "moddb-cache", "github-cache", "mowportal-cache" })
            {
                Directory.CreateDirectory(Path.Combine(root, name));
                File.WriteAllText(Path.Combine(root, name, "content.json"), "cache");
            }
            var result = await maintenance.ClearAsync(() => { media.ClearMemory(); restarted.ClearMemory(); });
            if (result.Failures != 0 || result.FilesDeleted != 4 || result.BytesFreed <= payload.Bytes.Length || File.ReadAllText(library) != "user data")
                throw new InvalidOperationException("Subscription cache cleanup changed user data or missed cached content.");
            await media.GetAsync(payload.FinalUri, "moddb", Fetch, Validate, CancellationToken.None);
            if (requests != 2) throw new InvalidOperationException("Cleared images were not reloaded.");
        }).GetAwaiter().GetResult();
        AppDiagnostics.Log("Subscription cache self-test passed: persistent thumbnails, offline restart, source-generated metadata, isolated cleanup and reload.");
    }

    private static void CheckLauncherDataReset(string fixture)
    {
        string root = Directory.CreateDirectory(Path.Combine(fixture, "launcher-reset")).FullName;
        string data = Path.Combine(root, "user");
        string installation = Path.Combine(root, "install");
        string temp = Path.Combine(root, "temp");
        string settings = Path.Combine(data, "settings.conf");
        string legacy = Path.Combine(installation, "settings.conf");
        string[] remove = ["user/settings.conf", "user/proxy.conf", "user/ui-preferences.json", "user/mod-aliases.json",
            "user/proxy.conf.00000000000000000000000000000001.tmp", "user/subscriptions/00000000000000000000000000000002.tmp",
            "user/launcher-update.json", "user/mod-inspection-cache/index", "user/Updates/download/file",
            "user/Native/build/runtime.dll", "user/verification/session/state", "temp/Native/build/runtime.dll",
            "temp/UpdateDiagnostics/old/check.json", "user/subscriptions/translation-settings.json",
            "user/subscriptions/github-settings.json", "user/subscriptions/moddb-cache/one", "user/subscriptions/github-cache/two",
            "user/subscriptions/mowportal-cache/three", "user/subscriptions/media-cache/four"];
        string[] keep = ["user/Logs/diag.log", "install/settings.conf", "install/presets/my.toml", "user/workshop-drafts/work.json",
            "user/workshop-publications/work.json", "user/subscriptions/library.json", "user/subscriptions/library.json.bak",
            "user/unrelated.txt", "user/not-settings.00000000000000000000000000000001.tmp", "user/subscriptions/library.json.00000000000000000000000000000001.tmp",
            "game/mods/custom/mod.info", "game/profiles/options.set", "game/shader_cache/shader", "temp/Logs/diag.log"];
        foreach (string entry in keep.Concat(remove))
        {
            string path = Path.Combine(root, entry);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, entry);
        }
        File.Delete(settings);
        if (LauncherDataReset.SettingsSource(settings, installation) != legacy)
            throw new InvalidOperationException("Existing installations must still import their legacy settings.");
        File.WriteAllText(settings, "old settings");
        string? Reset() => LauncherDataReset.CompleteRequest(LauncherDataReset.CreateRequest(data), settings, installation, temp);
        using (LauncherDataReset.RegisterSession(settings))
            if (Reset() != LocalizedStrings.Instance.Get("U_ResetBusy") || !File.Exists(settings))
                throw new InvalidOperationException("Reset must wait for all launcher sessions using this profile to exit.");
        string locked = Path.Combine(data, "proxy.conf");
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            if (Reset()?.Contains(locked, StringComparison.Ordinal) != true)
                throw new InvalidOperationException("Reset did not report a locked file.");
        if (Reset() is not null || Reset() is not null ||
            remove.Any(entry => File.Exists(Path.Combine(root, entry))) ||
            keep.Any(entry => File.ReadAllText(Path.Combine(root, entry)) != entry) ||
            LauncherDataReset.SettingsSource(settings, installation) != settings)
            throw new InvalidOperationException("Reset did not clear only launcher settings and caches, or reimported old settings.");
    }

    private static void CheckSubscriptionMedia()
    {
        using var asset = Avalonia.Platform.AssetLoader.Open(new("avares://GOHShaderModdingSupportLauncher/img/logo.png"));
        using var bytes = new MemoryStream(); asset.CopyTo(bytes);
        var payload = new ModImagePayload(bytes.ToArray(), new("https://media.moddb.com/self-check.png"), "image/png");
        using var thumbnail = ModImageDecoder.Decode(payload, 360, ModMediaOperation.Thumbnail, CancellationToken.None);
        using var full = ModImageDecoder.Decode(payload, 1600, ModMediaOperation.Original, CancellationToken.None);
        if (thumbnail.PixelSize.Width <= 0 || thumbnail.PixelSize.Width > 360 || full.PixelSize.Width <= 0)
            throw new InvalidOperationException("Subscription image decoding failed.");
        try
        {
            using var invalid = ModImageDecoder.Decode(payload with { Bytes = [1, 2, 3] }, 360,
                ModMediaOperation.Thumbnail, CancellationToken.None);
            throw new InvalidOperationException("Invalid image content was accepted.");
        }
        catch (ModSourceException ex) when (ex.Failure.DiagnosticKind == ModHttpFailureKind.ImageDecode) { }
        AppDiagnostics.Log("Subscription media self-test passed: thumbnail/full decoding and invalid raster rejection.");
        var small = new Uri("https://media.moddb.com/cache/images/mods/1/52/51506/crop_120x90/example.png");
        var preview = ModImagePreview.For(small, "moddb");
        if (preview.AbsoluteUri != "https://media.moddb.com/cache/images/mods/1/52/51506/thumb_620x2000/example.png" ||
            ModImagePreview.For(small, "github") != small || ModImagePreview.For(preview, "moddb") != preview ||
            ModImagePreview.For(new("https://example.org/cache/images/mods/1/52/51506/crop_120x90/example.png"), "moddb").Host != "example.org")
            throw new InvalidOperationException("Subscription ModDB preview selection changed unsupported media addresses.");
        AppDiagnostics.Log("ModDB preview self-test passed: larger uncropped previews with source and host isolation.");
    }

    private static void CheckHiddenSubscriptionLink(SelectableTextBlock paragraph, HyperlinkButton link)
    {
        var container = new Border { IsVisible = false };
        var window = new Window { Content = container, Width = 320, Height = 160, ShowInTaskbar = false };
        try
        {
            window.Show();
            container.Child = paragraph;
            // RenderCore reads TextLayout even when a hidden ancestor prevented measure.
            _ = paragraph.TextLayout;
            if (link.IsMeasureValid)
                throw new InvalidOperationException("Reading hidden document text layout measured its inline link.");
            Dispatcher.UIThread.RunJobs();
            if (link.IsMeasureValid)
                throw new InvalidOperationException("Rendering a hidden document measured its inline link.");

            container.IsVisible = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            if (!link.IsArrangeValid || link.Bounds.Width <= 0 || link.Bounds.Height <= 0)
                throw new InvalidOperationException("A revealed document did not lay out its inline link.");
        }
        finally { window.Close(); }
        AppDiagnostics.Log("Subscription inline link self-test passed: render while hidden and lay out when revealed.");
    }

    private static void CheckSubscriptionDocument(ModSubscriptionsPage page)
    {
        var document = GitHubParser.ReadmeDocument("Before\n\n![Caption](https://raw.githubusercontent.com/example/mod/main/picture.png)\n\nAfter [guide](https://example.org/guide)",
            new("https://github.com/example/mod"), "main", "README.md");
        string json = System.Text.Json.JsonSerializer.Serialize(document, ModContentJsonContext.Default.ModReadingDocument);
        var restored = System.Text.Json.JsonSerializer.Deserialize(json, ModContentJsonContext.Default.ModReadingDocument)!;
        var panel = new StackPanel(); page.AddDocument(panel, restored);
        if (!ModDocumentParser.HasDocument(restored) || restored.Blocks is not [{ Kind: ModBlockKind.Paragraph }, { Kind: ModBlockKind.Image }, { Kind: ModBlockKind.Paragraph }] ||
            panel.Children.Count != 3 || panel.Children[0] is not SelectableTextBlock ||
            !panel.Children[1].GetLogicalDescendants().OfType<Image>().Any() ||
            panel.Children[2] is not SelectableTextBlock linkedParagraph ||
            linkedParagraph.GetLogicalDescendants().OfType<HyperlinkButton>().SingleOrDefault() is not { } link)
            throw new InvalidOperationException("Ordered subscription document serialization or rendering failed.");
        AppDiagnostics.Log("Subscription document self-test passed: source-generated JSON, paragraph/image order and inline links.");
        panel.Children.Remove(linkedParagraph);
        CheckHiddenSubscriptionLink(linkedParagraph, link);
        var inline = panel.Children[1];
        if (inline.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("Caption") == true) ||
            inline.GetLogicalDescendants().OfType<Button>().Any() ||
            Avalonia.Automation.AutomationProperties.GetName(inline) != "Caption" || ToolTip.GetTip(inline) is not null ||
            ModSubscriptionsPage.GalleryImageSize(new Size(800, 1600)) != new Size(130, 260) ||
            ModSubscriptionsPage.GalleryImageSize(new Size(4000, 1000)) != new Size(520, 130))
            throw new InvalidOperationException("Subscription image captions or proportional gallery sizing failed.");
        AppDiagnostics.Log("Subscription gallery self-test passed: accessible image names without generated captions or tile buttons, proportional portrait/wide sizing.");
        var anchored = GitHubParser.ReadmeDocument("## Install guide\n\n[Jump](#install-guide)", new("https://github.com/example/mod"), "main", "README.md");
        string anchorJson = System.Text.Json.JsonSerializer.Serialize(anchored, ModContentJsonContext.Default.ModReadingDocument);
        var anchorCopy = System.Text.Json.JsonSerializer.Deserialize(anchorJson, ModContentJsonContext.Default.ModReadingDocument)!;
        if (!anchorCopy.Blocks[0].Anchors.Contains("install-guide") || anchorCopy.Blocks.Last().Runs.Single(run => run.Link is not null).Link?.AbsoluteUri != "https://github.com/example/mod#install-guide" ||
            !ModPageRouter.TryResolveSupportedPage(new("https://www.moddb.com/mods/example/news/guide"), out var articleRoute) || articleRoute?.Kind != ModPageKind.Article ||
            !ModPageRouter.TryResolveSupportedPage(new("https://github.com/example/mod/releases/tag/v1"), out var releaseRoute) || releaseRoute?.Kind != ModPageKind.Release ||
            !ModPageRouter.TryResolveSupportedPage(new("https://mow-portal.com/call_to_arms_gates_of_hell/page/2/"), out var categoryRoute) || categoryRoute?.PageNumber != 2 ||
            ModPageRouter.TryResolveSupportedPage(new("https://www.moddb.com.example.org/mods/example"), out _) ||
            ModPageRouter.TryResolveSupportedPage(new("https://github.com/example/mod/issues/1"), out _) ||
            page.GetLogicalDescendants().OfType<Button>().Count(button => button.Content as string == LocalizedStrings.Instance.Get("MS_Original")) != 1 ||
            page.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "subscriptionOriginal").IsEnabled ||
            !page.GetLogicalDescendants().OfType<Button>().Any(button => button.Name == "subscriptionLinkBack" && !button.IsEnabled))
            throw new InvalidOperationException("Subscription original action, bounded link routes or native anchor serialization failed.");
        AppDiagnostics.Log("Subscription link self-test passed: one external original action, disabled empty context, three-source URL routes and preserved document anchors.");
        var group = new ModFileGroup { Id = "release-1", Title = "Version 1", PageUrl = new("https://github.com/example/mod/releases/tag/v1"),
            Description = "Shared notes", Document = restored };
        var snapshot = new ModFileSnapshot([new() { Id = "asset:1", Revision = "unchanged", Name = "mod.zip",
            PageUrl = new("https://api.github.com/repositories/1/releases/assets/1"), GroupId = group.Id }]) { Groups = [group] };
        var cached = new CachedModContent<ModFileSnapshot> { Version = 4, Key = "self-test", FetchedAt = DateTimeOffset.UtcNow, Content = snapshot };
        string fileJson = System.Text.Json.JsonSerializer.Serialize(cached, ModContentJsonContext.Default.CachedModContentModFileSnapshot);
        var files = System.Text.Json.JsonSerializer.Deserialize(fileJson, ModContentJsonContext.Default.CachedModContentModFileSnapshot)!.Content;
        if (files.Groups.Single().Id != files.Files.Single().GroupId || files.Files[0].Revision != "unchanged" ||
            !ModDocumentParser.HasDocument(files.Groups[0].Document) ||
            ((TabItem)page.GetLogicalDescendants().OfType<TabControl>().Single().Items[1]!).Content is not Control fileRoot ||
            !fileRoot.GetLogicalDescendants().OfType<ScrollViewer>().Any(control => control.Name == "subscriptionFileNavigation") ||
            !fileRoot.GetLogicalDescendants().OfType<Button>().Any(control => control.Name == "subscriptionDownloadSelected") ||
            !fileRoot.GetLogicalDescendants().OfType<GridSplitter>().Any(control => control.Name == "subscriptionFileSplitter") ||
            !fileRoot.GetLogicalDescendants().OfType<Button>().Any(control => control.Name == "subscriptionFileNavigationToggle") ||
            !page.GetLogicalDescendants().OfType<Button>().Any(control => control.Name == "subscriptionChooseFilesCta") ||
            !page.GetLogicalDescendants().OfType<Button>().Any(control => control.Name == "subscriptionTasks") ||
            !page.GetLogicalDescendants().OfType<UiInfoBar>().Any(control => control.Name == "subscriptionAlertBar"))
            throw new InvalidOperationException("Subscription file navigation, global task center, or Phase 3 controls failed.");
        var hosted = files.Files[0] with { Name = "Author title — modsfire.com", BrowserUrl = new("https://modsfire.com/public-file") };
        var presentation = ModFilePresentation.From(hosted, "mowportal");
        if (presentation is not { Title: "Author title", Host: "ModsFire" } ||
            ModFilePresentation.From(hosted, "github").Title != hosted.Name ||
            ModFilePresentation.From(hosted with { BrowserUrl = new("https://disk.yandex.ru/d/example") }, "mowportal").Title != hosted.Name ||
            hosted.Name != "Author title — modsfire.com" || hosted.Revision != "unchanged")
            throw new InvalidOperationException("Download host presentation changed file metadata or stripped an unrelated suffix.");
        AppDiagnostics.Log("Subscription file self-test passed: shared version metadata, stable file identity and independent file navigation.");
        var statuses = new ModPageStatus();
        var scope = new ModPageScope(null, "moddb", null, "overview");
        var failed = statuses.Begin("overview", scope, "Fetch");
        statuses.Update(failed, "Completed", "offline", ModPageOperationState.Failed);
        var success = statuses.Begin("images", scope, "Fetch");
        statuses.Update(success, "Completed", "", ModPageOperationState.Succeeded);
        if (!statuses.Operations.Any(item => item.Id == failed.Id && item.State == ModPageOperationState.Failed))
            throw new InvalidOperationException("An independent success dismissed a content failure.");
        var replacement = statuses.Begin("overview", scope, "Fetch");
        if (statuses.Update(failed, "Completed", "late", ModPageOperationState.Succeeded) ||
            !statuses.Operations.Any(item => item.Id == replacement.Id && item.State == ModPageOperationState.Running))
            throw new InvalidOperationException("A superseded status completion replaced a current request.");
        statuses.Reset();
        if (statuses.Update(replacement, "Completed", "late", ModPageOperationState.Failed) || statuses.Operations.Count != 0 ||
            page.GetLogicalDescendants().OfType<Button>().Count(button => button.Name == "subscriptionRefresh") != 1 ||
            !page.GetLogicalDescendants().OfType<Button>().Any(button => button.Name == "subscriptionStatusToggle") ||
            !page.GetLogicalDescendants().OfType<Border>().Any(border => border.Name == "subscriptionStatusDetails"))
            throw new InvalidOperationException("Subscription refresh scope or inline status details failed.");
        AppDiagnostics.Log("Subscription refresh self-test passed: one entry, inline status details and obsolete completion rejection.");
        var preferences = new ModTranslationSettings();
        string translationJson = System.Text.Json.JsonSerializer.Serialize(preferences, ModTranslationJsonContext.Default.ModTranslationSettings);
        var translationPreferences = System.Text.Json.JsonSerializer.Deserialize(translationJson, ModTranslationJsonContext.Default.ModTranslationSettings);
        var chunks = ModDocumentTranslator.Chunks(new string('a', 899) + "🙂" + new string('b', 905)).ToArray();
        if (translationPreferences is not { Enabled: false, Language: "", ShowOriginal: false, Provider: ModTranslationProviders.Google } ||
            string.Concat(chunks) != new string('a', 899) + "🙂" + new string('b', 905) || chunks.Any(chunk => char.IsHighSurrogate(chunk[^1])) ||
            !page.GetLogicalDescendants().OfType<CheckBox>().Any(control => control.Name == "subscriptionTranslate" && control.IsChecked != true) ||
            !page.GetLogicalDescendants().OfType<ComboBox>().Any(control => control.Name == "subscriptionTranslationProvider" && control.SelectedIndex == 0 &&
                control.Items.OfType<ComboBoxItem>().Any(item => Equals(item.Tag, ModTranslationProviders.MyMemory) && Equals(item.Content, "MyMemory"))) ||
            !page.GetLogicalDescendants().OfType<ComboBox>().Any(control => control.Name == "subscriptionTranslationLanguage" && control.SelectedIndex == 0) ||
            !page.GetLogicalDescendants().OfType<ComboBox>().Any(control => control.Name == "subscriptionTranslationDisplay" && !control.IsEnabled))
            throw new InvalidOperationException("Subscription translation controls, defaults, Unicode chunks or source-generated preferences failed.");
        AppDiagnostics.Log("Subscription translation self-test passed: default-off controls, UI language target, Unicode chunks and source-generated preferences without network access.");
    }
}
