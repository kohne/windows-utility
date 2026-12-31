using System.Collections.ObjectModel;
using System.Windows;
using SshKeyManager.Core;

namespace SshKeyManager.App;

/// <summary>鍵の一覧の 1 行と、その詳しい表示。</summary>
public sealed class KeyItem(KeyEntry entry, AgentStatus agent, IReadOnlyList<ConnectionProfile> usedBy)
{
    public KeyEntry Entry => entry;
    public string Name => entry.Name;
    public string Type => entry.Public?.DisplayType ?? "種類は不明";
    public string Comment => entry.Public?.Comment is { Length: > 0 } c ? c : "コメントなし";
    public string Fingerprint => entry.Public?.Fingerprint ?? "公開鍵ファイルがないため表示できません";
    public string UpdatedAt => entry.UpdatedAt.ToString("yyyy/MM/dd HH:mm");
    public string PublicLine => entry.Public?.Line ?? "";
    public bool HasPublic => entry.Public is not null;
    public bool NeedsPublicFile => !entry.HasPublicFile;
    public bool IsEncrypted => entry.Protection != PrivateKeyProtection.None;
    public string Protection => entry.Protection switch
    {
        PrivateKeyProtection.Encrypted => "パスフレーズあり",
        PrivateKeyProtection.None => "パスフレーズなし",
        _ => "パスフレーズの有無は不明",
    };
    public string PassphraseButton => IsEncrypted ? "パスフレーズを変更…" : "パスフレーズを設定…";
    public bool InAgent => entry.Public is { } p && agent.Fingerprints.Contains(p.Fingerprint);
    public string Agent => agent.State != AgentState.Available ? "動いていません" : InAgent ? "覚えています" : "覚えていません";
    public string AgentButton => InAgent ? "ssh-agent から外す" : "ssh-agent に覚えさせる";
    public IReadOnlyList<ConnectionProfile> UsedBy => usedBy;
    public string Connections => usedBy.Count == 0 ? "まだありません" : string.Join("、", usedBy.Select(p => p.Alias));
    public bool IsTooOpen { get; } = FilePermissions.Check(entry.PrivatePath) == PermissionState.TooOpen;
    public string Warning { get; } = string.Join("\n", new[]
    {
        entry.HasPublicFile ? entry.Public is null ? "公開鍵ファイルの形が正しくありません。" : null : "公開鍵ファイル（.pub）がありません。秘密鍵から作り直せます。",
        FilePermissions.Check(entry.PrivatePath) == PermissionState.TooOpen ? "秘密鍵を、ほかのユーザーも読める状態です。ssh はこの鍵を使いません。" : null,
        entry.Public is { } key ? string.Join("\n", HostingService.All.Select(s => s.KeyWarning(key)).OfType<string>().Distinct()) is { Length: > 0 } w ? w : null : null,
    }.OfType<string>());
    public bool HasWarning => Warning.Length > 0;
    public string Summary => $"{Type}　{Protection}{(InAgent ? "　ssh-agent に登録済み" : "")}";
}

public sealed class ConnectionItem(ConnectionProfile profile, KeyEntry? key)
{
    public ConnectionProfile Profile => profile;
    public KeyEntry? Key => key;
    public string Alias => profile.Alias;
    public string Names => string.Join("、", [profile.Alias, .. profile.ExtraNames]);
    public string Target => (profile.Service?.DisplayName is { } s ? s + "（" : "") + profile.EffectiveHostName + (profile.Port == 22 ? "" : ":" + profile.Port) + (profile.Service is null ? "" : "）");
    public string KeyName => key?.Name ?? (profile.IdentityFile is null ? "指定なし" : profile.IdentityFile + "（見つかりません）");
    public string Origin => profile.IsManaged ? "このツールで作成" : $"手書き（config の {profile.LineNumber} 行目）";
    public string Summary => $"{Target}　鍵: {KeyName}";
    public bool IsManaged => profile.IsManaged;
    public bool IsHandwritten => !profile.IsManaged;
    /// <summary>* などを含む設定には、つなぐ相手が 1 つに決まらない。</summary>
    public bool CanUse => profile.Alias.IndexOfAny(['*', '?', '!', ',']) < 0;
    private string Repository => profile.Service == HostingService.Bitbucket ? "WORKSPACE/REPO" : "OWNER/REPO";
    public string CloneCommand => $"git clone {profile.RemoteUrl(Repository)}";
    public string SwitchCommand => $"git remote set-url origin {profile.RemoteUrl(Repository)}";
}

