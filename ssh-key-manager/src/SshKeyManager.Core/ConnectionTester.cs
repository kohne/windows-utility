using System.Text.RegularExpressions;

namespace SshKeyManager.Core;

public enum TestOutcome { Success, NotRegistered, HostKeyProblem, NetworkProblem, WrongPassphrase, KeyFileProblem, ServiceRefused, Unknown }

public sealed record TestResult(TestOutcome Outcome, string Message, string Output, string? Account = null);

public sealed partial class ConnectionTester(SshPaths paths, SshTools tools, string askpassExecutable)
{
    /// <summary>知らないホスト鍵を信用するか聞く。引数は ssh の確認文。</summary>
    public delegate Task<bool> ConfirmHostKey(string prompt, CancellationToken cancel);

    /// <summary>接続設定のとおりに（git と同じ config を読んで）つなぐ。</summary>
    public Task<TestResult> TestConnectionAsync(ConnectionProfile profile, Secret? passphrase, ConfirmHostKey confirm, CancellationToken cancel = default)
    {
        string[] config = paths.IsDefault ? [] : ["-F", paths.ConfigFile];
        return RunAsync([.. config, profile.Alias], profile.Service, profile.EffectiveHostName, profile.Port, passphrase, confirm, cancel);
    }

    /// <summary>config を使わず、この鍵だけでつなぐ。</summary>
    public Task<TestResult> TestKeyAsync(KeyEntry key, HostingService service, Secret? passphrase, ConfirmHostKey confirm, CancellationToken cancel = default) =>
        RunAsync(["-F", "none", "-i", key.PrivatePath, "-o", "IdentitiesOnly=yes", "git@" + service.HostName],
            service, service.HostName, 22, passphrase, confirm, cancel);

    private async Task<TestResult> RunAsync(string[] target, HostingService? service, string host, int port,
        Secret? passphrase, ConfirmHostKey confirm, CancellationToken cancel)
    {
        var official = Path.Combine(Path.GetTempPath(), "sshkm-known-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 公式のホスト鍵が分かっている相手では、それと違う鍵を出すサーバーにはつながない。
            var known = $"\"{Slash(paths.KnownHostsFile)}\"";
            var hasOfficial = service is not null && IsPublished(service, host, port);
            if (hasOfficial)
            {
                await File.WriteAllLinesAsync(official, service!.KnownHostsLines(host, port), cancel).ConfigureAwait(false);
                known += $" \"{Slash(official)}\"";
            }
            string[] options =
            [
                "-T",
                "-o", "ConnectTimeout=15",
                "-o", "PreferredAuthentications=publickey",
                "-o", "NumberOfPasswordPrompts=1",
                "-o", "UpdateHostKeys=no",
                "-o", "AddKeysToAgent=no",
                "-o", "ClearAllForwardings=yes",
                "-o", "StrictHostKeyChecking=" + (hasOfficial ? "yes" : "ask"),
                "-o", "UserKnownHostsFile=" + known,
            ];
            var passphraseAsked = 0;
            await using var server = new AskpassServer(async (prompt, token) =>
            {
                if (prompt.Contains("(yes/no", StringComparison.Ordinal))
                    return System.Text.Encoding.ASCII.GetBytes(await confirm(prompt, token).ConfigureAwait(false) ? "yes" : "no");
                if (prompt.Contains("passphrase", StringComparison.OrdinalIgnoreCase) && Interlocked.Increment(ref passphraseAsked) == 1)
                    return passphrase?.CopyBytes();
                return null;
            });
            var result = await ProcessRunner.RunAsync(tools.Ssh, [.. options, .. target],
                server.BuildEnvironment(askpassExecutable), TimeSpan.FromMinutes(3), cancel).ConfigureAwait(false);
            return Interpret(result, service, passphraseAsked > 0, port);
        }
        finally
        {
            File.Delete(official);
        }
    }

    private static string Slash(string path) => OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;

    /// <summary>公式にホスト鍵が公開されている接続先か。altssh.bitbucket.org は一覧に無いので、指紋を見せて確認する。</summary>
    public static bool IsPublished(HostingService service, string host, int port) =>
        (port == 22 && string.Equals(host, service.HostName, StringComparison.OrdinalIgnoreCase)) ||
        (port == 443 && service == HostingService.GitHub && string.Equals(host, service.Port443HostName, StringComparison.OrdinalIgnoreCase));

    internal static TestResult Interpret(ProcessResult result, HostingService? service, bool passphraseAsked, int port)
    {
        var text = result.AllOutput;
        var name = service is null ? "接続先" : service.DisplayName + " ";
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);
        TestResult Make(TestOutcome outcome, string message, string? account = null) => new(outcome, message, text, account);

        // GitHub は成功しても終了コード 1 を返すので、文で見分ける。
        if (GitHubGreeting().Match(text) is { Success: true } hi)
            return Make(TestOutcome.Success, $"つながりました。{name}のアカウント「{hi.Groups[1].Value}」として認識されています。", hi.Groups[1].Value);
        if (Has("authenticated via") || Has("logged in as") || Has("You can use git"))
            return Make(TestOutcome.Success, $"つながりました。{name}がこの鍵を受け付けています。");
        if (Has("REMOTE HOST IDENTIFICATION HAS CHANGED"))
            return Make(TestOutcome.HostKeyProblem, "接続先のサーバーの鍵が、known_hosts の記録や公式の鍵と違います。通信が横取りされている恐れがあるため、つないでいません。");
        if (Has("Host key verification failed") || Has("host key is known for") || Has("No matching host key"))
            return Make(TestOutcome.HostKeyProblem, "サーバーの鍵を確認できなかったため、つないでいません。");
        if (Has("UNPROTECTED PRIVATE KEY FILE") || Has("bad permissions"))
            return Make(TestOutcome.KeyFileProblem, "秘密鍵ファイルのアクセス権が広すぎるため、ssh が鍵を使いませんでした。鍵の画面の「アクセス権を直す」で直せます。");
        if (Has("incorrect passphrase") || (passphraseAsked && Has("Permission denied") && Has("Load key")))
            return Make(TestOutcome.WrongPassphrase, "パスフレーズが違うようです。");
        if (Has("no such identity") || Has("Identity file") && Has("not accessible"))
            return Make(TestOutcome.KeyFileProblem, "設定にある鍵ファイルが見つかりません。");
        if (Has("Permission denied"))
            return Make(TestOutcome.NotRegistered, passphraseAsked
                ? $"{name}がこの鍵を受け付けませんでした。パスフレーズが違うか、公開鍵がまだ登録されていません。"
                : $"{name}がこの鍵を受け付けませんでした。公開鍵がまだ登録されていないか、別のアカウントに登録されています。");
        if (Has("Could not resolve hostname") || Has("timed out") || Has("Connection refused") || Has("Network is unreachable") || Has("No route to host") || Has("Connection reset") || Has("Connection closed"))
            return Make(TestOutcome.NetworkProblem, port == 22 && service is not null
                ? $"{name}に届きませんでした。会社などのネットワークで 22 番ポートが止められているときは、接続設定で「443 番ポートを使う」を試してください。"
                : $"{name}に届きませんでした。ネットワークと接続先を確かめてください。");
        return Make(result.ExitCode == 0 ? TestOutcome.Success : TestOutcome.Unknown,
            result.ExitCode == 0 ? "つながりました。" : "結果を判断できませんでした。下の ssh の出力を見てください。");
    }

    [GeneratedRegex(@"Hi ([^\s!]+)! You've successfully authenticated")]
    private static partial Regex GitHubGreeting();
}
