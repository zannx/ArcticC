using System.ComponentModel;
using System.Security.Cryptography;
using System.Threading.Channels;
using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Projects;

internal sealed record FreestandingPreviewStatus(int Generation, string Phase, string? Message);

internal sealed class FreestandingReloadingPreview : IAsyncDisposable
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly string root;
    private readonly string qemu;
    private readonly TextWriter log;
    private readonly Action<FreestandingPreviewStatus>? onStatus;
    private readonly FileSystemWatcher watcher;
    private readonly Dictionary<string, FileSystemWatcher> externalWatchers = new(PathComparer);
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(1);
    private readonly SemaphoreSlim guestGate = new(1, 1);
    private FreestandingPreviewStatus status = new(0, "building", null);
    private FreestandingQemuSession? guest;
    private PreparedImage? activeImage;
    private SourceVersion? lastAttempt;

    internal FreestandingReloadingPreview(string root, string qemu, TextWriter log, Action<FreestandingPreviewStatus>? onStatus = null)
    {
        this.root = root;
        this.qemu = qemu;
        this.log = log;
        this.onStatus = onStatus;
        watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Changed += OnChange;
        watcher.Created += OnChange;
        watcher.Deleted += OnChange;
        watcher.Renamed += OnRename;
        watcher.Error += (_, _) => SignalChange();
        watcher.EnableRaisingEvents = true;
    }

    internal FreestandingPreviewStatus Status => Volatile.Read(ref status);

    internal async Task StartAsync(CancellationToken token)
    {
        lastAttempt = ReadVersion();
        activeImage = await BuildImageAsync(lastAttempt, token).ConfigureAwait(false);
        guest = await StartImageAsync(activeImage, token).ConfigureAwait(false);
        SetStatus("ready", restarted: true);
    }

    internal async Task WatchAsync(CancellationToken token)
    {
        // Observe only the current guest. ReloadAsync owns and awaits any intentional replacement.
        while (await WaitForChangeAsync(changes.Reader, guest?.Exit, token).ConfigureAwait(false))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(180), token).ConfigureAwait(false);
            if (guest?.Exit is { IsCompleted: true } exited)
            {
                await ObserveGuestExitAsync(exited, token).ConfigureAwait(false);
                return;
            }

            while (changes.Reader.TryRead(out _)) { }
            await ReloadAsync(token).ConfigureAwait(false);
        }
    }

    internal static async Task<bool> WaitForChangeAsync(ChannelReader<bool> changes, Task<int>? guestExit, CancellationToken token)
    {
        if (guestExit is null)
            return await changes.WaitToReadAsync(token).ConfigureAwait(false);

        // A non-consuming wait leaves each file change available to the next reader.
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task<bool> change = changes.WaitToReadAsync(waiting.Token).AsTask();
        await Task.WhenAny(change, guestExit).ConfigureAwait(false);
        if (!guestExit.IsCompleted)
            return await change.ConfigureAwait(false);

        await waiting.CancelAsync().ConfigureAwait(false);
        try { await change.ConfigureAwait(false); }
        catch (OperationCanceledException) when (waiting.IsCancellationRequested) { }

        await ObserveGuestExitAsync(guestExit, token).ConfigureAwait(false);
        return false;
    }

    private static async Task ObserveGuestExitAsync(Task<int> guestExit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int exitCode = await guestExit.ConfigureAwait(false);
        if (exitCode != 0)
            throw new IOException($"QEMU closed with exit code {exitCode}.");
    }

    private async Task ReloadAsync(CancellationToken token)
    {
        PreparedImage? candidate = null;
        try
        {
            SourceVersion version = ReadVersion();
            if (version == activeImage?.Version && guest is { IsRunning: true })
            {
                lastAttempt = version;
                SetStatus("ready");
                return;
            }
            if (version == lastAttempt && version != activeImage?.Version)
                return;

            lastAttempt = version;
            SetStatus("building");
            candidate = await BuildImageAsync(version, token).ConfigureAwait(false);
            if (ReadVersion() != version)
            {
                lastAttempt = null;
                SignalChange();
                return;
            }

            await ReplaceGuestAsync(candidate, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsPreviewFailure(exception) && !token.IsCancellationRequested)
        {
            string message = DescribeError(exception);
            SetStatus("error", message);
            await log.WriteLineAsync($"Preview reload failed. {message}").ConfigureAwait(false);
        }
        finally
        {
            if (candidate is not null && !ReferenceEquals(activeImage, candidate))
                await DeleteImageAsync(candidate).ConfigureAwait(false);
        }
    }

    private async Task ReplaceGuestAsync(PreparedImage candidate, CancellationToken token)
    {
        await guestGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            SetStatus("restarting");
            PreparedImage? previousImage = activeImage;
            if (guest is { } previousGuest)
            {
                guest = null;
                await previousGuest.DisposeAsync().ConfigureAwait(false);
            }

            try
            {
                guest = await StartImageAsync(candidate, token).ConfigureAwait(false);
            }
            catch (Exception replacementError) when (
                previousImage is not null && IsPreviewFailure(replacementError) && !token.IsCancellationRequested)
            {
                try
                {
                    guest = await StartImageAsync(previousImage, token).ConfigureAwait(false);
                    SetStatus("restarting", restarted: true);
                }
                catch (Exception recoveryError) when (IsPreviewFailure(recoveryError) && !token.IsCancellationRequested)
                {
                    throw new IOException($"{replacementError.Message} Could not restore the previous image. {recoveryError.Message}",
                        recoveryError);
                }
                throw;
            }

            activeImage = candidate;
            SetStatus("ready", restarted: true);
            if (previousImage is not null)
                await DeleteImageAsync(previousImage).ConfigureAwait(false);
        }
        finally
        {
            guestGate.Release();
        }
    }

    internal async Task<byte[]> CaptureAsync(CancellationToken token)
    {
        await guestGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (guest is not { } current)
                throw new IOException("The framebuffer preview is unavailable.");
            return await current.CaptureAsync(token).ConfigureAwait(false);
        }
        finally
        {
            guestGate.Release();
        }
    }

    internal Task<bool> ClickAsync(int x, int y, int? generation, CancellationToken token, bool rightButton = false) =>
        SendInputAsync(current => current.ClickAsync(x, y, token, rightButton), generation, token);

    internal Task<bool> KeyAsync(string key, int? generation, CancellationToken token) =>
        SendInputAsync(current => current.KeyAsync(key, token), generation, token);

    private async Task<bool> SendInputAsync(Func<FreestandingQemuSession, Task> send, int? generation, CancellationToken token)
    {
        await guestGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (guest is not { IsRunning: true } current || generation is int expected && expected != Status.Generation)
                return false;
            await send(current).ConfigureAwait(false);
            return true;
        }
        finally
        {
            guestGate.Release();
        }
    }

    private async Task<PreparedImage> BuildImageAsync(SourceVersion version, CancellationToken token)
    {
        DirectoryInfo workspace = Directory.CreateTempSubdirectory("arcticc-pixel-preview-");
        try
        {
            string path = await Task.Run(() => FreestandingBootPreview.Compile(root, workspace.FullName, token,
                acknowledgePreviewInput: true), token).ConfigureAwait(false);
            return new PreparedImage(workspace, path, version);
        }
        catch
        {
            await DeleteWorkspaceAsync(workspace).ConfigureAwait(false);
            throw;
        }
    }

    private Task<FreestandingQemuSession> StartImageAsync(PreparedImage image, CancellationToken token)
    {
        // Replacements reach this point after the previous guest has stopped and released its storage lease.
        return FreestandingQemuSession.StartAsync(qemu, image.Path, image.Workspace.FullName, token,
            image.Version.StorageImagePath);
    }

    private Task DeleteImageAsync(PreparedImage image) => DeleteWorkspaceAsync(image.Workspace);

    private async Task DeleteWorkspaceAsync(DirectoryInfo workspace)
    {
        try { FreestandingBootPreview.DeleteWorkspace(workspace); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await log.WriteLineAsync($"Could not remove the temporary preview. {exception.Message}").ConfigureAwait(false);
        }
    }

    private SourceVersion ReadVersion()
    {
        string entry = FreestandingProjectImage.GetSourcePath(root);
        string? boot = ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.BootLayoutFileName);
        string? desktop = ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.DesktopLayoutFileName);
        string manifestPath = Path.Combine(root, ProjectManifest.ManifestFileName);
        ProjectManifest manifest = ProjectManifest.Load(manifestPath);
        if (!manifest.IsFreestanding)
            throw new ProjectManifestException("The pixel preview requires a freestanding visual project.", manifestPath);
        var files = new HashSet<string>(PathComparer)
        {
            entry,
            manifestPath,
            ProjectWorkspace.VisualFilePath(root, ProjectWorkspace.LayoutFileName),
        };
        files.UnionWith(manifest.Applications.Values);
        files.UnionWith(manifest.Applications.Values.Select(ProcessWindowLayout.SidecarPath).Where(File.Exists));
        bool complete = false;
        try
        {
            FreestandingModules.ObserveImports(entry, path => files.Add(path));
            if (boot is not null)
                files.Add(boot);
            if (desktop is not null)
            {
                files.Add(desktop);
                files.UnionWith(FreestandingVisualLayout.GetDesktopWallpaperImagePaths(desktop));
                files.UnionWith(FreestandingVisualLayout.GetApplicationLayoutPaths(desktop));
            }
            foreach (string layout in files.Where(path => path.EndsWith(ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase)).ToArray())
                files.UnionWith(FreestandingVisualLayout.GetWidgetImagePaths(layout));
            complete = true;
        }
        finally
        {
            UpdateExternalWatchers(files, complete);
        }

        string inputs = string.Join('\n', files.Order(StringComparer.Ordinal).Select(path => $"{HashSource(path)} {path}"));
        return new SourceVersion(inputs, boot is not null ? HashBootMedia(boot) : null, manifest.StorageImagePath);
    }

    private void UpdateExternalWatchers(HashSet<string> files, bool complete)
    {
        if (complete)
        {
            foreach (string previous in externalWatchers.Keys.Where(path => !files.Contains(path)).ToArray())
            {
                externalWatchers[previous].Dispose();
                externalWatchers.Remove(previous);
            }
        }

        foreach (string path in files)
        {
            string relative = Path.GetRelativePath(root, path);
            bool outside = Path.IsPathRooted(relative) || relative == ".." ||
                relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
            if (!outside || externalWatchers.ContainsKey(path) || Path.GetDirectoryName(path) is not { } directory ||
                !Directory.Exists(directory))
                continue;

            var dependency = new FileSystemWatcher(directory, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            dependency.Changed += (_, _) => SignalChange();
            dependency.Created += (_, _) => SignalChange();
            dependency.Deleted += (_, _) => SignalChange();
            dependency.Renamed += OnRename;
            dependency.Error += (_, _) => SignalChange();
            try
            {
                dependency.EnableRaisingEvents = true;
                externalWatchers.Add(path, dependency);
            }
            catch
            {
                dependency.Dispose();
                throw;
            }
        }
    }

    private static string? HashBootMedia(string path)
    {
        try
        {
            VisualMarkup boot = VisualMarkup.Load(path);
            if (boot.Root.Image is null && boot.Root.Animation is null && boot.Root.AnimationImage is null)
                return boot.StarFlight is null ? null : ReadOptionalLayoutHash(
                    Path.Combine(Path.GetDirectoryName(path)!, ProjectWorkspace.BootArtworkFileName));

            (string? image, string[] frames) = BootMedia.FindSources(path, boot.Root);
            string[] hashes = (image is null ? frames.AsEnumerable() : frames.Prepend(image)).Select(HashSource).ToArray();
            return string.Join(':', hashes);
        }
        catch (VisualMarkupException exception)
        {
            throw new NativeCompilationException(exception.Message);
        }
    }

    private static string? ReadOptionalLayoutHash(string path)
    {
        try { return HashSource(path); }
        catch (FileNotFoundException) { return null; }
    }

    private static string HashSource(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private void OnChange(object sender, FileSystemEventArgs change)
    {
        if (IsSource(change.Name) || change.ChangeType is WatcherChangeTypes.Created or WatcherChangeTypes.Deleted)
            SignalChange();
    }

    private void OnRename(object sender, RenamedEventArgs change)
    {
        SignalChange();
    }

    private static bool IsSource(string? name)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.GetFileName(name), ProjectManifest.ManifestFileName, comparison) ||
            Path.GetExtension(name)?.ToLowerInvariant() is ".arcticc" or ProjectWorkspace.LayoutExtension or ".png" or ".svg" or ".pgm";
    }

    private static bool IsPreviewFailure(Exception exception) => exception is IOException or UnauthorizedAccessException or
        LanguageException or NativeCompilationException or Win32Exception or ProjectManifestException;

    private static string DescribeError(Exception exception)
    {
        if (exception is not LanguageException language)
            return exception.Message;
        SourceSpan span = language.Span;
        return $"{Path.GetFileName(span.FilePath)}:{span.Line}:{span.Column}: {language.Message}";
    }

    private void SignalChange() => changes.Writer.TryWrite(true);

    private void SetStatus(string phase, string? message = null, bool restarted = false)
    {
        var next = new FreestandingPreviewStatus(Status.Generation + (restarted ? 1 : 0), phase, message);
        Volatile.Write(ref status, next);
        onStatus?.Invoke(next);
    }

    public async ValueTask DisposeAsync()
    {
        watcher.Dispose();
        foreach (FileSystemWatcher dependency in externalWatchers.Values)
            dependency.Dispose();
        try
        {
            if (guest is not null)
                await guest.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (activeImage is not null)
                await DeleteImageAsync(activeImage).ConfigureAwait(false);
            guestGate.Dispose();
        }
    }

    private sealed record SourceVersion(string Inputs, string? BootArtworkHash, string? StorageImagePath);
    private sealed record PreparedImage(DirectoryInfo Workspace, string Path, SourceVersion Version);
}
