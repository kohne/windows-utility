using AppDataLinkTool.Core;
using Xunit;

namespace AppDataLinkTool.Tests;

public class MoveAndLinkTests
{
    private static MoveOptions Opt(bool hash = false) => new() { LinkType = LinkType.Junction, VerifyWithHash = hash, FreeSpaceMargin = 0 };

    [Fact]
    public void 移動してリンクを張ると中身はリンク経由で同じに見える()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("BigApp");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "AppDataLinks", "me", "Local", "BigApp");

        var r = s.Mover.MoveAndLink(src, dst, Opt());

        Assert.True(r.Success, r.Message);
        Assert.Equal(LinkKind.SymbolicLink, s.Links.GetLinkKind(src)); // 汎用版ではジャンクションをシンボリックリンクで代用
        Assert.True(PathUtil.PathEquals(dst, s.Links.GetLinkTarget(src)!));
        Assert.Equal(before, Sandbox.Snapshot(dst));
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(src + ProtectedFolderPolicy.BackupSuffix));
        Assert.Null(s.Journal.Load());
        Assert.True(r.Bytes > 0);
        Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(dst, "settings.json")));
    }

    [Fact]
    public void 空の移動先フォルダが既にあっても移せる()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var dst = Path.Combine(s.D, "App");
        Directory.CreateDirectory(dst);
        Assert.True(s.Mover.MoveAndLink(src, dst, Opt()).Success);
        Assert.True(File.Exists(Path.Combine(dst, "settings.json")));
    }

    [Fact]
    public void 移動先が空でなければ何もしない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "App");
        Directory.CreateDirectory(dst);
        File.WriteAllText(Path.Combine(dst, "x.txt"), "x");

        var r = s.Mover.MoveAndLink(src, dst, Opt());

        Assert.False(r.Success);
        Assert.Contains("空ではありません", r.Message);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Equal(before, Sandbox.Snapshot(src));
    }

    [Fact]
    public void 同じドライブへの移動は断る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.C, "Elsewhere", "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("同じドライブ", r.Message);
    }

    [Fact]
    public void 中にリンクがあるフォルダは断る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var outside = Path.Combine(s.C, "outside");
        Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(src, "inner-link"), outside);
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("リンクがある", r.Message);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
    }

    [Fact]
    public void 保護フォルダは断る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("Microsoft", s.Roaming);
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "Microsoft"), Opt());
        Assert.False(r.Success);
        Assert.Contains("対象外", r.Message);
    }

    [Fact]
    public void 動作中のプログラムがあれば断る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        s.Env.RunningProcesses.Add("app.exe（PID 1）");
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("app.exe", r.Message);
    }

    [Fact]
    public void 空き容量が足りなければ断る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        s.Env.FreeSpace = 10;
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("空きが足りません", r.Message);
    }

    [Fact]
    public void ネットワークドライブへのジャンクションは断る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        s.Env.DestinationDriveType = DriveType.Network;
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("ネットワーク", r.Message);
    }

    [Fact]
    public void 移動先をAppDataの中や元フォルダの中にはできない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        Assert.False(s.Mover.MoveAndLink(src, Path.Combine(src, "sub"), Opt() ).Success);
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.Roaming, "App"), new MoveOptions { RequireDifferentVolume = false, FreeSpaceMargin = 0 });
        Assert.False(r.Success);
        Assert.Contains("AppData の中", r.Message);
    }

    [Fact]
    public void 既にリンクのフォルダは移さない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        Assert.True(s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt()).Success);
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App2"), Opt());
        Assert.False(r.Success);
        Assert.Contains("既にリンク", r.Message);
    }

    [Theory]
    [InlineData(JournalStep.RenamingSource)]
    [InlineData(JournalStep.Copying)]
    [InlineData(JournalStep.Verifying)]
    [InlineData(JournalStep.CreatingLink)]
    [InlineData(JournalStep.CheckingLink)]
    public void 途中の段階で失敗すると元に戻る(JournalStep failAt)
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "Links", "App");
        s.Mover.StepHook = step => { if (step == failAt) throw new InjectedFailure("テスト用の失敗"); };

        var r = s.Mover.MoveAndLink(src, dst, Opt());

        Assert.False(r.Success);
        Assert.Contains("元に戻しました", r.Message);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(dst));
        Assert.False(Directory.Exists(src + ProtectedFolderPolicy.BackupSuffix));
        Assert.Null(s.Journal.Load());
    }

    [Fact]
    public void リンク確認の後で失敗してもリンクは張られたまま元データは退避先を消すだけ()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        s.Mover.StepHook = step => { if (step == JournalStep.DeletingBackup) throw new InjectedFailure("削除失敗"); };
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.True(r.Success);
        Assert.Single(r.Warnings);
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.True(Directory.Exists(src + ProtectedFolderPolicy.BackupSuffix)); // 消せなかった退避フォルダは残る
    }

    [Fact]
    public void コピー中のファイルエラーでも元に戻る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        int n = 0;
        s.Mover.BeforeFileCopy = _ => { if (++n == 3) throw new IOException("使用中のファイル（テスト）"); };
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("使用中", r.Message);
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(Path.Combine(s.D, "App")));
    }

    [Fact]
    public void 取り消すと元に戻る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        using var cts = new CancellationTokenSource();
        int n = 0;
        s.Mover.BeforeFileCopy = _ => { if (++n == 2) cts.Cancel(); };
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt(), null, cts.Token);
        Assert.True(r.Cancelled);
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(Path.Combine(s.D, "App")));
    }

    [Fact]
    public void 失敗しても前からあった空の移動先フォルダは残す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var dst = Path.Combine(s.D, "App");
        Directory.CreateDirectory(dst);
        s.Mover.StepHook = step => { if (step == JournalStep.CreatingLink) throw new InjectedFailure("x"); };
        Assert.False(s.Mover.MoveAndLink(src, dst, Opt()).Success);
        Assert.True(Directory.Exists(dst));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dst));
    }

    [Fact]
    public void ハッシュ照合ありならサイズが同じでも中身の違いを見つけて元に戻す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "App");
        s.Mover.StepHook = step =>
        {
            if (step == JournalStep.Verifying)
            {
                var f = Path.Combine(dst, "cache", "blob0.bin");
                var b = File.ReadAllBytes(f);
                b[10] ^= 0xFF;
                File.WriteAllBytes(f, b);
            }
        };
        var r = s.Mover.MoveAndLink(src, dst, Opt(hash: true));
        Assert.False(r.Success);
        Assert.Contains("内容が違います", r.Message);
        Assert.Equal(before, Sandbox.Snapshot(src));
    }

    [Fact]
    public void 処理中に元の場所へフォルダが作られたら元に戻せないので止まりデータは残す()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "App");
        s.Mover.StepHook = step => { if (step == JournalStep.CreatingLink) Directory.CreateDirectory(src); };
        var r = s.Mover.MoveAndLink(src, dst, Opt());
        Assert.False(r.Success);
        Assert.Contains("データは消していません", r.Message);
        Assert.Equal(before, Sandbox.Snapshot(src + ProtectedFolderPolicy.BackupSuffix));
        Assert.NotNull(s.Journal.Load()); // 後始末のために記録を残す
    }

    [Fact]
    public void 記録が残っている間は新しい処理を始めない()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("App");
        s.Journal.Save(new JournalEntry { OriginalPath = "x", DestinationPath = "y" });
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), Opt());
        Assert.False(r.Success);
        Assert.Contains("途中で止まって", r.Message);
    }
}
