using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcticC.Projects;

internal sealed record ProjectTextMatch(int Offset, int Line, int Column, string Text, string Preview,
    string? Replacement, string? ReplacementPreview);

internal sealed record ProjectTextEdit(int Offset, string Before, string After);

internal sealed class ProjectTextSearch
{
    private const int MaximumInputLength = 4096;
    private const int MaximumReplacementLength = 64 * 1024;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly string query;
    private readonly StringComparison comparison;
    private readonly Regex? regex;
    private readonly string? replacement;
    private readonly ReplacementPart[]? template;

    private readonly record struct ReplacementPart(string Text, int Group = -1);

    internal ProjectTextSearch(string query, bool matchCase, bool useRegex, string? replacement)
    {
        if (query.Length is 0 or > MaximumInputLength)
            throw new ArgumentException("Iskalni niz mora imeti od 1 do 4096 znakov.");
        if (replacement is not null && (replacement.Length > MaximumInputLength || replacement.Contains('\0')))
            throw new ArgumentException("Zamenjava lahko vsebuje do 4096 znakov in mora biti brez znaka NUL.");

        this.query = CanonicalSource(query);
        this.replacement = replacement is null ? null : CanonicalSource(replacement);
        if (this.replacement is not null)
            ValidateReplacementText(this.replacement);
        comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (useRegex)
        {
            RegexOptions options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (!matchCase)
                options |= RegexOptions.IgnoreCase;
            regex = new Regex(this.query, options, RegexTimeout);
            if (this.replacement is not null)
                template = ParseReplacement(this.replacement, regex.GetGroupNumbers().ToHashSet());
        }
    }

    // Rich Edit uses one character per line break for selection offsets.
    internal static string CanonicalSource(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    internal static string Fingerprint(string source) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(source.AsSpan())));

    internal IEnumerable<ProjectTextMatch> Find(string source, CancellationToken cancellation)
    {
        int line = 1;
        int lineStart = 0;
        int lineEnd = source.IndexOf('\n');
        foreach (var (offset, length, match) in Matches(source, cancellation))
        {
            // Avoid selecting or editing half of a supplementary Unicode character.
            if (!IsCharacterBoundary(source, offset) || !IsCharacterBoundary(source, offset + length))
                continue;
            while (lineEnd >= 0 && lineEnd < offset)
            {
                line++;
                lineStart = lineEnd + 1;
                lineEnd = source.IndexOf('\n', lineStart);
            }

            string text = source.Substring(offset, length);
            string? updated = match is null || template is null ? replacement : ExpandReplacement(match);
            yield return new ProjectTextMatch(offset, line, offset - lineStart + 1, text,
                Preview(source, lineStart, offset, length, text), updated,
                updated is null ? null : Preview(source, lineStart, offset, length, updated));
        }
    }

    private IEnumerable<(int Offset, int Length, Match? Match)> Matches(string source, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (regex is not null)
        {
            for (Match match = regex.Match(source); match.Success; match = match.NextMatch())
            {
                cancellation.ThrowIfCancellationRequested();
                yield return (match.Index, match.Length, match);
            }
            yield break;
        }

        for (int position = 0; position <= source.Length - query.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            int offset = source.IndexOf(query, position, comparison);
            if (offset < 0)
                yield break;
            yield return (offset, query.Length, null);
            position = offset + query.Length;
        }
    }

    private static bool IsCharacterBoundary(string text, int offset) => offset == 0 || offset == text.Length ||
        !char.IsSurrogatePair(text[offset - 1], text[offset]);

    private static string Preview(string source, int lineStart, int offset, int length, string middle)
    {
        int start = Math.Max(lineStart, offset - 42);
        int suffixStart = offset + length;
        int suffixLimit = Math.Min(42, source.Length - suffixStart);
        int newline = source.AsSpan(suffixStart, suffixLimit).IndexOf('\n');
        int suffixLength = newline >= 0 ? newline : suffixLimit;
        return (start > lineStart ? "…" : "") + source[start..offset].Replace("\t", "    ") +
            (middle.Length > 90 ? middle[..90] + "…" : middle).Replace("\n", "↵").Replace("\t", "    ") +
            source.Substring(suffixStart, suffixLength).Replace("\t", "    ") +
            (newline < 0 && suffixStart + suffixLength < source.Length && source[suffixStart + suffixLength] != '\n' ? "…" : "");
    }

    private static ReplacementPart[] ParseReplacement(string text, HashSet<int> groups)
    {
        var parts = new List<ReplacementPart>();
        int literal = 0;
        for (int index = 0; index + 1 < text.Length; index++)
        {
            if (text[index] != '$')
                continue;
            int end = index + 2;
            ReplacementPart part;
            if (text[index + 1] == '$')
            {
                part = new ReplacementPart("$");
            }
            else if (char.IsAsciiDigit(text[index + 1]))
            {
                while (end < text.Length && char.IsAsciiDigit(text[end]))
                    end++;
                if (!int.TryParse(text.AsSpan(index + 1, end - index - 1), NumberStyles.None,
                        CultureInfo.InvariantCulture, out int group) || !groups.Contains(group))
                {
                    index = end - 1;
                    continue;
                }
                part = new ReplacementPart(string.Empty, group);
            }
            else
            {
                continue;
            }

            if (literal < index)
                parts.Add(new ReplacementPart(text[literal..index]));
            parts.Add(part);
            literal = end;
            index = end - 1;
        }
        if (literal < text.Length)
            parts.Add(new ReplacementPart(text[literal..]));
        return [.. parts];
    }

    private string ExpandReplacement(Match match)
    {
        var result = new StringBuilder();
        foreach (ReplacementPart part in template!)
        {
            ReadOnlySpan<char> value = part.Group < 0 ? part.Text.AsSpan() : match.Groups[part.Group].ValueSpan;
            if (value.Length > MaximumReplacementLength - result.Length)
                throw new ArgumentException("Razširjena zamenjava presega 65.536 znakov na zadetek.");
            result.Append(value);
        }
        string updated = result.ToString();
        ValidateReplacementText(updated);
        return updated;
    }

    private static void ValidateReplacementText(string text)
    {
        try { _ = StrictUtf8.GetByteCount(text); }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("Zamenjava bi vsebovala le del znaka Unicode.");
        }
    }

    internal static string Apply(string source, IEnumerable<ProjectTextEdit> edits, int maximumLength)
    {
        var result = new StringBuilder(Math.Min(source.Length, maximumLength));
        int cursor = 0;
        foreach (ProjectTextEdit edit in edits.OrderBy(edit => edit.Offset))
        {
            if (edit.Offset < cursor || edit.Offset > source.Length - edit.Before.Length ||
                !source.AsSpan(edit.Offset, edit.Before.Length).SequenceEqual(edit.Before))
                throw new ArgumentException("Besedilo pri zadetku se je spremenilo. Ponovi iskanje.");

            int unchanged = edit.Offset - cursor;
            if ((long)result.Length + unchanged + edit.After.Length > maximumLength)
                throw new ArgumentException("Zamenjave bi presegle največjo velikost zavihka.");
            result.Append(source, cursor, unchanged);
            result.Append(edit.After);
            cursor = edit.Offset + edit.Before.Length;
        }
        if ((long)result.Length + source.Length - cursor > maximumLength)
            throw new ArgumentException("Zamenjave bi presegle največjo velikost zavihka.");
        result.Append(source, cursor, source.Length - cursor);
        return result.ToString();
    }
}
