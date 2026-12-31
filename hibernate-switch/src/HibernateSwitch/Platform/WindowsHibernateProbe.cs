using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using HibernateSwitch.Core;
using Microsoft.Win32;

namespace HibernateSwitch.Platform;

/// <summary>Windows から状態を読む。すべて読み取りだけで、管理者権限は要らない前提。</summary>
public sealed class WindowsHibernateProbe : IHibernateProbe
{
    private const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";
    private const string SessionPowerKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";
    private const string SystemPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\System";
    private const string PowerPolicyKey = @"SOFTWARE\Policies\Microsoft\Power\PowerSettings";
    private const string MdmPowerKey = @"SOFTWARE\Microsoft\PolicyManager\current\device\Power";
    private const int MaxDisks = 32;

    private static readonly Guid SleepGroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid HibernateIdle = new("9d7815a6-7ee4-497e-8888-515a05f02364");
    private static readonly Guid HybridSleep = new("94ac6d29-73ce-41a6-809f-6363ba21b47e");
    private static readonly Guid ButtonGroup = new("4f971e89-eebd-4455-a8de-9e59040e7347");
    private static readonly Guid PowerButton = new("7648efa3-dd9c-4e3e-b566-50f929386280");
    private static readonly Guid SleepButton = new("96996bc0-ad50-47ec-923b-6f41874dd9eb");
    private static readonly Guid Lid = new("5ca83367-6e45-459f-a27b-476b1d01c936");
    private static readonly Guid BatteryGroup = new("e73a048d-bf27-4f12-9731-8b2076e8891f");
    private static readonly Guid CriticalBattery = new("637ea02f-bbcb-4015-8e2c-a1c7b9c0b546");
    private static readonly Guid LowBattery = new("d8742dcb-3e6a-4b3c-b3fe-374623cdcf06");

    public HibernateFacts Read()
    {
        var scheme = Probe.Try(ReadActiveScheme);
        var drive = Probe.Try(() => new DriveInfo(SystemDriveRoot));

        return new HibernateFacts
        {
            Capabilities = Probe.Try(ReadCapabilities),
            FastStartupLocal = ReadDword(SessionPowerKey, "HiberbootEnabled"),
            FastStartupPolicy = ReadDword(SystemPolicyKey, "HiberbootEnabled"),
            MdmAllowHibernate = ReadDword(MdmPowerKey, "AllowHibernate"),
            HiberFileSizePercent = ReadDword(PowerKey, "HiberFileSizePercent"),
            HiberFileTypeRegistry = ReadDword(PowerKey, "HiberFileType"),
            CriticalBatteryAction = ReadPlan(scheme, BatteryGroup, CriticalBattery),
            LowBatteryAction = ReadPlan(scheme, BatteryGroup, LowBattery),
            LidAction = ReadPlan(scheme, ButtonGroup, Lid),
            PowerButtonAction = ReadPlan(scheme, ButtonGroup, PowerButton),
            SleepButtonAction = ReadPlan(scheme, ButtonGroup, SleepButton),
            HybridSleep = ReadPlan(scheme, SleepGroup, HybridSleep),
            HibernateIdleSeconds = ReadPlan(scheme, SleepGroup, HibernateIdle),
            PhysicalMemoryBytes = Probe.Try(ReadPhysicalMemory),
            SystemDriveFreeBytes = Probe.Try(() => drive.Value.TotalFreeSpace),
            SystemDriveTotalBytes = Probe.Try(() => drive.Value.TotalSize),
            HiberFileBytes = Probe.Try(ReadHiberFileSize),
            OtherSystems = Probe.Try(FindOtherSystems),
        };
    }

    public string? ReadPowercfgReport()
    {
        try
        {
            return Powercfg.Run("/a").Output;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException)
        {
            return null;
        }
    }

    private static string SystemDriveRoot =>
        Path.GetPathRoot(Environment.SystemDirectory) ?? throw new IOException("システム ドライブが分かりません。");

    private static PowerCapabilities ReadCapabilities()
    {
        // 将来の Windows で構造体が伸びても安全なように、余裕を持たせる。
        var buffer = new byte[PowerCapabilities.NativeSize * 4];
        if (!NativeMethods.GetPwrCapabilities(buffer))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return PowerCapabilities.Parse(buffer);
    }

