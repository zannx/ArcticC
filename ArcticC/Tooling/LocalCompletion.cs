using ArcticC.Runtime;
using ArcticC.Syntax;
using EditorToken = ArcticC.Syntax.Lexer.EditorToken;

namespace ArcticC.Tooling;

internal enum LocalCompletionKind { Function, Type, Parameter, Variable }

internal sealed record LocalCompletionItem(string Name, LocalCompletionKind Kind, IReadOnlyList<string> Parameters,
    IReadOnlyList<LiteralExpression?>? Defaults = null, IReadOnlyList<TypeAnnotation?>? ParameterTypes = null,
    TypeAnnotation? ReturnType = null)
{
    internal string DisplayText => Kind is LocalCompletionKind.Function or LocalCompletionKind.Type
        ? ModuleApi.FormatSignature(Name, Parameters, Defaults, ParameterTypes, ReturnType) : Name;
}

internal sealed record LocalCompletionResult(int ReplacementStart, int ReplacementLength, string Prefix,
    IReadOnlyList<LocalCompletionItem> Items);

internal static class LocalCompletion
{
    private const int MaximumSourceCharacters = 512_000;
    private const int MaximumItems = 128;
    private static readonly LocalCompletionResult Empty = new(0, 0, string.Empty, []);
    private static readonly SourceSpan CursorMarker = new(int.MaxValue, 1);

    internal static LocalCompletionResult Query(string source, int caret, string? sourcePath, bool freestanding,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (caret < 0 || caret > source.Length || source.Length > MaximumSourceCharacters)
            return Empty;

        IReadOnlyList<EditorToken> scanned = Lexer.TokenizeForEditor(source, sourcePath);
        if (scanned.Any(token => ModuleCompletion.ContainsProtectedCaret(token, caret)))
            return Empty;

        EditorToken[] tokens = scanned.Where(token => !token.IsComment).ToArray();
        int word = FindIdentifier(tokens, caret);
        int start = word < 0 ? caret : tokens[word].Start;
        int end = word < 0 ? caret : tokens[word].End;
        int previous = word < 0 ? Array.FindLastIndex(tokens, token => token.End <= start) : word - 1;
        if (previous >= 0 && tokens[previous].Kind == TokenKind.Dot)
            return Empty;

        // After a complete keyword the caret is in the next expression. While typing
        // inside a keyword, completion should never replace part of the keyword.
        if (word < 0 && tokens.Any(token => token.Start < caret && caret < token.End))
            return Empty;

        if (!TryCompletePrefix(tokens, previous, cancellationToken, out IReadOnlyList<Statement> program))
            return Empty;

        var scopes = new LexicalScopes(freestanding, cancellationToken);
        if (!scopes.FindCursor(program, new CompletionScope(null), topLevel: true) || scopes.AtCursor is not { } current)
            return Empty;

        string prefix = source[start..caret];
        int next = word < 0 ? previous + 1 : word + 1;
        bool callOnly = next < tokens.Length && tokens[next].Kind == TokenKind.LeftParenthesis;
        LocalCompletionItem[] items = Candidates(current, prefix, callOnly, cancellationToken).Take(MaximumItems).ToArray();
        return new(start, end - start, prefix, Array.AsReadOnly(items));
    }

    private static int FindIdentifier(IReadOnlyList<EditorToken> tokens, int caret)
    {
        for (int index = 0; index < tokens.Count && tokens[index].Start <= caret; index++)
            if (tokens[index].Kind == TokenKind.Identifier && caret <= tokens[index].End)
                return index;
        return -1;
    }

