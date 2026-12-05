using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private bool selectingKernelDebugSource;

    private async Task RunKernelDebugAsync(string root)
    {
        const string title = "Razhroščevanje jedra x86";
        if (!CanStartProgram || !PrepareProjectInputsForDisk(root, title, requiredFreestanding: true) ||
            ReadWorkspaceEntry(root, title) is not { } entry)
            return;

        EditorDocument document = entry.OpenDocument ?? AddDocument(entry.Source, entry.Path,
            diskBaseline: entry.DiskContents!.Stamp, activate: false);
        SelectDocumentTab(document);
        using var cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        DirectoryInfo? workspace = null;
        ClearProgramOutput(OutputChannel.Debug);
        ClearOperationProblems(DebugProblemSource);
        HideModuleHints();
        ResetDebugView();
        nativeDebugCancellation = cancellation;
        ShowDebugView();
        SetRunControls();
        SetDebugStatus("Prevajanje jedra x86 s simboli …");
        outputTimer.Start();

        try
        {
            string qemu = FreestandingBootPreview.FindQemu();
            workspace = Directory.CreateTempSubdirectory("arcticc-kernel-debug-");
            string workPath = workspace.FullName;
            FreestandingDebugPreview build = await Task.Run(() =>
                FreestandingProjectImage.BuildDebugPreview(root, workPath, token), token);
            token.ThrowIfCancellationRequested();
            using var imageLease = OpenVerifiedDebugArtifact(build.ImagePath, build.ImageSha256);
            using var symbolLease = OpenVerifiedDebugArtifact(build.SymbolPath, build.SymbolSha256);
            QueueOutput(OutputChannel.Debug, $"Slika jedra SHA-256 {build.ImageSha256}{Environment.NewLine}");
            QueueOutput(OutputChannel.Debug, $"Simboli jedra SHA-256 {build.SymbolSha256}{Environment.NewLine}");
            QueueOutput(OutputChannel.Debug, $"Vstopna točka jedra 0x{build.EntryAddress:X8}{Environment.NewLine}");

            using FreestandingDiskImage? storage = FreestandingDiskImage.PrepareDebugCopy(build.StorageImagePath,
                Path.Combine(workPath, "debug-disk.img"));
            if (storage is not null)
                QueueOutput(OutputChannel.Debug, $"QEMU uporablja začasno sliko ArcticFS: {storage.ImagePath}{Environment.NewLine}");
            SetDebugStatus("Zaganjam zasebno sejo QEMU in GDB …");
            await RunKernelDebugEmulatorAsync(qemu, workPath, build, storage, token);
            SetDebugStatus("Razhroščevanje jedra je zaključeno");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SetDebugStatus("Razhroščevanje ustavljeno");
        }
        catch (LanguageException exception)
        {
            ReportLanguageProblem(DebugProblemSource, OutputChannel.Debug, exception, entry.Path);
            SetDebugStatus($"Razhroščevanje jedra ni uspelo · {exception.Message}");
        }
        catch (Exception exception) when (IsFileError(exception) || exception is NativeCompilationException
            or InvalidOperationException or Win32Exception or TimeoutException or ProjectManifestException)
        {
            ReportToolProblem(DebugProblemSource, OutputChannel.Debug, exception);
            SetDebugStatus($"Razhroščevanje jedra ni uspelo · {exception.Message}");
        }
        finally
        {
            nativeSession = null;
            debugCommand = null;
            nativeDebugCancellation = null;
            debugInferiorRunning = false;
            executionLine = null;
            UpdateDebugGutter();
            outputTimer.Stop();
            if (workspace is not null)
            {
                try { FreestandingBootPreview.DeleteWorkspace(workspace); }
                catch (Exception exception) when (IsFileError(exception))
                {
                    QueueOutput(OutputChannel.Debug, $"Začasnih datotek razhroščevanja ni bilo mogoče odstraniti. {exception.Message}{Environment.NewLine}");
                }
            }
            FlushOutput();
            SetRunControls();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private static FileStream OpenVerifiedDebugArtifact(string path, string expectedHash)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            string actual = Convert.ToHexString(SHA256.HashData(file));
            if (!string.Equals(actual, expectedHash, StringComparison.Ordinal))
                throw new IOException($"Datoteka se je spremenila po gradnji: {Path.GetFileName(path)}.");
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private async Task RunKernelDebugEmulatorAsync(string qemu, string workspace, FreestandingDebugPreview build,
        FreestandingDiskImage? storage, CancellationToken token)
    {
        await using var transport = new FreestandingKernelDebugTransport();
        var serialPlan = FreestandingWindowSerial.Create(storage is not null, useQmp: true);
        using var console = CreatePreviewPipe(serialPlan.ConsolePipe)!;
        using var installer = CreatePreviewPipe(serialPlan.InstallerPipe);
        using var display = CreatePreviewPipe(serialPlan.DisplayPipe);
        using var serial = new StreamReader(console, leaveOpen: true);
        var startInfo = new ProcessStartInfo(qemu)
        {
            WorkingDirectory = workspace,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            StandardInputEncoding = Encoding.ASCII,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] arguments = ["-machine", "pc,accel=tcg", "-m", "32M", "-smp", "1", "-S", "-no-user-config",
            "-nodefaults", "-display", "none", "-device", FreestandingBootPreview.ReferenceDisplayDevice, "-nic", "none",
            "-monitor", "none", "-qmp", "stdio", "-no-reboot", "-kernel", build.ImagePath];
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);
        serialPlan.AppendArguments(startInfo.ArgumentList);
        transport.AppendQemuArguments(startInfo.ArgumentList);
        storage?.AppendQemuArguments(startInfo.ArgumentList);
        token.ThrowIfCancellationRequested();

        using Process process = Process.Start(startInfo) ?? throw new IOException("QEMU se ni zagnal.");
        using var ioLifetime = new CancellationTokenSource();
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(TimeSpan.FromSeconds(8));
        var control = new FreestandingQemuControl(process.StandardOutput, process.StandardInput, workspace);
        Task exited = process.WaitForExitAsync();
        Task stderr = DrainKernelDebugOutputAsync(process.StandardError, ioLifetime.Token);
        Task<FreestandingQemuState> qmp = control.InitializeAsync(startup.Token, storage?.ImagePath);
        Task connections = Task.WhenAll(qmp, transport.ConnectQemuAsync(process, startup.Token), console.ConnectAsync(5000, startup.Token),
            installer?.ConnectAsync(5000, startup.Token) ?? Task.CompletedTask,
            display?.ConnectAsync(5000, startup.Token) ?? Task.CompletedTask);
        Task? guestOutput = null;
        try
        {
            Task first = await Task.WhenAny(connections, exited).WaitAsync(token);
            if (first == exited && !connections.IsCompletedSuccessfully)
                throw new IOException($"QEMU se je končal s kodo {process.ExitCode} pred priklopom GDB.");
            await connections;
            if (await qmp != FreestandingQemuState.Paused)
                throw new IOException("QMP ni potrdil, da jedro pred priklopom GDB miruje.");
            transport.WakeQemu = async wakeToken => { _ = await control.QueryStateAsync(wakeToken); };
            guestOutput = DrainKernelDebugOutputAsync(serial, ioLifetime.Token);

            using var debuggerLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task debugger = RunAttachedKernelDebugAsync(build, workspace, transport, debuggerLifetime.Token);
            if (await Task.WhenAny(debugger, exited) == exited && !debugger.IsCompletedSuccessfully)
            {
                await debuggerLifetime.CancelAsync();
                await ObserveKernelShutdownAsync(debugger);
                token.ThrowIfCancellationRequested();
                throw new IOException($"QEMU se je med razhroščevanjem končal s kodo {process.ExitCode}.");
            }
            await debugger;
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested && startup.IsCancellationRequested)
        {
            throw new TimeoutException("QEMU ni pravočasno odprl zasebne povezave za razhroščevanje.", exception);
        }
        finally
        {
            try { await StopOwnedQemuAsync(process, control); }
            finally
            {
                StopPreviewProcess(process);
                await process.WaitForExitAsync();
                await ioLifetime.CancelAsync();
                await startup.CancelAsync();
                await ObserveKernelShutdownAsync(connections);
                await ObserveKernelShutdownAsync(stderr);
                if (guestOutput is not null)
                    await ObserveKernelShutdownAsync(guestOutput);
            }
        }
    }

    private async Task RunAttachedKernelDebugAsync(FreestandingDebugPreview build, string workspace,
        FreestandingKernelDebugTransport transport, CancellationToken token)
    {
        await using GdbSession session = await GdbSession.StartAsync(build.SymbolPath, workspace, token, kernelTransport: transport);
        nativeSession = session;
        QueueOutput(OutputChannel.Debug, "GDB je priklopljen prek zasebne povezave QEMU." + Environment.NewLine);

        var installed = new Dictionary<DebugBreakpoint, int>();
        foreach (EditorDocument document in OpenDocuments.ToArray())
        {
            if (document.FilePath is not { } path || document.Breakpoints.Count == 0 ||
                FindBuiltKernelSource(build, path) is not { } built || !MatchesBuiltSource(document.Editor.Text, built.Text))
                continue;
            foreach (int line in document.Breakpoints.Order())
            {
                try
                {
                    installed.Add(new(path, line), await session.SetBreakpointAsync(path, line, token, hardware: true));
                }
                catch (InvalidOperationException exception)
                {
                    QueueOutput(OutputChannel.Debug, $"{Path.GetFileName(path)}:{line}: {exception.Message}{Environment.NewLine}");
                }
            }
        }
        if (installed.Count == 0)
            await session.SetKernelEntryBreakpointAsync(token);

        MarkDebugRunning("Jedro");
        GdbStop stop = await session.ContinueAsync(token);
        while (!stop.Exited)
        {
            debugInferiorRunning = false;
            SetRunControls();
            string? source = SelectKernelDebugSource(build, stop);
            string location = stop.SourcePath is { } path && stop.Line is { } line
                ? $"{Path.GetFileName(path)}:{line}" : stop.Reason;
            QueueOutput(OutputChannel.Debug, $"GDB · {stop.Function ?? "?"} · {location}{Environment.NewLine}");
            await ShowDebugStopAsync(session, source, stop, token, kernel: true);
            DebugAction next = await WaitForDebugActionAsync(session, build.SourcePath, installed, token, kernel: true);
            MarkDebugRunning("Jedro");
            stop = next == DebugAction.Step ? await session.StepOverAsync(token) : await session.ContinueAsync(token);
        }
    }

    private string? SelectKernelDebugSource(FreestandingDebugPreview build, GdbStop stop)
    {
        if (stop.SourcePath is not { } path || FindBuiltKernelSource(build, path) is not { } source)
            return null;

        try
        {
            EditorDocument? document = FindOpenDocument(source.Path);
            if (document is null)
            {
                DiskDocumentContents disk = ReadDiskDocument(source.Path);
                if (disk.Stamp.Hash != source.Sha256)
                    throw new IOException("Datoteka na disku se je spremenila po gradnji jedra.");
                document = AddDocument(disk.Source, source.Path, diskBaseline: disk.Stamp, activate: false);
            }
            if (!MatchesBuiltSource(document.Editor.Text, source.Text))
                throw new IOException("Vsebina zavihka se razlikuje od kode v zagnanem jedru.");
            selectingKernelDebugSource = true;
            try { SelectDocumentTab(document); }
            finally { selectingKernelDebugSource = false; }
            return source.Path;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            QueueOutput(OutputChannel.Debug, $"{Path.GetFileName(source.Path)}: {exception.Message}{Environment.NewLine}");
            return null;
        }
    }

    private static FreestandingDebugSource? FindBuiltKernelSource(FreestandingDebugPreview build, string path)
    {
        if (!Path.IsPathFullyQualified(path))
            return null;
        string normalized = Path.GetFullPath(path);
        return build.Sources.FirstOrDefault(source => string.Equals(source.Path, normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesBuiltSource(string editorText, string builtText) =>
        string.Equals(editorText.ReplaceLineEndings("\n"), builtText.ReplaceLineEndings("\n"), StringComparison.Ordinal);

    private async Task DrainKernelDebugOutputAsync(StreamReader reader, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            QueueOutput(OutputChannel.Debug, line + Environment.NewLine);
    }

    private static async Task ObserveKernelShutdownAsync(Task work)
    {
        try { await work; }
        catch (Exception exception) when (IsFileError(exception) || exception is InvalidOperationException or OperationCanceledException or TimeoutException or Win32Exception) { }
    }
}