    private static Guid ReadActiveScheme()
    {
        var error = NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out var pointer);
        if (error != 0)
        {
            throw new Win32Exception((int)error);
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            NativeMethods.LocalFree(pointer);
        }
    }

    private static PlanValue ReadPlan(Probe<Guid> scheme, Guid group, Guid setting) =>
        new(ReadPlanValue(scheme, group, setting, ac: true), ReadPlanValue(scheme, group, setting, ac: false));

    private static Probe<uint> ReadPlanValue(Probe<Guid> scheme, Guid group, Guid setting, bool ac)
    {
        // グループ ポリシーで決められている値が、電源プランの値より優先される。
        var policy = ReadDword($@"{PowerPolicyKey}\{setting:D}", ac ? "ACSettingIndex" : "DCSettingIndex");
        if (policy is { Ok: true, Value: { } forced })
        {
            return Probe.Of(unchecked((uint)forced));
        }

        return Probe.Try(() =>
        {
            var plan = scheme.Value;
            var error = ac
                ? NativeMethods.PowerReadACValueIndex(IntPtr.Zero, plan, group, setting, out var value)
                : NativeMethods.PowerReadDCValueIndex(IntPtr.Zero, plan, group, setting, out value);
            return error == 0 ? value : throw new Win32Exception((int)error);
        });
    }

    /// <summary>キーや値がないときは「未設定」（null）、読めないときは失敗にする。</summary>
    private static Probe<int?> ReadDword(string subKey, string name) => Probe.Try<int?>(() =>
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(subKey);
        return key?.GetValue(name) switch
        {
            null => null,
            int value => value,
            _ => throw new InvalidDataException($"{name} の型が想定と違います。"),
        };
    });

    private static ulong ReadPhysicalMemory()
    {
        var status = new NativeMethods.MemoryStatusEx { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        return NativeMethods.GlobalMemoryStatusEx(ref status)
            ? status.TotalPhys
            : throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static long? ReadHiberFileSize()
    {
        // ファイル自体は開けないので、フォルダーの一覧に載っている大きさを読む。
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        return new DirectoryInfo(SystemDriveRoot)
            .EnumerateFiles("hiberfil.sys", options)
            .Select(f => (long?)f.Length)
            .FirstOrDefault();
    }

    private static OtherSystems FindOtherSystems()
    {
        var windows = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.RootDirectory.FullName)
            .Where(r => !string.Equals(r, SystemDriveRoot, StringComparison.OrdinalIgnoreCase))
            .Where(r => File.Exists(Path.Combine(r, "Windows", "System32", "ntoskrnl.exe")))
            .Select(r => r.TrimEnd('\\'))
            .ToList();

        var linux = false;
        var read = 0;
        Exception? failure = null;
        for (var i = 0; i < MaxDisks; i++)
        {
            try
            {
                if (ReadDiskLayout(i) is not { } layout)
                {
                    continue;
                }

                read++;
                linux |= DiskLayout.CountLinuxPartitions(layout) > 0;
            }
            catch (Exception ex) when (ex is Win32Exception or ArgumentException)
            {
                failure = ex;
            }
        }

        // 見つかったものがあれば知らせる。見つからず、読めないディスクがあったなら「調べられなかった」。
        var result = new OtherSystems(linux, windows);
        if (!result.Any && (failure is not null || read == 0))
        {
            throw new IOException("ディスクの構成を読み取れませんでした。", failure);
        }

        return result;
    }

    /// <summary>パーティションの一覧だけを読む。中身を読む権限は求めない。ディスクがなければ null。</summary>
    private static byte[]? ReadDiskLayout(int number)
    {
        using var disk = NativeMethods.CreateFileW(
            $@"\\.\PhysicalDrive{number}", 0, NativeMethods.FileShareReadWrite, IntPtr.Zero,
            NativeMethods.OpenExisting, 0, IntPtr.Zero);
        if (disk.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            return error == NativeMethods.ErrorFileNotFound ? null : throw new Win32Exception(error);
        }

        var buffer = new byte[64 * 1024];
        if (!NativeMethods.DeviceIoControl(
                disk, NativeMethods.IoctlDiskGetDriveLayoutEx, IntPtr.Zero, 0,
                buffer, buffer.Length, out var length, IntPtr.Zero))
        {
            // カードの入っていないカード リーダーは、ディスクがないのと同じに扱う。
            var error = Marshal.GetLastWin32Error();
            return error is NativeMethods.ErrorNotReady or NativeMethods.ErrorNoMediaInDrive
                ? null
                : throw new Win32Exception(error);
        }

        return buffer[..length];
    }
}
