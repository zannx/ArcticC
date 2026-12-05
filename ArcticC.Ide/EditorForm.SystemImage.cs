using System.ComponentModel;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private Task BuildWorkspaceAsync() => workspaceIsFreestanding && workspaceProjectRoot is { } root
        ? BuildSystemImageAsync(root)
        : BuildDocumentAsync();

    private async Task BuildSystemImageAsync(string root)
    {
        if (!CanStartProgram)
            return;

        string suggestedName = Path.GetFileName(root);
        using var dialog = new SaveFileDialog
        {
            Title = "Shrani zagonsko sliko sistema",
            InitialDirectory = root,
            FileName = suggestedName,
            Filter = "Multiboot slika (*.bin)|*.bin|Multiboot ELF (*.elf)|*.elf",
            DefaultExt = "bin",
            AddExtension = true,
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string destination = dialog.FileName;
        BootImageFormat? format = Path.GetExtension(destination).ToLowerInvariant() switch
        {
            ".bin" => BootImageFormat.Multiboot,
            ".elf" => BootImageFormat.Elf,
            _ => null,
        };
        if (format is null)
        {
            MessageBox.Show(this, "Izberi ime s končnico .bin ali .elf.", dialog.Title,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        bool replace = File.Exists(destination);
        if (replace && MessageBox.Show(this, $"Zamenjam obstoječo sliko?\n\n{destination}", dialog.Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        if (!SaveVisualWorkspace(root))
            return;

        using var cancellation = new CancellationTokenSource();
        buildCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        ClearProgramOutput();
        SetRunControls();
        status.Text = "Gradnja zagonske slike …";
        try
        {
            string image = await Task.Run(() => FreestandingProjectImage.Build(root, destination,
                cancellationToken: token, overwriteExistingFile: replace, format: format.Value), token);
            QueueOutput($"Zagonska slika · {image}{Environment.NewLine}");
            status.Text = "Zagonska slika zgrajena";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            status.Text = "Gradnja ustavljena";
        }
        catch (LanguageException exception)
        {
            SourceSpan span = exception.Span;
            string source = span.FilePath ?? ProjectWorkspace.SourceFilePath(root);
            QueueOutput($"{source}:{span.Line}:{span.Column} · {exception.Message}{Environment.NewLine}");
            status.Text = "Gradnja slike ni uspela";
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is NativeCompilationException or ProjectManifestException or Win32Exception)
        {
            QueueOutput($"{exception.Message}{Environment.NewLine}");
            status.Text = "Gradnja slike ni uspela";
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
