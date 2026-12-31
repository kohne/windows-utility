using HibernateSwitch.Core;
using static HibernateSwitch.Tests.Sample;

namespace HibernateSwitch.Tests;

public class ConcernTests
{
    private static readonly Probe<uint> Failed = Probe<uint>.Fail("x");

    private static string[] Ids(HibernateFacts f, bool enable) =>
        ConcernEvaluator.Evaluate(f, enable).Concerns.Select(c => c.Id).ToArray();

    private static string[] UncheckedIds(HibernateFacts f, bool enable) =>
        ConcernEvaluator.Evaluate(f, enable).NotChecked.Select(c => c.Id).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 当てはまるものがなければ警告しない(bool enable)
    {
        Assert.False(ConcernEvaluator.Evaluate(Facts(Desktop(!enable)), enable).NeedsConfirmation);
        Assert.False(ConcernEvaluator.Evaluate(Facts(Laptop(!enable)), enable).NeedsConfirmation);
    }

    // ---- 無効にする側 ----

    [Fact]
    public void 電池切れ時の動作が休止状態なら重要として警告する()
    {
        var f = Facts(Laptop(true)) with { CriticalBatteryAction = PlanValue.Of(2, 2) };
        var c = Assert.Single(ConcernEvaluator.Evaluate(f, false).Concerns);
        Assert.Equal(("battery-action", Severity.Important), (c.Id, c.Severity));
        Assert.Contains("ほとんどなくなったとき", c.Detail);
        Assert.DoesNotContain("少なくなったとき", c.Detail);
    }

    [Fact]
    public void 残量低下時の動作も見る() =>
        Assert.Equal(["battery-action"], Ids(Facts(Laptop(true)) with { LowBatteryAction = PlanValue.Of(0, 2) }, false));

    [Fact]
    public void バッテリーのない_PC_ではバッテリー使用時の値を見ない()
    {
        var f = Facts(Desktop(true)) with
        {
            CriticalBatteryAction = PlanValue.Of(2, 2),
            LowBatteryAction = new(Failed, Failed),
            PowerButtonAction = PlanValue.Of(3, 2),
            HibernateIdleSeconds = PlanValue.Of(0, 3600),
        };
        Assert.False(ConcernEvaluator.Evaluate(f, false).NeedsConfirmation);
    }

    [Fact]
    public void ハイブリッドスリープは機種が対応していて有効なときだけ警告する()
    {
        var on = Facts(Desktop(true)) with { HybridSleep = PlanValue.Of(1, 0) };
        Assert.Empty(Ids(on, false));

        var supported = on with { Capabilities = Probe.Of(Desktop(true) with { FastSystemS4 = true }) };
        Assert.Equal(["hybrid-sleep"], Ids(supported, false));
        Assert.Empty(Ids(supported with { HybridSleep = PlanValue.Of(0, 0) }, false));
    }

    [Fact]
    public void 割り当てた操作は使える部品だけを_1_件にまとめる()
    {
        var f = Facts(Laptop(true)) with
        {
            LidAction = PlanValue.Of(1, 2),
            PowerButtonAction = PlanValue.Of(2, 2),
            SleepButtonAction = PlanValue.Of(2, 2),
        };
        var c = Assert.Single(ConcernEvaluator.Evaluate(f, false).Concerns);
        Assert.Contains("カバーを閉じたとき（バッテリー使用時）", c.Detail);
        Assert.Contains("電源ボタンを押したとき（バッテリー使用時・電源接続時）", c.Detail);
        Assert.DoesNotContain("スリープ ボタン", c.Detail);
    }

    [Fact]
    public void 一定時間後の休止状態を時間つきで知らせる()
    {
        var c = Assert.Single(ConcernEvaluator.Evaluate(
            Facts(Laptop(true)) with { HibernateIdleSeconds = PlanValue.Of(0, 10800) }, false).Concerns);
        Assert.Equal("idle-timeout", c.Id);
        Assert.Contains("バッテリー使用時：3 時間後", c.Detail);
        Assert.DoesNotContain("電源接続時", c.Detail);
    }

    [Fact]
    public void モダンスタンバイは電池のある_PC_だけ警告する()
    {
        Assert.Equal(["modern-standby"], Ids(Facts(Laptop(true) with { ModernStandby = true }), false));
        Assert.Empty(Ids(Facts(Desktop(true) with { ModernStandby = true }), false));
    }

    [Fact]
    public void 高速スタートアップとポリシーを区別する()
    {
        var f = Facts(Desktop(true));
        Assert.Equal(["fast-startup"], Ids(f with { FastStartupLocal = Probe.Of<int?>(1) }, false));
        Assert.Equal(["policy-fast-startup", "fast-startup"], Ids(f with { FastStartupPolicy = Probe.Of<int?>(1) }, false));
        // ポリシーが 0 のときは PC 側の設定に従う。
        Assert.Equal(["fast-startup"],
            Ids(f with { FastStartupPolicy = Probe.Of<int?>(0), FastStartupLocal = Probe.Of<int?>(1) }, false));
    }

    [Fact]
    public void すでに休止状態に入れないなら休止状態を失う懸念は出さない()
    {
        var caps = Laptop(true) with { HiberFileType = HiberFileType.Reduced, FastSystemS4 = true };
        var f = Facts(caps) with
        {
            CriticalBatteryAction = PlanValue.Of(2, 2), LidAction = PlanValue.Of(2, 2),
            HybridSleep = PlanValue.Of(1, 1), FastStartupLocal = Probe.Of<int?>(1),
        };
        Assert.Equal(["fast-startup"], Ids(f, false));
    }

