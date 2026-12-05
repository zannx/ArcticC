using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int ProjectSearchMaximumFileBytes = 2 * 1024 * 1024;
    private const int ProjectSearchMaximumTotalBytes = 64 * 1024 * 1024;
    private const int ProjectSearchMaximumHits = 500;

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
            (query, comparison, cancellation) => SearchProjectText(root, buffers, query, comparison, cancellation));
        if (search.ShowDialog(this) == DialogResult.OK && !IsDocumentLocked && search.SelectedHit is { } hit)
            OpenProjectSearchHit(hit, search.SearchText, search.Comparison);
    }

    private static ProjectSearchOutput SearchProjectText(string root, IReadOnlyDictionary<string, string?> buffers,
        string query, StringComparison comparison, CancellationToken cancellation)
    {
        var hits = new List<ProjectSearchHit>();
        int skipped = 0;
        long remainingBytes = ProjectSearchMaximumTotalBytes;
        foreach ((string path, string? source) in buffers)
        {
            cancellation.ThrowIfCancellationRequested();
            if (source is null)
            {
                skipped++;
                continue;
            }

            remainingBytes -= source.Length * sizeof(char);
            if (!AppendProjectSearchHits(root, path, source, query, comparison, hits, cancellation))
                return new(hits, IsLimited: true, skipped);
        }

        List<string> files = CollectQuickOpenFiles(root, cancellation, out bool scanLimited);
        foreach (string path in files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (buffers.ContainsKey(path))
                continue;

            try
            {
                if ((File.GetAttributes(path) & QuickOpenExcludedAttributes) != 0)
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
                string source = reader.ReadToEnd();
                if (!AppendProjectSearchHits(root, path, source, query, comparison, hits, cancellation))
                    return new(hits, IsLimited: true, skipped);
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                skipped++;
            }
        }

        return new(hits, scanLimited, skipped);
    }

    private static bool AppendProjectSearchHits(string root, string path, string source, string query,
        StringComparison comparison, List<ProjectSearchHit> hits, CancellationToken cancellation)
    {
        string relativePath = Path.GetRelativePath(root, path);
        int lineNumber = 1;
        int lineStart = 0;
        while (lineStart < source.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            ReadOnlySpan<char> remaining = source.AsSpan(lineStart);
            int separator = remaining.IndexOfAny('\r', '\n');
            ReadOnlySpan<char> line = separator < 0 ? remaining : remaining[..separator];

            int position = 0;
            while (line.Length - position >= query.Length)
            {
                int found = line[position..].IndexOf(query.AsSpan(), comparison);
                if (found < 0)
                    break;
                if (hits.Count == ProjectSearchMaximumHits)
                    return false;

                int column = position + found;
                hits.Add(new(path, relativePath, lineNumber, column + 1, ProjectSearchPreview(line, column)));
                position = column + query.Length;
            }

            if (separator < 0)
                break;
            lineStart += separator + 1;
            if (remaining[separator] == '\r' && lineStart < source.Length && source[lineStart] == '\n')
                lineStart++;
            lineNumber++;
        }
        return true;
    }

    private static string ProjectSearchPreview(ReadOnlySpan<char> line, int column)
    {
        int start = Math.Max(0, column - 42);
        int length = Math.Min(148, line.Length - start);
        string preview = new string(line.Slice(start, length)).Replace("\t", "    ");
        return (start > 0 ? "…" : "") + preview + (start + length < line.Length ? "…" : "");
    }

    private void OpenProjectSearchHit(ProjectSearchHit hit, string query, StringComparison comparison)
    {
        if (!OpenPath(hit.Path) || activeDocument.VisualEditor?.ShowSource() == false)
            return;

        int lineIndex = hit.Line - 1;
        int lineStart = editor.GetFirstCharIndexFromLine(lineIndex);
        int offset = lineStart + hit.Column - 1;
        if (lineStart >= 0 && offset <= editor.TextLength - query.Length &&
            editor.GetLineFromCharIndex(offset) == lineIndex)
        {
            int previousStart = editor.SelectionStart;
            int previousLength = editor.SelectionLength;
            editor.Select(offset, query.Length);
            if (string.Equals(editor.SelectedText, query, comparison))
            {
                HideModuleHints();
                editor.Focus();
                editor.ScrollToCaret();
                return;
            }
            editor.Select(previousStart, previousLength);
        }

        MessageBox.Show(this, "Besedilo pri zadetku se je spremenilo. Ponovi iskanje.",
            "Iskanje po projektu", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
