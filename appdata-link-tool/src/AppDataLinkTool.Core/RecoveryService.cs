namespace AppDataLinkTool.Core;

/// <summary>
/// アプリが処理の途中で終了した（停電・強制終了など）ときに、記録から状態を判断して後始末する。
/// 切り替え前なら元に戻し、切り替え後なら最後まで進める。どちらもデータを消すのは、
/// もう一方に同じデータが揃っていることを確かめてからにする。
/// </summary>
public sealed class RecoveryService
{
    private readonly ILinkService _links;
    private readonly JournalStore _journal;
    private readonly FolderMover _mover;

    public RecoveryService(ILinkService links, JournalStore journal, FolderMover mover)
    {
        _links = links;
        _journal = journal;
        _mover = mover;
    }

    public JournalEntry? Pending => _journal.Load();

    /// <summary>止まっている処理と、後始末で何をするかの説明。</summary>
    public static string Describe(JournalEntry e)
    {
        var op = e.Operation == JournalOperation.Link ? "リンク作成" : "リンク解除";
        var plan = e.Operation switch
        {
            JournalOperation.Link when e.Step == JournalStep.DeletingBackup =>
                "コピーとリンクは完了しています。残っている退避フォルダを削除して完了させます",
            JournalOperation.Link =>
                "リンクを作る前に止まっています。コピーを消して、元のフォルダを元の名前に戻します",
            JournalOperation.Unlink when e.Step is JournalStep.CopyingBack or JournalStep.VerifyingBack =>
                "書き戻しの途中で止まっています。書き戻し中のフォルダを消し、リンクはそのままにします",
            JournalOperation.Unlink when e.Step is JournalStep.RemovingLink or JournalStep.RenamingRestored =>
                "切り替えの途中で止まっています。書き戻したフォルダを照合してから元の名前にします（照合できなければリンクを張り直します）",
            _ => e.KeepTarget
                ? "解除は完了しています。記録だけ片付けます"
                : "解除は完了しています。残っている移動先のデータを削除して完了させます",
        };
        return $"前回の{op}が途中で止まっています（{e.StartedUtc.ToLocalTime():yyyy/MM/dd HH:mm} 開始、段階: {e.Step}）。\n" +
               $"対象: {e.OriginalPath}\n移動先: {e.DestinationPath}\n\n{plan}";
    }

    public OperationResult Recover()
    {
        var e = _journal.Load();
        if (e is null) return OperationResult.Ok("止まっている処理はありません");
        try
        {
            var msg = e.Operation == JournalOperation.Link ? RecoverLink(e) : RecoverUnlink(e);
            _journal.Clear();
            return OperationResult.Ok(msg);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail("後始末できませんでした。データは消していません: " + ex.Message);
        }
    }

    private string RecoverLink(JournalEntry e)
    {
        if (e.Step == JournalStep.DeletingBackup)
        {
            // リンクとコピーは確認済み。リンクが生きていることを確かめてから退避フォルダを消す
            var kind = _links.GetLinkKind(e.OriginalPath);
            var target = _links.GetLinkTarget(e.OriginalPath);
            if (kind is not (LinkKind.Junction or LinkKind.SymbolicLink) || target is null ||
                !PathUtil.PathEquals(target, e.DestinationPath) || !Directory.Exists(e.DestinationPath))
                throw new IOException("リンクの状態が記録と違うため、退避フォルダは消さずに残します: " + e.BackupPath);
            if (e.BackupPath is not null && Directory.Exists(e.BackupPath))
                FileTree.ForceDelete(e.BackupPath, _links);
            return "残っていた退避フォルダを削除し、リンク作成を完了しました";
        }
        _mover.RollbackLink(e);
        return "途中だったリンク作成を取り消し、元のフォルダに戻しました";
    }

    private string RecoverUnlink(JournalEntry e)
    {
        var restore = e.RestorePath!;
        switch (e.Step)
        {
            case JournalStep.CopyingBack:
            case JournalStep.VerifyingBack:
                if (Directory.Exists(restore) && _links.GetLinkKind(restore) == LinkKind.None)
                    FileTree.ForceDelete(restore, _links);
                return "途中だった書き戻しを片付けました。リンクはそのままです";

            case JournalStep.RemovingLink:
            case JournalStep.RenamingRestored:
            {
                var kind = _links.GetLinkKind(e.OriginalPath);
                if (kind is LinkKind.Junction or LinkKind.SymbolicLink)
                {
                    // まだリンクを外していない
                    if (Directory.Exists(restore)) FileTree.ForceDelete(restore, _links);
                    return "途中だった解除を取り消しました。リンクはそのままです";
                }
                if (kind == LinkKind.None)
                {
                    if (Directory.Exists(restore))
                        throw new IOException($"元の場所と作業用フォルダの両方にデータがあります。確認してください: {restore}");
                    if (e.Step != JournalStep.RenamingRestored)
                        throw new IOException("元の場所の状態が記録と違うため、移動先のデータは消さずに残します: " + e.DestinationPath);
                    return FinishTarget(e, "解除は済んでいました。");
                }
                // リンクが無く、書き戻したフォルダがある
                if (!Directory.Exists(restore)) throw new IOException("書き戻したフォルダが見つかりません: " + restore);
                bool verified = Directory.Exists(e.DestinationPath) &&
                    FileTree.Compare(e.DestinationPath, restore, e.VerifyWithHash, null, CancellationToken.None) is null;
                if (verified)
                {
                    Directory.Move(restore, e.OriginalPath);
                    return FinishTarget(e, "書き戻したフォルダを元の名前に戻しました。");
                }
                _mover.RollbackUnlinkSwitch(e);
                return "書き戻しを確かめられなかったため、リンクを張り直しました";
            }

            default: // DeletingTarget
                return FinishTarget(e, "解除は済んでいました。");
        }
    }

    private string FinishTarget(JournalEntry e, string prefix)
    {
        if (!e.KeepTarget && Directory.Exists(e.DestinationPath) && _links.GetLinkKind(e.DestinationPath) == LinkKind.None)
        {
            if (_links.GetLinkKind(e.OriginalPath) != LinkKind.None || !Directory.Exists(e.OriginalPath))
                throw new IOException("元の場所にデータが戻っていないため、移動先は消さずに残します: " + e.DestinationPath);
            FileTree.ForceDelete(e.DestinationPath, _links);
            return prefix + "移動先に残っていたデータを削除しました";
        }
        return prefix;
    }
}
