using System.Diagnostics;
using SshKeyManager.Core;

namespace SshKeyManager.Tests;

public sealed class KeyTests : SshTestBase
{
    private const string Pass = "correct horse \"b4ttery\" $HOME %x";

    [Theory]
    [InlineData(KeyAlgorithm.EcdsaP384, "ECDSA P-384")]
    [InlineData(KeyAlgorithm.Ed25519, "Ed25519")]
    [InlineData(KeyAlgorithm.Rsa4096, "RSA 4096")]
    public async Task 種類ごとに作れて指紋がssh_keygenと一致する(KeyAlgorithm algorithm, string type)
    {
        var key = await MakeKey("id_a", Pass, algorithm);
        Assert.Equal(type, key.Public!.DisplayType);
        Assert.Equal("test@example", key.Public.Comment);
        Assert.Equal(PrivateKeyProtection.Encrypted, key.Protection);
        Assert.Equal(PermissionState.Ok, FilePermissions.Check(key.PrivatePath));
        var r = await ProcessRunner.RunAsync(Tools.Keygen, ["-lf", key.PublicPath]);
        Assert.Contains(key.Public.Fingerprint + " ", r.StandardOutput);
        Assert.Equal("id_a", Assert.Single(KeyStore.List(Paths)).Name);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task 設定したパスフレーズだけで開ける()
    {
        var key = await MakeKey(passphrase: Pass);
        var good = await ProcessRunner.RunAsync(Tools.Keygen, ["-y", "-P", Pass, "-f", key.PrivatePath]);
        Assert.Equal(0, good.ExitCode);
        Assert.StartsWith(key.Public!.Algorithm + " " + key.Public.Base64, good.StandardOutput);
        Assert.NotEqual(0, (await ProcessRunner.RunAsync(Tools.Keygen, ["-y", "-P", Pass + "x", "-f", key.PrivatePath])).ExitCode);
    }

    [Fact]
    public async Task パスフレーズなしでも作れる()
    {
        var key = await MakeKey();
        Assert.Equal(PrivateKeyProtection.None, key.Protection);
    }

    [Theory]
    [InlineData("id_x", "id_x")]
    [InlineData("id_x", "id_x.pub")]
    public async Task 既にあるファイルは上書きしない(string name, string existing)
    {
        Paths.EnsureDirectory();
        var file = Path.Combine(Paths.SshDirectory, existing);
        File.WriteAllText(file, "大事な中身");
        await Assert.ThrowsAsync<SshManagerException>(() => MakeKey(name));
        Assert.Equal("大事な中身", File.ReadAllText(file));
        Assert.Single(Directory.GetFileSystemEntries(Paths.SshDirectory));
    }

    [Theory]
    [InlineData("config")]
    [InlineData("known_hosts")]
    [InlineData("authorized_keys")]
    [InlineData("../evil")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("-oProxyCommand")]
    [InlineData("id key")]
    [InlineData("key.pub")]
    [InlineData("NUL")]
    [InlineData("com1.txt")]
    [InlineData("")]
    [InlineData("鍵")]
    [InlineData("id\n")]
    public void 危ない名前は断る(string name) => Assert.NotNull(Keys.ValidateNewName(name));

    [Theory]
    [InlineData("id_ecdsa_github")]
    [InlineData("work.key-1")]
    public void 普通の名前は通す(string name) => Assert.Null(Keys.ValidateNewName(name));

    [Theory]
    [InlineData("short")]
    [InlineData("日本語のパスフレーズです")]
    [InlineData("tab\ttab\ttab")]
    public void 使えないパスフレーズは断る(string p) => Assert.NotNull(KeyService.ValidateNewPassphrase(p));

    [Fact]
    public async Task 答えを渡せなかったときパスフレーズなしの鍵を残さない()
    {
        // ssh-keygen は askpass が失敗すると空のパスフレーズとみなす。その鍵を渡してしまわないこと。
        var broken = new KeyService(Paths, Tools, OperatingSystem.IsWindows() ? "missing.exe" : "/bin/false");
        await Assert.ThrowsAsync<SshManagerException>(() =>
            broken.CreateAsync(new NewKeyRequest("id_x", KeyAlgorithm.Ed25519, "c"), Secret.From(Pass)));
        Assert.Empty(Directory.GetFileSystemEntries(Paths.SshDirectory));
    }

    [Fact]
    public async Task パスフレーズを変更_解除_設定できる()
    {
        var key = await MakeKey(passphrase: Pass);
        await Keys.ChangePassphraseAsync(key, Secret.From(Pass), Secret.From("new passphrase"));
        Assert.Equal(0, (await ProcessRunner.RunAsync(Tools.Keygen, ["-y", "-P", "new passphrase", "-f", key.PrivatePath])).ExitCode);

        key = KeyStore.TryRead(key.PrivatePath)!;
        await Keys.ChangePassphraseAsync(key, Secret.From("new passphrase"), null);
        Assert.Equal(PrivateKeyProtection.None, KeyStore.TryRead(key.PrivatePath)!.Protection);

        key = KeyStore.TryRead(key.PrivatePath)!;
        await Keys.ChangePassphraseAsync(key, null, Secret.From(Pass));
        Assert.Equal(PrivateKeyProtection.Encrypted, KeyStore.TryRead(key.PrivatePath)!.Protection);
        Assert.Equal(PermissionState.Ok, FilePermissions.Check(key.PrivatePath));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task 今のパスフレーズが違えば鍵は1バイトも変わらない()
    {
        var key = await MakeKey(passphrase: Pass);
        var before = File.ReadAllBytes(key.PrivatePath);
        var e = await Assert.ThrowsAsync<SshManagerException>(() => Keys.ChangePassphraseAsync(key, Secret.From("wrong wrong"), Secret.From("new passphrase")));
        Assert.Contains("今のパスフレーズが違います", e.Message);
        Assert.DoesNotContain("wrong wrong", e.ToString() + e.Detail);
        Assert.Equal(before, File.ReadAllBytes(key.PrivatePath));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task 公開鍵ファイルを秘密鍵から作り直せる()
    {
        var key = await MakeKey(passphrase: Pass);
        var original = key.Public!;
        File.Delete(key.PublicPath);
        var missing = KeyStore.TryRead(key.PrivatePath)!;
        Assert.False(missing.HasPublicFile);
        await Keys.RestorePublicFileAsync(missing, Secret.From(Pass));
        Assert.Equal(original.Base64, KeyStore.TryRead(key.PrivatePath)!.Public!.Base64);
        await Assert.ThrowsAsync<SshManagerException>(() => Keys.RestorePublicFileAsync(missing, Secret.From(Pass)));
    }

    [Fact]
    public async Task パスフレーズは引数にも環境変数にも出ない()
    {
        if (OperatingSystem.IsWindows()) return; // /proc で確かめるので Linux だけ
        const string marker = "UNIQUE-marker-9f3a";
        var seen = new List<string>();
        using var stop = new CancellationTokenSource();
        var watcher = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                foreach (var dir in Directory.GetDirectories("/proc").Where(d => int.TryParse(Path.GetFileName(d), out var pid) && pid != Environment.ProcessId))
                    try
                    {
                        var command = File.ReadAllText(dir + "/cmdline");
                        if (!command.Contains("ssh-keygen") && !command.Contains("AskpassHost")) continue;
                        lock (seen) seen.Add(command + File.ReadAllText(dir + "/environ"));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
        await MakeKey(passphrase: marker);
        await stop.CancelAsync();
        await watcher;
        Assert.Contains(seen, s => s.Contains("ssh-keygen"));
        Assert.Contains(seen, s => s.Contains("AskpassHost"));
        Assert.DoesNotContain(seen, s => s.Contains(marker));
    }

    [Fact]
    public async Task 古い形式の鍵も暗号化の有無を見分ける()
    {
        Paths.EnsureDirectory();
        foreach (var (name, pass) in new[] { ("plain", ""), ("locked", "abcdefgh") })
            await ProcessRunner.RunAsync(Tools.Keygen, ["-q", "-t", "rsa", "-b", "2048", "-m", "PEM", "-N", pass, "-f", Path.Combine(Paths.SshDirectory, name)]);
        File.WriteAllText(Path.Combine(Paths.SshDirectory, "notes.txt"), "鍵ではない");
        var keys = KeyStore.List(Paths);
        Assert.Equal([("locked", PrivateKeyProtection.Encrypted), ("plain", PrivateKeyProtection.None)], keys.Select(k => (k.Name, k.Protection)));
        Assert.Contains("3072", HostingService.GitHub.KeyWarning(keys[0].Public!));
        Assert.Null(HostingService.Bitbucket.KeyWarning(keys[0].Public!));
    }

    [Fact]
    public async Task 削除は渡された方法だけで片づける()
    {
        var key = await MakeKey();
        var trashed = new List<string>();
        KeyService.Delete(key, trashed.Add);
        Assert.Equal([key.PrivatePath, key.PublicPath], trashed);
        Assert.True(File.Exists(key.PrivatePath));
    }

    [Fact]
    public async Task アクセス権が広い鍵を見つけて直せる()
    {
        var key = await MakeKey();
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(key.PrivatePath, (UnixFileMode)0b110_100_100);
        Assert.Equal(PermissionState.TooOpen, FilePermissions.Check(key.PrivatePath));
        FilePermissions.Restrict(key.PrivatePath);
        Assert.Equal(PermissionState.Ok, FilePermissions.Check(key.PrivatePath));
    }

    [Fact]
    public async Task agentに登録して外せる()
    {
        if (OperatingSystem.IsWindows()) return;
        var socket = Path.Combine("/tmp", "sshkm-agent-" + Guid.NewGuid().ToString("N")[..8]);
        using var agent = Process.Start(new ProcessStartInfo(Path.Combine(Tools.Directory, "ssh-agent"), ["-D", "-a", socket]) { RedirectStandardOutput = true })!;
        try
        {
            for (var i = 0; i < 50 && !File.Exists(socket); i++) await Task.Delay(50);
            Environment.SetEnvironmentVariable("SSH_AUTH_SOCK", socket);
            var service = new AgentService(Tools, Askpass);
            var key = await MakeKey(passphrase: Pass);
            Assert.Empty((await service.GetStatusAsync()).Fingerprints);
            await Assert.ThrowsAsync<SshManagerException>(() => service.AddAsync(key, Secret.From("wrong wrong")));
            await service.AddAsync(key, Secret.From(Pass));
            Assert.Contains(key.Public!.Fingerprint, (await service.GetStatusAsync()).Fingerprints);
            await service.RemoveAsync(key);
            Assert.Empty((await service.GetStatusAsync()).Fingerprints);
        }
        finally
        {
            agent.Kill();
            Environment.SetEnvironmentVariable("SSH_AUTH_SOCK", null);
        }
        Assert.Equal(AgentState.NotRunning, (await new AgentService(Tools, Askpass).GetStatusAsync()).State);
    }
}
