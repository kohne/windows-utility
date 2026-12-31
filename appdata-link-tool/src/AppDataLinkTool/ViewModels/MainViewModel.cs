using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using AppDataLinkTool.Core;
using AppDataLinkTool.Services;

namespace AppDataLinkTool.ViewModels;

public sealed record LinkTypeOption(LinkType Type, string Label);

public sealed class MainViewModel : ObservableObject
{
    private readonly AppDataPaths _paths;
    private readonly ILinkService _links;
    private readonly JournalStore _journal;
    private readonly FolderMover _mover;
    private readonly RecoveryService _recovery;
    private readonly FolderScanner _scanner;
    private readonly IEnvironmentProbe _env;
    private readonly IDialogService _dialogs;
    private readonly AppSettings _settings;
    private readonly string _settingsPath;
    private readonly ProtectedFolderPolicy _policy;
    private readonly SystemLocations _system;

    private ListRootOption _selectedRoot;
    private FolderItemViewModel? _selectedFolder;
    private string _destinationBase;
    private LinkTypeOption _selectedLinkType;
    private bool _verifyWithHash;
    private bool _keepTargetOnUnlink;
    private bool _isBusy;
    private double _progressValue;
    private bool _progressIndeterminate;
    private string _statusText = "準備できました";
    private string _freeSpaceText = "";
    private bool? _symlinkAvailable;
    private bool _hasPendingJournal;
    private string _totalLinkedText = "";
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _sizeCts;

    public MainViewModel(IDialogService dialogs)
    {
        _dialogs = dialogs;
        _paths = AppDataPaths.ForCurrentUser();
        var ownData = Path.Combine(_paths.Local, "AppDataLinkTool");
        _settingsPath = Path.Combine(ownData, "settings.json");
        _settings = AppSettings.Load(_settingsPath);
        _links = LinkServiceFactory.Create();
        _journal = new JournalStore(Path.Combine(ownData, "journal.json"));
        _env = new SystemEnvironmentProbe();
        _system = SystemLocations.ForCurrentSystem();
        _policy = new ProtectedFolderPolicy(_paths, ownData, _system);
        _mover = new FolderMover(_links, _journal, _env, _policy, _paths);
        _recovery = new RecoveryService(_links, _journal, _mover);
        _scanner = new FolderScanner(_paths, _links, _policy);

        Roots = new ObservableCollection<ListRootOption>
        {
            new(AppDataCategory.Local, "Local", _paths.Local, OnRootSelected),
            new(AppDataCategory.LocalLow, "LocalLow", _paths.LocalLow, OnRootSelected),
            new(AppDataCategory.Roaming, "Roaming", _paths.Roaming, OnRootSelected),
        };
        LinkTypes = new[]
        {
            new LinkTypeOption(LinkType.Junction, "ジャンクション（おすすめ・管理者不要）"),
            new LinkTypeOption(LinkType.SymbolicLink, "シンボリックリンク（開発者モードか管理者が必要）"),
        };

        _selectedRoot = Roots.First(c => c.Category == _settings.LastCategory);
        if (_settings.LastRootIsCustom && !string.IsNullOrWhiteSpace(_settings.LastCustomRoot) &&
            _scanner.CheckListRoot(_settings.LastCustomRoot, _env) is null)
        {
            var custom = MakeCustomRoot(_settings.LastCustomRoot);
            Roots.Add(custom);
            _selectedRoot = custom;
        }
        _selectedRoot.SetSelectedSilently(true);
        _destinationBase = _settings.ResolveDestinationBase();
        _settings.DestinationBase = _destinationBase;
        _policy.DestinationBase = _destinationBase;
        _selectedLinkType = LinkTypes.First(t => t.Type == _settings.LinkType);
        _verifyWithHash = _settings.VerifyWithHash;
        _keepTargetOnUnlink = _settings.KeepTargetOnUnlink;

        RefreshCommand = new RelayCommand(Refresh, () => !IsBusy);
        PickRootCommand = new RelayCommand(PickRoot, () => !IsBusy);
        BrowseCommand = new RelayCommand(Browse, () => !IsBusy);
        CreateLinkCommand = new RelayCommand(() => _ = CreateLinkAsync(), CanCreateLink);
        UnlinkCommand = new RelayCommand(() => _ = UnlinkAsync(), CanUnlink);
        CancelCommand = new RelayCommand(() => _operationCts?.Cancel(), () => IsBusy && _operationCts is not null);
        OpenFolderCommand = new RelayCommand(() => OpenInExplorer(SelectedFolder?.FullPath), () => SelectedFolder is not null);
        OpenTargetCommand = new RelayCommand(() => OpenInExplorer(SelectedFolder?.LinkTarget), () => SelectedFolder is { IsLink: true, IsBroken: false });
        RecoverCommand = new RelayCommand(() => _ = RecoverAsync(), () => HasPendingJournal && !IsBusy);
    }

