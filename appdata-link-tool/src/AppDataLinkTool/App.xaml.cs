using System.Windows;
using System.Windows.Threading;

namespace AppDataLinkTool;

public partial class App : Application
{
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("予期しないエラーが起きました。\n\n" + e.Exception.Message, "AppData リンク管理",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
