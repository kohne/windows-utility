namespace UserTaskManager.Core;

public enum TerminateStatus
{
    Terminated,
    AlreadyExited,
    /// <summary>同じ PID が別のプロセスに使い回されていたので何もしなかった。</summary>
    PidReused,
    AccessDenied,
    Failed,
}

public sealed record TerminateResult(TerminateStatus Status, int Win32Error = 0)
{
    public bool Succeeded => Status is TerminateStatus.Terminated or TerminateStatus.AlreadyExited;
}
