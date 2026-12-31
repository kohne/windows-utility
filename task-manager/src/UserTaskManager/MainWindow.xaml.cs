using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using UserTaskManager.Services;
using UserTaskManager.ViewModels;

namespace UserTaskManager;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel(new MessageBoxDialogService());
        DataContext = _viewModel;

        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        Closed += (_, _) => _viewModel.Dispose();
    }

    private void OnFind(object sender, ExecutedRoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>右クリックした行を選んでからメニューを出す。</summary>
    private void OnGridPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row is not null)
        {
            row.IsSelected = true;
            row.Focus();
        }
    }

    /// <summary>ダブルクリックで終了できない理由などを表示する。</summary>
    private void OnGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject)?.DataContext is ProcessItemViewModel p)
        {
            var text = $"{p.Name}（PID {p.Pid}）\n\n" +
                       $"パス: {p.Path ?? "（取得できません）"}\n" +
                       $"ユーザー: {p.OwnerName}\n" +
                       $"セッション: {p.SessionId}\n" +
                       $"開始時刻: {p.StartTime?.ToString("yyyy/MM/dd HH:mm:ss") ?? "不明"}\n\n" +
                       p.StatusDetail;
            MessageBox.Show(this, text, "プロセスの詳細", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T)
        {
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return d as T;
    }
}
