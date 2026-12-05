using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed record IdeTestResult(bool Passed, string Output, SourceSpan? FailureSpan, string? FailureMessage);

internal static class IdeTestRunner
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private const int LogLimit = 16_384;
    private const int MessageLimit = 4_096;
    private const int ResponseLimit = 384 * 1024;
    private const string TruncatedNotice = "\n[Izpis je skrajšan.]\n";

    internal static async Task<IdeTestResult> RunAsync(string projectRoot, string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Process process = Process.Start(CreateStartInfo(projectRoot, path))
            ?? throw new InvalidOperationException("Izvajalnika testov ArcticC ni bilo mogoče zagnati.");
        using CancellationTokenRegistration stop = cancellationToken.Register(() => StopProcess(process));
        try
        {
            process.StandardInput.Close();
            Task<(string Text, bool Truncated)> response = ReadOutput(process.StandardOutput, ResponseLimit, cancellationToken);
            Task<(string Text, bool Truncated)> errors = ReadOutput(process.StandardError, LogLimit, cancellationToken);
            await Task.WhenAll(process.WaitForExitAsync(cancellationToken), response, errors).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            (string stderr, bool errorsTruncated) = await errors.ConfigureAwait(false);
            if (errorsTruncated)
                stderr += TruncatedNotice;
            (string json, bool responseTruncated) = await response.ConfigureAwait(false);
            if (process.ExitCode == 0 && !responseTruncated)
            {
                try
                {
                    if (JsonSerializer.Deserialize<IdeTestResult>(json) is { Output: not null } result)
                        return result;
                }
                catch (JsonException)
                {
                    // Report an invalid worker response as a failed test and continue.
                }
            }

            string message = process.ExitCode != 0
                ? $"Izvajalnik testa se je končal s kodo {process.ExitCode}."
                : "Izvajalnik testa ni vrnil veljavnega rezultata.";
            return new IdeTestResult(false, stderr, null, message);
        }
        catch
        {
            StopProcess(process);
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch (TimeoutException exception) { throw new IOException("Izvajalnika testa ni bilo mogoče ustaviti.", exception); }
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    internal static int RunWorker(string path)
    {
        using var output = new BoundedLogWriter();
        SourceSpan? failureSpan = null;
        string? failure = null;
        try
        {
            string source = File.ReadAllText(path);
            IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize(source, path));
            new Interpreter(output, TextReader.Null, output, []).Execute(program, path);
        }
        catch (LanguageException exception)
        {
            failureSpan = exception.Span with { FilePath = exception.Span.FilePath ?? path };
            failure = exception.Message;
        }
        catch (Exception exception)
        {
            failure = exception.Message;
        }

        if (failure is { Length: > MessageLimit })
            failure = failure[..MessageLimit] + "…";

        using Stream response = Console.OpenStandardOutput();
        JsonSerializer.Serialize(response, new IdeTestResult(failure is null, output.CapturedText, failureSpan, failure));
        return 0;
    }

    private static ProcessStartInfo CreateStartInfo(string projectRoot, string testPath)
    {
        string executable = Environment.ProcessPath ??
            throw new InvalidOperationException("Izvršne datoteke ArcticC IDE ni bilo mogoče najti.");
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = projectRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            startInfo.ArgumentList.Add(typeof(IdeTestRunner).Assembly.Location);
        startInfo.ArgumentList.Add("--test-worker");
        startInfo.ArgumentList.Add(testPath);
        return startInfo;
    }

    private static async Task<(string Text, bool Truncated)> ReadOutput(StreamReader reader, int limit, CancellationToken cancellationToken)
    {
        var result = new StringBuilder();
        var buffer = new char[2048];
        bool truncated = false;
        while (true)
        {
            int count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count == 0)
                return (result.ToString(), truncated);

            int take = Math.Min(count, limit - result.Length);
            result.Append(buffer, 0, take);
            truncated |= count > take;
        }
    }

    private static void StopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception)
        {
            try { process.Kill(); }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception) { }
        }
    }

    private sealed class BoundedLogWriter : TextWriter
    {
        private readonly StringBuilder text = new();
        private bool truncated;

        public override Encoding Encoding => Utf8;
        public override IFormatProvider FormatProvider => CultureInfo.InvariantCulture;
        internal string CapturedText => truncated ? text.ToString() + TruncatedNotice : text.ToString();

        public override void Write(char value)
        {
            if (text.Length < LogLimit)
                text.Append(value);
            else
                truncated = true;
        }

        public override void Write(string? value) => Write(value.AsSpan());

        public override void Write(ReadOnlySpan<char> buffer)
        {
            int take = Math.Min(buffer.Length, LogLimit - text.Length);
            text.Append(buffer[..take]);
            truncated |= buffer.Length > take;
        }
    }
}
