using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using GOHShaderModdingSupportLauncher.Properties;

namespace GOHShaderModdingSupportLauncher;

internal enum MessageBoxButton { OK, YesNo }
internal enum MessageBoxImage { Information, Warning, Error }
internal enum MessageBoxResult { None, Yes, No }

internal static class MessageBox
{
    public static void Show(string message, string title,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.Information,
        bool attachToMainWindow = true)
    {
        var owner = attachToMainWindow
            ? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow : null;
        Show(owner, message, title, buttons, image);
    }

    public static void Show(Window? owner, string message, string title,
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.Information)
    {
        var dialog = Create(message, title, buttons, image);
        if (owner?.IsVisible == true) _ = dialog.ShowDialog(owner);
        else dialog.Show();
    }

    public static async Task<MessageBoxResult> ConfirmAsync(Window owner, string message, string title,
        MessageBoxImage image = MessageBoxImage.Information)
    {
        var dialog = Create(message, title, MessageBoxButton.YesNo, image);
        return await dialog.ShowDialog<MessageBoxResult>(owner);
    }

    internal static Window Create(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        var severity = image switch
        {
            MessageBoxImage.Warning => UiSeverity.Warning,
            MessageBoxImage.Error => UiSeverity.Error,
            _ => UiSeverity.Info
        };
        var body = new TextBlock
        {
            Name = "messageBoxBody",
            Text = message,
            FontSize = 14,
            LineHeight = 21,
            Foreground = UiThemeBrushes.Resolve("TextPrimaryBrush", "#F3F6FA"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        var chinese = (i18n.Culture ?? System.Globalization.CultureInfo.CurrentUICulture)
            .TwoLetterISOLanguageName == "zh";
        var actions = new List<Button>();
        Window? dialog = null;

        if (buttons == MessageBoxButton.YesNo)
        {
            var yes = new Button { Content = chinese ? "是" : "Yes", MinWidth = 88, IsDefault = true };
            yes.Classes.Add("primary");
            var no = new Button { Content = chinese ? "否" : "No", MinWidth = 88, IsCancel = true };
            no.Classes.Add("secondary");
            yes.Click += (_, _) => dialog?.Close(MessageBoxResult.Yes);
            no.Click += (_, _) => dialog?.Close(MessageBoxResult.No);
            actions.Add(yes);
            actions.Add(no);
        }
        else
        {
            var ok = new Button { Content = chinese ? "确定" : "OK", MinWidth = 88, IsDefault = true, IsCancel = true };
            ok.Classes.Add("primary");
            ok.Click += (_, _) => dialog?.Close();
            actions.Add(ok);
        }

        dialog = AppDialog.Create(title, body, actions, severity: severity, width: 520, maxHeight: 600);
        return dialog;
    }
}
