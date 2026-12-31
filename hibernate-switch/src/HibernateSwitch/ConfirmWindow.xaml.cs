using System.Windows;
using HibernateSwitch.Core;

namespace HibernateSwitch;

/// <summary>懸念を見せて、進めるか取りやめるかを選んでもらう。既定のボタンは「変更しない」。</summary>
public partial class ConfirmWindow : Window
{
    public ConfirmWindow(ConcernReport report)
    {
        InitializeComponent();
        var name = report.Enable ? "有効" : "無効";
        Heading.Text = $"休止状態を{name}にしますか？";
        Lead.Text = report.Concerns.Count > 0
            ? $"この PC を調べたところ、気をつけたいことが {report.Concerns.Count} 件ありました。"
            : "当てはまる懸念は見つかりませんでしたが、調べられなかった項目があります。";
        Proceed.Content = $"{name}にする(_Y)";
        ConcernList.ItemsSource = report.Concerns;
        NotCheckedList.ItemsSource = report.NotChecked;
        NotCheckedBox.Visibility = report.NotChecked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // 小さい画面でもボタンが隠れないようにする。
        Scroll.MaxHeight = Math.Max(160, SystemParameters.WorkArea.Height - 260);
        Loaded += (_, _) => Cancel.Focus();
    }

    private void OnProceed(object sender, RoutedEventArgs e) => DialogResult = true;
}
