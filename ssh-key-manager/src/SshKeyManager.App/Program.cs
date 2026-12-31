using System.Windows;
using System.Windows.Threading;
using SshKeyManager.App.Views;
using SshKeyManager.Core;

namespace SshKeyManager.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // OpenSSH から「パスフレーズの入力係」として呼ばれたとき。画面は出さずに答えだけ返す。
        if (AskpassClient.IsRequested) return AskpassClient.Run(args);

        var app = new App();
        app.InitializeComponent();
        app.DispatcherUnhandledException += OnUnhandled;

        SshPaths paths;
        if (args is ["--ssh-dir", var dir] && Path.IsPathFullyQualified(dir))
        {
            paths = new SshPaths(dir, isDefault: false);
        }
        else if (args.Length == 0)
        {
            paths = SshPaths.Default();
        }
        else
        {
            MessageWindow.Show(null, "起動のしかた", "使える引数は「--ssh-dir フォルダーの絶対パス」だけです。本物の .ssh に触れずに試せます。");
            return 2;
        }

        var tools = SshTools.Locate();
        if (tools is null)
        {
            MessageWindow.Show(null, "OpenSSH が見つかりません",
                "このツールは Windows の OpenSSH（ssh、ssh-keygen、ssh-add）を使います。\n\n" +
                "設定アプリの「システム」→「オプション機能」で「OpenSSH クライアント」を追加するか、Git for Windows を入れてから、もう一度起動してください。");
            return 1;
        }

        var window = new MainWindow();
        window.DataContext = new MainViewModel(paths, tools, Environment.ProcessPath!, new Dialogs(window));
        return app.Run(window);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
#if TRACE_ERRORS
        Console.Error.WriteLine(e.Exception);
#endif
        const string title = "思わぬエラーが起きました";
        const string message = "操作は完了していない可能性があります。一覧を更新して確かめてください。";
        var detail = $"{e.Exception.GetType().Name}: {e.Exception.Message}";
        try
        {
            MessageWindow.Show(Application.Current?.MainWindow, title, message, detail);
        }
        catch (Exception)
        {
            MessageBox.Show($"{message}\n\n{detail}", title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
