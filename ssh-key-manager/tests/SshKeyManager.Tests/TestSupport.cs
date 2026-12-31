using SshKeyManager.Core;

namespace SshKeyManager.Tests;

/// <summary>テストごとの使い捨て .ssh フォルダー。鍵はすべてその場で作る。</summary>
public abstract class SshTestBase : IDisposable
{
    protected static readonly SshTools Tools = SshTools.Locate() ?? throw new InvalidOperationException("OpenSSH が必要です");
    protected static readonly string Askpass = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "AskpassHost.exe" : "AskpassHost");
    protected readonly string Root = Path.Combine(Path.GetTempPath(), "sshkm test-" + Guid.NewGuid().ToString("N")[..8]);
    protected readonly SshPaths Paths;
    protected readonly KeyService Keys;
    protected readonly ConnectionService Connections;

    protected SshTestBase()
    {
        Paths = new SshPaths(Path.Combine(Root, ".ssh"), isDefault: false);
        Keys = new KeyService(Paths, Tools, Askpass);
        Connections = new ConnectionService(Paths, Tools);
    }

    protected Task<KeyEntry> MakeKey(string name = "id_test", string? passphrase = null, KeyAlgorithm algorithm = KeyAlgorithm.Ed25519) =>
        Keys.CreateAsync(new NewKeyRequest(name, algorithm, "test@example"), passphrase is null ? null : Secret.From(passphrase));

    protected void WriteConfig(string text)
    {
        Paths.EnsureDirectory();
        File.WriteAllText(Paths.ConfigFile, text);
    }

    protected IEnumerable<string> Leftovers() =>
        Directory.EnumerateFileSystemEntries(Paths.SshDirectory).Select(Path.GetFileName).Where(n => n!.StartsWith(".sshkm", StringComparison.Ordinal))!;

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
        GC.SuppressFinalize(this);
    }
}
