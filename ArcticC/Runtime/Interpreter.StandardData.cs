using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private const int StandardDataNestingLimit = 64;
    private static readonly IComparer<byte[]> StandardUtf8Order = Comparer<byte[]>.Create(
        (left, right) => left.AsSpan().SequenceCompareTo(right));

    private static object? CallStandardData(string operation, object?[] args, SourceSpan span)
    {
        StandardArity(operation, args, 1, span);
        try
        {
            return operation switch
            {
                "json.parse" => ParseStandardJson(StandardString(args[0], operation, span)),
                "json.tryParse" => TryParseStandardJson(StandardString(args[0], operation, span)),
                "json.stringify" or "yaml.stringify" => WriteStandardJson(args[0]),
                "csv.parse" => ParseStandardCsv(StandardString(args[0], operation, span)),
                "csv.stringify" => WriteStandardCsv(args[0]),
                "xml.parse" => ParseStandardXml(StandardString(args[0], operation, span)),
                "xml.stringify" => WriteStandardXml(args[0]),
                "yaml.parse" => ParseStandardYaml(StandardString(args[0], operation, span)),
                _ => throw new LanguageException(span, $"Unknown standard library operation '{operation}'."),
            };
        }
        catch (Exception exception) when (exception is FormatException or JsonException or XmlException
            or EncoderFallbackException or InvalidOperationException)
        {
            throw new LanguageException(span, $"{operation}: {exception.Message}");
        }
    }

    private static object? ParseStandardJson(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return ReadStandardJson(document.RootElement);
    }

    private static ArrayValue TryParseStandardJson(string text)
    {
        try
        {
            return new ArrayValue([true, ParseStandardJson(text), null]);
        }
        catch (Exception exception) when (exception is JsonException or FormatException
            or InvalidOperationException or EncoderFallbackException)
        {
            // Escaped surrogates and out-of-range numbers can fail during value conversion.
            return new ArrayValue([false, null, exception.Message]);
        }
    }

    private static object? ReadStandardJson(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
                return element.GetDecimal();
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Array:
                var list = new ListValue();
                foreach (JsonElement value in element.EnumerateArray())
                    list.Add(ReadStandardJson(value));
                return list;
            case JsonValueKind.Object:
                var dictionary = new DictionaryValue();
                foreach (JsonProperty property in element.EnumerateObject())
                    dictionary[property.Name] = ReadStandardJson(property.Value);
                return dictionary;
            default:
                throw new FormatException("Invalid JSON value.");
        }
    }

    private static string WriteStandardJson(object? value)
    {
        var buffer = new StringBuilder();
        AppendStandardJson(buffer, value, depth: 0);
        return buffer.ToString();
    }

    private static void AppendStandardJson(StringBuilder buffer, object? value, int depth)
    {
        if (depth > StandardDataNestingLimit || depth == StandardDataNestingLimit &&
            value is (ArrayValue or ListValue or DictionaryValue))
            throw new FormatException("Data is nested too deeply or contains a cycle.");

        switch (value)
        {
            case null:
                buffer.Append("null");
                break;
            case bool boolean:
                buffer.Append(boolean ? "true" : "false");
                break;
            case decimal number:
                buffer.Append(number.ToString("G29", CultureInfo.InvariantCulture));
                break;
            case char character:
                AppendStandardJsonString(buffer, character.ToString());
                break;
            case string text:
                AppendStandardJsonString(buffer, text);
                break;
            case DictionaryValue dictionary:
                buffer.Append('{');
                bool first = true;
                foreach ((string key, object? item) in StandardOrderedEntries(dictionary))
                {
                    if (!first)
                        buffer.Append(',');
                    first = false;
                    AppendStandardJsonString(buffer, key);
                    buffer.Append(':');
                    AppendStandardJson(buffer, item, depth + 1);
                }
                buffer.Append('}');
                break;
            case ArrayValue or ListValue:
                buffer.Append('[');
                bool firstItem = true;
                foreach (object? item in StandardSequence(value))
                {
                    if (!firstItem)
                        buffer.Append(',');
                    firstItem = false;
                    AppendStandardJson(buffer, item, depth + 1);
                }
                buffer.Append(']');
                break;
            default:
                throw new FormatException("Expected a null, boolean, number, string, array, list, or dictionary.");
        }
    }

    private static void AppendStandardJsonString(StringBuilder buffer, string value)
    {
        _ = StrictUtf8.GetByteCount(value);
        buffer.Append('"');
        foreach (char character in value)
        {
            switch (character)
            {
                case '"': buffer.Append("\\\""); break;
                case '\\': buffer.Append("\\\\"); break;
                case '\b': buffer.Append("\\b"); break;
                case '\f': buffer.Append("\\f"); break;
                case '\n': buffer.Append("\\n"); break;
                case '\r': buffer.Append("\\r"); break;
                case '\t': buffer.Append("\\t"); break;
                default:
                    if (character < ' ')
                        buffer.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        buffer.Append(character);
                    break;
            }
        }
        buffer.Append('"');
    }

    private static IEnumerable<KeyValuePair<string, object?>> StandardOrderedEntries(DictionaryValue dictionary) =>
        dictionary.Entries.OrderBy(entry => StrictUtf8.GetBytes(entry.Key), StandardUtf8Order);

    private static IEnumerable<object?> StandardSequence(object? sequence)
    {
        if (sequence is ListValue list)
            return list.Items;
        if (sequence is ArrayValue array)
            return Enumerable.Range(0, array.Count).Select(index => array[index]);
        throw new FormatException("Expected an array or list.");
    }

    private static ListValue ParseStandardCsv(string text)
    {
        var rows = new ListValue();
        int position = 0;
        while (position < text.Length)
        {
            var row = new ListValue();
            for (;;)
            {
                row.Add(ReadStandardCsvField(text, ref position));
                if (position == text.Length || text[position] != ',')
                    break;
                position++;
            }
            rows.Add(row);
            if (position == text.Length)
                break;
            if (text[position] == '\r' && position + 1 < text.Length && text[position + 1] == '\n')
                position++;
            position++;
        }
        return rows;
    }

    private static string ReadStandardCsvField(string text, ref int position)
    {
        int start = position;
        if (position == text.Length || text[position] != '"')
        {
            while (position < text.Length && !IsStandardCsvSeparator(text[position]))
            {
                if (text[position++] == '"')
                    throw new FormatException("Unexpected quote in an unquoted CSV field.");
            }
            return text[start..position];
        }

        position++;
        var field = new StringBuilder();
        while (position < text.Length)
        {
            char character = text[position++];
            if (character != '"')
            {
                field.Append(character);
                continue;
            }
            if (position == text.Length || IsStandardCsvSeparator(text[position]))
                return field.ToString();
            if (text[position++] != '"')
                throw new FormatException("Expected a CSV delimiter after a quoted field.");
            field.Append('"');
        }
        throw new FormatException("Unterminated quoted CSV field.");
    }

    private static bool IsStandardCsvSeparator(char character) => character is ',' or '\r' or '\n';

    private static string WriteStandardCsv(object? rows)
    {
        var buffer = new StringBuilder();
        foreach (object? row in StandardSequence(rows))
        {
            bool first = true;
            foreach (object? cell in StandardSequence(row))
            {
                if (!first)
                    buffer.Append(',');
                first = false;
                string text = StandardDataText(cell);
                if (text.Length == 0 || text.AsSpan().IndexOfAny(',', '"', '\r') >= 0 || text.Contains('\n'))
                    buffer.Append('"').Append(text.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
                else
                    buffer.Append(text);
            }
            if (first)
                throw new FormatException("Each CSV row must contain at least one field.");
            buffer.Append('\n');
        }
        return buffer.ToString();
    }

    private static DictionaryValue ParseStandardXml(string text)
    {
        if (text.StartsWith('\ufeff'))
            text = text[1..];
        using var reader = new XmlTextReader(new StringReader(text))
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            Namespaces = false,
            Normalization = true,
        };
        if (reader.MoveToContent() != XmlNodeType.Element)
            throw new FormatException("Expected an XML root element.");
        DictionaryValue element = ReadStandardXmlElement(reader, depth: 0);
        while (reader.Read()) { }
        return element;
    }

    private static DictionaryValue ReadStandardXmlElement(XmlReader reader, int depth)
    {
        if (depth >= StandardDataNestingLimit)
            throw new FormatException("XML is nested too deeply.");

        string name = reader.Name;
        var attributes = new DictionaryValue();
        while (reader.MoveToNextAttribute())
            attributes[reader.Name] = reader.Value;
        reader.MoveToElement();

        var children = new ListValue();
        if (!reader.IsEmptyElement)
        {
            while (reader.Read() && reader.NodeType != XmlNodeType.EndElement)
            {
                if (reader.NodeType == XmlNodeType.Element)
                    children.Add(ReadStandardXmlElement(reader, depth + 1));
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace
                    or XmlNodeType.SignificantWhitespace)
                    children.Add(reader.Value);
            }
        }

        var element = new DictionaryValue();
        element["name"] = name;
        element["attributes"] = attributes;
        element["children"] = children;
        return element;
    }

    private static string WriteStandardXml(object? value)
    {
        var buffer = new StringBuilder();
        AppendStandardXml(buffer, value, depth: 0);
        return buffer.ToString();
    }

    private static void AppendStandardXml(StringBuilder buffer, object? value, int depth)
    {
        if (depth >= StandardDataNestingLimit)
            throw new FormatException("XML is nested too deeply or contains a cycle.");
        if (value is not DictionaryValue element ||
            element.GetValueOrNull("attributes") is not DictionaryValue attributes)
            throw new FormatException("Expected an XML element with a name, attributes, and children.");

        string name = XmlConvert.VerifyName(StandardDataText(element.GetValueOrNull("name")));
        buffer.Append('<').Append(name);
        foreach ((string key, object? item) in StandardOrderedEntries(attributes))
        {
            buffer.Append(' ').Append(XmlConvert.VerifyName(key)).Append("=\"");
            AppendStandardXmlText(buffer, StandardDataText(item), attribute: true);
            buffer.Append('"');
        }
        using IEnumerator<object?> children = StandardSequence(element.GetValueOrNull("children")).GetEnumerator();
        if (!children.MoveNext())
        {
            buffer.Append("/>");
            return;
        }
        buffer.Append('>');
        do
        {
            if (children.Current is DictionaryValue child)
                AppendStandardXml(buffer, child, depth + 1);
            else
                AppendStandardXmlText(buffer, StandardDataText(children.Current), attribute: false);
        }
        while (children.MoveNext());
        buffer.Append("</").Append(name).Append('>');
    }

    private static void AppendStandardXmlText(StringBuilder buffer, string text, bool attribute)
    {
        XmlConvert.VerifyXmlChars(text);
        foreach (char character in text)
        {
            string? reference = character switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' when attribute => "&quot;",
                '\r' => "&#13;",
                '\t' when attribute => "&#9;",
                '\n' when attribute => "&#10;",
                _ => null,
            };
            if (reference is null)
                buffer.Append(character);
            else
                buffer.Append(reference);
        }
    }

    private static string StandardDataText(object? value) => value switch
    {
        string text => text,
        char character => character.ToString(),
        _ => throw new FormatException("Expected a string."),
    };

    private static object? ParseStandardYaml(string text)
    {
        _ = XmlConvert.VerifyXmlChars(text);
        if (text.StartsWith('\ufeff'))
            text = text[1..];
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            .Split('\n').Select(ReadStandardYamlLine).Where(line => line.Text.Length != 0).ToList();
        if (lines.Count > 0 && lines[0] == new StandardYamlLine(0, "---"))
            lines.RemoveAt(0);
        if (lines.Count > 0 && lines[^1] == new StandardYamlLine(0, "..."))
            lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0)
            return null;
        if (lines[0].Text[0] is '[' or '{')
            return ParseStandardJson(string.Join("\n", lines.Select(line => line.Text)));

        int position = 0;
        object? value = ReadStandardYamlBlock(lines, ref position, lines[0].Indent, depth: 0);
        if (position != lines.Count)
            throw new FormatException("Invalid indentation or unsupported YAML document syntax.");
        return value;
    }

    private static StandardYamlLine ReadStandardYamlLine(string line)
    {
        int indent = 0;
        while (indent < line.Length && line[indent] == ' ')
            indent++;
        if (indent < line.Length && line[indent] == '\t')
            throw new FormatException("Indent YAML using spaces.");
        string text = line[indent..];
        char quote = '\0';
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (quote == '\0')
            {
                if (character is '"' or '\'' && (index == 0 || " \t[{,:-".Contains(text[index - 1])))
                    quote = character;
                else if (character == '#' && (index == 0 || text[index - 1] is ' ' or '\t'))
                    return new StandardYamlLine(indent, text[..index].TrimEnd(' ', '\t'));
            }
            else if ((quote == '"' && character == '\\') ||
                (quote == '\'' && character == '\'' && index + 1 < text.Length && text[index + 1] == '\''))
            {
                index++;
            }
            else if (character == quote)
            {
                quote = '\0';
            }
        }
        return new StandardYamlLine(indent, text.TrimEnd(' ', '\t'));
    }

    private static object? ReadStandardYamlBlock(List<StandardYamlLine> lines, ref int position, int indent, int depth)
    {
        if (depth >= StandardDataNestingLimit)
            throw new FormatException("YAML is nested too deeply.");

        string first = lines[position].Text;
        if (IsStandardYamlSequenceItem(first))
        {
            var items = new ListValue();
            while (position < lines.Count && lines[position].Indent == indent &&
                IsStandardYamlSequenceItem(lines[position].Text))
            {
                string raw = lines[position].Text[1..];
                string content = raw.TrimStart(' ', '\t');
                if (FindStandardYamlColon(content) >= 0)
                {
                    int nestedIndent = indent + 1 + raw.Length - content.Length;
                    lines[position] = new StandardYamlLine(nestedIndent, content);
                    items.Add(ReadStandardYamlBlock(lines, ref position, nestedIndent, depth + 1));
                }
                else
                {
                    position++;
                    items.Add(ReadStandardYamlContent(lines, ref position, indent, depth, content));
                }
            }
            return items;
        }
        if (FindStandardYamlColon(first) < 0)
        {
            position++;
            return ReadStandardYamlScalar(first);
        }

        var map = new DictionaryValue();
        while (position < lines.Count && lines[position].Indent == indent)
        {
            string entry = lines[position].Text;
            int colon = FindStandardYamlColon(entry);
            if (colon < 0 || IsStandardYamlSequenceItem(entry))
                break;
            string key = ReadStandardYamlKey(entry[..colon].Trim(' ', '\t'));
            if (map.ContainsKey(key))
                throw new FormatException("Duplicate YAML mapping key.");
            position++;
            map[key] = ReadStandardYamlContent(lines, ref position, indent, depth, entry[(colon + 1)..].Trim(' ', '\t'));
        }
        return map;
    }

    private static object? ReadStandardYamlContent(List<StandardYamlLine> lines, ref int position, int indent,
        int depth, string content)
    {
        if (content.Length != 0)
            return ReadStandardYamlScalar(content);
        if (position < lines.Count && lines[position].Indent > indent)
            return ReadStandardYamlBlock(lines, ref position, lines[position].Indent, depth + 1);
        return null;
    }

    private static int FindStandardYamlColon(string text)
    {
        if (text.Length == 0 || text[0] is '[' or '{')
            return -1;
        int index = 0;
        if (text[0] is '"' or '\'')
        {
            char quote = text[index++];
            while (index < text.Length)
            {
                char character = text[index++];
                if ((quote == '"' && character == '\\') ||
                    (quote == '\'' && character == quote && index < text.Length && text[index] == quote))
                    index++;
                else if (character == quote)
                    break;
            }
        }
        for (; index < text.Length; index++)
        {
            if (text[index] == ':' && (index + 1 == text.Length || text[index + 1] is ' ' or '\t'))
                return index;
        }
        return -1;
    }

    private static bool IsStandardYamlSequenceItem(string text) =>
        text.Length > 0 && text[0] == '-' && (text.Length == 1 || text[1] is ' ' or '\t');

    private static string ReadStandardYamlKey(string text)
    {
        if (text.Length == 0 || text == "<<")
            throw new FormatException("Expected a simple YAML mapping key.");
        return text[0] is '"' or '\''
            ? StandardDataText(ReadStandardYamlScalar(text))
            : VerifyStandardYamlPlain(text);
    }

    private static object? ReadStandardYamlScalar(string text)
    {
        if (text[0] is '"' or '[' or '{')
            return ParseStandardJson(text);
        if (text[0] == '\'')
        {
            if (text.Length < 2 || text[^1] != '\'')
                throw new FormatException("Unterminated quoted YAML string.");
            var result = new StringBuilder();
            for (int index = 1; index < text.Length - 1; index++)
            {
                char character = text[index];
                if (character == '\'' && (++index >= text.Length - 1 || text[index] != '\''))
                    throw new FormatException("Expected an escaped quote in a YAML string.");
                result.Append(character);
            }
            return result.ToString();
        }

        VerifyStandardYamlPlain(text);
        if (text == "~" || text.Equals("null", StringComparison.OrdinalIgnoreCase))
            return null;
        if (bool.TryParse(text, out bool boolean))
            return boolean;
        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
            NumberStyles.AllowExponent;
        return decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out decimal number) ? number : text;
    }

    private static string VerifyStandardYamlPlain(string text)
    {
        if (text is "---" or "..." || text[0] is '&' or '*' or '!' or '|' or '>' or '%' or '@' or '\u0060' ||
            text[0] is '?' or ':' && (text.Length == 1 || text[1] is ' ' or '\t') ||
            FindStandardYamlColon(text) >= 0)
            throw new FormatException("Unsupported YAML syntax.");
        return text;
    }

    private readonly record struct StandardYamlLine(int Indent, string Text);
}
