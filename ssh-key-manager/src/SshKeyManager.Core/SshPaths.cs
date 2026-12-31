namespace SshKeyManager.Core;

/// <summary>扱う .ssh フォルダー。既定は %USERPROFILE%\.ssh。試用時は別の場所にできる。</summary>
public sealed class SshPaths
{
    public SshPaths(string sshDirectory, bool isDefault)
    {
        SshDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sshDirectory));
        IsDefault = isDefault;
    }

    public static SshPaths Default()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new SshPaths(Path.Combine(home, ".ssh"), isDefault: true);
    }

    public string SshDirectory { get; }
    /// <summary>true なら ssh が普段読む本物の場所。</summary>
    public bool IsDefault { get; }
    public string ConfigFile => Path.Combine(SshDirectory, "config");
    public string KnownHostsFile => Path.Combine(SshDirectory, "known_hosts");
    public string BackupDirectory => Path.Combine(SshDirectory, "ssh-key-manager-backup");

    public void EnsureDirectory()
    {
        if (Directory.Exists(SshDirectory)) return;
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(SshDirectory);
        else
            Directory.CreateDirectory(SshDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>config の IdentityFile に書く形にする。本物の .ssh の中なら ~/.ssh/名前。</summary>
    public string ToConfigPath(string keyPath)
    {
        var full = Path.GetFullPath(keyPath);
        if (IsDefault && string.Equals(Path.GetDirectoryName(full), SshDirectory, PathComparison))
            return "~/.ssh/" + Path.GetFileName(full).Replace("%", "%%");
        return (OperatingSystem.IsWindows() ? full.Replace('\\', '/') : full).Replace("%", "%%");
    }

    /// <summary>config に書かれた IdentityFile を実際のパスにする。変数入りなど読めない形は null。</summary>
    public string? FromConfigPath(string identityFile)
    {
        var p = identityFile.Replace("%%", "\u0001");
        var home = IsDefault ? Path.GetDirectoryName(SshDirectory)! : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (p.StartsWith("%d/", StringComparison.Ordinal) || p.StartsWith("%d\\", StringComparison.Ordinal)) p = "~" + p[2..];
        if (p.Contains('%') || p.Contains("${", StringComparison.Ordinal)) return null;
        p = p.Replace('\u0001', '%');
        try
        {
            if (p.StartsWith("~/", StringComparison.Ordinal) || p.StartsWith("~\\", StringComparison.Ordinal))
                return Path.GetFullPath(Path.Combine(home, p[2..]));
            return Path.IsPathRooted(p) ? Path.GetFullPath(p) : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    internal static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), PathComparison);
}
