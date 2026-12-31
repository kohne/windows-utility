using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using UserTaskManager.Core;
using UserTaskManager.Services;

namespace UserTaskManager.ViewModels;

public sealed record RefreshIntervalOption(string Label, TimeSpan? Interval);

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const string AppTitle = "マイ タスクマネージャー";

    private readonly ProcessQuery _query = new();
    private readonly CpuUsageTracker _cpu = new(Environment.ProcessorCount);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly IDialogService _dialogs;
    private readonly DispatcherTimer _timer;
    private readonly ListCollectionView _view;
    private readonly SystemUsage _systemUsage = new();
    private readonly SampleHistory _systemCpuHistory = new(ProcessItemViewModel.HistoryLength);
    private readonly SampleHistory _systemMemoryHistory = new(ProcessItemViewModel.HistoryLength);
    private SystemUsageSample? _lastSystemSample;

    private bool _refreshing;
    private ProcessItemViewModel? _selectedProcess;
    private string _searchText = "";
    private bool _showAllUsers;
    private RefreshIntervalOption _selectedInterval;
    private string _summary = "読み込み中…";
    private string _lastUpdated = "";
    private bool _isTopmost;
    private bool _showGraphs = true;
    private double[] _systemCpuPoints = Array.Empty<double>();
    private double[] _systemMemoryPoints = Array.Empty<double>();
    private double[]? _selectedCpuPoints;
    private double[]? _selectedMemoryPoints;
    private string _cpuLegend = "CPU";
    private string _memoryLegend = "メモリ";

    public MainViewModel(IDialogService dialogs)
    {
        _dialogs = dialogs;

        Processes = new ObservableCollection<ProcessItemViewModel>();
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(Processes);
        _view.Filter = Filter;
        _view.SortDescriptions.Add(new SortDescription(nameof(ProcessItemViewModel.Name), ListSortDirection.Ascending));
        // 値が変わったときにも並び順を保つ（CPU 順で並べているときなど）
        _view.IsLiveSorting = true;
        foreach (var p in new[]
                 {
                     nameof(ProcessItemViewModel.Name), nameof(ProcessItemViewModel.CpuPercent),
                     nameof(ProcessItemViewModel.PrivateMB), nameof(ProcessItemViewModel.WorkingSetMB),
                     nameof(ProcessItemViewModel.StatusText), nameof(ProcessItemViewModel.Path),
                 })
        {
            _view.LiveSortingProperties.Add(p);
        }

        RefreshIntervals = new[]
        {
            new RefreshIntervalOption("1 秒", TimeSpan.FromSeconds(1)),
            new RefreshIntervalOption("2 秒", TimeSpan.FromSeconds(2)),
            new RefreshIntervalOption("5 秒", TimeSpan.FromSeconds(5)),
            new RefreshIntervalOption("一時停止", null),
        };
        _selectedInterval = RefreshIntervals[1];

        RefreshCommand = new RelayCommand(async () => await RefreshAsync());
        TerminateCommand = new RelayCommand(async () => await TerminateSelectedAsync(),
            () => SelectedProcess?.CanTerminate == true);
        CloseWindowCommand = new RelayCommand(async () => await CloseSelectedWindowAsync(),
            () => SelectedProcess?.CanTerminate == true);
        OpenFileLocationCommand = new RelayCommand(OpenFileLocation,
            () => !string.IsNullOrEmpty(SelectedProcess?.Path));
        CopyPathCommand = new RelayCommand(CopyPath,
            () => !string.IsNullOrEmpty(SelectedProcess?.Path));

        using (var identity = WindowsIdentity.GetCurrent())
        {
            // このアプリ自体が「管理者として実行」されたかどうか（タイトルに表示するだけ）
            IsRunningAsAdmin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background);
        _timer.Tick += async (_, _) => await RefreshAsync();
        ApplyInterval();
    }

    public ObservableCollection<ProcessItemViewModel> Processes { get; }
    public ICollectionView ProcessesView => _view;
    public IReadOnlyList<RefreshIntervalOption> RefreshIntervals { get; }

    public bool IsRunningAsAdmin { get; }

    public string WindowTitle => IsRunningAsAdmin ? AppTitle + "（管理者として実行中）" : AppTitle;

    public ICommand RefreshCommand { get; }
    public ICommand TerminateCommand { get; }
    public ICommand CloseWindowCommand { get; }
    public ICommand OpenFileLocationCommand { get; }
    public ICommand CopyPathCommand { get; }

    public ProcessItemViewModel? SelectedProcess
    {
        get => _selectedProcess;
        set
        {
            if (SetProperty(ref _selectedProcess, value)) UpdateCharts();
        }
    }

    /// <summary>チェック中はウィンドウを最前面に表示する（Window.Topmost にバインド）。</summary>
    public bool IsTopmost
    {
        get => _isTopmost;
        set => SetProperty(ref _isTopmost, value);
    }

    public bool ShowGraphs
    {
        get => _showGraphs;
        set => SetProperty(ref _showGraphs, value);
    }

    public int HistoryLength => ProcessItemViewModel.HistoryLength;

    /// <summary>PC 全体の CPU 使用率（%）の直近の値。</summary>
    public double[] SystemCpuPoints
    {
        get => _systemCpuPoints;
        private set => SetProperty(ref _systemCpuPoints, value);
    }

    /// <summary>PC 全体のメモリ使用率（%）の直近の値。</summary>
    public double[] SystemMemoryPoints
    {
        get => _systemMemoryPoints;
        private set => SetProperty(ref _systemMemoryPoints, value);
    }

    /// <summary>選択中のプロセスの CPU 使用率（%）。選択なしなら null。</summary>
    public double[]? SelectedCpuPoints
    {
        get => _selectedCpuPoints;
        private set => SetProperty(ref _selectedCpuPoints, value);
    }

    /// <summary>選択中のプロセスのプライベートメモリ（MB）。選択なしなら null。</summary>
    public double[]? SelectedMemoryPoints
    {
        get => _selectedMemoryPoints;
        private set => SetProperty(ref _selectedMemoryPoints, value);
    }

    public string CpuLegend
    {
        get => _cpuLegend;
        private set => SetProperty(ref _cpuLegend, value);
    }

    public string MemoryLegend
    {
        get => _memoryLegend;
        private set => SetProperty(ref _memoryLegend, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value)) _view.Refresh();
        }
    }

    public bool ShowAllUsers
    {
        get => _showAllUsers;
        set
        {
            if (SetProperty(ref _showAllUsers, value))
            {
                _view.Refresh();
                UpdateSummary();
            }
        }
    }

    public RefreshIntervalOption SelectedInterval
    {
        get => _selectedInterval;
        set
        {
            if (SetProperty(ref _selectedInterval, value)) ApplyInterval();
        }
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public string LastUpdated
    {
        get => _lastUpdated;
        private set => SetProperty(ref _lastUpdated, value);
    }

    public async Task InitializeAsync()
    {
        await RefreshAsync();
        // 初回は CPU の差分がないので、すぐもう一度取って CPU 列を埋める
        await Task.Delay(500);
        await RefreshAsync();
    }

    private void ApplyInterval()
    {
        _timer.Stop();
        if (_selectedInterval.Interval is { } interval)
        {
            _timer.Interval = interval;
            _timer.Start();
        }
    }

    private bool Filter(object obj)
    {
        if (obj is not ProcessItemViewModel p) return false;
        if (!ShowAllUsers && !p.IsCurrentUser) return false;

        var text = SearchText.Trim();
        if (text.Length == 0) return true;
        return p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
               || (p.Path?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
               || p.Pid.ToString().Contains(text, StringComparison.Ordinal);
    }

    public async Task RefreshAsync()
    {
        if (_refreshing) return; // 前回の取得が終わっていなければ飛ばす
        _refreshing = true;
        try
        {
            // 取得は重いので UI スレッドの外で行う
            var (infos, cpu, owners, system) = await Task.Run(() =>
            {
                var list = _query.GetProcesses();
                var usage = _cpu.Update(list, _clock.Elapsed.Ticks);
                var sys = _systemUsage.Sample();
                var names = list.Select(p => p.OwnerSid).Distinct()
                    .ToDictionary(sid => sid ?? "", sid => _query.GetAccountName(sid));
                return (list, usage, names, sys);
            });

            _lastSystemSample = system;
            _systemCpuHistory.Add(system.CpuPercent);
            _systemMemoryHistory.Add(system.MemoryPercent);

            ListMerger.Merge(
                Processes,
                infos,
                item => item.Key,
                info => info.Key,
                info => new ProcessItemViewModel(info, cpu.GetValueOrDefault(info.Key), owners[info.OwnerSid ?? ""]),
                (item, info) => item.Update(info, cpu.GetValueOrDefault(info.Key)));

            if (SelectedProcess is not null && !Processes.Contains(SelectedProcess))
            {
                SelectedProcess = null;
            }

            LastUpdated = "更新 " + DateTime.Now.ToString("HH:mm:ss");
            UpdateSummary();
            UpdateCharts();
            CommandManager.InvalidateRequerySuggested();
        }
        catch (Exception ex)
        {
            Summary = "一覧を取得できませんでした: " + ex.Message;
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>グラフの点と凡例を作り直す（更新のたび・選択が変わったとき）。</summary>
    private void UpdateCharts()
    {
        SystemCpuPoints = _systemCpuHistory.ToArray();
        SystemMemoryPoints = _systemMemoryHistory.ToArray();

        var selected = SelectedProcess;
        SelectedCpuPoints = selected?.CpuHistory.ToArray();
        SelectedMemoryPoints = selected?.MemoryHistory.ToArray();

        var cpu = $"CPU　PC 全体 {_systemCpuHistory.Latest ?? 0:0.0}%";
        if (selected is not null) cpu += $"　／　{selected.Name} {selected.CpuPercent:0.0}%";
        CpuLegend = cpu;

        const double GB = 1024.0 * 1024 * 1024;
        var mem = "メモリ";
        if (_lastSystemSample is { TotalMemoryBytes: > 0 } s)
        {
            mem += $"　PC 全体 {s.UsedMemoryBytes / GB:0.0}/{s.TotalMemoryBytes / GB:0.0} GB（{s.MemoryPercent:0}%）";
        }
        if (selected is not null)
        {
            mem += selected.PrivateMB >= 0
                ? $"　／　{selected.Name} {selected.PrivateMB:N1} MB"
                : $"　／　{selected.Name} 取得できません";
        }
        MemoryLegend = mem;
    }

    private void UpdateSummary()
    {
        var mine = Processes.Where(p => p.IsCurrentUser).ToList();
        double cpu = mine.Sum(p => p.CpuPercent);
        double mem = mine.Where(p => p.PrivateMB > 0).Sum(p => p.PrivateMB);
        int blocked = mine.Count(p => p.Access is ProcessAccess.Elevated or ProcessAccess.Protected or ProcessAccess.Denied);

        var text = $"自分のプロセス {mine.Count} 件　CPU {cpu:0.0}%　メモリ {mem:N0} MB";
        if (blocked > 0) text += $"　（うち終了できないもの {blocked} 件）";
        if (ShowAllUsers) text += $"　／　全体 {Processes.Count} 件";
        Summary = text;
    }

    private async Task TerminateSelectedAsync()
    {
        var target = SelectedProcess;
        if (target is null) return;

        if (!target.CanTerminate)
        {
            _dialogs.ShowInfo(target.StatusDetail, AppTitle);
            return;
        }

        var message = $"「{target.Name}」（PID {target.Pid}）を強制終了しますか？\n\n保存していない内容は失われます。";
        if (string.Equals(target.Name, "explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            message += "\nエクスプローラーを終了すると、タスクバーやデスクトップが一時的に消えます。";
        }
        if (!_dialogs.Confirm(message, "強制終了の確認")) return;

        var result = await Task.Run(() => ProcessQuery.Terminate(target.Key));
        switch (result.Status)
        {
            case TerminateStatus.Terminated:
            case TerminateStatus.AlreadyExited:
                break;
            case TerminateStatus.PidReused:
                _dialogs.ShowInfo($"「{target.Name}」はすでに終了していました。同じ番号が別のプロセスに使われていたため、何もしていません。", AppTitle);
                break;
            case TerminateStatus.AccessDenied:
                _dialogs.ShowError($"「{target.Name}」を終了する権限がありません。\n管理者として実行されているか、保護されたプロセスの可能性があります。", AppTitle);
                break;
            default:
                _dialogs.ShowError($"「{target.Name}」を終了できませんでした（エラー {result.Win32Error}）。", AppTitle);
                break;
        }
        await RefreshAsync();
    }

    /// <summary>メインウィンドウに「閉じる」を送る（アプリが保存確認を出せる穏やかな終了）。</summary>
    private async Task CloseSelectedWindowAsync()
    {
        var target = SelectedProcess;
        if (target is null) return;

        bool sent;
        try
        {
            using var p = Process.GetProcessById(target.Pid);
            if (target.Key.CreationTime != 0 && p.StartTime.ToFileTime() != target.Key.CreationTime)
            {
                sent = false; // PID が使い回されている
            }
            else
            {
                sent = p.CloseMainWindow();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            sent = false;
        }

        if (!sent)
        {
            _dialogs.ShowInfo($"「{target.Name}」には閉じられるウィンドウがありません。終了するには「強制終了」を使ってください。", AppTitle);
        }
        await Task.Delay(500);
        await RefreshAsync();
    }

    private void OpenFileLocation()
    {
        var path = SelectedProcess?.Path;
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("エクスプローラーを開けませんでした: " + ex.Message, AppTitle);
        }
    }

    private void CopyPath()
    {
        var path = SelectedProcess?.Path;
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            Clipboard.SetText(path);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("クリップボードにコピーできませんでした: " + ex.Message, AppTitle);
        }
    }

    public void Dispose() => _timer.Stop();
}
