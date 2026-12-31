namespace AppDataLinkTool.Core;

public sealed class MoveOptions
{
    public LinkType LinkType { get; init; } = LinkType.Junction;
    /// <summary>コピー後に SHA-256 でも照合する（遅いが確実）。既定はサイズと件数の照合。</summary>
    public bool VerifyWithHash { get; init; }
    /// <summary>移動先が元と同じドライブなら断る。</summary>
    public bool RequireDifferentVolume { get; init; } = true;
    /// <summary>空き容量の余裕。</summary>
    public long FreeSpaceMargin { get; init; } = 200L * 1024 * 1024;
}

public sealed class UnlinkOptions
{
    /// <summary>書き戻したあとも移動先のデータを消さずに残す。</summary>
    public bool KeepTarget { get; init; }
    public bool VerifyWithHash { get; init; }
    /// <summary>リンク先が無いとき、リンクを外して空のフォルダを置く。</summary>
    public bool RemoveBrokenLink { get; init; }
    public long FreeSpaceMargin { get; init; } = 200L * 1024 * 1024;
}

public sealed record MovePlan(string Source, string Destination, string BackupPath, bool DestinationPreExisted, FolderStats Stats);

public sealed record UnlinkPlan(string LinkPath, LinkKind Kind, string Target, bool TargetMissing, string RestorePath, FolderStats? Stats);

/// <summary>
/// フォルダを別の場所へ移してリンクを張る／リンクを外して元に戻す。
/// どちらも「コピー → 照合 → 切り替え → 古い方を削除」の順で、切り替え前に失敗したら元に戻す。
/// </summary>
public sealed class FolderMover
{
    private readonly ILinkService _links;
    private readonly JournalStore _journal;
    private readonly IEnvironmentProbe _env;
    private readonly ProtectedFolderPolicy? _policy;
    private readonly AppDataPaths? _paths;

    public FolderMover(ILinkService links, JournalStore journal, IEnvironmentProbe env,
        ProtectedFolderPolicy? policy = null, AppDataPaths? paths = null)
    {
        _links = links;
        _journal = journal;
        _env = env;
        _policy = policy;
        _paths = paths;
    }

    /// <summary>テスト用：各段階の直前に呼ばれる（例外を投げて失敗を再現できる）。</summary>
    internal Action<JournalStep>? StepHook { get; set; }
    /// <summary>テスト用：ファイルを1つコピーする直前に呼ばれる。</summary>
    internal Action<string>? BeforeFileCopy { get; set; }

    // ===================== リンク作成 =====================

