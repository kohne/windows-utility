using Microsoft.Win32;

namespace SshKeyManager.Core;

public enum CheckLevel { Ok, Info, Warning }
public enum CheckAction { None, EnableAgent, UseWindowsSshInGit }

public sealed record CheckItem(CheckLevel Level, string Title, string Message, CheckAction Action = CheckAction.None);

/// <summary>git の設定のうち、どの ssh を使うかだけを見る・変える。</summary>
public static class GitSettings
{
    public static string? Locate()
    {
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        var candidates = SshTools.PathDirectories();
        if (OperatingSystem.IsWindows())
            candidates = candidates
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd"));
        return candidates.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
    }

    public static async Task<string?> GetSshCommandAsync(string git, CancellationToken cancel = default)
    {
        var r = await ProcessRunner.RunAsync(git, ["config", "--global", "--get", "core.sshCommand"], timeout: TimeSpan.FromSeconds(10), cancel: cancel).ConfigureAwait(false);
        return r.ExitCode == 0 && r.StandardOutput.Trim() is { Length: > 0 } v ? v : null;
    }

    /// <summary>core.sshCommand に書く形。シェルが解釈するので / 区切りにし、空白があれば引用符で囲む。</summary>
    public static string ToSshCommand(string sshExecutable)
    {
        var path = sshExecutable.Replace('\\', '/');
        return path.Contains(' ') ? $"\"{path}\"" : path;
    }

    public static async Task SetSshCommandAsync(string git, string sshExecutable, CancellationToken cancel = default)
    {
        var r = await ProcessRunner.RunAsync(git, ["config", "--global", "core.sshCommand", ToSshCommand(sshExecutable)], timeout: TimeSpan.FromSeconds(10), cancel: cancel).ConfigureAwait(false);
        if (r.ExitCode != 0) throw new SshManagerException("git の設定を変えられませんでした。", r.AllOutput);
    }
}

public static class EnvironmentCheck
{
    public static async Task<IReadOnlyList<CheckItem>> RunAsync(SshPaths paths, SshTools tools, AgentStatus agent,
        IReadOnlyList<KeyEntry> keys, IReadOnlyList<ConnectionProfile> profiles, CancellationToken cancel = default)
    {
        var items = new List<CheckItem>();

        var (text, version) = await tools.GetVersionAsync(cancel).ConfigureAwait(false);
        items.Add(version is null || version < new Version(8, 4)
            ? new(CheckLevel.Warning, "OpenSSH", $"{tools.DisplayName}（{text}）。8.4 より古いか、版が分かりません。パスフレーズ付きの鍵の操作がうまくいかない場合は、Windows Update などで新しくしてください。")
            : new(CheckLevel.Ok, "OpenSSH", $"{tools.DisplayName}（{text}）を使います。"));

        items.Add(agent.State == AgentState.Available
            ? new(CheckLevel.Ok, "ssh-agent", $"動いています。覚えている鍵は {agent.Fingerprints.Count} 個です。")
            : new(CheckLevel.Info, "ssh-agent", IsAgentDisabled()
                ? "無効になっています（Windows の初期状態）。有効にすると、パスフレーズを毎回入れずに済みます。"
                : "動いていません。起動すると、パスフレーズを毎回入れずに済みます。", OperatingSystem.IsWindows() ? CheckAction.EnableAgent : CheckAction.None));

        var git = GitSettings.Locate();
        if (git is null)
        {
            items.Add(new(CheckLevel.Info, "git が使う ssh", "git が見つかりません。"));
        }
        else
        {
            var command = await GitSettings.GetSshCommandAsync(git, cancel).ConfigureAwait(false);
            var overridden = new[] { "GIT_SSH_COMMAND", "GIT_SSH" }.FirstOrDefault(v => Environment.GetEnvironmentVariable(v) is { Length: > 0 });
            if (overridden is not null)
                items.Add(new(CheckLevel.Info, "git が使う ssh", $"環境変数 {overridden} で決められています。"));
            else if (command is not null)
                items.Add(new(CheckLevel.Ok, "git が使う ssh", $"core.sshCommand の設定どおり {command} を使います。"));
            else if (tools.Source == SshToolSource.Windows)
                items.Add(new(CheckLevel.Info, "git が使う ssh",
                    "指定がないので、Git for Windows では付属の ssh が使われます（導入時に外部の OpenSSH を選んだ場合を除く）。鍵と config は同じものを読みますが、付属の ssh は Windows の ssh-agent を使えないため、パスフレーズ付きの鍵では毎回入力が要ります。",
                    CheckAction.UseWindowsSshInGit));
            else
                items.Add(new(CheckLevel.Ok, "git が使う ssh", "既定の ssh を使います。"));
        }

        var old = profiles.Where(p => string.Equals(p.EffectiveHostName, "bitbucket.org", StringComparison.OrdinalIgnoreCase)).ToList();
        if (old.Count > 0)
            items.Add(new(CheckLevel.Warning, "Bitbucket の古い接続先",
                $"config の {string.Join("、", old.Select(p => $"{p.LineNumber} 行目「{p.Alias}」"))} が bitbucket.org につなぐ設定です。Bitbucket は SSH の接続先を ssh.bitbucket.org に移し、bitbucket.org への SSH は 2026 年 12 月 10 日に終了と案内しています。HostName を ssh.bitbucket.org に直してください。"));

        foreach (var service in HostingService.All)
            if (KnownHosts.Check(paths.KnownHostsFile, service, service.HostName, 22) == KnownHostState.Conflict)
                items.Add(new(CheckLevel.Warning, $"{service.DisplayName} のサーバーの鍵",
                    $"known_hosts にある {service.HostName} の鍵が、公式に公開されている鍵と違います。古い記録なら「ssh-keygen -R {service.HostName}」で消せます。覚えがなければ、通信の横取りも疑ってください。"));

        var open = keys.Where(k => FilePermissions.Check(k.PrivatePath) == PermissionState.TooOpen).Select(k => k.Name).ToList();
        items.Add(open.Count > 0
            ? new(CheckLevel.Warning, "秘密鍵のアクセス権", $"{string.Join("、", open)} を、ほかのユーザーも読める状態です。鍵の画面の「アクセス権を直す」で直せます。")
            : new(CheckLevel.Ok, "秘密鍵のアクセス権", "ほかのユーザーが読める秘密鍵はありません。"));
        return items;
    }

    private static bool IsAgentDisabled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ssh-agent");
            return key?.GetValue("Start") is 4;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
