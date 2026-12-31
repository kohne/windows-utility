using System.Windows;

namespace UserTaskManager.Converters;

/// <summary>
/// DataGrid の列は見た目のツリーに入らず DataContext を受け継がないので、
/// 列の Visibility を ViewModel にバインドするための中継役。
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
