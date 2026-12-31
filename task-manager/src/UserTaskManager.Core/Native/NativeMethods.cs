using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace UserTaskManager.Core.Native;

/// <summary>
/// 使う Win32 API の宣言。どれも一般ユーザー権限で呼べるものだけを使う。
/// （SeDebugPrivilege などの特権は使わない）
/// </summary>
internal static class NativeMethods
{
    // ---- プロセスのアクセス権 ----
    public const uint PROCESS_TERMINATE = 0x0001;
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint SYNCHRONIZE = 0x00100000;

    // ---- トークンのアクセス権 ----
    public const uint TOKEN_QUERY = 0x0008;

    // ---- エラーコード ----
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_INVALID_PARAMETER = 87;

    // ---- TOKEN_INFORMATION_CLASS ----
    public const int TokenUser = 1;
    public const int TokenElevation = 20;

    // ---- PROCESS_INFORMATION_CLASS ----
    public const int ProcessProtectionLevelInfo = 7;
    public const uint PROTECTION_LEVEL_NONE = 0xFFFFFFFE;

    public const uint WAIT_OBJECT_0 = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern SafeProcessHandle OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetProcessTimes(SafeProcessHandle hProcess,
        out long lpCreationTime, out long lpExitTime, out long lpKernelTime, out long lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryFullProcessImageName(SafeProcessHandle hProcess, int dwFlags,
        [Out] char[] lpExeName, ref int lpdwSize);

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_MEMORY_COUNTERS_EX
    {
        public int cb;
        public int PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    // Windows 7 以降は kernel32 に K32 版がある。PROCESS_QUERY_LIMITED_INFORMATION で呼べる（8.1 以降）。
    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "K32GetProcessMemoryInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetProcessMemoryInfo(SafeProcessHandle hProcess,
        out PROCESS_MEMORY_COUNTERS_EX counters, int cb);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenProcessToken(SafeProcessHandle processHandle, uint desiredAccess,
        out SafeAccessTokenHandle tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetTokenInformation(SafeAccessTokenHandle tokenHandle, int tokenInformationClass,
        IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_PROTECTION_LEVEL_INFORMATION
    {
        public uint ProtectionLevel;
    }

    // Windows 8 以降
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetProcessInformation(SafeProcessHandle hProcess, int processInformationClass,
        out PROCESS_PROTECTION_LEVEL_INFORMATION processInformation, int processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TerminateProcess(SafeProcessHandle hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(SafeProcessHandle hHandle, uint dwMilliseconds);

    // ---- PC 全体の CPU・メモリ（どちらも一般ユーザーで呼べる） ----
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemTimes(out long lpIdleTime, out long lpKernelTime, out long lpUserTime);

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public int dwLength;
        public int dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    // ---- WTS（トークンが読めないときの所有者の補助情報） ----
    [StructLayout(LayoutKind.Sequential)]
    public struct WTS_PROCESS_INFO
    {
        public int SessionId;
        public int ProcessId;
        public IntPtr pProcessName;
        public IntPtr pUserSid;
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSEnumerateProcessesW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTSEnumerateProcesses(IntPtr hServer, int reserved, int version,
        out IntPtr ppProcessInfo, out int pCount);

    [DllImport("wtsapi32.dll")]
    public static extern void WTSFreeMemory(IntPtr pMemory);

    public static readonly IntPtr WTS_CURRENT_SERVER_HANDLE = IntPtr.Zero;
}
