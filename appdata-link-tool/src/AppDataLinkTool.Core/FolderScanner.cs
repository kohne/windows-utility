namespace AppDataLinkTool.Core;

/// <summary>区分フォルダの直下にあるフォルダを一覧にする。</summary>
public sealed class FolderScanner
{
    private readonly AppDataPaths _paths;
    private readonly ILinkService _links;
    private readonly ProtectedFolderPolicy _policy;

    public FolderScanner(AppDataPaths paths, ILinkService links, ProtectedFolderPolicy policy)
    {
        _paths = paths;
        _links = links;
        _policy = policy;
    }

    public IReadOnlyList<FolderEntry> Scan(AppDataCategory category) => Scan(_paths.Get(category), category);

    /// <summary>
    /// 一覧の元として選んだフォルダに問題があればその理由を返す（問題なければ null）。
    /// リンクの先・ネットワークドライブ・Windows の場所などは選べない。
    /// </summary>
    public string? CheckListRoot(string root, IEnvironmentProbe env)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return "フォルダを完全なパスで選んでください";
        var full = PathUtil.Normalize(root);
        if (!Directory.Exists(full)) return $"フォルダが見つかりません: {full}";
        if (env.GetDriveType(full) == DriveType.Network) return "ネットワークドライブ上のフォルダは対象外です";
        // 自分や途中のフォルダがリンクだと、中身は既に別のドライブにある
        for (var p = full; p is not null; p = Path.GetDirectoryName(p))
        {
            var k = _links.GetLinkKind(p);
            if (k is LinkKind.Junction or LinkKind.SymbolicLink or LinkKind.OtherReparsePoint)
                return $"リンク（または特殊フォルダ）の中は選べません: {p}";
        }
        return null;
    }

    public IReadOnlyList<FolderEntry> Scan(string root, AppDataCategory? category)
    {
        var result = new List<FolderEntry>();
        if (!Directory.Exists(root)) return result;

        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
        foreach (var info in new DirectoryInfo(root).EnumerateFileSystemInfos("*", options))
        {
            bool isReparse = (info.Attributes & FileAttributes.ReparsePoint) != 0;
            if (info is not DirectoryInfo && !isReparse) continue; // ファイルは出さない

            var kind = _links.GetLinkKind(info.FullName);
            if (info is not DirectoryInfo && kind is not (LinkKind.Junction or LinkKind.SymbolicLink)) continue;

            string? target = null;
            bool targetExists = false;
            if (kind is LinkKind.Junction or LinkKind.SymbolicLink)
            {
                target = _links.GetLinkTarget(info.FullName);
                targetExists = target is not null && Directory.Exists(target);
            }

            string? reason = kind switch
            {
                LinkKind.OtherReparsePoint => "OneDrive などの特殊なフォルダのため対象外です",
                LinkKind.Junction or LinkKind.SymbolicLink => null, // リンク済みは解除できるようにする
                _ => _policy.GetReason(info.FullName),
            };

            DateTime lastWrite;
            try { lastWrite = info.LastWriteTime; } catch { lastWrite = DateTime.MinValue; }

            result.Add(new FolderEntry(info.Name, PathUtil.Normalize(info.FullName), category, kind, target, targetExists, reason, lastWrite));
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }
}
