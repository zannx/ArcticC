using System.ComponentModel;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private Task BuildWorkspaceAsync()
    {
        if (!CanStartProgram || !TryReadSelectedProjectTarget("Gradnja projekta", out bool freestanding))
            return Task.CompletedTask;

        return freestanding && workspaceProjectRoot is { } root ? BuildSystemImageAsync(root) : BuildDocumentAsync();
    }

    private bool PrepareProjectInputsForDisk(string root, string title, bool requiredFreestanding)
    {
        if (!PrepareOpenWorkspaceInputs(root, title) || !TryReadSelectedProjectTarget(title, out bool freestanding))
            return false;
        if (string.Equals(workspaceProjectRoot, root, StringComparison.OrdinalIgnoreCase) && freestanding == requiredFreestanding)
            return true;

        MessageBox.Show(this, "Cilj projekta se je med pripravo spremenil. Ponovno izberi ukaz.", title,
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    private bool PrepareOpenWorkspaceInputs(string root, string title)
    {
        foreach (EditorDocument document in OpenDocuments.ToArray())
        {
            if (document.FilePath is not { } path || !ProjectEntries.ContainsPath(root, path, isFolder: true))
                continue;
            if (!ConfirmSave(document) || !CheckProjectInputPath(document, path, title))
                return false;
        }
        return true;
    }

    private bool CheckProjectInputPath(EditorDocument document, string? originalPath, string title)
    {
        if (string.Equals(document.FilePath, originalPath, StringComparison.OrdinalIgnoreCase))
            return true;

        MessageBox.Show(this,
            $"Spremembe so shranjene v kopiji. Projekt še vedno uporablja prvotno datoteko.\n\n{originalPath}\n\nPred nadaljevanjem uredi datoteko ali sklic v projektu.",
            title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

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
        if (!PrepareProjectInputsForDisk(root, "Gradnja zagonske slike", requiredFreestanding: true))
            return;

        using var cancellation = new CancellationTokenSource();
        buildCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        ClearProgramOutput(OutputChannel.Build);
        ClearOperationProblems(BuildProblemSource);
        SetRunControls();
        status.Text = "Gradnja zagonske slike …";
        try
        {
            string image = await Task.Run(() => FreestandingProjectImage.Build(root, destination,
                cancellationToken: token, overwriteExistingFile: replace, format: format.Value), token);
            lastSystemImage = (root, image);
            QueueOutput(OutputChannel.Build, $"Zagonska slika · {image}{Environment.NewLine}");
            status.Text = "Zagonska slika zgrajena";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            status.Text = "Gradnja ustavljena";
        }
        catch (LanguageException exception)
        {
            ReportLanguageProblem(BuildProblemSource, OutputChannel.Build, exception, ProjectWorkspace.SourceFilePath(root));
            status.Text = "Gradnja slike ni uspela";
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is NativeCompilationException or ProjectManifestException or Win32Exception)
        {
            ReportToolProblem(BuildProblemSource, OutputChannel.Build, exception);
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
