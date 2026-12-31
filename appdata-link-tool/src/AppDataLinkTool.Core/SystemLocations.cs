namespace AppDataLinkTool.Core;

/// <summary>移してはいけない Windows の場所と、ユーザーフォルダの場所。</summary>
public sealed class SystemLocations
{
    public SystemLocations(string userProfile, string usersRoot, IEnumerable<string> systemFolders)
    {
        UserProfile = PathUtil.Normalize(userProfile);
        UsersRoot = PathUtil.Normalize(usersRoot);
        SystemFolders = systemFolders.Where(p => !string.IsNullOrWhiteSpace(p)).Select(PathUtil.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string UserProfile { get; }
    /// <summary>C:\Users</summary>
    public string UsersRoot { get; }
    /// <summary>Windows・Program Files・ProgramData など。その中は丸ごと対象外。</summary>
    public IReadOnlyList<string> SystemFolders { get; }

    public static SystemLocations ForCurrentSystem()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var usersRoot = Path.GetDirectoryName(PathUtil.Normalize(profile)) ?? profile;
        var list = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), // ProgramData
            Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
        };
        return new SystemLocations(profile, usersRoot, list);
    }
}
