using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record SourceReference(SourceSpan Span, int Length, string SourceText, bool IsDeclaration);
internal sealed record SourceReferenceSearchResult(SourceDefinition Definition, IReadOnlyList<SourceReference> References, int SkippedFiles);

internal static partial class SourceNavigation
{
    internal static SourceReferenceSearchResult? FindReferences(string source, string? sourcePath, int position,
        IReadOnlyDictionary<string, string> openSources, IReadOnlyList<string> workspaceFiles, bool freestanding,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (position < 0 || position > source.Length || source.Length > ReferenceScan.MaximumFileBytes / sizeof(char))
            return null;

        try
        {
            string? path = sourcePath is null ? null : Path.GetFullPath(sourcePath);
            if (TokenAt(source, path, position) is not { Kind: TokenKind.Identifier } selected)
                return null;

            return new ReferenceScan(selected, path, openSources, workspaceFiles, freestanding, cancellationToken)
                .Search(source);
        }
        catch (Exception exception) when (IsUnavailableSource(exception))
        {
            return null;
        }
    }

    private sealed class ReferenceScan
    {
        internal const int MaximumFileBytes = 2 * 1024 * 1024;
        private const int MaximumFiles = 1000;
        private const int MaximumSourceBytes = 24 * 1024 * 1024;
        private const int MaximumVisits = 300_000;
        private const int MaximumUsages = 4000;

        private readonly Token selected;
        private readonly string? entryPath;
        private readonly bool freestanding;
        private readonly CancellationToken cancellationToken;
        private readonly Dictionary<string, string> openSources = new(PathComparer);
        private readonly List<string> files = [];
        private readonly HashSet<string> candidatePaths = new(PathComparer);
        private readonly Dictionary<string, ReferenceSource?> parsed = new(PathComparer);
        private readonly Dictionary<SourceSpan, ReferenceMatch> calls = new(ReferenceSpanComparer.Instance);
        private readonly Dictionary<IReadOnlyList<Statement>, (bool Found, Binding? Binding)> bindings =
            new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<IReadOnlyList<Statement>, HashSet<string>> assignedNames =
            new(ReferenceEqualityComparer.Instance);
        private readonly ReferenceMatch selectedDeclaration = new();
        private int remainingBytes = MaximumSourceBytes;
        private int remainingVisits = MaximumVisits;
        private int skipped;
        private ReferenceSource? entry;

        internal ReferenceScan(Token selected, string? entryPath, IReadOnlyDictionary<string, string> openSources,
            IReadOnlyList<string> workspaceFiles, bool freestanding, CancellationToken cancellationToken)
        {
            this.selected = selected;
            this.entryPath = entryPath;
            this.freestanding = freestanding;
            this.cancellationToken = cancellationToken;
            if (entryPath is not null)
                candidatePaths.Add(entryPath);

            foreach ((string path, string text) in openSources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Path.IsPathFullyQualified(path))
                    this.openSources[Path.GetFullPath(path)] = text;
            }

            foreach (string input in workspaceFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Path.IsPathFullyQualified(input) || !Path.GetExtension(input).Equals(".arcticc", StringComparison.OrdinalIgnoreCase))
                    continue;

