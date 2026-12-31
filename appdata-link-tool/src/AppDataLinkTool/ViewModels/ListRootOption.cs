using AppDataLinkTool.Core;

namespace AppDataLinkTool.ViewModels;

/// <summary>一覧の元（Local・LocalLow・Roaming、または選んだフォルダ）。</summary>
public sealed class ListRootOption : ObservableObject
{
    private readonly Action<ListRootOption> _onSelected;
    private bool _isSelected;

    public ListRootOption(AppDataCategory? category, string label, string path, Action<ListRootOption> onSelected)
    {
        Category = category;
        Label = label;
        Path = path;
        _onSelected = onSelected;
    }

    public AppDataCategory? Category { get; }
    public string Label { get; }
    public string Path { get; }
    public bool IsCustom => Category is null;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value) && value) _onSelected(this);
        }
    }

    /// <summary>コールバックを呼ばずに選択状態だけ変える。</summary>
    internal void SetSelectedSilently(bool value) => Set(ref _isSelected, value, nameof(IsSelected));
}
