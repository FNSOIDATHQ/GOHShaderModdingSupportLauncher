using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

public sealed partial class ModSubscriptionsPage
{
    private void UpdateSearchScope()
    {
        keyword.PlaceholderText = T(source.SelectedIndex == 2 ? "MowSearchPlaceholder" : "SearchPlaceholder");
        ToolTip.SetTip(keyword, source.SelectedIndex == 2 ? T("MowSearchScope") : null);
    }

    private void AddPageNotice(RemoteMod mod, CancellationToken token)
    {
        if (Subscription(mod) is not { } subscription || ModUpdateCheckService.GetPageNotice(subscription) is not { } notice) return;
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        var openOriginal = Action(T("Original"), () => { OpenUrl(mod.PageUrl); return Task.CompletedTask; });
        openOriginal.Classes.Add("secondary");
        actions.Children.Add(openOriginal);
        foreach (var state in new[] { FileNoticeState.Read, FileNoticeState.Ignored })
        {
            var button = Action(T(state == FileNoticeState.Read ? "MarkRead" : "Ignore"), async () =>
            {
                await Task.Run(() => runtime!.Updates.AcknowledgePage(subscription.Id, notice.Revision, state), token);
                await runtime!.RefreshLibraryAsync(token);
                token.ThrowIfCancellationRequested();
                runtime.NotifyChanged(); RefreshTracking(); RenderFiles(mod, token);
            });
            button.Classes.Add("secondary");
            actions.Children.Add(button);
        }
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(new UiInfoBar { Severity = UiSeverity.Warning, Message = T("PageOrLinkChanged") });
        content.Children.Add(actions);
        fileNotice.Children.Add(content);
    }
}
