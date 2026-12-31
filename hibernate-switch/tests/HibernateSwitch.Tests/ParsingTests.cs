using System.Buffers.Binary;
using HibernateSwitch.Core;

namespace HibernateSwitch.Tests;

public class ParsingTests
{
    [Fact]
    public void PowerCapabilities_は_winnt_h_の並びどおりに読む()
    {
        // 期待値の位置は Windows SDK 10.0.28000 の winnt.h を数えたもの。
        var expected = new Dictionary<int, Func<PowerCapabilities, bool>>
        {
            [0] = c => c.PowerButtonPresent,
            [1] = c => c.SleepButtonPresent,
            [2] = c => c.LidPresent,
            [5] = c => c.SystemS3,
            [6] = c => c.SystemS4,
            [8] = c => c.HiberFilePresent,
            [17] = c => c.FastSystemS4,
            [20] = c => c.ModernStandby,
            [30] = c => c.BatteriesPresent,
        };

        for (var i = 0; i < PowerCapabilities.NativeSize; i++)
        {
            var bytes = new byte[PowerCapabilities.NativeSize];
            bytes[i] = 1;
            var parsed = PowerCapabilities.Parse(bytes);
            foreach (var (offset, read) in expected)
            {
                Assert.Equal(offset == i, read(parsed));
            }

            Assert.Equal(i == 22 ? HiberFileType.Reduced : HiberFileType.None, parsed.HiberFileType);
        }
    }

    [Fact]
    public void PowerCapabilities_は短すぎる情報を拒む() =>
        Assert.Throws<ArgumentException>(() => PowerCapabilities.Parse(new byte[75]));

    [Theory]
    [InlineData("0FC63DAF-8483-4772-8E79-3D69D8477DE4", 1)]
    [InlineData("CA7D7CCB-63ED-4C53-861C-1742536059CC", 1)]
    [InlineData("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7", 0)] // Windows のデータ
    [InlineData("C12A7328-F81F-11D2-BA4B-00A0C93EC93B", 0)] // EFI システム
    [InlineData("DE94BBA4-06D1-4D40-A16A-BFD50179D6AC", 0)] // Windows の回復
    public void Gpt_の種類で_Linux_を見分ける(string type, int expected)
    {
        var layout = Layout(1, 2);
        new Guid("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7").ToByteArray().CopyTo(layout, 48 + 32);
        new Guid(type).ToByteArray().CopyTo(layout, 48 + 144 + 32);
        Assert.Equal(expected, DiskLayout.CountLinuxPartitions(layout));
    }

    [Theory]
    [InlineData(0x83, 1)]
    [InlineData(0x07, 0)]
    [InlineData(0x00, 0)]
    public void Mbr_の種類で_Linux_を見分ける(byte type, int expected)
    {
        var layout = Layout(0, 1);
        layout[48 + 32] = type;
        Assert.Equal(expected, DiskLayout.CountLinuxPartitions(layout));
    }

    [Fact]
    public void 途中で切れたディスク情報は拒む() =>
        Assert.Throws<ArgumentException>(() => DiskLayout.CountLinuxPartitions(Layout(1, 2).AsSpan(0, 200)));

    private static byte[] Layout(uint style, int count)
    {
        var bytes = new byte[48 + 144 * count];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, style);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), count);
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(48 + 144 * i), style);
        }

        return bytes;
    }

    [Fact]
    public void Powercfg_の日本語の出力から休止状態の理由だけを抜く()
    {
        const string output = """
            以下のスリープ状態がこのシステムで利用可能です:
                スタンバイ (S3)

            以下のスリープ状態はこのシステムでは利用できません:
                スタンバイ (S1)
                    システム ファームウェアはこのスタンバイ状態をサポートしていません。

                休止状態
                    現在の Device Guard 構成により、休止状態は無効になっています。
                    ハイパーバイザー

                高速スタートアップ
                    休止状態は利用できません。
            """;
        Assert.Equal(
            "現在の Device Guard 構成により、休止状態は無効になっています。" + Environment.NewLine + "ハイパーバイザー",
            PowercfgReport.FindReason(output));
    }

    [Fact]
    public void Powercfg_の英語の出力もタブの字下げも読める() =>
        Assert.Equal("Hibernation has not been enabled.",
            PowercfgReport.FindReason("Not available:\r\n    Hibernate\r\n\tHibernation has not been enabled.\r\n\r\n    Hybrid Sleep\r\n\tx"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    休止状態\n    高速スタートアップ\n")]
    public void 理由がなければ_null(string? output) => Assert.Null(PowercfgReport.FindReason(output));
}
