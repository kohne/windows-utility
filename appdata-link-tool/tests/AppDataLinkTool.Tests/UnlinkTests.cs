using AppDataLinkTool.Core;
using Xunit;

namespace AppDataLinkTool.Tests;

public class UnlinkTests
{
    private static (Sandbox s, string src, string dst, SortedDictionary<string, string> before) Linked()
    {
        var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "Links", "App");
        var r = s.Mover.MoveAndLink(src, dst, new MoveOptions { FreeSpaceMargin = 0 });
        Assert.True(r.Success, r.Message);
        return (s, src, dst, before);
    }

    [Fact]
    public void 解除するとデータが元の場所に戻り移動先は消える()
    {
        var (s, src, dst, before) = Linked();
        using var _ = s;
        var r = s.Mover.Unlink(src, new UnlinkOptions { FreeSpaceMargin = 0 });
        Assert.True(r.Success, r.Message);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(dst));
        Assert.False(Directory.Exists(src + ProtectedFolderPolicy.RestoreSuffix));
        Assert.Null(s.Journal.Load());
    }

    [Fact]
    public void 移動先を残す設定なら移動先のデータは消さない()
    {
        var (s, src, dst, before) = Linked();
        using var _ = s;
        var r = s.Mover.Unlink(src, new UnlinkOptions { KeepTarget = true, FreeSpaceMargin = 0 });
        Assert.True(r.Success);
        Assert.Equal(before, Sandbox.Snapshot(dst));
        Assert.Equal(before, Sandbox.Snapshot(src));
    }

    [Theory]
    [InlineData(JournalStep.CopyingBack)]
    [InlineData(JournalStep.VerifyingBack)]
    [InlineData(JournalStep.RemovingLink)]
    [InlineData(JournalStep.RenamingRestored)]
    public void 途中で失敗するとリンクのまま元に戻る(JournalStep failAt)
    {
        var (s, src, dst, before) = Linked();
        using var _ = s;
        s.Mover.StepHook = step => { if (step == failAt) throw new InjectedFailure("テスト用の失敗"); };
        var r = s.Mover.Unlink(src, new UnlinkOptions { FreeSpaceMargin = 0 });
        Assert.False(r.Success);
        Assert.True(s.Links.GetLinkKind(src) is LinkKind.SymbolicLink or LinkKind.Junction);
        Assert.True(PathUtil.PathEquals(dst, s.Links.GetLinkTarget(src)!));
        Assert.Equal(before, Sandbox.Snapshot(dst));
        Assert.False(Directory.Exists(src + ProtectedFolderPolicy.RestoreSuffix));
        Assert.Null(s.Journal.Load());
    }

    [Fact]
    public void 移動先削除で失敗しても解除は完了扱いで警告を出す()
    {
        var (s, src, dst, before) = Linked();
        using var _ = s;
        s.Mover.StepHook = step => { if (step == JournalStep.DeletingTarget) throw new InjectedFailure("x"); };
        var r = s.Mover.Unlink(src, new UnlinkOptions { FreeSpaceMargin = 0 });
        Assert.True(r.Success);
        Assert.Single(r.Warnings);
        Assert.Equal(before, Sandbox.Snapshot(src));
    }

    [Fact]
    public void 元のドライブの空きが足りなければ断る()
    {
        var (s, src, _, _) = Linked();
        using var __ = s;
        s.Env.FreeSpace = 1;
        var r = s.Mover.Unlink(src, new UnlinkOptions { FreeSpaceMargin = 0 });
        Assert.False(r.Success);
        Assert.Contains("空きが足りません", r.Message);
    }

    [Fact]
    public void リンク先が無いときは既定では断り指定すれば空フォルダに置き換える()
    {
        var (s, src, dst, _) = Linked();
        using var _ = s;
        FileTree.ForceDelete(dst, s.Links);
        var r1 = s.Mover.Unlink(src, new UnlinkOptions());
        Assert.False(r1.Success);
        Assert.Contains("リンク先が見つかりません", r1.Message);

        var r2 = s.Mover.Unlink(src, new UnlinkOptions { RemoveBrokenLink = true });
        Assert.True(r2.Success);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Empty(Directory.EnumerateFileSystemEntries(src));
    }

    [Fact]
    public void 通常のフォルダは解除できない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var r = s.Mover.Unlink(src, new UnlinkOptions());
        Assert.False(r.Success);
        Assert.Contains("リンクではありません", r.Message);
    }

    [Fact]
    public void シンボリックリンクでも作成と解除ができる()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        Assert.True(s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), new MoveOptions { LinkType = LinkType.SymbolicLink, FreeSpaceMargin = 0 }).Success);
        Assert.Equal(LinkKind.SymbolicLink, s.Links.GetLinkKind(src));
        Assert.True(s.Mover.Unlink(src, new UnlinkOptions { VerifyWithHash = true, FreeSpaceMargin = 0 }).Success);
        Assert.Equal(before, Sandbox.Snapshot(src));
    }
}
