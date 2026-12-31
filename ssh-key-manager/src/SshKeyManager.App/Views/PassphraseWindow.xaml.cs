using System.Windows;
using SshKeyManager.Core;

namespace SshKeyManager.App.Views;

public partial class PassphraseWindow
{
    private readonly bool _askCurrent;
    private readonly bool _askNew;

    private PassphraseWindow(Window owner, string heading, string body, bool askCurrent, bool askNew, string ok)
    {
        InitializeComponent();
        Owner = owner;
        (_askCurrent, _askNew) = (askCurrent, askNew);
        Heading.Text = heading;
        Body.Text = body;
        OkButton.Content = ok;
        CurrentPanel.Visibility = askCurrent ? Visibility.Visible : Visibility.Collapsed;
        NewPanel.Visibility = askNew ? Visibility.Visible : Visibility.Collapsed;
        RemoveBox.Visibility = askCurrent ? Visibility.Visible : Visibility.Collapsed;
        if (!askNew) CurrentLabel.Content = "パスフレーズ";
        Loaded += (_, _) => (askCurrent ? Current : New1).Focus();
        OnChanged(this, new RoutedEventArgs());
    }

    /// <summary>今のパスフレーズだけを聞く。やめたら null。</summary>
    public static Secret? Ask(Window owner, string keyName, string purpose, string ok)
    {
        var w = new PassphraseWindow(owner, $"{keyName} のパスフレーズ", purpose, askCurrent: true, askNew: false, ok);
        var result = w.ShowDialog() == true ? Secret.From(w.Current.Password) : null;
        w.ClearBoxes();
        return result;
    }

    /// <summary>変更用。New が null なら「外す」。やめたら全体が null。</summary>
    public static (Secret? Current, Secret? New)? AskChange(Window owner, string keyName, bool encrypted)
    {
        var w = new PassphraseWindow(owner, encrypted ? "パスフレーズを変更" : "パスフレーズを設定",
            $"{keyName} の秘密鍵を守る合言葉です。公開鍵は変わらないので、GitHub や Bitbucket への登録はそのまま使えます。忘れると鍵を作り直すことになります。",
            askCurrent: encrypted, askNew: true, encrypted ? "変更する" : "設定する");
        (Secret?, Secret?)? result = w.ShowDialog() == true
            ? (encrypted ? Secret.From(w.Current.Password) : null, w.RemoveBox.IsChecked == true ? null : Secret.From(w.New1.Password))
            : null;
        w.ClearBoxes();
        return result;
    }

    private void ClearBoxes()
    {
        Current.Clear();
        New1.Clear();
        New2.Clear();
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (OkButton is null) return;
        var remove = RemoveBox.IsChecked == true;
        NewFields.Visibility = remove ? Visibility.Collapsed : Visibility.Visible;
        var problem = _askNew && !remove && New1.Password.Length > 0 ? KeyService.ValidateNewPassphrase(New1.Password) : null;
        if (problem is null && _askNew && !remove && New2.Password.Length > 0 && New1.Password != New2.Password) problem = "2 つの入力が違います。";
        Problem.Text = problem ?? "";
        OkButton.IsEnabled = problem is null
            && (!_askCurrent || Current.Password.Length > 0)
            && (!_askNew || remove || (New1.Password.Length > 0 && New1.Password == New2.Password));
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
