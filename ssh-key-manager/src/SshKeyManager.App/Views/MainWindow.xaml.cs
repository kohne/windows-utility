namespace SshKeyManager.App.Views;

public partial class MainWindow
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ((MainViewModel)DataContext).RefreshCommand.Execute(null);
    }
}
