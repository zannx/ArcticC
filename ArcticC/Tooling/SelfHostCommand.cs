using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ArcticC.Tooling;

internal static class SelfHostCommand
{
    private static string Name => OperatingSystem.IsWindows() ? "arcticc.exe" : "arcticc";
    private static string Resource => "ArcticC.SelfHost." + (OperatingSystem.IsWindows() ? "windows-x64" : "linux-x64");

    // Never search PATH, a project or the CLI's own location for the worker.
    // On Windows a lookup beside the host would recursively launch ArcticC.exe.
    private static string Standalone => Path.Combine(AppContext.BaseDirectory, "native", Name);

    internal static string? UnavailableReason()
    {
        if (OperatingSystem.IsBrowser() || !(OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
            || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return "The self-hosted compiler requires x64 Windows or Linux.";
        return typeof(SelfHostCommand).Assembly.GetManifestResourceInfo(Resource) is not null || File.Exists(Standalone)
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

    private static int Invoke(ReadOnlySpan<string> arguments, bool capture,
        CancellationToken cancellationToken, out string diagnostic)
    {
        cancellationToken.ThrowIfCancellationRequested();
        diagnostic = "";
        DirectoryInfo? temporary = null;
        try
        {
            string executable = Standalone;
            using Stream? resource = typeof(SelfHostCommand).Assembly.GetManifestResourceStream(Resource);
            if (resource != null)
            {
                temporary = Directory.CreateTempSubdirectory("arcticc-selfhost-");
                executable = Path.Combine(temporary.FullName, Name);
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
            var drain = capture ? child.StandardOutput.BaseStream.CopyToAsync(Stream.Null) : null;
            child.WaitForExit();
            drain?.GetAwaiter().GetResult();
            if (errors != null)
                diagnostic = errors.GetAwaiter().GetResult().Trim();
            cancellationToken.ThrowIfCancellationRequested();
            return child.ExitCode;
        }
        finally
        {
            if (temporary != null)
            {
                File.Delete(Path.Combine(temporary.FullName, Name));
                temporary.Delete();
            }
        }
    }
}
