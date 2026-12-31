using UserTaskManager.Core;

namespace UserTaskManager.ViewModels;

/// <summary>一覧の 1 行。取得のたびに Update で値だけ書き換える。</summary>
public sealed class ProcessItemViewModel : ObservableObject
{
    private const double MB = 1024.0 * 1024.0;

    private double _cpuPercent;
    private double _privateMB;
    private double _workingSetMB;
    private ProcessAccess _access;
    private string? _path;
    private string _name;

    /// <summary>グラフに残す回数（更新 1 回で 1 点）。</summary>
    public const int HistoryLength = 60;

    public ProcessItemViewModel(ProcessInfo info, double cpuPercent, string ownerName)
    {
        Key = info.Key;
        Pid = info.Pid;
        SessionId = info.SessionId;
        IsCurrentUser = info.IsCurrentUser;
        OwnerName = ownerName;
        StartTime = info.CreationTime != 0 ? DateTime.FromFileTime(info.CreationTime) : null;
        _name = info.Name;
        Update(info, cpuPercent);
    }

    /// <summary>直近の CPU 使用率（%）。</summary>
    public SampleHistory CpuHistory { get; } = new(HistoryLength);

    /// <summary>直近のプライベートメモリ（MB）。</summary>
    public SampleHistory MemoryHistory { get; } = new(HistoryLength);

    public ProcessKey Key { get; }
    public int Pid { get; }
    public int SessionId { get; }
    public bool IsCurrentUser { get; }
    public string OwnerName { get; }
    public DateTime? StartTime { get; }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    public string? Path
    {
        get => _path;
        private set => SetProperty(ref _path, value);
    }

    public double CpuPercent
    {
        get => _cpuPercent;
        private set => SetProperty(ref _cpuPercent, value);
    }

    /// <summary>プライベート（コミット）メモリ。MB。取れなければ -1。</summary>
    public double PrivateMB
    {
        get => _privateMB;
        private set => SetProperty(ref _privateMB, value);
    }

    /// <summary>ワーキングセット。MB。取れなければ -1。</summary>
    public double WorkingSetMB
    {
        get => _workingSetMB;
        private set => SetProperty(ref _workingSetMB, value);
    }

    public ProcessAccess Access
    {
        get => _access;
        private set
        {
            if (SetProperty(ref _access, value))
            {
                OnPropertyChanged(nameof(CanTerminate));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusDetail));
            }
        }
    }

    public bool CanTerminate => Access == ProcessAccess.CanTerminate;

    /// <summary>「状態」列に出す短い文字。終了できるものは空欄。</summary>
    public string StatusText => Access switch
    {
        ProcessAccess.CanTerminate => "",
        ProcessAccess.Self => "このアプリ",
        ProcessAccess.OtherUser => "別のユーザー",
        ProcessAccess.Elevated => "管理者として実行中",
        ProcessAccess.Protected => "保護されたプロセス",
        _ => "権限がありません",
    };

    /// <summary>終了できない理由の説明（ツールチップ・メッセージ用）。</summary>
    public string StatusDetail => Access switch
    {
        ProcessAccess.CanTerminate => "このアプリから終了できます。",
        ProcessAccess.Self => "このアプリ自身です。終了するにはウィンドウを閉じてください。",
        ProcessAccess.OtherUser => "別のユーザーのプロセスなので終了できません。",
        ProcessAccess.Elevated => "「管理者として実行」されているため、管理者権限のないこのアプリからは終了できません。そのアプリ自身の画面から閉じてください。",
        ProcessAccess.Protected => "Windows に保護されたプロセス（ウイルス対策ソフトなど）なので終了できません。",
        _ => "終了する権限が得られませんでした。",
    };

    public void Update(ProcessInfo info, double cpuPercent)
    {
        Name = info.Name;
        Path = info.Path;
        CpuPercent = Math.Round(cpuPercent, 1);
        PrivateMB = info.PrivateBytes >= 0 ? Math.Round(info.PrivateBytes / MB, 1) : -1;
        WorkingSetMB = info.WorkingSet >= 0 ? Math.Round(info.WorkingSet / MB, 1) : -1;
        Access = info.Access;

        CpuHistory.Add(CpuPercent);
        MemoryHistory.Add(Math.Max(0, PrivateMB));
    }
}
