using AppDataLinkTool.Core;
using Xunit;

namespace AppDataLinkTool.Tests;

/// <summary>AppData 以外の任意のフォルダと、移動先の決め方のテスト。</summary>
public class CustomFolderTests
{
    // ---- 移動先の決め方 ----

    [Theory]
    [InlineData(@"C:\Users\taro\AppData\Local\Google", @"D:\Users\taro", @"D:\Users\taro\AppData\Local\Google")]
    [InlineData(@"C:\Users\taro\AppData\LocalLow\Unity", @"D:\Users\taro", @"D:\Users\taro\AppData\LocalLow\Unity")]
    [InlineData(@"C:\Users\taro\AppData\Roaming\Code", @"E:\Users\taro\", @"E:\Users\taro\AppData\Roaming\Code")]
    [InlineData(@"C:\Users\taro\.nuget\packages", @"D:\Users\taro", @"D:\Users\taro\.nuget\packages")]
    [InlineData(@"c:\users\TARO\source\repos", @"D:\Users\taro", @"D:\Users\taro\source\repos")]
    [InlineData(@"C:\Games\SteamLibrary", @"D:\Users\taro", @"D:\Games\SteamLibrary")]
    [InlineData(@"C:\Tools\Android\Sdk", @"D:\Users\taro", @"D:\Tools\Android\Sdk")]
    [InlineData(@"E:\Data\Cache", @"D:\Users\taro", @"D:\Data\Cache")]
    public void 移動先は元の場所の構造を写す(string source, string baseDir, string expected)
    {
        Assert.Equal(expected, DestinationMapper.Map(source, baseDir, @"C:\Users\taro"));
    }

    [Fact]
    public void 親が違う同名フォルダは別の移動先になる()
    {
        var a = DestinationMapper.Map(@"C:\Users\taro\AppData\Local\Cache", @"D:\Users\taro", @"C:\Users\taro");
        var b = DestinationMapper.Map(@"C:\Users\taro\AppData\Roaming\Cache", @"D:\Users\taro", @"C:\Users\taro");
        var c = DestinationMapper.Map(@"C:\Work\Cache", @"D:\Users\taro", @"C:\Users\taro");
        Assert.Equal(3, new[] { a, b, c }.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void 既定値と旧既定値()
    {
        Assert.Equal(Path.Combine("D:\\", "Users", "taro"), DestinationMapper.DefaultBaseFor("D:\\", "taro"));
        Assert.True(DestinationMapper.IsLegacyDefault(@"D:\AppDataLinks\taro", "taro"));
        Assert.True(DestinationMapper.IsLegacyDefault(@"E:\AppDataLinks\taro\", "taro"));
        Assert.False(DestinationMapper.IsLegacyDefault(@"D:\Users\taro", "taro"));
        Assert.False(DestinationMapper.IsLegacyDefault(@"D:\AppDataLinks\other", "taro"));
        Assert.False(DestinationMapper.IsLegacyDefault(@"D:\MyLinks", "taro"));
        Assert.False(DestinationMapper.IsLegacyDefault("", "taro"));
    }

    [Fact]
    public void Linux形式のパスでもユーザーフォルダの中は相対で写す()
    {
        using var s = new Sandbox();
        var src = Path.Combine(s.Local, "App");
        var dst = DestinationMapper.Map(src, Path.Combine(s.D, "Users", "me"), s.Profile);
        Assert.Equal(Path.Combine(s.D, "Users", "me", "AppData", "Local", "App"), dst);
    }

    // ---- 任意フォルダの対象外 ----

    [Fact]
    public void 任意フォルダでの対象外の判定()
    {
        using var s = new Sandbox();
        s.Policy.DestinationBase = Path.Combine(s.D, "Users", "me");
        string R(params string[] parts) => Path.Combine(new[] { s.C }.Concat(parts).ToArray());

        Assert.NotNull(s.Policy.GetReason(R("Windows")));
        Assert.NotNull(s.Policy.GetReason(R("Windows", "System32")));
        Assert.NotNull(s.Policy.GetReason(R("Program Files", "Vendor")));
        Assert.NotNull(s.Policy.GetReason(R("ProgramData", "App")));
        Assert.NotNull(s.Policy.GetReason(R("Users")));            // Windows 等を含む親…ではなく Users そのもの
        Assert.NotNull(s.Policy.GetReason(R("Users", "other")));   // 他のユーザーフォルダ
        Assert.NotNull(s.Policy.GetReason(s.Profile));            // 自分のユーザーフォルダ
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Profile, "AppData")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Profile, "Documents")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Profile, "Desktop")));
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.Profile, "OneDrive - Contoso")));
        Assert.NotNull(s.Policy.GetReason(s.C));                   // Windows などを含むフォルダ
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.D, "Users", "me", "AppData", "Local", "Moved"))); // 移動先側
        Assert.NotNull(s.Policy.GetReason(Path.Combine(s.D, "Users")));  // 移動先を含む

        Assert.Null(s.Policy.GetReason(R("Games", "SteamLibrary")));
        Assert.Null(s.Policy.GetReason(Path.Combine(s.Profile, ".nuget")));
        Assert.Null(s.Policy.GetReason(Path.Combine(s.Profile, "source")));
        Assert.Null(s.Policy.GetReason(Path.Combine(s.D, "Other", "Data")));
    }

    [Fact]
    public void 任意フォルダの直下を一覧にできる()
    {
        using var s = new Sandbox();
        var games = Path.Combine(s.C, "Games");
        s.MakeAppFolder("Alpha", games);
        s.MakeAppFolder("Beta", games);
        File.WriteAllText(Path.Combine(games, "readme.txt"), "x");
        var scanner = new FolderScanner(s.Paths, s.Links, s.Policy);

        Assert.Null(scanner.CheckListRoot(games, s.Env));
        var list = scanner.Scan(games, null);
        Assert.Equal(new[] { "Alpha", "Beta" }, list.Select(x => x.Name).ToArray());
        Assert.All(list, e => Assert.Null(e.Category));
        Assert.All(list, e => Assert.False(e.IsProtected));
    }

    [Fact]
    public void ユーザーフォルダを一覧にするとWindows管理のフォルダは対象外になる()
    {
        using var s = new Sandbox();
        foreach (var n in new[] { "Documents", "Downloads", ".nuget", "source" })
            Directory.CreateDirectory(Path.Combine(s.Profile, n));
        var list = new FolderScanner(s.Paths, s.Links, s.Policy).Scan(s.Profile, null).ToDictionary(e => e.Name);
        Assert.True(list["AppData"].IsProtected);
        Assert.True(list["Documents"].IsProtected);
        Assert.True(list["Downloads"].IsProtected);
        Assert.False(list[".nuget"].IsProtected);
        Assert.False(list["source"].IsProtected);
    }

    [Fact]
    public void リンクの中やネットワーク上のフォルダは一覧の元に選べない()
    {
        using var s = new Sandbox();
        var scanner = new FolderScanner(s.Paths, s.Links, s.Policy);
        var real = Path.Combine(s.D, "real");
        Directory.CreateDirectory(Path.Combine(real, "child"));
        var link = Path.Combine(s.C, "linked");
        Directory.CreateSymbolicLink(link, real);
        Assert.Contains("リンク", scanner.CheckListRoot(link, s.Env));
        Assert.Contains("リンク", scanner.CheckListRoot(Path.Combine(link, "child"), s.Env));

        var share = Path.Combine(s.C, "share");
        Directory.CreateDirectory(share);
        s.Env.NetworkFolders.Add(share);
        Assert.Contains("ネットワーク", scanner.CheckListRoot(share, s.Env));

        Assert.Contains("見つかりません", scanner.CheckListRoot(Path.Combine(s.C, "nothing"), s.Env));
        Assert.NotNull(scanner.CheckListRoot("relative\\path", s.Env));
    }

    // ---- 任意フォルダでの作成・解除 ----

    [Fact]
    public void 任意フォルダの子を移してリンクを張り解除で戻せる()
    {
        using var s = new Sandbox();
        var games = Path.Combine(s.C, "Games");
        var src = s.MakeAppFolder("SteamLibrary", games);
        var before = Sandbox.Snapshot(src);
        var dst = Path.Combine(s.D, "Games", "SteamLibrary");

        var r = s.Mover.MoveAndLink(src, dst, new MoveOptions { FreeSpaceMargin = 0 });
        Assert.True(r.Success, r.Message);
        Assert.True(s.Links.GetLinkKind(src) is LinkKind.SymbolicLink or LinkKind.Junction);
        Assert.Equal(before, Sandbox.Snapshot(src));

        var list = new FolderScanner(s.Paths, s.Links, s.Policy).Scan(games, null);
        Assert.True(Assert.Single(list).IsLink);

        var u = s.Mover.Unlink(src, new UnlinkOptions { FreeSpaceMargin = 0 });
        Assert.True(u.Success, u.Message);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(src));
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(dst));
    }

    [Fact]
    public void 任意フォルダでも失敗したら元に戻る()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("Data", Path.Combine(s.C, "Work"));
        var before = Sandbox.Snapshot(src);
        s.Mover.StepHook = step => { if (step == JournalStep.CheckingLink) throw new InjectedFailure("x"); };
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.D, "Work", "Data"), new MoveOptions { FreeSpaceMargin = 0 });
        Assert.False(r.Success);
        Assert.Equal(before, Sandbox.Snapshot(src));
        Assert.False(Directory.Exists(Path.Combine(s.D, "Work", "Data")));
    }

    [Fact]
    public void Windowsの場所やドキュメントは移さない()
    {
        using var s = new Sandbox();
        var pf = s.MakeAppFolder("Vendor", Path.Combine(s.C, "Program Files"));
        var docs = s.MakeAppFolder("Documents", s.Profile);
        Assert.Contains("Program Files", s.Mover.MoveAndLink(pf, Path.Combine(s.D, "Vendor"), new MoveOptions()).Message);
        Assert.Contains("場所", s.Mover.MoveAndLink(docs, Path.Combine(s.D, "Documents"), new MoveOptions()).Message);
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(pf));
        Assert.Equal(LinkKind.None, s.Links.GetLinkKind(docs));
    }

    [Fact]
    public void ネットワーク上の元フォルダと_Windowsの場所への移動は断る()
    {
        using var s = new Sandbox();
        var share = Path.Combine(s.C, "share");
        var src = s.MakeAppFolder("App", share);
        s.Env.NetworkFolders.Add(share);
        Assert.Contains("ネットワーク", s.Mover.MoveAndLink(src, Path.Combine(s.D, "App"), new MoveOptions()).Message);

        s.Env.NetworkFolders.Clear();
        var r = s.Mover.MoveAndLink(src, Path.Combine(s.C, "Program Files", "App"),
            new MoveOptions { RequireDifferentVolume = false, FreeSpaceMargin = 0 });
        Assert.False(r.Success);
        Assert.Contains("移動先に Windows", r.Message);
    }

    [Fact]
    public void 移動先の基準フォルダの中のフォルダは移さない()
    {
        using var s = new Sandbox();
        var baseDir = Path.Combine(s.D, "Users", "me");
        s.Policy.DestinationBase = baseDir;
        var moved = s.MakeAppFolder("Moved", Path.Combine(baseDir, "AppData", "Local"));
        var r = s.Mover.MoveAndLink(moved, Path.Combine(s.C, "back", "Moved"), new MoveOptions { RequireDifferentVolume = false, FreeSpaceMargin = 0 });
        Assert.False(r.Success);
        Assert.Contains("基準フォルダ", r.Message);
    }

    [Fact]
    public void 旧既定の場所へ移したフォルダも解除できる()
    {
        using var s = new Sandbox();
        var src = s.MakeAppFolder("Old");
        var before = Sandbox.Snapshot(src);
        var oldDst = Path.Combine(s.D, "AppDataLinks", "me", "Local", "Old");
        Assert.True(s.Mover.MoveAndLink(src, oldDst, new MoveOptions { FreeSpaceMargin = 0 }).Success);
        s.Policy.DestinationBase = Path.Combine(s.D, "Users", "me"); // 既定が新しくなった後
        var u = s.Mover.Unlink(src, new UnlinkOptions { FreeSpaceMargin = 0 });
        Assert.True(u.Success, u.Message);
        Assert.Equal(before, Sandbox.Snapshot(src));
    }
}
