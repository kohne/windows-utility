using HibernateSwitch.Core;

namespace HibernateSwitch.Tests;

/// <summary>懸念が 1 つも当てはまらない PC を土台にして、試験ごとに必要な所だけ変える。</summary>
internal static class Sample
{
    public const long GiB = 1L << 30;

    public static PowerCapabilities Desktop(bool on) => new()
    {
        PowerButtonPresent = true,
        SystemS3 = true,
        SystemS4 = true,
        HiberFilePresent = on,
        HiberFileType = on ? HiberFileType.Full : HiberFileType.None,
    };

    public static PowerCapabilities Laptop(bool on) => Desktop(on) with { LidPresent = true, BatteriesPresent = true };

    public static HibernateFacts Facts(PowerCapabilities caps) => new()
    {
        Capabilities = Probe.Of(caps),
        FastStartupLocal = Probe.Of<int?>(0),
        FastStartupPolicy = Probe.Of<int?>(null),
        MdmAllowHibernate = Probe.Of<int?>(null),
        HiberFileSizePercent = Probe.Of<int?>(null),
        HiberFileTypeRegistry = Probe.Of<int?>(null),
        CriticalBatteryAction = PlanValue.Of(0, 3),
        LowBatteryAction = PlanValue.Of(0, 0),
        LidAction = PlanValue.Of(1, 1),
        PowerButtonAction = PlanValue.Of(3, 3),
        SleepButtonAction = PlanValue.Of(1, 1),
        HybridSleep = PlanValue.Of(0, 0),
        HibernateIdleSeconds = PlanValue.Of(0, 0),
        PhysicalMemoryBytes = Probe.Of((ulong)(16 * GiB)),
        SystemDriveFreeBytes = Probe.Of(200 * GiB),
        SystemDriveTotalBytes = Probe.Of(500 * GiB),
        HiberFileBytes = Probe.Of<long?>(caps.HiberFilePresent ? 6 * GiB : null),
        OtherSystems = Probe.Of(Core.OtherSystems.None),
    };
}
