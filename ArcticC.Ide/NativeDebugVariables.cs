using System.Globalization;
using System.Text;

namespace ArcticC.Ide;

internal sealed record NativeDebugVariable(string Name, string Value, ulong Address);

internal static class NativeDebugVariables
{
    private const int VariableLimit = 64;
    private const int SlotLimit = 512;
    private const int ScopeLimit = 32;
    private const int TextLimit = 160;

    internal static async Task<IReadOnlyList<NativeDebugVariable>> ReadAsync(GdbSession session, CancellationToken token)
    {
        var variables = new List<NativeDebugVariable>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ulong scopeAddress = await ReadUnsignedAsync(session, "scope", token);
        for (int depth = 0; scopeAddress != 0 && depth < ScopeLimit && variables.Count < VariableLimit; depth++)
        {
            string scope = $"((AcScope *)0x{scopeAddress:X})";
            ulong slots = await ReadUnsignedAsync(session, $"{scope}->variable_count", token);
            int count = (int)Math.Min(slots, SlotLimit);
            for (int index = 0; index < count && variables.Count < VariableLimit; index++)
            {
                string entry = $"{scope}->variables[{index}]";
                string? name = DecodePointerString(await session.EvaluateAsync($"(const char *){entry}.name", token));
                if (name is null || !seen.Add(name))
                    continue;

                string value = $"{entry}.value";
                ulong address = await ReadUnsignedAsync(session, $"&({value})", token);
                variables.Add(new(name, await ReadValueAsync(session, value, token), address));
            }
            scopeAddress = await ReadUnsignedAsync(session, $"{scope}->parent", token);
        }
        return variables;
    }

    private static async Task<string> ReadValueAsync(GdbSession session, string value, CancellationToken token)
    {
        string kind = await session.EvaluateAsync($"{value}.kind", token);
        switch (kind)
        {
            case "AC_VALUE_NULL":
                return "null";
            case "AC_VALUE_NUMBER":
                ulong integer = await ReadUnsignedAsync(session, $"{value}.is_integer", token);
                return await session.EvaluateAsync(integer != 0 ? $"{value}.as.integer" : $"{value}.as.number", token);
            case "AC_VALUE_BOOL":
                ulong boolean = await ReadUnsignedAsync(session, $"{value}.as.boolean", token);
                return boolean != 0 ? "true" : "false";
            case "AC_VALUE_TEXT":
                return await ReadTextAsync(session, $"{value}.as.text", token);
            case "AC_VALUE_ARRAY":
                return $"Tabela ({await ReadUnsignedAsync(session, $"{value}.as.array->count", token)})";
            case "AC_VALUE_LIST":
                return $"Seznam ({await ReadUnsignedAsync(session, $"{value}.as.list->count", token)})";
            case "AC_VALUE_DICT":
                return $"Slovar ({await ReadUnsignedAsync(session, $"{value}.as.dict->count", token)})";
            case "AC_VALUE_OBJECT":
                return DecodePointerString(await session.EvaluateAsync($"{value}.as.object->type_name", token)) ?? "Objekt";
            case "AC_VALUE_MODULE":
                return "Modul";
            default:
                return kind;
        }
    }

    private static async Task<string> ReadTextAsync(GdbSession session, string text, CancellationToken token)
    {
        ulong length = await ReadUnsignedAsync(session, $"{text}.length", token);
        ulong isChar = await ReadUnsignedAsync(session, $"{text}.is_char", token);
        string delimiter = isChar != 0 ? "'" : "\"";
        if (length == 0)
            return delimiter + delimiter;

        ulong bytes = await ReadUnsignedAsync(session, $"{text}.bytes", token);
        byte[] content = await session.ReadMemoryAsync(bytes, (int)Math.Min(length, TextLimit), token);
        string escaped = Encoding.UTF8.GetString(content)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(delimiter, "\\" + delimiter, StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\0", "\\0", StringComparison.Ordinal);
        return delimiter + escaped + (length > (ulong)content.Length ? "…" : "") + delimiter;
    }

    private static async Task<ulong> ReadUnsignedAsync(GdbSession session, string expression, CancellationToken token)
    {
        string value = await session.EvaluateAsync($"(unsigned long long)({expression})", token);
        if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong number))
            throw new InvalidOperationException($"GDB je vrnil neveljavno število: {value}");
        return number;
    }

    private static string? DecodePointerString(string result)
    {
        int quote = result.IndexOf('"');
        return quote < 0 ? null : GdbMi.DecodeCString(result[quote..]);
    }
}
