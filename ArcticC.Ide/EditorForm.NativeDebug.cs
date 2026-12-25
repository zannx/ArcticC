using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private HashSet<int> breakpoints => activeDocument.Breakpoints;
    private string[]? breakpointSourceLines
    {
        get => activeDocument.BreakpointSourceLines;
        set => activeDocument.BreakpointSourceLines = value;
    }
    private int? executionLine;
    private CancellationTokenSource? nativeDebugCancellation;
    private GdbSession? nativeSession;
    private TaskCompletionSource<DebugRequest>? debugCommand;
    private bool debugInferiorRunning;

    private bool IsDebugging => nativeDebugCancellation is not null;
    private bool IsDebugPaused => debugCommand is not null &&
        nativeDebugCancellation is { IsCancellationRequested: false };

    private enum DebugAction { Continue, Step, Breakpoint, Memory, Details }

    private readonly record struct DebugBreakpoint(string Path, int Line);

    private readonly record struct DebugRequest(DebugAction Action, int Line = 0, ulong Address = 0,
        DebugView View = DebugView.Variables);

    private bool ProcessDebugKey(Keys keys)
    {
        switch (keys)
        {
            case Keys.F6:
                StartOrResumeDebug();
                return true;
            case Keys.Control | Keys.F6:
                StartGdbDebug();
                return true;
            case Keys.F9:
                ToggleBreakpoint(editor.GetLineFromCharIndex(editor.SelectionStart) + 1);
                return true;
            case Keys.F10 when IsDebugging:
                debugCommand?.TrySetResult(new(DebugAction.Step));
                return true;
            default:
                return false;
        }
    }

    private void StartOrResumeDebug()
    {
        if (IsDebugging)
            debugCommand?.TrySetResult(new(DebugAction.Continue));
        else if (CanStartProgram && workspaceProjectRoot is not null &&
            runProfiles.Active?.Target is ProjectRunTarget.Interpreter or ProjectRunTarget.NativeDebug or ProjectRunTarget.KernelDebug)
            _ = RunWorkspaceAsync(debugInterpreter: true);
        else if (CanStartProgram && !workspaceIsFreestanding && CanRunProject)
            _ = RunDebugAsync(sourceDebug: true);
    }

    private void StartGdbDebug()
    {
        if (CanStartProgram && !workspaceIsFreestanding && CanRunProject)
            _ = RunDebugAsync(sourceDebug: false);
    }

    private void ToggleBreakpoint(int line)
    {
        if (!HasArcticSource(activeDocument))
            return;
        if (IsDebugging)
        {
            debugCommand?.TrySetResult(new(DebugAction.Breakpoint, Line: line));
            return;
        }

        ToggleBreakpointMarker(line);
    }

    private void ToggleBreakpointMarker(int line)
    {
        if (!breakpoints.Add(line))
            breakpoints.Remove(line);
        breakpointSourceLines = breakpoints.Count > 0 ? editor.Text.Split('\n') : null;
        UpdateDebugGutter();
    }

    private void UpdateBreakpointLines()
    {
        if (breakpointSourceLines is not { } previous || IsDebugging)
            return;

        string[] current = editor.Text.Split('\n');
        int first = 0;
        while (first < previous.Length && first < current.Length && previous[first] == current[first])
            first++;
        int oldEnd = previous.Length;
        int newEnd = current.Length;
        while (oldEnd > first && newEnd > first && previous[oldEnd - 1] == current[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        int[] previousBreakpoints = [.. breakpoints];
        breakpoints.Clear();
        foreach (int line in previousBreakpoints)
        {
            if (line > oldEnd)
                breakpoints.Add(line + newEnd - oldEnd);
            else if (line <= newEnd)
                breakpoints.Add(line);
        }
        breakpointSourceLines = breakpoints.Count > 0 ? current : null;
        UpdateDebugGutter();
    }

    private void UpdateDebugGutter() => activeDocument.Gutter.SetDebugLines(breakpoints, executionLine);

    private async Task RunDebugAsync(bool sourceDebug, string? preferredEntry = null, string? preferredWorkingDirectory = null,
        IReadOnlyList<string>? arguments = null, NativeArchitecture? architecture = null)
    {
        if (!PrepareNativeSource("Razhroščevanje", out EditorDocument document, out string source, preferredEntry))
            return;

        SelectDocumentTab(document);
        string workingDirectory = preferredWorkingDirectory ?? workspaceProjectRoot ?? Path.GetDirectoryName(source)!;
        BuildPlatform platform = ResolveBuildPlatform(architecture);
        using var cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        string? executable = null;
        DirectoryInfo? workspace = null;
        ClearProgramOutput(OutputChannel.Debug);
        ClearOperationProblems(DebugProblemSource);
        HideModuleHints();
        ResetDebugView(sourceDebug);
        nativeDebugCancellation = cancellation;
        ShowDebugView();
        SetRunControls();
        SetDebugStatus(sourceDebug ? "Zaganjam razhroščevalnik ArcticC …" : $"Prevajanje za razhroščevanje · {platform.Label} …");
        outputTimer.Start();

        try
        {
            if (sourceDebug)
            {
                await RunSourceDebugAsync(source, workingDirectory, arguments ?? [], token);
                return;
            }
            workspace = Directory.CreateTempSubdirectory("arcticc-debug-");
            executable = Path.Combine(workspace.FullName, "program.exe");
            await Task.Run(() => NativeCompiler.Compile(source, executable, gccPath: null,
                CompilationTarget.Native, debug: true, cancellationToken: token, architecture: platform.Architecture,
                backend: CompilerBackend.Gcc), token);
            token.ThrowIfCancellationRequested();

            await using GdbSession session = await GdbSession.StartAsync(executable, workingDirectory, token, arguments);
            nativeSession = session;
            session.OutputReceived += chunk => QueueOutput(OutputChannel.Debug, chunk);
            var installed = new Dictionary<DebugBreakpoint, int>();
            foreach (int line in breakpoints.Order())
            {
                try
                {
                    installed.Add(new(source, line), await session.SetBreakpointAsync(source, line, token));
                }
                catch (InvalidOperationException exception)
                {
                    QueueOutput(OutputChannel.Debug, $"Prekinitvena točka v vrstici {line}: {exception.Message}{Environment.NewLine}");
                }
            }
            if (installed.Count == 0)
            {
                try
                {
                    await session.SetBreakpointAsync(source, 1, token, temporary: true);
                }
                catch (InvalidOperationException exception)
                {
                    QueueOutput(OutputChannel.Debug, $"Samodejna začetna prekinitvena točka ni na voljo: {exception.Message}{Environment.NewLine}");
                }
            }

            MarkDebugRunning();
            GdbStop stop = await session.RunAsync(token);
            while (!stop.Exited)
            {
                debugInferiorRunning = false;
                SetRunControls();
                await ShowDebugStopAsync(session, source, stop, token);
                DebugAction next = await WaitForDebugActionAsync(session, source, installed, token);
                MarkDebugRunning();
                stop = next == DebugAction.Step
                    ? await StepToArcticSourceAsync(session, token)
                    : await session.ContinueAsync(token);
            }

            SetDebugStatus(stop.Reason == "exited-normally"
                ? "Program je končan"
                : $"Program je končan · {stop.ExitCode ?? stop.Reason}");
        }
        catch (Exception ex) when (token.IsCancellationRequested && ex is OperationCanceledException or IOException or InvalidDataException)
        {
            SetDebugStatus("Razhroščevanje ustavljeno");
        }
        catch (LanguageException exception)
        {
            ReportLanguageProblem(DebugProblemSource, OutputChannel.Debug, exception, source);
            SetDebugStatus("Razhroščevanje ni uspelo");
        }
        catch (Exception exception) when (IsFileError(exception) || exception is NativeCompilationException
            or InvalidOperationException or System.ComponentModel.Win32Exception
            or TimeoutException or System.Text.Json.JsonException or InvalidDataException)
        {
            ReportToolProblem(DebugProblemSource, OutputChannel.Debug, exception);
            SetDebugStatus("Razhroščevanje ni uspelo");
        }
        finally
        {
            nativeSession = null;
            sourceDebugInput = null;
            debugCommand = null;
            nativeDebugCancellation = null;
            debugInferiorRunning = false;
            executionLine = null;
            UpdateDebugGutter();
            outputTimer.Stop();
            FlushOutput();
            SetRunControls();
            if (executable is not null && workspace is not null)
            {
                try
                {
                    File.Delete(executable);
                    workspace.Delete();
                }
                catch (Exception exception) when (IsFileError(exception)) { }
            }
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private void MarkDebugRunning(string target = "Program")
    {
        executionLine = null;
        UpdateDebugGutter();
        debugInferiorRunning = true;
        SetRunControls();
        SetDebugStatus($"{target} teče …");
    }

    private static async Task<GdbStop> StepToArcticSourceAsync(GdbSession session, CancellationToken token)
    {
        GdbStop stop = await session.StepOverAsync(token);
        for (int skipped = 0; skipped < 32 && !stop.Exited &&
            (stop.Reason is "end-stepping-range" or "function-finished") &&
            stop.SourcePath?.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase) != true; skipped++)
        {
            string? file = Path.GetFileName(stop.SourcePath);
            if (file is not ("arcticc-generated.c" or "program.c"))
                return await session.ContinueAsync(token);
            stop = await session.StepOutAsync(token);
        }
        return stop;
    }

    private void ShowExecutionLine(int? currentLine)
    {
        executionLine = currentLine;
        UpdateDebugGutter();
        if (executionLine is { } line && editor.GetFirstCharIndexFromLine(line - 1) is var index && index >= 0)
        {
            editor.Select(index, 0);
            editor.ScrollToCaret();
        }
    }

    private async Task ShowDebugStopAsync(GdbSession session, string? source, GdbStop stop, CancellationToken token,
        bool kernel = false)
    {
        ShowExecutionLine(source is not null && stop.SourcePath is { } path &&
            string.Equals(path.Replace('\\', '/'), source.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)
            ? stop.Line : null);
        SetDebugStatus(stop.SourcePath is { } file && stop.Line is { } row
            ? $"Ustavljeno · {Path.GetFileName(file)}:{row}"
            : $"Ustavljeno · {stop.Reason}");
        debugVariables.Items.Clear();
        debugDetails.Clear();
        debugMemory.Clear();
        debugViews.SelectedIndex = (int)(kernel ? DebugView.Registers : DebugView.Variables);
        if (kernel)
            debugDetails.Text = await session.GetRegistersAsync(token);
        else if (stop.SourcePath?.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase) == true)
        {
            try
            {
                DisplayDebugVariables(await NativeDebugVariables.ReadAsync(session, token));
            }
            catch (InvalidOperationException exception)
            {
                QueueOutput(OutputChannel.Debug, $"Prikaz spremenljivk: {exception.Message}{Environment.NewLine}");
            }
        }
    }

    private async Task<DebugRequest> NextDebugRequestAsync(CancellationToken token)
    {
        debugCommand = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SetRunControls();
        DebugRequest request = await debugCommand.Task.WaitAsync(token);
        debugCommand = null;
        SetRunControls();
        return request;
    }

    private async Task<DebugAction> WaitForDebugActionAsync(GdbSession session, string source,
        Dictionary<DebugBreakpoint, int> installed, CancellationToken token, bool kernel = false)
    {
        while (true)
        {
            DebugRequest request = await NextDebugRequestAsync(token);
            if (request.Action is DebugAction.Continue or DebugAction.Step)
                return request.Action;

            try
            {
                switch (request.Action)
                {
                    case DebugAction.Breakpoint:
                        var breakpoint = new DebugBreakpoint(kernel ? activeDocument.FilePath ?? source : source, request.Line);
                        if (installed.TryGetValue(breakpoint, out int id))
                        {
                            await session.RemoveBreakpointAsync(id, token);
                            installed.Remove(breakpoint);
                        }
                        else if (!breakpoints.Contains(request.Line))
                            installed.Add(breakpoint, await session.SetBreakpointAsync(breakpoint.Path, request.Line, token, hardware: kernel));
                        ToggleBreakpointMarker(request.Line);
                        break;
                    case DebugAction.Memory:
                        DisplayDebugMemory(request.Address, await session.ReadMemoryAsync(request.Address, 64, token));
                        break;
                    case DebugAction.Details:
                        debugDetails.Text = request.View switch
                        {
                            DebugView.Registers => await session.GetRegistersAsync(token),
                            DebugView.Stack => await session.GetStackAsync(token),
                            DebugView.Disassembly => await session.GetDisassemblyAsync(token),
                            _ => string.Empty,
                        };
                        break;
                }
            }
            catch (InvalidOperationException exception)
            {
                if (request.Action == DebugAction.Memory)
                    debugMemory.Text = $"Branje pomnilnika ni uspelo. {exception.Message}";
                else if (request.Action == DebugAction.Details)
                    debugDetails.Text = exception.Message;
                else
                    QueueOutput(OutputChannel.Debug, $"Prekinitvena točka v vrstici {request.Line}: {exception.Message}{Environment.NewLine}");
            }
        }
    }

    private async Task SendDebugInputAsync()
    {
        if (sourceDebugInput is { } input)
        {
            if (input.TrySetResult(consoleInput.Text))
                consoleInput.Clear();
            return;
        }
        if (!debugInferiorRunning || nativeSession is not { } session ||
            nativeDebugCancellation is not { IsCancellationRequested: false } cancellation)
            return;

        string line = consoleInput.Text;
        consoleInput.Clear();
        try
        {
            await session.SendLineAsync(line, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            if (ReferenceEquals(nativeSession, session) && debugInferiorRunning)
                QueueOutput(OutputChannel.Debug, $"Vnosa ni bilo mogoče poslati. {exception.Message}{Environment.NewLine}");
        }
    }
}