    /// <summary>何も変更せずに事前チェックだけ行う。問題があれば OperationRejectedException。</summary>
    public MovePlan PlanMove(string source, string destination, MoveOptions options, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destination) || !Path.IsPathFullyQualified(destination))
            throw new OperationRejectedException("移動先はドライブ名から始まる完全なパスで指定してください");
        var src = PathUtil.Normalize(source);
        var dst = PathUtil.Normalize(destination);

        var kind = _links.GetLinkKind(src);
        if (kind == LinkKind.Missing) throw new OperationRejectedException($"フォルダが見つかりません: {src}");
        if (kind is LinkKind.Junction or LinkKind.SymbolicLink) throw new OperationRejectedException("このフォルダは既にリンクになっています");
        if (kind == LinkKind.OtherReparsePoint) throw new OperationRejectedException("OneDrive などの特殊なフォルダは移せません");
        if (!Directory.Exists(src)) throw new OperationRejectedException($"フォルダではありません: {src}");

        var reason = _policy?.GetReason(src);
        if (reason is not null) throw new OperationRejectedException(reason);
        if (_env.GetDriveType(src) == DriveType.Network)
            throw new OperationRejectedException("ネットワークドライブ上のフォルダは移せません");
        if (_policy is not null && _policy.IsSystemPath(dst))
            throw new OperationRejectedException("移動先に Windows や Program Files の場所は使えません");

        if (PathUtil.IsSameOrUnder(dst, src) || PathUtil.IsSameOrUnder(src, dst))
            throw new OperationRejectedException("移動先が元のフォルダと重なっています");
        if (_paths is not null && _paths.All().Any(r => PathUtil.IsSameOrUnder(dst, r.Path)))
            throw new OperationRejectedException("移動先を AppData の中にはできません");

        bool preExisted = false;
        if (File.Exists(dst)) throw new OperationRejectedException($"移動先に同じ名前のファイルがあります: {dst}");
        if (Directory.Exists(dst))
        {
            if (_links.GetLinkKind(dst) != LinkKind.None) throw new OperationRejectedException("移動先がリンクになっています");
            if (Directory.EnumerateFileSystemEntries(dst).Any())
                throw new OperationRejectedException($"移動先のフォルダが空ではありません: {dst}");
            preExisted = true;
        }

        var parent = Path.GetDirectoryName(src)!;
        if (options.RequireDifferentVolume &&
            string.Equals(_env.GetVolumeKey(parent), _env.GetVolumeKey(dst), StringComparison.OrdinalIgnoreCase))
            throw new OperationRejectedException("移動先が元と同じドライブです。別のドライブを選んでください");

        if (options.LinkType == LinkType.Junction && _env.GetDriveType(dst) == DriveType.Network)
            throw new OperationRejectedException("ネットワークドライブへはジャンクションを作れません");

        var backup = src + ProtectedFolderPolicy.BackupSuffix;
        if (Path.Exists(backup)) throw new OperationRejectedException($"作業用の名前が使われています: {backup}");

        var stats = FileTree.Measure(src, ct);
        if (stats.ReparsePoints.Count > 0)
            throw new OperationRejectedException("フォルダの中にリンクがあるため移せません:\n" + string.Join("\n", stats.ReparsePoints.Take(5)));
        if (stats.Inaccessible.Count > 0)
            throw new OperationRejectedException("読み取れないフォルダがあるため移せません:\n" + string.Join("\n", stats.Inaccessible.Take(5)));

        var free = _env.GetAvailableFreeSpace(dst);
        if (free < stats.Bytes + options.FreeSpaceMargin)
            throw new OperationRejectedException(
                $"移動先の空きが足りません（必要 {PathUtil.FormatBytes(stats.Bytes + options.FreeSpaceMargin)}、空き {PathUtil.FormatBytes(free)}）");

        var procs = _env.FindProcessesRunningFrom(new[] { src });
        if (procs.Count > 0)
            throw new OperationRejectedException("このフォルダの中のプログラムが動いています。終了してから実行してください:\n" + string.Join("\n", procs));

        return new MovePlan(src, dst, backup, preExisted, stats);
    }

    public Task<OperationResult> MoveAndLinkAsync(string source, string destination, MoveOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() => MoveAndLink(source, destination, options, progress, ct));

    public OperationResult MoveAndLink(string source, string destination, MoveOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (_journal.Load() is not null)
            return OperationResult.Fail("前回の処理が途中で止まっています。先に後始末をしてください");

        MovePlan plan;
        try
        {
            Report(progress, "確認", "事前チェック中…", null);
            plan = PlanMove(source, destination, options, ct);
        }
        catch (OperationRejectedException ex) { return OperationResult.Fail(ex.Message); }
        catch (OperationCanceledException) { return OperationResult.Canceled("取り消しました（何も変更していません）"); }

        var entry = new JournalEntry
        {
            Operation = JournalOperation.Link,
            OriginalPath = plan.Source,
            BackupPath = plan.BackupPath,
            DestinationPath = plan.Destination,
            DestinationPreExisted = plan.DestinationPreExisted,
            LinkType = options.LinkType,
            VerifyWithHash = options.VerifyWithHash,
        };

        // 1. 元フォルダの名前を変えて退避（使用中ならここで失敗し、何も変わらない）
        try
        {
            Enter(entry, JournalStep.RenamingSource);
            Report(progress, "退避", "元のフォルダを退避しています…", 0);
            Directory.Move(plan.Source, plan.BackupPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            _journal.Clear();
            return OperationResult.Fail("元のフォルダの名前を変える権限がありません。管理者権限が要る場所か、中のファイルが使用中です。何も変更していません。\n" + ex.Message);
        }
        catch (IOException ex)
        {
            _journal.Clear();
            return OperationResult.Fail("元のフォルダの名前を変えられませんでした。中のファイルを使っているアプリを終了してから、もう一度実行してください。何も変更していません。\n" + ex.Message);
        }
        catch (Exception ex)
        {
            return RollbackAfterFailure(entry, ex, cancelled: false);
        }

        try
        {
            // 2. コピー
            Enter(entry, JournalStep.Copying);
            FileTree.Copy(plan.BackupPath, plan.Destination, plan.Stats.Bytes,
                (done, total, file) => Report(progress, "コピー", $"コピー中: {Path.GetFileName(file)}", total > 0 ? (double)done / total : null),
                ct, BeforeFileCopy);

            // 3. 照合
            Enter(entry, JournalStep.Verifying);
            Report(progress, "照合", options.VerifyWithHash ? "内容を照合しています（SHA-256）…" : "件数とサイズを照合しています…", 0);
            var diff = FileTree.Compare(plan.BackupPath, plan.Destination, options.VerifyWithHash,
                (done, total) => Report(progress, "照合", "照合中…", total > 0 ? (double)done / total : null), ct);
            if (diff is not null) throw new IOException("コピーの照合で違いが見つかりました: " + diff);
            ct.ThrowIfCancellationRequested();

            // 4. リンク作成
            Enter(entry, JournalStep.CreatingLink);
            Report(progress, "リンク", "リンクを作っています…", null);
            if (Path.Exists(plan.Source))
                throw new IOException("処理中に元の場所へ新しいフォルダが作られました。アプリが動いている可能性があります");
            if (options.LinkType == LinkType.Junction) _links.CreateJunction(plan.Source, plan.Destination);
            else _links.CreateSymbolicLink(plan.Source, plan.Destination);

            // 5. リンクの確認
            Enter(entry, JournalStep.CheckingLink);
            var kind = _links.GetLinkKind(plan.Source);
            var target = _links.GetLinkTarget(plan.Source);
            if (kind is not (LinkKind.Junction or LinkKind.SymbolicLink) || target is null || !PathUtil.PathEquals(target, plan.Destination))
                throw new IOException($"作ったリンクの確認に失敗しました（種類 {kind}、リンク先 {target}）");
            var viaLink = FileTree.Compare(plan.BackupPath, plan.Source, false, null, CancellationToken.None);
            if (viaLink is not null) throw new IOException("リンク経由で中身を確認できませんでした: " + viaLink);
        }
        catch (OperationCanceledException ex)
        {
            return RollbackAfterFailure(entry, ex, cancelled: true);
        }
        catch (Exception ex)
        {
            return RollbackAfterFailure(entry, ex, cancelled: false);
        }

        // 6. 退避した元フォルダを削除（ここからは取り消さない）
        var result = OperationResult.Ok(
            $"{Path.GetFileName(plan.Source)} を {plan.Destination} へ移し、{(options.LinkType == LinkType.Junction ? "ジャンクション" : "シンボリックリンク")}を作りました（{PathUtil.FormatBytes(plan.Stats.Bytes)}）",
            plan.Stats.Bytes);
        try
        {
            Enter(entry, JournalStep.DeletingBackup);
            Report(progress, "削除", "退避した元のフォルダを削除しています…", null);
            FileTree.ForceDelete(plan.BackupPath, _links);
        }
        catch (Exception ex)
        {
            result.Warnings.Add($"退避した元のフォルダを削除しきれませんでした。中身はコピー済みなので、手で削除してください: {plan.BackupPath}（{ex.Message}）");
        }
        _journal.Clear();
        Report(progress, "完了", "完了しました", 1);
        return result;
    }

    private OperationResult RollbackAfterFailure(JournalEntry entry, Exception cause, bool cancelled)
    {
        try
        {
            RollbackLink(entry);
            _journal.Clear();
            return cancelled
                ? OperationResult.Canceled("取り消して元に戻しました")
                : OperationResult.Fail("失敗したため元に戻しました: " + cause.Message);
        }
        catch (Exception rex)
        {
            return OperationResult.Fail(
                $"失敗しました: {cause.Message}\n元に戻す処理も失敗しました: {rex.Message}\n" +
                $"データは消していません。元のデータは {entry.BackupPath} にあります。アプリを再起動すると後始末を試せます");
        }
    }

    /// <summary>リンク作成を取り消す。退避フォルダが残っている前提。</summary>
    internal void RollbackLink(JournalEntry e)
    {
        var backup = e.BackupPath!;
        bool backupExists = _links.GetLinkKind(backup) == LinkKind.None && Directory.Exists(backup);
        var origKind = _links.GetLinkKind(e.OriginalPath);

        if (!backupExists)
        {
            if (origKind == LinkKind.None)
            {
                // 名前の変更が起きる前に止まっている。空の移動先だけ片付ける
                if (!e.DestinationPreExisted && Directory.Exists(e.DestinationPath) && !Directory.EnumerateFileSystemEntries(e.DestinationPath).Any())
                    Directory.Delete(e.DestinationPath);
                return;
            }
            throw new IOException($"退避したフォルダが見つかりません: {backup}");
        }

        if (origKind == LinkKind.None)
            throw new IOException($"元の場所に別のフォルダが作られているため戻せません: {e.OriginalPath}");
        if (origKind is LinkKind.Junction or LinkKind.SymbolicLink)
            _links.RemoveLink(e.OriginalPath);
        else if (origKind == LinkKind.OtherReparsePoint)
            throw new IOException($"元の場所に別の種類の項目があるため戻せません: {e.OriginalPath}");

        // 退避フォルダがあることを確認済みなので、移動先のコピーは消してよい
        if (Directory.Exists(e.DestinationPath) && _links.GetLinkKind(e.DestinationPath) == LinkKind.None)
        {
            if (e.DestinationPreExisted)
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(e.DestinationPath).ToList())
                {
                    if (Directory.Exists(child) && _links.GetLinkKind(child) == LinkKind.None) FileTree.ForceDelete(child, _links);
                    else { File.SetAttributes(child, FileAttributes.Normal); File.Delete(child); }
                }
            }
            else
            {
                FileTree.ForceDelete(e.DestinationPath, _links);
            }
        }

        Directory.Move(backup, e.OriginalPath);
    }

    // ===================== リンク解除 =====================

    public UnlinkPlan PlanUnlink(string linkPath, UnlinkOptions options, CancellationToken ct = default)
    {
        var link = PathUtil.Normalize(linkPath);
        var kind = _links.GetLinkKind(link);
        if (kind is not (LinkKind.Junction or LinkKind.SymbolicLink))
            throw new OperationRejectedException("このフォルダはリンクではありません");

        var target = _links.GetLinkTarget(link) ?? throw new OperationRejectedException("リンク先を読み取れませんでした");
        var restore = link + ProtectedFolderPolicy.RestoreSuffix;

        if (!Directory.Exists(target))
        {
            if (!options.RemoveBrokenLink)
                throw new OperationRejectedException($"リンク先が見つかりません: {target}\nドライブが外れていないか確認してください");
            return new UnlinkPlan(link, kind, target, true, restore, null);
        }

        if (Path.Exists(restore)) throw new OperationRejectedException($"作業用の名前が使われています: {restore}");

        var stats = FileTree.Measure(target, ct);
        if (stats.ReparsePoints.Count > 0)
            throw new OperationRejectedException("リンク先の中にリンクがあるため戻せません:\n" + string.Join("\n", stats.ReparsePoints.Take(5)));
        if (stats.Inaccessible.Count > 0)
            throw new OperationRejectedException("読み取れないフォルダがあるため戻せません:\n" + string.Join("\n", stats.Inaccessible.Take(5)));

        var parent = Path.GetDirectoryName(link)!;
        var free = _env.GetAvailableFreeSpace(parent);
        if (free < stats.Bytes + options.FreeSpaceMargin)
            throw new OperationRejectedException(
                $"元のドライブの空きが足りません（必要 {PathUtil.FormatBytes(stats.Bytes + options.FreeSpaceMargin)}、空き {PathUtil.FormatBytes(free)}）");

        var procs = _env.FindProcessesRunningFrom(new[] { link, target });
        if (procs.Count > 0)
            throw new OperationRejectedException("このフォルダの中のプログラムが動いています。終了してから実行してください:\n" + string.Join("\n", procs));

        return new UnlinkPlan(link, kind, target, false, restore, stats);
    }

    public Task<OperationResult> UnlinkAsync(string linkPath, UnlinkOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() => Unlink(linkPath, options, progress, ct));

    public OperationResult Unlink(string linkPath, UnlinkOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (_journal.Load() is not null)
            return OperationResult.Fail("前回の処理が途中で止まっています。先に後始末をしてください");

        UnlinkPlan plan;
        try
        {
            Report(progress, "確認", "事前チェック中…", null);
            plan = PlanUnlink(linkPath, options, ct);
        }
        catch (OperationRejectedException ex) { return OperationResult.Fail(ex.Message); }
        catch (OperationCanceledException) { return OperationResult.Canceled("取り消しました（何も変更していません）"); }

        if (plan.TargetMissing)
        {
            try
            {
                _links.RemoveLink(plan.LinkPath);
                Directory.CreateDirectory(plan.LinkPath);
                return OperationResult.Ok("リンク先が無かったため、リンクを外して空のフォルダを置きました");
            }
            catch (Exception ex) { return OperationResult.Fail("リンクを外せませんでした: " + ex.Message); }
        }

        var entry = new JournalEntry
        {
            Operation = JournalOperation.Unlink,
            OriginalPath = plan.LinkPath,
            RestorePath = plan.RestorePath,
            DestinationPath = plan.Target,
            LinkType = plan.Kind == LinkKind.Junction ? LinkType.Junction : LinkType.SymbolicLink,
            KeepTarget = options.KeepTarget,
            VerifyWithHash = options.VerifyWithHash,
        };
        var bytes = plan.Stats!.Bytes;

        // 1〜2. 元の場所の隣へ書き戻して照合（リンクはまだそのまま）
        try
        {
            Enter(entry, JournalStep.CopyingBack);
            FileTree.Copy(plan.Target, plan.RestorePath, bytes,
                (done, total, file) => Report(progress, "コピー", $"書き戻し中: {Path.GetFileName(file)}", total > 0 ? (double)done / total : null),
                ct, BeforeFileCopy);

            Enter(entry, JournalStep.VerifyingBack);
            Report(progress, "照合", "照合しています…", 0);
            var diff = FileTree.Compare(plan.Target, plan.RestorePath, options.VerifyWithHash,
                (done, total) => Report(progress, "照合", "照合中…", total > 0 ? (double)done / total : null), ct);
            if (diff is not null) throw new IOException("書き戻しの照合で違いが見つかりました: " + diff);
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            try
            {
                if (Directory.Exists(plan.RestorePath)) FileTree.ForceDelete(plan.RestorePath, _links);
                _journal.Clear();
            }
            catch (Exception rex)
            {
                return OperationResult.Fail($"失敗しました: {ex.Message}\n作業用フォルダを消せませんでした: {plan.RestorePath}（{rex.Message}）。リンクとデータはそのままです");
            }
            return ex is OperationCanceledException
                ? OperationResult.Canceled("取り消しました（リンクはそのままです）")
                : OperationResult.Fail("失敗しました。リンクはそのままです: " + ex.Message);
        }

        // 3〜4. リンクを外し、書き戻したフォルダを元の名前にする
        try
        {
            Enter(entry, JournalStep.RemovingLink);
            Report(progress, "切り替え", "リンクを外しています…", null);
            _links.RemoveLink(plan.LinkPath);

            Enter(entry, JournalStep.RenamingRestored);
            Directory.Move(plan.RestorePath, plan.LinkPath);
        }
        catch (Exception ex)
        {
            try
            {
                RollbackUnlinkSwitch(entry);
                _journal.Clear();
                return OperationResult.Fail("失敗したためリンクを元に戻しました: " + ex.Message);
            }
            catch (Exception rex)
            {
                return OperationResult.Fail(
                    $"失敗しました: {ex.Message}\n元に戻す処理も失敗しました: {rex.Message}\n" +
                    $"データは消していません。移動先 {plan.Target} と書き戻したフォルダ {plan.RestorePath} が残っています。アプリを再起動すると後始末を試せます");
            }
        }

        // 5. 移動先のデータを削除
        var result = OperationResult.Ok(
            $"{Path.GetFileName(plan.LinkPath)} のリンクを解除し、データを元の場所へ戻しました（{PathUtil.FormatBytes(bytes)}）", bytes);
        if (!options.KeepTarget)
        {
            try
            {
                Enter(entry, JournalStep.DeletingTarget);
                Report(progress, "削除", "移動先のデータを削除しています…", null);
                FileTree.ForceDelete(plan.Target, _links);
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"移動先のデータを削除しきれませんでした。手で削除してください: {plan.Target}（{ex.Message}）");
            }
        }
        else
        {
            result.Warnings.Add($"移動先のデータは残してあります: {plan.Target}");
        }
        _journal.Clear();
        Report(progress, "完了", "完了しました", 1);
        return result;
    }

    /// <summary>リンクを外した直後に失敗したとき、リンクを張り直して作業用フォルダを消す。</summary>
    internal void RollbackUnlinkSwitch(JournalEntry e)
    {
        var restore = e.RestorePath!;
        var kind = _links.GetLinkKind(e.OriginalPath);
        if (kind == LinkKind.Missing)
        {
            if (!Directory.Exists(e.DestinationPath)) throw new IOException($"リンク先が見つかりません: {e.DestinationPath}");
            if (e.LinkType == LinkType.Junction) _links.CreateJunction(e.OriginalPath, e.DestinationPath);
            else _links.CreateSymbolicLink(e.OriginalPath, e.DestinationPath);
        }
        else if (kind == LinkKind.None)
        {
            // 既に書き戻したフォルダが元の名前になっている＝切り替えは終わっている
            return;
        }
        if (Directory.Exists(restore) && _links.GetLinkKind(restore) == LinkKind.None)
            FileTree.ForceDelete(restore, _links);
    }

    // ===================== 共通 =====================

    private void Enter(JournalEntry entry, JournalStep step)
    {
        entry.Step = step;
        _journal.Save(entry);
        StepHook?.Invoke(step);
    }

    private static void Report(IProgress<OperationProgress>? p, string step, string message, double? fraction)
        => p?.Report(new OperationProgress(step, message, fraction));
}
