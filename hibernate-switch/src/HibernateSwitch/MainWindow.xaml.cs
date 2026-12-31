using System.ComponentModel;
using System.Windows;
using HibernateSwitch.Core;

namespace HibernateSwitch;

public partial class MainWindow : Window, IConfirmation
{
    private readonly MainViewModel _model;

    public MainWindow(IHibernateProbe probe, IHibernateApplier applier)
    {
        InitializeComponent();
        _model = new MainViewModel(probe, applier, this);
        DataContext = _model;
        // ほかのツールで設定を変えて戻ってきたときも、表示を実際の設定に合わせる。
        Activated += async (_, _) => await _model.RefreshAsync(automatic: true);
    }

    public bool Confirm(ConcernReport report) => new ConfirmWindow(report) { Owner = this }.ShowDialog() == true;

    protected override void OnClosing(CancelEventArgs e)
    {
        // 変更の途中で閉じると結果を確かめられないので、終わるまで待ってもらう。
        e.Cancel = _model.IsBusy;
        base.OnClosing(e);
    }

    private async void OnToggleRequested(object? sender, EventArgs e) => await _model.ToggleAsync();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await _model.RefreshAsync();
}
