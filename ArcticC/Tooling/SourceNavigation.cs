using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record SourceDefinition(SourceSpan Span, int Length, string? TargetText = null);

internal static partial class SourceNavigation
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static SourceDefinition? FindDefinition(string source, string? sourcePath, int position,
        IReadOnlyDictionary<string, string> openSources, bool freestanding, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (position < 0 || position > source.Length)
            return null;

        try
        {
            var sources = new NavigationSources(source, sourcePath, openSources, cancellationToken);
            Token? selected = TokenAt(source, sources.EntryPath, position);
            if (selected is not { Kind: TokenKind.Identifier or TokenKind.String })
                return null;

            IReadOnlyList<Statement> program = ParseCompleteStatements(source, sources.EntryPath);
            cancellationToken.ThrowIfCancellationRequested();
            ImportStatement? import = program.OfType<ImportStatement>().FirstOrDefault(candidate =>
                selected.Span == candidate.PathSpan || selected.Span == candidate.AliasSpan ||
                candidate.NamespaceSpans?.Contains(selected.Span) == true);
            if (import is not null)
                return sources.OpenImport(import);
            if (selected.Kind != TokenKind.Identifier)
                return null;

            foreach ((Statement statement, FunctionScope? scope) in WalkStatements(program, cancellationToken))
            {
                if (GetBinding(statement, selected.Lexeme) is { } binding && binding.Name == selected.Span)
                    return sources.Definition(binding);

                foreach (TypeAnnotation type in Annotations(statement))
                    if (type.Builtin is null && type.Span == selected.Span)
                        return type.Module is { } module
                            ? ResolveMemberCall(program, scope, module, type.Name, freestanding, sources, cancellationToken, typeOnly: true)
                            : ResolveCall(program, scope, type.Name, freestanding, sources, cancellationToken, typeOnly: true);

                foreach (Expression expression in WalkExpressions(StatementExpressions(statement), cancellationToken))
                {
                    if (expression.Span != selected.Span)
                        continue;
                    if (expression is CallExpression call)
                        return ResolveCall(program, scope, call.Name, freestanding, sources, cancellationToken);
                    if (expression is MemberCallExpression { Target: NameExpression alias } member)
                        return ResolveMemberCall(program, scope, alias.Name, member.Name, freestanding, sources, cancellationToken);
                }
            }
        }
        catch (Exception exception) when (IsUnavailableSource(exception))
        {
        }
        return null;
    }

    internal static SourceDefinition? FindHandlerDefinition(string source, string sourcePath, string handler,
        IReadOnlyDictionary<string, string> openSources, bool freestanding, bool processWindow,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var sources = new NavigationSources(source, sourcePath, openSources, cancellationToken);
            IReadOnlyList<Statement> program = ParseCompleteStatements(source, sources.EntryPath);
            cancellationToken.ThrowIfCancellationRequested();
            if (!processWindow)
                program = sources.Expand(program, freestanding);
            Binding? binding = FindScopeBinding(program, handler, cancellationToken).Binding;
            return binding is { Declaration: FunctionStatement function } &&
                (!processWindow || function.Parameters.Count == 0) ? sources.Definition(binding) : null;
        }
        catch (Exception exception) when (IsUnavailableSource(exception))
        {
            return null;
        }
    }

    private static SourceDefinition? ResolveCall(IReadOnlyList<Statement> program, FunctionScope? scope, string name,
        bool freestanding, NavigationSources sources, CancellationToken cancellationToken, bool typeOnly = false)
    {
        // Aliased imports do not introduce unqualified callables. Freestanding
        // standard libraries are intrinsic, including those in user packages.
        bool needsInlineImports = program.OfType<ImportStatement>().Any(import => import.Alias is null &&
            (!freestanding || !import.Path.StartsWith("std:", StringComparison.Ordinal)));
        Binding? binding = ResolveCallBinding(scope, name,
            () => needsInlineImports ? sources.Expand(program, freestanding) : program,
            statements => FindScopeBinding(statements, name, cancellationToken));
        return typeOnly && binding?.Declaration is not TypeStatement ? null : DefinitionIfCallable(binding, freestanding, sources);
    }

    private static Binding? ResolveCallBinding(FunctionScope? scope, string name,
        Func<IReadOnlyList<Statement>> globalScope,
        Func<IReadOnlyList<Statement>, (bool Found, Binding? Binding)> findBinding)
    {
        if (Interpreter.IsPrintAlias(name))
            return null;
        for (FunctionScope? owner = scope; owner is not null; owner = owner.Parent)
        {
            (bool found, Binding? local) = findBinding(owner.Function.Body.Statements);
            if (found)
                return local;
        }
        return findBinding(globalScope()).Binding;
    }

    private static SourceDefinition? ResolveMemberCall(IReadOnlyList<Statement> program, FunctionScope? scope,
        string alias, string name, bool freestanding, NavigationSources sources, CancellationToken cancellationToken,
        bool typeOnly = false)
    {
        if (IsShadowedAlias(scope, alias))
            return null;
        Binding? binding = ResolveMemberBinding(sources.Expand(program, freestanding), alias, freestanding,
            statements => FindScopeBinding(statements, name, cancellationToken).Binding,
            (statements, alias) => WalkStatements(statements, cancellationToken)
                .Any(item => item.Statement is AssignmentStatement assignment && assignment.Name == alias && !IsShadowedAlias(item.Scope, alias)));
        return typeOnly && binding?.Declaration is not TypeStatement ? null : DefinitionIfCallable(binding, freestanding, sources);
    }

    private static bool IsShadowedAlias(FunctionScope? scope, string alias)
    {
        for (FunctionScope? owner = scope; owner is not null; owner = owner.Parent)
            if (owner.Function.Parameters.Contains(alias, StringComparer.Ordinal))
                return true;
        return false;
    }

    private static Binding? ResolveMemberBinding(IReadOnlyList<Statement> expanded, string alias, bool freestanding,
        Func<IReadOnlyList<Statement>, Binding?> findBinding,
        Func<IReadOnlyList<Statement>, string, bool> assignsAlias)
    {
        if (freestanding && expanded.OfType<ImportStatement>().Any(import => FreestandingEmitter.TargetLibraryAlias(import) == alias))
            return null;

        // A hosted namespace is a variable. Rebinding it can change what a member call means.
        if (assignsAlias(expanded, alias))
            return null;

        ModuleStatement[] modules = expanded.OfType<ModuleStatement>().Where(module => module.Alias == alias)
            .DistinctBy(module => module.Key, PathComparer).Take(2).ToArray();
        if (modules.Length != 1)
            return null;

        ModuleStatement target = modules[0];
        Binding? selected = findBinding(target.Statements);
        return selected is { } binding && (!target.HasExplicitExports || binding.IsExported) ? binding : null;
    }

    private static SourceDefinition? DefinitionIfCallable(Binding? binding, bool freestanding, NavigationSources sources) =>
        IsUserCallable(binding, freestanding) ? sources.Definition(binding!) : null;

    private static bool IsUserCallable(Binding? binding, bool freestanding) =>
        binding is not null && (!freestanding || binding.Declaration is FunctionStatement);

    private static (bool Found, Binding? Binding) FindScopeBinding(IReadOnlyList<Statement> scope, string name,
        CancellationToken cancellationToken)
    {
        Binding[] matches = WalkStatements(scope, cancellationToken, includeFunctionBodies: false)
            .Select(item => GetBinding(item.Statement, name)).OfType<Binding>().Take(2).ToArray();
        if (matches.Length != 1)
            return (matches.Length > 0, null);

        Binding match = matches[0];
        // A declaration inside conditional control flow does not necessarily execute.
        return (true, scope.Any(statement => ReferenceEquals(statement, match.Declaration)) ? match : null);
    }

    private static Binding? GetBinding(Statement declaration, string name) => declaration switch
    {
        FunctionStatement function when function.Name == name => new Binding(function, function.NameSpan, name.Length, function.IsExported),
        TypeStatement type when type.Name == name => new Binding(type, type.NameSpan, name.Length, type.IsExported),
        _ => null,
    };

    private static Token? TokenAt(string source, string? sourcePath, int position)
    {
        Token? previousWord = null;
        foreach (Lexer.EditorToken token in Lexer.TokenizeForEditor(source, sourcePath))
        {
            if (token.Start > position)
                break;
            if (position < token.End)
            {
                if (token.IsComment || token.Unterminated)
                    return null;
                return token.Start == position && token.Kind is not (TokenKind.Identifier or TokenKind.String)
                    ? previousWord : token.Token;
            }
            previousWord = token.End == position && token.Kind == TokenKind.Identifier ? token.Token : null;
        }
        return previousWord;
    }

    private static IReadOnlyList<Statement> ParseCompleteStatements(string source, string? path)
    {
        try { return Parser.ParseNavigationPrefix(Lexer.Tokenize(source, path)); }
        catch (LanguageException exception)
        {
            int offset = OffsetOf(source, exception.Span);
            return Parser.ParseNavigationPrefix(Lexer.Tokenize(source[..offset], path));
        }
    }

    private static int OffsetOf(string source, SourceSpan span)
    {
        int offset = 0;
        for (int line = 1; line < span.Line && offset < source.Length; line++)
        {
            while (offset < source.Length && source[offset] is not ('\r' or '\n'))
                offset++;
            if (offset < source.Length && source[offset++] == '\r' && offset < source.Length && source[offset] == '\n')
                offset++;
        }
        return Math.Min(offset + Math.Max(0, span.Column - 1), source.Length);
    }

    internal static IEnumerable<Statement> WalkScope(IEnumerable<Statement> statements, CancellationToken cancellationToken) =>
        WalkStatements(statements, cancellationToken, includeFunctionBodies: false).Select(item => item.Statement);

    internal static IEnumerable<Statement> WalkAll(IEnumerable<Statement> statements, CancellationToken cancellationToken) =>
        WalkStatements(statements, cancellationToken).Select(item => item.Statement);

    internal static IEnumerable<TypeAnnotation> Annotations(Statement statement) => statement switch
    {
        AssignmentStatement { DeclaredType: { } type } => [type],
        FunctionStatement function => function.ParameterTypes.Append(function.ReturnType).OfType<TypeAnnotation>(),
        TypeStatement type => type.FieldTypes.OfType<TypeAnnotation>(),
        _ => [],
    };

    internal static bool HasAnnotations(IReadOnlyList<Statement> program, CancellationToken cancellationToken)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        return Search(program);

        bool Search(IReadOnlyList<Statement> body)
        {
            foreach (var (statement, _) in WalkStatements(body, cancellationToken))
            {
                if (statement is AssignmentStatement { DeclaredType: not null } or TypeStatement { FieldTypes.Count: > 0 }
                    or FunctionStatement { ParameterTypes.Count: > 0 } or FunctionStatement { ReturnType: not null })
                    return true;
                if (statement is ModuleStatement module && visited.Add(module.Key) && Search(module.Statements))
                    return true;
            }
            return false;
        }
    }

    internal static IEnumerable<Expression> WalkExpressions(Statement statement, CancellationToken cancellationToken) =>
        WalkExpressions(StatementExpressions(statement), cancellationToken);

    private static IEnumerable<(Statement Statement, FunctionScope? Scope)> WalkStatements(
        IEnumerable<Statement> statements, CancellationToken cancellationToken, bool includeFunctionBodies = true)
    {
        var pending = new Stack<(Statement Statement, FunctionScope? Scope)>();
        foreach (Statement statement in statements.Reverse())
            pending.Push((statement, null));
        while (pending.TryPop(out var item))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
            if (item.Statement is FunctionStatement function && includeFunctionBodies)
            {
                pending.Push((function.Body, new FunctionScope(function, item.Scope)));
                continue;
            }
            foreach (Statement child in StatementChildren(item.Statement).Reverse())
                pending.Push((child, item.Scope));
        }
    }

    private static IEnumerable<Statement> StatementChildren(Statement statement) => statement switch
    {
        BlockStatement block => block.Statements,
        IfStatement conditional => new Statement?[] { conditional.Then, conditional.Else }.OfType<Statement>(),
        WhileStatement loop => [loop.Body],
        ForStatement loop => new Statement?[] { loop.Initializer, loop.Body, loop.Increment }.OfType<Statement>(),
        SwitchStatement selection => selection.Arms.Select(arm => arm.Body),
        _ => [],
    };

    private static IEnumerable<Expression> StatementExpressions(Statement statement) => statement switch
    {
        AssignmentStatement assignment => [assignment.Value],
        IndexAssignmentStatement assignment => [assignment.Target, assignment.Index, assignment.Value],
        MemberAssignmentStatement assignment => [assignment.Target, assignment.Value],
        ExpressionStatement expression => [expression.Expression],
        ReturnStatement { Value: { } value } => [value],
        IfStatement conditional => [conditional.Condition],
        WhileStatement loop => [loop.Condition],
        ForStatement { Condition: { } condition } => [condition],
        SwitchStatement selection => selection.Arms.Select(arm => arm.Label).OfType<Expression>().Prepend(selection.Value),
        _ => [],
    };

    private static IEnumerable<Expression> WalkExpressions(IEnumerable<Expression> expressions, CancellationToken cancellationToken)
    {
        var pending = new Stack<Expression>(expressions.Reverse());
        while (pending.TryPop(out Expression? current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return current;
            IEnumerable<Expression> children = current switch
            {
                UnaryExpression unary => [unary.Operand],
                BinaryExpression binary => [binary.Left, binary.Right],
                CallExpression call => call.Arguments,
                ArrayExpression array => array.Elements,
                IndexExpression index => [index.Target, index.Index],
                MemberExpression member => [member.Target],
                MemberCallExpression call => call.Arguments.Prepend(call.Target),
                _ => [],
            };
            foreach (Expression child in children.Reverse())
                pending.Push(child);
        }
    }

    private static bool IsUnavailableSource(Exception exception) =>
        exception is LanguageException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private sealed record Binding(Statement Declaration, SourceSpan Name, int Length, bool IsExported);
    private sealed record FunctionScope(FunctionStatement Function, FunctionScope? Parent);

    private sealed class NavigationSources
    {
        private readonly Dictionary<string, string> sources;
        private readonly string entry;
        private readonly CancellationToken cancellationToken;

        internal NavigationSources(string entry, string? entryPath, IReadOnlyDictionary<string, string> openSources,
            CancellationToken cancellationToken)
        {
            EntryPath = entryPath is null ? null : Path.GetFullPath(entryPath);
            this.entry = entry;
            this.cancellationToken = cancellationToken;
            sources = new Dictionary<string, string>(PathComparer);
            foreach ((string path, string source) in openSources)
                sources[path] = source;
            if (EntryPath is not null)
                sources[EntryPath] = entry;
        }

        internal string? EntryPath { get; }

        internal SourceDefinition? OpenImport(ImportStatement import)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? path = ModuleLoader.ResolveImportFile(import, EntryPath);
            return path is not null && (sources.ContainsKey(path) || File.Exists(path))
                ? new SourceDefinition(new SourceSpan(1, 1) { FilePath = path }, 0) : null;
        }

        internal IReadOnlyList<Statement> Expand(IReadOnlyList<Statement> program, bool freestanding) => freestanding
            ? FreestandingModules.Expand(program, EntryPath, readSourceModule: ReadModule, cancellationToken: cancellationToken)
            : ModuleLoader.Expand(program, EntryPath, readSourceModule: ReadModule, cancellationToken: cancellationToken);

        internal SourceDefinition? Definition(Binding binding)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? path = binding.Name.FilePath;
            if (path is null)
                return new SourceDefinition(binding.Name, binding.Length, entry);
            return sources.TryGetValue(path, out string? text) ? new SourceDefinition(binding.Name, binding.Length, text) : null;
        }

        private IReadOnlyList<Statement> ReadModule(string path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!sources.TryGetValue(path, out string? text))
            {
                text = File.ReadAllText(path);
                sources.Add(path, text);
            }
            // An incomplete module cannot establish whether it uses explicit exports.
            return Parser.Parse(Lexer.Tokenize(text, path));
        }
    }
}
