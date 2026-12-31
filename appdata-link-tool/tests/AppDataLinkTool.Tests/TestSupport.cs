using System.Security.Cryptography;
using AppDataLinkTool.Core;

namespace AppDataLinkTool.Tests;

/// <summary>"C" ドライブ役と "D" ドライブ役のフォルダを一時ディレクトリに作る。</summary>
public sealed class Sandbox : IDisposable
{
    public Sandbox()
    {
        Root = Path.Combine(Path.GetTempPath(), "applink-tests-" + Guid.NewGuid().ToString("N"));
        C = Path.Combine(Root, "C");
        D = Path.Combine(Root, "D");
        Local = Path.Combine(C, "Users", "me", "AppData", "Local");
        LocalLow = Path.Combine(C, "Users", "me", "AppData", "LocalLow");
        Roaming = Path.Combine(C, "Users", "me", "AppData", "Roaming");
        foreach (var p in new[] { Local, LocalLow, Roaming, D }) Directory.CreateDirectory(p);
        Paths = new AppDataPaths(Local, LocalLow, Roaming);
        OwnData = Path.Combine(Local, "AppDataLinkTool");
        Directory.CreateDirectory(OwnData);
        Links = new PortableLinkService();
        Journal = new JournalStore(Path.Combine(OwnData, "journal.json"));
        Env = new FakeEnvironment(this);
        Profile = Path.Combine(C, "Users", "me");
        Sys = new SystemLocations(Profile, Path.Combine(C, "Users"),
            new[] { Path.Combine(C, "Windows"), Path.Combine(C, "Program Files"), Path.Combine(C, "ProgramData") });
        Policy = new ProtectedFolderPolicy(Paths, OwnData, Sys);
        Mover = new FolderMover(Links, Journal, Env, Policy, Paths);
    }

    public string Root { get; }
    public string C { get; }
    public string D { get; }
    public string Local { get; }
    public string LocalLow { get; }
    public string Roaming { get; }
    public string OwnData { get; }
    public AppDataPaths Paths { get; }
    public string Profile { get; } = "";
    public SystemLocations Sys { get; }
    public PortableLinkService Links { get; }
    public JournalStore Journal { get; }
    public FakeEnvironment Env { get; }
    public ProtectedFolderPolicy Policy { get; }
    public FolderMover Mover { get; }

    /// <summary>サンプルのアプリデータを作る。</summary>
    public string MakeAppFolder(string name, string? under = null, int files = 5)
    {
        var dir = Path.Combine(under ?? Local, name);
        Directory.CreateDirectory(Path.Combine(dir, "cache", "deep", "deeper"));
        Directory.CreateDirectory(Path.Combine(dir, "empty"));
        for (int i = 0; i < files; i++)
            File.WriteAllBytes(Path.Combine(dir, "cache", $"blob{i}.bin"), RandomBytes(1000 + i * 37, i));
        File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"theme\":\"dark\",\"名前\":\"テスト\"}");
        File.WriteAllText(Path.Combine(dir, "cache", "deep", "deeper", "note.txt"), "深い階層のファイル");
        var ro = Path.Combine(dir, "readonly.txt");
        File.WriteAllText(ro, "読み取り専用");
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        File.SetLastWriteTimeUtc(Path.Combine(dir, "settings.json"), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        return dir;
    }

    public static byte[] RandomBytes(int n, int seed)
    {
        var r = new Random(seed);
        var b = new byte[n];
        r.NextBytes(b);
        return b;
    }

    /// <summary>相対パス → ハッシュ（フォルダは "dir"）。</summary>
    public static SortedDictionary<string, string> Snapshot(string root)
    {
        var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in new DirectoryInfo(root).EnumerateFileSystemInfos("*",
                     new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            var rel = Path.GetRelativePath(root, e.FullName);
            d[rel] = e is DirectoryInfo ? "dir" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(e.FullName)));
        }
        return d;
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Root, true);
        }
        catch { }
    }
}

public sealed class FakeEnvironment : IEnvironmentProbe
{
    private readonly Sandbox _s;
    public FakeEnvironment(Sandbox s) => _s = s;

    public long FreeSpace { get; set; } = long.MaxValue / 4;
    public List<string> RunningProcesses { get; } = new();
    public DriveType DestinationDriveType { get; set; } = DriveType.Fixed;

    public long GetAvailableFreeSpace(string path) => FreeSpace;

    public string GetVolumeKey(string path)
    {
        if (PathUtil.IsSameOrUnder(path, _s.C)) return "C:";
        if (PathUtil.IsSameOrUnder(path, _s.D)) return "D:";
        return "?";
    }

    public List<string> NetworkFolders { get; } = new();

    public DriveType GetDriveType(string path)
    {
        if (NetworkFolders.Any(n => PathUtil.IsSameOrUnder(path, n))) return DriveType.Network;
        return GetVolumeKey(path) == "D:" ? DestinationDriveType : DriveType.Fixed;
    }

    public IReadOnlyList<string> FindProcessesRunningFrom(IEnumerable<string> folders) => RunningProcesses;
}

public sealed class InjectedFailure : Exception
{
    public InjectedFailure(string m) : base(m) { }
}
