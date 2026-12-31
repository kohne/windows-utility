using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AppDataLinkTool.Core;

/// <summary>
/// Windows 用の実装。ジャンクションは FSCTL_SET_REPARSE_POINT で作り、
/// 種類の判定とリンク先の読み取りは再解析データを直接読む。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsLinkService : ILinkService
{
    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
    private const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;
    private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
    private const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x1, FILE_SHARE_WRITE = 0x2, FILE_SHARE_DELETE = 0x4;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const int MaxReparseSize = 16 * 1024;
    private const uint SYMLINK_FLAG_RELATIVE = 1;

    public LinkKind GetLinkKind(string path)
    {
        FileAttributes attr;
        try
        {
            if (!Path.Exists(path)) return LinkKind.Missing;
            attr = File.GetAttributes(path);
        }
        catch (FileNotFoundException) { return LinkKind.Missing; }
        catch (DirectoryNotFoundException) { return LinkKind.Missing; }

        if ((attr & FileAttributes.ReparsePoint) == 0) return LinkKind.None;
        var tag = ReadReparse(path)?.Tag;
        return tag switch
        {
            IO_REPARSE_TAG_MOUNT_POINT => LinkKind.Junction,
            IO_REPARSE_TAG_SYMLINK => LinkKind.SymbolicLink,
            _ => LinkKind.OtherReparsePoint,
        };
    }

    public string? GetLinkTarget(string path)
    {
        var data = ReadReparse(path);
        if (data is null) return null;
        if (data.Tag is not (IO_REPARSE_TAG_MOUNT_POINT or IO_REPARSE_TAG_SYMLINK)) return null;
        var target = string.IsNullOrEmpty(data.PrintName) ? StripNtPrefix(data.SubstituteName) : data.PrintName;
        if (data.Relative || !Path.IsPathRooted(target))
            target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, target));
        return PathUtil.Normalize(target);
    }

    public void CreateJunction(string linkPath, string targetPath)
    {
        var target = PathUtil.Normalize(targetPath);
        if (!Directory.Exists(target)) throw new DirectoryNotFoundException($"リンク先がありません: {target}");
        if (Path.Exists(linkPath)) throw new IOException($"既に存在します: {linkPath}");

        Directory.CreateDirectory(linkPath);
        try
        {
            var substitute = @"\??\" + target;
            var print = target;
            var buffer = BuildMountPointBuffer(substitute, print);
            using var handle = OpenReparse(linkPath, GENERIC_WRITE);
            if (!DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"ジャンクションを作れませんでした: {linkPath}");
        }
        catch
        {
            // 作りかけの空フォルダを消す（中身は空なので安全）
            try { RemoveDirectoryW(linkPath); } catch { }
            throw;
        }
    }

    public void CreateSymbolicLink(string linkPath, string targetPath)
    {
        if (Path.Exists(linkPath)) throw new IOException($"既に存在します: {linkPath}");
        // .NET は SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE を付けて呼ぶので、開発者モードなら管理者不要
        Directory.CreateSymbolicLink(linkPath, PathUtil.Normalize(targetPath));
    }

    public void RemoveLink(string linkPath)
    {
        var kind = GetLinkKind(linkPath);
        if (kind is not (LinkKind.Junction or LinkKind.SymbolicLink))
            throw new IOException($"リンクではないため削除しません: {linkPath}");
        // RemoveDirectory は再解析ポイントそのものを消し、リンク先はたどらない
        if (!RemoveDirectoryW(linkPath))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"リンクを削除できませんでした: {linkPath}");
    }

    public bool CanCreateSymbolicLinks(string probeDirectory)
    {
        var baseDir = Path.Combine(probeDirectory, "symlink-probe-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(baseDir, "t");
        var link = Path.Combine(baseDir, "l");
        try
        {
            Directory.CreateDirectory(target);
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            try { if (Path.Exists(link)) RemoveDirectoryW(link); } catch { }
            try { if (Directory.Exists(target)) Directory.Delete(target); } catch { }
            try { if (Directory.Exists(baseDir)) Directory.Delete(baseDir); } catch { }
        }
    }

    // ---- 内部 ----

    private sealed record ReparseData(uint Tag, string SubstituteName, string PrintName, bool Relative);

    private static string StripNtPrefix(string s)
    {
        if (s.StartsWith(@"\??\UNC\", StringComparison.Ordinal)) return @"\\" + s[8..];
        if (s.StartsWith(@"\??\", StringComparison.Ordinal)) return s[4..];
        return s;
    }

    private static SafeFileHandle OpenReparse(string path, uint access)
    {
        var h = CreateFileW(path, access, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (h.IsInvalid)
        {
            var err = Marshal.GetLastWin32Error();
            h.Dispose();
            throw new Win32Exception(err, $"開けませんでした: {path}");
        }
        return h;
    }

    private static ReparseData? ReadReparse(string path)
    {
        SafeFileHandle handle;
        try { handle = OpenReparse(path, 0); }
        catch (Win32Exception) { return null; }
        using (handle)
        {
            var buf = new byte[MaxReparseSize];
            if (!DeviceIoControl(handle, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buf, buf.Length, out var returned, IntPtr.Zero))
                return null;
            if (returned < 8) return null;
            uint tag = BitConverter.ToUInt32(buf, 0);
            if (tag == IO_REPARSE_TAG_MOUNT_POINT || tag == IO_REPARSE_TAG_SYMLINK)
            {
                ushort subOff = BitConverter.ToUInt16(buf, 8);
                ushort subLen = BitConverter.ToUInt16(buf, 10);
                ushort prnOff = BitConverter.ToUInt16(buf, 12);
                ushort prnLen = BitConverter.ToUInt16(buf, 14);
                int pathStart = 16;
                bool relative = false;
                if (tag == IO_REPARSE_TAG_SYMLINK)
                {
                    uint flags = BitConverter.ToUInt32(buf, 16);
                    relative = (flags & SYMLINK_FLAG_RELATIVE) != 0;
                    pathStart = 20;
                }
                var sub = Encoding.Unicode.GetString(buf, pathStart + subOff, subLen);
                var prn = Encoding.Unicode.GetString(buf, pathStart + prnOff, prnLen);
                return new ReparseData(tag, sub, prn, relative);
            }
            return new ReparseData(tag, "", "", false);
        }
    }

    /// <summary>REPARSE_DATA_BUFFER（MountPointReparseBuffer）を組み立てる。</summary>
    internal static byte[] BuildMountPointBuffer(string substituteName, string printName)
    {
        var sub = Encoding.Unicode.GetBytes(substituteName);
        var prn = Encoding.Unicode.GetBytes(printName);
        // PathBuffer = sub + NUL + prn + NUL
        int pathBufferLen = sub.Length + 2 + prn.Length + 2;
        int reparseDataLength = 8 + pathBufferLen;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(IO_REPARSE_TAG_MOUNT_POINT);
        w.Write((ushort)reparseDataLength);
        w.Write((ushort)0);
        w.Write((ushort)0);                    // SubstituteNameOffset
        w.Write((ushort)sub.Length);           // SubstituteNameLength
        w.Write((ushort)(sub.Length + 2));     // PrintNameOffset
        w.Write((ushort)prn.Length);           // PrintNameLength
        w.Write(sub); w.Write((ushort)0);
        w.Write(prn); w.Write((ushort)0);
        w.Flush();
        return ms.ToArray();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, byte[] lpInBuffer, int nInBufferSize,
        IntPtr lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, IntPtr lpInBuffer, int nInBufferSize,
        byte[] lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool RemoveDirectoryW(string lpPathName);
}
