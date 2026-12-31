namespace UserTaskManager.Core;

/// <summary>プロセスを一意に表すキー。PID は使い回されるので開始時刻と組み合わせる。</summary>
public readonly record struct ProcessKey(int Pid, long CreationTime);

/// <summary>終了できるかどうかの区分。</summary>
public enum ProcessAccess
{
    /// <summary>このアプリから終了できる。</summary>
    CanTerminate,
    /// <summary>このアプリ自身。</summary>
    Self,
    /// <summary>別のユーザーのプロセス。</summary>
    OtherUser,
    /// <summary>自分のプロセスだが「管理者として実行」されている（UAC で昇格済み）。</summary>
    Elevated,
    /// <summary>保護されたプロセス（ウイルス対策ソフトなど）。</summary>
    Protected,
    /// <summary>理由は分からないが終了の権限が得られなかった。</summary>
    Denied,
}

/// <summary>ある時点の 1 プロセスの情報（取得結果）。</summary>
public sealed record ProcessInfo
{
    public required int Pid { get; init; }
    /// <summary>開始時刻（FILETIME, 100ns 単位）。取れなければ 0。</summary>
    public long CreationTime { get; init; }
    public required string Name { get; init; }
    public string? Path { get; init; }
    public int SessionId { get; init; }
    /// <summary>所有者の SID 文字列。分からなければ null。</summary>
    public string? OwnerSid { get; init; }
    public bool IsCurrentUser { get; init; }
    public ProcessAccess Access { get; init; }
    /// <summary>プライベート（コミット）メモリ。バイト。取れなければ -1。</summary>
    public long PrivateBytes { get; init; } = -1;
    /// <summary>ワーキングセット。バイト。取れなければ -1。</summary>
    public long WorkingSet { get; init; } = -1;
    /// <summary>カーネル＋ユーザーの CPU 時間の合計（100ns 単位）。取れなければ -1。</summary>
    public long TotalCpuTime { get; init; } = -1;

    public ProcessKey Key => new(Pid, CreationTime);
}
