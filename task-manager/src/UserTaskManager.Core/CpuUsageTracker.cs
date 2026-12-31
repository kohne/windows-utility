namespace UserTaskManager.Core;

/// <summary>
/// 前回取得時との CPU 時間の差から CPU 使用率（全コアを 100% とした値）を計算する。
/// タスクマネージャーの「CPU」列と同じ考え方。
/// </summary>
public sealed class CpuUsageTracker
{
    private readonly int _processorCount;
    private readonly Dictionary<ProcessKey, long> _lastCpu = new();
    private long _lastTimestamp = -1;

    public CpuUsageTracker(int processorCount)
    {
        _processorCount = Math.Max(1, processorCount);
    }

    /// <summary>
    /// 今回の取得結果を渡し、各プロセスの CPU 使用率（0〜100）を返す。
    /// 初回や新しく現れたプロセスは 0。
    /// </summary>
    /// <param name="processes">今回の取得結果</param>
    /// <param name="timestamp100ns">取得した時刻（100ns 単位の単調増加する値）</param>
    public IReadOnlyDictionary<ProcessKey, double> Update(IEnumerable<ProcessInfo> processes, long timestamp100ns)
    {
        var result = new Dictionary<ProcessKey, double>();
        var seen = new HashSet<ProcessKey>();
        long elapsed = _lastTimestamp < 0 ? 0 : timestamp100ns - _lastTimestamp;

        foreach (var p in processes)
        {
            var key = p.Key;
            seen.Add(key);
            double percent = 0;
            if (p.TotalCpuTime >= 0)
            {
                if (elapsed > 0 && _lastCpu.TryGetValue(key, out var prev) && p.TotalCpuTime >= prev)
                {
                    percent = (double)(p.TotalCpuTime - prev) / (elapsed * (double)_processorCount) * 100.0;
                    percent = Math.Clamp(percent, 0, 100);
                }
                _lastCpu[key] = p.TotalCpuTime;
            }
            result[key] = percent;
        }

        // もう存在しないプロセスの記録を捨てる
        foreach (var gone in _lastCpu.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _lastCpu.Remove(gone);
        }

        _lastTimestamp = timestamp100ns;
        return result;
    }
}
