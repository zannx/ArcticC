using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Tooling;

internal static class WindowsRestrictions
{
    internal static T Run<T>(bool allowWrite, Func<T> body)
    {
        if (!OperatingSystem.IsWindows()) return body();
        RestrictImageLoading();
        using var token = Restrict();
        if (!allowWrite) LowerIntegrity(token);
        return WindowsIdentity.RunImpersonated(token, body);
    }

    // This policy lasts for the whole process. Only call Run inside a dedicated
    // worker, never the IDE or CLI supervisor. Preserve any stricter host flags.
    private static void RestrictImageLoading()
    {
        const int imageLoadPolicy = 10;
        const uint noRemoteImages = 1, noLowIntegrityImages = 2, preferSystem32 = 4;
        if (!GetProcessMitigationPolicy(new nint(-1), imageLoadPolicy, out uint flags, sizeof(uint)))
            throw Failure("read image loading policy");
        flags |= noRemoteImages | noLowIntegrityImages | preferSystem32;
        if (!SetProcessMitigationPolicy(imageLoadPolicy, ref flags, sizeof(uint)))
            throw Failure("restrict image loading");
    }

    private static Win32Exception Failure(string action)
    {
        int code = Marshal.GetLastPInvokeError();
        return new Win32Exception(code, $"Cannot {action} for the Windows worker (error {code}).");
    }

    [SupportedOSPlatform("windows")]
    private static SafeAccessTokenHandle Restrict()
    {
        const uint disableMaxPrivilege = 0x1;
        using var current = WindowsIdentity.GetCurrent(TokenAccessLevels.Duplicate | TokenAccessLevels.Query |
            TokenAccessLevels.Impersonate | TokenAccessLevels.AdjustDefault);
        using var admins = new Sid(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

        // Make the Administrators SID deny-only and remove all privileges except directory traversal.
        if (!CreateRestrictedToken(current.AccessToken, disableMaxPrivilege, 1, ref admins.Entry, 0, 0, 0, 0, out var token))
            throw Failure("restrict the token");
        return token;
    }

    [SupportedOSPlatform("windows")]
    private static void LowerIntegrity(SafeAccessTokenHandle token)
    {
        const int tokenIntegrityLevel = 25;
        const uint seGroupIntegrity = 0x20;
        // Low mandatory level prevents writes to ordinary medium-integrity files.
        using var label = new Sid(new SecurityIdentifier("S-1-16-4096"));
        label.Entry.Attributes = seGroupIntegrity;
        if (!SetTokenInformation(token, tokenIntegrityLevel, ref label.Entry, Marshal.SizeOf<SidAndAttributes>()))
            throw Failure("lower the integrity level");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes { internal nint Sid; internal uint Attributes; }

    [SupportedOSPlatform("windows")]
    private sealed class Sid : IDisposable
    {
        private readonly GCHandle bytes;
        internal SidAndAttributes Entry;

        internal Sid(SecurityIdentifier sid)
        {
            var buffer = new byte[sid.BinaryLength];
            sid.GetBinaryForm(buffer, 0);
            bytes = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            Entry.Sid = bytes.AddrOfPinnedObject();
        }

        public void Dispose() => bytes.Free();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessMitigationPolicy(nint process, int policy, out uint flags, nuint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessMitigationPolicy(int policy, ref uint flags, nuint length);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(SafeAccessTokenHandle existing, uint flags,
        uint disabledCount, ref SidAndAttributes disabled, uint privilegeCount, nint privileges,
        uint restrictedCount, nint restricted, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int type,
        ref SidAndAttributes label, int length);
}
