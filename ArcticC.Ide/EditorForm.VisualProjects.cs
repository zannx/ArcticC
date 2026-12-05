using System.ComponentModel;
using System.Diagnostics;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed record VisualPreview(string RootPath, string Address, int Port, bool OpenBrowser = true)
{
    internal Uri Url => new UriBuilder(Uri.UriSchemeHttp, Address, Port).Uri;
}

internal sealed partial class EditorForm
{
    private string? VisualProjectRoot => workspaceProjectRoot is { } root &&
        ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.LayoutFileName) is not null ? root : null;

    private void UpdateBrowserPreviewControl()
    {
        bool hasVisualProject = VisualProjectRoot is not null;
        SetCommandVisible(browserPreviewButton, hasVisualProject);
        browserPreviewButton.Enabled = hasVisualProject && CanStartProgram;
    }

    private void HostedPreviewReady(EditorRun run, PreviewSession session, Uri url, bool openBrowser)
    {
        if (!ReferenceEquals(run, activeRun) || activeCancellation is not { IsCancellationRequested: false })
            return;

        PreviewReady(session, url, openBrowser);
    }

    private void PreviewReady(PreviewSession session, Uri url, bool openBrowser)
    {
        if (UpdatePreview(session, PreviewPhase.Running, "Strežnik sprejema povezave.", url) && openBrowser)
            LaunchVisualPreview(url, OutputChannel.Preview);
    }

    private void PostPreviewCallback(Action callback)
    {
        if (!IsHandleCreated || IsDisposed || Disposing)
            return;
        try { BeginInvoke(callback); }
        catch (InvalidOperationException) when (!IsHandleCreated || IsDisposed || Disposing) { }
    }

    private void LaunchVisualPreview(Uri url, OutputChannel channel = OutputChannel.Program)
    {
        status.Text = $"Vmesnik · {url.Authority}";
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            QueueOutput(channel, $"Povezavo odpri v brskalniku. {exception.Message}{Environment.NewLine}");
        }
    }
}
