namespace HibernateSwitch.Core;

/// <summary>休止状態ファイルの種類。値は Windows SDK の winnt.h（HIBERFILE_TYPE_*）と同じ。</summary>
public enum HiberFileType : byte
{
    None = 0,
    Reduced = 1,
    Full = 2,
}

/// <summary>SYSTEM_POWER_CAPABILITIES（winnt.h）のうち、このツールが使う項目。</summary>
public sealed record PowerCapabilities
{
    /// <summary>Windows 10 以降の SYSTEM_POWER_CAPABILITIES の大きさ。</summary>
    public const int NativeSize = 76;

    public bool PowerButtonPresent { get; init; }
    public bool SleepButtonPresent { get; init; }
    public bool LidPresent { get; init; }
    public bool SystemS3 { get; init; }
    /// <summary>この機種の今の構成で休止状態（S4）が使えるか。</summary>
    public bool SystemS4 { get; init; }
    /// <summary>休止状態ファイルがあるか（休止状態の設定が有効か）。</summary>
    public bool HiberFilePresent { get; init; }
    /// <summary>ハイブリッド スリープが使えるか。</summary>
    public bool FastSystemS4 { get; init; }
    /// <summary>モダン スタンバイ（S0 低電力アイドル）の機種か。</summary>
    public bool ModernStandby { get; init; }
    public HiberFileType HiberFileType { get; init; }
    public bool BatteriesPresent { get; init; }

    public static PowerCapabilities Parse(ReadOnlySpan<byte> native)
    {
        if (native.Length < NativeSize)
        {
            throw new ArgumentException("SYSTEM_POWER_CAPABILITIES の長さが足りません。", nameof(native));
        }

        return new PowerCapabilities
        {
            PowerButtonPresent = native[0] != 0,
            SleepButtonPresent = native[1] != 0,
            LidPresent = native[2] != 0,
            SystemS3 = native[5] != 0,
            SystemS4 = native[6] != 0,
            HiberFilePresent = native[8] != 0,
            FastSystemS4 = native[17] != 0,
            ModernStandby = native[20] != 0,
            HiberFileType = (HiberFileType)native[22],
            BatteriesPresent = native[30] != 0,
        };
    }
}
