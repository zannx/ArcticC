using System.Runtime.InteropServices;
using ArcticC.Runtime;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Tooling;

// Irreversible kernel policy. Only the dedicated CLI worker may call Apply.
internal static class LinuxRestrictions
{
    private const int NotImplemented = 38, NotSupported = 95;

    internal static void Apply(string root, bool write, bool network)
    {
        if (!OperatingSystem.IsLinux()) return;
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            throw new PlatformNotSupportedException("Linux safe runs require x64 or arm64.");
        if (root != SafeExecutionPolicy.ProjectRoot)
            throw new InvalidOperationException("Missing Linux project boundary.");
        const int setNoNewPrivileges = 38;
        if (Prctl(setNoNewPrivileges, 1, 0, 0, 0) != 0) throw Failure("no_new_privs");

        var project = SafeExecutionPolicy.PinLinuxProject();
        if (project is null)
            Console.Error.WriteLine("Warning: openat2 unavailable. Safe mode cannot pin files or isolate nested mounts.");
        InstallFilter(network);
        RestrictFiles(project, write, network);
    }

    private const ulong WriteFile = 1 << 1, ReadFile = 1 << 2, ReadDirectory = 1 << 3,
        RemoveFile = 1 << 5, MakeDirectory = 1 << 7, MakeFile = 1 << 8;

    private static void RestrictFiles(LinuxProject? project, bool write, bool network)
    {
        const int createRuleset = 444, getVersion = 1, restrictSelf = 446, synchronizeThreads = 1 << 3;
        long abi = Syscall(createRuleset, 0, 0, getVersion);
        if (abi < 0 && Marshal.GetLastPInvokeError() is NotImplemented or NotSupported)
        {
            Console.Error.WriteLine("Warning: Landlock unavailable. Safe mode lacks the kernel filesystem policy.");
            return;
        }
        if (abi < 1) throw Failure("Landlock version check");
        if (abi < 3)
            Console.Error.WriteLine("Warning: this Landlock version cannot restrict file truncation.");
        if (project is null) throw new IOException("Landlock requires a pinned project directory.");

        // ABI 1 defines bits 0..12, ABI 2 adds REFER, ABI 3 TRUNCATE, ABI 5 IOCTL_DEV.
        ulong handled = (1UL << (abi switch { 1 => 13, 2 => 14, 3 or 4 => 15, _ => 16 })) - 1;
        long fd = CreateRuleset(createRuleset, ref handled, sizeof(ulong), 0);
        if (fd < 0) throw Failure("Landlock ruleset");
        using var rules = new SafeFileHandle((nint)fd, ownsHandle: true);
        ulong access = ReadFile | ReadDirectory;
        if (write) access |= MakeFile | WriteFile | RemoveFile | MakeDirectory;
        AddRule(rules, project.Handle, access);

        // The CLR loads libraries lazily. Only the host needs this access.
        // Project operations always use their own root-relative openat2.
        AllowRead(rules, RuntimeEnvironment.GetRuntimeDirectory());
        AllowRead(rules, "/dev/urandom"); // Guid.NewGuid and HTTP request identifiers
        // Initialize the local timezone and OpenSSL before closing off the
        // system's library and configuration directories.
        _ = TimeZoneInfo.Local;
        _ = System.Security.Cryptography.SHA256.HashData(Array.Empty<byte>());
        if (network)
        {
            foreach (string file in new[] { "/etc/hosts", "/etc/resolv.conf", "/etc/nsswitch.conf",
                "/etc/host.conf", "/etc/gai.conf", "/etc/ssl/certs", "/usr/share/ca-certificates",
                "/usr/local/share/ca-certificates", "/etc/pki/tls/certs", "/etc/pki/ca-trust/extracted" })
            {
                if (Path.Exists(file)) AllowRead(rules, file, list: Directory.Exists(file));
            }
        }
        // Before ABI 8, the calling thread and its future children inherit
        // Landlock. Project I/O also uses pinned descriptors on every thread.
        if (Syscall(restrictSelf, (nint)fd, abi >= 8 ? synchronizeThreads : 0, 0) != 0)
            throw Failure("Landlock enforcement");
    }

