namespace SshKeyManager.Core;

public enum AgentState { Available, NotRunning, Error }

public sealed record AgentStatus(AgentState State, IReadOnlySet<string> Fingerprints, string Detail);

/// <summary>ssh-agent に覚えさせる・忘れさせる。</summary>
public sealed class AgentService(SshTools tools, string askpassExecutable)
{
    public async Task<AgentStatus> GetStatusAsync(CancellationToken cancel = default)
    {
        var result = await ProcessRunner.RunAsync(tools.Add, ["-l", "-E", "sha256"], timeout: TimeSpan.FromSeconds(10), cancel: cancel).ConfigureAwait(false);
        // 0 = 一覧あり、1 = 鍵なし、2 = agent につながらない
        var fingerprints = result.StandardOutput.Split('\n')
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length > 1 && p[1].StartsWith("SHA256:", StringComparison.Ordinal))
            .Select(p => p[1]).ToHashSet(StringComparer.Ordinal);
        var state = result.ExitCode switch { 0 or 1 => AgentState.Available, 2 => AgentState.NotRunning, _ => AgentState.Error };
        return new AgentStatus(state, fingerprints, result.AllOutput);
    }

    public async Task AddAsync(KeyEntry key, Secret? passphrase, CancellationToken cancel = default)
    {
        var result = await KeyService.RunWithAnswersAsync(tools.Add, [key.PrivatePath], askpassExecutable, _ => passphrase, 1, cancel).ConfigureAwait(false);
        if (result.ExitCode == 0) return;
        var output = result.AllOutput;
        throw new SshManagerException(result.ExitCode == 2
            ? "ssh-agent が動いていません。「環境チェック」から有効にできます。"
            : output.Contains("bad permissions", StringComparison.OrdinalIgnoreCase) || output.Contains("UNPROTECTED PRIVATE KEY", StringComparison.Ordinal)
            ? "秘密鍵ファイルのアクセス権が広すぎるため、ssh-agent に登録できませんでした。先に「アクセス権を直す」を押してください。"
            : "ssh-agent に登録できませんでした。パスフレーズが違うか、鍵を読めません。", output);
    }

    public async Task RemoveAsync(KeyEntry key, CancellationToken cancel = default)
    {
        var result = await ProcessRunner.RunAsync(tools.Add, ["-d", key.PublicPath], timeout: TimeSpan.FromSeconds(10), cancel: cancel).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new SshManagerException("ssh-agent から外せませんでした。", result.AllOutput);
    }
}
