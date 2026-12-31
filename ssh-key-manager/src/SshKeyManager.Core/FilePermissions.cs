using System.Security.AccessControl;
using System.Security.Principal;

namespace SshKeyManager.Core;

public enum PermissionState { Ok, TooOpen, Unknown }

/// <summary>
/// 秘密鍵ファイルのアクセス権。OpenSSH は、本人・SYSTEM・Administrators 以外に権限がある鍵を
/// 「UNPROTECTED PRIVATE KEY FILE」として使わないので、同じ基準で調べ、同じ形に直す。
/// </summary>
public static class FilePermissions
{
    public static PermissionState Check(string path)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
                return (File.GetUnixFileMode(path) & (UnixFileMode)0b000_111_111) == 0 ? PermissionState.Ok : PermissionState.TooOpen;

            var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            var allowed = AllowedSids();
            if (security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && !allowed.Contains(owner))
                return PermissionState.TooOpen;
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow && !allowed.Contains((SecurityIdentifier)rule.IdentityReference))
                    return PermissionState.TooOpen;
            return PermissionState.Ok;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SystemException)
        {
            return PermissionState.Unknown;
        }
    }

    /// <summary>本人・SYSTEM・Administrators だけにする。継承は切る。</summary>
    public static void Restrict(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return;
        }
        var file = new FileInfo(path);
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(CurrentUser());
        foreach (var sid in AllowedSids())
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(security);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static SecurityIdentifier CurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new SshManagerException("現在のユーザーを確認できませんでした。");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static HashSet<SecurityIdentifier> AllowedSids() =>
    [
        CurrentUser(),
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
    ];
}
