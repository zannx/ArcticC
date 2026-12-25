using System.Text.Json;
using ArcticC.Runtime;
using ArcticC.Syntax;
using EditorToken = ArcticC.Syntax.Lexer.EditorToken;

namespace ArcticC.Tooling;

internal sealed partial class LanguageServer
{
    private object? Query(string method, JsonElement parameters)
    {
        Document document = documents[RequiredString(parameters.GetProperty("textDocument"), "uri")];
        if (method == "textDocument/formatting")
        {
            try
            {
                string text = SourceFormatter.Format(document.Text, document.FilePath ?? document.Uri);
                return text == document.Text ? Array.Empty<object>() :
                    new[] { new { range = document.Range(0, document.Text.Length), newText = text } };
            }
            catch (LanguageException) { return Array.Empty<object>(); }
        }

        int offset = document.Offset(parameters.GetProperty("position"));
        switch (method)
        {
            case "textDocument/completion":
            {
                var (range, symbols) = Candidates(document, offset);
                return symbols.Select(symbol => new
                {
                    label = symbol.Name,
                    kind = symbol.Kind,
                    detail = symbol.Detail,
                    textEdit = new { range, newText = symbol.Name }
                }).ToArray();
            }
            case "textDocument/definition":
            {
                SourceDefinition? target = Definition(document, offset);
                if (target is null)
                    return null;
                string uri = target.Span.FilePath is { } path
                    ? OpenFile(path)?.Uri ?? new Uri(path).AbsoluteUri : document.Uri;
                Position start = PositionOf(target.Span);
                return new { uri, range = new TextRange(start, start with { Character = start.Character + target.Length }) };
            }
            case "textDocument/hover":
            {
                var token = Lexer.TokenizeForEditor(document.Text, document.FilePath)
                    .FirstOrDefault(t => t.Kind == TokenKind.Identifier && t.Start <= offset && offset <= t.End);
                if (token.Token is null || Lookup(document, token) is not { } symbol)
                    return null;
                return new
                {
                    contents = new { kind = "plaintext", value = symbol.Detail },
                    range = document.Range(token.Start, token.End - token.Start)
                };
            }
            case "textDocument/signatureHelp":
                return SignatureHelp(document, offset);
            default:
                return null;
        }
    }

    private SourceDefinition? Definition(Document document, int offset)
    {
        var open = new Dictionary<string, string>(Paths);
        foreach (var other in documents.Values)
            if (other.FilePath != null)
                open[other.FilePath] = other.Text;
        return SourceNavigation.FindDefinition(document.Text, document.FilePath, offset, open,
            document.IsFreestanding(), CancellationToken.None);
    }

    // CompletionItemKind.Function, Class and Variable in LSP.
    private sealed record Symbol(string Name, int Kind, string Detail, ModuleApiDeclaration? Callable)
    {
        internal static Symbol FromDeclaration(ModuleApiDeclaration declaration) =>
            new(declaration.Name, declaration.IsType ? 7 : 3, declaration.DeclarationText, declaration);

        internal static Symbol FromLocal(LocalCompletionItem local) =>
            local.Kind is LocalCompletionKind.Function or LocalCompletionKind.Type
                ? FromDeclaration(new(local.Name, local.Parameters, local.Kind == LocalCompletionKind.Type,
                    false, local.Defaults, local.ParameterTypes, local.ReturnType))
                : new(local.Name, 6, $"{local.Kind.ToString().ToLowerInvariant()} {local.Name}", null);
    }

    private (TextRange Range, IEnumerable<Symbol> Items) Candidates(Document document, int offset)
    {
        IReadOnlyList<ModuleApiDeclaration> ReadImport(ImportStatement import)
        {
            if (ModuleLoader.ResolveImportFile(import, document.FilePath) is { } path && OpenFile(path) is { } open)
                return ModuleApi.GetDeclarations(Parser.Parse(Lexer.Tokenize(open.Text, path)));
            return ModuleApi.ReadImport(import, document.FilePath);
        }

        var modules = ModuleCompletion.Query(document.Text, offset, document.FilePath, includeMembers: true, ReadImport);
        if (modules.Members.Count > 0)
            return (document.Range(modules.ReplacementStart, modules.ReplacementLength),
                modules.Members.Select(Symbol.FromDeclaration));
        var locals = LocalCompletion.Query(document.Text, offset, document.FilePath, document.IsFreestanding());
        return (document.Range(locals.ReplacementStart, locals.ReplacementLength), locals.Items.Select(Symbol.FromLocal));
    }

    private Symbol? Lookup(Document document, EditorToken token)
    {
        string name = token.Token!.Lexeme;
        var match = Candidates(document, token.End).Items.FirstOrDefault(item => item.Name == name);
        if (match != null)
            return match;

        // Completion intentionally ignores declarations after the caret. For
        // a complete declaration or unaliased import, navigation can do more.
        if (Definition(document, token.Start) is { TargetText: { } source, Span: var span })
        {
            try
            {
                var program = Parser.ParseNavigationPrefix(Lexer.Tokenize(source, span.FilePath));
                foreach (Statement statement in program)
                {
                    if ((statement is FunctionStatement function && function.NameSpan == span) ||
                        (statement is TypeStatement type && type.NameSpan == span))
                        return Symbol.FromDeclaration(ModuleApi.GetDeclarations([statement]).Single());
                }
            }
            catch (LanguageException) { }
        }
        return null;
    }

    private object? SignatureHelp(Document document, int offset)
    {
        var tokens = Lexer.TokenizeForEditor(document.Text, document.FilePath)
            .Where(t => !t.IsComment && t.End <= offset).ToArray();
        // Walk backwards to the innermost open call. Commas in a completed
        // nested call, array or string do not advance the argument index.
        int depth = 0, argument = 0;
        string? named = null;
        for (int i = tokens.Length - 1; i >= 0; i--)
        {
            switch (tokens[i].Kind)
            {
                case TokenKind.RightBracket or TokenKind.RightParenthesis:
                    depth++;
                    break;
                case TokenKind.LeftBracket or TokenKind.LeftParenthesis when depth > 0:
                    depth--;
                    break;
                case TokenKind.LeftBracket:
                    argument = 0;
                    named = null;
                    break;
                case TokenKind.Comma when depth == 0:
                    argument++;
                    break;
                case TokenKind.Colon when depth == 0 && argument == 0 && i > 0:
                    named = tokens[i - 1].Token?.Lexeme;
                    break;
                case TokenKind.Semicolon or TokenKind.LeftBrace or TokenKind.RightBrace:
                    return null;
                case TokenKind.LeftParenthesis:
                    if (i == 0 || tokens[i - 1].Kind != TokenKind.Identifier)
                    {
                        argument = 0;
                        named = null;
                        break;
                    }
                    if (Lookup(document, tokens[i - 1])?.Callable is not { } callable)
                        return null;
                    var labels = ModuleApi.FormatParameters(callable.Parameters, callable.Defaults, callable.ParameterTypes);
                    var parameters = labels.Select(label => new { label }).ToArray();
                    if (named != null)
                        argument = Array.IndexOf(callable.Parameters.ToArray(), named);
                    return new
                    {
                        signatures = new[] { new { label = callable.CallSignature, parameters } },
                        activeSignature = 0,
                        activeParameter = argument >= 0 && argument < parameters.Length ? argument : 0
                    };
            }
        }
        return null;
    }
}
