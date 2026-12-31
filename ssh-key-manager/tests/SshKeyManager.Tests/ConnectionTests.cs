using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using SshKeyManager.Core;

namespace SshKeyManager.Tests;

/// <summary>手元に立てた試験用の sshd に、アプリと同じ手順でつなぐ。</summary>
public sealed class ConnectionTests : SshTestBase
{
    [Fact]
    public async Task 接続テストの成功_未登録_パスフレーズ違い_鍵の違い()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/usr/sbin/sshd") || Environment.UserName != "root") return;
        var server = Path.Combine(Root, "server");
        Directory.CreateDirectory(server);
        await ProcessRunner.RunAsync(Tools.Keygen, ["-q", "-t", "ed25519", "-N", "", "-f", Path.Combine(server, "host")]);
        var ok = await MakeKey("id_ok", "passphrase-1");
        var other = await MakeKey("id_other");
        File.WriteAllText(Path.Combine(server, "auth"), ok.Public!.Line + "\n");
        File.WriteAllText(Path.Combine(server, "greet"), "#!/bin/sh\necho \"Hi tester! You've successfully authenticated, but GitHub does not provide shell access.\" >&2\nexit 1\n");
        File.SetUnixFileMode(Path.Combine(server, "greet"), (UnixFileMode)0b111_101_101);
        var port = FreePort();
        File.WriteAllText(Path.Combine(server, "conf"), $"""
            Port {port}
            ListenAddress 127.0.0.1
            HostKey "{server}/host"
            AuthorizedKeysFile "{server}/auth"
            ForceCommand "{server}/greet"
            PermitRootLogin yes
            StrictModes no
            PidFile none
            """);
        Directory.CreateDirectory("/run/sshd");
        using var sshd = Process.Start(new ProcessStartInfo("/usr/sbin/sshd", ["-D", "-e", "-f", Path.Combine(server, "conf")]) { RedirectStandardError = true })!;
        try
        {
            await WaitForPort(port);
            var tester = new ConnectionTester(Paths, Tools, Askpass);
            ConnectionProfile Make(string alias, KeyEntry key) => new()
                { Alias = alias, HostName = "127.0.0.1", Port = port, User = "root", IdentityFile = Paths.ToConfigPath(key.PrivatePath) };
            await Connections.SaveAsync(Make("ok", ok), null);
            await Connections.SaveAsync(Make("other", other), null);

            // 知らないサーバーの鍵は、断ればつながない
            string? asked = null;
            var refused = await tester.TestConnectionAsync(Make("ok", ok), Secret.From("passphrase-1"), (p, _) => { asked = p; return Task.FromResult(false); });
            Assert.Equal(TestOutcome.HostKeyProblem, refused.Outcome);
            Assert.Contains("SHA256:", asked);

            var good = await tester.TestConnectionAsync(Make("ok", ok), Secret.From("passphrase-1"), (_, _) => Task.FromResult(true));
            Assert.Equal((TestOutcome.Success, "tester"), (good.Outcome, good.Account));

            ConnectionTester.ConfirmHostKey never = (_, _) => throw new InvalidOperationException("もう聞かれないはず");
            var wrong = await tester.TestConnectionAsync(Make("ok", ok), Secret.From("wrong-wrong"), never);
            Assert.True(wrong.Outcome is TestOutcome.WrongPassphrase or TestOutcome.NotRegistered, wrong.Output);
            Assert.Contains("パスフレーズ", wrong.Message);
            Assert.DoesNotContain("wrong-wrong", wrong.Output);

            Assert.Equal(TestOutcome.NotRegistered, (await tester.TestConnectionAsync(Make("other", other), null, never)).Outcome);

            // サーバーの鍵がすり替わったら止まる
            var hosts = File.ReadAllLines(Paths.KnownHostsFile);
            var fake = await MakeKey("fake");
            File.WriteAllText(Paths.KnownHostsFile, $"[127.0.0.1]:{port} {fake.Public!.Algorithm} {fake.Public.Base64}\n");
            Assert.NotEmpty(hosts);
            Assert.Equal(TestOutcome.HostKeyProblem, (await tester.TestConnectionAsync(Make("ok", ok), Secret.From("passphrase-1"), (_, _) => Task.FromResult(true))).Outcome);
        }
        finally
        {
            sshd.Kill(entireProcessTree: true);
        }
        Assert.Equal(TestOutcome.NetworkProblem, (await new ConnectionTester(Paths, Tools, Askpass).TestConnectionAsync(
            new ConnectionProfile { Alias = "other" }, null, (_, _) => Task.FromResult(false))).Outcome);
    }

    [Theory]
    [InlineData(1, "Hi naka-mura! You've successfully authenticated, but GitHub does not provide shell access.", TestOutcome.Success)]
    [InlineData(0, "authenticated via ssh key.\n\nYou can use git to connect to Bitbucket. Shell access is disabled", TestOutcome.Success)]
    [InlineData(255, "git@github.com: Permission denied (publickey).", TestOutcome.NotRegistered)]
    [InlineData(255, "ssh: Could not resolve hostname github.com: No such host is known.", TestOutcome.NetworkProblem)]
    [InlineData(255, "ssh: connect to host github.com port 22: Connection timed out", TestOutcome.NetworkProblem)]
    [InlineData(255, "@ WARNING: UNPROTECTED PRIVATE KEY FILE! @\nPermission denied (publickey).", TestOutcome.KeyFileProblem)]
    [InlineData(255, "@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @\nHost key verification failed.", TestOutcome.HostKeyProblem)]
    [InlineData(255, "???", TestOutcome.Unknown)]
    public void 出力を読み分ける(int code, string output, TestOutcome expected) =>
        Assert.Equal(expected, ConnectionTester.Interpret(new ProcessResult(code, "", output), HostingService.GitHub, false, 22).Outcome);

    [Theory]
    [InlineData("github", "SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU", "SHA256:p2QAMXNIC1TJYWeIOttrVc98/R1BUFWu3/LiyKgUfQM", "SHA256:uNiVztksCsDhcc0u9e8BujQXVUpKZIDTMczCvj3tD2s")]
    [InlineData("bitbucket", "SHA256:ybgmFkzwOSotHTHLJgHO0QN8L0xErw6vd0VhFA9m3SM", "SHA256:FC73VB6C4OQLSCrjEayhMp9UMxS97caD/Yyi2bhW/J0", "SHA256:46OSHA1Rmj8E8ERTC6xkNcmGOw9oFxYr0WF6zWW8l1E")]
    public void 内蔵のホスト鍵は公式の指紋と一致する(string id, params string[] fingerprints)
    {
        var service = HostingService.All.Single(s => s.Id == id);
        Assert.Equal(fingerprints, service.HostKeys.Select(k => PublicKey.TryParse(k)!.Fingerprint));
        Assert.True(service.MatchesOfficialFingerprint("ED25519 key fingerprint is " + fingerprints[0] + "."));
        Assert.False(service.MatchesOfficialFingerprint("SHA256:AAAA"));
    }

    [Fact]
    public async Task known_hostsへ公式の鍵を1度だけ足し_違う鍵には触らない()
    {
        Paths.EnsureDirectory();
        File.WriteAllText(Paths.KnownHostsFile, "example ssh-ed25519 AAAA"); // 末尾に改行なし
        Assert.True(KnownHosts.AddOfficial(Paths, HostingService.GitHub, "github.com", 22));
        Assert.False(KnownHosts.AddOfficial(Paths, HostingService.GitHub, "github.com", 22));
        Assert.Equal(4, File.ReadAllLines(Paths.KnownHostsFile).Length);
        // ハッシュ化しても見つけられる
        await ProcessRunner.RunAsync(Tools.Keygen, ["-H", "-f", Paths.KnownHostsFile]);
        Assert.Contains("|1|", File.ReadAllText(Paths.KnownHostsFile));
        Assert.Equal(KnownHostState.Registered, KnownHosts.Check(Paths.KnownHostsFile, HostingService.GitHub, "github.com", 22));
        Assert.Equal(KnownHostState.Missing, KnownHosts.Check(Paths.KnownHostsFile, HostingService.GitHub, "ssh.github.com", 443));

        var fake = await MakeKey();
        var line = $"github.com {fake.Public!.Algorithm} {fake.Public.Base64}\n";
        File.WriteAllText(Paths.KnownHostsFile, line);
        Assert.Equal(KnownHostState.Conflict, KnownHosts.Check(Paths.KnownHostsFile, HostingService.GitHub, "github.com", 22));
        Assert.False(KnownHosts.AddOfficial(Paths, HostingService.GitHub, "github.com", 22));
        Assert.Equal(line, File.ReadAllText(Paths.KnownHostsFile));
    }

    [Fact]
    public async Task 環境チェックが古いBitbucketの設定とアクセス権を知らせる()
    {
        var key = await MakeKey();
        WriteConfig("Host bitbucket.org\n  IdentityFile x\nHost bb\n  HostName bitbucket.org\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(key.PrivatePath, (UnixFileMode)0b110_100_100);
        var items = await EnvironmentCheck.RunAsync(Paths, Tools, new AgentStatus(AgentState.NotRunning, new HashSet<string>(), ""), KeyStore.List(Paths), Connections.List());
        Assert.Contains(items, i => i.Level == CheckLevel.Warning && i.Message.Contains("1 行目「bitbucket.org」、3 行目「bb」"));
        if (!OperatingSystem.IsWindows()) Assert.Contains(items, i => i.Level == CheckLevel.Warning && i.Message.Contains("id_test"));
    }

    [Theory]
    [InlineData("OpenSSH_for_Windows_9.5p1, LibreSSL 3.8.2", 9, 5)]
    [InlineData("OpenSSH_10.6p2, OpenSSL 3.5.0", 10, 6)]
    public void 版を読める(string text, int major, int minor) => Assert.Equal(new Version(major, minor), SshTools.ParseVersion(text));

    private static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private static async Task WaitForPort(int port)
    {
        for (var i = 0; i < 100; i++)
        {
            try
            {
                using var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException) { await Task.Delay(50); }
        }
        throw new TimeoutException("sshd が起動しません");
    }
}
