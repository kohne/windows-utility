using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SshKeyManager.Core;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public string AllOutput => (StandardOutput.Trim() + "\n" + StandardError.Trim()).Trim();
}

public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(string executable, IEnumerable<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null, TimeSpan? timeout = null, CancellationToken cancel = default)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        // 利用者の環境にある askpass 設定が割り込まないよう、いったん外す。
        info.Environment.Remove("SSH_ASKPASS");
        info.Environment.Remove("SSH_ASKPASS_REQUIRE");
        if (environment is not null)
            foreach (var (k, v) in environment) info.Environment[k] = v;

        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new SshManagerException($"{Path.GetFileName(executable)} を起動できませんでした。", e.Message, e);
        }
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            cancel.ThrowIfCancellationRequested();
            throw new SshManagerException($"{Path.GetFileName(executable)} が時間内に終わりませんでした。");
        }
        return new ProcessResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}

public enum SshToolSource { Windows, Path, GitForWindows }

/// <summary>使う OpenSSH 一式（ssh / ssh-keygen / ssh-add）。必ず同じフォルダーのものをそろえて使う。</summary>
public sealed partial record SshTools(string Directory, SshToolSource Source)
{
    private static readonly string Suffix = OperatingSystem.IsWindows() ? ".exe" : "";

    public string Ssh => Path.Combine(Directory, "ssh" + Suffix);
    public string Keygen => Path.Combine(Directory, "ssh-keygen" + Suffix);
    public string Add => Path.Combine(Directory, "ssh-add" + Suffix);

    public string DisplayName => Source switch
    {
        SshToolSource.Windows => "Windows 標準の OpenSSH",
        SshToolSource.GitForWindows => "Git for Windows に入っている OpenSSH",
        _ => "PATH にある OpenSSH",
    };

    public static SshTools? Locate()
    {
        foreach (var (dir, source) in Candidates())
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var tools = new SshTools(dir, source);
            if (File.Exists(tools.Ssh) && File.Exists(tools.Keygen) && File.Exists(tools.Add)) return tools;
        }
        return null;
    }

    private static IEnumerable<(string, SshToolSource)> Candidates()
    {
        if (OperatingSystem.IsWindows())
            yield return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH"), SshToolSource.Windows);
        foreach (var dir in PathDirectories())
            yield return (dir, SshToolSource.Path);
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                 })
            yield return (Path.Combine(root, "Git", "usr", "bin"), SshToolSource.GitForWindows);
    }

    internal static IEnumerable<string> PathDirectories() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(d => d.Trim('"'))
        .Where(Path.IsPathFullyQualified);

    /// <summary>「OpenSSH_for_Windows_9.5p1, …」の版。読めなければ null。</summary>
    public async Task<(string Text, Version? Version)> GetVersionAsync(CancellationToken cancel = default)
    {
        var result = await ProcessRunner.RunAsync(Ssh, ["-V"], timeout: TimeSpan.FromSeconds(10), cancel: cancel).ConfigureAwait(false);
        var text = result.AllOutput;
        return (text, ParseVersion(text));
    }

    internal static Version? ParseVersion(string text)
    {
        var m = VersionPattern().Match(text);
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;
    }

    [GeneratedRegex(@"OpenSSH(?:_for_Windows)?_(\d+)\.(\d+)")]
    private static partial Regex VersionPattern();
}
