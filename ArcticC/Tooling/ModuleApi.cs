using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record ModuleApiDeclaration(
    string Name,
    IReadOnlyList<string> Parameters,
    bool IsType,
    bool IsExported)
{
    internal string CallSignature => $"{Name}({string.Join(", ", Parameters)})";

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
    internal static IReadOnlyList<ModuleApiDeclaration> GetDeclarations(IReadOnlyList<Statement> statements)
    {
        bool explicitExports = ModuleLoader.UsesExplicitExports(statements);
        var declarations = new List<ModuleApiDeclaration>();
        foreach (Statement statement in statements)
        {
            switch (statement)
            {
                case FunctionStatement function when !explicitExports || function.IsExported:
                    declarations.Add(new(function.Name, function.Parameters, IsType: false, function.IsExported));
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
