using System.Text;

namespace ArcticC.Tooling;

internal readonly record struct IdeOutputFilterResult(string Text, int MatchingLines);

internal static class IdeOutputFilter
{
    internal static IdeOutputFilterResult Apply(string transcript, string literal)
    {
        if (literal.Length == 0)
            return new(transcript, 0);

        ReadOnlySpan<char> remaining = transcript.AsSpan();
        var result = new StringBuilder();
        int matches = 0;
        while (!remaining.IsEmpty)
        {
            int lineEnd = remaining.IndexOfAny('\r', '\n');
            int textLength = lineEnd < 0 ? remaining.Length : lineEnd;
            int recordLength = lineEnd < 0 ? textLength : textLength + 1;
            if (lineEnd >= 0 && remaining[lineEnd] == '\r' && recordLength < remaining.Length && remaining[recordLength] == '\n')
                recordLength++;

            if (remaining[..textLength].Contains(literal, StringComparison.OrdinalIgnoreCase))
            {
                result.Append(remaining[..recordLength]);
                matches++;
            }

            remaining = remaining[recordLength..];
        }

        return new(result.ToString(), matches);
    }
}