                string path = Path.GetFullPath(input);
                if (candidatePaths.Contains(path))
                    continue;
                if (files.Count >= MaximumFiles)
                {
                    skipped++;
                    continue;
                }
                candidatePaths.Add(path);
                files.Add(path);
            }
        }

        internal SourceReferenceSearchResult? Search(string text)
        {
            entry = Parse(text, entryPath);
            if (entryPath is not null)
                parsed.Add(entryPath, entry);
            if (!HasCallableAtSelection(entry.Program))
                return null;

            ScanFile(entry, entryPath);
            foreach (string file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (remainingVisits <= 0)
                {
                    skipped++;
                    continue;
                }

                try { ScanFile(Read(file), file); }
                catch (Exception exception) when (IsUnavailableSource(exception)) { skipped++; }
            }

            Binding? selectedBinding = selectedDeclaration.Resolved;
            if (selectedBinding is null && calls.TryGetValue(selected.Span, out ReferenceMatch? call))
                selectedBinding = call.Resolved;
            if (selectedBinding is null || !TryGetText(selectedBinding.Name.FilePath, out string? declarationText))
                return null;

            var definition = new SourceDefinition(selectedBinding.Name, selectedBinding.Length, declarationText);
            var results = new List<SourceReference>
            {
                new(selectedBinding.Name, selectedBinding.Length, declarationText, IsDeclaration: true),
            };
            foreach ((SourceSpan location, ReferenceMatch match) in calls.OrderBy(pair => pair.Key.FilePath, PathComparer)
                .ThenBy(pair => pair.Key.Line).ThenBy(pair => pair.Key.Column))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (match.Resolved is { } binding && ReferenceSpanComparer.Instance.Equals(binding.Name, selectedBinding.Name) &&
                    TryGetText(location.FilePath, out string? usageText))
                    results.Add(new(location, selected.Lexeme.Length, usageText, IsDeclaration: false));
            }

            return new(definition, results.AsReadOnly(), skipped);
        }

        private bool HasCallableAtSelection(IReadOnlyList<Statement> program)
        {
            foreach ((Statement statement, _) in WalkStatements(program, cancellationToken))
            {
                if (GetBinding(statement, selected.Lexeme) is { } binding && binding.Name == selected.Span &&
                    IsUserCallable(binding, freestanding))
                    return true;
                if (Annotations(statement).Any(type => type.Builtin is null && type.Span == selected.Span))
                    return true;

                foreach (Expression expression in WalkExpressions(StatementExpressions(statement), cancellationToken))
                    if (expression.Span == selected.Span && expression is
                        (CallExpression or MemberCallExpression { Target: NameExpression }))
                        return true;
            }
            return false;
        }

        private void ScanFile(ReferenceSource file, string? path)
        {
            IReadOnlyList<Statement> program = file.Program;
            bool incomplete = !file.Complete;
            try
            {
                program = freestanding ? FreestandingModules.Expand(program, path, readSourceModule: ReadModule,
                    cancellationToken: cancellationToken) : ModuleLoader.Expand(program, path, readSourceModule: ReadModule,
                    cancellationToken: cancellationToken);
            }
            catch (Exception exception) when (IsUnavailableSource(exception))
            {
                // In an incomplete import graph, only lexical declarations not relying on
                // another module can still be resolved. In particular do not assume exports.
                incomplete = true;
            }

            try { ScanContexts(program, path, incomplete); }
            catch (ReferenceVisitLimitException) { incomplete = true; }
            if (incomplete)
                skipped++;
        }

        private void ScanContexts(IReadOnlyList<Statement> program, string? path, bool incomplete)
        {
            var pending = new Stack<IReadOnlyList<Statement>>();
            var visited = new HashSet<IReadOnlyList<Statement>>(ReferenceEqualityComparer.Instance);
            pending.Push(program);
            while (pending.TryPop(out IReadOnlyList<Statement>? context))
            {
                if (!visited.Add(context))
                    continue;

                bool unknownInlineImports = incomplete && context.OfType<ImportStatement>().Any(import => import.Alias is null);
                foreach ((Statement statement, FunctionScope? scope) in WalkStatements(context, cancellationToken))
                {
                    Visit();
                    if (statement is ModuleStatement module)
                        pending.Push(module.Statements);

                    if (GetBinding(statement, selected.Lexeme) is { } declaration &&
                        ReferenceSpanComparer.Instance.Equals(declaration.Name, selected.Span))
                    {
                        Binding? binding = Lookup(scope?.Function.Body.Statements ?? context).Binding;
                        bool unknown = scope is null && unknownInlineImports;
                        bool isSelected = binding is not null && ReferenceSpanComparer.Instance.Equals(binding.Name, declaration.Name);
                        selectedDeclaration.Record(!unknown && isSelected ? binding : null,
                            uncertain: unknown || binding is null);
                    }

                    foreach (TypeAnnotation type in Annotations(statement))
                    {
                        Visit();
                        if (type.Builtin is not null || type.Name != selected.Lexeme ||
                            type.Span.FilePath is { } location && !candidatePaths.Contains(location))
                            continue;
                        Binding? binding = type.Module is not { } alias
                            ? ResolveCallBinding(scope, type.Name, () => unknownInlineImports ? [] : context, Lookup)
                            : incomplete || IsShadowedAlias(scope, alias) ? null
                            : ResolveMemberBinding(context, alias, freestanding, body => Lookup(body).Binding, AssignsAlias);
                        RecordReference(type.Span, binding?.Declaration is TypeStatement ? binding : null);
                    }

                    foreach (Expression expression in WalkExpressions(StatementExpressions(statement), cancellationToken))
                    {
                        Visit();
                        SourceSpan span = expression.Span;
                        if (span.FilePath is { } location && !candidatePaths.Contains(location))
                            continue;

                        Binding? binding;
                        switch (expression)
                        {
                            case CallExpression call when call.Name == selected.Lexeme:
                                binding = ResolveCallBinding(scope, call.Name,
                                    () => unknownInlineImports ? [] : context, Lookup);
                                break;
                            case MemberCallExpression { Target: NameExpression alias } call when call.Name == selected.Lexeme:
                                binding = incomplete || IsShadowedAlias(scope, alias.Name) ? null :
                                    ResolveMemberBinding(context, alias.Name, freestanding, scope => Lookup(scope).Binding, AssignsAlias);
                                break;
                            default:
                                continue;
                        }

                        RecordReference(span, binding);
                    }

                    void RecordReference(SourceSpan span, Binding? binding)
                    {
                        if (!IsUserCallable(binding, freestanding))
                            binding = null;
                        if (!calls.TryGetValue(span, out ReferenceMatch? match))
                        {
                            if (calls.Count == MaximumUsages)
                            {
                                remainingVisits = 0;
                                throw new ReferenceVisitLimitException();
                            }
                            calls.Add(span, match = new ReferenceMatch());
                        }

                        // A file can be analysed alone and also in its importers' scopes.
                        // A missing binding in isolation need not invalidate an inline use.
                        match.Record(binding, uncertain: binding is null && !PathComparer.Equals(path, span.FilePath));
                    }
                }
            }
        }

        private (bool Found, Binding? Binding) Lookup(IReadOnlyList<Statement> scope)
        {
            if (!bindings.TryGetValue(scope, out var result))
            {
                Visit();
                result = FindScopeBinding(scope, selected.Lexeme, cancellationToken);
                bindings.Add(scope, result);
            }
            return result;
        }

        private bool AssignsAlias(IReadOnlyList<Statement> scope, string name)
        {
            if (!assignedNames.TryGetValue(scope, out HashSet<string>? names))
            {
                names = new HashSet<string>(StringComparer.Ordinal);
                foreach ((Statement statement, FunctionScope? owner) in WalkStatements(scope, cancellationToken))
                {
                    Visit();
                    if (statement is AssignmentStatement assignment && !IsShadowedAlias(owner, assignment.Name))
                        names.Add(assignment.Name);
                }
                assignedNames.Add(scope, names);
            }
            return names.Contains(name);
        }

        private void Visit()
        {
            if (remainingVisits-- <= 0)
                throw new ReferenceVisitLimitException();
        }

        private IReadOnlyList<Statement> ReadModule(string path)
        {
            ReferenceSource module = Read(path);
            if (!module.Complete)
                throw new IOException($"Incomplete module '{path}'.");
            return module.Program;
        }

        private ReferenceSource Read(string path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (parsed.TryGetValue(path, out ReferenceSource? cached))
                return cached ?? throw new IOException($"Unavailable source '{path}'.");

            // Cache failures too so multiple importers do not repeatedly read the same file.
            if (parsed.Count >= MaximumFiles)
                throw new IOException("Source file limit reached.");
            parsed.Add(path, null);
            string text;
            if (openSources.TryGetValue(path, out string? open))
            {
                text = open;
            }
            else
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > Math.Min(MaximumFileBytes, remainingBytes))
                    throw new IOException($"Source file '{path}' is too large to search.");
                using var reader = new StreamReader(stream);
                text = reader.ReadToEnd();
            }
            ReferenceSource result = Parse(text, path);
            parsed[path] = result;
            return result;
        }

        private ReferenceSource Parse(string text, string? path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (text.Length > Math.Min(MaximumFileBytes, remainingBytes) / sizeof(char))
                throw new IOException("Source search size limit reached.");
            remainingBytes -= text.Length * sizeof(char);
            try { return new(text, Parser.Parse(Lexer.Tokenize(text, path)), Complete: true); }
            catch (LanguageException)
            {
                // A completed prefix can provide known local locations without pretending
                // that the incomplete file's export contract is established.
                return new(text, ParseCompleteStatements(text, path), Complete: false);
            }
        }

        private bool TryGetText(string? path, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text)
        {
            text = path is null ? entry?.Text : parsed.GetValueOrDefault(path)?.Text;
            return text is not null;
        }
    }

    private sealed record ReferenceSource(string Text, IReadOnlyList<Statement> Program, bool Complete);
    private sealed class ReferenceVisitLimitException : Exception;

    private sealed class ReferenceMatch
    {
        private Binding? target;
        private bool ambiguous;

        internal Binding? Resolved => ambiguous ? null : target;

        internal void Record(Binding? binding, bool uncertain)
        {
            ambiguous |= uncertain || binding is not null && target is not null &&
                !ReferenceSpanComparer.Instance.Equals(binding.Name, target.Name);
            target ??= binding;
        }
    }

    private sealed class ReferenceSpanComparer : IEqualityComparer<SourceSpan>
    {
        internal static ReferenceSpanComparer Instance { get; } = new();

        public bool Equals(SourceSpan left, SourceSpan right) =>
            left.Line == right.Line && left.Column == right.Column && PathComparer.Equals(left.FilePath, right.FilePath);

        public int GetHashCode(SourceSpan span) => HashCode.Combine(span.Line, span.Column,
            span.FilePath is null ? 0 : PathComparer.GetHashCode(span.FilePath));
    }
}
