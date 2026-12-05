using System.Buffers;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private const int RegexScalarLimit = 1_000_000;
    private const int RegexOutputBytes = 16 * 1024 * 1024;

    private static object CallStandardString(string operation, object?[] args, SourceSpan span)
    {
        switch (operation)
        {
            case "string.regexCodePoints":
                StandardArity(operation, args, 1, span);
                return RegexCodePoints(StandardString(args[0], "Regex", span), span);
            case "string.regexText":
                StandardArity(operation, args, 3, span);
                if (args[0] is not ArrayValue points)
                    throw new LanguageException(span, "Regex text requires an array of Unicode scalars.");
                int start = StandardInteger(args[1], operation, 0, points.Count, span);
                int end = StandardInteger(args[2], operation, start, points.Count, span);
                return RegexText(points, start, end, span);
            case "string.regexJoin":
                StandardArity(operation, args, 1, span);
                if (args[0] is not ListValue parts)
                    throw new LanguageException(span, "Regex join requires a list of strings.");
                return RegexJoin(parts, span);
            case "string.regexError":
                StandardArity(operation, args, 1, span);
                string message = StandardString(args[0], "Regex", span);
                if (message.Contains('\0'))
                    throw new LanguageException(span, "Invalid regex diagnostic.");
                throw new LanguageException(span, message);
            default:
                throw new LanguageException(span, $"Unknown standard library operation '{operation}'.");
        }
    }

    private static ArrayValue RegexCodePoints(string text, SourceSpan span)
    {
        if (text.Length > 2 * RegexScalarLimit)
            throw RegexTextTooLong(span);

        int count = 0;
        ReadOnlySpan<char> remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out int width) != OperationStatus.Done)
                throw new LanguageException(span, "Regex text must be valid Unicode.");
            if (++count > RegexScalarLimit)
                throw RegexTextTooLong(span);
            remaining = remaining[width..];
        }

        var points = new object?[count];
        int index = 0;
        foreach (Rune scalar in text.EnumerateRunes())
            points[index++] = (decimal)scalar.Value;
        return new ArrayValue(points);
    }

    private static string RegexText(ArrayValue points, int start, int end, SourceSpan span)
    {
        if (end - start > RegexScalarLimit)
            throw RegexTextTooLong(span);

        var text = new StringBuilder(end - start);
        Span<char> buffer = stackalloc char[2];
        for (int index = start; index < end; index++)
        {
            if (points[index] is not decimal number || number < 0 || number > 0x10ffff ||
                decimal.Truncate(number) != number || !Rune.TryCreate((int)number, out Rune scalar))
            {
                throw new LanguageException(span, "Invalid Unicode scalar in regex text.");
            }

            int width = scalar.EncodeToUtf16(buffer);
            text.Append(buffer[..width]);
        }
        return text.ToString();
    }

    private static string RegexJoin(ListValue parts, SourceSpan span)
    {
        int bytes = 0;
        var result = new StringBuilder();
        foreach (object? part in parts.Items)
        {
            string text = StandardString(part, "Regex", span);
            int length;
            try
            {
                length = StrictUtf8.GetByteCount(text);
            }
            catch (EncoderFallbackException)
            {
                throw new LanguageException(span, "Regex text must be valid Unicode.");
            }

            if (length > RegexOutputBytes - bytes)
                throw new LanguageException(span, "Regex output exceeds 16 MiB.");
            bytes += length;
            result.Append(text);
        }
        return result.ToString();
    }

    private static LanguageException RegexTextTooLong(SourceSpan span) =>
        new(span, "Regex text exceeds 1,000,000 Unicode scalars.");
}
