using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed class EditorRun : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly string _source;
    private readonly string? _sourcePath;
    private readonly string? _workingDirectory;
    private readonly IReadOnlyList<string> _arguments;
    private readonly VisualPreview? _preview;
    private readonly ExecutionLimits? _limits;
    private readonly object _lifetimeGate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource<StreamWriter?> _inputReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _inputGate = new(1);
    private bool _started;
    private bool _disposed;

    internal EditorRun(string source, string? sourcePath, string? workingDirectory = null, IReadOnlyList<string>? arguments = null,
        bool safe = false)
    {
        if (safe) _limits = new ExecutionLimits();
        _source = source;
        _sourcePath = sourcePath is null ? null : Path.GetFullPath(sourcePath);
        _workingDirectory = workingDirectory;
        _arguments = arguments?.ToArray() ?? [];
    }

    internal EditorRun(VisualPreview preview) : this(string.Empty, null) => _preview = preview;

    internal bool IsVisualPreview => _preview is not null;
    internal bool IsRestricted => _limits is not null;
    internal ProcessRunMeasurement? Measurement { get; private set; }

    internal async Task<int> RunAsync(Action<string> onOutput, CancellationToken cancellationToken, Action<Uri>? onPreviewReady = null)
    {
        CancellationTokenSource linked;
        lock (_lifetimeGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                throw new InvalidOperationException("This interpreter process has already started.");

            _started = true;
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        }

        using (linked)
        {
            CancellationToken stopToken = linked.Token;
            try
            {
                stopToken.ThrowIfCancellationRequested();
                using Process worker = Process.Start(CreateStartInfo())
                    ?? throw new InvalidOperationException("Could not start ArcticC.");
                using var budget = _limits is null ? null : new ExecutionBudget(worker, _limits);
                var report = onOutput;
                if (budget is not null)
                {
                    int count = 0;
                    onOutput = message =>
                    {
                        if (Interlocked.Add(ref count, message.Length) > SafeRun.OutputLimit)
                            budget.Stop("Izpis je presegel omejitev.");
                        else report(message);
                    };
                }
                await using var observation = new ProcessRunMonitor(worker, sample => Measurement = sample);
                int stopRequested = 0;
                void StopWorker()
                {
                    if (Interlocked.Exchange(ref stopRequested, 1) == 0)
                        StopProcess(worker);
                }

                using var stopRegistration = stopToken.Register(StopWorker);
                var output = Task.WhenAll(
                    _preview is { } preview
                        ? ReadVisualOutputAsync(worker.StandardOutput, preview, onOutput, onPreviewReady, StopWorker, stopToken)
                        : ReadOutputAsync(worker.StandardOutput, onOutput, StopWorker, stopToken),
                    ReadOutputAsync(worker.StandardError, onOutput, StopWorker, stopToken));

                try
                {
                    if (_preview is null)
                    {
                        StreamWriter input = worker.StandardInput;
                        // The worker reads the source by UTF-16 length, then accepts lines on the same stream.
                        await input.WriteLineAsync(_source.Length.ToString(CultureInfo.InvariantCulture).AsMemory(), stopToken)
                            .ConfigureAwait(false);
                        await input.WriteAsync(_source.AsMemory(), stopToken).ConfigureAwait(false);
                        await input.FlushAsync(stopToken).ConfigureAwait(false);
                        _inputReady.TrySetResult(input);
                    }

                    await Task.WhenAll(worker.WaitForExitAsync(stopToken), output).ConfigureAwait(false);
                    stopToken.ThrowIfCancellationRequested();
                    if (budget?.Failure is { } reason)
                    {
                        report(reason + Environment.NewLine);
                        return 124;
                    }
                    return worker.ExitCode;
                }
                catch
                {
                    StopWorker();
                    await worker.WaitForExitAsync().ConfigureAwait(false);
                    try { await output.ConfigureAwait(false); }
                    catch (Exception) { /* The original run failure is reported below. */ }
                    stopToken.ThrowIfCancellationRequested();
                    throw;
                }
            }
            finally
            {
                _inputReady.TrySetResult(null);
            }
        }
    }

    internal async Task SendLineAsync(string line)
    {
        StreamWriter input = await _inputReady.Task.ConfigureAwait(false)
            ?? throw new InvalidOperationException("ArcticC is not running.");

        await _inputGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await input.WriteLineAsync(line).ConfigureAwait(false);
            await input.FlushAsync().ConfigureAwait(false);
        }
        finally
        {
            _inputGate.Release();
        }
    }

    internal static int RunWorker(string? sourcePath, IReadOnlyList<string> arguments, string? safeRoot = null)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), Utf8) { AutoFlush = true };
        using var error = new StreamWriter(Console.OpenStandardError(), Utf8) { AutoFlush = true };
        const string editorSource = "<urejevalnik>";

        try
        {
            if (!int.TryParse(input.ReadLine(), NumberStyles.None, CultureInfo.InvariantCulture, out int sourceLength))
                throw new InvalidDataException("Invalid ArcticC editor source length.");

            if (safeRoot is not null && sourceLength > 4 * 1024 * 1024)
                throw new InvalidDataException("Safe source exceeds 4 MiB.");
            var source = new char[sourceLength];
            if (input.ReadBlock(source) != source.Length)
                throw new EndOfStreamException("The editor did not send the complete source.");

            if (safeRoot is not null)
            {
                return WindowsRestrictions.Run(false, () =>
                {
                    using var policy = SafeExecutionPolicy.Enter(safeRoot, false, false);
                    SafeRun.Execute(new string(source), sourcePath!, input, output, error, arguments);
                    return 0;
                });
            }
            IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize(new string(source), sourcePath));
            new Interpreter(output, input, error, arguments).Execute(program, sourcePath);
            return 0;
        }
        catch (LanguageException exception)
        {
            SourceSpan span = exception.Span;
            error.WriteLine($"{span.FilePath ?? sourcePath ?? editorSource}:{span.Line}:{span.Column}: {exception.Message}");
            return 1;
        }
        catch (Exception exception)
        {
            error.WriteLine($"{sourcePath ?? editorSource}: {exception.Message}");
            return 1;
        }
    }

    internal static int RunVisualWorker(string[] args)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), Utf8) { AutoFlush = true };
        using var error = new StreamWriter(Console.OpenStandardError(), Utf8) { AutoFlush = true };
        if (args.Length != 4 || !int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 1 or > 65535)
            return 2;

        try
        {
            VisualProjectHost.RunAsync(args[1], args[2], port, output, CancellationToken.None).GetAwaiter().GetResult();
            return 0;
        }
        catch (LanguageException exception)
        {
            SourceSpan span = exception.Span;
            error.WriteLine($"{span.FilePath ?? args[1]}:{span.Line}:{span.Column}: {exception.Message}");
            return 1;
        }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception) ||
            exception is System.Net.Sockets.SocketException or VisualMarkupException)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private ProcessStartInfo CreateStartInfo()
    {
        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not locate the ArcticC editor executable.");

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = _preview?.RootPath ?? _workingDirectory ?? Path.GetDirectoryName(_sourcePath) ?? Environment.CurrentDirectory,
        };

        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            startInfo.ArgumentList.Add(typeof(EditorRun).Assembly.Location);

        if (_limits is not null)
        {
            startInfo.WorkingDirectory = AppContext.BaseDirectory;
            _limits.Configure(startInfo);
            startInfo.ArgumentList.Add("--safe-editor-worker");
            startInfo.ArgumentList.Add(_workingDirectory!);
            startInfo.ArgumentList.Add(_sourcePath!);
        }
        else if (_preview is { } preview)
        {
            startInfo.ArgumentList.Add("--visual-worker");
            startInfo.ArgumentList.Add(preview.RootPath);
            startInfo.ArgumentList.Add(preview.Address);
            startInfo.ArgumentList.Add(preview.Port.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            startInfo.ArgumentList.Add("--editor-worker");
            if (_sourcePath is not null)
                startInfo.ArgumentList.Add(_sourcePath);
            if (_arguments.Count > 0)
            {
                startInfo.ArgumentList.Add("--");
                foreach (string argument in _arguments)
                    startInfo.ArgumentList.Add(argument);
            }
        }

        return startInfo;
    }

    private static async Task ReadVisualOutputAsync(StreamReader reader, VisualPreview preview, Action<string> onOutput,
        Action<Uri>? onPreviewReady, Action stopWorker, CancellationToken cancellationToken)
    {
        try
        {
            string? firstLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (firstLine is null)
                return;

            onOutput(firstLine + Environment.NewLine);
            if (string.Equals(firstLine, preview.Url.AbsoluteUri, StringComparison.Ordinal))
                onPreviewReady?.Invoke(preview.Url);
            await ReadOutputAsync(reader, onOutput, stopWorker, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            stopWorker();
            throw;
        }
    }

    private static async Task ReadOutputAsync(
        StreamReader reader,
        Action<string> onOutput,
        Action stopWorker,
        CancellationToken cancellationToken)
    {
        try
        {
            var buffer = new char[2048];
            while (true)
            {
                int count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (count == 0)
                    return;

                onOutput(new string(buffer, 0, count));
            }
        }
        catch
        {
            stopWorker();
            throw;
        }
    }

    private static void StopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { /* The worker exited before it could be stopped. */ }
        catch (Win32Exception) when (process.HasExited) { }
    }

    public void Dispose()
    {
        lock (_lifetimeGate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _inputReady.TrySetResult(null);
            _lifetime.Cancel();
            _lifetime.Dispose();
        }
    }
}
