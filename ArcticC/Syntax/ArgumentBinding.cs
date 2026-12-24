namespace ArcticC.Syntax;

// Keep expressions in source order. The returned array maps each parameter to
// the corresponding evaluated value, or -1 for a default.
internal static class ArgumentBinding
{
    internal static int[] Bind(FunctionStatement function, int count,
        IReadOnlyList<string?> names, SourceSpan span) =>
        Bind(function.Name, function.Parameters, function.Defaults, count, names, span);

    internal static int[] Bind(TypeStatement type, int count,
        IReadOnlyList<string?> names, SourceSpan span) =>
        Bind(type.Name, type.Fields, [], count, names, span);

    private static int[] Bind(string name, IReadOnlyList<string> parameters,
        IReadOnlyList<LiteralExpression?> defaults, int count, IReadOnlyList<string?> names, SourceSpan span)
    {
        if (count > parameters.Count || (names.Count == 0 && defaults.Count == 0 && count != parameters.Count))
            throw new LanguageException(span, $"Function '{name}' expects {parameters.Count} argument(s), got {count}.");

        int[] sources = new int[parameters.Count];
        Array.Fill(sources, -1);
        for (int i = 0; i < count; i++)
        {
            int parameter = i;
            if (names.Count != 0 && names[i] is string label)
            {
                parameter = 0;
                while (parameter < parameters.Count && parameters[parameter] != label)
                    parameter++;
                if (parameter == parameters.Count)
                    throw new LanguageException(span, $"Unknown argument '{label}' for '{name}'.");
                if (sources[parameter] >= 0)
                    throw new LanguageException(span, $"Duplicate argument '{label}' for '{name}'.");
            }
            sources[parameter] = i;
        }

        for (int i = 0; i < parameters.Count; i++)
            if (sources[i] < 0 && (defaults.Count == 0 || defaults[i] is null))
                throw new LanguageException(span, $"Missing argument '{parameters[i]}' for '{name}'.");
        return sources;
    }
}
