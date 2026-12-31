namespace AppDataLinkTool.Core;

/// <summary>
/// .NET 標準 API だけで動く実装。Windows 以外（テスト環境）で使う。
/// ジャンクションは存在しないため、シンボリックリンクで代用する。
/// </summary>
public sealed class PortableLinkService : ILinkService
{
    public LinkKind GetLinkKind(string path)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is not null) return LinkKind.SymbolicLink;
        if (Directory.Exists(path)) return LinkKind.None;
        if (File.Exists(path)) return LinkKind.None;
        return LinkKind.Missing;
    }

    public string? GetLinkTarget(string path)
    {
        var target = new FileInfo(path).LinkTarget;
        if (target is null) return null;
        if (!Path.IsPathRooted(target))
            target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, target));
        return PathUtil.Normalize(target);
    }

    public void CreateJunction(string linkPath, string targetPath) => CreateSymbolicLink(linkPath, targetPath);

    public void CreateSymbolicLink(string linkPath, string targetPath)
    {
        if (Path.Exists(linkPath)) throw new IOException($"既に存在します: {linkPath}");
        Directory.CreateSymbolicLink(linkPath, Path.GetFullPath(targetPath));
    }

    public void RemoveLink(string linkPath)
    {
        var kind = GetLinkKind(linkPath);
        if (kind is not (LinkKind.SymbolicLink or LinkKind.Junction))
            throw new IOException($"リンクではないため削除しません: {linkPath}");
        File.Delete(linkPath);
    }

    public bool CanCreateSymbolicLinks(string probeDirectory) => true;
}