    private static bool TryCompletePrefix(EditorToken[] input, int previous,
        CancellationToken cancellationToken, out IReadOnlyList<Statement> program)
    {
        program = [];
        var groups = new Stack<TokenKind>();
        int boundary = -1;
        int braceCountAtBoundary = 0;
        for (int index = 0; index <= previous; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TokenKind? kind = input[index].Kind;
            switch (kind)
            {
                case TokenKind.LeftParenthesis:
                    groups.Push(TokenKind.RightParenthesis);
                    break;
                case TokenKind.LeftBracket:
                    groups.Push(TokenKind.RightBracket);
                    break;
                case TokenKind.LeftBrace:
                    if (index >= 2 && input[index - 2].Kind == TokenKind.Type)
                        groups.Push(TokenKind.Type); // A type body is not an expression context.
                    else
                        groups.Push(TokenKind.RightBrace);
                    SetBoundary(index);
                    break;
                case TokenKind.RightBrace:
                case TokenKind.RightParenthesis:
                case TokenKind.RightBracket:
                    if (!groups.TryPop(out TokenKind expected) ||
                        expected != kind && (expected != TokenKind.Type || kind != TokenKind.RightBrace))
                        return false;
                    if (kind == TokenKind.RightBrace)
                        SetBoundary(index);
                    break;
                case TokenKind.LanguageDirective:
                case TokenKind.Semicolon:
                case TokenKind.Colon when input[boundary + 1].Kind is TokenKind.Case or TokenKind.Default:
                    SetBoundary(index);
                    break;
            }
        }

        if (groups.Contains(TokenKind.Type))
            return false;
        // A pending declaration header, parameter list, or import alias is not
        // where a reference to an existing symbol belongs.
        if (boundary < previous && input[boundary + 1].Kind is
            (TokenKind.Func or TokenKind.Type or TokenKind.Import or TokenKind.Export or TokenKind.LanguageDirective))
            return false;
        if (boundary + 1 == previous && input[previous].Token is { Kind: TokenKind.Identifier } keyword &&
            (keyword.Lexeme is "local" or "enum" || input[0].Kind == TokenKind.LanguageDirective &&
                keyword.Lexeme is "lokalno" or "naštevanje"))
            return false;

        var completed = new List<Token>(boundary + 4 + braceCountAtBoundary);
        for (int index = 0; index <= boundary; index++)
        {
            if (input[index].Token is not { } token)
                return false;
            completed.Add(token);
        }
        // Keep only completed statements before the pending expression. The
        // parser still sees the actual open blocks when we add the cursor.
        completed.Add(new Token(TokenKind.Identifier, "_completion_cursor", CursorMarker));
        completed.Add(new Token(TokenKind.Semicolon, ";", CursorMarker));
        for (int count = 0; count < braceCountAtBoundary; count++)
            completed.Add(new Token(TokenKind.RightBrace, "}", CursorMarker));
        completed.Add(new Token(TokenKind.EndOfFile, string.Empty, CursorMarker));
        try
        {
            program = Parser.Parse(completed);
            return true;
        }
        catch (LanguageException)
        {
            return false;
        }

        void SetBoundary(int index)
        {
            if (groups.TryPeek(out TokenKind closing) && closing != TokenKind.RightBrace)
                return;
            boundary = index;
            braceCountAtBoundary = groups.Count;
        }
    }

