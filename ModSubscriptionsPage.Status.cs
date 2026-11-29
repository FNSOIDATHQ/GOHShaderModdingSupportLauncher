using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private readonly ModPageStatus pageStatus = new();
    private Border statusDetails = null!;
    private StackPanel statusEntries = null!;
    private Button statusToggle = null!;
    private UiInfoBar alertBar = null!;
    private Func<Task>? alertAction;
    private string? dismissedAlertSignature;
    private bool pendingRecoveryAlert;
    private readonly Dictionary<string, Func<Task>> statusRetries = [];

    private ModPageScope StatusScope(string document = "") => new(main.SubscriptionGameDirectory, SelectedProvider, selected?.Id, document);

    private static string ContentLabel<TContent>(ContentState<TContent> state) where TContent : class =>
        T(state.Label) + (state.Address is { } address ? " · " + address.AbsolutePath : "");

    private void ResetStatus()
    {
        pageStatus.Reset(); statusRetries.Clear();
        dismissedAlertSignature = null;
        if (statusDetails is not null) statusDetails.IsVisible = false;
        RenderStatus();
    }

    private ModPageOperation BeginStatus(string key, string phase, string document = "", string message = "")
    {
        statusRetries.Remove(key);
        var operation = pageStatus.Begin(key, StatusScope(document), phase, message);
        RenderStatus();
        return operation;
    }

    private void EndStatus(ModPageOperation operation, ModPageOperationState state, string message = "", string phase = "Completed", Func<Task>? retry = null)
    {
        if (!pageStatus.Update(operation, phase, message, state)) return;
        if (retry is null) statusRetries.Remove(operation.Key); else statusRetries[operation.Key] = retry;
        RenderStatus();
    }

    private void ReportNotice(string message, bool failure = false, string key = "action", Func<Task>? retry = null, bool attention = false)
    {
        var operation = BeginStatus(key, "Completed");
        EndStatus(operation, failure ? ModPageOperationState.Failed : attention ? ModPageOperationState.Warning : ModPageOperationState.Succeeded, message, retry: retry);
    }

    private void ReportResult<T>(ModPageOperation operation, ModSourceResult<T> result, Func<Task>? retry = null)
    {
        retry ??= ApplySearchAsync;
        string message = ReadStatus(result, retry);
        if (result.CacheWarning is { Length: > 0 } warning) message += " · " + warning;
        EndStatus(operation, result.IsSuccess && !result.IsStale
            ? result.CacheWarning is null ? ModPageOperationState.Succeeded : ModPageOperationState.Warning
            : result.Content is null ? ModPageOperationState.Failed : ModPageOperationState.Warning, message,
            retry: result.IsSuccess && !result.IsStale ? null : retry);
    }

    private void RenderStatus()
    {
        if (status is null || disposed) return;
        var entries = pageStatus.Operations.ToArray();
        int running = entries.Count(item => item.State == ModPageOperationState.Running);
        int issues = entries.Count(item => item.State is ModPageOperationState.Failed or ModPageOperationState.Warning);
        var translation = entries.SingleOrDefault(item => item.State == ModPageOperationState.Running && item.Phase == "Translation" && running == 1 && issues == 0);
        status.Text = translation is { Message.Length: > 0 } ? translation.Message
            : running > 0 ? string.Format(T(issues > 0 ? "StatusRunningIssues" : "StatusRunning"), running, issues)
            : issues > 0 ? string.Format(T("StatusIssues"), issues)
            : entries.LastOrDefault(item => item.Key == "action" && item.State == ModPageOperationState.Succeeded)?.Message
                ?? (entries.Any(item => item.State == ModPageOperationState.Succeeded) ? T("StatusCompleted") : T("Ready"));
        ToolTip.SetTip(statusToggle, status.Text + " · " + T("StatusDetails"));
        RenderAlertBar(entries);
        if (statusDetails.IsVisible) RenderStatusDetails();
    }

    private void RenderAlertBar(ModPageOperation[] entries)
    {
        if (alertBar is null) return;
        var issue = entries
            .Where(item => item.State is ModPageOperationState.Failed or ModPageOperationState.Warning)
            .OrderByDescending(item => item.State == ModPageOperationState.Failed)
            .ThenByDescending(item => item.Id)
            .FirstOrDefault();

        if (issue is not null)
        {
            string message = issue.Message.Length > 0 ? issue.Message : T("StatusState_" + issue.State);
            string signature = $"op:{issue.Id}:{issue.State}:{message}";
            if (signature == dismissedAlertSignature)
            {
                alertBar.IsVisible = false;
                return;
            }
            alertBar.Severity = issue.State == ModPageOperationState.Failed ? UiSeverity.Error : UiSeverity.Warning;
            alertBar.Title = string.Join(" · ", new[] { issue.Scope.Document, T("StatusPhase_" + issue.Phase) }.Where(v => !string.IsNullOrEmpty(v)));
            if (string.IsNullOrWhiteSpace(alertBar.Title)) alertBar.Title = T("AlertErrorTitle");
            alertBar.Message = message;
            if (statusRetries.TryGetValue(issue.Key, out var retry))
            {
                alertAction = retry;
                alertBar.ActionText = T("RetryContent");
            }
            else
            {
                alertAction = null;
                alertBar.ActionText = null;
            }
            alertBar.Tag = signature;
            alertBar.IsClosable = true;
            alertBar.IsVisible = true;
            return;
        }

        if (pendingRecoveryAlert && !tasksOpen)
        {
            const string recoverySig = "recovery:pending";
            if (recoverySig == dismissedAlertSignature)
            {
                alertBar.IsVisible = false;
                return;
            }
            alertBar.Severity = UiSeverity.Warning;
            alertBar.Title = T("AlertRecoveryTitle");
            alertBar.Message = T("RecoveryScope");
            alertAction = ReviewRecoveryAsync;
            alertBar.ActionText = T("Recover");
            alertBar.Tag = recoverySig;
            alertBar.IsClosable = true;
            alertBar.IsVisible = true;
            return;
        }

        alertAction = null;
        alertBar.IsVisible = false;
    }

    private void RenderStatusDetails()
    {
        statusEntries.Children.Clear();
        if (Subscription() is { } subscription)
        {
            var tracking = Column(); tracking.Spacing = 3;
            tracking.Children.Add(Text(T("LastCheck") + ": " + (subscription.Files.LastSuccessfulCheck?.ToLocalTime().ToString("g") ?? T("Never")), 12));
            tracking.Children.Add(Text(T("Updates") + $": {UpdateCount(subscription)}", 12));
            if (subscription.State != SubscriptionState.Active)
            {
                tracking.Children.Add(Text(T("CleanupIncomplete"), 12));
                foreach (var installation in subscription.Installations.Where(item => !string.IsNullOrEmpty(item.Error)))
                    tracking.Children.Add(Text(Path.GetFileName(installation.DirectoryPath) + " · " + installation.Error, 12));
            }
            statusEntries.Children.Add(tracking);
        }
        foreach (var item in pageStatus.Operations.OrderByDescending(item => item.State is ModPageOperationState.Failed or ModPageOperationState.Warning)
            .ThenByDescending(item => item.Id))
        {
            var row = Column(); row.Spacing = 3;
            row.Children.Add(Text(string.Join(" · ", new[] { item.Scope.Provider, item.Scope.Mod?.RemoteId,
                item.Scope.Document, T("StatusPhase_" + item.Phase) }.Where(value => !string.IsNullOrEmpty(value))), 12));
            row.Children.Add(Text(item.Message.Length > 0 ? item.Message : T("StatusState_" + item.State), 12));
            if (item.Scope.Game is { } game) row.Children.Add(Text(T("GameScope") + " " + game, 11));
            if (statusRetries.TryGetValue(item.Key, out var retry))
                row.Children.Add(Action(T("RetryContent"), retry, independent: true));
            statusEntries.Children.Add(row);
        }
        if (statusEntries.Children.Count == 0) statusEntries.Children.Add(Text(T("Ready")));
    }

    private void BuildStatusDetails(Grid root)
    {
        statusEntries = Column();
        statusDetails = new Border
        {
            Name = "subscriptionStatusDetails",
            IsVisible = false,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(0),
            BorderThickness = new Thickness(1),
            BorderBrush = ThemeBrush("SurfaceBorderStrongBrush", "#42FFFFFF"),
            Background = ThemeBrush("SurfaceElevatedBrush", "#E8262C37"),
            ZIndex = 2,
            MaxWidth = 640,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new ScrollViewer
            {
                Content = statusEntries,
                MaxHeight = 160,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            }
        };
        Grid.SetRow(statusDetails, 5); root.Children.Add(statusDetails);
    }
}