    private static void AllowRead(SafeFileHandle rules, string path, bool list = false)
    {
        const int pathOnly = 0x200000, closeOnExec = 0x80000;
        using var handle = Open(path, pathOnly | closeOnExec);
        if (handle.IsInvalid) throw Failure("Landlock runtime resource");
        AddRule(rules, handle, list ? ReadFile | ReadDirectory : ReadFile);
    }

    private static void AddRule(SafeFileHandle rules, SafeFileHandle path, ulong access)
    {
        const int addRule = 445, pathBeneath = 1;
        PathRule rule = new() { Access = access, Parent = (int)path.DangerousGetHandle() };
        if (AddRule(addRule, rules, pathBeneath, ref rule, 0) != 0)
            throw Failure("Landlock path rule");
        GC.KeepAlive(path);
    }

    private static void InstallFilter(bool network)
    {
        bool x64 = RuntimeInformation.ProcessArchitecture == Architecture.X64;
        const ushort loadWord = 0x20, equal = 0x15, greaterOrEqual = 0x35, result = 0x06;
        const uint denied = 0x00050001, allowed = 0x7fff0000; // SECCOMP_RET_ERRNO | EPERM, ALLOW
        List<Instruction> filter =
        [
            new(loadWord, 0, 0, 4), // seccomp_data.arch
            new(equal, 1, 0, x64 ? 0xc000003eU : 0xc00000b7U),
            new(result, 0, 0, denied),
            new(loadWord, 0, 0, 0), // seccomp_data.nr
            new(greaterOrEqual, 0, 1, 0x40000000), // reject the separate x32 ABI
            new(result, 0, 0, denied)
        ];
        void Deny(params uint[] numbers)
        {
            foreach (uint number in numbers)
            {
                filter.Add(new(equal, 0, 1, number));
                filter.Add(new(result, 0, 0, denied));
            }
        }
        if (x64) Deny(59, 322); // execve, execveat
        else Deny(221, 281);
        Deny(425, 426, 427); // io_uring_setup, enter and register
        if (!network)
        {
            // socket, socketpair, connect, bind, listen, accept/accept4,
            // sendto/recvfrom, sendmsg/recvmsg, sendmmsg/recvmmsg
            if (x64) Deny(41, 53, 42, 49, 50, 43, 288, 44, 45, 46, 47, 307, 299);
            else Deny(198, 199, 203, 200, 201, 202, 242, 206, 207, 211, 212, 269, 243);
        }
        filter.Add(new(result, 0, 0, allowed));
        var buffer = GCHandle.Alloc(filter.ToArray(), GCHandleType.Pinned);
        try
        {
            const int setFilter = 1, synchronizeThreads = 1;
            FilterProgram program = new() { Length = (ushort)filter.Count, Code = buffer.AddrOfPinnedObject() };
            long status = Seccomp(x64 ? 317 : 277, setFilter, synchronizeThreads, ref program);
            if (status < 0 && Marshal.GetLastPInvokeError() == NotImplemented)
                Console.Error.WriteLine("Warning: seccomp unavailable. Safe mode lacks kernel system call filtering.");
            else if (status < 0) throw Failure("seccomp");
            else if (status > 0) throw new IOException("Could not synchronize seccomp across all threads.");
        }
        finally { buffer.Free(); }
    }

    private static IOException Failure(string step) =>
        new($"Cannot install {step} (Linux error {Marshal.GetLastPInvokeError()}).");

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct PathRule { internal ulong Access; internal int Parent; }
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Instruction(ushort Code, byte True, byte False, uint Value);
    [StructLayout(LayoutKind.Sequential)]
    private struct FilterProgram { internal ushort Length; internal nint Code; }

    [DllImport("libc", EntryPoint = "prctl", SetLastError = true)]
    private static extern int Prctl(int option, nuint value, nuint a, nuint b, nuint c);
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern SafeFileHandle Open(string path, int flags);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern long Syscall(long call, nint first, int second, int third);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern long CreateRuleset(long call, ref ulong mask, nuint size, uint flags);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern long AddRule(long call, SafeFileHandle rules, int type, ref PathRule rule, uint flags);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern long Seccomp(long call, uint command, uint flags, ref FilterProgram program);
}
