using System.Text.RegularExpressions;

namespace SshKeyManager.Core;

public sealed partial class ConnectionService(SshPaths paths, SshTools tools)
{
    private const int KeepBackups = 20;

    public IReadOnlyList<ConnectionProfile> List() => Read().Document.Profiles;

    /// <summary>この鍵を使っている設定（手書きも含む）。</summary>
    public IReadOnlyList<ConnectionProfile> UsedBy(string privatePath) => List()
        .Where(p => p.IdentityFile is not null && SshPaths.SamePath(paths.FromConfigPath(p.IdentityFile), privatePath)).ToList();

    public static string? ValidateHostToken(string value, string label) =>
        string.IsNullOrWhiteSpace(value) ? $"{label}を入れてください。" :
        !HostPattern().IsMatch(value) ? $"{label}は半角の英数字と . _ - だけにしてください。" : null;

    /// <summary>入力の問題や、手書きの設定との重なりを調べる。</summary>
    public string? Validate(ConnectionProfile profile, string? replaceAlias)
    {
        if (ValidateHostToken(profile.Alias, "接続名") is { } a) return a;
        if (ValidateHostToken(profile.EffectiveHostName, "接続先") is { } h) return h;
        if (ValidateHostToken(profile.User, "ユーザー名") is { } u) return u;
        if (profile.Port is < 1 or > 65535) return "ポートは 1 から 65535 までです。";
        if (string.IsNullOrEmpty(profile.IdentityFile)) return "使う鍵を選んでください。";
        if (profile.IdentityFile.IndexOfAny(['"', '\r', '\n']) >= 0) return "鍵のパスに config へ書けない文字があります。";

        var document = Read().Document;
        foreach (var name in (string[])[profile.Alias, .. profile.ExtraNames])
        {
            if (document.FindHandwritten(name) is { } line)
                return $"config の {line} 行目に、手書きの「{name}」の設定があります。手書きの設定は変えないので、別の接続名にするか、エディターで直してください。";
            if (document.Profiles.Any(p => p.IsManaged && !Same(p.Alias, replaceAlias) && (Same(p.Alias, name) || p.ExtraNames.Any(n => Same(n, name)))))
                return $"「{name}」の接続設定は既にあります。";
        }
        return null;
    }

    public async Task SaveAsync(ConnectionProfile profile, string? replaceAlias, CancellationToken cancel = default)
    {
        if (Validate(profile, replaceAlias) is { } problem) throw new SshManagerException(problem);
        var (document, original) = Read();
        await CommitAsync(document.Save(profile, replaceAlias), original, profile, cancel).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string alias, CancellationToken cancel = default)
    {
        var (document, original) = Read();
        await CommitAsync(document.Remove(alias), original, null, cancel).ConfigureAwait(false);
    }

    private (SshConfigDocument Document, byte[]? Original) Read()
    {
        if (!File.Exists(paths.ConfigFile)) return (SshConfigDocument.Parse([]), null);
        var bytes = File.ReadAllBytes(paths.ConfigFile);
        return (SshConfigDocument.Parse(bytes), bytes);
    }

    private async Task CommitAsync(SshConfigDocument next, byte[]? original, ConnectionProfile? expected, CancellationToken cancel)
    {
        paths.EnsureDirectory();
        var candidate = Path.Combine(paths.SshDirectory, ".sshkm-config-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(candidate, next.ToBytes(), cancel).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows()) FilePermissions.Restrict(candidate);
            if (expected is not null) await VerifyAsync(candidate, expected, cancel).ConfigureAwait(false);

            var now = File.Exists(paths.ConfigFile) ? await File.ReadAllBytesAsync(paths.ConfigFile, cancel).ConfigureAwait(false) : null;
            if ((now is null) != (original is null) || !now.AsSpan().SequenceEqual(original))
                throw new SshManagerException("保存の途中で config がほかのアプリに書き換えられました。何も変えていないので、もう一度やり直してください。");

            if (original is null)
            {
                File.Move(candidate, paths.ConfigFile, overwrite: false);
            }
            else
            {
                Backup();
                File.Replace(candidate, paths.ConfigFile, null);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SshManagerException("config を保存できませんでした。元の内容は残っています。", e.Message, e);
        }
        finally
        {
            File.Delete(candidate);
        }
    }

    /// <summary>置き換える前に、本物の ssh に読ませて（ssh -G。通信はしない）狙いどおり効くか確かめる。</summary>
    private async Task VerifyAsync(string candidate, ConnectionProfile expected, CancellationToken cancel)
    {
        foreach (var name in (string[])[expected.Alias, .. expected.ExtraNames])
        {
            var result = await ProcessRunner.RunAsync(tools.Ssh, ["-F", candidate, "-G", name], timeout: TimeSpan.FromSeconds(20), cancel: cancel).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new SshManagerException("ssh がこの config を読めないため、保存しませんでした。元からある行に原因がある場合もあります。",
                    result.AllOutput.Replace(candidate, "config", StringComparison.Ordinal));
            var values = result.StandardOutput.Split('\n').Select(l => l.TrimEnd('\r').Split(' ', 2)).Where(p => p.Length == 2)
                .ToLookup(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
            var problems = new List<string>();
            void Expect(string key, string want)
            {
                if (!Same(values[key].FirstOrDefault(), want)) problems.Add($"{key}: {values[key].FirstOrDefault()}（期待 {want}）");
            }
            Expect("hostname", expected.EffectiveHostName);
            Expect("port", expected.Port.ToString());
            Expect("user", expected.User);
            Expect("identitiesonly", "yes");
            var identity = values["identityfile"].FirstOrDefault()?.Trim('"');
            if (identity is null || !SshPaths.SamePath(paths.FromConfigPath(identity), paths.FromConfigPath(expected.IdentityFile!)))
                problems.Add($"identityfile: {identity}（期待 {expected.IdentityFile}）");
            if (problems.Count > 0)
                throw new SshManagerException($"config の先頭のほうにある別の設定が優先され、「{name}」が狙いどおりになりません。保存はしていません。", string.Join('\n', problems));
        }
    }

    private void Backup()
    {
        Directory.CreateDirectory(paths.BackupDirectory);
        // 続けて保存すると同じ時刻になることがあるので、空いている名前まで進める。控えは上書きしない。
        var time = DateTime.Now;
        string name;
        do name = Path.Combine(paths.BackupDirectory, $"config-{time:yyyyMMdd-HHmmss-fff}");
        while (File.Exists(name) && (time = time.AddMilliseconds(1)) > DateTime.MinValue);
        File.Copy(paths.ConfigFile, name, overwrite: false);
        foreach (var old in Directory.GetFiles(paths.BackupDirectory, "config-*").Where(f => BackupPattern().IsMatch(Path.GetFileName(f)))
                     .OrderDescending(StringComparer.Ordinal).Skip(KeepBackups))
            File.Delete(old);
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,200}\z")]
    private static partial Regex HostPattern();

    [GeneratedRegex(@"\Aconfig-\d{8}-\d{6}-\d{3}\z")]
    private static partial Regex BackupPattern();
}
