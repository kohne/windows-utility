namespace HibernateSwitch.Core;

/// <summary>「読めた値」と「読めなかった」を区別するための入れ物。</summary>
public readonly record struct Probe<T>
{
    private readonly T _value;

    private Probe(bool ok, T value, string? error)
    {
        Ok = ok;
        _value = value;
        Error = error;
    }

    public bool Ok { get; }
    public string? Error { get; }

    public T Value => Ok ? _value : throw new InvalidOperationException("値を読み取れていません: " + Error);

    public T ValueOr(T fallback) => Ok ? _value : fallback;

    public static Probe<T> Of(T value) => new(true, value, null);
    public static Probe<T> Fail(string error) => new(false, default!, error);
}

public static class Probe
{
    public static Probe<T> Of<T>(T value) => Probe<T>.Of(value);

    /// <summary>読み取り中の例外を「読めなかった」に変える。</summary>
    public static Probe<T> Try<T>(Func<T> read)
    {
        try
        {
            return Probe<T>.Of(read());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Probe<T>.Fail(ex.Message);
        }
    }
}
