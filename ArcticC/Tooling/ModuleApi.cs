using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record ModuleApiDeclaration(
    string Name,
    IReadOnlyList<string> Parameters,
    bool IsType,
    bool IsExported,
    IReadOnlyList<LiteralExpression?>? Defaults = null,
    IReadOnlyList<TypeAnnotation?>? ParameterTypes = null,
    TypeAnnotation? ReturnType = null)
{
    internal string CallSignature => ModuleApi.FormatSignature(Name, Parameters, Defaults, ParameterTypes, ReturnType);

    internal string DeclarationText
    {
        get
        {
            string modifier = IsExported ? "export " : string.Empty;
            if (!IsType)
                return $"{modifier}func {CallSignature}";

            var labels = ModuleApi.FormatParameters(Parameters, Defaults, ParameterTypes);
            string fields = Parameters.Count == 0 ? "{}" : $"{{ {string.Join("; ", labels)}; }}";
            return $"{modifier}type {Name} {fields}";
        }
    }
}

internal static class ModuleApi
{
    // Keep insertion names separate from the human-readable parameter defaults.
    internal static string FormatSignature(string name, IReadOnlyList<string> parameters,
        IReadOnlyList<LiteralExpression?>? defaults, IReadOnlyList<TypeAnnotation?>? types = null,
        TypeAnnotation? returnType = null)
    {
        string suffix = returnType is null ? string.Empty : $": {returnType.DisplayName}";
        return $"{name}({string.Join(", ", FormatParameters(parameters, defaults, types))}){suffix}";
    }

    internal static IEnumerable<string> FormatParameters(IReadOnlyList<string> parameters,
        IReadOnlyList<LiteralExpression?>? defaults, IReadOnlyList<TypeAnnotation?>? types)
    {
        for (int i = 0; i < parameters.Count; i++)
        {
            string label = parameters[i];
            if (types is { Count: > 0 } && types[i] is { } type)
                label += $": {type.DisplayName}";
            if (defaults is { Count: > 0 } && defaults[i] is { } literal)
                label += $" = {Program.FormatLiteral(literal.Value)}";
            yield return label;
        }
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
                    declarations.Add(new(function.Name, function.Parameters, IsType: false, function.IsExported,
                        function.Defaults, function.ParameterTypes, function.ReturnType));
                    break;
                case TypeStatement type when !explicitExports || type.IsExported:
                    declarations.Add(new(type.Name, type.Fields, IsType: true, type.IsExported, ParameterTypes: type.FieldTypes));
                    break;
            }
        }

        return declarations.AsReadOnly();
    }

    internal static IReadOnlyList<ModuleApiDeclaration> ReadImport(ImportStatement import, string? sourcePath) =>
        GetDeclarations(ModuleLoader.ReadImport(import, sourcePath));
}
