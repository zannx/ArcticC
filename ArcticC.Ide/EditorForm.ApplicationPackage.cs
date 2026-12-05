using System.ComponentModel;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly IdeIconButton applicationPackageButton = MakeCommandButton(IdeIcon.Package);
    private QemuPackageTransfer? qemuPackageTransfer;
    private CancellationTokenSource? appPackageCancellation;
    private bool appPackageBuildInProgress => appPackageCancellation is not null;
    private bool IsOsPreviewRunning => qemuPackageTransfer is not null;
    private bool CanBuildApplicationPackage => workspaceIsFreestanding && !IsDocumentLocked && !appPackageBuildInProgress &&
        (CanStartProgram || IsOsPreviewRunning) && ApplicationPackageSource is not null;

    private string? ApplicationPackageSource => documentPath is { } path &&
        string.Equals(Path.GetExtension(path), ".arcticc", StringComparison.OrdinalIgnoreCase) ? path :
        documentPath is { } layout && activeDocument.VisualEditor?.CurrentLayout?.Root.ProcessWindow == true
            ? ProjectWorkspace.ProcessSourcePath(layout) : null;

    private void ShowApplicationPackageMenu()
    {
        var menu = new ContextMenuStrip();
        var build = new IdeMenuItem("Prevedi v .acapp …", IdeIcon.Build) { Enabled = CanBuildApplicationPackage };
        build.Click += (_, _) => _ = BuildApplicationPackageAsync();
        var install = new IdeMenuItem("Namesti ali posodobi v QEMU …", IdeIcon.Download)
        {
            Enabled = CanBuildApplicationPackage && qemuPackageTransfer?.CanInstall == true,
        };
        install.Click += (_, _) => _ = BuildApplicationPackageAsync(install: true);
        var queue = new IdeMenuItem("Pripravi .acapp za QEMU …", IdeIcon.Upload) { Enabled = IsOsPreviewRunning };
        queue.Click += (_, _) => QueueApplicationPackage();
        menu.Items.AddRange([build, install, queue]);
        menu.Closed += (_, _) => menu.Dispose();
        menu.Show(applicationPackageButton, new Point(0, applicationPackageButton.Height));
    }

    private async Task BuildApplicationPackageAsync(bool install = false)
    {
        if (!CanBuildApplicationPackage || ApplicationPackageSource is not { } source)
            return;
        QemuPackageTransfer? transfer = install ? qemuPackageTransfer : null;
        if (install && transfer?.CanInstall != true)
            return;
        const string preparationTitle = "Gradnja aplikacije";
        if (FindOpenDocument(source) is { IsDirty: true } code &&
            (!SaveDocument(code) || !CheckProjectInputPath(code, source, preparationTitle)))
            return;
        string layoutPath = ProcessWindowLayout.SidecarPath(source);
        if (FindOpenDocument(layoutPath) is { } layout &&
            (!CommitVisualProperties(layout) || layout.IsDirty &&
                (!SaveDocument(layout) || !CheckProjectInputPath(layout, layoutPath, preparationTitle))))
            return;
        string? destination = null;
        bool replace = false;
        string? installId = null;
        ProcessPackageMetadata? metadata = null;
        if (install)
        {
            using var dialog = new ApplicationInstallForm(source);
            if (dialog.ShowDialog(this) != DialogResult.OK || qemuPackageTransfer != transfer)
                return;
            installId = dialog.InstallId;
            metadata = dialog.Metadata;
        }
        else
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Shrani aplikacijo ArcticC",
                InitialDirectory = Path.GetDirectoryName(source),
                FileName = Path.GetFileNameWithoutExtension(source) + ProcessPackage.Extension,
                Filter = "Aplikacija ArcticC (*.acapp)|*.acapp",
                DefaultExt = "acapp",
                AddExtension = true,
                OverwritePrompt = false,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            destination = dialog.FileName;
            replace = File.Exists(destination);
            if (replace && MessageBox.Show(this, $"Zamenjam obstoječi paket?\n\n{destination}", dialog.Title,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
        }
        bool ownsBuildState = buildCancellation is null;
        using var cancellation = ownsBuildState ? new CancellationTokenSource()
            : CancellationTokenSource.CreateLinkedTokenSource(buildCancellation!.Token);
        if (ownsBuildState)
            buildCancellation = cancellation;
        appPackageCancellation = cancellation;
        ClearProgramOutput(OutputChannel.Build, showOutput: !IsOsPreviewRunning);
        ClearOperationProblems(BuildProblemSource);
        SetRunControls();
        status.Text = "Gradnja aplikacije …";

        DirectoryInfo? scratch = null;
        try
        {
            if (install)
            {
                scratch = Directory.CreateTempSubdirectory("arcticc-app-install-");
                destination = Path.Combine(scratch.FullName, "app.acapp");
            }
            string package = await Task.Run(() => NativeCompiler.CompileProcessPackage(source, destination,
                cancellationToken: cancellation.Token, overwriteExistingFile: replace, metadata: metadata), cancellation.Token);
            if (transfer is null)
            {
                QueueOutput(OutputChannel.Build, $"Paket aplikacije · {package}{Environment.NewLine}");
                status.Text = "Aplikacija je prevedena";
            }
            else
            {
                status.Text = "Nameščanje aplikacije v QEMU …";
                PackageInstallResult result = await transfer.InstallAsync(installId!, ProcessPackage.Read(package), cancellation.Token);
                string message = result switch
                {
                    PackageInstallResult.Installed => $"{metadata!.Name} {metadata.Version} · /apps/{installId}.acapp",
                    PackageInstallResult.InvalidRequest => "Gost je zavrnil zahtevo za namestitev.",
                    PackageInstallResult.InvalidPackage => "Gost je zavrnil paket aplikacije.",
                    PackageInstallResult.StorageUnavailable => "Namestitev zahteva ArcticFS v2. V gostu zaženi convert C: /fs:arcticfs2.",
                    _ => "Paketa ni bilo mogoče zapisati. Preveri prosti prostor in dovoljenja v /apps.",
                };
                QueueOutput(OutputChannel.Build, message + Environment.NewLine);
                if (result != PackageInstallResult.Installed)
                    ReportOperationProblem(BuildProblemSource, message);
                status.Text = result == PackageInstallResult.Installed ? "Aplikacija je nameščena" : "Namestitev ni uspela";
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            status.Text = install ? "Namestitev je ustavljena" : "Gradnja aplikacije je ustavljena";
        }
        catch (LanguageException exception)
        {
            ReportLanguageProblem(BuildProblemSource, OutputChannel.Build, exception, source);
            status.Text = install ? "Namestitev ni uspela" : "Gradnja aplikacije ni uspela";
        }
        catch (Exception exception) when (IsFileError(exception) || exception is NativeCompilationException or Win32Exception)
        {
            ReportToolProblem(BuildProblemSource, OutputChannel.Build, exception);
            status.Text = install ? "Namestitev ni uspela" : "Gradnja aplikacije ni uspela";
        }
        finally
        {
            if (scratch is not null)
            {
                try { FreestandingBootPreview.DeleteWorkspace(scratch); }
                catch (Exception exception) when (IsFileError(exception))
                {
                    QueueOutput(OutputChannel.Build, exception.Message + Environment.NewLine);
                }
            }
            appPackageCancellation = null;
            if (ownsBuildState)
                buildCancellation = null;
            if (!IsDisposed && !Disposing)
            {
                FlushOutput();
                SetRunControls();
                if (closeWhenStopped && !IsProgramActive)
                    BeginInvoke(Close);
            }
        }
    }

    private void QueueApplicationPackage()
    {
        if (qemuPackageTransfer is not { } transfer)
            return;
        using var dialog = new OpenFileDialog
        {
            Title = "Izberi aplikacijo za prenos v QEMU",
            InitialDirectory = workspaceProjectRoot,
            Filter = "Aplikacija ArcticC (*.acapp)|*.acapp",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || qemuPackageTransfer != transfer)
            return;
        try
        {
            transfer.Queue(ProcessPackage.Read(dialog.FileName));
            status.Text = "Paket čaka na ukaz PROC RECEIVE v QEMU";
            QueueOutput(OutputChannel.Preview, $"V terminalu QEMU vnesi PROC RECEIVE \"C:\\{Path.GetFileName(dialog.FileName)}\"{Environment.NewLine}");
        }
        catch (Exception exception) when (IsFileError(exception) || exception is NativeCompilationException)
        {
            ShowFileError("Paketa ni bilo mogoče pripraviti.", exception);
        }
    }

    private sealed class QemuPackageTransfer(Stream serial, Stream installer)
    {
        private byte[]? pending;
        private int installReady;
        internal bool CanInstall => Volatile.Read(ref installReady) == 1;

        internal void EnableInstall() => Interlocked.CompareExchange(ref installReady, 1, 0);

        internal async Task<PackageInstallResult> InstallAsync(string id, byte[] package, CancellationToken cancellationToken)
        {
            if (!CanInstall)
                throw new IOException("Kanal za namestitev v QEMU ni na voljo.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                return await ProcessPackage.InstallAsync(installer, id, package, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                Interlocked.Exchange(ref installReady, -1);
                throw new IOException("QEMU ni pravočasno potrdil namestitve. Pred ponovnim prenosom znova zaženi predogled.", exception);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                Interlocked.Exchange(ref installReady, -1);
                throw new IOException("QEMU je zaprl kanal za namestitev.", exception);
            }
        }

        internal void Queue(byte[] package) => Interlocked.Exchange(ref pending, package);

        internal async Task<bool> SendPendingAsync(CancellationToken cancellationToken)
        {
            byte[]? package = Interlocked.Exchange(ref pending, null);
            if (package is null)
                return false;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await ProcessPackage.SendAsync(serial, package, timeout.Token).ConfigureAwait(false);
            return true;
        }
    }
}
