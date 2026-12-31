using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static UserTaskManager.Core.Native.NativeMethods;

namespace UserTaskManager.Core;

/// <summary>ある時点の PC 全体の使用状況。</summary>
public sealed record SystemUsageSample(double CpuPercent, ulong TotalMemoryBytes, ulong UsedMemoryBytes)
{
    public double MemoryPercent => TotalMemoryBytes == 0 ? 0 : (double)UsedMemoryBytes / TotalMemoryBytes * 100.0;
}

/// <summary>
/// GetSystemTimes の前回との差から PC 全体の CPU 使用率を出す（画面・OS に依存しない計算部分）。
/// GetSystemTimes のカーネル時間にはアイドル時間も含まれる点に注意。
/// </summary>
public sealed class SystemCpuCalculator
{
    private long _idle = -1, _kernel, _user;

    /// <returns>0〜100。初回は 0。</returns>
    public double Update(long idle, long kernel, long user)
    {
        double percent = 0;
        if (_idle >= 0)
        {
            long dIdle = idle - _idle;
            long dTotal = (kernel - _kernel) + (user - _user); // kernel にアイドルが含まれる
            if (dTotal > 0 && dIdle >= 0)
            {
                percent = Math.Clamp((double)(dTotal - dIdle) / dTotal * 100.0, 0, 100);
            }
        }
        _idle = idle;
        _kernel = kernel;
        _user = user;
        return percent;
    }
}

/// <summary>PC 全体の CPU・メモリを取る。管理者権限は不要。</summary>
[SupportedOSPlatform("windows")]
public sealed class SystemUsage
{
    private readonly SystemCpuCalculator _cpu = new();

    public SystemUsageSample Sample()
    {
        double cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            cpu = _cpu.Update(idle, kernel, user);
        }

        var mem = new MEMORYSTATUSEX { dwLength = Marshal.SizeOf<MEMORYSTATUSEX>() };
        ulong total = 0, used = 0;
        if (GlobalMemoryStatusEx(ref mem))
        {
            total = mem.ullTotalPhys;
            used = mem.ullTotalPhys - mem.ullAvailPhys;
        }
        return new SystemUsageSample(cpu, total, used);
    }
}
