using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record SourceDiagnostic(SourceSpan Span, string Message);

internal static class SourceCheck
{
    internal static SourceDiagnostic? FindError(string source, string? sourcePath, bool? freestanding = null)
    {
        try
        {
            IReadOnlyList<Statement> statements = Parser.Parse(Lexer.Tokenize(source, sourcePath));
            _ = (freestanding ?? IsFreestandingProject(sourcePath))
                ? FreestandingModules.Link(statements, sourcePath)
                : ModuleLoader.Expand(statements, sourcePath);
            return null;
        }
        catch (LanguageException exception)
        {
            return new SourceDiagnostic(exception.Span, exception.Message);
        }
    }

    private static bool IsFreestandingProject(string? sourcePath)
    {
        if (sourcePath is null)
            return false;

        try
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
            return ProjectManifest.FindNearest(directory) is { } path && ProjectManifest.Load(path).IsFreestanding;
        }
        catch (Exception exception) when (exception is ProjectManifestException or ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
