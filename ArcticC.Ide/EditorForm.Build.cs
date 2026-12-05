using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private CancellationTokenSource? buildCancellation;
    private bool IsBuilding => buildCancellation is not null;
    private bool IsDocumentLocked => (IsBuilding && !IsOsPreviewRunning) || IsDebugging || explorer.IsTransferring || closeWhenStopped;

    private bool PrepareNativeSource(string title)
    {
        if (workspaceIsFreestanding || activeDocument.IsVisualLayout)
            return false;
        if (documentPath is null)
            return SaveDocument();
        if (!activeDocument.IsDirty)
            return true;

        return MessageBox.Show(this, "Želiš pred prevajanjem shraniti spremembe?",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes && SaveDocument();
    }

    private async Task BuildDocumentAsync()
    {
        if (!CanStartProgram || !PrepareNativeSource("Gradnja programa"))
            return;

        string source = documentPath!;
        bool debug = IsDebugBuildSelected;
        BuildPlatform platform = SelectedBuildPlatform;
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
        ClearProgramOutput();
        SetRunControls();
        status.Text = $"Gradnja · {configuration} …";

        try
        {
            string executable = await Task.Run(() => NativeCompiler.Compile(source, destination, gccPath: null,
                CompilationTarget.Native, debug, token, overwriteExistingFile: replace,
                architecture: platform.Architecture), token);
            QueueOutput($"Prevedeno ({configuration}) · {executable}{Environment.NewLine}");
            status.Text = $"Gradnja končana · {configuration}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            status.Text = "Gradnja ustavljena";
        }
        catch (LanguageException exception)
        {
            SourceSpan span = exception.Span;
            QueueOutput($"{span.FilePath ?? source}:{span.Line}:{span.Column} · {exception.Message}{Environment.NewLine}");
            status.Text = "Gradnja ni uspela";
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is NativeCompilationException or System.ComponentModel.Win32Exception)
        {
            QueueOutput($"{exception.Message}{Environment.NewLine}");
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
