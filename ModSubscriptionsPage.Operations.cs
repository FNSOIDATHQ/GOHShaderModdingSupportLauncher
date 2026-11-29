using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private bool operationBusy, recoveryLoading;
    private ReadingContext? operationContext;
    private enum WorkflowView { None, Tasks, Install, Cleanup, Recovery, Result, LocateInstallation }
    private WorkflowView workflowView;
    private Guid? workflowSubscription, workflowDownload;
    private int operationGeneration;
    private int detailTabGeneration;
    private string? workflowGame;
    private CancellationTokenSource? workflowCancellation;
    private readonly HashSet<Guid> installingDownloads = [];
    private readonly Dictionary<Guid, string> installationErrors = [];
    private sealed record InstallationReviewState(string Game, Guid SubscriptionId, Guid DownloadId,
        string? CandidateRoot, Guid? ReplacementId, string TargetDirectory);
    private InstallationReviewState? installationReview;

    private CancellationToken WorkflowToken
    {
        get
        {
            string? game = main.SubscriptionGameDirectory;
            if (workflowCancellation is null || !string.Equals(game, workflowGame, SubscriptionPaths.Comparison))
            {
                workflowCancellation?.Cancel(); workflowCancellation?.Dispose();
                workflowCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                workflowGame = game;
            }
            return workflowCancellation.Token;
        }
    }

    internal async Task OpenTasksViewAsync()
    {
        if (tasksOpen) return;
        detailTabGeneration++;
        CancelLinkNavigation(); SaveReadingPosition(); CancelRefresh(); CancelTranslation();
        if (operation.Content is null || workflowView == WorkflowView.None)
        {
            await ExecuteAsync(ShowTasksAsync);
            return;
        }
        operationContext = session?.Context;
        tasksOpen = true;
        operation.IsVisible = operationScroll.IsVisible = true;
        listOnly = false;
        SetReadingContext(operationContext);
        RefreshTasks();
        RefreshInstallationPicker();
        UpdateResponsiveLayout();
        RenderStatus();
    }

    internal void HideTasksView()
    {
        if (!tasksOpen) return;
        detailTabGeneration++;
        CancelLinkNavigation(); CancelRefresh(); CancelTranslation();
        tasksOpen = false;
        operation.IsVisible = operationScroll.IsVisible = false;
        if (cacheResetAfterOperation && !operationBusy) { CloseOperation(); return; }
        SelectVisibleContext();
        UpdateResponsiveLayout();
        RenderStatus();
        if (session is { } current)
        {
            if (details.SelectedIndex == 1) RestorePosition(fileScroll, current.FilePosition);
            if (translationPreferences.Enabled) Dispatcher.UIThread.Post(() =>
            { if (session == current && !tasksOpen) RerenderTranslation(); });
        }
    }

    private Task ToggleTasksViewAsync()
    {
        if (tasksOpen)
        {
            HideTasksView();
            return Task.CompletedTask;
        }
        return OpenTasksViewAsync();
    }

    private void CloseOperation()
    {
        if (operation is null) return;
        operationGeneration++;
        if (operation.IsVisible) SetReadingContext(operationContext);
        operationContext = null; workflowView = WorkflowView.None;
        installationPicker = null; renderedInstallationPicker = null;
        installationReview = null;
        workflowSubscription = workflowDownload = null;
        operation.Content = null; operation.IsVisible = false; operationScroll.IsVisible = false;
        tasksOpen = false;
        UpdateResponsiveLayout();
        RenderStatus();
        if (cacheResetAfterOperation)
        {
            cacheResetAfterOperation = false; ClearDetail(); ResumeVisibleCacheReading(); return;
        }
        if (session is { } current) RestorePosition(fileScroll, current.FilePosition);
        if (translationPreferences.Enabled && session is { } expected) Dispatcher.UIThread.Post(() =>
        { if (session == expected && !tasksOpen) RerenderTranslation(); });
    }

    private void ShowOperation(Control content) => SetOperationContent(content, activate: true);

    private void SetOperationContent(Control content, bool activate)
    {
        if (activate)
        {
            CancelLinkNavigation();
            if (!tasksOpen) { operationContext = session?.Context; SaveReadingPosition(); }
            tasksOpen = true;
            listOnly = false;
        }
        operationGeneration++;
        operation.Content = content;
        operation.IsVisible = operationScroll.IsVisible = tasksOpen;
        operationScroll.Offset = default;
        if (operation.IsVisible) { CancelTranslation(); SetReadingContext(operationContext); }
        UpdateTaskGameBadge();
        UpdateResponsiveLayout();
        RenderStatus();
    }

    private void UpdateTaskGameBadge()
    {
        if (taskGameBadge is null) return;
        string? game = main.SubscriptionGameDirectory;
        if (string.IsNullOrWhiteSpace(game))
        {
            taskGameBadge.IsVisible = false;
            return;
        }
        string folderName = Path.GetFileName(game.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        taskGameBadgeText.Text = string.IsNullOrWhiteSpace(folderName) ? game : folderName;
        ToolTip.SetTip(taskGameBadge, T("GameScope") + " " + game);
        taskGameBadge.IsVisible = true;
    }

    private async Task ChangeDetailTabAsync()
    {
        detailTabGeneration++;
        CancelLinkNavigation(); SaveReadingPosition(); CancelRefresh(); CancelTranslation();
        if (chooseFilesCta is not null)
        {
            chooseFilesCta.IsVisible = selected is not null && details.SelectedIndex == 0;
            chooseFilesCta.IsEnabled = selected is not null;
        }
        if (session is { } current)
        {
            current.Tab = Math.Clamp(details.SelectedIndex, 0, 1);
            if (current.Tab == 1) await ExecuteAsync(() => EnsureFilesAsync());
            else RerenderTranslation();
        }
        SelectVisibleContext();
        UpdateResponsiveLayout();
    }

    private StackPanel OperationPanel(string? caption = null, bool taskBack = true)
    {
        var panel = Column();
        panel.Spacing = 12;
        if (taskBack)
        {
            var navigation = new WrapPanel { Name = "subscriptionWorkflowNavigation", ItemSpacing = 8, LineSpacing = 6 };
            var back = Action(T("Back"), ShowTasksAsync, independent: true);
            back.Name = "subscriptionWorkflowBack";
            back.Classes.Add("secondary");
            navigation.Children.Add(back);
            panel.Children.Add(navigation);
        }
        if (caption is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Name = "subscriptionWorkflowTitle",
                Text = caption,
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
                Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA"),
                TextWrapping = TextWrapping.Wrap
            });
        }
        return panel;
    }

    private static UiStepBar BuildStepBar(params (string Key, UiStepState State)[] steps)
    {
        var bar = new UiStepBar();
        bar.SetSteps(steps.Select(step => new UiStepItem(T(step.Key), step.State)).ToArray());
        return bar;
    }

    private bool SameGame(string game) => !disposed && string.Equals(main.SubscriptionGameDirectory, game, SubscriptionPaths.Comparison);
    private bool SameWorkflow(int generation, string game) => SameGame(game) && workflowView != WorkflowView.None && operationGeneration == generation;
    private bool CurrentOperation(int generation, string game) => operation.IsVisible && SameWorkflow(generation, game);

    private static async Task<TValue> DiskReviewAsync<TValue>(Func<TValue> review, CancellationToken token)
    {
        return await Task.Run(async () =>
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                try { return review(); }
                catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { await Task.Delay(100, token); }
            }
        }, token);
    }

    internal Task ShowTasksAsync()
    {
        installationReview = null;
        installationPicker = null; renderedInstallationPicker = null;
        var panel = OperationPanel(taskBack: false);
        if (main.SubscriptionGameDirectory is not { } game)
        {
            panel.Children.Add(new UiInfoBar { Severity = UiSeverity.Warning, Message = T("SelectGame") });
        }
        else
        {
            _ = WorkflowToken;
            if (recovery.Parent is Panel parent) parent.Children.Remove(recovery);
            panel.Children.Add(recovery);
            tasks = Column(); tasks.Spacing = 10; tasks.Name = "subscriptionTaskList"; panel.Children.Add(tasks);
            foreach (var sub in runtime!.Library.Subscriptions.Where(sub => sub.GameDirectory.Equals(game, SubscriptionPaths.Comparison) && sub.State == SubscriptionState.Active))
                runtime.AllowSubscriptionDownloads(sub.Id);
        }
        workflowView = WorkflowView.Tasks; workflowSubscription = workflowDownload = null;
        renderedTaskSignature = null; ShowOperation(panel); RefreshTasks(); _ = RefreshRecoveryAsync();
        return Task.CompletedTask;
    }

    internal Task InstallAsync(GameModSubscription sub, ModDownload download) => PrepareInstallAsync(sub, download);

    private async Task PrepareInstallAsync(GameModSubscription sub, ModDownload download,
        InstallationReviewState? restored = null, bool activate = true)
    {
        if (operationBusy || !SameGame(sub.GameDirectory)) return;
        var token = WorkflowToken;
        int opening = operationGeneration, navigation = detailTabGeneration;
        var pending = await Task.Run(() => runtime!.Installer.PreviewRecovery(sub.GameDirectory), token);
        if (!SameGame(sub.GameDirectory) || token.IsCancellationRequested || opening != operationGeneration || navigation != detailTabGeneration) return;
        if (pending.Length > 0) { await PrepareRecoveryAsync(activate); return; }
        var inspection = await DiskReviewAsync(() => runtime!.Installer.Inspect(sub.Id, download.Id, token), token);
        if (!SameGame(sub.GameDirectory) || token.IsCancellationRequested || opening != operationGeneration || navigation != detailTabGeneration) return;

        var panel = OperationPanel();
        panel.Children.Add(BuildStepBar(
            ("StepDownload", UiStepState.Completed),
            ("StepInspect", UiStepState.Completed),
            ("StepConfirmLocation", UiStepState.Current),
            ("StepComplete", UiStepState.Pending)));

        if (inspection.ManualInstallReason is not null || inspection.Candidates.Length == 0)
        {
            panel.Children.Add(new UiInfoBar
            {
                Severity = UiSeverity.Warning,
                Title = T("PlacementCheckFailed"),
                Message = inspection.ManualInstallReason
            });
            SetOperationContent(panel, activate); return;
        }

        if (restored is not null && (restored.SubscriptionId != sub.Id || restored.DownloadId != download.Id ||
            !restored.Game.Equals(sub.GameDirectory, SubscriptionPaths.Comparison))) restored = null;
        int rootIndex = restored is null ? inspection.Candidates.Length == 1 ? 0 : -1 :
            Array.FindIndex(inspection.Candidates, candidate => candidate.RootPath == restored.CandidateRoot);
        int replacementIndex = 0;
        if (restored?.ReplacementId is { } replacementId)
        {
            int found = Array.FindIndex(sub.Installations, installation => installation.Id == replacementId);
            replacementIndex = found >= 0 ? found + 1 : -1;
        }

        var configFields = new StackPanel { Spacing = 10 };
        var rootChoice = new ComboBox
        {
            Name = "subscriptionInstallRoot",
            ItemsSource = inspection.Candidates.Select(item => item.PreserveAsFile ? T("OriginalFilePlacement") : item.RootPath.Length == 0 ? T("EntirePackage") : item.RootPath).ToArray(),
            PlaceholderText = T("ChooseRoot"),
            SelectedIndex = rootIndex,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        configFields.Children.Add(new TextBlock { Text = T("PlacementLayout"), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA") });
        configFields.Children.Add(rootChoice);

        var replacements = new ComboBox
        {
            Name = "subscriptionInstallMode",
            ItemsSource = new[] { T("NewInstall") }.Concat(sub.Installations.Select(item => T("Replace") + " " + item.DirectoryPath)).ToArray(),
            SelectedIndex = replacementIndex,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        configFields.Children.Add(replacements);

        var target = new TextBox
        {
            Name = "subscriptionInstallDirectory",
            MaxLength = 120,
            IsReadOnly = replacementIndex > 0,
            Text = restored?.TargetDirectory ?? (rootChoice.SelectedIndex >= 0 ? inspection.Candidates[rootChoice.SelectedIndex].DirectoryName : "")
        };
        configFields.Children.Add(new TextBlock { Text = T("TargetFolder"), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA") });
        configFields.Children.Add(target);

        var configCard = new Border
        {
            CornerRadius = new CornerRadius(0),
            Background = ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
            BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12),
            Child = configFields
        };
        panel.Children.Add(configCard);

        var preview = Column(); preview.Spacing = 8; preview.Name = "subscriptionPlacementPreview"; panel.Children.Add(preview);
        var error = new TextBlock
        {
            Name = "subscriptionInstallError",
            FontSize = 13,
            Foreground = ThemeBrush("SemanticDangerBrush", "#F87171"),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        panel.Children.Add(error);

        var install = new Button
        {
            Name = "subscriptionConfirmInstall",
            Content = T("ConfirmInstall"),
            IsEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        install.Classes.Add("primary");
        panel.Children.Add(install);

        var rulesExpander = new Expander
        {
            Header = Text("\uE946 " + T("PlacementRules"), 13),
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Text(T("PlacementBoundary"), 12.5),
                    Text(T("GameScope") + " " + sub.GameDirectory, 12)
                }
            },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        panel.Children.Add(rulesExpander);
        panel.Children.Add(AuthorNotes(inspection.AuthorInstructions));

        workflowView = WorkflowView.Install; workflowSubscription = sub.Id; workflowDownload = download.Id;
        SetOperationContent(panel, activate);
        int generation = operationGeneration, reviewGeneration = 0;
        ModInstallRequest? reviewedRequest = null;

        void SetInstallError(string message)
        {
            error.Text = message;
            error.IsVisible = !string.IsNullOrWhiteSpace(message);
        }

        async Task ReviewTargetAsync()
        {
            if (!SameWorkflow(generation, sub.GameDirectory)) return;
            int review = ++reviewGeneration;
            installationReview = new(sub.GameDirectory, sub.Id, download.Id,
                rootChoice.SelectedIndex >= 0 ? inspection.Candidates[rootChoice.SelectedIndex].RootPath : null,
                replacements.SelectedIndex > 0 ? sub.Installations[replacements.SelectedIndex - 1].Id :
                    replacements.SelectedIndex < 0 ? restored?.ReplacementId : null, target.Text ?? "");
            reviewedRequest = null; install.IsEnabled = false; preview.Children.Clear(); SetInstallError("");
            if (rootChoice.SelectedIndex < 0) { SetInstallError(T("ChooseRoot")); return; }
            if (replacements.SelectedIndex < 0) { SetInstallError(T("ChooseInstallMode")); return; }
            var candidate = inspection.Candidates[rootChoice.SelectedIndex];
            Guid? replacement = replacements.SelectedIndex > 0 ? sub.Installations[replacements.SelectedIndex - 1].Id : null;
            var request = new ModInstallRequest(sub.Id, download.Id, candidate.RootPath, true, replacement, target.Text ?? "", candidate);
            try
            {
                await Task.Delay(100, token);
                if (review != reviewGeneration || !SameWorkflow(generation, sub.GameDirectory)) return;
                var plan = await DiskReviewAsync(() => runtime!.Installer.PreviewPlacement(request, token), token);
                if (review != reviewGeneration || !SameWorkflow(generation, sub.GameDirectory)) return;

                var destCard = new Border
                {
                    CornerRadius = new CornerRadius(0),
                    Background = ThemeBrush("SurfaceSubtleBrush", "#A6181D25"),
                    BorderBrush = ThemeBrush("SurfaceBorderBrush", "#29FFFFFF"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 10),
                    Child = new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = T("Destination") + " " + plan.Destination,
                                FontSize = 13.5,
                                FontWeight = FontWeight.Medium,
                                Foreground = ThemeBrush("TextPrimaryBrush", "#F3F6FA"),
                                TextWrapping = TextWrapping.Wrap
                            },
                            new TextBlock
                            {
                                Text = string.Format(T("PlacementScope"), candidate.Files.Length, FormatBytes(candidate.SizeBytes), plan.Previous?.OwnedFiles.Length ?? 0),
                                FontSize = 12.5,
                                Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0"),
                                TextWrapping = TextWrapping.Wrap
                            }
                        }
                    }
                };
                preview.Children.Add(destCard);

                if (!ModInspectionService.IsValidLoadId(Path.GetFileName(plan.Destination)))
                {
                    var warningText = Text(T("InvalidLoadDirectory"), 12.5);
                    warningText.Name = "subscriptionLoadDirectoryWarning";
                    warningText.Foreground = ThemeBrush("SemanticWarningBrush", "#FBBF24");
                    preview.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(0),
                        Background = ThemeBrush("SemanticWarningSurfaceBrush", "#26F59E0B"),
                        BorderBrush = ThemeBrush("SemanticWarningBorderBrush", "#66FBBF24"),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(10, 8),
                        Child = warningText
                    });
                }
                if (plan.Previous is not null)
                {
                    preview.Children.Add(new UiInfoBar
                    {
                        Severity = UiSeverity.Warning,
                        Message = T("ReplacementBoundary")
                    });
                }
                var paths = Column(); paths.Spacing = 2;
                foreach (string path in candidate.Files)
                {
                    var itemText = Text(path, 12);
                    itemText.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
                    paths.Children.Add(itemText);
                }
                preview.Children.Add(new Expander { Header = T("FileDetails") + $" ({candidate.Files.Length})", Content = paths, HorizontalAlignment = HorizontalAlignment.Stretch });
                reviewedRequest = request; install.IsEnabled = !operationBusy;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { if (review == reviewGeneration && SameWorkflow(generation, sub.GameDirectory)) SetInstallError(T("PlacementCheckFailed") + ": " + ex.Message); }
        }

        rootChoice.SelectionChanged += async (_, _) =>
        {
            if (!SameWorkflow(generation, sub.GameDirectory)) return;
            if (replacements.SelectedIndex == 0 && rootChoice.SelectedIndex >= 0) target.Text = inspection.Candidates[rootChoice.SelectedIndex].DirectoryName;
            await ReviewTargetAsync();
        };
        replacements.SelectionChanged += async (_, _) =>
        {
            if (!SameWorkflow(generation, sub.GameDirectory)) return;
            target.IsReadOnly = replacements.SelectedIndex > 0;
            target.Text = replacements.SelectedIndex > 0 ? Path.GetFileName(sub.Installations[replacements.SelectedIndex - 1].DirectoryPath) :
                rootChoice.SelectedIndex >= 0 ? inspection.Candidates[rootChoice.SelectedIndex].DirectoryName : "";
            await ReviewTargetAsync();
        };
        target.TextChanged += async (_, _) => await ReviewTargetAsync();
        install.Click += async (_, _) =>
        {
            if (operationBusy || reviewedRequest is not { } request || !CurrentOperation(generation, sub.GameDirectory) || token.IsCancellationRequested) return;
            operationBusy = true; installingDownloads.Add(download.Id); installationErrors.Remove(download.Id);
            install.IsEnabled = false; rootChoice.IsEnabled = replacements.IsEnabled = target.IsEnabled = false;
            SetInstallError(T("Installing")); preview.Children.Add(new ProgressBar { IsIndeterminate = true });
            string? failure = null;
            try
            {
                var installed = await Task.Run(() => runtime!.Installer.Install(request, token), token);
                await runtime!.RefreshLibraryAsync(lifetime.Token);
                if (SameWorkflow(generation, sub.GameDirectory)) ShowInstallationResult(sub, download, installed, activate: operation.IsVisible);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                installationErrors[download.Id] = ex.Message;
                failure = ex.Message;
                if (SameWorkflow(generation, sub.GameDirectory)) SetInstallError(T("Failed") + ": " + ex.Message);
            }
            finally
            {
                operationBusy = false; installingDownloads.Remove(download.Id);
                rootChoice.IsEnabled = replacements.IsEnabled = target.IsEnabled = true;
                if (SameWorkflow(generation, sub.GameDirectory)) await ReviewTargetAsync();
                if (failure is not null && SameWorkflow(generation, sub.GameDirectory)) SetInstallError(T("Failed") + ": " + failure);
                if (cacheResetAfterOperation && !operation.IsVisible) CloseOperation();
                runtime!.NotifyChanged();
            }
        };
        await ReviewTargetAsync();
    }

    private Expander AuthorNotes(string instructions)
    {
        var content = Column(); AddReadable(content, instructions.Length == 0 ? T("NoAuthorNotes") : instructions);
        return new Expander { Name = "subscriptionAuthorNotes", Header = Text(T("AuthorNotes"), 13), Content = content, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    private void ShowInstallationResult(GameModSubscription sub, ModDownload download, ModInstallation installed, bool activate)
    {
        var panel = OperationPanel(T("PlacementComplete"));
        panel.Children.Insert(1, BuildStepBar(
            ("StepDownload", UiStepState.Completed),
            ("StepInspect", UiStepState.Completed),
            ("StepConfirmLocation", UiStepState.Completed),
            ("StepComplete", UiStepState.Completed)));
        panel.Children.Add(new UiInfoBar
        {
            Severity = UiSeverity.Success,
            Title = T("PlacementComplete"),
            Message = installed.DirectoryPath
        });
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        var viewManager = Action(T("ViewManager"), () => OpenInstallationInManagerAsync(sub.Id, installed.Id), independent: true);
        viewManager.Classes.Add("primary");
        var openInstall = Action(T("OpenInstallation"), () => { OpenDirectory(installed.DirectoryPath); return Task.CompletedTask; }, independent: true);
        openInstall.Classes.Add("secondary");
        actions.Children.Add(viewManager);
        actions.Children.Add(openInstall);
        panel.Children.Add(actions);
        AddLocalInspection(panel, runtime!.Library.Subscriptions.SingleOrDefault(item => item.Id == sub.Id), download.Id);
        workflowView = WorkflowView.Result; SetOperationContent(panel, activate);
    }

    private static void OpenDirectory(string path)
    {
        ManagedModFiles.EnsureSafe(path);
        if (Directory.Exists(path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }

    private Task UnsubscribeAsync() => Subscription() is { } sub ? ReviewUnsubscribeAsync(sub.Id) : Task.CompletedTask;

    internal Task ReviewUnsubscribeAsync(Guid subscriptionId, Guid? downloadId = null) => PrepareUnsubscribeAsync(subscriptionId, activate: true, downloadId);

    private async Task PrepareUnsubscribeAsync(Guid subscriptionId, bool activate, Guid? downloadId = null)
    {
        if (operationBusy || runtime!.Library.Subscriptions.SingleOrDefault(item => item.Id == subscriptionId) is not { } sub || !SameGame(sub.GameDirectory)) return;
        if (downloadId is { } fileId && (sub.State != SubscriptionState.Active ||
            sub.Downloads.SingleOrDefault(item => item.Id == fileId) is not { State: not (DownloadState.Pending or DownloadState.Downloading) })) return;
        var token = WorkflowToken; int opening = operationGeneration, navigation = detailTabGeneration;
        var panel = OperationPanel();

        if (downloadId is null && sub.Downloads.Any(item => item.State is DownloadState.Pending or DownloadState.Downloading))
        {
            panel.Children.Add(BuildStepBar(
                ("StepPrepareCleanup", UiStepState.Current),
                ("StepReviewCleanup", UiStepState.Pending),
                ("StepComplete", UiStepState.Pending)));
            panel.Children.Add(new UiInfoBar { Severity = UiSeverity.Warning, Message = T("StopTasksFirst") });
            var stop = new Button { Name = "subscriptionStopTasks", Content = T("StopAndPreview"), HorizontalAlignment = HorizontalAlignment.Left };
            stop.Classes.Add("primary");
            panel.Children.Add(stop);
            var stopStatus = Text("", 13);
            stopStatus.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
            panel.Children.Add(stopStatus);
            workflowView = WorkflowView.Cleanup; workflowSubscription = sub.Id; workflowDownload = downloadId;
            SetOperationContent(panel, activate); int stopping = operationGeneration;
            stop.Click += async (_, _) =>
            {
                if (operationBusy || !CurrentOperation(stopping, sub.GameDirectory)) return;
                operationBusy = true; stop.IsEnabled = false; stopStatus.Text = T("StoppingTasks");
                try
                {
                    await runtime.StopSubscriptionTasksAsync(sub, token);
                    operationBusy = false;
                    if (SameWorkflow(stopping, sub.GameDirectory)) await PrepareUnsubscribeAsync(sub.Id, activate: operation.IsVisible, downloadId);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { if (SameWorkflow(stopping, sub.GameDirectory)) stopStatus.Text = T("Failed") + ": " + ex.Message; }
                finally { operationBusy = false; stop.IsEnabled = true; runtime.NotifyChanged(); }
            };
            return;
        }
        if (downloadId is { } checking) await runtime.WaitForDownloadPreparationAsync(checking, token);
        var pending = await Task.Run(() => runtime.Installer.PreviewRecovery(sub.GameDirectory), token);
        if (!SameGame(sub.GameDirectory) || token.IsCancellationRequested || opening != operationGeneration || activate && navigation != detailTabGeneration) return;
        if (pending.Length > 0) { await PrepareRecoveryAsync(activate); return; }
        var plan = await DiskReviewAsync(() => runtime.Installer.PreviewUnsubscribe(sub.Id, downloadId), token);
        if (!SameGame(sub.GameDirectory) || token.IsCancellationRequested || opening != operationGeneration || activate && navigation != detailTabGeneration) return;

        panel.Children.Add(BuildStepBar(
            ("StepPrepareCleanup", UiStepState.Completed),
            ("StepReviewCleanup", UiStepState.Current),
            ("StepComplete", UiStepState.Pending)));

        if (downloadId is { } selectedFile)
        {
            var fileTitle = Text(sub.Downloads.Single(item => item.Id == selectedFile).File.Name, 16);
            fileTitle.FontWeight = FontWeight.SemiBold;
            panel.Children.Add(fileTitle);
        }

        panel.Children.Add(new UiInfoBar { Severity = UiSeverity.Info, Message = T("CleanupSummary") });

        var metrics = new WrapPanel { ItemSpacing = 12, LineSpacing = 8 };
        metrics.Children.Add(MetricCard(T("WillDelete"), plan.Files.Length.ToString(), ThemeBrush("SemanticDangerBrush", "#F87171")));
        metrics.Children.Add(MetricCard(T("WillKeep"), plan.PreservedPaths.Length.ToString(), ThemeBrush("SemanticSuccessBrush", "#34D399")));
        panel.Children.Add(metrics);

        foreach (var reason in plan.BlockingReasons)
        {
            panel.Children.Add(new UiInfoBar { Severity = UiSeverity.Error, Title = T("Blocked"), Message = reason });
        }

        var error = new TextBlock
        {
            FontSize = 13,
            Foreground = ThemeBrush("SemanticDangerBrush", "#F87171"),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        panel.Children.Add(error);

        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        var confirm = new Button
        {
            Name = "subscriptionConfirmRemoval",
            Content = Text(T("ConfirmRemoval")),
            IsEnabled = plan.BlockingReasons.Length == 0
        };
        confirm.Classes.Add("danger");
        actions.Children.Add(confirm);
        var refreshCleanup = Action(T("RefreshCleanup"), () => ReviewUnsubscribeAsync(sub.Id, downloadId), independent: true);
        refreshCleanup.Classes.Add("secondary");
        actions.Children.Add(refreshCleanup);
        panel.Children.Add(actions);

        AddCleanupGroups(panel, sub, plan.Files.Select(file => file.Path), T("WillDelete"));
        AddCleanupGroups(panel, sub, plan.PreservedPaths, T("WillKeep"));

        panel.Children.Add(new Expander
        {
            Header = Text("\uE946 " + T("CleanupRules"), 13),
            Content = Text(T("CleanupBoundary"), 12.5),
            HorizontalAlignment = HorizontalAlignment.Stretch
        });

        workflowView = WorkflowView.Cleanup; workflowSubscription = sub.Id; workflowDownload = downloadId;
        SetOperationContent(panel, activate); int generation = operationGeneration;
        confirm.Click += async (_, _) =>
        {
            if (operationBusy || !CurrentOperation(generation, sub.GameDirectory) || token.IsCancellationRequested || plan.BlockingReasons.Length > 0) return;
            operationBusy = true; confirm.IsEnabled = false;
            error.Text = T("Cleaning"); error.IsVisible = true;
            try
            {
                await Task.Run(() => runtime.Installer.Unsubscribe(plan, token), token);
                await runtime.RefreshLibraryAsync(lifetime.Token);
                if (downloadId is { } removed) runtime.RecheckDownload(removed);
                if (SameWorkflow(generation, sub.GameDirectory))
                {
                    var result = OperationPanel(T("CleanupComplete"));
                    result.Children.Insert(1, BuildStepBar(
                        ("StepPrepareCleanup", UiStepState.Completed),
                        ("StepReviewCleanup", UiStepState.Completed),
                        ("StepComplete", UiStepState.Completed)));
                    var resultMetrics = new WrapPanel { ItemSpacing = 12, LineSpacing = 8 };
                    resultMetrics.Children.Add(MetricCard(T("WillDelete"), plan.Files.Length.ToString(), ThemeBrush("TextPrimaryBrush", "#F3F6FA")));
                    resultMetrics.Children.Add(MetricCard(T("WillKeep"), plan.PreservedPaths.Length.ToString(), ThemeBrush("SemanticSuccessBrush", "#34D399")));
                    result.Children.Add(resultMetrics);
                    AddCleanupGroups(result, sub, plan.PreservedPaths, T("WillKeep"));
                    workflowView = WorkflowView.Result; SetOperationContent(result, activate: operation.IsVisible);
                    RefreshTracking(); RenderModList(view.SelectedIndex == 0 ? browseItems : LibraryItems());
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (SameWorkflow(generation, sub.GameDirectory))
                {
                    error.Text = T("CleanupIncomplete") + ": " + ex.Message; error.IsVisible = true;
                    var cont = Action(T("ContinueCleanup"), () => ReviewUnsubscribeAsync(sub.Id, downloadId), independent: true);
                    cont.Classes.Add("secondary");
                    panel.Children.Add(cont);
                }
            }
            finally { operationBusy = false; if (cacheResetAfterOperation && !operation.IsVisible) CloseOperation(); runtime.NotifyChanged(); }
        };
    }

    private void AddCleanupGroups(StackPanel panel, GameModSubscription sub, IEnumerable<string> paths, string action)
    {
        string Group(string path) => sub.Installations.Select(item => item.DirectoryPath)
            .FirstOrDefault(directory => path.StartsWith(directory + Path.DirectorySeparatorChar, SubscriptionPaths.Comparison)) ??
            sub.Downloads.Select(item => ModDownloadService.DownloadDirectory(sub.GameDirectory, item.Id))
            .FirstOrDefault(directory => path.StartsWith(directory + Path.DirectorySeparatorChar, SubscriptionPaths.Comparison)) ?? Path.GetDirectoryName(path)!;
        foreach (var group in paths.GroupBy(Group, StringComparer.OrdinalIgnoreCase))
        {
            var details = Column(); details.Spacing = 2;
            foreach (string path in group)
            {
                var line = Text(path, 12);
                line.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
                details.Children.Add(line);
            }
            panel.Children.Add(new Expander { Header = Text(action + $" ({group.Count()}) · " + group.Key, 13), Content = details, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
    }

    private async Task RefreshRecoveryAsync()
    {
        if (runtime?.Ready.IsCompletedSuccessfully != true || main.SubscriptionGameDirectory is not { } game || recoveryLoading) return;
        recoveryLoading = true;
        try
        {
            var operations = await Task.Run(() => runtime.Installer.PreviewRecovery(game), lifetime.Token);
            if (!SameGame(game)) return;
            recovery.Children.Clear();
            pendingRecoveryAlert = operations.Length > 0;
            pageStatus.Remove("recovery"); RenderStatus();
            if (operations.Length == 0) return;
            var recoveryBar = new UiInfoBar
            {
                Severity = UiSeverity.Warning,
                Title = T("UnfinishedOperations"),
                Message = T("RecoveryScope"),
                ActionText = T("Recover")
            };
            recoveryBar.ActionClicked += async (_, _) => await RunAsync(ReviewRecoveryAsync);
            recovery.Children.Add(recoveryBar);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (SameGame(game))
            {
                recovery.Children.Clear();
                pendingRecoveryAlert = false;
                ReportNotice(T("RecoveryReadFailed") + ": " + ex.Message, failure: true, key: "recovery", retry: RefreshRecoveryAsync);
            }
        }
        finally
        {
            recoveryLoading = false;
            if (!disposed && !SameGame(game)) _ = RefreshRecoveryAsync();
        }
    }

    private Task ReviewRecoveryAsync() => PrepareRecoveryAsync(activate: true);

    private async Task PrepareRecoveryAsync(bool activate)
    {
        if (operationBusy || main.SubscriptionGameDirectory is not { } game) return;
        var token = WorkflowToken;
        int opening = operationGeneration, navigation = detailTabGeneration;
        var pending = await Task.Run(() => runtime!.Installer.PreviewRecovery(game), token);
        if (!SameGame(game) || token.IsCancellationRequested || opening != operationGeneration || activate && navigation != detailTabGeneration) return;

        var panel = OperationPanel(T("Recover"));
        panel.Children.Insert(1, BuildStepBar(
            ("StepDetectRecovery", UiStepState.Completed),
            ("StepConfirmRecovery", UiStepState.Current),
            ("StepComplete", UiStepState.Pending)));
        panel.Children.Add(new UiInfoBar { Severity = UiSeverity.Warning, Message = T("RecoveryScope") });

        foreach (var item in pending)
        {
            var sub = runtime!.Library.Subscriptions.SingleOrDefault(sub => sub.Id == item.SubscriptionId);
            string title = sub is not null
                ? runtime.Library.Mods.SingleOrDefault(mod => mod.Id == sub.Source)?.Title ?? sub.Source.RemoteId
                : T("Recovery_" + item.Kind);
            var itemPaths = Column(); itemPaths.Spacing = 2;
            foreach (var path in item.Paths)
            {
                var line = Text(path, 12);
                line.Foreground = ThemeBrush("TextSecondaryBrush", "#B6C1D0");
                itemPaths.Children.Add(line);
            }
            panel.Children.Add(new Expander
            {
                Header = Text($"{T("Recovery_" + item.Kind)} · {title} ({item.Paths.Length})", 13),
                Content = itemPaths,
                HorizontalAlignment = HorizontalAlignment.Stretch
            });
        }

        var downloads = runtime!.Library.Subscriptions.Where(sub => sub.GameDirectory.Equals(game, SubscriptionPaths.Comparison))
            .SelectMany(sub => sub.Downloads).Where(item => item.State is DownloadState.Pending or DownloadState.Downloading).ToArray();
        if (downloads.Length > 0)
        {
            var downloadNames = Column(); downloadNames.Spacing = 2;
            foreach (var download in downloads) downloadNames.Children.Add(Text(download.File.Name, 12));
            panel.Children.Add(new Expander
            {
                Header = Text(T("RecoveryDownloads") + $" ({downloads.Length})", 13),
                Content = downloadNames,
                HorizontalAlignment = HorizontalAlignment.Stretch
            });
        }

        var error = new TextBlock { FontSize = 13, Foreground = ThemeBrush("SemanticDangerBrush", "#F87171"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        panel.Children.Add(error);
        bool isRemoval = pending.Any(item => item.Kind == "ContinueRemoval");
        var confirm = new Button
        {
            Name = "subscriptionConfirmRecovery",
            IsEnabled = pending.Length > 0,
            Content = Text(T(isRemoval ? "ConfirmRecoveryRemoval" : "ConfirmRecovery")),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        confirm.Classes.Add(isRemoval ? "danger" : "primary");
        panel.Children.Add(confirm);
        int generation = 0;
        confirm.Click += async (_, _) =>
        {
            if (operationBusy || !CurrentOperation(generation, game) || token.IsCancellationRequested) return;
            operationBusy = true; confirm.IsEnabled = false;
            try
            {
                await runtime!.RecoverAgainAsync(game, token, pending);
                if (SameWorkflow(generation, game) && !token.IsCancellationRequested) { CloseOperation(); RefreshTasks(); RefreshTracking(); await RefreshRecoveryAsync(); }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { if (SameWorkflow(generation, game) && !token.IsCancellationRequested) { error.Text = T("Failed") + ": " + ex.Message; error.IsVisible = true; } }
            finally { operationBusy = false; confirm.IsEnabled = true; runtime!.NotifyChanged(); }
        };
        workflowView = WorkflowView.Recovery; SetOperationContent(panel, activate); generation = operationGeneration;
    }
}
