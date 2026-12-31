using System.Text;
using SshKeyManager.Core;

namespace SshKeyManager.Tests;

public sealed class ConfigTests : SshTestBase
{
    private ConnectionProfile Profile(KeyEntry key, string alias = "github.com-work", string host = "github.com") =>
        new() { Alias = alias, HostName = host, IdentityFile = Paths.ToConfigPath(key.PrivatePath) };

    private const string Handwritten = """
        # 全体の設定
        ServerAliveInterval 30

        # 会社のサーバー
        Host dev 10.0.0.*
          HostName=dev.example.com
          IdentityFile "~/.ssh/my key"   # メモ
          Port 2222
        Match host foo
          User bar
        Host *
          User nobody
          IdentityFile ~/.ssh/id_default

        """;

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task 追加しても手書きの行は変わらず_消すと元に戻る(string newLine)
    {
        var key = await MakeKey();
        var original = Handwritten.ReplaceLineEndings(newLine);
        WriteConfig(original);
        await Connections.SaveAsync(Profile(key), null);
        var added = File.ReadAllText(Paths.ConfigFile);
        Assert.StartsWith($"# 全体の設定{newLine}ServerAliveInterval 30{newLine}{newLine}# >>> ssh-key-manager: github.com-work{newLine}Host github.com-work{newLine}", added);
        Assert.Contains($"# <<< ssh-key-manager: github.com-work{newLine}{newLine}# 会社のサーバー{newLine}Host dev", added);
        if (newLine == "\r\n") Assert.DoesNotContain("\n", added.Replace("\r\n", ""));
        await Connections.RemoveAsync("github.com-work");
        Assert.Equal(original, File.ReadAllText(Paths.ConfigFile));
        Assert.Equal(2, Directory.GetFiles(Paths.BackupDirectory).Length);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task ShiftJISのコメントもバイト単位で残る()
    {
        var key = await MakeKey();
        byte[] bytes = [0x23, 0x20, 0x89, 0xEF, 0x8E, 0xD0, 0x0A, .. "Host a\n  HostName b\n"u8]; // 「会社」
        File.WriteAllBytes(Paths.ConfigFile, bytes);
        await Connections.SaveAsync(Profile(key), null);
        Assert.True(File.ReadAllBytes(Paths.ConfigFile).AsSpan().EndsWith(bytes));
        await Connections.RemoveAsync("github.com-work");
        Assert.Equal(bytes, File.ReadAllBytes(Paths.ConfigFile));
    }

    [Fact]
    public async Task configが無ければ作る()
    {
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key), null);
        var p = Assert.Single(Connections.List());
        Assert.True(p.IsManaged);
        Assert.Equal(HostingService.GitHub, p.Service);
        Assert.Equal("git@github.com-work:OWNER/REPO.git", p.RemoteUrl("OWNER/REPO"));
        Assert.Single(Connections.UsedBy(key.PrivatePath));
        Assert.Equal(PermissionState.Ok, FilePermissions.Check(Paths.ConfigFile));
    }

    [Fact]
    public async Task 空白とパーセントを含む鍵のパスでも効く()
    {
        Paths.EnsureDirectory();
        var made = await MakeKey();
        var path = Path.Combine(Paths.SshDirectory, "my 100% key");
        File.Move(made.PrivatePath, path);
        var key = KeyStore.TryRead(path)!;
        await Connections.SaveAsync(Profile(key), null);
        Assert.Equal("github.com-work", Assert.Single(Connections.UsedBy(path)).Alias);
    }

    [Fact]
    public async Task 編集は同じ場所で置き換わる()
    {
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key, "github.com"), null);
        await Connections.SaveAsync(Profile(key, "ssh.bitbucket.org", "ssh.bitbucket.org") with { ExtraNames = ["bitbucket.org"] }, null);
        await Connections.SaveAsync(Profile(key, "github.com-2", "ssh.github.com") with { Port = 443, AddKeysToAgent = true }, "github.com");
        var list = Connections.List();
        Assert.Equal(["ssh.bitbucket.org", "github.com-2"], list.Select(p => p.Alias));
        Assert.Equal((443, true, "ssh.github.com"), (list[1].Port, list[1].AddKeysToAgent, list[1].HostName));
        Assert.Equal(["bitbucket.org"], list[0].ExtraNames);
    }

    [Fact]
    public async Task 手書きの同じ名前があれば断る()
    {
        var key = await MakeKey();
        WriteConfig("Host example github.com\n  User x\n");
        var e = await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key, "github.com"), null));
        Assert.Contains("1 行目", e.Message);
        Assert.Equal("Host example github.com\n  User x\n", File.ReadAllText(Paths.ConfigFile));
    }

    [Fact]
    public async Task 自分の設定どうしの重なりも断る()
    {
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key, "ssh.bitbucket.org", "ssh.bitbucket.org") with { ExtraNames = ["bitbucket.org"] }, null);
        await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key, "bitbucket.org", "ssh.bitbucket.org"), null));
        await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key, "SSH.bitbucket.org", "ssh.bitbucket.org"), null));
    }

    [Theory]
    [InlineData("User someone\nHost a\n  Port 1\n")]     // 先頭の全体設定が勝つ
    [InlineData("Host a\n  NoSuchOption yes\n")]          // ssh が読めない行
    [InlineData("Match all\n  User someone\n", true)]     // こちらは後ろになるので効かない = 保存できる
    public async Task 狙いどおり効かないなら保存しない(string text, bool ok = false)
    {
        var key = await MakeKey();
        WriteConfig(text);
        if (ok)
        {
            await Connections.SaveAsync(Profile(key), null);
            return;
        }
        var e = await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key), null));
        Assert.NotNull(e.Detail);
        Assert.Equal(text, File.ReadAllText(Paths.ConfigFile));
        Assert.False(Directory.Exists(Paths.BackupDirectory));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task BOM付きは触らずに理由を伝える()
    {
        var key = await MakeKey();
        File.WriteAllText(Paths.ConfigFile, "Host a\n", new UTF8Encoding(true));
        var before = File.ReadAllBytes(Paths.ConfigFile);
        Assert.Contains("BOM", (await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key), null))).Message);
        Assert.Equal(before, File.ReadAllBytes(Paths.ConfigFile));
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("*")]
    [InlineData("-oProxyCommand=x")]
    [InlineData("a\nProxyCommand x")]
    [InlineData("")]
    public async Task 接続名に余計なものは書けない(string alias)
    {
        var key = await MakeKey();
        await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key, alias), null));
        Assert.False(File.Exists(Paths.ConfigFile));
    }

    [Fact]
    public async Task 目印が壊れていたら手書きとして扱い変えない()
    {
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key), null);
        var broken = File.ReadAllText(Paths.ConfigFile).Replace("# <<< ssh-key-manager: github.com-work", "# 消した");
        WriteConfig(broken);
        Assert.False(Assert.Single(Connections.List()).IsManaged);
        await Assert.ThrowsAsync<SshManagerException>(() => Connections.RemoveAsync("github.com-work"));
        Assert.Equal(broken, File.ReadAllText(Paths.ConfigFile));
    }

    [Fact]
    public async Task 目印の中に書き足された行も編集や削除で消さない()
    {
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key), null);
        var edited = File.ReadAllText(Paths.ConfigFile).Replace("    IdentitiesOnly yes", "    IdentitiesOnly yes\n    ProxyJump gate");
        WriteConfig(edited);
        Assert.False(Assert.Single(Connections.List()).IsManaged);
        await Assert.ThrowsAsync<SshManagerException>(() => Connections.SaveAsync(Profile(key), "github.com-work"));
        await Assert.ThrowsAsync<SshManagerException>(() => Connections.RemoveAsync("github.com-work"));
        Assert.Equal(edited, File.ReadAllText(Paths.ConfigFile));
    }

    [Fact]
    public async Task ブロックの後ろに書き足された設定は削除で巻き込まない()
    {
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key), null);
        File.AppendAllText(Paths.ConfigFile, "    Compression yes\nHost z\n    Port 5\n");
        await Connections.RemoveAsync("github.com-work");
        Assert.Contains("Compression yes", File.ReadAllText(Paths.ConfigFile));
        Assert.Contains("Host z", File.ReadAllText(Paths.ConfigFile));
    }

    [Fact]
    public async Task 続けて何度も書き換えても控えが重ならない()
    {
        var key = await MakeKey();
        for (var i = 0; i < 12; i++) await Connections.SaveAsync(Profile(key, "github.com-" + i), null);
        for (var i = 0; i < 12; i++) await Connections.RemoveAsync("github.com-" + i);
        Assert.Empty(Connections.List());
        Assert.Equal(20, Directory.GetFiles(Paths.BackupDirectory).Length);
    }

    [Fact]
    public async Task 控えは20個まで残し_ほかのファイルは消さない()
    {
        Directory.CreateDirectory(Paths.BackupDirectory);
        for (var i = 10; i < 40; i++) File.WriteAllText(Path.Combine(Paths.BackupDirectory, $"config-20250101-0000{i}-000"), "");
        File.WriteAllText(Path.Combine(Paths.BackupDirectory, "config-mine"), "");
        WriteConfig("Host a\n  Port 1\n");
        var key = await MakeKey();
        await Connections.SaveAsync(Profile(key), null);
        Assert.Equal(21, Directory.GetFiles(Paths.BackupDirectory).Length);
        Assert.True(File.Exists(Path.Combine(Paths.BackupDirectory, "config-mine")));
    }
}