    [Fact]
    public void 無効にする側で読めなかった項目を示す()
    {
        var bad = new PlanValue(Failed, Failed);
        var f = Facts(Laptop(true) with { FastSystemS4 = true }) with
        {
            CriticalBatteryAction = bad, LidAction = bad, HybridSleep = bad, HibernateIdleSeconds = bad,
            FastStartupLocal = Probe<int?>.Fail("x"), FastStartupPolicy = Probe<int?>.Fail("x"),
        };
        Assert.Equal(
            ["battery-action", "hybrid-sleep", "button-action", "idle-timeout", "policy-fast-startup", "fast-startup"],
            UncheckedIds(f, false));
        Assert.Empty(Ids(f, false));
        // 値がないときも「オフ」と決めつけない。
        Assert.Equal(["fast-startup"], UncheckedIds(Facts(Desktop(true)) with { FastStartupLocal = Probe.Of<int?>(null) }, false));
    }

    // ---- 有効にする側 ----

    [Theory]
    [InlineData(6, Severity.Important)]  // 16 GB の 40% = 6.4 GB に足りない
    [InlineData(10, Severity.Caution)]   // 作れるが残りが 10 GB を切る
    [InlineData(17, null)]
    public void 空き容量を見積もりと比べる(long freeGiB, Severity? expected)
    {
        var f = Facts(Desktop(false)) with { SystemDriveFreeBytes = Probe.Of(freeGiB * GiB) };
        Assert.Equal(expected, ConcernEvaluator.Evaluate(f, true).Concerns.SingleOrDefault()?.Severity);
    }

    [Fact]
    public void 見積もりはファイルの種類と指定サイズに従う()
    {
        var f = Facts(Desktop(false)) with { PhysicalMemoryBytes = Probe.Of((ulong)(10 * GiB)) };
        Assert.Equal(4.0, Est(f), 3);
        Assert.Equal(2.0, Est(f with { HiberFileTypeRegistry = Probe.Of<int?>(1) }), 3);
        Assert.Equal(7.5, Est(f with { HiberFileSizePercent = Probe.Of<int?>(75) }), 3);
        Assert.Equal(4.0, Est(f with { HiberFileSizePercent = Probe.Of<int?>(0) }), 3);
        static double Est(HibernateFacts x) => ConcernEvaluator.EstimateHiberFileBytes(x)!.Value / (double)GiB;
    }

    [Fact]
    public void 小さいディスクを知らせる() =>
        Assert.Equal(["disk-space"], Ids(Facts(Desktop(false)) with
        {
            SystemDriveTotalBytes = Probe.Of(29 * GiB), SystemDriveFreeBytes = Probe.Of(20 * GiB),
        }, true));

    [Fact]
    public void 別の_OS_を見つけたら種類を示す()
    {
        var f = Facts(Desktop(false)) with { OtherSystems = Probe.Of(new OtherSystems(true, ["D:"])) };
        var c = Assert.Single(ConcernEvaluator.Evaluate(f, true).Concerns);
        Assert.Equal(("dual-boot", Severity.Important), (c.Id, c.Severity));
        Assert.Contains("Linux", c.Detail);
        Assert.Contains("D:", c.Detail);
        Assert.DoesNotContain("高速スタートアップ", c.Detail);
        Assert.Contains("高速スタートアップ",
            ConcernEvaluator.Evaluate(f with { FastStartupLocal = Probe.Of<int?>(1) }, true).Concerns[0].Detail);
    }

    [Fact]
    public void 管理設定の禁止と縮小版を知らせる()
    {
        var f = Facts(Desktop(false)) with
        {
            MdmAllowHibernate = Probe.Of<int?>(0), HiberFileTypeRegistry = Probe.Of<int?>(1),
        };
        Assert.Equal(["policy-hibernate", "reduced-type"], Ids(f, true));
        Assert.Empty(Ids(f with { MdmAllowHibernate = Probe.Of<int?>(1), HiberFileTypeRegistry = Probe.Of<int?>(2) }, true));
    }

    [Fact]
    public void 有効にする側で読めなかった項目を示す()
    {
        var f = Facts(Desktop(false)) with
        {
            MdmAllowHibernate = Probe<int?>.Fail("x"), PhysicalMemoryBytes = Probe<ulong>.Fail("x"),
            OtherSystems = Probe<OtherSystems>.Fail("x"),
        };
        Assert.Equal(["policy-hibernate", "disk-space", "dual-boot"], UncheckedIds(f, true));
    }

    [Fact]
    public void 片方向の懸念を反対側に出さない()
    {
        var disk = Facts(Desktop(true)) with { SystemDriveFreeBytes = Probe.Of(0L), OtherSystems = Probe.Of(new OtherSystems(true, [])) };
        Assert.Empty(Ids(disk, false));
        var battery = Facts(Laptop(false)) with { CriticalBatteryAction = PlanValue.Of(2, 2), FastStartupLocal = Probe.Of<int?>(1) };
        Assert.Empty(Ids(battery, true));
    }

    [Fact]
    public void 重要なものを先に並べる()
    {
        var f = Facts(Laptop(true)) with { LidAction = PlanValue.Of(2, 2), FastStartupPolicy = Probe.Of<int?>(1) };
        Assert.Equal(["policy-fast-startup", "button-action", "fast-startup"], Ids(f, false));
    }

    [Theory]
    [InlineData(1u, "1 分後")]
    [InlineData(1800u, "30 分後")]
    [InlineData(5400u, "1 時間 30 分後")]
    public void 時間の表し方(uint seconds, string expected) =>
        Assert.Equal(expected, ConcernEvaluator.FormatDuration(seconds));
}
