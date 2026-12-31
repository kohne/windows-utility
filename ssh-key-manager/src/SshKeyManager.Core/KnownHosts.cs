using System.Security.Cryptography;
using System.Text;

namespace SshKeyManager.Core;

public enum KnownHostState { Missing, Registered, Conflict }

public static class KnownHosts
{
    public static string HostToken(string host, int port) => port == 22 ? host : $"[{host}]:{port}";

    /// <summary>known_hosts にある鍵と公式の鍵を比べる。</summary>
    public static KnownHostState Check(string file, HostingService service, string host, int port)
    {
        var official = service.HostKeys.Select(k => k.Split(' ')).ToDictionary(p => p[0], p => p[1]);
        var state = KnownHostState.Missing;
        foreach (var (algorithm, key) in KeysFor(file, HostToken(host, port)))
        {
            if (!official.TryGetValue(algorithm, out var expected)) continue;
            if (expected != key) return KnownHostState.Conflict;
            state = KnownHostState.Registered;
        }
        return state;
    }

    /// <summary>公式のホスト鍵を末尾に足す。既にある行は変えない。</summary>
    public static bool AddOfficial(SshPaths paths, HostingService service, string host, int port)
    {
        if (Check(paths.KnownHostsFile, service, host, port) != KnownHostState.Missing) return false;
        paths.EnsureDirectory();
        var needsNewLine = false;
        if (File.Exists(paths.KnownHostsFile))
        {
            using var read = new FileStream(paths.KnownHostsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (read.Length > 0)
            {
                read.Seek(-1, SeekOrigin.End);
                needsNewLine = read.ReadByte() != '\n';
            }
        }
        var text = (needsNewLine ? "\n" : "") + string.Join('\n', service.KnownHostsLines(host, port)) + "\n";
        File.AppendAllText(paths.KnownHostsFile, text, new UTF8Encoding(false));
        return true;
    }

    private static IEnumerable<(string Algorithm, string Key)> KeysFor(string file, string hostToken)
    {
        if (!File.Exists(file)) yield break;
        foreach (var raw in File.ReadLines(file, Encoding.Latin1))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or '@') continue;
            var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && Matches(parts[0], hostToken)) yield return (parts[1], parts[2]);
        }
    }

    internal static bool Matches(string field, string hostToken)
    {
        if (field.StartsWith("|1|", StringComparison.Ordinal))
        {
            var parts = field.Split('|');
            if (parts.Length != 4) return false;
            try
            {
                return HMACSHA1.HashData(Convert.FromBase64String(parts[2]), Encoding.ASCII.GetBytes(hostToken))
                    .AsSpan().SequenceEqual(Convert.FromBase64String(parts[3]));
            }
            catch (FormatException)
            {
                return false;
            }
        }
        return field.Split(',').Contains(hostToken, StringComparer.OrdinalIgnoreCase);
    }
}
