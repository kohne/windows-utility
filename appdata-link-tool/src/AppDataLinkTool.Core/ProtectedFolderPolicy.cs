namespace AppDataLinkTool.Core;

/// <summary>移してはいけないフォルダの判定。AppData の区分と、任意に選んだフォルダの両方に使う。</summary>
public sealed class ProtectedFolderPolicy
{
    public const string BackupSuffix = ".__applink_backup";
    public const string RestoreSuffix = ".__applink_restore";

    private static readonly Dictionary<AppDataCategory, Dictionary<string, string>> Blocked = new()
    {
        [AppDataCategory.Local] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft"] = "Windows や Microsoft 製品の設定が入っているため対象外です",
            ["Packages"] = "ストアアプリのデータで、リンクにすると動かなくなることがあるため対象外です",
            ["Temp"] = "一時フォルダは Windows の設定で場所を変えてください",
            ["ConnectedDevicesPlatform"] = "Windows の機能が使うため対象外です",
        },
        [AppDataCategory.LocalLow] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft"] = "Windows や Microsoft 製品の設定が入っているため対象外です",
        },
        [AppDataCategory.Roaming] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft"] = "スタートメニューや Windows の設定が入っているため対象外です",
        },
    };

    /// <summary>ドライブ直下にある Windows のフォルダ。</summary>
    private static readonly HashSet<string> DriveRootSystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Volume Information", "$Recycle.Bin", "$RECYCLE.BIN", "Recovery", "Boot", "Config.Msi", "PerfLogs",
        "Documents and Settings", "$WinREAgent", "$Windows.~BT", "$Windows.~WS", "$SysReset", "OneDriveTemp",
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Users",
    };

    /// <summary>ユーザーフォルダ直下の、Windows が場所を管理しているフォルダ。</summary>
    private static readonly HashSet<string> ProfileKnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos", "Favorites", "Contacts", "Links",
        "Saved Games", "Searches", "3D Objects", "OneDrive",
    };

    private readonly AppDataPaths _paths;
    private readonly string? _ownDataFolder;
    private readonly SystemLocations? _system;

    public ProtectedFolderPolicy(AppDataPaths paths, string? ownDataFolder, SystemLocations? system = null)
    {
        _paths = paths;
        _ownDataFolder = ownDataFolder is null ? null : PathUtil.Normalize(ownDataFolder);
        _system = system;
    }

    /// <summary>移動先の基準フォルダ。この中のフォルダ（移したデータの置き場所）は移させない。</summary>
    public string? DestinationBase { get; set; }

    /// <summary>Windows・Program Files・ProgramData とその中か。</summary>
    public bool IsSystemPath(string path)
    {
        if (_system is null) return false;
        var full = PathUtil.Normalize(path);
        return _system.SystemFolders.Any(s => PathUtil.IsSameOrUnder(full, s));
    }

    /// <summary>対象外ならその理由、移してよければ null。</summary>
    public string? GetReason(string path)
    {
        var full = PathUtil.Normalize(path);
        var name = Path.GetFileName(full);
        var parent = Path.GetDirectoryName(full);

        if (parent is null || string.IsNullOrEmpty(name)) return "ドライブそのものは移せません";

        foreach (var (_, root) in _paths.All())
        {
            if (PathUtil.PathEquals(full, root)) return "AppData の区分フォルダそのものは移せません";
            if (PathUtil.IsSameOrUnder(root, full)) return "AppData を含むフォルダは移せません";
        }
        if (_ownDataFolder is not null && (PathUtil.IsSameOrUnder(full, _ownDataFolder) || PathUtil.IsSameOrUnder(_ownDataFolder, full)))
            return "このアプリ自身の設定と作業記録が入っているため対象外です";

        if (name.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(RestoreSuffix, StringComparison.OrdinalIgnoreCase))
            return "このアプリの作業用フォルダです（前回の処理が途中で止まった可能性があります）";

        foreach (var (cat, root) in _paths.All())
        {
            if (PathUtil.PathEquals(parent, root) && Blocked[cat].TryGetValue(name, out var reason))
                return reason;
        }

        if (!string.IsNullOrWhiteSpace(DestinationBase) && Path.IsPathFullyQualified(DestinationBase) &&
            (PathUtil.IsSameOrUnder(full, DestinationBase) || PathUtil.IsSameOrUnder(DestinationBase, full)))
            return "移動先の基準フォルダ（移したデータの置き場所）なので対象外です";

        if (_system is not null)
        {
            if (IsSystemPath(full) || _system.SystemFolders.Any(s => PathUtil.IsSameOrUnder(s, full)))
                return "Windows や Program Files、ProgramData の場所は対象外です";
            if (PathUtil.IsSameOrUnder(_system.UsersRoot, full))
                return "ユーザーフォルダをまとめた場所なので対象外です";
            if (PathUtil.PathEquals(parent, _system.UsersRoot))
                return "ユーザーフォルダそのものは移せません";
            if (PathUtil.PathEquals(parent, _system.UserProfile) &&
                (ProfileKnownFolders.Contains(name) || name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
                return "デスクトップやドキュメントなどは、フォルダのプロパティの「場所」タブで移してください";
        }

        if (PathUtil.PathEquals(parent, Path.GetPathRoot(full) ?? "") && DriveRootSystemNames.Contains(name))
            return "Windows が使うフォルダなので対象外です";

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var attr = File.GetAttributes(full);
                if ((attr & FileAttributes.System) != 0 && (attr & FileAttributes.Hidden) != 0)
                    return "Windows の隠しシステムフォルダなので対象外です";
            }
            catch { }
        }
        return null;
    }
}
