using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using AppDataLinkTool.Services;
using AppDataLinkTool.ViewModels;

namespace AppDataLinkTool;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel(new WpfDialogService());
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.InitializeAsync();

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.OpenFolderCommand.CanExecute(null)) _vm.OpenFolderCommand.Execute(null);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsBusy)
        {
            MessageBox.Show(this, "処理中は閉じられません。終わるまで待つか、キャンセルしてください。", "AppData リンク管理",
                MessageBoxButton.OK, MessageBoxImage.Information);
            e.Cancel = true;
        }
    }
}
