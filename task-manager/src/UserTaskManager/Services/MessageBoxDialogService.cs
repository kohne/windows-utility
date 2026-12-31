using System.Windows;

namespace UserTaskManager.Services;

public sealed class MessageBoxDialogService : IDialogService
{
    private static Window? Owner => Application.Current?.MainWindow;

    public bool Confirm(string message, string title)
    {
        // 既定のボタンは「いいえ」にして、Enter の押し間違いで終了しないようにする
        var result = Owner is { } w
            ? MessageBox.Show(w, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    public void ShowInfo(string message, string title) => Show(message, title, MessageBoxImage.Information);

    public void ShowError(string message, string title) => Show(message, title, MessageBoxImage.Error);

    private static void Show(string message, string title, MessageBoxImage image)
    {
        if (Owner is { } w) MessageBox.Show(w, message, title, MessageBoxButton.OK, image);
        else MessageBox.Show(message, title, MessageBoxButton.OK, image);
    }
}
