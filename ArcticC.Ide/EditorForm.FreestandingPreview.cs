using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private CancellationTokenSource? pixelPreviewCancellation;
    private bool IsPixelPreviewing => pixelPreviewCancellation is not null;

    private async Task RunFreestandingPreviewAsync(string root, VisualPreview? browser = null)
    {
        string source = ProjectWorkspace.SourceFilePath(root);
        using var cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        if (browser is null)
            buildCancellation = cancellation;
        else
            pixelPreviewCancellation = cancellation;
        ClearProgramOutput();
        SetRunControls();
        status.Text = "Gradnja zagonske slike …";
        outputTimer.Start();

        DirectoryInfo? scratch = null;
        try
        {
            if (browser is not null)
            {
                await FreestandingBootPreview.RunBrowserAsync(root, browser.Address, browser.Port, TextWriter.Null,
                    token, url => BeginInvoke(() =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            QueueOutput(url.AbsoluteUri + Environment.NewLine);
                            LaunchVisualPreview(url);
                        }
                    }));
                return;
            }

            string qemu = FreestandingBootPreview.FindQemu();
            scratch = Directory.CreateTempSubdirectory("arcticc-ide-boot-");
            string binary = await Task.Run(() => FreestandingProjectImage.BuildInstallPreview(root,
                Path.Combine(scratch.FullName, "preview.bin"), token, acknowledgePreviewInput: false), token);
            token.ThrowIfCancellationRequested();

            var startInfo = new ProcessStartInfo(qemu)
            {
                WorkingDirectory = scratch.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                StandardInputEncoding = System.Text.Encoding.ASCII,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            Size initialMode = FreestandingDisplayMonitor.FitMode(Screen.FromControl(this).Bounds.Size);
            if (initialMode.IsEmpty)
                initialMode = new Size(FreestandingVisualLayout.ScreenWidth, FreestandingVisualLayout.ScreenHeight);
            string vga = FormattableString.Invariant($"VGA,xres={initialMode.Width},yres={initialMode.Height}");
            ProjectManifest manifest = ProjectManifest.Load(Path.Combine(root, ProjectManifest.ManifestFileName));
            using FreestandingDiskImage? storage = FreestandingDiskImage.Prepare(manifest.StorageImagePath);
            string? serialPipeName = storage is null ? null : $"arcticc-app-{Guid.NewGuid():N}";
            string? installerPipeName = storage is null ? null : $"arcticc-install-{Guid.NewGuid():N}";
            string[] arguments = ["-machine", "pc,accel=tcg", "-m", "32M", "-no-user-config", "-nodefaults",
                "-device", vga, "-nic", "none", "-rtc", "base=localtime,clock=host",
                "-monitor", "none", "-no-reboot", "-kernel", binary];
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);
            if (serialPipeName is not null)
            {
                // The Windows stdio backend translates input. Use a private duplex pipe for binary COM1 transfers.
                startInfo.ArgumentList.Add("-chardev");
                startInfo.ArgumentList.Add($"pipe,id=arcticc-serial,path={serialPipeName}");
            }
            startInfo.ArgumentList.Add("-serial");
            startInfo.ArgumentList.Add(serialPipeName is null ? "stdio" : "chardev:arcticc-serial");
            if (installerPipeName is not null)
            {
                startInfo.ArgumentList.Add("-chardev");
                startInfo.ArgumentList.Add($"pipe,id=arcticc-installer,path={installerPipeName}");
                startInfo.ArgumentList.Add("-serial");
                startInfo.ArgumentList.Add("chardev:arcticc-installer");
            }
            await PreferScaledQemuDisplayAsync(startInfo, token);
            // QEMU resets display options when it parses -display.
            startInfo.ArgumentList.Add("-full-screen");
            token.ThrowIfCancellationRequested();

            storage?.AppendQemuArguments(startInfo.ArgumentList);
            token.ThrowIfCancellationRequested();
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("QEMU se ni zagnal.");
            using var stopRegistration = token.Register(() => StopPreviewProcess(process));
            using var serialPipe = serialPipeName is null ? null
                : new NamedPipeClientStream(".", serialPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var installerPipe = installerPipeName is null ? null
                : new NamedPipeClientStream(".", installerPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                if (serialPipe is not null && installerPipe is not null)
                {
                    await Task.WhenAll(serialPipe.ConnectAsync(5000, token), installerPipe.ConnectAsync(5000, token));
                    qemuPackageTransfer = new QemuPackageTransfer(serialPipe, installerPipe);
                }
                using var serialReader = serialPipe is null ? null : new StreamReader(serialPipe, leaveOpen: true);
                SetRunControls();
                status.Text = "Predogled v QEMU · Ctrl+Alt+F za preklop";
                await RunEmulatorDisplayAsync(process, initialMode, serialReader, token);
                token.ThrowIfCancellationRequested();
                status.Text = process.ExitCode == 0 ? "Predogled zaprt" : $"Napaka QEMU · koda {process.ExitCode}";
            }
            finally
            {
                StopPreviewProcess(process);
                await process.WaitForExitAsync();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            status.Text = "Predogled ustavljen";
        }
        catch (LanguageException exception)
        {
            SourceSpan span = exception.Span;
            QueueOutput($"{span.FilePath ?? source}:{span.Line}:{span.Column} · {exception.Message}{Environment.NewLine}");
            status.Text = "Predogled ni uspel";
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is NativeCompilationException or Win32Exception or InvalidOperationException or TimeoutException or
                System.Net.Sockets.SocketException or ProjectManifestException)
        {
            QueueOutput($"{exception.Message}{Environment.NewLine}");
            status.Text = "Predogled ni uspel";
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
                    QueueOutput($"Začasne zagonske slike ni bilo mogoče odstraniti. {exception.Message}{Environment.NewLine}");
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
            SetRunControls();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private async Task RunEmulatorDisplayAsync(Process process, Size initialMode, StreamReader? serial, CancellationToken token)
    {
        var guiReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var displayLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task emulation = Task.WhenAll(process.WaitForExitAsync(),
            ReadEmulatorOutputAsync(serial ?? process.StandardOutput, guiReady, qemuPackageTransfer, token),
            serial is null ? Task.CompletedTask : ReadEmulatorOutputAsync(process.StandardOutput),
            ReadEmulatorOutputAsync(process.StandardError));
        Task monitor = FreestandingDisplayMonitor.TrackAsync(process, initialMode, guiReady.Task, displayLifetime.Token);
        try
        {
            if (await Task.WhenAny(emulation, monitor) == monitor)
                await monitor;
            await emulation;
        }
        finally
        {
            displayLifetime.Cancel();
            StopPreviewProcess(process);
            await process.WaitForExitAsync();
            await monitor;
        }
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

        using var stopRegistration = token.Register(() => StopPreviewProcess(probe));
        Task<string> output = probe.StandardOutput.ReadToEndAsync(token);
        Task<string> error = probe.StandardError.ReadToEndAsync(token);
        string[] results = await Task.WhenAll(output, error).ConfigureAwait(false);
        await probe.WaitForExitAsync(token).ConfigureAwait(false);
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

    private async Task ReadEmulatorOutputAsync(StreamReader reader, TaskCompletionSource? guiReady = null,
        QemuPackageTransfer? transfer = null, CancellationToken token = default)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            QueueOutput(line + Environment.NewLine);
            if (line == "GUI ready")
                guiReady?.TrySetResult();
            if (line == "ACAPP install ready")
                transfer?.EnableInstall();
            if (transfer is not null && line == "Waiting for application package on COM1.")
            {
                try
                {
                    if (!await transfer.SendPendingAsync(token).ConfigureAwait(false))
                        QueueOutput("V IDE izberi paket .acapp, nato ponovi ukaz PROC RECEIVE." + Environment.NewLine);
                }
                catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    if (!token.IsCancellationRequested)
                        QueueOutput("Paketa ni bilo mogoče poslati. " + exception.Message + Environment.NewLine);
                }
            }
        }
    }
}
