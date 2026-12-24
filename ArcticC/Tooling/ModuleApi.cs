using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record ModuleApiDeclaration(
    string Name,
    IReadOnlyList<string> Parameters,
    bool IsType,
    bool IsExported,
    IReadOnlyList<LiteralExpression?>? Defaults = null)
{
    internal string CallSignature => ModuleApi.FormatSignature(Name, Parameters, Defaults);

    internal string DeclarationText
    {
        get
        {
            string modifier = IsExported ? "export " : string.Empty;
            if (!IsType)
                return $"{modifier}func {CallSignature}";

            string fields = Parameters.Count == 0 ? "{}" : $"{{ {string.Join("; ", Parameters)}; }}";
            return $"{modifier}type {Name} {fields}";
        }
    }
}

internal static class ModuleApi
{
    // Keep insertion names separate from the human-readable parameter defaults.
    internal static string FormatSignature(string name, IReadOnlyList<string> parameters,
        IReadOnlyList<LiteralExpression?>? defaults)
    {
        if (defaults is not { Count: > 0 })
            return $"{name}({string.Join(", ", parameters)})";

        var labels = parameters.Select((parameter, index) => defaults[index] is { } literal
            ? $"{parameter} = {Program.FormatLiteral(literal.Value)}"
            : parameter);
        return $"{name}({string.Join(", ", labels)})";
    }

    internal static IReadOnlyList<ModuleApiDeclaration> GetDeclarations(IReadOnlyList<Statement> statements)
    {
        bool explicitExports = ModuleLoader.UsesExplicitExports(statements);
        var declarations = new List<ModuleApiDeclaration>();
        foreach (Statement statement in statements)
        {
            switch (statement)
            {
                case FunctionStatement function when !explicitExports || function.IsExported:
                    declarations.Add(new(function.Name, function.Parameters, IsType: false, function.IsExported, function.Defaults));
                    break;
                case TypeStatement type when !explicitExports || type.IsExported:
                    declarations.Add(new(type.Name, type.Fields, IsType: true, type.IsExported));
                    break;
            }
        }

        return declarations.AsReadOnly();
    }

    internal static IReadOnlyList<ModuleApiDeclaration> ReadImport(ImportStatement import, string? sourcePath) =>
        GetDeclarations(ModuleLoader.ReadImport(import, sourcePath));
}
