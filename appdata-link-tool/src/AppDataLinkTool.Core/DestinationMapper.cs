namespace AppDataLinkTool.Core;

/// <summary>
/// 元のフォルダの場所から移動先を決める。
/// ・ユーザーフォルダ（C:\Users\&lt;名前&gt;）の中 → 基準フォルダ＋ユーザーフォルダからの相対パス
///   例 C:\Users\taro\AppData\Local\Google → D:\Users\taro\AppData\Local\Google
/// ・それ以外 → 基準フォルダのドライブの同じパス
///   例 C:\Games\SteamLibrary → D:\Games\SteamLibrary
/// 元の場所の構造をそのまま写すので、親が違う同名フォルダの移動先がぶつからない。
/// </summary>
public static class DestinationMapper
{
    public static string Map(string sourcePath, string destinationBase, string userProfile)
    {
        if (string.IsNullOrWhiteSpace(destinationBase))
            throw new ArgumentException("移動先の基準フォルダを指定してください", nameof(destinationBase));

        // Windows 形式（X:\...）のパスは文字列として扱う（どの OS でも同じ結果になるように）
        if (IsDrivePath(sourcePath) && IsDrivePath(destinationBase))
            return MapDrivePaths(sourcePath, destinationBase, userProfile);

        if (!Path.IsPathFullyQualified(destinationBase))
            throw new ArgumentException("移動先の基準フォルダは完全なパスで指定してください", nameof(destinationBase));
        var src = PathUtil.Normalize(sourcePath);
        var baseDir = PathUtil.Normalize(destinationBase);
        if (!string.IsNullOrEmpty(userProfile) && PathUtil.IsSameOrUnder(src, userProfile) && !PathUtil.PathEquals(src, userProfile))
            return Path.Combine(baseDir, Path.GetRelativePath(PathUtil.Normalize(userProfile), src));
        var srcRoot = Path.GetPathRoot(src) ?? "";
        var rest = src[srcRoot.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.Combine(Path.GetPathRoot(baseDir)!, rest);
    }

    private static bool IsDrivePath(string p) =>
        p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/');

    private static string Clean(string p)
    {
        var s = p.Replace('/', '\\');
        while (s.Contains(@"\\")) s = s.Replace(@"\\", @"\");
        if (s.Length > 3) s = s.TrimEnd('\\');
        return s;
    }

    private static string MapDrivePaths(string sourcePath, string destinationBase, string userProfile)
    {
        var src = Clean(sourcePath);
        var baseDir = Clean(destinationBase);
        if (IsDrivePath(userProfile))
        {
            var prof = Clean(userProfile);
            if (src.Length > prof.Length + 1 && src.StartsWith(prof + "\\", StringComparison.OrdinalIgnoreCase))
                return baseDir.TrimEnd('\\') + "\\" + src[(prof.Length + 1)..];
        }
        var rest = src[3..];
        return baseDir[..3] + rest;
    }

    /// <summary>既定の基準フォルダ：ドライブ X の X:\Users\&lt;ユーザー名&gt;。</summary>
    public static string DefaultBaseFor(string driveRoot, string userName) => Path.Combine(driveRoot, "Users", userName);

    /// <summary>1.0.0 の既定値（X:\AppDataLinks\&lt;ユーザー名&gt;）かどうか。</summary>
    public static bool IsLegacyDefault(string? value, string userName)
    {
        if (string.IsNullOrWhiteSpace(value) || !IsDrivePath(value)) return false;
        return string.Equals(Clean(value)[2..], @"\AppDataLinks\" + userName, StringComparison.OrdinalIgnoreCase);
    }
}
