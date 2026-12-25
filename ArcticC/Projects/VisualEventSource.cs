using System.Globalization;
using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Projects;

internal sealed record VisualEventEdit(string Name, string Source, int Line);

internal static class VisualEventSource
{
    private const string DefaultName = "ButtonClick";

    internal static VisualEventEdit Prepare(string source, string sourcePath, string? currentHandler,
        IReadOnlySet<string> linkedHandlers, bool freestanding = false, bool systemAction = false, bool documentTabs = false,
        bool documentSave = false, bool documentOpen = false, bool processWindow = false,
        (string Path, string Source)? entry = null, IReadOnlyList<string>? fieldNames = null)
    {
        bool namedFields = !freestanding && fieldNames is { Count: > 0 };
        IReadOnlyList<Token> tokens = Lexer.Tokenize(source, sourcePath);
        IReadOnlyList<Statement> program = Parser.Parse(tokens);
        IEnumerable<Statement> expanded;
        if (entry is { } project)
        {
            IReadOnlyList<Statement> entryProgram = Parse(project.Source, project.Path);
            expanded = FreestandingModules.Expand(entryProgram, project.Path)
                .Where(statement => !PathsEqual(statement.Span.FilePath, sourcePath))
                .Concat(program);
        }
        else
        {
            expanded = processWindow ? program : freestanding
                ? FreestandingModules.Expand(program, sourcePath)
                : ModuleLoader.Expand(program, sourcePath);
        }
        Statement[] declarations = expanded.SelectMany(StatementsInScope).ToArray();
        bool slovenian = tokens[0].Kind == TokenKind.LanguageDirective;
        var firstLine = new SourceSpan(1, 1) { FilePath = sourcePath };

        string name;
        if (currentHandler is { Length: > 0 })
        {
            name = currentHandler;
            CheckIdentifier(name, slovenian, firstLine);
            FunctionStatement? existing = program.OfType<FunctionStatement>().FirstOrDefault(function => function.Name == name);
            if (existing is not null)
            {
                int arity = existing.Parameters.Count;
                bool compatible = systemAction ? arity == 0 : documentSave ? arity == 3 :
                    arity == 1 || (documentTabs && arity == 3) || (namedFields && arity == 2);
                if (!compatible)
                {
                    string message = (systemAction, documentSave, documentTabs) switch
                    {
                        (true, _, _) => $"Sistemski dogodek '{name}' mora biti brez parametrov.",
                        (_, true, _) => $"Shranjevanje dokumenta '{name}' potrebuje tri parametre (vnos, pot, zavihek).",
                        (_, _, true) => $"Dogodek '{name}' potrebuje vnos ali tri parametre (vnos, pot, zavihek).",
                        _ when namedFields => $"Dogodek '{name}' potrebuje vnos ali dva parametra (vnos, polja).",
                        _ => $"Dogodek '{name}' mora imeti en parameter.",
                    };
                    throw new LanguageException(existing.Span, message);
                }
                if (declarations.Any(statement => !ReferenceEquals(statement, existing) &&
                    statement is FunctionStatement or TypeStatement && DeclaredName(statement) == name))
                    throw new LanguageException(existing.Span, $"Funkcija ali tip '{name}' je že deklariran drugje.");

                return new VisualEventEdit(name, source, existing.Span.Line);
            }

            if (declarations.FirstOrDefault(statement => DeclaredName(statement) == name) is { } conflict)
                throw new LanguageException(conflict.Span, $"Ime dogodka '{name}' je že v uporabi.");
        }
        else
        {
            var usedNames = new HashSet<string>(linkedHandlers, StringComparer.Ordinal);
            foreach (string declared in declarations.Select(DeclaredName).OfType<string>())
                usedNames.Add(declared);

            name = DefaultName;
            for (int suffix = 2; usedNames.Contains(name); suffix++)
                name = DefaultName + suffix.ToString(CultureInfo.InvariantCulture);
        }

        string newline = GetNewline(source);
        string separator = source.Length == 0 ? string.Empty : source[^1] is '\r' or '\n' ? newline : newline + newline;
        string returnKeyword = slovenian ? "vrni" : "return";
        string returnValue = (systemAction, documentSave, documentOpen, freestanding) switch
        {
            (true, _, _, _) => slovenian ? "res" : "true",
            (_, true, _, _) => slovenian ? "neres" : "false",
            (_, _, true, _) => slovenian ? "nič" : "null",
            (_, _, _, true) => "input",
            _ when namedFields => $"input + \" \" + fields[\"{fieldNames![0]}\"]",
            _ => "\"Klik: \" + input",
        };
        string parameters = systemAction ? string.Empty : documentTabs || documentSave || documentOpen ? "input, path, tab" :
            namedFields ? "input, fields" : "input";
        string generated = source + separator + string.Join(newline,
            $"func {name}({parameters}) {{", $"    {returnKeyword} {returnValue};", "}", string.Empty);

        var generatedProgram = Parser.Parse(Lexer.Tokenize(generated, sourcePath));
        var function = (FunctionStatement)generatedProgram[^1];
        return new VisualEventEdit(name, generated, function.Body.Span.Line + 1);
    }

