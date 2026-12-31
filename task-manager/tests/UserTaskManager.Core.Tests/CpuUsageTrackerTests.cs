using UserTaskManager.Core;
using Xunit;

namespace UserTaskManager.Core.Tests;

public class CpuUsageTrackerTests
{
    private static ProcessInfo P(int pid, long cpu, long creation = 100) =>
        new() { Pid = pid, Name = $"p{pid}.exe", CreationTime = creation, TotalCpuTime = cpu };

    [Fact]
    public void FirstSampleIsZero()
    {
        var t = new CpuUsageTracker(4);
        var r = t.Update(new[] { P(10, 5_000_000) }, 0);
        Assert.Equal(0, r[new ProcessKey(10, 100)]);
    }

    [Fact]
    public void UsesAllCoresAsHundredPercent()
    {
        var t = new CpuUsageTracker(4);
        t.Update(new[] { P(10, 0) }, 0);
        // 1 秒（10,000,000 x 100ns）の間に CPU 時間 1 秒 = 4 コア中 1 コアぶん = 25%
        var r = t.Update(new[] { P(10, 10_000_000) }, 10_000_000);
        Assert.Equal(25, r[new ProcessKey(10, 100)], 3);
    }

    [Fact]
    public void ClampsToHundred()
    {
        var t = new CpuUsageTracker(1);
        t.Update(new[] { P(10, 0) }, 0);
        var r = t.Update(new[] { P(10, 50_000_000) }, 10_000_000);
        Assert.Equal(100, r[new ProcessKey(10, 100)]);
    }

    [Fact]
    public void ReusedPidStartsFromZero()
    {
        var t = new CpuUsageTracker(1);
        t.Update(new[] { P(10, 9_000_000, creation: 100) }, 0);
        // 同じ PID でも開始時刻が違えば別プロセス
        var r = t.Update(new[] { P(10, 1_000_000, creation: 200) }, 10_000_000);
        Assert.Equal(0, r[new ProcessKey(10, 200)]);
    }

    [Fact]
    public void UnknownCpuTimeIsZero()
    {
        var t = new CpuUsageTracker(2);
        t.Update(new[] { P(10, -1) }, 0);
        var r = t.Update(new[] { P(10, -1) }, 10_000_000);
        Assert.Equal(0, r[new ProcessKey(10, 100)]);
    }
}
