using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.VisualBasic.FileIO;
using SshKeyManager.Core;

namespace SshKeyManager.App;

/// <summary>Windows の機能（ごみ箱・クリップボード・ブラウザー・管理者への昇格）を呼ぶところ。</summary>
internal static class Shell
{
    public static void MoveToRecycleBin(string path)
    {
        try
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            throw new SshManagerException($"{Path.GetFileName(path)} をごみ箱へ移せませんでした。", e.Message, e);
        }
    }

    public static async Task CopyAsync(string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return;
            }
            catch (COMException e)
            {
                // ほかのアプリがクリップボードを使っている間は失敗する。少し待ってやり直す。
                if (attempt >= 5) throw new SshManagerException("クリップボードを使えませんでした。少し待ってから、もう一度試してください。", e.Message, e);
            }
            await Task.Delay(80);
        }
    }

    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception e)
        {
            throw new SshManagerException($"{target} を開けませんでした。", e.Message, e);
        }
    }

    public const string EnableAgentCommand = "Set-Service ssh-agent -StartupType Automatic; Start-Service ssh-agent";

    /// <summary>Microsoft の手順どおりに ssh-agent を有効にする。ここだけ管理者の許可（UAC）が要る。</summary>
    public static async Task EnableAgentAsync()
    {
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(powershell, $"-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; {EnableAgentCommand}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            }) ?? throw new SshManagerException("PowerShell を起動できませんでした。");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new SshManagerException("ssh-agent を有効にできませんでした。会社の設定で止められている場合は、管理者に相談してください。");
        }
        catch (Win32Exception e)
        {
            throw new SshManagerException("管理者の許可がなかったため、ssh-agent は変えていません。", e.Message, e);
        }
    }
}
