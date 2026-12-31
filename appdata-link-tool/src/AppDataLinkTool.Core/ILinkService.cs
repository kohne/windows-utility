namespace AppDataLinkTool.Core;

/// <summary>リンクの判定・作成・削除。Windows 版と、テスト用の汎用版がある。</summary>
public interface ILinkService
{
    /// <summary>パスの種類を返す。リンク先はたどらない。</summary>
    LinkKind GetLinkKind(string path);

    /// <summary>リンク先の絶対パス。リンクでなければ null。</summary>
    string? GetLinkTarget(string path);

    /// <summary>ジャンクションを作る。linkPath は存在してはいけない。</summary>
    void CreateJunction(string linkPath, string targetPath);

    /// <summary>ディレクトリのシンボリックリンクを作る。linkPath は存在してはいけない。</summary>
    void CreateSymbolicLink(string linkPath, string targetPath);

    /// <summary>リンクそのものだけを消す（リンク先の中身には触れない）。</summary>
    void RemoveLink(string linkPath);

    /// <summary>この環境でシンボリックリンクを作れるか（開発者モードか管理者権限が必要）。</summary>
    bool CanCreateSymbolicLinks(string probeDirectory);
}

public static class LinkServiceFactory
{
    public static ILinkService Create() =>
        OperatingSystem.IsWindows() ? new WindowsLinkService() : new PortableLinkService();
}
