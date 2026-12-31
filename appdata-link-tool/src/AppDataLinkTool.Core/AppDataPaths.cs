using System.Runtime.InteropServices;

namespace AppDataLinkTool.Core;

/// <summary>Local・LocalLow・Roaming の実際の場所。</summary>
public sealed class AppDataPaths
{
    public AppDataPaths(string local, string localLow, string roaming)
    {
        Local = PathUtil.Normalize(local);
        LocalLow = PathUtil.Normalize(localLow);
        Roaming = PathUtil.Normalize(roaming);
    }

    public string Local { get; }
    public string LocalLow { get; }
    public string Roaming { get; }

    public string Get(AppDataCategory c) => c switch
    {
        AppDataCategory.Local => Local,
        AppDataCategory.LocalLow => LocalLow,
        AppDataCategory.Roaming => Roaming,
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    public IEnumerable<(AppDataCategory Category, string Path)> All()
    {
        yield return (AppDataCategory.Local, Local);
        yield return (AppDataCategory.LocalLow, LocalLow);
        yield return (AppDataCategory.Roaming, Roaming);
    }

    /// <summary>今のユーザーの AppData を調べる。</summary>
    public static AppDataPaths ForCurrentUser()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string? localLow = null;
        if (OperatingSystem.IsWindows())
        {
            var id = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16"); // FOLDERID_LocalAppDataLow
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0 && p != IntPtr.Zero)
            {
                localLow = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
            }
        }
        localLow ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
        return new AppDataPaths(local, localLow, roaming);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}
