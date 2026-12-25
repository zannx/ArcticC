using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ArcticC.Tooling;

// Both editor protocols use ASCII headers with a byte count and a UTF-8 JSON body.
internal static class EditorMessage
{
    private const int MaxHeaderBytes = 8192;
    internal const int MaxMessageBytes = 16 * 1024 * 1024;

    internal static byte[]? Read(Stream input)
    {
        int length = -1;
        var line = new StringBuilder();
        for (int count = 0; count < MaxHeaderBytes; count++)
        {
            int value = input.ReadByte();
            if (value == -1 && count == 0)
                return null;
            if (value is < 0 or > 127)
                throw new InvalidDataException("Invalid or truncated message header.");
            if (value != '\n')
            {
                line.Append((char)value);
                continue;
            }

            string header = line.ToString().TrimEnd('\r');
            line.Clear();
            if (header.Length == 0)
            {
                if (length < 0)
                    throw new InvalidDataException("Missing Content-Length.");
                byte[] bytes = new byte[length];
                input.ReadExactly(bytes);
                return bytes;
            }
            int colon = header.IndexOf(':');
            if (colon < 1)
                throw new InvalidDataException("Malformed message header.");
            if (header[..colon].Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                (length >= 0 || !int.TryParse(header.AsSpan(colon + 1).Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out length) || length > MaxMessageBytes))
                throw new InvalidDataException("Invalid or oversized Content-Length.");
        }
        throw new InvalidDataException("Message header is too long.");
    }

    internal static void Write(Stream output, object message)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, JsonSerializerOptions.Web);
        output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
        output.Write(body);
        output.Flush();
    }
}
