using System.Windows;
using System.Windows.Controls;
using SshKeyManager.Core;

namespace SshKeyManager.App.Views;

public partial class ConnectionWindow
{
    private readonly ConnectionService _connections;
    private readonly SshPaths _paths;
    private readonly string? _replaceAlias;
    private bool _aliasEdited;
    private bool _updating = true;

    public ConnectionWindow(Window owner, ConnectionService connections, SshPaths paths, IReadOnlyList<KeyEntry> keys,
        ConnectionProfile? edit, KeyEntry? preferredKey, HostingService? preferredService)
    {
        InitializeComponent();
        Owner = owner;
        (_connections, _paths, _replaceAlias) = (connections, paths, edit?.Alias);
        Heading.Text = edit is null ? "接続設定を追加" : "接続設定を編集";
        KeyBox.ItemsSource = keys;

        if (edit is not null)
        {
            var keyPath = edit.IdentityFile is null ? null : paths.FromConfigPath(edit.IdentityFile);
            KeyBox.SelectedItem = keys.FirstOrDefault(k => SshPaths.SamePath(k.PrivatePath, keyPath));
            var service = edit.Service;
            (service?.Id switch { "github" => ForGitHub, "bitbucket" => ForBitbucket, _ => ForOther }).IsChecked = true;
            HostBox.Text = edit.EffectiveHostName;
            PortBox.Text = edit.Port.ToString();
            UserBox.Text = edit.User;
            AliasBox.Text = edit.Alias;
            _aliasEdited = true;
            Port443Box.IsChecked = service is not null && edit.Port == 443;
            LegacyBox.IsChecked = edit.ExtraNames.Count > 0;
            AgentBox.IsChecked = edit.AddKeysToAgent;
        }
        else
        {
            KeyBox.SelectedItem = preferredKey ?? keys.FirstOrDefault();
            (preferredService == HostingService.Bitbucket ? ForBitbucket : ForGitHub).IsChecked = true;
            AgentBox.IsChecked = (KeyBox.SelectedItem as KeyEntry)?.Protection == PrivateKeyProtection.Encrypted;
            LegacyBox.IsChecked = true;
        }
        _updating = false;
        OnServiceChanged(this, new RoutedEventArgs());
    }

    public ConnectionProfile? Result { get; private set; }

    private HostingService? Service => ForGitHub.IsChecked == true ? HostingService.GitHub : ForBitbucket.IsChecked == true ? HostingService.Bitbucket : null;

    private void OnServiceChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        OtherPanel.Visibility = Service is null ? Visibility.Visible : Visibility.Collapsed;
        Port443Box.Visibility = Service is null ? Visibility.Collapsed : Visibility.Visible;
        if (!_aliasEdited)
        {
            _updating = true;
            AliasBox.Text = SuggestAlias();
            _updating = false;
        }
        OnChanged(sender, e);
    }

    private string SuggestAlias()
    {
        if (Service is not { } service) return HostBox.Text;
        string[] candidates = [service.HostName, service.HostName + "-work", .. Enumerable.Range(2, 50).Select(i => $"{service.HostName}-{i}")];
        return candidates.First(c => _connections.Validate(new ConnectionProfile { Alias = c, HostName = service.HostName, IdentityFile = "~/x" }, null) is null);
    }

    private void OnAliasChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        _aliasEdited = AliasBox.Text.Length > 0;
        OnChanged(sender, e);
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        if (sender == HostBox && !_aliasEdited)
        {
            _updating = true;
            AliasBox.Text = HostBox.Text;
            _updating = false;
        }
        var service = Service;
        LegacyBox.Visibility = service?.LegacyHostName is not null && AliasBox.Text != service.LegacyHostName ? Visibility.Visible : Visibility.Collapsed;
        var use443 = service is not null && Port443Box.IsChecked == true;
        var key = KeyBox.SelectedItem as KeyEntry;
        var profile = new ConnectionProfile
        {
            Alias = AliasBox.Text,
            ExtraNames = LegacyBox is { Visibility: Visibility.Visible, IsChecked: true } ? [service!.LegacyHostName!] : [],
            HostName = service is null ? HostBox.Text : use443 ? service.Port443HostName : service.HostName,
            Port = service is not null ? (use443 ? 443 : 22) : int.TryParse(PortBox.Text, out var p) ? p : 0,
            User = service is null ? UserBox.Text : "git",
            IdentityFile = key is null ? null : _paths.ToConfigPath(key.PrivatePath),
            AddKeysToAgent = AgentBox.IsChecked == true,
        };
        var problem = _connections.Validate(profile, _replaceAlias);
        // 古い URL の名前がもう使われているなら、既定の印だけ外して進められるようにする。
        if (problem is not null && _replaceAlias is null && sender != LegacyBox && profile.ExtraNames.Count > 0
            && _connections.Validate(profile with { ExtraNames = [] }, null) is null)
        {
            LegacyBox.IsChecked = false;
            profile = profile with { ExtraNames = [] };
            problem = null;
        }
        AliasNote.Text = $"clone の例: git clone {profile.RemoteUrl("OWNER/REPO")}";
        Problem.Text = problem ?? "";
        OkButton.IsEnabled = problem is null;
        Result = profile;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
