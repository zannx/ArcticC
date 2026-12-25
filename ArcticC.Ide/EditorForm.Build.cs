using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private CancellationTokenSource? buildCancellation;
    private bool IsBuilding => buildCancellation is not null;
    private bool IsDocumentLocked => (IsBuilding && !IsOsPreviewRunning) || IsDebugging || explorer.IsTransferring || closeWhenStopped;

    private bool PrepareNativeSource(string title, out EditorDocument document, out string source, string? preferredEntry = null)
    {
        document = activeDocument;
        source = string.Empty;
        if (!TryResolveProjectEntry(title, out EditorDocument? entry, preferredEntry))
            return false;

        document = entry;
        string? projectRoot = workspaceProjectRoot;
        string? entryPath = document.FilePath;
        if (document.IsDirty && entryPath is not null &&
            MessageBox.Show(this, $"Shranim spremembe pred prevajanjem?\n\n{entryPath}",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;

        if (!SaveDocument(document) || document.FilePath is not { } savedPath)
            return false;
        if (projectRoot is not null &&
            (!CheckProjectInputPath(document, entryPath, title) ||
                !PrepareProjectInputsForDisk(projectRoot, title, requiredFreestanding: false)))
            return false;

        source = savedPath;
        return true;
    }

    private async Task BuildDocumentAsync(string? preferredEntry = null, bool? debugBuild = null, NativeArchitecture? architecture = null)
    {
        if (!CanStartProgram || !PrepareNativeSource("Gradnja programa", out _, out string source, preferredEntry))
            return;

        bool debug = debugBuild ?? IsDebugBuildSelected;
        BuildPlatform platform = ResolveBuildPlatform(architecture);
        string configuration = $"{(debug ? "Debug" : "Release")} · {platform.Label}";
        string name = Path.GetFileNameWithoutExtension(source);
        string platformSuffix = platform.Architecture == NativeArchitecture.AnyCpu ? string.Empty : $"-{platform.Label}";
        using var dialog = new SaveFileDialog
        {
            Title = $"Shrani prevedeni .exe ({configuration})",
            InitialDirectory = Path.GetDirectoryName(source),
            FileName = $"{name}{(debug ? "-debug" : string.Empty)}{platformSuffix}.exe",
            Filter = "Windows program (*.exe)|*.exe",
            DefaultExt = "exe",
            AddExtension = true,
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string destination = dialog.FileName;
        bool replace = File.Exists(destination);
        if (replace && MessageBox.Show(this, $"Zamenjam obstoječi program?\n\n{destination}",
                "Gradnja programa", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
            != DialogResult.Yes)
            return;

        using var cancellation = new CancellationTokenSource();
        buildCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        ClearProgramOutput(OutputChannel.Build);
        ClearOperationProblems(BuildProblemSource);
        SetRunControls();
        status.Text = $"Gradnja · {configuration} …";

        try
        {
            bool incremental = incrementalBuild.Checked;
            string executable = await Task.Run(() => NativeCompiler.Compile(source, destination, gccPath: null,
                CompilationTarget.Native, debug, token, overwriteExistingFile: replace,
                architecture: platform.Architecture, incremental: incremental,
                backend: debug ? CompilerBackend.Gcc : CompilerBackend.Auto,
                reportBackend: message => QueueOutput(OutputChannel.Build, message + Environment.NewLine),
                reportBuild: message => QueueOutput(OutputChannel.Build, message + Environment.NewLine)), token);
            QueueOutput(OutputChannel.Build, $"Prevedeno ({configuration}) · {executable}{Environment.NewLine}");
            status.Text = $"Gradnja končana · {configuration}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            status.Text = "Gradnja ustavljena";
        }
        catch (LanguageException exception)
        {
            ReportLanguageProblem(BuildProblemSource, OutputChannel.Build, exception, source);
            status.Text = "Gradnja ni uspela";
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is NativeCompilationException or System.ComponentModel.Win32Exception)
        {
            ReportToolProblem(BuildProblemSource, OutputChannel.Build, exception);
            status.Text = "Gradnja ni uspela";
        }
        finally
        {
            buildCancellation = null;
            FlushOutput();
            SetRunControls();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }
}
