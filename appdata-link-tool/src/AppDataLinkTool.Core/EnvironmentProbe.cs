using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AppDataLinkTool.Core;

/// <summary>ディスクやプロセスの情報。テストで差し替えられるようにしてある。</summary>
public interface IEnvironmentProbe
{
    long GetAvailableFreeSpace(string path);
    /// <summary>パスが属するボリュームを表す文字列（比較用）。</summary>
    string GetVolumeKey(string path);
    DriveType GetDriveType(string path);
    /// <summary>実行ファイルが指定フォルダ配下にある、動作中のプロセス名。</summary>
    IReadOnlyList<string> FindProcessesRunningFrom(IEnumerable<string> folders);
}

public sealed class SystemEnvironmentProbe : IEnvironmentProbe
{
    public long GetAvailableFreeSpace(string path)
    {
        var root = ExistingAncestor(path);
        return new DriveInfo(GetVolumeKey(root)).AvailableFreeSpace;
    }

    public string GetVolumeKey(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
        {
            var sb = new StringBuilder(1024);
            if (GetVolumePathNameW(ExistingAncestor(full), sb, sb.Capacity))
                return sb.ToString();
        }
        return Path.GetPathRoot(full) ?? full;
    }

    public DriveType GetDriveType(string path)
    {
        try { return new DriveInfo(GetVolumeKey(path)).DriveType; }
        catch { return DriveType.Unknown; }
    }

    public IReadOnlyList<string> FindProcessesRunningFrom(IEnumerable<string> folders)
    {
        var list = folders.Where(f => !string.IsNullOrEmpty(f)).Select(PathUtil.Normalize).ToList();
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var exe = p.MainModule?.FileName;
                if (exe is null) continue;
                if (list.Any(f => PathUtil.IsSameOrUnder(exe, f)))
                    found.Add($"{p.ProcessName}（PID {p.Id}）");
            }
            catch
            {
                // 他ユーザーや昇格済みのプロセスは読めないので飛ばす
            }
            finally
            {
                p.Dispose();
            }
        }
        return found.ToList();
    }

    private static string ExistingAncestor(string path)
    {
        var p = Path.GetFullPath(path);
        while (!Directory.Exists(p))
        {
            var parent = Path.GetDirectoryName(p);
            if (parent is null) break;
            p = parent;
        }
        return p;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumePathNameW(string lpszFileName, StringBuilder lpszVolumePathName, int cchBufferLength);
}
