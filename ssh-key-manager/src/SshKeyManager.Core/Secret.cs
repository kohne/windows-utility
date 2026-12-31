using System.Security.Cryptography;
using System.Text;

namespace SshKeyManager.Core;

/// <summary>パスフレーズを持ち運ぶ入れ物。使い終わったら中身を消す。ToString では中身を出さない。</summary>
public sealed class Secret : IDisposable
{
    private byte[] _utf8;
    private bool _disposed;

    private Secret(byte[] utf8) => _utf8 = utf8;

    public static Secret From(string value) => new(Encoding.UTF8.GetBytes(value));

    public bool IsEmpty => _utf8.Length == 0;

    /// <summary>中身の写し。受け取った側が消すこと。</summary>
    internal byte[] CopyBytes()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return (byte[])_utf8.Clone();
    }

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_utf8);
        _utf8 = [];
        _disposed = true;
    }

    public override string ToString() => "(secret)";
}
