using UserTaskManager.Core;
using Xunit;

namespace UserTaskManager.Core.Tests;

public class SampleHistoryTests
{
    [Fact]
    public void KeepsNewestValuesInOrder()
    {
        var h = new SampleHistory(3);
        Assert.Null(h.Latest);
        foreach (var v in new double[] { 1, 2, 3, 4, 5 }) h.Add(v);
        Assert.Equal(new double[] { 3, 4, 5 }, h.ToArray());
        Assert.Equal(5, h.Latest);
        Assert.Equal(3, h.Count);
    }

    [Fact]
    public void PartiallyFilled()
    {
        var h = new SampleHistory(5);
        h.Add(7);
        h.Add(8);
        Assert.Equal(new double[] { 7, 8 }, h.ToArray());
    }
}

public class SystemCpuCalculatorTests
{
    [Fact]
    public void KernelTimeIncludesIdle()
    {
        var c = new SystemCpuCalculator();
        Assert.Equal(0, c.Update(idle: 0, kernel: 0, user: 0));
        // 合計 1000（kernel 600 のうち idle 500、user 400）→ 使用 500/1000 = 50%
        Assert.Equal(50, c.Update(idle: 500, kernel: 600, user: 400), 3);
    }

    [Fact]
    public void NoElapsedTimeIsZero()
    {
        var c = new SystemCpuCalculator();
        c.Update(10, 20, 30);
        Assert.Equal(0, c.Update(10, 20, 30));
    }
}
