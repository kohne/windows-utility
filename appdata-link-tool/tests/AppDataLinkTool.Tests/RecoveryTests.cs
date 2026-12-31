using AppDataLinkTool.Core;
using Xunit;

namespace AppDataLinkTool.Tests;

/// <summary>アプリが途中で落ちた状態を作り、次の起動での後始末を確かめる。</summary>
public class RecoveryTests
{
    private static RecoveryService Recovery(Sandbox s) => new(s.Links, s.Journal, s.Mover);

    [Fact]
    public void リンク作成のコピー中に落ちたら元に戻す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var backup = src + ProtectedFolderPolicy.BackupSuffix;
        var dst = Path.Combine(s.D, "App");
        Directory.Move(src, backup);
        Directory.CreateDirectory(dst);
        File.WriteAllText(Path.Combine(dst, "partial.bin"), "途中まで");
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Link, Step = JournalStep.Copying, OriginalPath = src, BackupPath = backup, DestinationPath = dst });

        Assert.Contains("リンク作成", RecoveryService.Describe(s.Journal.Load()!));
        var r = Recovery(s).Recover();

        Assert.True(r.Success, r.Message);
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(dst));
        Assert.False(Directory.Exists(backup));
        Assert.Null(s.Journal.Load());
    }

    [Fact]
    public void リンク作成後に落ちていたらリンクを外して元に戻す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var backup = src + ProtectedFolderPolicy.BackupSuffix;
        var dst = Path.Combine(s.D, "App");
        FileTree.Copy(src, dst, 0, null, CancellationToken.None);
        Directory.Move(src, backup);
        s.Links.CreateJunction(src, dst);
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Link, Step = JournalStep.CheckingLink, OriginalPath = src, BackupPath = backup, DestinationPath = dst });

        Assert.True(Recovery(s).Recover().Success);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(dst));
    }

    [Fact]
    public void 名前の変更前に落ちていたら何も消さない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Link, Step = JournalStep.RenamingSource, OriginalPath = src, BackupPath = src + ProtectedFolderPolicy.BackupSuffix, DestinationPath = Path.Combine(s.D, "App") });
        Assert.True(Recovery(s).Recover().Success);
        Assert.Equal(before, Sandbox.Snapshot(src));
    }

    [Fact]
    public void 退避フォルダの削除中に落ちていたら削除を最後まで行う()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var backup = src + ProtectedFolderPolicy.BackupSuffix;
        var dst = Path.Combine(s.D, "App");
        FileTree.Copy(src, dst, 0, null, CancellationToken.None);
        Directory.Move(src, backup);
        s.Links.CreateJunction(src, dst);
        File.Delete(Path.Combine(backup, "settings.json")); // 一部だけ消えた状態
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Link, Step = JournalStep.DeletingBackup, OriginalPath = src, BackupPath = backup, DestinationPath = dst });

        Assert.True(Recovery(s).Recover().Success);
        Assert.False(Directory.Exists(backup));
        Assert.Equal(before, Sandbox.Snapshot(src)); // リンク経由で全部見える
    }

    [Fact]
    public void 退避フォルダの削除中でもリンクが記録と違えば消さない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var backup = src + ProtectedFolderPolicy.BackupSuffix;
        Directory.Move(src, backup);
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Link, Step = JournalStep.DeletingBackup, OriginalPath = src, BackupPath = backup, DestinationPath = Path.Combine(s.D, "App") });
        var r = Recovery(s).Recover();
        Assert.False(r.Success);
        Assert.True(Directory.Exists(backup));
        Assert.NotNull(s.Journal.Load());
    }

    [Fact]
    public void 解除の書き戻し中に落ちたら作業用フォルダを消してリンクはそのまま()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var dst = Path.Combine(s.D, "App");
        Assert.True(s.Mover.MoveAndLink(src, dst, new MoveOptions { FreeSpaceMargin = 0 }).Success);
        var restore = src + ProtectedFolderPolicy.RestoreSuffix;
        Directory.CreateDirectory(restore);
        File.WriteAllText(Path.Combine(restore, "partial"), "x");
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Unlink, Step = JournalStep.CopyingBack, OriginalPath = src, RestorePath = restore, DestinationPath = dst });

        Assert.True(Recovery(s).Recover().Success);
        Assert.False(Directory.Exists(restore));
        Assert.Equal(LinkKind.SymbolicLink, s.Links.GetLinkKind(src));
        Assert.True(Directory.Exists(dst));
    }

    [Fact]
    public void リンクを外した直後に落ちていたら照合して元の名前にし移動先を消す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "App");
        Assert.True(s.Mover.MoveAndLink(src, dst, new MoveOptions { FreeSpaceMargin = 0 }).Success);
        var restore = src + ProtectedFolderPolicy.RestoreSuffix;
        FileTree.Copy(dst, restore, 0, null, CancellationToken.None);
        s.Links.RemoveLink(src);
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Unlink, Step = JournalStep.RenamingRestored, OriginalPath = src, RestorePath = restore, DestinationPath = dst, LinkType = LinkType.Junction });

        Assert.True(Recovery(s).Recover().Success);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(dst));
        Assert.False(Directory.Exists(restore));
    }

    [Fact]
    public void リンクを外した直後で書き戻しが不完全ならリンクを張り直す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "App");
        Assert.True(s.Mover.MoveAndLink(src, dst, new MoveOptions { FreeSpaceMargin = 0 }).Success);
        var restore = src + ProtectedFolderPolicy.RestoreSuffix;
        FileTree.Copy(dst, restore, 0, null, CancellationToken.None);
        File.Delete(Path.Combine(restore, "settings.json"));
        s.Links.RemoveLink(src);
        s.Journal.Save(new JournalEntry { Operation = JournalOperation.Unlink, Step = JournalStep.RemovingLink, OriginalPath = src, RestorePath = restore, DestinationPath = dst, LinkType = LinkType.Junction });

        Assert.True(Recovery(s).Recover().Success);
        Assert.True(s.Links.GetLinkKind(src) is LinkKind.SymbolicLink or LinkKind.Junction);
        Assert.Equal(before, Sandbox.Snapshot(dst));
        Assert.False(Directory.Exists(restore));
    }
}
