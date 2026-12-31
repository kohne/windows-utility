namespace HibernateSwitch.Core;

/// <summary>電源プランの 1 項目。電源接続時（Ac）とバッテリー使用時（Dc）を別々に持つ。</summary>
public sealed record PlanValue(Probe<uint> Ac, Probe<uint> Dc)
{
    public static PlanValue Of(uint ac, uint dc) => new(Probe.Of(ac), Probe.Of(dc));
}

/// <summary>同じ PC に入っていそうな別の OS。</summary>
public sealed record OtherSystems(bool Linux, IReadOnlyList<string> WindowsDrives)
{
    public static readonly OtherSystems None = new(false, Array.Empty<string>());
    public bool Any => Linux || WindowsDrives.Count > 0;
}

/// <summary>この PC から読み取った事実。判断は含めない。レジストリの null は「未設定」。</summary>
public sealed record HibernateFacts
{
    public required Probe<PowerCapabilities> Capabilities { get; init; }

    public required Probe<int?> FastStartupLocal { get; init; }
    public required Probe<int?> FastStartupPolicy { get; init; }
    public required Probe<int?> MdmAllowHibernate { get; init; }
    public required Probe<int?> HiberFileSizePercent { get; init; }
    public required Probe<int?> HiberFileTypeRegistry { get; init; }

    public required PlanValue CriticalBatteryAction { get; init; }
    public required PlanValue LowBatteryAction { get; init; }
    public required PlanValue LidAction { get; init; }
    public required PlanValue PowerButtonAction { get; init; }
    public required PlanValue SleepButtonAction { get; init; }
    public required PlanValue HybridSleep { get; init; }
    public required PlanValue HibernateIdleSeconds { get; init; }

    public required Probe<ulong> PhysicalMemoryBytes { get; init; }
    public required Probe<long> SystemDriveFreeBytes { get; init; }
    public required Probe<long> SystemDriveTotalBytes { get; init; }
    /// <summary>hiberfil.sys の大きさ。ファイルがなければ null。</summary>
    public required Probe<long?> HiberFileBytes { get; init; }

    public required Probe<OtherSystems> OtherSystems { get; init; }

    /// <summary>
    /// 高速スタートアップの設定が有効か。ポリシーが 1 なら必須、
    /// それ以外は PC 側の設定に従う（WinInit.admx の説明による）。
    /// </summary>
    public Probe<bool> FastStartupEnabled
    {
        get
        {
            if (FastStartupPolicy is { Ok: true, Value: 1 })
            {
                return Probe.Of(true);
            }

            if (!FastStartupLocal.Ok)
            {
                return Probe<bool>.Fail(FastStartupLocal.Error ?? "");
            }

            return FastStartupLocal.Value is { } v
                ? Probe.Of(v != 0)
                : Probe<bool>.Fail("設定値がありません。");
        }
    }

    /// <summary>有効にしたとき、縮小版（高速スタートアップ専用）のファイルになる設定か。</summary>
    public bool ReducedTypeConfigured =>
        Capabilities is { Ok: true, Value.HiberFileType: HiberFileType.Reduced }
        || (HiberFileTypeRegistry is { Ok: true, Value: (int)HiberFileType.Reduced });
}
