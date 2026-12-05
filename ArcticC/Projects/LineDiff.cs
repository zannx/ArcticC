using System.Text;

namespace ArcticC.Projects;

internal sealed record LineDiffRow(string Kind, int? OldLine, int? NewLine, string Text);

internal static class LineDiff
{
    private const int MaximumInputBytes = 4 * 1024 * 1024;
    private const int MaximumLines = 50_000;
    private const int MaximumMatrixCells = 1_000_000;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static IReadOnlyList<LineDiffRow> Compare(string before, string after, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        List<string> oldLines = SplitLines(before, cancellation);
        List<string> newLines = SplitLines(after, cancellation);
        int sharedLength = Math.Min(oldLines.Count, newLines.Count);
        int prefix = 0;
        while (prefix < sharedLength && oldLines[prefix] == newLines[prefix])
            prefix++;

        int suffix = 0;
        while (suffix < sharedLength - prefix && oldLines[oldLines.Count - suffix - 1] == newLines[newLines.Count - suffix - 1])
            suffix++;

        var rows = new List<LineDiffRow>(oldLines.Count + newLines.Count - prefix - suffix);
        for (int index = 0; index < prefix; index++)
            rows.Add(new("equal", index + 1, index + 1, oldLines[index]));

        int oldEnd = oldLines.Count - suffix;
        int newEnd = newLines.Count - suffix;
        AppendMiddle(rows, oldLines, newLines, prefix, oldEnd, newEnd, cancellation);

        for (int index = 0; index < suffix; index++)
            rows.Add(new("equal", oldEnd + index + 1, newEnd + index + 1, oldLines[oldEnd + index]));
        cancellation.ThrowIfCancellationRequested();
        return rows;
    }

    private static List<string> SplitLines(string text, CancellationToken cancellation)
    {
        try
        {
            if (text.Length > MaximumInputBytes || StrictUtf8.GetByteCount(text) > MaximumInputBytes)
                throw new ArgumentException("Line diff inputs cannot exceed 4 MiB of UTF-8.");
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("Line diff inputs must be valid Unicode.");
        }

        var lines = new List<string>();
        if (text.Length == 0)
            return lines;

        int start = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (lines.Count == MaximumLines)
                throw new ArgumentException("Line diff inputs cannot exceed 50,000 lines.");

            int ending = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (ending < 0)
            {
                lines.Add(text[start..]);
                return lines;
            }

            lines.Add(text.Substring(start, ending));
            start += ending + 1;
            if (text[start - 1] == '\r' && start < text.Length && text[start] == '\n')
                start++;
        }
    }

    private static void AppendMiddle(List<LineDiffRow> rows, List<string> oldLines, List<string> newLines,
        int start, int oldEnd, int newEnd, CancellationToken cancellation)
    {
        int oldLength = oldEnd - start;
        int newLength = newEnd - start;
        int oldIndex = start;
        int newIndex = start;
        if (oldLength > 0 && newLength > 0 && (long)(oldLength + 1) * (newLength + 1) <= MaximumMatrixCells)
        {
            // Assign line IDs once so repeated long lines compare in constant time inside the matrix.
            var lineIds = new Dictionary<string, int>(StringComparer.Ordinal);
            int[] oldIds = GetLineIds(oldLines, start, oldLength, lineIds);
            int[] newIds = GetLineIds(newLines, start, newLength, lineIds);
            int width = newLength + 1;
            int[] common = GetCommonLengths(oldIds, newIds, width, cancellation);

            while (oldIndex < oldEnd && newIndex < newEnd)
            {
                cancellation.ThrowIfCancellationRequested();
                int oldOffset = oldIndex - start;
                int newOffset = newIndex - start;
                if (oldIds[oldOffset] == newIds[newOffset])
                {
                    rows.Add(new("equal", oldIndex + 1, newIndex + 1, oldLines[oldIndex]));
                    oldIndex++;
                    newIndex++;
                }
                else if (common[(oldOffset + 1) * width + newOffset] >= common[oldOffset * width + newOffset + 1])
                {
                    rows.Add(new("remove", oldIndex + 1, null, oldLines[oldIndex]));
                    oldIndex++;
                }
                else
                {
                    rows.Add(new("add", null, newIndex + 1, newLines[newIndex]));
                    newIndex++;
                }
            }
        }

        // An oversized matrix still yields a valid diff by treating the middle as one replacement.
        for (; oldIndex < oldEnd; oldIndex++)
            rows.Add(new("remove", oldIndex + 1, null, oldLines[oldIndex]));
        for (; newIndex < newEnd; newIndex++)
            rows.Add(new("add", null, newIndex + 1, newLines[newIndex]));
    }

    private static int[] GetLineIds(List<string> lines, int start, int count, Dictionary<string, int> ids)
    {
        var result = new int[count];
        for (int index = 0; index < count; index++)
        {
            string line = lines[start + index];
            if (!ids.TryGetValue(line, out int id))
            {
                id = ids.Count;
                ids.Add(line, id);
            }
            result[index] = id;
        }
        return result;
    }

    private static int[] GetCommonLengths(int[] oldIds, int[] newIds, int width, CancellationToken cancellation)
    {
        var common = new int[(oldIds.Length + 1) * width];
        for (int oldIndex = oldIds.Length - 1; oldIndex >= 0; oldIndex--)
        {
            cancellation.ThrowIfCancellationRequested();
            int row = oldIndex * width;
            int next = row + width;
            for (int newIndex = newIds.Length - 1; newIndex >= 0; newIndex--)
            {
                common[row + newIndex] = oldIds[oldIndex] == newIds[newIndex]
                    ? 1 + common[next + newIndex + 1]
                    : Math.Max(common[next + newIndex], common[row + newIndex + 1]);
            }
        }
        return common;
    }
}
