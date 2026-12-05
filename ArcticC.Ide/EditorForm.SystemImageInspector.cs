namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const string BootImageInspectorName = "Analizator zagonskih slik";
    private const string BootImageInspectorHint = "Preveri ali primerjaj zagonski sliki .bin in .elf";
    private readonly IdeIconButton bootImageInspectorButton = MakeCommandButton(IdeIcon.Search);
    private (string Root, string Path)? lastSystemImage;

    private void ShowBootImageInspector()
    {
        if (IsDocumentLocked)
            return;

        string directory = workspaceProjectRoot ?? explorer.RootPath ?? ProjectDialogStyle.DefaultLocation;
        string? initialImage = lastSystemImage is { } last &&
            string.Equals(last.Root, workspaceProjectRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(last.Path)
            ? last.Path : null;
        using var inspector = new BootImageInspectorDialog(directory, initialImage);
        inspector.ShowDialog(this);
    }
}