    private static IEnumerable<LocalCompletionItem> Candidates(CompletionScope active, string prefix, bool callOnly,
        CancellationToken cancellationToken)
    {
        var valuesSeen = new HashSet<string>(StringComparer.Ordinal);
        var callablesSeen = new HashSet<string>(StringComparer.Ordinal);
        for (CompletionScope? scope = active; scope is not null; scope = scope.Parent)
        {
            if (!callOnly)
            {
                foreach (LocalCompletionItem item in scope.Values.Values.OrderBy(item => item.Kind)
                    .ThenBy(item => item.Name, StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (valuesSeen.Add(item.Name) && item.Name.StartsWith(prefix, StringComparison.Ordinal))
                        yield return item;
                }
            }

            foreach ((string name, LocalCompletionItem? item) in scope.Callables.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (callablesSeen.Add(name) && item is not null && name.StartsWith(prefix, StringComparison.Ordinal))
                    yield return item;
            }
        }

        // Offer the preferred spelling even when typing on an ASCII keyboard.
        if (prefix.Length >= 2 && ("izpiši".StartsWith(prefix, StringComparison.Ordinal) ||
            "izpisi".StartsWith(prefix, StringComparison.Ordinal)) && !callablesSeen.Contains("izpiši"))
            yield return new("izpiši", LocalCompletionKind.Function, ["prva", "..."]);
    }

    private sealed class CompletionScope(CompletionScope? parent, bool isBlock = false)
    {
        internal CompletionScope? Parent { get; } = parent;
        private CompletionScope FunctionScope => isBlock ? Parent!.FunctionScope : this;
        internal Dictionary<string, LocalCompletionItem> Values { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, LocalCompletionItem?> Callables { get; } = new(StringComparer.Ordinal);

        internal void Assign(string name)
        {
            // The parser lowers a local to name$position@file and introduces
            // $sequence and $index for element loops. Only the local has a source name.
            int suffix = name.IndexOf('$');
            if (suffix == 0)
                return;
            if (suffix > 0)
            {
                string local = name[..suffix];
                Values[local] = new(local, LocalCompletionKind.Variable, []);
                return;
            }

            for (CompletionScope? scope = this; scope is not null; scope = scope.Parent)
                if (scope.Values.ContainsKey(name))
                    return;
            FunctionScope.Values.Add(name, new(name, LocalCompletionKind.Variable, []));
        }

        internal void AddCallable(string name, LocalCompletionKind kind, IReadOnlyList<string> parameters,
            IReadOnlyList<LiteralExpression?>? defaults = null, IReadOnlyList<TypeAnnotation?>? types = null,
            TypeAnnotation? returnType = null)
        {
            var callables = FunctionScope.Callables;
            if (Interpreter.IsPrintAlias(name) || !callables.TryAdd(name, new(name, kind, parameters, defaults, types, returnType)))
                callables[name] = null;
        }
    }

    private sealed class LexicalScopes(bool freestanding, CancellationToken cancellationToken)
    {
        internal CompletionScope? AtCursor { get; private set; }

        internal bool FindCursor(IReadOnlyList<Statement> statements, CompletionScope scope, bool topLevel = false)
        {
            for (int index = 0; index < statements.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Statement statement = statements[index];
                // The recovered cursor is the final statement in the parsed prefix.
                bool canContainCursor = index == statements.Count - 1;
                switch (statement)
                {
                    case ExpressionStatement { Span: var span } when span == CursorMarker:
                        AtCursor = scope;
                        return true;
                    case AssignmentStatement assignment:
                        scope.Assign(assignment.Name);
                        break;
                    case FunctionStatement function:
                        if (!freestanding || topLevel)
                            scope.AddCallable(function.Name, LocalCompletionKind.Function, function.Parameters,
                                function.Defaults, function.ParameterTypes, function.ReturnType);
                        if (canContainCursor && ContainsCursor(function.Body))
                        {
                            if (freestanding && !topLevel)
                                return false;
                            var nested = new CompletionScope(scope);
                            foreach (string parameter in function.Parameters)
                                nested.Values.Add(parameter, new(parameter, LocalCompletionKind.Parameter, []));
                            return FindCursor(function.Body.Statements, nested);
                        }
                        break;
                    case TypeStatement type when !freestanding:
                        scope.AddCallable(type.Name, LocalCompletionKind.Type, type.Fields, types: type.FieldTypes);
                        break;
                    case BlockStatement block:
                        if (FindCursor(block.Statements, new CompletionScope(scope, isBlock: true)))
                            return true;
                        break;
                    case IfStatement conditional when canContainCursor:
                        if (ContainsCursor(conditional.Then))
                            return FindCursor(conditional.Then.Statements, scope);
                        if (conditional.Else is { } alternative && ContainsCursor(alternative))
                            return FindCursor([alternative], scope);
                        break;
                    case ForStatement loop:
                        var loopScope = new CompletionScope(scope, isBlock: true);
                        if (loop.Initializer is AssignmentStatement initial)
                            loopScope.Assign(initial.Name);
                        if (canContainCursor && ContainsCursor(loop.Body))
                            return FindCursor(loop.Body.Statements, loopScope);
                        break;
                    case WhileStatement loop when canContainCursor && ContainsCursor(loop.Body):
                        return FindCursor(loop.Body.Statements, scope);
                    case SwitchStatement selection when canContainCursor:
                        foreach (SwitchArm arm in selection.Arms)
                            if (ContainsCursor(arm.Body))
                                return FindCursor(arm.Body.Statements, scope);
                        break;
                }
            }
            return false;
        }

        private bool ContainsCursor(Statement statement)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return statement switch
            {
                ExpressionStatement { Span: var span } => span == CursorMarker,
                FunctionStatement function => ContainsCursor(function.Body),
                BlockStatement block => block.Statements.Any(ContainsCursor),
                IfStatement conditional => ContainsCursor(conditional.Then) ||
                    conditional.Else is { } alternative && ContainsCursor(alternative),
                ForStatement loop => ContainsCursor(loop.Body),
                WhileStatement loop => ContainsCursor(loop.Body),
                SwitchStatement selection => selection.Arms.Any(arm => ContainsCursor(arm.Body)),
                _ => false,
            };
        }
    }
}
