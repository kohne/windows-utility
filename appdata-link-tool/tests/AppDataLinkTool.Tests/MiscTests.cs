#pragma warning disable CA1416 // Windows 専用の組み立て関数だが、純粋なバイト列処理なのでどこでも試せる
using System.Text;
using AppDataLinkTool.Core;
using Xunit;

namespace AppDataLinkTool.Tests;

public class MiscTests
{
    [Fact]
    public void 一覧にフォルダとリンクと保護の状態が出る()
    {
        using var s = new Sandbox();
        s.MakeAppFolder("Alpha");
        s.MakeAppFolder("Microsoft");
        s.MakeAppFolder("Beta");
        File.WriteAllText(Path.Combine(s.Local, "file.txt"), "ファイルは出さない");
        Assert.True(s.Mover.MoveAndLink(Path.Combine(s.Local, "Beta"), Path.Combine(s.D, "Beta"), new MoveOptions { FreeSpaceMargin = 0 }).Success);

        var list = new FolderScanner(s.Paths, s.Links, s.Policy).Scan(AppDataCategory.Local);

        Assert.Equal(new[] { "Alpha", "AppDataLinkTool", "Beta", "Microsoft" }, list.Select(x => x.Name).ToArray());
        Assert.Equal(LinkKind.None, list[0].Kind);
        Assert.False(list[0].IsProtected);
        Assert.True(list[1].IsProtected); // このアプリ自身
        Assert.True(list[2].IsLink);
        Assert.True(list[2].LinkTargetExists);
        Assert.True(list[3].IsProtected);
    }

    [Fact]
    public void リンク切れも一覧に出る()
    {
        using var s = new Sandbox();
        var t = Path.Combine(s.D, "gone");
        Directory.CreateDirectory(t);
        Directory.CreateSymbolicLink(Path.Combine(s.Roaming, "Broken"), t);
        Directory.Delete(t);
        var list = new FolderScanner(s.Paths, s.Links, s.Policy).Scan(AppDataCategory.Roaming);
        var e = Assert.Single(list);
        Assert.True(e.IsLink);
        Assert.False(e.LinkTargetExists);
    }

    [Fact]
    public void サイズ計算はリンクの先を数えない()
    {
        using var s = new Sandbox();
        var dir = Path.Combine(s.Local, "Sized");
        Directory.CreateDirectory(Path.Combine(dir, "a"));
        File.WriteAllBytes(Path.Combine(dir, "x"), new byte[100]);
        File.WriteAllBytes(Path.Combine(dir, "a", "y"), new byte[250]);
        var big = Path.Combine(s.D, "big");
        Directory.CreateDirectory(big);
        File.WriteAllBytes(Path.Combine(big, "z"), new byte[10000]);
        Directory.CreateSymbolicLink(Path.Combine(dir, "link"), big);

        var st = FileTree.Measure(dir);
        Assert.Equal(350, st.Bytes);
        Assert.Equal(2, st.FileCount);
        Assert.Single(st.ReparsePoints);
    }

    [Fact]
    public void 強制削除は読み取り専用も消すがリンクの先は消さない()
    {
        using var s = new Sandbox();
        var dir = s.MakeAppFolder("Del");
        var outside = Path.Combine(s.D, "keep");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "important.txt"), "消してはいけない");
        Directory.CreateSymbolicLink(Path.Combine(dir, "link"), outside);

        FileTree.ForceDelete(dir, s.Links);

        Assert.False(Directory.Exists(dir));
        Assert.True(File.Exists(Path.Combine(outside, "important.txt")));
    }

    [Fact]
    public void リンクそのものを丸ごと削除しようとすると止まる()
    {
        using var s = new Sandbox();
        var t = Path.Combine(s.D, "t");
        Directory.CreateDirectory(t);
        var l = Path.Combine(s.Local, "l");
        Directory.CreateSymbolicLink(l, t);
        Assert.Throws<IOException>(() => FileTree.ForceDelete(l, s.Links));
    }

    [Fact]
    public void 保護の判定()
    {
        using var s = new Sandbox();
        Assert.NotNull(s.Policy.GetReason(s.Local));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.C, "Users", "me", "AppData")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Local, "Packages")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Local, "Temp")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.LocalLow, "Microsoft")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Local, "Foo" + ProtectedFolderPolicy.BackupSuffix)));
        Assert.NotNull(s.Policy.GetReason(s.OwnData));
        Assert.Null(s.Policy.GetReason(Path.Combine(s.Local, "Google")));
        Assert.Null(s.Policy.GetReason(Path.Combine(s.Roaming, "Code")));
    }

    [Fact]
    public void 記録ファイルの保存と読み込み()
    {
        using var s = new Sandbox();
        var e = new JournalEntry { Operation = JournalOperation.Unlink, Step = JournalStep.RemovingLink, OriginalPath = "C:\\a", RestorePath = "C:\\a.r", DestinationPath = "D:\\a", LinkType = LinkType.SymbolicLink, KeepTarget = true };
        s.Journal.Save(e);
        var l = s.Journal.Load()!;
        Assert.Equal(e.Id, l.Id);
        Assert.Equal(JournalStep.RemovingLink, l.Step);
        Assert.Equal(LinkType.SymbolicLink, l.LinkType);
        Assert.True(l.KeepTarget);
        Assert.Contains("\"RemovingLink\"", File.ReadAllText(s.Journal.FilePath));
        s.Journal.Clear();
        Assert.Null(s.Journal.Load());
    }

    [Fact]
    public void ジャンクション用の再解析データの形()
    {
        var sub = @"\??\D:\AppDataLinks\me\Local\App";
        var prn = @"D:\AppDataLinks\me\Local\App";
        var b = WindowsLinkService.BuildMountPointBuffer(sub, prn);
        Assert.Equal(0xA0000003u, BitConverter.ToUInt32(b, 0));
        int dataLen = BitConverter.ToUInt16(b, 4);
        Assert.Equal(b.Length - 8, dataLen);
        Assert.Equal(0, BitConverter.ToUInt16(b, 8));
        int subLen = BitConverter.ToUInt16(b, 10);
        int prnOff = BitConverter.ToUInt16(b, 12);
        int prnLen = BitConverter.ToUInt16(b, 14);
        Assert.Equal(sub, Encoding.Unicode.GetString(b, 16, subLen));
        Assert.Equal(prn, Encoding.Unicode.GetString(b, 16 + prnOff, prnLen));
        Assert.Equal(0, BitConverter.ToUInt16(b, 16 + subLen)); // NUL 終端
        Assert.Equal(8 + 8 + subLen + 2 + prnLen + 2, b.Length);
    }

    [Fact]
    public void パスの比較()
    {
        Assert.True(PathUtil.IsSameOrUnder("/a/b/c", "/a/b"));
        Assert.True(PathUtil.IsSameOrUnder("/a/b/", "/a/b"));
        Assert.False(PathUtil.IsSameOrUnder("/a/bc", "/a/b"));
        Assert.Equal("1.0 KB", PathUtil.FormatBytes(1024));
        Assert.Equal("500 B", PathUtil.FormatBytes(500));
    }
}
