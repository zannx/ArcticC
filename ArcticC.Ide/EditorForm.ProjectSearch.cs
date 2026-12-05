using System.Diagnostics;
using System.Text.RegularExpressions;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int ProjectSearchMaximumFileBytes = 2 * 1024 * 1024;
    private const int ProjectSearchMaximumTotalBytes = 64 * 1024 * 1024;
    private const int ProjectSearchMaximumHits = 500;
    private const int ProjectSearchMaximumPreviewCharacters = 16 * 1024 * 1024;
    private const int ProjectSearchMaximumEditedFiles = 24;
    private static readonly TimeSpan ProjectSearchMaximumDuration = TimeSpan.FromSeconds(8);

    private sealed record ProjectReplacement(EditorDocument? Document, DiskDocumentContents? Disk,
        string Path, string Updated);

    private void ShowProjectSearch()
    {
        if (IsDocumentLocked)
            return;
        if ((workspaceProjectRoot ?? explorer.RootPath) is not { } root)
        {
            MessageBox.Show(this, "Za iskanje najprej odpri projekt ali mapo.", "Iskanje po projektu",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var buffers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        int remainingCharacters = ProjectSearchMaximumTotalBytes / sizeof(char);
        foreach (EditorDocument document in OpenDocuments.OrderBy(document => document != activeDocument))
        {
            if (document.FilePath is not { } path || !IsQuickOpenSource(path) ||
                !ProjectEntries.ContainsPath(root, path, isFolder: true))
                continue;

            string? source = document.Editor.TextLength <= Math.Min(ProjectSearchMaximumFileBytes, remainingCharacters)
                ? document.Editor.Text : null;
            if (source is not null && source.Length <= remainingCharacters)
                remainingCharacters -= source.Length;
            else
                source = null;
            buffers.TryAdd(path, source);
        }

        string selection = activeDocument.VisualEditor?.ShowingDesigner == true || editor.SelectionLength > 120
            ? string.Empty : editor.SelectedText;
        if (selection.Contains('\r') || selection.Contains('\n'))
            selection = string.Empty;

        using var search = new ProjectSearchDialog(selection,
            (request, cancellation) => SearchProjectText(root, buffers, request, cancellation));
        if (search.ShowDialog(this) != DialogResult.OK || IsDocumentLocked)
            return;
        if (search.SelectedReplacements.Count != 0)
            ApplyProjectReplacements(root, search.SelectedReplacements);
        else if (search.SelectedHit is { } hit)
            OpenProjectSearchHit(root, hit);
    }

    private static ProjectSearchOutput SearchProjectText(string root, IReadOnlyDictionary<string, string?> buffers,
        ProjectSearchRequest request, CancellationToken cancellation)
    {
        var matcher = new ProjectTextSearch(request.Query, request.MatchCase, request.UseRegex, request.Replacement);
        ProjectGlob[] includes = ParseProjectSearchFilters(request.Include);
        ProjectGlob[] excludes = ParseProjectSearchFilters(request.Exclude);
        var hits = new List<ProjectSearchHit>();
        var changes = new List<ProjectSearchChange>();
        int skipped = 0;
        int previewCharacters = 0;
        bool previewLimited = false;
        long remainingBytes = ProjectSearchMaximumTotalBytes;
        long startTime = Stopwatch.GetTimestamp();

        foreach ((string path, string? source) in buffers)
        {
            cancellation.ThrowIfCancellationRequested();
            if (TimedOut())
                return Result(limited: true);
            if (MatchPath(path) is not { } relative)
                continue;
            if (source is null || !IsProjectSearchPath(root, path, allowMissingFile: true))
            {
                skipped++;
                continue;
            }

            remainingBytes -= source.Length * sizeof(char);
            if (SearchFile(path, relative, source))
                return Result(limited: true);
        }

        List<string> files = CollectQuickOpenFiles(root, cancellation, out bool scanLimited);
        foreach (string path in files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (TimedOut())
                return Result(limited: true);
            if (buffers.ContainsKey(path) || MatchPath(path) is not { } relative)
                continue;

            try
            {
                if (!IsProjectSearchPath(root, path, allowMissingFile: false))
                {
                    skipped++;
                    continue;
                }

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                long length = stream.Length;
                if (length > Math.Min(ProjectSearchMaximumFileBytes, remainingBytes))
                {
                    skipped++;
                    continue;
                }

                remainingBytes -= length;
                using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
                if (SearchFile(path, relative, reader.ReadToEnd()))
                    return Result(limited: true);
            }
            catch (Exception exception) when (IsFileError(exception) && exception is not ArgumentException)
            {
                skipped++;
            }
        }

        return Result(scanLimited);

        ProjectSearchOutput Result(bool limited) => new(hits, limited || previewLimited, skipped) { Changes = changes };

        bool TimedOut() => Stopwatch.GetElapsedTime(startTime) > ProjectSearchMaximumDuration;

        string? MatchPath(string path)
        {
            string relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            return (includes.Length == 0 || includes.Any(glob => glob.IsMatch(relative))) &&
                !excludes.Any(glob => glob.IsMatch(relative)) ? relative : null;
        }

        bool SearchFile(string path, string relative, string original)
        {
            if (original.Contains('\0'))
            {
                skipped++;
                return false;
            }

            string source = ProjectTextSearch.CanonicalSource(original);
            var fileHits = new List<ProjectSearchHit>();
            int filePreviewCharacters = 0;
            string? fingerprint = null;
            int? firstOmittedOffset = null;
            try
            {
                foreach (ProjectTextMatch match in matcher.Find(source, cancellation))
                {
                    if (TimedOut())
                    {
                        firstOmittedOffset = match.Offset;
                        break;
                    }
                    if (match.Replacement is not null && match.Replacement == match.Text)
                        continue;
                    int retained = match.Text.Length + match.Preview.Length + (match.Replacement?.Length ?? 0) +
                        (match.ReplacementPreview?.Length ?? 0);
                    if (hits.Count + fileHits.Count == ProjectSearchMaximumHits ||
                        retained > ProjectSearchMaximumPreviewCharacters - previewCharacters - filePreviewCharacters)
                    {
                        firstOmittedOffset = match.Offset;
                        break;
                    }
                    fingerprint ??= ProjectTextSearch.Fingerprint(source);
                    fileHits.Add(new(path, relative, match.Line, match.Column, match.Offset, match.Text, match.Preview,
                        match.Replacement, match.ReplacementPreview, fingerprint));
                    filePreviewCharacters += retained;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                skipped++;
                return false;
            }
            previewCharacters += filePreviewCharacters;
            if (request.Replacement is null)
            {
                hits.AddRange(fileHits);
            }
            else
            {
                ProjectTextEdit[] edits = fileHits.Select(hit => new ProjectTextEdit(hit.Offset, hit.MatchText,
                    hit.ReplacementText!)).ToArray();
                IReadOnlyList<ProjectReplacementBlock> blocks = ProjectReplacementPreview.Build(source, edits,
                    firstOmittedOffset, ProjectSearchMaximumFileBytes, ProjectSearchMaximumPreviewCharacters - previewCharacters,
                    cancellation, out bool blockLimited);
                previewLimited |= blockLimited;
                foreach (ProjectReplacementBlock block in blocks)
                {
                    List<ProjectSearchHit> blockHits = fileHits.GetRange(block.FirstEdit, block.EditCount);
                    changes.Add(new(relative, block.FirstLine, block.LastLine, block.Rows, blockHits));
                    hits.AddRange(blockHits);
                    previewCharacters += block.RetainedCharacters;
                }
            }
            return firstOmittedOffset.HasValue;
        }
    }

    private static ProjectGlob[] ParseProjectSearchFilters(string text)
    {
        string[] patterns = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (patterns.Length > 32)
            throw new ArgumentException("V posameznem polju je lahko največ 32 filtrov.");
        return patterns.Select(pattern => ProjectGlob.Parse(pattern, ignoreCase: true)).ToArray();
    }

    private static bool IsProjectSearchPath(string root, string path, bool allowMissingFile)
    {
        if (!ProjectEntries.ContainsPath(root, path, isFolder: true) || !IsQuickOpenSource(path))
            return false;
        try
        {
            // Validate the file and every project ancestor again when staging a change.
            FileAttributes fileAttributes;
            try { fileAttributes = File.GetAttributes(path); }
            catch (FileNotFoundException) when (allowMissingFile) { fileAttributes = 0; }
            if ((fileAttributes & (QuickOpenExcludedAttributes | FileAttributes.Directory)) != 0)
                return false;

            string projectRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            for (string? directory = Path.GetDirectoryName(path); directory is not null;
                directory = Path.GetDirectoryName(directory))
            {
                if ((File.GetAttributes(directory) & (QuickOpenExcludedAttributes | FileAttributes.Directory)) != FileAttributes.Directory)
                    return false;
                if (string.Equals(directory, projectRoot, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
        return false;
    }

    private void OpenProjectSearchHit(string root, ProjectSearchHit hit)
    {
        if (!IsProjectSearchPath(root, hit.Path, allowMissingFile: FindOpenDocument(hit.Path) is not null))
        {
            ShowProjectSearchStale();
            return;
        }
        if (!OpenPath(hit.Path) || activeDocument.VisualEditor?.ShowSource() == false)
            return;

        string source = ProjectTextSearch.CanonicalSource(editor.Text);
        if (ProjectTextSearch.Fingerprint(source) != hit.SourceFingerprint)
        {
            ShowProjectSearchStale();
            return;
        }
        editor.Select(hit.Offset, hit.MatchText.Length);
        HideModuleHints();
        editor.Focus();
        editor.ScrollToCaret();
    }

    private void ApplyProjectReplacements(string root, IReadOnlyList<ProjectSearchHit> hits)
    {
        var files = hits.GroupBy(hit => hit.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var plans = new List<ProjectReplacement>();
        try
        {
            if (files.Length > ProjectSearchMaximumEditedFiles)
                throw new ArgumentException($"Naenkrat izberi zadetke v največ {ProjectSearchMaximumEditedFiles} datotekah.");
            foreach (var file in files)
            {
                EditorDocument? document = FindOpenDocument(file.Key);
                if (!IsProjectSearchPath(root, file.Key, allowMissingFile: document is not null))
                    throw new ArgumentException($"Datoteka {file.First().RelativePath} ni več na voljo. Ponovi iskanje.");
                if (document is not null && !CommitVisualProperties(document))
                    return;

                DiskDocumentContents? disk = document is null ? ReadProjectSearchDocument(file.Key) : null;
                string source = ProjectTextSearch.CanonicalSource(document?.Editor.Text ?? disk!.Source);
                string fingerprint = ProjectTextSearch.Fingerprint(source);
                if (file.Any(hit => hit.SourceFingerprint != fingerprint || hit.ReplacementText is null))
                    throw new ArgumentException($"Besedilo v {file.First().RelativePath} se je spremenilo. Ponovi iskanje.");

                string updated = ProjectTextSearch.Apply(source, file.Select(hit => new ProjectTextEdit(hit.Offset,
                    hit.MatchText, hit.ReplacementText!)), ProjectSearchMaximumFileBytes);
                if (!string.Equals(source, updated, StringComparison.Ordinal))
                    plans.Add(new(document, disk, file.Key, updated));
            }
        }
        catch (Exception exception) when (exception is ArgumentException || IsFileError(exception))
        {
            ShowFileError("Zamenjav ni bilo mogoče pripraviti.", exception);
            return;
        }

        EditorDocument? first = null;
        foreach (ProjectReplacement plan in plans)
        {
            EditorDocument document = plan.Document ?? AddDocument(plan.Disk!.Source, plan.Path,
                diskBaseline: plan.Disk.Stamp, activate: false);
            document.Editor.ApplySourceEdit(plan.Updated);
            first ??= document;
        }
        if (first is not null)
        {
            SelectDocumentTab(first);
            first.VisualEditor?.ShowSource();
        }
    }

    private static DiskDocumentContents ReadProjectSearchDocument(string path)
    {
        using FileStream file = TryOpenDocumentFile(path) ?? throw new FileNotFoundException("Datoteke ni več na disku.", path);
        if (file.Length > ProjectSearchMaximumFileBytes)
            throw new IOException("Datoteka je po predogledu presegla največjo velikost za zamenjavo.");
        DiskDocumentStamp stamp = ReadDiskStamp(file);
        file.Position = 0;
        using var reader = new StreamReader(file, stamp.Encoding!, detectEncodingFromByteOrderMarks: false);
        return new DiskDocumentContents(reader.ReadToEnd(), stamp);
    }

    private void ShowProjectSearchStale() => MessageBox.Show(this, "Besedilo pri zadetku se je spremenilo. Ponovi iskanje.",
        "Iskanje po projektu", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private static string ProjectSearchPreview(ReadOnlySpan<char> line, int column)
    {
        int start = Math.Max(0, column - 42);
        int length = Math.Min(148, line.Length - start);
        string preview = new string(line.Slice(start, length)).Replace("\t", "    ");
        return (start > 0 ? "…" : "") + preview + (start + length < line.Length ? "…" : "");
    }
}