    public ObservableCollection<ListRootOption> Roots { get; }
    public IReadOnlyList<LinkTypeOption> LinkTypes { get; }
    public ObservableCollection<FolderItemViewModel> Folders { get; } = new();
    public ObservableCollection<string> Log { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand PickRootCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand CreateLinkCommand { get; }
    public ICommand UnlinkCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand OpenTargetCommand { get; }
    public ICommand RecoverCommand { get; }

    public ListRootOption SelectedRoot
    {
        get => _selectedRoot;
        private set
        {
            if (value is null || !Set(ref _selectedRoot, value)) return;
            foreach (var r in Roots) r.SetSelectedSilently(ReferenceEquals(r, value));
            if (value.Category is AppDataCategory c) { _settings.LastCategory = c; _settings.LastRootIsCustom = false; }
            else { _settings.LastCustomRoot = value.Path; _settings.LastRootIsCustom = true; }
            SaveSettings();
            OnPropertyChanged(nameof(DestinationPreview));
            Refresh();
        }
    }

    private void OnRootSelected(ListRootOption option) => SelectedRoot = option;

    private ListRootOption MakeCustomRoot(string path)
    {
        var full = PathUtil.Normalize(path);
        var name = Path.GetFileName(full);
        return new ListRootOption(null, "選んだフォルダ: " + (string.IsNullOrEmpty(name) ? full : name), full, OnRootSelected);
    }

    /// <summary>任意のフォルダを選んで、その直下を一覧にする。</summary>
    private void PickRoot()
    {
        var picked = _dialogs.PickFolder(SelectedRoot.Path, "一覧にするフォルダを選ぶ");
        if (picked is null) return;
        var full = PathUtil.Normalize(picked);

        // AppData の区分を選んだときは、その区分に切り替える（対象外の判定を区分用にするため）
        var category = Roots.FirstOrDefault(r => !r.IsCustom && PathUtil.PathEquals(r.Path, full));
        if (category is not null) { SelectedRoot = category; return; }

        var problem = _scanner.CheckListRoot(full, _env);
        if (problem is not null)
        {
            _dialogs.Error(problem, "このフォルダは選べません");
            return;
        }
        var old = Roots.FirstOrDefault(r => r.IsCustom);
        if (old is not null && PathUtil.PathEquals(old.Path, full)) { SelectedRoot = old; Refresh(); return; }
        var option = MakeCustomRoot(full);
        if (old is not null) Roots[Roots.IndexOf(old)] = option;
        else Roots.Add(option);
        SelectedRoot = option;
        AddLog($"一覧の元を {full} にしました");
    }

    public FolderItemViewModel? SelectedFolder
    {
        get => _selectedFolder;
        set
        {
            if (Set(ref _selectedFolder, value))
            {
                OnPropertyChanged(nameof(DestinationPreview));
                OnPropertyChanged(nameof(SelectionText));
            }
        }
    }

    public string DestinationBase
    {
        get => _destinationBase;
        set
        {
            if (!Set(ref _destinationBase, value)) return;
            _settings.DestinationBase = value;
            _settings.DestinationBaseCustomized = true;
            _policy.DestinationBase = value;
            SaveSettings();
            OnPropertyChanged(nameof(DestinationPreview));
            Refresh();
        }
    }

    public LinkTypeOption SelectedLinkType
    {
        get => _selectedLinkType;
        set
        {
            if (value is null || !Set(ref _selectedLinkType, value)) return;
            _settings.LinkType = value.Type;
            SaveSettings();
            OnPropertyChanged(nameof(SymlinkWarning));
        }
    }

    public bool VerifyWithHash
    {
        get => _verifyWithHash;
        set { if (Set(ref _verifyWithHash, value)) { _settings.VerifyWithHash = value; SaveSettings(); } }
    }

    public bool KeepTargetOnUnlink
    {
        get => _keepTargetOnUnlink;
        set { if (Set(ref _keepTargetOnUnlink, value)) { _settings.KeepTargetOnUnlink = value; SaveSettings(); } }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public bool ProgressIndeterminate { get => _progressIndeterminate; private set => Set(ref _progressIndeterminate, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string FreeSpaceText { get => _freeSpaceText; private set => Set(ref _freeSpaceText, value); }
    public string TotalLinkedText { get => _totalLinkedText; private set => Set(ref _totalLinkedText, value); }

    public bool HasPendingJournal
    {
        get => _hasPendingJournal;
        private set { if (Set(ref _hasPendingJournal, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    public string SymlinkWarning =>
        SelectedLinkType.Type == LinkType.SymbolicLink && _symlinkAvailable == false
            ? "この環境ではシンボリックリンクを作れません。設定の「開発者向け」で開発者モードをオンにするか、管理者として実行してください。"
            : "";

    public string SelectionText => SelectedFolder is null
        ? "フォルダを1つ選んでください"
        : SelectedFolder.IsLink
            ? $"{SelectedFolder.FullPath} → {SelectedFolder.LinkTarget}"
            : SelectedFolder.FullPath;

    public string DestinationPreview
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DestinationBase)) return "移動先の基準フォルダを指定してください";
            var source = SelectedFolder is { IsLink: false } f ? f.FullPath : Path.Combine(SelectedRoot.Path, "（フォルダ名）");
            var dest = MapDestination(source);
            return dest is null ? "移動先の基準フォルダはドライブ名から始まる完全なパスにしてください" : "移動先: " + dest;
        }
    }

    private string? MapDestination(string source)
    {
        try { return DestinationMapper.Map(source, DestinationBase, _system.UserProfile); }
        catch (ArgumentException) { return null; }
    }

    // ===== 起動時 =====

    public async Task InitializeAsync()
    {
        Refresh();
        UpdateFreeSpace();
        var probeDir = Path.GetTempPath();
        _symlinkAvailable = await Task.Run(() => _links.CanCreateSymbolicLinks(probeDir));
        OnPropertyChanged(nameof(SymlinkWarning));
        AddLog(_symlinkAvailable == true ? "シンボリックリンクも作れる環境です" : "シンボリックリンクは作れない環境です（ジャンクションは使えます）");

        var pending = _journal.Load();
        HasPendingJournal = pending is not null;
        if (pending is not null &&
            _dialogs.Confirm(RecoveryService.Describe(pending) + "\n\n今すぐ後始末をしますか？", "前回の処理が途中です", warning: true))
            await RecoverAsync();
    }

    // ===== 一覧 =====

    private void Refresh()
    {
        _sizeCts?.Cancel();
        var selectedName = SelectedFolder?.Name;
        Folders.Clear();
        IReadOnlyList<FolderEntry> entries;
        try
        {
            var problem = SelectedRoot.IsCustom ? _scanner.CheckListRoot(SelectedRoot.Path, _env) : null;
            if (problem is not null)
            {
                StatusText = problem;
                AddLog("一覧を読めませんでした: " + problem);
                return;
            }
            entries = _scanner.Scan(SelectedRoot.Path, SelectedRoot.Category);
        }
        catch (Exception ex)
        {
            AddLog("一覧を読めませんでした: " + ex.Message);
            return;
        }
        foreach (var e in entries) Folders.Add(new FolderItemViewModel(e));
        SelectedFolder = Folders.FirstOrDefault(f => f.Name == selectedName);
        StatusText = $"{SelectedRoot.Path}: {Folders.Count} 個のフォルダ";
        _ = CalculateSizesAsync(Folders.ToList());
        UpdateFreeSpace();
    }

    private async Task CalculateSizesAsync(List<FolderItemViewModel> items)
    {
        var cts = new CancellationTokenSource();
        _sizeCts = cts;
        long linked = 0;
        foreach (var item in items)
        {
            if (cts.IsCancellationRequested) return;
            var path = item.IsLink ? item.LinkTarget : item.FullPath;
            if (item.IsBroken || path is null) { item.SizeText = "-"; continue; }
            try
            {
                var stats = await Task.Run(() => FileTree.Measure(path, cts.Token), cts.Token);
                if (cts.IsCancellationRequested) return;
                item.SizeBytes = stats.Bytes;
                item.SizeText = PathUtil.FormatBytes(stats.Bytes) + (stats.Inaccessible.Count > 0 ? " 以上" : "");
                if (item.IsLink) linked += stats.Bytes;
            }
            catch (OperationCanceledException) { return; }
            catch { item.SizeText = "読めません"; }
        }
        TotalLinkedText = linked > 0 ? $"この一覧でリンク済み: {PathUtil.FormatBytes(linked)}" : "";
    }

    private void UpdateFreeSpace()
    {
        try
        {
            var parts = new List<string>();
            var c = _env.GetVolumeKey(_paths.Local);
            parts.Add($"{c.TrimEnd('\\')} の空き {PathUtil.FormatBytes(_env.GetAvailableFreeSpace(_paths.Local))}");
            if (!string.IsNullOrWhiteSpace(DestinationBase) && Path.IsPathFullyQualified(DestinationBase))
            {
                var d = _env.GetVolumeKey(DestinationBase);
                if (!string.Equals(c, d, StringComparison.OrdinalIgnoreCase) && Directory.Exists(d))
                    parts.Add($"{d.TrimEnd('\\')} の空き {PathUtil.FormatBytes(_env.GetAvailableFreeSpace(DestinationBase))}");
            }
            FreeSpaceText = string.Join("　／　", parts);
        }
        catch
        {
            FreeSpaceText = "";
        }
    }

    // ===== リンク作成 =====

    private bool CanCreateLink() =>
        !IsBusy && !HasPendingJournal && SelectedFolder is { IsLink: false } f && !f.Entry.IsProtected &&
        f.Entry.Kind == LinkKind.None && !string.IsNullOrWhiteSpace(DestinationBase) &&
        !(SelectedLinkType.Type == LinkType.SymbolicLink && _symlinkAvailable == false);

    private async Task CreateLinkAsync()
    {
        var folder = SelectedFolder;
        if (folder is null) return;
        var destination = MapDestination(folder.FullPath);
        if (destination is null)
        {
            _dialogs.Error("移動先の基準フォルダは、ドライブ名から始まる完全なパスで指定してください。", "リンクを作れません");
            return;
        }
        var options = new MoveOptions { LinkType = SelectedLinkType.Type, VerifyWithHash = VerifyWithHash };

        MovePlan plan;
        IsBusy = true;
        ProgressIndeterminate = true;
        StatusText = "事前チェック中…";
        try
        {
            plan = await Task.Run(() => _mover.PlanMove(folder.FullPath, destination, options));
        }
        catch (OperationRejectedException ex)
        {
            Finish();
            _dialogs.Error(ex.Message, "リンクを作れません");
            AddLog($"[中止] {folder.Name}: {ex.Message}");
            return;
        }
        catch (Exception ex)
        {
            Finish();
            _dialogs.Error(ex.Message, "事前チェックでエラー");
            return;
        }
        Finish();

        var typeLabel = options.LinkType == LinkType.Junction ? "ジャンクション" : "シンボリックリンク";
        var removable = _env.GetDriveType(destination) == DriveType.Removable
            ? "\n\n注意: 移動先は取り外しできるドライブです。外している間、このアプリのデータは見えなくなります。"
            : "";
        var message =
            $"次の内容でフォルダを移し、{typeLabel}を作ります。\n\n" +
            $"元の場所: {plan.Source}\n移動先: {plan.Destination}\n" +
            $"サイズ: {PathUtil.FormatBytes(plan.Stats.Bytes)}（{plan.Stats.FileCount:N0} ファイル）\n" +
            $"照合: {(options.VerifyWithHash ? "SHA-256 で内容まで" : "件数とサイズ")}\n\n" +
            "このフォルダを使うアプリは終了しておいてください。\n" +
            "途中で失敗したり取り消したりした場合は、自動で元に戻します。" + removable + "\n\n実行しますか？";
        if (!_dialogs.Confirm(message, "リンクの作成", warning: removable.Length > 0)) return;

        AddLog($"[開始] {folder.Name} を {plan.Destination} へ移動");
        var result = await RunAsync(ct => _mover.MoveAndLinkAsync(folder.FullPath, destination, options, MakeProgress(), ct));
        Report(result, "リンクの作成");
    }

    // ===== リンク解除 =====

    private bool CanUnlink() => !IsBusy && !HasPendingJournal && SelectedFolder is { IsLink: true };

    private async Task UnlinkAsync()
    {
        var folder = SelectedFolder;
        if (folder is null) return;

        var options = new UnlinkOptions { KeepTarget = KeepTargetOnUnlink, VerifyWithHash = VerifyWithHash };
        if (folder.IsBroken)
        {
            if (!_dialogs.Confirm(
                    $"リンク先が見つかりません。\n{folder.LinkTarget}\n\n移動先のドライブが外れていないか確認してください。\n" +
                    "リンクを外して、元の場所に空のフォルダを置きますか？（アプリの設定などは初期状態に戻ります）",
                    "リンク切れ", warning: true))
                return;
            options = new UnlinkOptions { RemoveBrokenLink = true };
        }

        UnlinkPlan plan;
        IsBusy = true;
        ProgressIndeterminate = true;
        StatusText = "事前チェック中…";
        try
        {
            plan = await Task.Run(() => _mover.PlanUnlink(folder.FullPath, options));
        }
        catch (OperationRejectedException ex)
        {
            Finish();
            _dialogs.Error(ex.Message, "リンクを解除できません");
            AddLog($"[中止] {folder.Name}: {ex.Message}");
            return;
        }
        catch (Exception ex)
        {
            Finish();
            _dialogs.Error(ex.Message, "事前チェックでエラー");
            return;
        }
        Finish();

        if (!plan.TargetMissing)
        {
            var message =
                $"リンクを解除し、データを元の場所へ戻します。\n\n" +
                $"元の場所: {plan.LinkPath}\n移動先（今のデータ）: {plan.Target}\n" +
                $"サイズ: {PathUtil.FormatBytes(plan.Stats!.Bytes)}（{plan.Stats.FileCount:N0} ファイル）\n" +
                $"戻したあと移動先のデータ: {(options.KeepTarget ? "残す" : "削除する")}\n\n" +
                "このフォルダを使うアプリは終了しておいてください。\n途中で失敗した場合は、リンクのまま元に戻します。\n\n実行しますか？";
            if (!_dialogs.Confirm(message, "リンクの解除")) return;
        }

        AddLog($"[開始] {folder.Name} のリンクを解除");
        var result = await RunAsync(ct => _mover.UnlinkAsync(folder.FullPath, options, MakeProgress(), ct));
        Report(result, "リンクの解除");
    }

    // ===== 後始末 =====

    private async Task RecoverAsync()
    {
        var result = await RunAsync(_ => Task.Run(() => _recovery.Recover()), cancellable: false);
        HasPendingJournal = _journal.Load() is not null;
        Report(result, "後始末");
    }

    // ===== 共通 =====

    private async Task<OperationResult> RunAsync(Func<CancellationToken, Task<OperationResult>> work, bool cancellable = true)
    {
        _operationCts = cancellable ? new CancellationTokenSource() : null;
        IsBusy = true;
        ProgressIndeterminate = true;
        ProgressValue = 0;
        try
        {
            return await work(_operationCts?.Token ?? CancellationToken.None);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(ex.Message);
        }
        finally
        {
            _operationCts = null;
            Finish();
            HasPendingJournal = _journal.Load() is not null;
            Refresh();
        }
    }

    private void Finish()
    {
        IsBusy = false;
        ProgressIndeterminate = false;
    }

    private IProgress<OperationProgress> MakeProgress() => new Progress<OperationProgress>(p =>
    {
        StatusText = p.Message;
        if (p.Fraction is double f)
        {
            ProgressIndeterminate = false;
            ProgressValue = f * 100;
        }
        else
        {
            ProgressIndeterminate = true;
        }
    });

    private void Report(OperationResult result, string title)
    {
        var text = result.Message + (result.Warnings.Count > 0 ? "\n\n" + string.Join("\n", result.Warnings) : "");
        AddLog((result.Success ? "[完了] " : result.Cancelled ? "[取消] " : "[失敗] ") + text.Replace("\n", " "));
        StatusText = result.Success ? "完了しました" : result.Cancelled ? "取り消しました" : "失敗しました";
        ProgressValue = result.Success ? 100 : 0;
        if (result.Success) _dialogs.Info(text, title);
        else if (result.Cancelled) _dialogs.Info(text, title);
        else _dialogs.Error(text, title);
    }

    private void Browse()
    {
        var picked = _dialogs.PickFolder(DestinationBase, "移動先の基準フォルダを選ぶ");
        if (picked is not null) DestinationBase = picked;
    }

    private void OpenInExplorer(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AddLog("エクスプローラーを開けませんでした: " + ex.Message); }
    }

    private void AddLog(string line)
    {
        void Add() => Log.Insert(0, $"{DateTime.Now:HH:mm:ss}  {line}");
        if (Application.Current?.Dispatcher.CheckAccess() == false) Application.Current.Dispatcher.Invoke(Add);
        else Add();
    }

    private void SaveSettings() => _settings.Save(_settingsPath);
}
