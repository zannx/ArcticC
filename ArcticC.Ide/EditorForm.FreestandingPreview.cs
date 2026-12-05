using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private CancellationTokenSource? pixelPreviewCancellation;
    private bool IsPixelPreviewing => pixelPreviewCancellation is not null;
    private static readonly TimeSpan GuestReadyDeadline = TimeSpan.FromSeconds(20);

    private async Task RunFreestandingPreviewAsync(string root, PreviewSession session, VisualPreview? browser = null)
    {
        string source = ProjectWorkspace.SourceFilePath(root);
        using var cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        if (browser is null)
            buildCancellation = cancellation;
        else
            pixelPreviewCancellation = cancellation;
        activePreviewCancellation = cancellation;
        FreestandingBootTimeline? timeline = browser is null ? previewBootTimeline : null;
        UpdatePreview(session, PreviewPhase.Preparing, "Gradim začasno zagonsko sliko …");
        SetRunControls();
        outputTimer.Start();

        DirectoryInfo? scratch = null;
        try
        {
            if (browser is not null)
            {
                UpdatePreview(session, PreviewPhase.Starting, "Pripravljam zagonsko sliko in spletni strežnik …");
                using var output = new PreviewOutputWriter(line => QueueOutput(OutputChannel.Preview, line));
                await FreestandingBootPreview.RunBrowserAsync(root, browser.Address, browser.Port, output,
                    token, url => PostPreviewCallback(() =>
                    {
                        if (!token.IsCancellationRequested)
                            PreviewReady(session, url, browser.OpenBrowser);
                    }), update => PostPreviewCallback(() => ApplySystemBrowserStatus(session, update, token)));
                token.ThrowIfCancellationRequested();
                UpdatePreview(session, PreviewPhase.Stopped, "Strežnik predogleda je zaprt.");
                return;
            }

            if (timeline is null)
                throw new InvalidOperationException("Časovnica za ta predogled ni pripravljena.");
            string qemu = FreestandingBootPreview.FindQemu();
            scratch = Directory.CreateTempSubdirectory("arcticc-ide-boot-");
            timeline.RecordBuildStarted();
            RefreshBootTimeline(session);
            var (binary, storagePath, hash) = await Task.Run(() =>
            {
                var (image, disk) = FreestandingProjectImage.BuildInstallPreview(root,
                    Path.Combine(scratch.FullName, "preview.bin"), token, acknowledgePreviewInput: false);
                return (image, disk, BootImageInspector.Inspect(image, token).Sha256);
            }, token);
            timeline.RecordBuildCompleted(Path.GetFileName(binary), hash);
            RefreshBootTimeline(session);
            token.ThrowIfCancellationRequested();

            var startInfo = new ProcessStartInfo(qemu)
            {
                WorkingDirectory = scratch.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                StandardInputEncoding = Encoding.ASCII,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            Size initialMode = FreestandingDisplayMonitor.FitMode(Screen.FromControl(this).Bounds.Size);
            if (initialMode.IsEmpty)
                initialMode = new Size(FreestandingVisualLayout.ScreenWidth, FreestandingVisualLayout.ScreenHeight);
            string vga = FormattableString.Invariant($"VGA,xres={initialMode.Width},yres={initialMode.Height}");
            using FreestandingDiskImage? storage = FreestandingDiskImage.Prepare(storagePath);
            FreestandingWindowSerial serialPlan = FreestandingWindowSerial.Create(storage is not null, useQmp: true);
            string[] arguments = ["-machine", "pc,accel=tcg", "-m", "32M", "-smp", "1", "-S", "-no-user-config", "-nodefaults",
                "-device", vga, "-nic", "none", "-rtc", "base=localtime,clock=host",
                "-monitor", "none", "-qmp", "stdio", "-no-reboot", "-kernel", binary];
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);
            serialPlan.AppendArguments(startInfo.ArgumentList);
            await PreferScaledQemuDisplayAsync(startInfo, token);
            // QEMU resets display options when it parses -display.
            startInfo.ArgumentList.Add("-full-screen");
            token.ThrowIfCancellationRequested();

            storage?.AppendQemuArguments(startInfo.ArgumentList);
            token.ThrowIfCancellationRequested();
            UpdatePreview(session, PreviewPhase.Starting, "Zaganjam QEMU …");
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("QEMU se ni zagnal.");
            try
            {
                timeline.RecordProcessStarted(process.Id);
                RefreshBootTimeline(session);
                await using var observation = new ProcessRunMonitor(process, measurement =>
                    PostPreviewCallback(() => RecordProcessMeasurement("QEMU · gostitelj", root, measurement)));
                await RunOwnedQemuPreviewAsync(session, timeline, process, serialPlan, initialMode, storage?.ImagePath, token);
            }
            finally
            {
                StopPreviewProcess(process);
                await process.WaitForExitAsync();
                timeline.RecordProcessExited(process.ExitCode);
            }
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new IOException($"QEMU se je končal s kodo {process.ExitCode}. Podrobnosti so v izpisu.");
            UpdatePreview(session, PreviewPhase.Stopped, "Izhod procesa QEMU je potrjen.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            UpdatePreview(session, PreviewPhase.Stopped, "Predogled je zaprt.");
        }
        catch (LanguageException exception)
        {
            timeline?.RecordFailure(exception.Message);
            ReportLanguageProblem(PreviewProblemSource, OutputChannel.Preview, exception, source);
            UpdatePreview(session, PreviewPhase.Failed, exception.Message);
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is NativeCompilationException or Win32Exception or InvalidOperationException or TimeoutException or
                System.Net.Sockets.SocketException or ProjectManifestException)
        {
            timeline?.RecordFailure(exception.Message);
            ReportToolProblem(PreviewProblemSource, OutputChannel.Preview, exception);
            UpdatePreview(session, PreviewPhase.Failed, exception.Message);
        }
        finally
        {
            if (scratch is not null)
            {
                try
                {
                    FreestandingBootPreview.DeleteWorkspace(scratch);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    QueueOutput(OutputChannel.Preview, $"Začasne zagonske slike ni bilo mogoče odstraniti. {exception.Message}{Environment.NewLine}");
                }
            }

            outputTimer.Stop();
            FlushOutput();
            if (browser is null)
            {
                qemuPackageTransfer = null;
                buildCancellation = null;
            }
            else
                pixelPreviewCancellation = null;
            if (ReferenceEquals(activePreviewCancellation, cancellation))
                activePreviewCancellation = null;
            SetRunControls();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private static NamedPipeClientStream? CreatePreviewPipe(string? name) => name is null ? null :
        new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);

    private void ApplySystemBrowserStatus(PreviewSession session, FreestandingPreviewStatus update, CancellationToken token)
    {
        if (token.IsCancellationRequested || !ReferenceEquals(previewSession, session) || session.Phase != PreviewPhase.Running)
            return;

        string? detail = update.Phase switch
        {
            "building" => "Gradim posodobljeno zagonsko sliko …",
            "restarting" => "Zaganjam posodobljeni sistem …",
            "ready" => $"Sistem je pripravljen · različica predogleda {update.Generation}",
            "error" => $"Osvežitev predogleda ni uspela. {update.Message}",
            _ => null,
        };
        if (detail is not null && UpdatePreview(session, PreviewPhase.Running, detail) && update.Phase == "error")
            ReportOperationProblem(PreviewProblemSource, detail);
    }

    private sealed class PreviewOutputWriter(Action<string> append) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => append(value + Environment.NewLine);

        public override Task WriteLineAsync(string? value)
        {
            WriteLine(value);
            return Task.CompletedTask;
        }
    }

    private async Task RunOwnedQemuPreviewAsync(PreviewSession session, FreestandingBootTimeline timeline, Process process,
        FreestandingWindowSerial serialPlan, Size initialMode, string? storagePath, CancellationToken token)
    {
        var control = new FreestandingQemuControl(process.StandardOutput, process.StandardInput, process.StartInfo.WorkingDirectory);
        using var serial = CreatePreviewPipe(serialPlan.ConsolePipe)!;
        using var installer = CreatePreviewPipe(serialPlan.InstallerPipe);
        using var display = CreatePreviewPipe(serialPlan.DisplayPipe);
        using var serialReader = new StreamReader(serial, leaveOpen: true);
        using var ioLifetime = new CancellationTokenSource();
        var guiReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task exited = process.WaitForExitAsync();
        Task diagnostics = ReadEmulatorOutputAsync(process.StandardError);
        Task<FreestandingQemuState> qmp = control.InitializeAsync(ioLifetime.Token, storagePath);
        Task connections = Task.WhenAll(serial.ConnectAsync(5000, ioLifetime.Token),
            installer?.ConnectAsync(5000, ioLifetime.Token) ?? Task.CompletedTask,
            display?.ConnectAsync(5000, ioLifetime.Token) ?? Task.CompletedTask);
        Task startup = Task.WhenAll(qmp, connections);
        Task? output = null, startGuest = null, monitor = null, statusUpdates = null;
        try
        {
            Task first = await Task.WhenAny(startup, exited).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (first == exited && !startup.IsCompletedSuccessfully)
                throw ExitBeforeGuestReady(process, timeline);
            await startup;
            if (await qmp != FreestandingQemuState.Paused)
                throw new IOException("QMP ni potrdil mirovanja gosta pred zagonom.");
            if (installer is not null)
                qemuPackageTransfer = new QemuPackageTransfer(serial, installer);

            output = ReadEmulatorOutputAsync(serialReader, qemuPackageTransfer, ioLifetime.Token, line =>
            {
                if (!timeline.ObserveSerialLine(line))
                    return;
                PostPreviewCallback(() => RefreshBootTimeline(session));
                if (line == "GUI ready")
                    guiReady.TrySetResult();
                if (line == "GUI unavailable")
                    guiReady.TrySetException(new IOException("Gostujoči sistem ni mogel zagnati grafičnega prikaza."));
            });
            startGuest = control.ResumeAsync(ioLifetime.Token);
            await startGuest.WaitAsync(token);
            timeline.RecordQmpRunning();
            UpdatePreview(session, PreviewPhase.Starting, "QMP je potrdil zagon. Čakam na serijsko potrditev grafike …");
            await WaitForGuestGraphicsAsync(process, timeline, guiReady.Task, exited, output, token);
            token.ThrowIfCancellationRequested();

            var owner = new OwnedQemuPreview(session, control, token, ioLifetime.Token);
            ownedQemuPreview = owner;
            SetRunControls();
            UpdatePreview(session, PreviewPhase.Running, "Grafični vmesnik je pripravljen. Ctrl+Alt+F preklopi prikaz.");
            monitor = FreestandingDisplayMonitor.TrackAsync(process, display ?? serial, initialMode, guiReady.Task, ioLifetime.Token);
            statusUpdates = TrackQemuStateAsync(owner, ioLifetime.Token);
            Task finished = await Task.WhenAny(exited, output, monitor, statusUpdates).WaitAsync(token);
            if (!exited.IsCompleted)
            {
                await finished;
                // QMP shutdown and stream closure can precede the process's exit.
                await exited.WaitAsync(TimeSpan.FromSeconds(2), token);
            }
        }
        finally
        {
            ownedQemuPreview = null;
            RefreshQemuPreviewControls();
            await StopOwnedQemuAsync(process, control);
            await ioLifetime.CancelAsync();
            foreach (Task? work in new[] { startup, startGuest, output, monitor, statusUpdates, diagnostics })
            {
                if (work is null)
                    continue;
                try { await work; }
                catch (Exception exception) when (IsFileError(exception) ||
                    exception is InvalidOperationException or TimeoutException or OperationCanceledException) { }
            }
            if (guiReady.Task.IsFaulted)
                _ = guiReady.Task.Exception;
        }
    }

    private static async Task WaitForGuestGraphicsAsync(Process process, FreestandingBootTimeline timeline, Task ready,
        Task exited, Task serialOutput, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task timeout = Task.Delay(GuestReadyDeadline, deadline.Token);
        try
        {
            await Task.WhenAny(ready, exited, serialOutput, timeout);
            token.ThrowIfCancellationRequested();
            if (ready.IsCompleted)
            {
                await ready;
                return;
            }
            if (exited.IsCompleted)
                throw ExitBeforeGuestReady(process, timeline);
            if (serialOutput.IsCompleted)
            {
                await serialOutput;
                throw new IOException("Serijska povezava se je zaprla pred sporočilom 'GUI ready'.");
            }
            if (timeline.RecordReadyTimeout(GuestReadyDeadline))
                throw new TimeoutException($"QEMU v {GuestReadyDeadline.TotalSeconds:0} sekundah ni poslal sporočila 'GUI ready'.");
            // The serial reader recorded the marker while the deadline was being observed.
            await ready.WaitAsync(token);
        }
        finally
        {
            await deadline.CancelAsync();
        }
    }

    private static IOException ExitBeforeGuestReady(Process process, FreestandingBootTimeline timeline)
    {
        timeline.RecordExitBeforeReady(process.ExitCode);
        return new IOException($"QEMU se je končal s kodo {process.ExitCode} pred sporočilom 'GUI ready'.");
    }

    private static async Task PreferScaledQemuDisplayAsync(ProcessStartInfo launch, CancellationToken token)
    {
        var probeInfo = new ProcessStartInfo(launch.FileName)
        {
            Arguments = "-display help",
            WorkingDirectory = launch.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process? probe = Process.Start(probeInfo);
        if (probe is null)
            return;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        using var stopRegistration = deadline.Token.Register(() => StopPreviewProcess(probe));
        Task<string[]> streams = Task.WhenAll(probe.StandardOutput.ReadToEndAsync(), probe.StandardError.ReadToEndAsync());
        string[] results;
        try
        {
            await probe.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            results = await streams.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            StopPreviewProcess(probe);
            await probe.WaitForExitAsync().ConfigureAwait(false);
            await streams.ConfigureAwait(false);
        }
        if (probe.ExitCode != 0 || !results.Any(result =>
                result.Split('\n').Any(line => string.Equals(line.Trim(), "sdl", StringComparison.Ordinal))))
            return;

        // The SDL renderer preserves the guest aspect ratio in fullscreen.
        launch.ArgumentList.Add("-display");
        launch.ArgumentList.Add("sdl,gl=off");
        launch.Environment["SDL_WINDOWS_DPI_AWARENESS"] = "permonitorv2";
        launch.Environment["SDL_WINDOWS_DPI_SCALING"] = "0";
    }

    private static void StopPreviewProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) when (process.HasExited) { }
    }

    private async Task ReadEmulatorOutputAsync(StreamReader reader, QemuPackageTransfer? transfer = null,
        CancellationToken token = default, Action<string>? onSerialLine = null)
    {
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            QueueOutput(OutputChannel.Preview, line + Environment.NewLine);
            onSerialLine?.Invoke(line);
            if (line == "ACAPP install ready")
                transfer?.EnableInstall();
            if (transfer is not null && line == "Waiting for application package on COM1.")
            {
                try
                {
                    if (!await transfer.SendPendingAsync(token).ConfigureAwait(false))
                        QueueOutput(OutputChannel.Preview, "V IDE izberi paket .acapp, nato ponovi ukaz PROC RECEIVE." + Environment.NewLine);
                }
                catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    if (!token.IsCancellationRequested)
                        QueueOutput(OutputChannel.Preview, "Paketa ni bilo mogoče poslati. " + exception.Message + Environment.NewLine);
                }
            }
        }
    }
}
