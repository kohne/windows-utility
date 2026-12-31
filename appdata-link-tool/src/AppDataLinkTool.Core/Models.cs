namespace AppDataLinkTool.Core;

/// <summary>AppData 直下の3つの区分。</summary>
public enum AppDataCategory
{
    Local,
    LocalLow,
    Roaming,
}

/// <summary>フォルダの種類（リンクかどうか）。</summary>
public enum LinkKind
{
    /// <summary>通常のフォルダ（リンクではない）。</summary>
    None,
    /// <summary>ジャンクション（NTFS のマウントポイント）。</summary>
    Junction,
    /// <summary>ディレクトリのシンボリックリンク。</summary>
    SymbolicLink,
    /// <summary>OneDrive のクラウドファイルなど、その他の再解析ポイント。</summary>
    OtherReparsePoint,
    /// <summary>存在しない。</summary>
    Missing,
}

/// <summary>作成するリンクの種類。</summary>
public enum LinkType
{
    Junction,
    SymbolicLink,
}

/// <summary>一覧に出す1フォルダ分の情報。</summary>
public sealed record FolderEntry(
    string Name,
    string FullPath,
    AppDataCategory? Category,
    LinkKind Kind,
    string? LinkTarget,
    bool LinkTargetExists,
    string? ProtectionReason,
    DateTime LastWriteTime)
{
    public bool IsLink => Kind is LinkKind.Junction or LinkKind.SymbolicLink;
    public bool IsProtected => ProtectionReason is not null;
}

/// <summary>フォルダを走査した結果（サイズ・件数・問題のある項目）。</summary>
public sealed class FolderStats
{
    public long Bytes { get; internal set; }
    public long FileCount { get; internal set; }
    public long DirectoryCount { get; internal set; }
    /// <summary>中に含まれるリンク（再解析ポイント）。</summary>
    public List<string> ReparsePoints { get; } = new();
    /// <summary>読み取れなかったフォルダ。</summary>
    public List<string> Inaccessible { get; } = new();
}

/// <summary>進捗の通知。</summary>
public sealed record OperationProgress(string Step, string Message, double? Fraction);

/// <summary>処理結果。</summary>
public sealed class OperationResult
{
    public bool Success { get; init; }
    public bool Cancelled { get; init; }
    public string Message { get; init; } = "";
    public List<string> Warnings { get; } = new();
    public long Bytes { get; init; }

    public static OperationResult Ok(string message, long bytes = 0) => new() { Success = true, Message = message, Bytes = bytes };
    public static OperationResult Fail(string message) => new() { Success = false, Message = message };
    public static OperationResult Canceled(string message) => new() { Success = false, Cancelled = true, Message = message };
}

/// <summary>事前チェックで処理を始められないときの例外。何も変更していない。</summary>
public sealed class OperationRejectedException : Exception
{
    public OperationRejectedException(string message) : base(message) { }
}
