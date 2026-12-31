using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using HibernateSwitch.Core;

namespace HibernateSwitch.Platform;

/// <summary>Windows 標準の powercfg.exe を、System32 の場所を指定して呼ぶ。</summary>
internal static class Powercfg
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(15);

    public static string ExePath => Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    /// <summary>今の権限のまま実行し、出力を受け取る。</summary>
    public static (int ExitCode, string Output) Run(string arguments, TimeSpan? timeout = null)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding((int)NativeMethods.GetOEMCP());
        using var process = Process.Start(new ProcessStartInfo(ExePath, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        }) ?? throw new InvalidOperationException("powercfg を起動できませんでした。");

        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout ?? ReadTimeout))
        {
            process.Kill();
            throw new TimeoutException("powercfg の応答がありません。");
        }

        return (process.ExitCode, (output.Result + error.Result).Trim());
    }
}

public sealed class PowercfgApplier : IHibernateApplier
{
    private static readonly TimeSpan ApplyTimeout = TimeSpan.FromMinutes(2);

    public ApplyResult Apply(bool enable)
    {
        var arguments = enable ? "/hibernate on" : "/hibernate off";
        try
        {
            return Environment.IsPrivilegedProcess ? RunDirect(arguments) : RunElevated(arguments);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == NativeMethods.ErrorCancelled)
        {
            return new(ApplyOutcome.ElevationDeclined);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException)
        {
            return new(ApplyOutcome.Failed, ex.Message);
        }
    }

    private static ApplyResult RunDirect(string arguments)
    {
        var (code, output) = Powercfg.Run(arguments, ApplyTimeout);
        return code == 0
            ? new(ApplyOutcome.Completed)
            : new(ApplyOutcome.Failed, output.Length > 0 ? output : $"powercfg の終了コード：{code}");
    }

    /// <summary>
    /// powercfg.exe だけを昇格する。このツール自身は昇格しないので、UAC には Microsoft の署名が出る。
    /// 昇格した相手の出力は受け取れないため、失敗の理由は終了コードと、あとで読む powercfg /a で示す。
    /// </summary>
    private static ApplyResult RunElevated(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Powercfg.ExePath, arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        });
        if (process is null)
        {
            return new(ApplyOutcome.Failed, "powercfg を起動できませんでした。");
        }

        if (!process.WaitForExit(ApplyTimeout))
        {
            return new(ApplyOutcome.Failed, "powercfg の応答がありません。しばらくしてから「再読み込み」で確認してください。");
        }

        return process.ExitCode == 0
            ? new(ApplyOutcome.Completed)
            : new(ApplyOutcome.Failed, $"powercfg の終了コード：{process.ExitCode}");
    }
}
