using AppDataLinkTool.Core;

namespace AppDataLinkTool.ViewModels;

/// <summary>一覧の1行。</summary>
public sealed class FolderItemViewModel : ObservableObject
{
    private long? _sizeBytes;
    private string _sizeText = "計算中…";

    public FolderItemViewModel(FolderEntry entry) => Entry = entry;

    public FolderEntry Entry { get; }
    public string Name => Entry.Name;
    public string FullPath => Entry.FullPath;
    public string? LinkTarget => Entry.LinkTarget;
    public string Note => Entry.ProtectionReason ?? "";
    public DateTime LastWriteTime => Entry.LastWriteTime;
    public bool IsLink => Entry.IsLink;
    public bool IsBroken => Entry.IsLink && !Entry.LinkTargetExists;

    public string StateText => Entry.Kind switch
    {
        LinkKind.Junction when !Entry.LinkTargetExists => "ジャンクション（リンク切れ）",
        LinkKind.SymbolicLink when !Entry.LinkTargetExists => "シンボリックリンク（リンク切れ）",
        LinkKind.Junction => "ジャンクション",
        LinkKind.SymbolicLink => "シンボリックリンク",
        LinkKind.OtherReparsePoint => "特殊フォルダ",
        _ => Entry.IsProtected ? "対象外" : "通常",
    };

    /// <summary>状態の色分け用：Normal / Link / Broken / Protected。</summary>
    public string StateKey =>
        IsBroken ? "Broken" : Entry.IsLink ? "Link" : Entry.IsProtected || Entry.Kind == LinkKind.OtherReparsePoint ? "Protected" : "Normal";

    /// <summary>並べ替え用。未計算は -1。</summary>
    public long SizeSortKey => _sizeBytes ?? -1;

    public long? SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (Set(ref _sizeBytes, value))
                OnPropertyChanged(nameof(SizeSortKey));
        }
    }

    public string SizeText
    {
        get => _sizeText;
        set => Set(ref _sizeText, value);
    }
}
