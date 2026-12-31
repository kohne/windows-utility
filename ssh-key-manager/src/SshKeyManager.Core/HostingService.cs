namespace SshKeyManager.Core;

/// <summary>GitHub / Bitbucket Cloud の接続先。値は 2026-12-21 に公式の資料で確かめたもの（README に出どころ）。</summary>
public sealed record HostingService(
    string Id, string DisplayName, string HostName, string Port443HostName, string KeyPageUrl, string? LegacyHostName,
    IReadOnlyList<string> HostKeys)
{
    public static readonly HostingService GitHub = new("github", "GitHub", "github.com", "ssh.github.com",
        "https://github.com/settings/ssh/new", null,
        [
            "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl",
            "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBEmKSENjQEezOmxkZMy7opKgwFB9nkt5YRrYMjNuG5N87uRgg6CLrbo5wAdT/y6v0mKV0U2w0WZ2YB/++Tpockg=",
            "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABgQCj7ndNxQowgcQnjshcLrqPEiiphnt+VTTvDP6mHBL9j1aNUkY4Ue1gvwnGLVlOhGeYrnZaMgRK6+PKCUXaDbC7qtbW8gIkhL7aGCsOr/C56SJMy/BCZfxd1nWzAOxSDPgVsmerOBYfNqltV9/hWCqBywINIR+5dIg6JTJ72pcEpEjcYgXkE2YEFXV1JHnsKgbLWNlhScqb2UmyRkQyytRLtL+38TGxkxCflmO+5Z8CSSNY7GidjMIZ7Q4zMjA2n1nGrlTDkzwDCsw+wqFPGQA179cnfGWOWRVruj16z6XyvxvjJwbz0wQZ75XK5tKSb7FNyeIEs4TT4jk+S4dhPeAUC5y+bDYirYgM4GC7uEnztnZyaVWQ7B381AK4Qdrwt51ZqExKbQpTUNn+EjqoTwvqNj4kqx5QUCI0ThS/YkOxJCXmPUWZbhjpCg56i+2aB6CmK2JGhn57K5mj0MNdBXA4/WnwH6XoPWJzK5Nyu2zB3nAZp+S5hpQs+p1vN1/wsjk=",
        ]);

    public static readonly HostingService Bitbucket = new("bitbucket", "Bitbucket", "ssh.bitbucket.org", "altssh.bitbucket.org",
        "https://bitbucket.org/account/settings/ssh-keys/", "bitbucket.org",
        [
            "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIIazEu89wgQZ4bqs3d63QSMzYVa0MuJ2e2gKTKqu+UUO",
            "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBPIQmuzMBuKdWeF4+a2sjSSpBK0iqitSQ+5BM9KhpexuGt20JpTVM7u5BDZngncgrqDMbWdxMWWOGtZ9UgbqgZE=",
            "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABgQDQeJzhupRu0u0cdegZIa8e86EG2qOCsIsD1Xw0xSeiPDlCr7kq97NLmMbpKTX6Esc30NuoqEEHCuc7yWtwp8dI76EEEB1VqY9QJq6vk+aySyboD5QF61I/1WeTwu+deCbgKMGbUijeXhtfbxSxm6JwGrXrhBdofTsbKRUsrN1WoNgUa8uqN1Vx6WAJw1JHPhglEGGHea6QICwJOAr/6mrui/oB7pkaWKHj3z7d1IC4KWLtY47elvjbaTlkN04Kc/5LFEirorGYVbt15kAUlqGM65pk6ZBxtaO3+30LVlORZkxOh+LKL/BvbZ/iRNhItLqNyieoQj/uh/7Iv4uyH/cV/0b4WDSd3DptigWq84lJubb9t/DnZlrJazxyDCulTmKdOR7vs9gMTo+uoIrPSb8ScTtvw65+odKAlBj59dhnVp9zd7QUojOpXlL62Aw56U4oO+FALuevvMjiWeavKhJqlR7i5n9srYcrNV7ttmDw7kf/97P5zauIhxcjX+xHv4M=",
        ]);

    public static readonly IReadOnlyList<HostingService> All = [GitHub, Bitbucket];

    public static HostingService? FromHostName(string? host) => All.FirstOrDefault(s =>
        Same(s.HostName, host) || Same(s.Port443HostName, host) || Same(s.LegacyHostName, host));

    private static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>known_hosts に書く形の公式ホスト鍵。</summary>
    public IEnumerable<string> KnownHostsLines(string host, int port) =>
        HostKeys.Select(k => $"{KnownHosts.HostToken(host, port)} {k}");

    /// <summary>ssh の確認文にある指紋が、公式の指紋のどれかと一致するか。</summary>
    public bool MatchesOfficialFingerprint(string text) =>
        HostKeys.Select(k => PublicKey.TryParse(k)!.Fingerprint).Any(f => text.Contains(f, StringComparison.Ordinal));

    /// <summary>この鍵を新しく登録できるか。できない・注意が要るときだけ文を返す。</summary>
    public string? KeyWarning(PublicKey key)
    {
        if (key.Algorithm == "ssh-dss") return "DSA 鍵は古く、GitHub では登録できません。新しい鍵に替えてください。";
        if (this == GitHub && key.RsaBits is < 3072) return $"RSA {key.RsaBits} ビットの鍵は、GitHub に新しく登録できません（2026 年 10 月から 3072 ビット以上）。登録済みなら引き続き使えます。";
        if (this == Bitbucket && key.RsaBits is < 2048) return $"RSA {key.RsaBits} ビットの鍵は、Bitbucket では使えません（2048 ビット以上）。";
        return null;
    }
}