public sealed class CheckRow(CheckItem item)
{
    public CheckItem Item => item;
    public string Mark => item.Level switch { CheckLevel.Ok => "問題なし", CheckLevel.Warning => "要確認", _ => "お知らせ" };
    public CheckLevel Level => item.Level;
    public string Title => item.Title;
    public string Message => item.Message;
    public string? ActionText => item.Action switch
    {
        CheckAction.EnableAgent => "有効にする（管理者の許可が必要）",
        CheckAction.UseWindowsSshInGit => "Windows の OpenSSH を使うようにする",
        _ => null,
    };
    public bool HasAction => ActionText is not null;
}

public sealed class MainViewModel : ObservableObject
{
    private readonly SshPaths _paths;
    private readonly SshTools _tools;
    private readonly Dialogs _dialogs;
    private readonly KeyService _keys;
    private readonly ConnectionService _connections;
    private readonly AgentService _agent;
    private readonly ConnectionTester _tester;
    private CancellationTokenSource? _running;
    private KeyItem? _selectedKey;
    private ConnectionItem? _selectedConnection;
    private string _status = "";
    private string _busyText = "";
    private int _tab;

    public MainViewModel(SshPaths paths, SshTools tools, string askpass, Dialogs dialogs)
    {
        (_paths, _tools, _dialogs) = (paths, tools, dialogs);
        _keys = new KeyService(paths, tools, askpass);
        _connections = new ConnectionService(paths, tools);
        _agent = new AgentService(tools, askpass);
        _tester = new ConnectionTester(paths, tools, askpass);

        Command Always(Func<Task> run) => new(_ => run(), _ => !IsBusy);
        Command ForKey(Func<KeyItem, Task> run, Func<KeyItem, bool>? can = null) =>
            new(_ => run(SelectedKey!), _ => !IsBusy && SelectedKey is { } k && (can?.Invoke(k) ?? true));
        Command ForConnection(Func<ConnectionItem, Task> run, Func<ConnectionItem, bool>? can = null) =>
            new(_ => run(SelectedConnection!), _ => !IsBusy && SelectedConnection is { } c && (can?.Invoke(c) ?? true));

        RefreshCommand = Always(() => RunAsync("読み込んでいます…", _ => ReloadAsync()));
        OpenFolderCommand = Always(() => RunAsync("", _ => { _paths.EnsureDirectory(); Shell.Open(_paths.SshDirectory); return Task.CompletedTask; }));
        NewKeyCommand = Always(NewKeyAsync);
        CopyPublicCommand = ForKey(k => RunAsync("", async _ => { await Shell.CopyAsync(k.PublicLine); Status = $"{k.Name} の公開鍵をコピーしました。"; }), k => k.HasPublic);
        RegisterCommand = new Command(p => RegisterAsync(SelectedKey!, (HostingService)p!), _ => !IsBusy && SelectedKey is { HasPublic: true });
        TestKeyCommand = new Command(p => TestKeyAsync(SelectedKey!, (HostingService)p!), _ => !IsBusy && SelectedKey is not null);
        PassphraseCommand = ForKey(ChangePassphraseAsync);
        AgentCommand = ForKey(ToggleAgentAsync, k => k.HasPublic);
        FixPermissionCommand = ForKey(k => RunAsync("アクセス権を直しています…", async _ =>
        {
            FilePermissions.Restrict(k.Entry.PrivatePath);
            await ReloadAsync();
            Status = $"{k.Name} を、自分と Windows の管理用アカウントだけが読めるようにしました。";
        }));
        RestorePublicCommand = ForKey(RestorePublicAsync);
        DeleteKeyCommand = ForKey(DeleteKeyAsync);
        AddConnectionForKeyCommand = ForKey(k => SaveConnectionAsync(null, k.Entry));
        AddConnectionCommand = new Command(_ => SaveConnectionAsync(null, null), _ => !IsBusy && Keys.Count > 0);
        EditConnectionCommand = ForConnection(c => SaveConnectionAsync(c.Profile, null), c => c.IsManaged);
        DeleteConnectionCommand = ForConnection(DeleteConnectionAsync, c => c.IsManaged);
        TestConnectionCommand = ForConnection(TestConnectionAsync, c => c.CanUse);
        CopyTextCommand = new Command(p => RunAsync("", async _ => { await Shell.CopyAsync((string)p!); Status = "コピーしました。"; }), _ => !IsBusy);
        OpenConfigCommand = Always(() => RunAsync("", _ =>
        {
            if (!File.Exists(_paths.ConfigFile)) throw new SshManagerException("config はまだありません。接続設定を追加すると作られます。");
            System.Diagnostics.Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), [_paths.ConfigFile])?.Dispose();
            return Task.CompletedTask;
        }));
        CheckActionCommand = new Command(p => FixEnvironmentAsync((CheckRow)p!), _ => !IsBusy);
        CancelCommand = new Command(_ => { _running?.Cancel(); return Task.CompletedTask; });
    }

    public ObservableCollection<KeyItem> Keys { get; } = [];
    public ObservableCollection<ConnectionItem> Connections { get; } = [];
    public ObservableCollection<CheckRow> Checks { get; } = [];
    public HostingService GitHub => HostingService.GitHub;
    public HostingService Bitbucket => HostingService.Bitbucket;

    public KeyItem? SelectedKey { get => _selectedKey; set { if (Set(ref _selectedKey, value)) Raise(nameof(HasSelectedKey)); } }
    public bool HasSelectedKey => SelectedKey is not null;
    public ConnectionItem? SelectedConnection { get => _selectedConnection; set { if (Set(ref _selectedConnection, value)) Raise(nameof(HasSelectedConnection)); } }
    public bool HasSelectedConnection => SelectedConnection is not null;
    public bool HasNoKeys => Keys.Count == 0;
    public bool HasNoConnections => Connections.Count == 0;
    public string Status { get => _status; set => Set(ref _status, value); }
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
    public bool IsBusy => _running is not null;
    public bool ShowBusy => IsBusy && BusyText.Length > 0;
    public int SelectedTab { get => _tab; set => Set(ref _tab, value); }
    public string FolderText => _paths.SshDirectory;
    public bool IsTrial => !_paths.IsDefault;

    public Command RefreshCommand { get; }
    public Command OpenFolderCommand { get; }
    public Command NewKeyCommand { get; }
    public Command CopyPublicCommand { get; }
    public Command RegisterCommand { get; }
    public Command TestKeyCommand { get; }
    public Command PassphraseCommand { get; }
    public Command AgentCommand { get; }
    public Command FixPermissionCommand { get; }
    public Command RestorePublicCommand { get; }
    public Command DeleteKeyCommand { get; }
    public Command AddConnectionForKeyCommand { get; }
    public Command AddConnectionCommand { get; }
    public Command EditConnectionCommand { get; }
    public Command DeleteConnectionCommand { get; }
    public Command TestConnectionCommand { get; }
    public Command CopyTextCommand { get; }
    public Command OpenConfigCommand { get; }
    public Command CheckActionCommand { get; }
    public Command CancelCommand { get; }

    private async Task RunAsync(string busyText, Func<CancellationToken, Task> action)
    {
        if (IsBusy) return;
        _running = new CancellationTokenSource();
        BusyText = busyText;
        RaiseBusy();
        try
        {
            await action(_running.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "中止しました。";
        }
        catch (SshManagerException e)
        {
            _dialogs.Show("できませんでした", e.Message, e.Detail);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _dialogs.Show("ファイルを扱えませんでした", "ほかのアプリが使っているか、権限がありません。", e.Message);
        }
        finally
        {
            _running.Dispose();
            _running = null;
            RaiseBusy();
        }

        void RaiseBusy()
        {
            Raise(nameof(IsBusy));
            Raise(nameof(ShowBusy));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task ReloadAsync(string? selectKey = null, string? selectConnection = null)
    {
        selectKey ??= SelectedKey?.Name;
        selectConnection ??= SelectedConnection?.Alias;
        var agent = await _agent.GetStatusAsync();
        var (keys, profiles) = await Task.Run(() => (KeyStore.List(_paths), _connections.List()));
        bool Uses(ConnectionProfile p, KeyEntry k) => p.IdentityFile is not null && SshPaths.SamePath(_paths.FromConfigPath(p.IdentityFile), k.PrivatePath);

        Keys.Clear();
        foreach (var k in keys) Keys.Add(new KeyItem(k, agent, profiles.Where(p => Uses(p, k)).ToList()));
        SelectedKey = Keys.FirstOrDefault(k => k.Name == selectKey) ?? Keys.FirstOrDefault();

        Connections.Clear();
        foreach (var p in profiles)
            Connections.Add(new ConnectionItem(p, keys.FirstOrDefault(k => Uses(p, k))
                ?? (p.IdentityFile is not null && _paths.FromConfigPath(p.IdentityFile) is { } path && File.Exists(path) ? KeyStore.TryRead(path) : null)));
        SelectedConnection = Connections.FirstOrDefault(c => c.Alias == selectConnection) ?? Connections.FirstOrDefault();

        var checks = await EnvironmentCheck.RunAsync(_paths, _tools, agent, keys, profiles);
        Checks.Clear();
        foreach (var c in checks.OrderByDescending(c => c.Level)) Checks.Add(new CheckRow(c));
        Raise(nameof(HasNoKeys));
        Raise(nameof(HasNoConnections));
    }

    private Task NewKeyAsync()
    {
        if (_dialogs.NewKey(_keys, _connections, _paths) is not { } input) return Task.CompletedTask;
        return RunAsync("鍵を作っています…", async cancel =>
        {
            using var passphrase = input.Passphrase;
            var key = await _keys.CreateAsync(input.Request, passphrase, cancel);
            var note = "";
            if (input.Connection is { } connection)
            {
                try
                {
                    await _connections.SaveAsync(connection, null, cancel);
                    AddOfficialHostKeys(connection);
                    note = $"接続設定「{connection.Alias}」も config に書きました。\n\n";
                }
                catch (SshManagerException e)
                {
                    // 鍵はできているので、設定だけ失敗したことを分けて伝える。
                    await ReloadAsync(key.Name);
                    _dialogs.Show("鍵はできましたが、接続設定を書けませんでした", e.Message, e.Detail);
                    return;
                }
            }
            await ReloadAsync(key.Name, input.Connection?.Alias);
            SelectedTab = 0;
            Status = $"{key.Name} を作りました。";
            if (input.Service is { } service)
            {
                if (_dialogs.Confirm("鍵ができました", $"{note}次は、公開鍵を {service.DisplayName} に登録します。公開鍵をコピーして、登録ページをブラウザーで開きます。",
                        "コピーして登録ページを開く", cancel: "あとで"))
                    await CopyAndOpenAsync(Keys.First(k => k.Name == key.Name), service);
            }
        });
    }

    private async Task CopyAndOpenAsync(KeyItem key, HostingService service)
    {
        await Shell.CopyAsync(key.PublicLine);
        Shell.Open(service.KeyPageUrl);
        Status = $"公開鍵をコピーしました。{service.DisplayName} の Key 欄に貼り付けて登録したら、「{service.DisplayName} につないで試す」で確かめられます。"
            + (service == HostingService.Bitbucket ? "有効期限（Expiry）の初期値は 365 日後です。" : "");
    }

    private Task RegisterAsync(KeyItem key, HostingService service) => RunAsync("", async _ =>
    {
        if (service.KeyWarning(key.Entry.Public!) is { } warning && !_dialogs.Confirm("この鍵は登録できない見込みです", warning, "それでも開く")) return;
        await CopyAndOpenAsync(key, service);
    });

    private void AddOfficialHostKeys(ConnectionProfile profile)
    {
        // 公式のホスト鍵を先に入れておくと、最初の git で「本物か」を聞かれず、偽のサーバーにもつながらない。
        if (profile.Service is { } service && ConnectionTester.IsPublished(service, profile.EffectiveHostName, profile.Port))
            KnownHosts.AddOfficial(_paths, service, profile.EffectiveHostName, profile.Port);
    }

    /// <summary>必要ならパスフレーズを聞く。false なら利用者がやめた。</summary>
    private bool TryGetPassphrase(KeyEntry? key, string purpose, string ok, out Secret? passphrase)
    {
        passphrase = null;
        if (key is null || key.Protection == PrivateKeyProtection.None) return true;
        if (Keys.FirstOrDefault(k => k.Entry.PrivatePath == key.PrivatePath) is { InAgent: true }) return true;
        passphrase = _dialogs.AskPassphrase(key.Name, purpose, ok);
        return passphrase is not null;
    }

    private Task TestKeyAsync(KeyItem key, HostingService service)
    {
        if (!TryGetPassphrase(key.Entry, $"{service.DisplayName} につないで、この鍵が使えるか確かめます。", "つなぐ", out var passphrase)) return Task.CompletedTask;
        return TestAsync(cancel => _tester.TestKeyAsync(key.Entry, service, passphrase, ConfirmHostKey(service), cancel), passphrase, service.DisplayName);
    }

    private Task TestConnectionAsync(ConnectionItem item)
    {
        if (!TryGetPassphrase(item.Key, $"接続設定「{item.Alias}」でつないで確かめます。", "つなぐ", out var passphrase)) return Task.CompletedTask;
        return TestAsync(cancel => _tester.TestConnectionAsync(item.Profile, passphrase, ConfirmHostKey(item.Profile.Service), cancel), passphrase, item.Alias);
    }

    private Task TestAsync(Func<CancellationToken, Task<TestResult>> test, Secret? passphrase, string target) => RunAsync($"{target} につないでいます…", async cancel =>
    {
        using (passphrase)
        {
            var result = await test(cancel);
            Status = result.Message;
            _dialogs.Show(result.Outcome == TestOutcome.Success ? "つながりました" : "つながりませんでした", result.Message, result.Output);
        }
    });

    private ConnectionTester.ConfirmHostKey ConfirmHostKey(HostingService? service) => async (prompt, _) =>
        await Application.Current.Dispatcher.InvokeAsync(() => _dialogs.Confirm("接続先のサーバーを確認してください",
            service?.MatchesOfficialFingerprint(prompt) == true
                ? $"初めてつなぐサーバーです。表示された指紋は、{service.DisplayName} が公開している指紋と一致しています。"
                : "初めてつなぐサーバーです。下の指紋（SHA256:…）を、サーバーの管理者や公式の案内にある指紋と見比べてください。確かめられないときは、つながないでください。\n\n" + prompt,
            "信用してつなぐ", danger: service?.MatchesOfficialFingerprint(prompt) != true, detail: service?.MatchesOfficialFingerprint(prompt) == true ? prompt : null));

    private Task ChangePassphraseAsync(KeyItem key)
    {
        if (_dialogs.AskPassphraseChange(key.Name, key.IsEncrypted) is not { } input) return Task.CompletedTask;
        return RunAsync("パスフレーズを変えています…", async cancel =>
        {
            using (input.Current)
            using (input.New)
            {
                await _keys.ChangePassphraseAsync(key.Entry, input.Current, input.New, cancel);
                await ReloadAsync();
                Status = input.New is null ? $"{key.Name} のパスフレーズを外しました。" : $"{key.Name} のパスフレーズを変えました。";
            }
        });
    }

    private Task ToggleAgentAsync(KeyItem key)
    {
        if (key.InAgent)
            return RunAsync("ssh-agent から外しています…", async cancel =>
            {
                await _agent.RemoveAsync(key.Entry, cancel);
                await ReloadAsync();
                Status = $"{key.Name} を ssh-agent から外しました。";
            });
        if (!TryGetPassphrase(key.Entry, "ssh-agent に覚えさせると、次からパスフレーズを聞かれません。Windows の ssh-agent は、再起動しても覚えています。", "覚えさせる", out var passphrase)) return Task.CompletedTask;
        return RunAsync("ssh-agent に登録しています…", async cancel =>
        {
            using (passphrase)
            {
                await _agent.AddAsync(key.Entry, passphrase, cancel);
                await ReloadAsync();
                Status = $"{key.Name} を ssh-agent に登録しました。";
            }
        });
    }

    private Task RestorePublicAsync(KeyItem key)
    {
        if (!TryGetPassphrase(key.Entry, "秘密鍵から公開鍵ファイルを作り直します。", "作り直す", out var passphrase)) return Task.CompletedTask;
        return RunAsync("公開鍵を作り直しています…", async cancel =>
        {
            using (passphrase)
            {
                await _keys.RestorePublicFileAsync(key.Entry, passphrase, cancel);
                await ReloadAsync();
                Status = $"{key.Name}.pub を作り直しました。";
            }
        });
    }

    private Task DeleteKeyAsync(KeyItem key)
    {
        var managed = key.UsedBy.Where(p => p.IsManaged).ToList();
        var handwritten = key.UsedBy.Where(p => !p.IsManaged).ToList();
        var message = $"{key.Name} の秘密鍵と公開鍵を、ごみ箱へ移します。この鍵を使っている接続はつながらなくなります。\n\n"
            + "GitHub や Bitbucket に登録した公開鍵は残るので、そちらの設定画面でも消してください。"
            + (handwritten.Count > 0 ? $"\n\n手書きの設定（{string.Join("、", handwritten.Select(p => $"{p.LineNumber} 行目 {p.Alias}"))}）は変えません。" : "");
        bool ok, removeConnections = false;
        if (managed.Count > 0)
            (ok, removeConnections) = _dialogs.ConfirmWithOption($"{key.Name} を削除しますか", message, "ごみ箱へ移す", $"接続設定（{string.Join("、", managed.Select(p => p.Alias))}）も消す", danger: true);
        else
            ok = _dialogs.Confirm($"{key.Name} を削除しますか", message, "ごみ箱へ移す", danger: true);
        if (!ok) return Task.CompletedTask;
        return RunAsync("鍵を削除しています…", async cancel =>
        {
            try
            {
                if (key.InAgent) await _agent.RemoveAsync(key.Entry, cancel);
                KeyService.Delete(key.Entry, Shell.MoveToRecycleBin);
                if (removeConnections)
                    foreach (var p in managed) await _connections.RemoveAsync(p.Alias, cancel);
                Status = $"{key.Name} をごみ箱へ移しました。";
            }
            finally
            {
                await ReloadAsync();
            }
        });
    }

    private Task SaveConnectionAsync(ConnectionProfile? edit, KeyEntry? key)
    {
        var entries = Keys.Select(k => k.Entry).ToList();
        var service = key is not null && key.Name.Contains("bitbucket", StringComparison.OrdinalIgnoreCase) ? HostingService.Bitbucket : null;
        if (_dialogs.EditConnection(_connections, _paths, entries, edit, key, service) is not { } profile) return Task.CompletedTask;
        return RunAsync("config を確かめて保存しています…", async cancel =>
        {
            await _connections.SaveAsync(profile, edit?.Alias, cancel);
            AddOfficialHostKeys(profile);
            await ReloadAsync(selectConnection: profile.Alias);
            SelectedTab = 1;
            Status = $"接続設定「{profile.Alias}」を保存しました。";
        });
    }

    private Task DeleteConnectionAsync(ConnectionItem item)
    {
        if (!_dialogs.Confirm($"接続設定「{item.Alias}」を消しますか", $"config から、このツールが書いた部分だけを消します。鍵は残ります。消す前の config は {Path.GetFileName(_paths.BackupDirectory)} フォルダーに控えを残します。", "設定を消す", danger: true)) return Task.CompletedTask;
        return RunAsync("config を書き換えています…", async cancel =>
        {
            await _connections.RemoveAsync(item.Alias, cancel);
            await ReloadAsync();
            Status = $"接続設定「{item.Alias}」を消しました。";
        });
    }

    private Task FixEnvironmentAsync(CheckRow row)
    {
        switch (row.Item.Action)
        {
            case CheckAction.EnableAgent:
                if (!_dialogs.Confirm("ssh-agent を有効にしますか", "Windows の ssh-agent サービスを自動で起動する設定にして、今すぐ動かします。このあと管理者の許可を求める画面が出ます。", "有効にする", detail: Shell.EnableAgentCommand)) break;
                return RunAsync("ssh-agent を有効にしています…", async _ =>
                {
                    await Shell.EnableAgentAsync();
                    await ReloadAsync();
                    Status = "ssh-agent を有効にしました。";
                });
            case CheckAction.UseWindowsSshInGit:
                var value = GitSettings.ToSshCommand(_tools.Ssh);
                if (!_dialogs.Confirm("git が使う ssh を変えますか", $"git の全体設定（core.sshCommand）を {value} にします。このパソコンの自分の git すべてに効きます。\n\n戻すときは git config --global --unset core.sshCommand です。", "変える")) break;
                return RunAsync("git の設定を変えています…", async cancel =>
                {
                    await GitSettings.SetSshCommandAsync(GitSettings.Locate()!, _tools.Ssh, cancel);
                    await ReloadAsync();
                    Status = "git が Windows の OpenSSH を使うようにしました。";
                });
        }
        return Task.CompletedTask;
    }
}
