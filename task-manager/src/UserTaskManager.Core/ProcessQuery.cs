using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static UserTaskManager.Core.Native.NativeMethods;

namespace UserTaskManager.Core;

/// <summary>
/// プロセスの一覧取得と終了。管理者権限や特権は使わない。
/// 一般ユーザーでも開ける PROCESS_QUERY_LIMITED_INFORMATION だけで情報を集める。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessQuery
{
    private readonly string _currentUserSid;
    private readonly int _selfPid = Environment.ProcessId;
    private readonly Dictionary<string, string> _accountNames = new();

    public ProcessQuery()
    {
        using var identity = WindowsIdentity.GetCurrent();
        _currentUserSid = identity.User?.Value ?? string.Empty;
    }

    public string CurrentUserSid => _currentUserSid;

    /// <summary>すべてのプロセスを列挙し、所有者・CPU 時間・メモリなどを集める。</summary>
    public List<ProcessInfo> GetProcesses()
    {
        var wtsOwners = TryGetOwnersFromWts();
        var list = new List<ProcessInfo>();

        Process[] processes = Process.GetProcesses();
        try
        {
            foreach (var p in processes)
            {
                int pid;
                string name;
                int session;
                try
                {
                    pid = p.Id;
                    name = p.ProcessName;
                    session = p.SessionId;
                }
                catch (InvalidOperationException)
                {
                    continue; // 列挙の直後に終了した
                }

                // System Idle Process(0) と System(4) は誰のものでもなく、終了もできないので出さない
                if (pid is 0 or 4) continue;

                list.Add(Query(pid, name, session, wtsOwners));
            }
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
        return list;
    }

    private ProcessInfo Query(int pid, string fallbackName, int sessionId, IReadOnlyDictionary<int, string> wtsOwners)
    {
        long creation = 0, cpu = -1, privateBytes = -1, workingSet = -1;
        string? path = null;
        string? ownerSid = null;
        bool? elevated = null;
        bool isProtected = false;

        using (var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid))
        {
            if (!h.IsInvalid)
            {
                if (GetProcessTimes(h, out creation, out _, out var kernel, out var user))
                {
                    cpu = kernel + user;
                }
                else
                {
                    creation = 0;
                }

                path = TryGetImagePath(h);

                var mem = new PROCESS_MEMORY_COUNTERS_EX { cb = Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX>() };
                if (GetProcessMemoryInfo(h, out mem, mem.cb))
                {
                    privateBytes = (long)mem.PrivateUsage;
                    workingSet = (long)mem.WorkingSetSize;
                }

                if (GetProcessInformation(h, ProcessProtectionLevelInfo, out var prot,
                        Marshal.SizeOf<PROCESS_PROTECTION_LEVEL_INFORMATION>()))
                {
                    isProtected = prot.ProtectionLevel != PROTECTION_LEVEL_NONE;
                }

                (ownerSid, elevated) = TryReadToken(h);
            }
        }

        // トークンが読めなかったときは WTS の情報で所有者を補う
        if (ownerSid is null && wtsOwners.TryGetValue(pid, out var wtsSid))
        {
            ownerSid = wtsSid;
        }

        bool isCurrentUser = ownerSid is not null &&
                             string.Equals(ownerSid, _currentUserSid, StringComparison.OrdinalIgnoreCase);

        ProcessAccess access;
        if (pid == _selfPid)
        {
            access = ProcessAccess.Self;
        }
        else if (CanOpenForTerminate(pid))
        {
            // 自分のプロセスでなくても、権限が付いていれば終了できることがある（例: 共有のサービスなど）
            access = isCurrentUser ? ProcessAccess.CanTerminate
                : ownerSid is null ? ProcessAccess.CanTerminate
                : ProcessAccess.OtherUser;
        }
        else if (!isCurrentUser && ownerSid is not null)
        {
            access = ProcessAccess.OtherUser;
        }
        else if (isProtected)
        {
            access = ProcessAccess.Protected;
        }
        else if (elevated == true || (isCurrentUser && elevated is null))
        {
            // 昇格済みのトークン、または自分のプロセスなのにトークンも終了権限も取れない
            // （ほぼ「管理者として実行」されたもの）
            access = ProcessAccess.Elevated;
        }
        else
        {
            access = ProcessAccess.Denied;
        }

        string name = path is not null ? System.IO.Path.GetFileName(path) : fallbackName + ".exe";

        return new ProcessInfo
        {
            Pid = pid,
            CreationTime = creation,
            Name = name,
            Path = path,
            SessionId = sessionId,
            OwnerSid = ownerSid,
            IsCurrentUser = isCurrentUser,
            Access = access,
            PrivateBytes = privateBytes,
            WorkingSet = workingSet,
            TotalCpuTime = cpu,
        };
    }

    private static bool CanOpenForTerminate(int pid)
    {
        using var h = OpenProcess(PROCESS_TERMINATE, false, pid);
        return !h.IsInvalid;
    }

    private static string? TryGetImagePath(SafeProcessHandle h)
    {
        var buffer = new char[1024];
        int size = buffer.Length;
        if (QueryFullProcessImageName(h, 0, buffer, ref size))
        {
            return new string(buffer, 0, size);
        }
        if (Marshal.GetLastWin32Error() == 122 /* ERROR_INSUFFICIENT_BUFFER */)
        {
            buffer = new char[32768];
            size = buffer.Length;
            if (QueryFullProcessImageName(h, 0, buffer, ref size))
            {
                return new string(buffer, 0, size);
            }
        }
        return null;
    }

    private static (string? Sid, bool? Elevated) TryReadToken(SafeProcessHandle h)
    {
        if (!OpenProcessToken(h, TOKEN_QUERY, out var token))
        {
            return (null, null);
        }
        using (token)
        {
            string? sid = null;
            bool? elevated = null;

            GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out int needed);
            if (needed > 0)
            {
                IntPtr buf = Marshal.AllocHGlobal(needed);
                try
                {
                    if (GetTokenInformation(token, TokenUser, buf, needed, out _))
                    {
                        // TOKEN_USER の先頭は SID_AND_ATTRIBUTES.Sid（PSID）
                        IntPtr pSid = Marshal.ReadIntPtr(buf);
                        sid = new SecurityIdentifier(pSid).Value;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }

            IntPtr elev = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                if (GetTokenInformation(token, TokenElevation, elev, sizeof(int), out _))
                {
                    elevated = Marshal.ReadInt32(elev) != 0;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(elev);
            }

            return (sid, elevated);
        }
    }

    /// <summary>
    /// WTSEnumerateProcesses で PID → 所有者 SID の対応を取る。
    /// トークンが開けないプロセス（管理者として実行中のものなど）の所有者を補うために使う。
    /// 失敗しても空を返すだけ。
    /// </summary>
    private static Dictionary<int, string> TryGetOwnersFromWts()
    {
        var map = new Dictionary<int, string>();
        if (!WTSEnumerateProcesses(WTS_CURRENT_SERVER_HANDLE, 0, 1, out var info, out int count))
        {
            return map;
        }
        try
        {
            int size = Marshal.SizeOf<WTS_PROCESS_INFO>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<WTS_PROCESS_INFO>(info + i * size);
                if (item.pUserSid != IntPtr.Zero)
                {
                    try
                    {
                        map[item.ProcessId] = new SecurityIdentifier(item.pUserSid).Value;
                    }
                    catch (ArgumentException)
                    {
                        // 壊れた SID は無視
                    }
                }
            }
        }
        finally
        {
            WTSFreeMemory(info);
        }
        return map;
    }

    /// <summary>SID を「ドメイン\ユーザー」の形にする。結果はキャッシュする。</summary>
    public string GetAccountName(string? sid)
    {
        if (sid is null) return "不明";
        lock (_accountNames)
        {
            if (_accountNames.TryGetValue(sid, out var cached)) return cached;
        }
        string name;
        try
        {
            name = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            name = sid;
        }
        lock (_accountNames)
        {
            _accountNames[sid] = name;
        }
        return name;
    }

    /// <summary>
    /// プロセスを強制終了する（TerminateProcess）。
    /// PID の使い回しで別のプロセスを終了しないよう、開始時刻が一致するときだけ終了する。
    /// </summary>
    public static TerminateResult Terminate(ProcessKey key, int waitMilliseconds = 3000)
    {
        using var h = OpenProcess(PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, key.Pid);
        if (h.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            return err switch
            {
                ERROR_INVALID_PARAMETER => new TerminateResult(TerminateStatus.AlreadyExited, err),
                ERROR_ACCESS_DENIED => new TerminateResult(TerminateStatus.AccessDenied, err),
                _ => new TerminateResult(TerminateStatus.Failed, err),
            };
        }

        if (key.CreationTime != 0 &&
            GetProcessTimes(h, out var creation, out _, out _, out _) &&
            creation != key.CreationTime)
        {
            return new TerminateResult(TerminateStatus.PidReused);
        }

        if (!TerminateProcess(h, 1))
        {
            int err = Marshal.GetLastWin32Error();
            return err == ERROR_ACCESS_DENIED
                ? new TerminateResult(TerminateStatus.AccessDenied, err)
                : new TerminateResult(TerminateStatus.Failed, err);
        }

        // 終了が反映されるまで少し待つ（すぐに一覧を更新したときに残って見えないように）
        WaitForSingleObject(h, (uint)Math.Max(0, waitMilliseconds));
        return new TerminateResult(TerminateStatus.Terminated);
    }
}
