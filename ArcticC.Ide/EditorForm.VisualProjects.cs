using System.ComponentModel;
using System.Diagnostics;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed record VisualPreview(string RootPath, string Address, int Port)
{
    internal Uri Url => new UriBuilder(Uri.UriSchemeHttp, Address, Port).Uri;
}

internal sealed partial class EditorForm
{
    private string? VisualProjectRoot => workspaceProjectRoot is { } root &&
        ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.LayoutFileName) is not null &&
        (documentPath is null || ProjectEntries.ContainsPath(root, documentPath, isFolder: true)) ? root : null;

    private void UpdateBrowserPreviewControl()
    {
        bool hasVisualProject = VisualProjectRoot is not null;
        browserPreviewButton.Visible = hasVisualProject;
        browserPreviewButton.Enabled = hasVisualProject && CanStartProgram;
    }

    private bool SaveVisualWorkspace(string root) => OpenDocuments.ToArray().All(document =>
        document.FilePath is not { } path || !ProjectEntries.ContainsPath(root, path, isFolder: true) || ConfirmSave(document));

    private void OpenVisualPreview(EditorRun run, Uri url)
    {
        if (!ReferenceEquals(run, activeRun) || activeCancellation is not { IsCancellationRequested: false })
            return;

        LaunchVisualPreview(url);
    }

    private void LaunchVisualPreview(Uri url)
    {
        status.Text = $"Vmesnik · {url.Authority}";
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            QueueOutput($"Povezavo odpri v brskalniku. {exception.Message}{Environment.NewLine}");
        }
    }
}
