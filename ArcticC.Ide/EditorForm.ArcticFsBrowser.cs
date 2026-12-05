using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const string ArcticFsBrowserName = "Brskalnik ArcticFS";
    private const string ArcticFsBrowserHint = "Odpri navidezni disk ArcticFS samo za branje";
    private readonly IdeIconButton arcticFsBrowserButton = MakeCommandButton(IdeIcon.OpenFile);

    private void ShowArcticFsBrowser()
    {
        if (IsDocumentLocked)
            return;

        string directory = workspaceProjectRoot ?? explorer.RootPath ?? ProjectDialogStyle.DefaultLocation;
        string? initialImage = null;
        if (workspaceIsFreestanding && workspaceProjectRoot is { } root)
        {
            try
            {
                string? storage = ProjectManifest.Load(Path.Combine(root, ProjectManifest.ManifestFileName)).StorageImagePath;
                if (storage is not null && File.Exists(storage))
                    initialImage = storage;
            }
            catch (Exception exception) when (IsFileError(exception) || exception is ProjectManifestException) { }
        }
        using var browser = new ArcticFsBrowserDialog(directory, initialImage);
        browser.ShowDialog(this);
    }
}
