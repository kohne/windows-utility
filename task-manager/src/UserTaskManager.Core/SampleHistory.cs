namespace UserTaskManager.Core;

/// <summary>
/// 直近の値を決まった数だけ覚えておく入れ物（古いものから順に捨てる）。グラフ用。
/// </summary>
public sealed class SampleHistory
{
    private readonly double[] _buffer;
    private int _start;
    private int _count;

    public SampleHistory(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        _buffer = new double[capacity];
    }

    public int Capacity => _buffer.Length;
    public int Count => _count;

    public void Add(double value)
    {
        int index = (_start + _count) % _buffer.Length;
        _buffer[index] = value;
        if (_count < _buffer.Length) _count++;
        else _start = (_start + 1) % _buffer.Length;
    }

    /// <summary>古い順の配列を返す（呼ぶたびに新しい配列）。</summary>
    public double[] ToArray()
    {
        var result = new double[_count];
        for (int i = 0; i < _count; i++) result[i] = _buffer[(_start + i) % _buffer.Length];
        return result;
    }

    /// <summary>いちばん新しい値。まだ無ければ null。</summary>
    public double? Latest => _count == 0 ? null : _buffer[(_start + _count - 1) % _buffer.Length];
}
