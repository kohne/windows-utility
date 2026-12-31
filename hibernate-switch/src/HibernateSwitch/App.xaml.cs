using System.Windows;
using System.Windows.Threading;
using HibernateSwitch.Core;
using HibernateSwitch.Platform;

namespace HibernateSwitch;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        new MainWindow(new WindowsHibernateProbe(), new PowercfgApplier()).Show();
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("予期しないエラーが起きました。\n" + e.Exception.Message, "休止状態の切り替え",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
