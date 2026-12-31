using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace SshKeyManager.Core;

/// <summary>公開鍵 1 行分（「種類 本体 コメント」）。</summary>
public sealed record PublicKey(string Algorithm, string Base64, string Comment)
{
    public string Line => Comment.Length == 0 ? $"{Algorithm} {Base64}" : $"{Algorithm} {Base64} {Comment}";

    public string Fingerprint =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(Base64))).TrimEnd('=');

    public int? RsaBits
    {
        get
        {
            if (Algorithm != "ssh-rsa") return null;
            var blob = Convert.FromBase64String(Base64);
            var offset = 0;
            ReadField(blob, ref offset);          // "ssh-rsa"
            ReadField(blob, ref offset);          // e
            var n = ReadField(blob, ref offset);  // n
            n = n.TrimStart((byte)0);
            return n.Length == 0 ? 0 : (n.Length - 1) * 8 + (8 - System.Numerics.BitOperations.LeadingZeroCount(n[0]) + 24);
        }
    }

    public string DisplayType => Algorithm switch
    {
        "ssh-ed25519" => "Ed25519",
        "ecdsa-sha2-nistp256" => "ECDSA P-256",
        "ecdsa-sha2-nistp384" => "ECDSA P-384",
        "ecdsa-sha2-nistp521" => "ECDSA P-521",
        "ssh-rsa" => $"RSA {RsaBits}",
        "ssh-dss" => "DSA",
        "sk-ssh-ed25519@openssh.com" => "Ed25519（セキュリティキー）",
        "sk-ecdsa-sha2-nistp256@openssh.com" => "ECDSA（セキュリティキー）",
        _ => Algorithm,
    };

    public static PublicKey? TryParse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var parts = line.Trim().Split((char[])[' ', '\t'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        try
        {
            var blob = Convert.FromBase64String(parts[1]);
            var offset = 0;
            var name = Encoding.ASCII.GetString(ReadField(blob, ref offset));
            if (name != parts[0]) return null;
            var key = new PublicKey(parts[0], parts[1], parts.Length > 2 ? parts[2].Trim() : "");
            _ = key.RsaBits; // 壊れた RSA 鍵をここで弾く
            return key;
        }
        catch (Exception e) when (e is FormatException or InvalidDataException)
        {
            return null;
        }
    }

    private static ReadOnlySpan<byte> ReadField(ReadOnlySpan<byte> data, ref int offset)
    {
        if (data.Length - offset < 4) throw new InvalidDataException();
        var length = BinaryPrimitives.ReadInt32BigEndian(data[offset..]);
        offset += 4;
        if (length < 0 || length > data.Length - offset) throw new InvalidDataException();
        var field = data.Slice(offset, length);
        offset += length;
        return field;
    }
}

public enum PrivateKeyProtection { None, Encrypted, Unknown }

/// <summary>秘密鍵ファイルの先頭だけを見て、秘密鍵かどうかと暗号化の有無を調べる。鍵の本体は読まない。</summary>
public static class PrivateKeyInspector
{
    private const int HeaderBytes = 160;

    /// <summary>秘密鍵でなければ null。</summary>
    public static PrivateKeyProtection? Inspect(string path)
    {
        var buffer = new byte[HeaderBytes];
        int read;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0))
            read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var head = Encoding.Latin1.GetString(buffer, 0, read);
        CryptographicOperations.ZeroMemory(buffer);
        return InspectHeader(head);
    }

    internal static PrivateKeyProtection? InspectHeader(string head)
    {
        var lines = head.Replace("\r", "").Split('\n');
        var first = lines[0].Trim();
        if (!first.StartsWith("-----BEGIN ", StringComparison.Ordinal) || !first.EndsWith("PRIVATE KEY-----", StringComparison.Ordinal))
            return null;
        if (first == "-----BEGIN ENCRYPTED PRIVATE KEY-----") return PrivateKeyProtection.Encrypted;
        if (first != "-----BEGIN OPENSSH PRIVATE KEY-----")
            return head.Contains("Proc-Type: 4,ENCRYPTED", StringComparison.Ordinal) ? PrivateKeyProtection.Encrypted : PrivateKeyProtection.None;

        // openssh-key-v1\0 + string ciphername
        if (lines.Length < 2) return PrivateKeyProtection.Unknown;
        var b64 = lines[1].Trim();
        b64 = b64[..(Math.Min(b64.Length, 48) / 4 * 4)];
        try
        {
            var blob = Convert.FromBase64String(b64);
            var magic = "openssh-key-v1\0"u8;
            if (blob.Length < magic.Length + 8 || !blob.AsSpan(0, magic.Length).SequenceEqual(magic)) return PrivateKeyProtection.Unknown;
            var length = BinaryPrimitives.ReadInt32BigEndian(blob.AsSpan(magic.Length));
            var rest = blob.AsSpan(magic.Length + 4);
            return length == 4 && rest.Length >= 4 && rest[..4].SequenceEqual("none"u8)
                ? PrivateKeyProtection.None
                : PrivateKeyProtection.Encrypted;
        }
        catch (FormatException)
        {
            return PrivateKeyProtection.Unknown;
        }
    }
}

/// <summary>.ssh フォルダーにある鍵 1 組。</summary>
public sealed record KeyEntry
{
    public required string Name { get; init; }
    public required string PrivatePath { get; init; }
    public string PublicPath => PrivatePath + ".pub";
    public PublicKey? Public { get; init; }
    public bool HasPublicFile { get; init; }
    public PrivateKeyProtection Protection { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public static class KeyStore
{
    public static IReadOnlyList<KeyEntry> List(SshPaths paths)
    {
        if (!Directory.Exists(paths.SshDirectory)) return [];
        var result = new List<KeyEntry>();
        foreach (var file in Directory.EnumerateFiles(paths.SshDirectory).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (file.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)) continue;
            var entry = TryRead(file);
            if (entry is not null) result.Add(entry);
        }
        return result;
    }

    public static KeyEntry? TryRead(string privatePath)
    {
        try
        {
            if (PrivateKeyInspector.Inspect(privatePath) is not { } protection) return null;
            var pubPath = privatePath + ".pub";
            var hasPub = File.Exists(pubPath);
            PublicKey? pub = null;
            if (hasPub)
            {
                using var reader = new StreamReader(pubPath, Encoding.UTF8);
                pub = PublicKey.TryParse(reader.ReadLine());
            }
            return new KeyEntry
            {
                Name = Path.GetFileName(privatePath),
                PrivatePath = privatePath,
                Public = pub,
                HasPublicFile = hasPub,
                Protection = protection,
                UpdatedAt = File.GetLastWriteTime(privatePath),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
