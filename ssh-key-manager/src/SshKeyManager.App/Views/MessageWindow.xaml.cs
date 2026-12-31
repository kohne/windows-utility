using System.Windows;

namespace SshKeyManager.App.Views;

public partial class MessageWindow
{
    private MessageWindow(Window? owner, string title, string message, string? detail)
    {
        InitializeComponent();
        if (owner is { IsLoaded: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "SSH鍵マネージャー";
        Heading.Text = title;
        Body.Text = message;
        Detail.Text = detail ?? "";
        DetailExpander.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
        Option.Visibility = Visibility.Collapsed;
    }

    public static void Show(Window? owner, string title, string message, string? detail = null)
    {
        var w = new MessageWindow(owner, title, message, detail);
        w.CancelButton.Visibility = Visibility.Collapsed;
        w.OkButton.Content = "閉じる";
        w.OkButton.IsDefault = true;
        w.OkButton.IsCancel = true;
        w.ShowDialog();
    }

    /// <summary>確認する。危ない操作では Enter で進まないよう「やめる」を既定にする。</summary>
    public static bool Confirm(Window? owner, string title, string message, string ok, bool danger = false, string? detail = null, string cancel = "やめる") =>
        Confirm(owner, title, message, ok, null, danger, detail, cancel).Ok;

    public static (bool Ok, bool Option) Confirm(Window? owner, string title, string message, string ok, string? option, bool danger, string? detail = null, string cancel = "やめる")
    {
        var w = new MessageWindow(owner, title, message, detail);
        w.OkButton.Content = ok;
        w.CancelButton.Content = cancel;
        w.OkButton.Style = (Style)w.FindResource(danger ? "DangerButton" : "Primary");
        (danger ? w.CancelButton : w.OkButton).IsDefault = true;
        if (option is not null)
        {
            w.Option.Content = option;
            w.Option.IsChecked = true;
            w.Option.Visibility = Visibility.Visible;
        }
        return (w.ShowDialog() == true, option is not null && w.Option.IsChecked == true);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (OkButton.IsCancel) Close();
        else DialogResult = true;
    }
}
