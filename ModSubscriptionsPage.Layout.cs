using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.LogicalTree;
using Avalonia.Controls.Templates;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private Grid body = null!, detail = null!, searchBar = null!, listPane = null!;
    private Border searchBarCard = null!, listPaneContainer = null!, descriptionSurface = null!, fileReadingSurface = null!;
    private Border taskWorkspace = null!, taskBadge = null!, mowBadge = null!, taskGameBadge = null!;
    private TextBlock taskBadgeText = null!, taskGameBadgeText = null!;
    private TabControl details = null!;
    private ScrollViewer readingScroll = null!, articleScroll = null!, fileScroll = null!, fileNavigationScroll = null!, operationScroll = null!;
    private StackPanel reading = null!, recovery = null!, fileReader = null!, fileNotice = null!;
    private Grid fileContent = null!;
    private TextBlock selectedFileCount = null!;
    private Button downloadSelected = null!, chooseFilesCta = null!;
    private ContentControl operation = null!;
    private TextBlock pageNumber = null!, listNotice = null!, activity = null!;
    private Button unsubscribe = null!, backToList = null!, refresh = null!, modListToggle = null!;
    private Button taskCenterButton = null!, tasksCloseButton = null!;
    private StackPanel pagingPanel = null!;
    private bool listOnly = true;
    private bool tasksOpen;
    private Expander githubConfiguration = null!;
    private WrapPanel titleBadges = null!;

    internal bool IsTasksOpen => tasksOpen;

    private void BuildView()
    {
        rebuilding = true;
        int sourceIndex = source?.SelectedIndex ?? 0;
        int viewIndex = view?.SelectedIndex ?? 0;
        int sortIndex = Math.Max(0, sort?.SelectedIndex ?? 0);
        string query = keyword?.Text ?? "";
        var root = new Grid { Margin = new Thickness(20, 14), RowDefinitions = new("Auto,Auto,Auto,Auto,Auto,*,Auto") };

        // Row 0: Header bar with page title, source tabs, Mow Portal hint badge, Check Subscriptions & Global Task Center button
        var header = subscriptionHeader = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            RowDefinitions = new("Auto,Auto"),
            ColumnSpacing = 12,
            Margin = new Thickness(0, 0, 0, 10)
        };

        var titleLeft = new WrapPanel { ItemSpacing = 12, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var pageTitle = new TextBlock { Text = LocalizedStrings.Instance.Tab_ModSubscriptions, VerticalAlignment = VerticalAlignment.Center };
        pageTitle.Classes.Add("pageTitle");
        titleLeft.Children.Add(pageTitle);

        source = new TabStrip
        {
            Name = "subscriptionSource",
            ItemsSource = new[] { "ModDB", "GitHub", "Mow Portal" },
            SelectedIndex = sourceIndex,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleLeft.Children.Add(source);

        mowBadge = SharpBadge(
            "\uE946 " + T("MowPortalBadge"),
            ThemeBrush("SemanticInfoSurfaceBrush", "#260078D4"),
            ThemeBrush("SemanticInfoBorderBrush", "#664CA6FF"),
            ThemeBrush("SemanticInfoBrush", "#4CA6FF"),
            name: "subscriptionMowPortalBadge",
            tooltip: T("MowPortalHint"));
        mowBadge.IsVisible = sourceIndex == 2;
        titleLeft.Children.Add(mowBadge);
        header.Children.Add(titleLeft);

        var headerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var check = Action(T("Check"), CheckAsync);
        check.Name = "subscriptionCheck";
        check.Classes.Add("secondary");
        ToolTip.SetTip(check, T("CheckScope"));
        headerActions.Children.Add(check);

        taskBadgeText = new TextBlock
        {
            Text = "0",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        };
        taskBadge = new Border
        {
            Name = "subscriptionTaskBadge",
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(6, 1),
            Background = ThemeBrush("AccentBrush", "#0078D4"),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Child = taskBadgeText
        };
        var tasksContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        tasksContent.Children.Add(new TextBlock
        {
            Text = "\uE896",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        });
        tasksContent.Children.Add(new TextBlock
        {
            Text = T("DownloadInstall"),
            VerticalAlignment = VerticalAlignment.Center
        });
        tasksContent.Children.Add(taskBadge);
        taskCenterButton = new Button
        {
            Name = "subscriptionTasks",
            Content = tasksContent,
            VerticalAlignment = VerticalAlignment.Center
        };
        taskCenterButton.Classes.Add("secondary");
        taskCenterButton.Click += async (_, _) => await ToggleTasksViewAsync();
        Avalonia.Automation.AutomationProperties.SetName(taskCenterButton, T("DownloadInstall"));
        headerActions.Children.Add(taskCenterButton);

        Grid.SetColumn(headerActions, 1);
        header.Children.Add(headerActions);
        root.Children.Add(header);

        // Row 1: Compact Search + Filter + Translation toolbar inside a subtle Sharp Fluent bar
        searchBar = new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto,Auto"),
            RowDefinitions = new("Auto,Auto,Auto"),
            RowSpacing = 6
        };
        view = new ComboBox { Name = "subscriptionView", ItemsSource = new[] { T("Browse"), T("Subscribed"), T("Favorites"), T("Updates") }, SelectedIndex = viewIndex, MinWidth = 128 };
        keyword = new TextBox { Name = "subscriptionSearch", PlaceholderText = T("SearchPlaceholder"), MaxLength = 50, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(8, 0) };
        UpdateSearchScope();
        sort = new ComboBox { Name = "subscriptionSort", MinWidth = 128, SelectedIndex = sortIndex };
        UpdateSortOptions();
        refresh = Action(T("Refresh"), ApplySearchAsync, independent: true);
        refresh.Name = "subscriptionRefresh";
        refresh.Classes.Add("secondary");
        refresh.Margin = new Thickness(8, 0, 0, 0);
        searchBar.Children.Add(view);
        searchBar.Children.Add(keyword);
        searchBar.Children.Add(sort);
        searchBar.Children.Add(refresh);
        Grid.SetColumn(keyword, 1);
        Grid.SetColumn(sort, 2);
        Grid.SetColumn(refresh, 3);

        var translation = BuildTranslationToolbar();
        Grid.SetRow(translation, 2);
        Grid.SetColumnSpan(translation, 4);
        searchBar.Children.Add(translation);

        searchBarCard = new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = searchBar
        };
        Grid.SetRow(searchBarCard, 1);
        root.Children.Add(searchBarCard);

        // Row 2: Source-specific collapsible configuration (GitHub topics & direct repository)
        var options = Column();
        options.Spacing = 6;
        var github = githubConfiguration = new Expander
        {
            Name = "subscriptionGitHubConfiguration",
            Header = T("GitHubConfiguration"),
            Content = new ScrollViewer { Content = BuildGitHubOptions(), MaxHeight = 160 },
            IsVisible = sourceIndex == 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 8)
        };
        options.Children.Add(github);
        Grid.SetRow(options, 2);
        root.Children.Add(options);

        // Row 3: Compact 2-step Cloudflare verification InfoBar-style warning banner
        var verificationGrid = new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            RowDefinitions = new("Auto,Auto"),
            ColumnSpacing = 10,
            RowSpacing = 8
        };
        verificationGrid.Children.Add(new TextBlock
        {
            Text = "\uE7BA",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            Foreground = ThemeBrush("SemanticWarningBrush", "#FBBF24"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        });
        var verificationHeaderRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var verificationTitle = new TextBlock
        {
            Text = T("VerificationTitle"),
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA"),
            VerticalAlignment = VerticalAlignment.Center
        };
        verificationMessage = new TextBlock
        {
            Text = T("VerificationRequired"),
            FontSize = 12.5,
            Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        verificationPrivacy = SharpBadge(
            "\uE946 " + T("VerificationPrivacyToggle"),
            ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            ThemeBrush("TextSecondaryBrush", "#B6C1D0"),
            tooltip: T("VerificationPrivacy"));
        verificationHeaderRow.Children.Add(verificationTitle);
        verificationHeaderRow.Children.Add(verificationMessage);
        verificationHeaderRow.Children.Add(verificationPrivacy);
        Grid.SetColumn(verificationHeaderRow, 1);
        verificationGrid.Children.Add(verificationHeaderRow);

        verificationActions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        verificationOpen = Action(T("VerificationStep1"), OpenVerificationAsync, independent: true);
        verificationOpen.Name = "subscriptionVerificationOpen";
        verificationOpen.Classes.Add("primary");
        verificationRetry = Action(T("VerificationStep2"), CompleteVerificationAsync, independent: true);
        verificationRetry.Name = "subscriptionVerificationRetry";
        verificationRetry.Classes.Add("secondary");
        verificationCancel = Action(T("VerificationCancel"), CloseVerificationAsync, independent: true);
        verificationCancel.Name = "subscriptionVerificationCancel";
        verificationCancel.Classes.Add("subtle");
        verificationActions.Children.Add(verificationOpen);
        verificationActions.Children.Add(verificationRetry);
        verificationActions.Children.Add(verificationCancel);
        Grid.SetRow(verificationActions, 1);
        Grid.SetColumn(verificationActions, 1);
        verificationGrid.Children.Add(verificationActions);

        verificationBanner = new Border
        {
            Name = "subscriptionVerification",
            IsVisible = false,
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Background = ThemeBrush("SemanticWarningSurfaceBrush", "#26F59E0B"),
            BorderThickness = new Thickness(1),
            BorderBrush = ThemeBrush("SemanticWarningBorderBrush", "#66FBBF24"),
            Child = verificationGrid
        };
        Grid.SetRow(verificationBanner, 3);
        root.Children.Add(verificationBanner);
        verificationBanner.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (args.Source is Control control && control.GetLogicalAncestors().Prepend(control).Contains(original)) return;
            if (CurrentVerificationOrigin is { } url) { navigationOriginal = url; UpdateOriginal(); }
        }, RoutingStrategies.Tunnel);

        // Row 4: Top-of-content inline alert UiInfoBar (failures, translation errors, unfinished recovery)
        alertBar = new UiInfoBar
        {
            Name = "subscriptionAlertBar",
            IsVisible = false,
            IsClosable = true,
            Margin = new Thickness(0, 0, 0, 8)
        };
        alertBar.ActionClicked += async (_, _) =>
        {
            if (alertAction is { } retry) await ExecuteAsync(retry);
        };
        alertBar.Closed += (_, _) => dismissedAlertSignature = alertBar.Tag as string;
        Grid.SetRow(alertBar, 4);
        root.Children.Add(alertBar);

        // Row 5: Main content area (Browse/Detail workspace OR Global Task Center workspace)
        body = new Grid { ColumnDefinitions = new("268,12,*") };
        var list = listPane = new Grid { Name = "subscriptionListPane", RowDefinitions = new("Auto,*") };
        listNotice = Text("", 12.5);
        listNotice.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
        listNotice.Margin = new Thickness(6, 4);
        listNotice.IsVisible = false;
        list.Children.Add(listNotice);
        mods = new ListBox { Name = "subscriptionMods", Focusable = true, Background = Brushes.Transparent };
        Grid.SetRow(mods, 1);
        list.Children.Add(mods);
        mods.ItemTemplate = new FuncDataTemplate<ModRow>((item, _) =>
        {
            if (item is null) return new TextBlock();
            var row = Column(); row.Spacing = 4;
            var modTitle = Text(item.Mod.Title, 13.5);
            modTitle.FontWeight = FontWeight.Medium;
            modTitle.MaxLines = 2;
            modTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(modTitle);
            var badges = StateBadges(item.Subscribed, item.Favorited, item.Mod.Id.Provider == "github" ? item.Mod.Kind : null);
            if (item.Count > 0)
            {
                badges.Children.Add(SharpBadge(
                    T("Updates") + $" ({item.Count})",
                    ThemeBrush("AccentSurfaceBrush", "#2E0078D4"),
                    ThemeBrush("AccentBorderBrush", "#80198CE6"),
                    ThemeBrush("SemanticInfoBrush", "#4CA6FF")));
                badges.IsVisible = true;
            }
            if (badges.IsVisible) row.Children.Add(badges);
            Avalonia.Automation.AutomationProperties.SetName(row, item.ToString());
            return row;
        });
        mods.SelectionChanged += async (_, _) => { if (!rebuilding && mods.SelectedItem is ModRow item) await OpenModAsync(item.Mod); };
        // Returning to the narrow list retains selection, so selecting the same row must work too.
        mods.Tapped += async (_, args) =>
        {
            if (listOnly && args.Source is Control control &&
                (control is ListBoxItem || control.FindLogicalAncestorOfType<ListBoxItem>() is not null) && mods.SelectedItem is ModRow item)
                await OpenModAsync(item.Mod);
        };
        mods.AddHandler(KeyDownEvent, async (_, args) =>
        {
            if (args.Key == Key.Enter && listOnly && mods.SelectedItem is ModRow item)
            { args.Handled = true; await OpenModAsync(item.Mod); }
        }, RoutingStrategies.Tunnel);

        listPaneContainer = new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = list
        };
        body.Children.Add(listPaneContainer);

        detail = new Grid { Name = "subscriptionDetailPane", RowDefinitions = new("Auto,*") };
        Grid.SetColumn(detail, 2);

        var heading = new Grid { ColumnDefinitions = new("Auto,*"), RowDefinitions = new("Auto,Auto"), RowSpacing = 8 };
        backToList = Action(T("BackToList"), () => { CancelLinkNavigation(); SaveReadingPosition(); listOnly = true; CancelTranslation(); UpdateResponsiveLayout(); mods.Focus(NavigationMethod.Tab); return Task.CompletedTask; }, independent: true);
        backToList.Name = "subscriptionBackToList";
        backToList.Classes.Add("secondary");
        heading.Children.Add(backToList);
        Avalonia.Automation.AutomationProperties.SetName(backToList, T("BackToList"));

        title = Text(T("ChooseMod"), 18);
        title.FontWeight = FontWeight.SemiBold;
        title.MaxLines = 2;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        var titleGroup = Column(); titleGroup.Spacing = 4; titleGroup.Children.Add(title);
        titleBadges = StateBadges(false, false); titleBadges.Name = "subscriptionTitleBadges"; titleGroup.Children.Add(titleBadges);
        Grid.SetColumn(titleGroup, 1); heading.Children.Add(titleGroup);

        var actions = detailActions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        chooseFilesCta = Action(T("ChooseFilesCta"), OpenFilesAsync, independent: true);
        chooseFilesCta.Name = "subscriptionChooseFilesCta";
        chooseFilesCta.Classes.Add("primary");
        chooseFilesCta.IsVisible = false;
        actions.Children.Add(chooseFilesCta);

        favorite = Action(T("Favorite"), ToggleFavoriteAsync);
        favorite.Classes.Add("secondary");
        favorite.IsEnabled = false;
        actions.Children.Add(favorite);

        original = new Button { Name = "subscriptionOriginal", Content = T("Original"), IsEnabled = false };
        original.Classes.Add("secondary");
        original.Click += async (_, _) => await ExecuteAsync(() => { OpenOriginal(); return Task.CompletedTask; });
        actions.Children.Add(original);
        Avalonia.Automation.AutomationProperties.SetName(original, T("Original"));

        unsubscribe = Action(T("Unsubscribe"), UnsubscribeAsync);
        unsubscribe.Name = "subscriptionUnsubscribe";
        unsubscribe.Classes.Add("danger");
        unsubscribe.IsVisible = false;
        actions.Children.Add(unsubscribe);
        Grid.SetRow(actions, 1); Grid.SetColumnSpan(actions, 2); heading.Children.Add(actions);

        var headingCard = new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = ThemeBrush("SurfaceCardBrush", "#D61C212A"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = heading
        };
        detail.Children.Add(headingCard);

        summary = Column(); articles = Column(); images = Column(); files = Column(); tasks = Column(); recovery = Column();

        // Tab 0: Description
        var description = new Grid { ColumnDefinitions = new("175,12,*") };
        articleScroll = Scroll(articles); articleScroll.Name = "subscriptionDescriptionNavigation"; description.Children.Add(articleScroll);
        reading = Column(); readingScroll = Scroll(reading); readingScroll.Name = "subscriptionReader";
        reading.AddHandler(PointerPressedEvent, (_, _) => { if (!imageExpanded) { CancelLinkNavigation(); SetReadingContext(DescriptionContext()); } }, RoutingStrategies.Tunnel);
        descriptionSurface = ReadingSurface(readingScroll); Grid.SetColumn(descriptionSurface, 2); description.Children.Add(descriptionSurface);

        // Tab 1: Files
        fileContent = new Grid { RowDefinitions = new("Auto,*,Auto"), ColumnDefinitions = new("420,12,*") };
        fileNotice = Column(); Grid.SetColumnSpan(fileNotice, 3); fileContent.Children.Add(fileNotice);
        fileNavigationScroll = Scroll(files); fileNavigationScroll.Name = "subscriptionFileNavigation";
        Grid.SetRow(fileNavigationScroll, 1); fileContent.Children.Add(fileNavigationScroll);
        fileReader = Column(); fileReader.Name = "subscriptionFileReader";
        fileReader.AddHandler(PointerPressedEvent, (_, _) => { if (!fileImageExpanded) { CancelLinkNavigation(); SetReadingContext(FileContext()); } }, RoutingStrategies.Tunnel);
        var fileBody = Column(); fileBody.Children.Add(fileReader);
        fileScroll = Scroll(fileBody); fileScroll.Name = "subscriptionFileReading";
        fileReadingSurface = ReadingSurface(fileScroll); Grid.SetColumn(fileReadingSurface, 2); Grid.SetRow(fileReadingSurface, 1); fileContent.Children.Add(fileReadingSurface);

        var fileActionsGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        var fileActionsLeft = new WrapPanel { Name = "subscriptionFileActions", ItemSpacing = 8, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        selectedFileCount = Text("", 13);
        selectedFileCount.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
        selectedFileCount.VerticalAlignment = VerticalAlignment.Center;
        fileActionsLeft.Children.Add(selectedFileCount);
        BuildFileNavigationLayout(fileActionsLeft);
        fileActionsGrid.Children.Add(fileActionsLeft);

        downloadSelected = Action(T("SubscribeDownload"), () => selected is { } mod ? SubscribeAsync(mod, DetailToken) : Task.CompletedTask);
        downloadSelected.Name = "subscriptionDownloadSelected";
        downloadSelected.Classes.Add("primary");
        ToolTip.SetShowOnDisabled(downloadSelected, true);
        Grid.SetColumn(downloadSelected, 1);
        fileActionsGrid.Children.Add(downloadSelected);

        var fileActionsBar = new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8),
            Margin = new Thickness(0, 8, 0, 0),
            Child = fileActionsGrid
        };
        Grid.SetRow(fileActionsBar, 2);
        Grid.SetColumnSpan(fileActionsBar, 3);
        fileContent.Children.Add(fileActionsBar);

        var fileRoot = new Grid(); fileRoot.Children.Add(fileContent);
        details = new TabControl
        {
            Name = "subscriptionDetails",
            ItemsSource = new[]
            {
                new TabItem { Header = T("Description"), Content = description },
                new TabItem { Header = T("Files"), Content = fileRoot }
            },
            SelectedIndex = 0
        };
        details.SelectionChanged += async (sender, args) =>
        {
            if (args.Source != details || rebuilding) return;
            await ChangeDetailTabAsync();
        };
        Grid.SetRow(details, 1); detail.Children.Add(details);
        body.Children.Add(detail);
        Grid.SetRow(body, 5); root.Children.Add(body);

        // Global Task & Workflow Workspace (peer to body in Row 5)
        operation = new ContentControl { Name = "subscriptionOperation", IsVisible = false };
        operationScroll = Scroll(operation);
        operationScroll.Name = "subscriptionWorkflow";
        operationScroll.IsVisible = false;
        operationScroll.Padding = new Thickness(0, 4, 12, 8);

        var taskHeaderGrid = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 12,
            Margin = new Thickness(0, 0, 0, 12)
        };
        var taskTitleLeft = new WrapPanel { ItemSpacing = 10, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var taskWorkspaceTitle = new TextBlock
        {
            Text = T("TasksTitle"),
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA"),
            VerticalAlignment = VerticalAlignment.Center
        };
        taskTitleLeft.Children.Add(taskWorkspaceTitle);
        taskGameBadgeText = new TextBlock
        {
            Text = "",
            FontSize = 11.5,
            Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0")
        };
        taskGameBadge = new Border
        {
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(8, 3),
            Background = ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Child = taskGameBadgeText
        };
        taskTitleLeft.Children.Add(taskGameBadge);
        taskHeaderGrid.Children.Add(taskTitleLeft);

        tasksCloseButton = new Button
        {
            Name = "subscriptionTasksClose",
            Content = T("TasksClose"),
            VerticalAlignment = VerticalAlignment.Center
        };
        tasksCloseButton.Classes.Add("secondary");
        tasksCloseButton.Click += (_, _) => HideTasksView();
        Grid.SetColumn(tasksCloseButton, 1);
        taskHeaderGrid.Children.Add(tasksCloseButton);

        var taskWorkspaceGrid = new Grid { RowDefinitions = new("Auto,*") };
        taskWorkspaceGrid.Children.Add(taskHeaderGrid);
        Grid.SetRow(operationScroll, 1);
        taskWorkspaceGrid.Children.Add(operationScroll);

        taskWorkspace = new Border
        {
            Name = "subscriptionTaskWorkspace",
            IsVisible = false,
            CornerRadius = new CornerRadius(0),
            Background = ThemeBrush("SurfaceCardBrush", "#D61C212A"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 14),
            Child = taskWorkspaceGrid
        };
        Grid.SetRow(taskWorkspace, 5);
        root.Children.Add(taskWorkspace);

        // Row 6: Footer
        var footer = new Grid { Name = "subscriptionFooter", ColumnDefinitions = new("*,Auto,Auto"), Margin = new Thickness(0, 8, 0, 0) };
        var listActions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        linkBack = Action(T("BackFromLink"), BackFromLinkAsync, independent: true);
        linkBack.Name = "subscriptionLinkBack";
        linkBack.Classes.Add("secondary");
        linkBack.IsEnabled = linkHistory.Count > 0;
        listActions.Children.Add(linkBack);

        modListToggle = new Button { Name = "subscriptionModListToggle", VerticalAlignment = VerticalAlignment.Center };
        modListToggle.Classes.Add("secondary");
        modListToggle.Click += (_, _) => ToggleModList();
        listActions.Children.Add(modListToggle);

        var paging = pagingPanel = Row(); paging.Name = "subscriptionPagination";
        previous = Action(T("Previous"), async () => { CancelLinkNavigation(); CancelRefresh(); browsePage = Math.Max(1, browsePage - 1); await LoadListAsync(); }, independent: true);
        previous.Classes.Add("secondary");
        next = Action(T("Next"), async () => { CancelLinkNavigation(); CancelRefresh(); browsePage++; await LoadListAsync(); }, independent: true);
        next.Classes.Add("secondary");
        pageNumber = Text("", 13);
        pageNumber.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
        pageNumber.VerticalAlignment = VerticalAlignment.Center;
        paging.Children.Add(previous); paging.Children.Add(pageNumber); paging.Children.Add(next);
        listActions.Children.Add(paging);
        footer.Children.Add(listActions);

        activity = Text("", 12.5);
        activity.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
        activity.VerticalAlignment = VerticalAlignment.Center;
        activity.Margin = new Thickness(12, 0);
        Grid.SetColumn(activity, 1);
        footer.Children.Add(activity);

        status = Text(T("Ready"), 12.5);
        status.Name = "subscriptionStatus";
        status.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
        status.TextWrapping = TextWrapping.NoWrap;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.MaxWidth = 240;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.HorizontalAlignment = HorizontalAlignment.Right;
        BuildStatusDetails(root);
        statusToggle = new Button
        {
            Name = "subscriptionStatusToggle",
            Content = status,
            Padding = new Thickness(8, 4),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        statusToggle.Classes.Add("subtle");
        statusToggle.Click += (_, _) => { statusDetails.IsVisible = !statusDetails.IsVisible; if (statusDetails.IsVisible) RenderStatusDetails(); };
        ToolTip.SetTip(statusToggle, T("StatusDetails"));
        Avalonia.Automation.AutomationProperties.SetName(statusToggle, T("StatusDetails"));
        Grid.SetColumn(statusToggle, 2);
        footer.Children.Add(statusToggle);
        Grid.SetRow(footer, 6);
        root.Children.Add(footer);
        Content = root;

        keyword.Text = query;
        keyword.KeyDown += async (_, args) => { if (args.Key == Key.Enter) { args.Handled = true; await ExecuteAsync(ApplySearchAsync); } };
        view.SelectionChanged += (_, _) => { if (!rebuilding && active) { CancelRefresh(); browsePage = 1; _ = ExecuteAsync(ApplySearchAsync); } };
        sort.SelectionChanged += (_, _) => { if (!rebuilding && active) { CancelRefresh(); browsePage = 1; _ = ExecuteAsync(ApplySearchAsync); } };
        source.SelectionChanged += (_, _) =>
        {
            if (rebuilding) return;
            UpdateSourceControls();
            browsePage = 1; browseItems = []; hasNext = false;
            OnGameChanged();
        };
        rebuilding = false;
        UpdatePaging(); UpdateResponsiveLayout(); UpdateOriginal();
    }

    private void UpdateSourceControls()
    {
        bool previous = rebuilding;
        rebuilding = true; UpdateSortOptions(); rebuilding = previous;
        UpdateSearchScope();
        githubConfiguration.IsVisible = !tasksOpen && source.SelectedIndex == 1;
        mowBadge.IsVisible = source.SelectedIndex == 2;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateResponsiveLayout();
    }

    private void UpdateResponsiveLayout()
    {
        if (body is null) return;
        bool narrow = Bounds.Width is > 0 and < 900;
        bool showList = narrow ? listOnly || selected is null : selected is null || !main.InterfacePreferences.ModListCollapsed;
        bool showDetail = !narrow || !listOnly && selected is not null;
        bool focusList = !tasksOpen && !showDetail && detail.IsKeyboardFocusWithin;
        bool focusDetail = !tasksOpen && !showList && listPane.IsKeyboardFocusWithin;

        body.IsVisible = !tasksOpen;
        taskWorkspace.IsVisible = tasksOpen;
        searchBarCard.IsVisible = !tasksOpen;
        githubConfiguration.IsVisible = !tasksOpen && source.SelectedIndex == 1;
        translationToolbar.IsVisible = !tasksOpen;

        taskCenterButton.Classes.Set("primary", tasksOpen);
        taskCenterButton.Classes.Set("secondary", !tasksOpen);

        body.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(showList ? 268 : 0);
        body.ColumnDefinitions[1].Width = new GridLength(!narrow && showList ? 12 : 0);
        body.ColumnDefinitions[2].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        listPaneContainer.IsVisible = showList;
        detail.IsVisible = showDetail;
        Grid.SetColumn(detail, narrow ? 0 : 2);
        backToList.IsVisible = narrow && showDetail;
        modListToggle.IsVisible = !tasksOpen && !narrow && selected is not null;
        if (pagingPanel is not null) pagingPanel.IsVisible = !tasksOpen;
        if (linkBack is not null) linkBack.IsVisible = !tasksOpen;
        string toggleText = T(showList ? "CollapseModList" : "ExpandModList");
        modListToggle.Content = toggleText; ToolTip.SetTip(modListToggle, toggleText);
        Avalonia.Automation.AutomationProperties.SetName(modListToggle, toggleText);
        if (focusList) mods.Focus(NavigationMethod.Tab);
        if (focusDetail) (narrow ? backToList : modListToggle).Focus(NavigationMethod.Tab);
        title.Margin = new Thickness(narrow ? 8 : 0, 0, 0, 0); title.MaxLines = narrow ? 1 : 2;
        bool compact = Bounds.Width is > 0 and < 720;
        // Short windows need room for the file body as well as the fixed download actions.
        var readingPadding = new Thickness(16, Bounds.Height is > 0 and < 600 ? 8 : 16);
        descriptionSurface.Padding = readingPadding; fileReadingSurface.Padding = readingPadding;
        Grid.SetRow(keyword, compact ? 1 : 0); Grid.SetColumn(keyword, compact ? 0 : 1); Grid.SetColumnSpan(keyword, compact ? 3 : 1);
        keyword.Margin = compact ? new Thickness(0, 6, 0, 0) : new Thickness(8, 0);
        Grid.SetColumn(sort, compact ? 1 : 2); Grid.SetColumn(refresh, 3); Grid.SetRow(refresh, compact ? 1 : 0);
        activity.IsVisible = !compact;
        if (statusDetails is not null) statusDetails.MaxHeight = Bounds.Height is > 0 and < 600 ? 80 : 182;
        if (chooseFilesCta is not null)
        {
            chooseFilesCta.IsVisible = selected is not null && details.SelectedIndex == 0;
            chooseFilesCta.IsEnabled = selected is not null;
        }
        UpdateFileNavigationLayout();
        UpdateOriginal();
    }

    private static WrapPanel StateBadges(bool subscribed, bool favorited, RemoteProjectKind? githubKind = null)
    {
        var badges = new WrapPanel { ItemSpacing = 4, LineSpacing = 3 };
        FillStateBadges(badges, subscribed, favorited, githubKind);
        return badges;
    }

    private static void FillStateBadges(WrapPanel badges, bool subscribed, bool favorited, RemoteProjectKind? githubKind = null)
    {
        badges.Children.Clear();
        if (subscribed)
        {
            badges.Children.Add(SharpBadge(
                T("Subscribed"),
                ThemeBrush("SemanticSuccessSurfaceBrush", "#2610B981"),
                ThemeBrush("SemanticSuccessBorderBrush", "#6634D399"),
                ThemeBrush("SemanticSuccessBrush", "#34D399"),
                name: "subscriptionBadgeSubscribed"));
        }
        if (favorited)
        {
            badges.Children.Add(SharpBadge(
                T("Favorited"),
                ThemeBrush("SemanticWarningSurfaceBrush", "#26F59E0B"),
                ThemeBrush("SemanticWarningBorderBrush", "#66FBBF24"),
                ThemeBrush("SemanticWarningBrush", "#FBBF24"),
                name: "subscriptionBadgeFavorited"));
        }
        if (githubKind is { } kind)
        {
            badges.Children.Add(SharpBadge(
                T("Kind_" + kind),
                ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
                ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
                ThemeBrush("TextSecondaryBrush", "#B6C1D0"),
                name: "subscriptionBadgeProjectKind",
                tooltip: T("GitHubInstallHint")));
        }
        badges.IsVisible = badges.Children.Count > 0;
    }

    private void ToggleModList()
    {
        if (selected is null) return;
        SaveReadingPosition();
        var readingPosition = readingScroll.Offset;
        var filePosition = fileScroll.Offset;
        main.SetModListCollapsed(!main.InterfacePreferences.ModListCollapsed);
        UpdateResponsiveLayout();
        RestorePosition(readingScroll, readingPosition);
        RestoreFilePosition(filePosition);
        modListToggle.Focus(NavigationMethod.Tab);
    }

    private void UpdatePaging()
    {
        previous.IsEnabled = !listLoading && view.SelectedIndex == 0 && browsePage > 1;
        next.IsEnabled = !listLoading && view.SelectedIndex == 0 && hasNext;
        pageNumber.Text = view.SelectedIndex == 0 ? string.Format(T("PageNumber"), browsePage) : "";
    }
}
