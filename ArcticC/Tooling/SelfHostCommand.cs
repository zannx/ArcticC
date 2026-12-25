using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ArcticC.Tooling;

internal static class SelfHostCommand
{
    internal static int Run(ReadOnlySpan<string> arguments, TextWriter error)
    {
        if (OperatingSystem.IsBrowser() || !(OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
            || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            error.WriteLine("The self-hosted compiler requires x64 Windows or Linux.");
            return 2;
        }

        string name = OperatingSystem.IsWindows() ? "arcticc2.exe" : "arcticc2";
        string target = OperatingSystem.IsWindows() ? "windows-x64" : "linux-x64";
        DirectoryInfo? temporary = null;
        try
        {
            // Prefer a packaged compiler. Source builds may instead place a
            // trusted binary right beside the CLI. Never search PATH or a project.
            string executable = Path.Combine(AppContext.BaseDirectory, name);
            using Stream? resource = typeof(SelfHostCommand).Assembly
                .GetManifestResourceStream("ArcticC.SelfHost." + target);
            if (resource != null)
            {
                temporary = Directory.CreateTempSubdirectory("arcticc-selfhost-");
                executable = Path.Combine(temporary.FullName, name);
                using (var file = new FileStream(executable, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    resource.CopyTo(file);
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
            else if (!File.Exists(executable))
            {
                error.WriteLine($"This CLI has no bundled self-hosted compiler. Install the full ArcticC package or place {name} beside the CLI.");
                return 2;
            }

            // Inherit stdin, stdout and stderr. A compiler with no arguments
            // reads source through EOF and writes an executable to stdout.
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            foreach (string argument in arguments)
                start.ArgumentList.Add(argument);
            using var child = Process.Start(start) ?? throw new IOException("Could not start the self-hosted compiler.");
            child.WaitForExit();
            return child.ExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            error.WriteLine($"Unable to run the self-hosted compiler. {ex.Message}");
            return 2;
        }
        finally
        {
            if (temporary != null)
            {
                try
                {
                    File.Delete(Path.Combine(temporary.FullName, name));
                    temporary.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    error.WriteLine($"Unable to remove the temporary compiler. {ex.Message}");
                }
            }
        }
    }
}
