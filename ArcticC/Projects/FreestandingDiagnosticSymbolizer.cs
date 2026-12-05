using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ArcticC.Projects;

internal static class FreestandingDiagnosticSymbolizer
{
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);
    private const int MaximumOutputChars = 16 * 1024;
    internal sealed record Position(string Path, int Line, string? Function);

    internal static async Task<Position> ResolveAsync(string symbols, uint address, CancellationToken token, string? explicitTool)
    {
        token.ThrowIfCancellationRequested();
        string tool = ResolveTool(explicitTool);
        var start = new ProcessStartInfo(tool)
        {
            WorkingDirectory = Path.GetDirectoryName(tool)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in new[] { "-b", "elf32-i386", "-f", "-e", symbols, FormattableString.Invariant($"0x{address:x8}") })
            start.ArgumentList.Add(argument);
        start.Environment["LC_ALL"] = "C";
        start.Environment.Remove("DEBUGINFOD_URLS");

        using Process process = Process.Start(start) ?? throw new IOException("Could not start GNU addr2line.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(LookupTimeout);
        Task<string> output = ReadBoundedAsync(process.StandardOutput, limit.Token);
        Task<string> errors = ReadBoundedAsync(process.StandardError, limit.Token);
        Task wait = process.WaitForExitAsync(limit.Token);
        string stdout;
        try
        {
            await Task.WhenAll(output, errors, wait).ConfigureAwait(false);
            stdout = await output.ConfigureAwait(false);
            if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(await errors.ConfigureAwait(false)))
                throw new InvalidDataException("GNU addr2line could not read the verified kernel symbols.");
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("GNU addr2line did not report a source location in time.", exception);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }

        string[] lines = stdout.TrimEnd('\r', '\n').Split('\n');
        if (lines.Length != 2)
            throw Unmapped();
        string function = lines[0].TrimEnd('\r');
        string location = lines[1].TrimEnd('\r');
        int separator = location.LastIndexOf(':');
        if (separator <= 0 || location.StartsWith("??", StringComparison.Ordinal))
            throw Unmapped();
        ReadOnlySpan<char> lineNumber = location.AsSpan(separator + 1);
        int decoration = lineNumber.IndexOf(' ');
        if (decoration >= 0)
            lineNumber = lineNumber[..decoration];
        if (!int.TryParse(lineNumber, NumberStyles.None, CultureInfo.InvariantCulture, out int sourceLine) || sourceLine <= 0)
            throw Unmapped();
        return new(location[..separator], sourceLine, function is "??" or "" ? null : function);
    }

    private static string ResolveTool(string? explicitTool)
    {
        string? configured = explicitTool ?? Environment.GetEnvironmentVariable("ARCTICC_ADDR2LINE");
        if (configured is not null)
        {
            if (!Path.IsPathFullyQualified(configured) || !File.Exists(configured))
                throw new FileNotFoundException("ARCTICC_ADDR2LINE must name an installed local GNU addr2line executable.", configured);
            return Path.GetFullPath(configured);
        }

        bool windows = OperatingSystem.IsWindows();
        string tool = windows ? "addr2line.exe" : "addr2line";
        string searchPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            string path = Path.Combine(directory, tool);
            if (File.Exists(path))
                return path;
        }
        if (windows)
        {
            string drive = Path.GetPathRoot(Environment.SystemDirectory)!;
            foreach (string environment in new[] { "ucrt64", "mingw64", "mingw32" })
            {
                string path = Path.Combine(drive, "msys64", environment, "bin", tool);
                if (File.Exists(path))
                    return path;
            }
        }
        throw new FileNotFoundException("GNU addr2line was not found. Install the GCC binutils, or set ARCTICC_ADDR2LINE to its full path.");
    }

    private static async Task<string> ReadBoundedAsync(StreamReader stream, CancellationToken token)
    {
        var buffer = new char[2048];
        var received = new StringBuilder();
        while (true)
        {
            int count = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0)
                return received.ToString();
            if (count > MaximumOutputChars - received.Length)
                throw new InvalidDataException("GNU addr2line returned too much output.");
            received.Append(buffer, 0, count);
        }
    }

    private static InvalidDataException Unmapped() => new("GNU addr2line did not find an exact source position for this guest exception.");
}
