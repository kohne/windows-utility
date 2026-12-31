using System.Windows;

namespace AppDataLinkTool.Services;

public interface IDialogService
{
    bool Confirm(string message, string title, bool warning = false);
    void Info(string message, string title);
    void Error(string message, string title);
    string? PickFolder(string initial, string title);
}

public sealed class WpfDialogService : IDialogService
{
    private static Window? Owner => Application.Current?.MainWindow is { IsLoaded: true } w ? w : null;

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var owner = Owner;
        return owner is null
            ? MessageBox.Show(message, title, buttons, image, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, image, defaultResult);
    }

    public bool Confirm(string message, string title, bool warning = false) =>
        Show(message, title, MessageBoxButton.YesNo,
            warning ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void Info(string message, string title) => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void Error(string message, string title) => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public string? PickFolder(string initial, string title)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (!string.IsNullOrWhiteSpace(initial) && System.IO.Directory.Exists(initial)) dlg.InitialDirectory = initial;
        var owner = Owner;
        var ok = owner is null ? dlg.ShowDialog() : dlg.ShowDialog(owner);
        return ok == true ? dlg.FolderName : null;
    }
}
