using System.Text;

namespace ArcticC.Projects;

internal sealed class ProjectGlob
{
    internal const int MaximumPatternBytes = 1_024;
    internal const int MaximumDepth = 64;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly string[] segments;
    private readonly StringComparison comparison;

    private ProjectGlob(string[] segments, bool ignoreCase)
    {
        this.segments = segments;
        comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    internal static ProjectGlob Parse(string pattern, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (pattern.Length == 0 || pattern.Length > MaximumPatternBytes ||
            pattern.Any(c => c is < ' ' or '\x7f' or ':'))
        {
            throw new ArgumentException("Glob patterns must be nonempty relative paths of at most 1024 UTF-8 bytes.");
        }

        try
        {
            if (StrictUtf8.GetByteCount(pattern) > MaximumPatternBytes)
                throw new ArgumentException("Glob patterns must be nonempty relative paths of at most 1024 UTF-8 bytes.");
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("Glob patterns must be valid Unicode.");
        }

        string[] parts = pattern.Replace('\\', '/').Split('/');
        if (parts.Length > MaximumDepth || parts.Any(part => part is "" or "." or ".."))
            throw new ArgumentException("Glob patterns must contain 1 to 64 relative path segments, without empty, '.' or '..' segments.");
        if (parts.Any(part => part != "**" && part.Contains("**", StringComparison.Ordinal)))
            throw new ArgumentException("Use '**' as a complete glob path segment.");
        return new ProjectGlob(parts, ignoreCase);
    }

    internal bool IsMatch(string relativePath) => Matches(relativePath, descendants: false);

    internal bool CanMatchDescendant(string relativeDirectory) => Matches(relativeDirectory, descendants: true);

    private bool Matches(string relativePath, bool descendants)
    {
        if (Path.DirectorySeparatorChar != '/')
            relativePath = relativePath.Replace(Path.DirectorySeparatorChar, '/');

        string[] parts = relativePath.Split('/');
        int patternIndex = 0;
        int pathIndex = 0;
        int recursiveIndex = -1;
        int recursiveEnd = 0;
        while (pathIndex < parts.Length)
        {
            if (patternIndex < segments.Length && segments[patternIndex] == "**")
            {
                if (descendants)
                    return true;
                recursiveIndex = patternIndex++;
                recursiveEnd = pathIndex;
            }
            else if (patternIndex < segments.Length && MatchesSegment(segments[patternIndex], parts[pathIndex]))
            {
                patternIndex++;
                pathIndex++;
            }
            else if (recursiveIndex >= 0)
            {
                // Retry the suffix with one more path segment absorbed by '**'.
                patternIndex = recursiveIndex + 1;
                pathIndex = ++recursiveEnd;
            }
            else
            {
                return false;
            }
        }

        if (descendants)
            return patternIndex < segments.Length;
        while (patternIndex < segments.Length && segments[patternIndex] == "**")
            patternIndex++;
        return patternIndex == segments.Length;
    }

    private bool MatchesSegment(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name)
    {
        int patternIndex = 0;
        int nameIndex = 0;
        int star = -1;
        int starEnd = 0;
        while (nameIndex < name.Length)
        {
            if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                star = patternIndex++;
                starEnd = nameIndex;
                continue;
            }

            int nameWidth = ScalarWidth(name, nameIndex);
            if (patternIndex < pattern.Length)
            {
                int patternWidth = ScalarWidth(pattern, patternIndex);
                if (pattern[patternIndex] == '?' ||
                    pattern.Slice(patternIndex, patternWidth).Equals(name.Slice(nameIndex, nameWidth), comparison))
                {
                    patternIndex += patternWidth;
                    nameIndex += nameWidth;
                    continue;
                }
            }

            if (star < 0)
                return false;
            patternIndex = star + 1;
            starEnd += ScalarWidth(name, starEnd);
            nameIndex = starEnd;
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            patternIndex++;
        return patternIndex == pattern.Length;
    }

    private static int ScalarWidth(ReadOnlySpan<char> text, int index) =>
        index + 1 < text.Length && char.IsSurrogatePair(text[index], text[index + 1]) ? 2 : 1;
}
