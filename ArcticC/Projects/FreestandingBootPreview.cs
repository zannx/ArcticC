using System.Net;
using ArcticC.Compiler;

namespace ArcticC.Projects;

internal static class FreestandingBootPreview
{
    internal static string ReferenceDisplayDevice => FormattableString.Invariant(
        $"VGA,xres={FreestandingVisualLayout.ScreenWidth},yres={FreestandingVisualLayout.ScreenHeight}");

    internal static async Task RunBrowserAsync(string root, string address, int port, TextWriter output,
        CancellationToken token, Action<Uri>? onReady = null, Action<FreestandingPreviewStatus>? onStatus = null)
    {
        if (!IPAddress.IsLoopback(VisualHttp.ParseAddress(address)))
            throw new ArgumentException("The pixel preview requires localhost or a loopback IPv4 address.", nameof(address));

        string manifestPath = Path.Combine(root, ProjectManifest.ManifestFileName);
        ProjectManifest manifest = ProjectManifest.Load(manifestPath);
        if (!manifest.IsFreestanding)
            throw new ProjectManifestException("The pixel preview requires a freestanding visual project.", manifestPath);

        await using var preview = new FreestandingReloadingPreview(root, FindQemu(), TextWriter.Synchronized(output), onStatus);
        await preview.StartAsync(token).ConfigureAwait(false);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task host = FreestandingPixelPreview.RunAsync(preview, address, port, output, lifetime.Token, onReady);
        Task reload = preview.WatchAsync(lifetime.Token);
        Task completed = await Task.WhenAny(host, reload).ConfigureAwait(false);
        try
        {
            await completed.ConfigureAwait(false);
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            try { await (completed == host ? reload : host).ConfigureAwait(false); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
    }

    internal static string Compile(string root, string workspace, CancellationToken token, bool acknowledgePreviewInput = false) =>
        FreestandingProjectImage.BuildPreview(root, Path.Combine(workspace, "preview.bin"), token, acknowledgePreviewInput);

    internal static void DeleteWorkspace(DirectoryInfo workspace)
    {
        foreach (FileInfo file in workspace.EnumerateFiles())
            file.Delete();
        workspace.Delete();
    }

    internal static string FindQemu()
    {
        if (Environment.GetEnvironmentVariable("ARCTICC_QEMU") is { Length: > 0 } configured)
        {
            if (Path.IsPathFullyQualified(configured) && File.Exists(configured))
                return configured;
            throw new IOException("ARCTICC_QEMU must be the full path to an existing QEMU executable.");
        }

        string suffix = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        string[] names = ["qemu-system-i386" + suffix, "qemu-system-x86_64" + suffix];
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            foreach (string name in names)
            {
                string candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        throw new IOException("QEMU was not found. Add it to PATH or set ARCTICC_QEMU to its full path.");
    }
}
