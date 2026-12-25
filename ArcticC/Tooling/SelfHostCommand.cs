using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ArcticC.Tooling;

internal static class SelfHostCommand
{
    private static string Platform => OperatingSystem.IsWindows() ? "windows-x64" : "linux-x64";
    private static string Name => Executable("arcticc");
    private static string Executable(string stem) => OperatingSystem.IsWindows() ? stem + ".exe" : stem;
    private static string Resource(string asset) => $"ArcticC.{asset}.{Platform}";

    // Never search PATH, a project or the CLI's own location for the worker.
    // On Windows a lookup beside the host would recursively launch ArcticC.exe.
    private static string Standalone(string name) => Path.Combine(AppContext.BaseDirectory, "native", name);

    private static bool Available(string asset, string stem) =>
        typeof(SelfHostCommand).Assembly.GetManifestResourceInfo(Resource(asset)) is not null ||
        File.Exists(Standalone(Executable(stem)));

    internal static bool HasHostedCompiler => Available("Lower", "lower") && Available("Host", "host");

    internal static byte[] LowerFingerprint()
    {
        using Stream lower = typeof(SelfHostCommand).Assembly.GetManifestResourceStream(Resource("Lower"))
            ?? File.OpenRead(Standalone(Executable("lower")));
        return System.Security.Cryptography.SHA256.HashData(lower);
    }

    internal static Stream OpenRuntime(bool needsHttpOrCrypto)
    {
        bool basic = OperatingSystem.IsLinux() && !needsHttpOrCrypto && Available("HostBasic", "host-basic");
        return typeof(SelfHostCommand).Assembly.GetManifestResourceStream(Resource(basic ? "HostBasic" : "Host"))
            ?? File.OpenRead(Standalone(Executable(basic ? "host-basic" : "host")));
    }

    internal static string? UnavailableReason()
    {
        if (OperatingSystem.IsBrowser() || !(OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
            || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return "The self-hosted compiler requires x64 Windows or Linux.";
        return Available("SelfHost", "arcticc")
            ? null : $"This CLI has no bundled self-hosted compiler. Install the full ArcticC package or place native/{Name} beside the CLI.";
    }

    internal static int Run(ReadOnlySpan<string> arguments, TextWriter error)
    {
        if (UnavailableReason() is { } reason)
        {
            error.WriteLine(reason);
            return 2;
        }
        try
        {
            return Invoke(arguments, capture: false, default, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            error.WriteLine($"Unable to run the self-hosted compiler. {ex.Message}");
            return 2;
        }
    }

    // Only the staged output is visible to the worker. The normal compiler
    // publication path checks the image and handles cancellation and replacement.
    internal static int Compile(string source, string staged, CancellationToken cancellationToken, out string diagnostic) =>
        Invoke([source, "-o", staged], capture: true, cancellationToken, out diagnostic);

    internal static int Lower(byte[] tree, Stream image, CancellationToken token, out string diagnostic) =>
        Invoke([], capture: true, token, out diagnostic, tree, image);

    private static int Invoke(ReadOnlySpan<string> arguments, bool capture,
        CancellationToken cancellationToken, out string diagnostic, byte[]? tree = null, Stream? image = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        diagnostic = "";
        string name = tree is null ? Name : Executable("lower");
        DirectoryInfo? temporary = null;
        try
        {
            string executable = Standalone(name);
            using Stream? resource = typeof(SelfHostCommand).Assembly.GetManifestResourceStream(
                Resource(tree is null ? "SelfHost" : "Lower"));
            if (resource != null)
            {
                temporary = Directory.CreateTempSubdirectory("arcticc-selfhost-");
                executable = Path.Combine(temporary.FullName, name);
                using (var file = new FileStream(executable, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    resource.CopyTo(file);
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            // The raw selfhost subcommand inherits the binary standard streams.
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                RedirectStandardError = capture,
                RedirectStandardOutput = capture,
                RedirectStandardInput = tree is not null,
                CreateNoWindow = capture,
            };
            foreach (string argument in arguments)
                start.ArgumentList.Add(argument);
            using var child = Process.Start(start) ?? throw new IOException("Could not start the self-hosted compiler.");
            using var registration = cancellationToken.Register(() =>
            {
                try { child.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            });
            var errors = capture ? child.StandardError.ReadToEndAsync() : null;
            var drain = capture ? child.StandardOutput.BaseStream.CopyToAsync(image ?? Stream.Null) : null;
            // Lowering accepts binary data through a pipe. Drain both outputs
            // concurrently so even very large syntax trees cannot deadlock.
            IOException? inputError = null;
            if (tree is not null)
            {
                try
                {
                    using var input = child.StandardInput.BaseStream;
                    input.Write(tree);
                }
                catch (IOException ex) { inputError = ex; }
            }
            child.WaitForExit();
            drain?.GetAwaiter().GetResult();
            if (errors != null)
                diagnostic = errors.GetAwaiter().GetResult().Trim();
            cancellationToken.ThrowIfCancellationRequested();
            if (child.ExitCode == 0 && inputError is not null)
                throw new IOException("Unable to send the full syntax tree to the compiler.", inputError);
            return child.ExitCode;
        }
        finally
        {
            if (temporary != null)
            {
                File.Delete(Path.Combine(temporary.FullName, name));
                temporary.Delete();
            }
        }
    }
}
