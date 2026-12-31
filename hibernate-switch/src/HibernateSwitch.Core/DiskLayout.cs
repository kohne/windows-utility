using System.Buffers.Binary;

namespace HibernateSwitch.Core;

/// <summary>IOCTL_DISK_GET_DRIVE_LAYOUT_EX の結果から Linux のパーティションを見分ける。</summary>
public static class DiskLayout
{
    private const int HeaderSize = 48;
    private const int EntrySize = 144;
    private const int TypeOffset = 32;
    private const uint StyleMbr = 0;
    private const uint StyleGpt = 1;

    private static readonly HashSet<Guid> LinuxGptTypes = new()
    {
        new("0FC63DAF-8483-4772-8E79-3D69D8477DE4"), // Linux ファイルシステム
        new("4F68BCE3-E8CD-4DB1-96E7-FBCAF984B709"), // ルート（x86-64）
        new("B921B045-1DF0-41C3-AF44-4C6F280D3FAE"), // ルート（ARM64）
        new("933AC7E1-2EB4-4F13-B844-0E14E2AEF915"), // /home
        new("BC13C2FF-59E6-4262-A352-B275FD6F7172"), // 拡張ブート
        new("E6D6D379-F507-44C2-A23C-238F2A3DF928"), // LVM
        new("CA7D7CCB-63ED-4C53-861C-1742536059CC"), // LUKS
        new("A19D880F-05FC-4D3B-A006-743F0F84911E"), // RAID
        new("0657FD6D-A4AB-43C4-84E5-0933C84B4F4F"), // スワップ
    };

    private static readonly HashSet<byte> LinuxMbrTypes = new() { 0x82, 0x83, 0x8E, 0xFD };

    public static int CountLinuxPartitions(ReadOnlySpan<byte> layout)
    {
        if (layout.Length < HeaderSize)
        {
            throw new ArgumentException("ディスク構成の情報が短すぎます。", nameof(layout));
        }

        var count = BinaryPrimitives.ReadUInt32LittleEndian(layout[4..]);
        if (count > (layout.Length - HeaderSize) / EntrySize)
        {
            throw new ArgumentException("ディスク構成の情報が途中で切れています。", nameof(layout));
        }

        var linux = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = layout.Slice(HeaderSize + i * EntrySize, EntrySize);
            var style = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            var isLinux = style switch
            {
                StyleGpt => LinuxGptTypes.Contains(new Guid(entry.Slice(TypeOffset, 16))),
                StyleMbr => LinuxMbrTypes.Contains(entry[TypeOffset]),
                _ => false,
            };
            if (isLinux)
            {
                linux++;
            }
        }

        return linux;
    }
}
