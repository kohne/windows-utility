using System.Windows;
using System.Windows.Controls;
using SshKeyManager.Core;

namespace SshKeyManager.App.Views;

public sealed record NewKeyInput(NewKeyRequest Request, Secret? Passphrase, HostingService? Service, ConnectionProfile? Connection);

public partial class NewKeyWindow
{
    private readonly KeyService _keys;
    private readonly ConnectionService _connections;
    private readonly SshPaths _paths;
    private bool _nameEdited;
    private bool _updating;
    private HostingService? _lastService;
    private ConnectionProfile? _pending;

    public NewKeyWindow(Window owner, KeyService keys, ConnectionService connections, SshPaths paths)
    {
        _updating = true;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        (_keys, _connections, _paths) = (keys, connections, paths);
        TypeBox.SelectedIndex = 0;
        CommentBox.Text = $"{Environment.UserName}@{Environment.MachineName}";
        _updating = false;
        OnServiceChanged(this, new RoutedEventArgs());
        Loaded += (_, _) => ForGitHub.Focus();
    }

    public NewKeyInput? Result { get; private set; }

    private HostingService? Service => ForGitHub.IsChecked == true ? HostingService.GitHub : ForBitbucket.IsChecked == true ? HostingService.Bitbucket : null;
    private KeyAlgorithm Algorithm => (KeyAlgorithm)TypeBox.SelectedIndex;

    private void OnServiceChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        _updating = true;
        if (Service is { } service)
        {
            var mainFree = _connections.Validate(BuildConnection(service, service.HostName, "x"), null) is null;
            MainAccount.IsEnabled = mainFree;
            MainAccount.Content = $"メイン（URL は git@{service.HostName}:… のまま）" + (mainFree ? "" : " … 設定済み");
            SubAccount.Content = "2 つ目以降（URL のホスト名を変えて使い分ける）";
            SubPrefix.Text = service.HostName + "-";
            if (_lastService != service) (mainFree ? MainAccount : SubAccount).IsChecked = true;
        }
        _lastService = Service;
        if (!_nameEdited) NameBox.Text = SuggestName();
        TypeNote.Text = Algorithm switch
        {
            KeyAlgorithm.EcdsaP384 => "GitHub の今の手順書が使っている種類です。Bitbucket でも使えます。",
            KeyAlgorithm.Ed25519 => "短くて速く、広く使われています。2026 年 12 月に米国の NSA が、P-384 より小さい楕円曲線（Ed25519 を含む）からの移行を呼びかけたため、既定にはしていません。",
            _ => "ほかの種類を使えない相手がいるときだけ選んでください。GitHub は新しい RSA 鍵に 3072 ビット以上を求めています。",
        };
        _updating = false;
        OnChanged(sender, e);
    }

    private string SuggestName()
    {
        var name = "id_" + (Algorithm switch { KeyAlgorithm.EcdsaP384 => "ecdsa", KeyAlgorithm.Ed25519 => "ed25519", _ => "rsa" });
        if (Service is { } s)
        {
            name += "_" + s.Id;
            if (SubAccount.IsChecked == true && ConnectionService.ValidateHostToken(SubName.Text, "") is null) name += "_" + SubName.Text;
        }
        var candidate = name;
        for (var i = 2; i < 100 && _keys.ValidateNewName(candidate) is not null; i++) candidate = $"{name}_{i}";
        return candidate;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        _nameEdited = NameBox.Text.Length > 0;
        OnChanged(sender, e);
    }

    private ConnectionProfile BuildConnection(HostingService service, string alias, string keyName) => new()
    {
        Alias = alias,
        // bitbucket.org は SSH の接続先として終わったので、古い URL もこの設定で新しい接続先へ向ける。
        ExtraNames = alias == service.HostName && service.LegacyHostName is { } old && _connections.Validate(
            new ConnectionProfile { Alias = old, HostName = service.HostName, IdentityFile = "~/x" }, null) is null ? [old] : [],
        HostName = service.HostName,
        IdentityFile = _paths.ToConfigPath(Path.Combine(_paths.SshDirectory, keyName)),
        AddKeysToAgent = NoPass.IsChecked != true,
    };

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        if (sender is RadioButton { GroupName: "account" } || sender == SubName)
        {
            _updating = true;
            if (!_nameEdited) NameBox.Text = SuggestName();
            _updating = false;
        }

        AccountPanel.Visibility = Service is null ? Visibility.Collapsed : Visibility.Visible;
        SubPanel.Visibility = SubAccount.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Pass1.IsEnabled = Pass2.IsEnabled = NoPass.IsChecked != true;
        PassNote.Text = NoPass.IsChecked == true
            ? "秘密鍵のファイルを読めた人は、だれでもこの鍵を使えます。自動処理用などに限るのがおすすめです。"
            : "秘密鍵のファイルが漏れても、これを知らない人には使えません。忘れると鍵を作り直すことになります。";

        var problem = _keys.ValidateNewName(NameBox.Text) ?? KeyService.ValidateComment(CommentBox.Text);
        ConnectionProfile? connection = null;
        if (Service is { } service && NoConnection.IsChecked != true)
        {
            var alias = MainAccount.IsChecked == true ? service.HostName : $"{service.HostName}-{SubName.Text}";
            connection = BuildConnection(service, alias, NameBox.Text);
            problem ??= SubAccount.IsChecked == true ? ConnectionService.ValidateHostToken(SubName.Text, "接続名の後ろの名前") : null;
            problem ??= _connections.Validate(connection, null);
            AccountNote.Text = $"clone の例: git clone {connection.RemoteUrl(service.Id == "github" ? "OWNER/REPO" : "WORKSPACE/REPO")}"
                + (connection.ExtraNames.Count > 0 ? "\n古い git@bitbucket.org:… の URL も、新しい接続先 ssh.bitbucket.org へつながるようにします。" : "");
        }
        else
        {
            AccountNote.Text = "";
        }

        var passReady = NoPass.IsChecked == true || (Pass1.Password.Length > 0 && Pass1.Password == Pass2.Password);
        if (NoPass.IsChecked != true)
        {
            if (Pass1.Password.Length > 0) problem ??= KeyService.ValidateNewPassphrase(Pass1.Password);
            if (Pass2.Password.Length > 0 && Pass1.Password != Pass2.Password) problem ??= "2 つのパスフレーズが違います。";
        }
        Problem.Text = problem ?? "";
        OkButton.IsEnabled = problem is null && passReady;
        _pending = connection;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        Result = new NewKeyInput(
            new NewKeyRequest(NameBox.Text, Algorithm, CommentBox.Text.Trim()),
            NoPass.IsChecked == true ? null : Secret.From(Pass1.Password),
            Service, _pending);
        Pass1.Clear();
        Pass2.Clear();
        DialogResult = true;
    }
}
