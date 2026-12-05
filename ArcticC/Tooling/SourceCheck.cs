using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record SourceDiagnostic(SourceSpan Span, string Message);

internal static class SourceCheck
{
    internal static SourceDiagnostic? FindError(string source, string? sourcePath, bool? freestanding = null,
        Func<string, IReadOnlyList<Statement>>? readSourceModule = null, CancellationToken cancellationToken = default,
        Func<string, ProjectManifest>? readManifest = null, Func<string, bool>? manifestExists = null)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<Statement> statements = Parser.Parse(Lexer.Tokenize(source, sourcePath));
            _ = (freestanding ?? IsFreestandingProject(sourcePath))
                ? FreestandingModules.Link(statements, sourcePath, readSourceModule, cancellationToken, readManifest, manifestExists)
                : ModuleLoader.Expand(statements, sourcePath, readSourceModule: readSourceModule,
                    cancellationToken: cancellationToken, readManifest: readManifest, manifestExists: manifestExists);
            cancellationToken.ThrowIfCancellationRequested();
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
