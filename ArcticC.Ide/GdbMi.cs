using System.Buffers;
using System.Globalization;
using System.Text;

namespace ArcticC.Ide;

internal sealed record GdbMiRecord(int? Token, char Kind, string Class, GdbMiFields Fields);

internal sealed class GdbMiFields : Dictionary<string, object>
{
    internal string? Text(string name) => this.GetValueOrDefault(name) as string;
    internal GdbMiFields? Tuple(string name) => this.GetValueOrDefault(name) as GdbMiFields;
    internal IReadOnlyList<object> List(string name) => this.GetValueOrDefault(name) as List<object> ?? [];
}

internal static class GdbMi
{
    internal static string Quote(string value)
    {
        var result = new StringBuilder(value.Length + 2).Append('"');
        foreach (char character in value)
        {
            result.Append(character switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                < ' ' or '\x7f' => "\\" + Convert.ToString(character, 8).PadLeft(3, '0'),
                _ => character.ToString(),
            });
        }

        return result.Append('"').ToString();
    }

    internal static string DecodeCString(string quoted) => new Reader(quoted).ReadString();

    internal static GdbMiRecord ParseRecord(string line)
    {
        var reader = new Reader(line);
        return reader.ReadRecord();
    }

    private ref struct Reader
    {
        private readonly ReadOnlySpan<char> _input;
        private int _position;

        internal Reader(ReadOnlySpan<char> input) => _input = input;

        private readonly char Current => _position < _input.Length ? _input[_position] : '\0';

        internal GdbMiRecord ReadRecord()
        {
            int? token = null;
            while (char.IsAsciiDigit(Current))
            {
                token = checked((token ?? 0) * 10 + Current - '0');
                _position++;
            }

            char kind = Current;
            _position++;
            string recordClass = ReadIdentifier();
            var fields = new GdbMiFields();
            while (TryConsume(','))
                ReadField(fields);

            if (_position != _input.Length)
                throw new FormatException("Unexpected end of a GDB machine interface record.");

            return new GdbMiRecord(token, kind, recordClass, fields);
        }

        private void ReadField(GdbMiFields fields)
        {
            string name = ReadIdentifier();
            Expect('=');
            fields[name] = ReadValue();
        }

        private object ReadValue()
        {
            if (TryConsume('{'))
            {
                var fields = new GdbMiFields();
                if (!TryConsume('}'))
                {
                    do { ReadField(fields); } while (TryConsume(','));
                    Expect('}');
                }

                return fields;
            }

            if (TryConsume('['))
            {
                var items = new List<object>();
                if (!TryConsume(']'))
                {
                    do
                    {
                        // GDB uses both value lists and named result lists, such as stack=[frame={...}].
                        if (Current is not ('"' or '{' or '['))
                        {
                            ReadIdentifier();
                            Expect('=');
                        }
                        items.Add(ReadValue());
                    } while (TryConsume(','));
                    Expect(']');
                }

                return items;
            }

            return ReadString();
        }

        internal string ReadString()
        {
            Expect('"');
            var result = new StringBuilder();
            var bytes = new ArrayBufferWriter<byte>();
            while (Current != '"' && _position < _input.Length)
            {
                char character = Current;
                _position++;
                if (character != '\\')
                {
                    FlushEscapedBytes();
                    result.Append(character);
                    continue;
                }

                char escape = Current;
                if (_position == _input.Length)
                    throw new FormatException("Incomplete GDB string escape.");
                _position++;
                if (escape is >= '0' and <= '7')
                {
                    int octal = escape - '0';
                    for (int digit = 1; digit < 3 && Current is >= '0' and <= '7'; digit++, _position++)
                        octal = octal * 8 + Current - '0';
                    bytes.GetSpan(1)[0] = (byte)octal;
                    bytes.Advance(1);
                    continue;
                }

                if (escape == 'x' && Uri.IsHexDigit(Current))
                {
                    int hexadecimal = Uri.FromHex(Current);
                    _position++;
                    if (Uri.IsHexDigit(Current))
                    {
                        hexadecimal = hexadecimal * 16 + Uri.FromHex(Current);
                        _position++;
                    }
                    bytes.GetSpan(1)[0] = (byte)hexadecimal;
                    bytes.Advance(1);
                    continue;
                }

                FlushEscapedBytes();
                result.Append(escape switch
                {
                    'a' => '\a',
                    'b' => '\b',
                    'f' => '\f',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    'v' => '\v',
                    _ => escape,
                });
            }
            Expect('"');
            FlushEscapedBytes();
            return result.ToString();

            void FlushEscapedBytes()
            {
                if (bytes.WrittenCount == 0)
                    return;
                result.Append(Encoding.UTF8.GetString(bytes.WrittenSpan));
                bytes.Clear();
            }
        }

        private string ReadIdentifier()
        {
            int start = _position;
            while (char.IsAsciiLetterOrDigit(Current) || Current is '-' or '_')
                _position++;
            if (_position == start)
                throw new FormatException("Missing identifier in a GDB machine interface record.");
            return _input[start.._position].ToString();
        }

        private bool TryConsume(char value)
        {
            if (Current != value)
                return false;
            _position++;
            return true;
        }

        private void Expect(char value)
        {
            if (!TryConsume(value))
                throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                    $"Expected '{value}' in a GDB machine interface record."));
        }
    }
}
