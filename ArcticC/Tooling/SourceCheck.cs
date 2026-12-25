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
        Func<string, ProjectManifest>? readManifest = null, Func<string, bool>? manifestExists = null,
        bool strict = false, bool? process = null, string? windowClickHandler = null)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<Statement> statements = Parser.Parse(Lexer.Tokenize(source, sourcePath));
            ProjectManifest? project = freestanding is null ? FindProject(sourcePath) : null;
            bool system = freestanding ?? project?.IsFreestanding ?? false;
            if (strict && (process ?? (system && IsProcessSource(sourcePath, project, statements))))
            {
                _ = FreestandingEmitter.EmitUserProgram(statements, windowClickHandler);
                SemanticCheck.Validate(statements, freestanding: true, cancellationToken);
                return null;
            }
            IReadOnlyList<Statement> expanded = system
                ? FreestandingModules.Link(statements, sourcePath, readSourceModule, cancellationToken, readManifest, manifestExists)
                : ModuleLoader.Expand(statements, sourcePath, readSourceModule: readSourceModule,
                    cancellationToken: cancellationToken, readManifest: readManifest, manifestExists: manifestExists);
            cancellationToken.ThrowIfCancellationRequested();
            if (!system)
                SemanticCheck.ValidateTypes(expanded, freestanding: false, cancellationToken);
            if (strict)
                SemanticCheck.Validate(expanded, system, cancellationToken);
            return null;
        }
        catch (LanguageException exception)
        {
            return new SourceDiagnostic(exception.Span, exception.Message);
        }
        catch (NativeCompilationException exception)
        {
            return new SourceDiagnostic(new SourceSpan(1, 1) { FilePath = sourcePath }, exception.Message);
        }
    }

    private static bool IsProcessSource(string? sourcePath, ProjectManifest? project, IReadOnlyList<Statement> statements)
    {
        if (sourcePath is null || !statements.OfType<ImportStatement>().Any(import => import.Path is "std:process" or "std:ui"))
            return false;
        project ??= FindProject(sourcePath);
        if (project?.Applications.Values.Contains(Path.GetFullPath(sourcePath), StringComparer.OrdinalIgnoreCase) == true)
            return true;
        try
        {
            return ProjectWorkspace.FindProcessLayoutPath(sourcePath) is { } path && VisualMarkup.Load(path).Root.ProcessWindow;
        }
        catch (VisualMarkupException)
        {
            // The layout is checked separately.
            return false;
        }
    }

    private static ProjectManifest? FindProject(string? sourcePath)
    {
        if (sourcePath is null)
            return null;

        try
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
            return ProjectManifest.FindNearest(directory) is { } path ? ProjectManifest.Load(path) : null;
        }
        catch (Exception exception) when (exception is ProjectManifestException or ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