    internal static string FreestandingSourcePath(string layoutPath, string entryPath, string entrySource, string? currentHandler)
    {
        string adjacent = Path.ChangeExtension(layoutPath, ".arcticc");
        if (!File.Exists(adjacent))
            return entryPath;

        IReadOnlyList<Statement> entryProgram = Parse(entrySource, entryPath);
        if (currentHandler is not null && entryProgram.OfType<FunctionStatement>().Any(function => function.Name == currentHandler))
            return entryPath;

        string directory = Path.GetDirectoryName(entryPath)!;
        return entryProgram.OfType<ImportStatement>().Any(import => import.Alias is null &&
            !import.Path.StartsWith("std:", StringComparison.Ordinal) && !import.Path.StartsWith("dep:", StringComparison.Ordinal) &&
            PathsEqual(Path.GetFullPath(import.Path, directory), adjacent))
            ? adjacent : entryPath;
    }

    private static IReadOnlyList<Statement> Parse(string source, string path) =>
        Parser.Parse(Lexer.Tokenize(source, path));

    private static bool PathsEqual(string? left, string right) =>
        string.Equals(left, right, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void CheckIdentifier(string name, bool slovenian, SourceSpan span)
    {
        IReadOnlyList<Token> tokens = Lexer.Tokenize(slovenian ? "#jezik sl\n" + name : name, span.FilePath);
        int index = slovenian ? 1 : 0;
        if (Interpreter.IsPrintAlias(name) || tokens.Count != index + 2 || tokens[index].Kind != TokenKind.Identifier || tokens[index].Lexeme != name)
            throw new LanguageException(span, $"'{name}' ni veljavno ime dogodka ArcticC.");
    }

    private static string GetNewline(string source)
    {
        int first = source.AsSpan().IndexOfAny('\r', '\n');
        return first < 0 ? Environment.NewLine : source[first] == '\n' ? "\n" :
            first + 1 < source.Length && source[first + 1] == '\n' ? "\r\n" : "\r";
    }

    private static string? DeclaredName(Statement statement) => statement switch
    {
        FunctionStatement function => function.Name,
        TypeStatement type => type.Name,
        AssignmentStatement assignment => assignment.Name,
        ModuleStatement module => module.Alias,
        ImportStatement import when FreestandingEmitter.IsTargetLibrary(import.Path) || import.Path is "std:ui" or "std:process" =>
            FreestandingEmitter.TargetLibraryAlias(import),
        _ => null,
    };

    // Blocks and control flow can declare names in the host scope. Function bodies and modules have their own scopes.
    private static IEnumerable<Statement> StatementsInScope(Statement statement)
    {
        yield return statement;
        IEnumerable<Statement> children = statement switch
        {
            BlockStatement block => block.Statements,
            IfStatement { Else: { } alternate } conditional => [conditional.Then, alternate],
            IfStatement conditional => [conditional.Then],
            ForStatement { Initializer: { } initializer, Increment: { } increment } loop => [initializer, loop.Body, increment],
            ForStatement { Initializer: { } initializer } loop => [initializer, loop.Body],
            ForStatement { Increment: { } increment } loop => [loop.Body, increment],
            ForStatement loop => [loop.Body],
            WhileStatement loop => [loop.Body],
            SwitchStatement selection => selection.Arms.Select(arm => arm.Body),
            _ => [],
        };

        foreach (Statement child in children.SelectMany(StatementsInScope))
            yield return child;
    }
}
