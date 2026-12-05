namespace ArcticC.Projects;

internal sealed record ProjectReplacementBlock(int FirstEdit, int EditCount, int FirstLine, int LastLine,
    IReadOnlyList<LineDiffRow> Rows, int RetainedCharacters);

internal static class ProjectReplacementPreview
{
    private const int MaximumLinesPerBlock = 256;
    private const int MaximumCharactersPerBlock = 128 * 1024;
    private readonly record struct SourceLine(int Number, int Start, int End);

    internal static IReadOnlyList<ProjectReplacementBlock> Build(string source, IReadOnlyList<ProjectTextEdit> edits,
        int? firstOmittedOffset, int maximumLength, int maximumRetainedCharacters, CancellationToken cancellation, out bool limited)
    {
        var blocks = new List<ProjectReplacementBlock>();
        limited = false;
        int nextLineEnd = source.IndexOf('\n');
        var current = new SourceLine(1, 0, nextLineEnd < 0 ? source.Length : nextLineEnd);
        int lineDelta = 0;
        int remainingCharacters = maximumRetainedCharacters;
        int firstIndex = 0;
        SourceLine firstLine = default;
        SourceLine lastLine = default;
        for (int index = 0; index < edits.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            ProjectTextEdit edit = edits[index];
            SourceLine left = Locate(edit.Offset);
            // Including the line at an ending boundary keeps a join across a newline atomic.
            SourceLine right = Locate(edit.Offset + edit.Before.Length);
            if (index == 0)
                firstLine = left;
            else if (left.Number > lastLine.Number)
            {
                limited |= !AppendBlock(firstIndex, index);
                firstIndex = index;
                firstLine = left;
            }
            lastLine = right;
        }
        if (edits.Count != 0)
        {
            if (firstOmittedOffset is int omitted && omitted <= lastLine.End)
                limited = true;
            else
                limited |= !AppendBlock(firstIndex, edits.Count);
        }
        return blocks;

        SourceLine Locate(int offset)
        {
            while (nextLineEnd >= 0 && nextLineEnd < offset)
            {
                int start = nextLineEnd + 1;
                nextLineEnd = source.IndexOf('\n', start);
                current = new(current.Number + 1, start, nextLineEnd < 0 ? source.Length : nextLineEnd);
            }
            return current;
        }

        bool AppendBlock(int first, int end)
        {
            try
            {
                string before = source[firstLine.Start..lastLine.End];
                var localEdits = new ProjectTextEdit[end - first];
                for (int index = first; index < end; index++)
                {
                    ProjectTextEdit edit = edits[index];
                    localEdits[index - first] = edit with { Offset = edit.Offset - firstLine.Start };
                }
                string after = ProjectTextSearch.Apply(before, localEdits, maximumLength);
                if (before == after)
                    return true;

                int oldBreaks = lastLine.Number - firstLine.Number;
                int newBreaks = after.AsSpan().Count('\n');
                int maximumRows = oldBreaks + newBreaks + 4;
                int retained = before.Length + after.Length + maximumRows * 32;
                if (maximumRows > MaximumLinesPerBlock || retained > Math.Min(remainingCharacters, MaximumCharactersPerBlock))
                    return false;
                // Project search excludes NUL from source and replacements. Use it as a
                // shared sentinel line so the real final line can be empty on either side.
                IReadOnlyList<LineDiffRow> diff = LineDiff.Compare(before + "\n\0", after + "\n\0", cancellation);
                var rows = new LineDiffRow[diff.Count - 1];
                int oldOffset = firstLine.Number - 1;
                int newOffset = oldOffset + lineDelta;
                for (int index = 0; index < rows.Length; index++)
                {
                    LineDiffRow row = diff[index];
                    rows[index] = row with { OldLine = row.OldLine + oldOffset, NewLine = row.NewLine + newOffset };
                }
                blocks.Add(new(first, end - first, firstLine.Number, lastLine.Number, rows, retained));
                remainingCharacters -= retained;
                lineDelta += newBreaks - oldBreaks;
                return true;
            }
            catch (ArgumentException)
            {
                // A block without a complete preview cannot be selected for replacement.
                return false;
            }
        }
    }
}
