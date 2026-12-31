using System.Windows;
using System.Windows.Controls.Primitives;

namespace HibernateSwitch;

/// <summary>
/// 操作されても自分では位置を変えないスイッチ。位置は IsChecked のバインド元（実際の設定）だけが決める。
/// マウス、キーボード、読み上げソフトのどの操作も OnToggle を通るので、ここで受ける。
/// </summary>
public sealed class StateSwitch : ToggleButton
{
    public event EventHandler? ToggleRequested;

    static StateSwitch() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(StateSwitch), new FrameworkPropertyMetadata(typeof(StateSwitch)));

    protected override void OnToggle() => ToggleRequested?.Invoke(this, EventArgs.Empty);
}
