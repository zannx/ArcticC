using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record ModuleChange(string Path, string Before, string After);
internal sealed record ModulePlan(string Name, string Target, IReadOnlyList<ModuleChange> Changes);

internal static partial class SourceNavigation
{
    // One in-memory project revision. Neither planning nor validation writes files
    // or evaluates user code. The editor checks the revision again after preview.
    internal sealed class RefactorProject
    {
        private readonly Dictionary<string, Unit> files = new(PathComparer);
        private readonly CancellationToken cancellation;
        private sealed class Unit(string path, string text, IReadOnlyList<Token> tokens, IReadOnlyList<Statement> body)
        {
            internal string Path { get; } = path;
            internal string Text { get; } = text;
            internal IReadOnlyList<Token> Tokens { get; } = tokens;
            internal IReadOnlyList<Statement> Body { get; } = body;
            internal IEnumerable<ImportStatement> Imports => Body.OfType<ImportStatement>();
            internal bool Slovenian => Tokens[0].Kind == TokenKind.LanguageDirective;
            internal string Newline => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            // A module may contain thousands of calls. Index its lines on the
            // first edit instead of rescanning the file for every call site.
            private int[]? starts;
            internal int Offset(SourceSpan span)
            {
                if (starts is null)
                {
                    var lines = new List<int> { 0 };
                    for (int i = 0; i < Text.Length; ++i)
                    {
                        if (Text[i] is not ('\r' or '\n'))
                            continue;
                        if (Text[i] == '\r' && i + 1 < Text.Length && Text[i + 1] == '\n')
                            ++i;
                        lines.Add(i + 1);
                    }
                    starts = lines.ToArray();
                }
                if (span.Line < 1 || span.Line > starts.Length || span.Column < 1)
                    throw new ArgumentException("Položaja simbola ni mogoče preveriti.");
                return starts[span.Line - 1] + span.Column - 1;
            }
            internal IEnumerable<ImportStatement> ImportsFrom(string path) => Imports.Where(import =>
                !import.Path.StartsWith("dep:", StringComparison.Ordinal) &&
                !import.Path.StartsWith("std:", StringComparison.Ordinal) &&
                PathComparer.Equals(System.IO.Path.GetFullPath(import.Path, System.IO.Path.GetDirectoryName(Path)!), path));
        }

        internal RefactorProject(IReadOnlyDictionary<string, string> sources, CancellationToken cancellation = default)
        {
            this.cancellation = cancellation;
            foreach ((string path, string text) in sources)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!Path.IsPathFullyQualified(path) || text.Contains('\0'))
                    throw new ArgumentException("Preveri pot in kodiranje izvorne datoteke.");
                IReadOnlyList<Token> tokens = Lexer.Tokenize(text, path);
                files.Add(path, new(path, text, tokens, Parser.Parse(tokens)));
            }
        }

        private Unit GetUnit(string path) => files.TryGetValue(path, out Unit? unit) ? unit :
            throw new ArgumentException($"Datoteka ni del projekta: {path}");

        private IEnumerable<Statement> Statements(Unit unit) =>
            WalkStatements(unit.Body, cancellation).Select(item => item.Statement);

        private IEnumerable<Expression> Expressions(Unit unit) =>
            Statements(unit).SelectMany(s => WalkExpressions(s, cancellation));

        private static Token Selection(Unit unit, int caret) =>
            TokenAt(unit.Text, unit.Path, caret) is { Kind: TokenKind.Identifier } selected ? selected :
            throw new ArgumentException("Postavi kazalec na ime simbola.");

        // Resolve imports from the captured project only. This includes unsaved
        // changes, and fails closed if a file is missing or a cycle is introduced.
        private void Validate(IEnumerable<ModuleChange> edits)
        {
            var changed = edits.ToDictionary(edit => edit.Path, edit =>
                Parser.Parse(Lexer.Tokenize(edit.After, edit.Path)), PathComparer);
            IReadOnlyList<Statement> Read(string path) => changed.TryGetValue(path, out var updated) ? updated :
                files.TryGetValue(path, out Unit? module) ? module.Body :
                throw new LanguageException(new SourceSpan(1, 1) { FilePath = path }, "Modul ni del odprtega projekta.");

            foreach ((string path, var body) in changed)
            {
                var expanded = ModuleLoader.Expand(body, path, readSourceModule: Read, cancellationToken: cancellation,
                    manifestExists: _ => false);
                SemanticCheck.ValidateTypes(expanded, freestanding: false, cancellation);
                SemanticCheck.Validate(expanded, freestanding: false, cancellation);
            }
        }

        private static bool BindsName(Statement statement, string name) => statement switch
        {
            AssignmentStatement assignment => assignment.Name == name || assignment.Name.StartsWith(name + "$", StringComparison.Ordinal),
            FunctionStatement func => func.Parameters.Contains(name),
            _ => false
        };

        private void CheckAlias(Unit file, string alias)
        {
            if (Statements(file).Any(statement => BindsName(statement, alias)) ||
                file.Imports.Count(import => import.Alias == alias) > 1)
                throw new ArgumentException($"Ime '{alias}' je že uporabljeno ali zasenčeno v {Path.GetFileName(file.Path)}.");
        }

        private static string RelativePath(Unit file, string destination)
        {
            string relative = Path.GetRelativePath(Path.GetDirectoryName(file.Path)!, destination);
            if (Path.IsPathRooted(relative) || relative.Any(char.IsControl) || relative.Contains('"'))
                throw new ArgumentException("Uporabi modul z veljavno relativno potjo.");
            relative = relative.Replace(Path.DirectorySeparatorChar, '/');
            if (!relative.StartsWith("../", StringComparison.Ordinal))
                relative = "./" + relative;
            return relative;
        }

        private string ImportAlias(Unit file, string destination, List<ProjectTextEdit> edits, string? requested = null)
        {
            if (file.Imports.Any(import => import.Alias is null))
                throw new ArgumentException("Najprej poimenuj vse neposredne uvoze v datoteki z 'as'.");
            if (file.ImportsFrom(destination).FirstOrDefault(i => requested is null || i.Alias == requested) is { Alias: { } used } same)
            {
                CheckAlias(file, used);
                if (file.Body.TakeWhile(s => s != same).Any(s => s is not ImportStatement))
                    throw new ArgumentException("Obstoječi uvoz prestavi na začetek datoteke.");
                return used;
            }

            string alias;
            if (requested is null)
            {
                var names = file.Tokens.Where(token => token.Kind == TokenKind.Identifier)
                    .Select(token => token.Lexeme).ToHashSet(StringComparer.Ordinal);
                string stem = Path.GetFileNameWithoutExtension(destination).Replace('-', '_');
                if (!IsValidRenameIdentifier(stem, file.Slovenian) || stem.Length > 240)
                    stem = "mod";
                alias = stem;
                for (int suffix = 2; names.Contains(alias); suffix++)
                    alias = stem + suffix;
            }
            else
            {
                CheckAlias(file, requested);
                if (file.Imports.Any(i => i.Alias == requested))
                    throw new ArgumentException("Modul s tem imenom je že uvožen.");
                alias = requested;
            }

            string relative = RelativePath(file, destination);
            // Keep the language directive before code, including its comments and trailing spaces.
            int offset = file.Offset(file.Tokens[file.Slovenian ? 1 : 0].Span);
            edits.Insert(0, new(offset, "", $"import \"{relative}\" as {alias};{file.Newline}"));
            return alias;
        }

        private static ModuleChange Apply(Unit unit, IEnumerable<ProjectTextEdit> edits) =>
            new(unit.Path, unit.Text, ProjectTextSearch.Apply(unit.Text, edits, 2 * 1024 * 1024));

        internal IReadOnlyList<ModulePlan> AutoImports(string path, int caret)
        {
            Unit file = GetUnit(path);
            Token selected = Selection(file, caret);
            string name = selected.Lexeme;
            Expression[] calls = Expressions(file).ToArray();
            string? requested = null;
            if (calls.OfType<MemberCallExpression>().FirstOrDefault(call => call.Span == selected.Span &&
                call.Target is NameExpression) is { Target: NameExpression qualifier })
            {
                requested = qualifier.Name;
                if (!IsValidRenameIdentifier(requested, file.Slovenian) || file.Imports.Any(i => i.Alias == requested))
                    throw new ArgumentException("Izberi klic še neuvoženega modula.");
                CheckAlias(file, requested);
            }
            else if (!calls.OfType<CallExpression>().Any(call => call.Span == selected.Span) ||
                Interpreter.IsBuiltin(name) || Statements(file).Any(s => GetBinding(s, name) is not null))
                throw new ArgumentException("Izberi ime še nerazrešenega klica funkcije ali konstruktorja.");

            var results = new List<ModulePlan>();
            foreach (Unit candidate in files.Values)
            {
                cancellation.ThrowIfCancellationRequested();
                if (candidate == file || FindScopeBinding(candidate.Body, name, cancellation).Binding is not { } binding ||
                    (!binding.IsExported && ModuleLoader.UsesExplicitExports(candidate.Body)) ||
                    !Declarative(candidate, new HashSet<string>(PathComparer)))
                    continue;

                var edits = new List<ProjectTextEdit>();
                string alias = ImportAlias(file, candidate.Path, edits, requested);
                if (requested is null)
                {
                    foreach (var call in calls.OfType<CallExpression>().Where(call => call.Name == name))
                        edits.Add(new(file.Offset(call.Span), name, $"{alias}.{name}"));
                }

                ModuleChange change = Apply(file, edits);
                try { Validate([change]); }
                catch (LanguageException) { continue; } // Do not suggest cyclic or incompatible imports.
                results.Add(new($"{alias}.{name}", candidate.Path, [change]));
            }
            return results;
        }

        internal ModulePlan MoveFunction(string path, int caret, string destination)
        {
            cancellation.ThrowIfCancellationRequested();
            Unit source = GetUnit(path);
            Unit target = GetUnit(destination);
            Token name = Selection(source, caret);
            FunctionStatement function = source.Body.OfType<FunctionStatement>().FirstOrDefault(f => f.NameSpan == name.Span) ??
                throw new ArgumentException("Izberi ime funkcije v njeni vrhnji deklaraciji.");
            if (source == target || !Declarative(target, new HashSet<string>(PathComparer)))
                throw new ArgumentException("Izberi drug modul brez izvedljive kode na vrhnji ravni.");
            if (source.Slovenian != target.Slovenian && !string.IsNullOrWhiteSpace(target.Text))
                throw new ArgumentException("Oba modula morata uporabljati isti jezik ključnih besed.");
            if (Interpreter.IsBuiltin(function.Name) ||
                Statements(source).Count(s => GetBinding(s, function.Name) is not null) != 1 ||
                Statements(target).Any(s => GetBinding(s, function.Name) is not null))
                throw new ArgumentException("Ime funkcije je vgrajeno ali se prekriva z drugo deklaracijo.");
            if (source.Imports.Any(i => i.Alias is null))
                throw new ArgumentException("Najprej poimenuj vse neposredne uvoze v izvorni datoteki z 'as'.");
            if (function.IsExported && !ModuleLoader.UsesExplicitExports(source.Body.Where(s => s != function).ToList()) &&
                source.Body.Any(s => s != function && s is FunctionStatement or TypeStatement))
                throw new ArgumentException("Premik zadnjega izvoza bi razkril zasebne simbole modula.");

            // Validate the function independently. An assignment can also mutate
            // an outer variable, even if it would parse as a local in isolation.
            var globals = WalkScope(source.Body, cancellation).OfType<AssignmentStatement>()
                .Select(s => s.Name).Concat(source.Imports.Concat(target.Imports).Select(i => i.Alias!))
                .ToHashSet(StringComparer.Ordinal);
            Statement[] body = WalkStatements([function], cancellation).Select(item => item.Statement).ToArray();
            if (body.OfType<AssignmentStatement>().Any(s => globals.Contains(s.Name)) ||
                body.SelectMany(Annotations).Any(annotation => annotation.Builtin is null) ||
                body.SelectMany(s => WalkExpressions(s, cancellation)).Any(e =>
                    e is LiteralExpression { EnumName: not null } ||
                    e is CallExpression call && call.Name != function.Name &&
                    (!Interpreter.IsBuiltin(call.Name) && call.Name != "$count" ||
                     source.Body.Concat(target.Body).Any(s => GetBinding(s, call.Name) is not null))))
                throw new ArgumentException("Funkcija uporablja podatke ali klice, ki so odvisni od njenega modula.");
            // A qualified helper may travel with its caller, but importing the
            // helper must not run initialization earlier or change an alias.
            var dependencies = CopyDependencies(source, target, body);
            var (start, end) = FunctionRange(source, function);
            string declaration = source.Text[start..end];
            string directive = source.Slovenian ? "#jezik sl\n" : "";
            try { Validate([new(path, source.Text, directive + dependencies.Original + declaration)]); }
            catch (LanguageException error)
            {
                throw new ArgumentException("Funkcija mora biti samostojna. " + error.Message);
            }

            var changes = new List<ModuleChange>();
            bool explicitTarget = ModuleLoader.UsesExplicitExports(target.Body) ||
                !target.Body.Any(s => s is FunctionStatement or TypeStatement);
            if (explicitTarget && !function.IsExported)
                declaration = "export " + declaration;
            else if (!explicitTarget && function.IsExported)
                declaration = declaration["export".Length..].TrimStart();

            int insert = target.Offset(target.Tokens[target.Slovenian ? 1 : 0].Span);
            string prefix = source.Slovenian && !target.Slovenian ? "#jezik sl" + target.Newline : "";
            string updatedTarget = prefix + target.Text.Insert(insert, dependencies.Updated);
            string gap = updatedTarget.Length == prefix.Length ? "" :
                updatedTarget.EndsWith('\n') ? target.Newline : target.Newline + target.Newline;
            changes.Add(new(destination, target.Text, updatedTarget + gap + declaration + target.Newline));

            foreach (Unit file in files.Values)
            {
                cancellation.ThrowIfCancellationRequested();
                ImportStatement[] incoming = file.ImportsFrom(path).ToArray();
                if (incoming.Any(i => i.Alias is null) || (incoming.Length > 0 && file == target))
                    throw new ArgumentException("Cilj ne sme uvažati izvornega modula. Drugi moduli ga morajo uvažati z imenom.");
                if (file != source && incoming.Length == 0)
                    continue;

                Expression[] expressions = Expressions(file).ToArray();
                if (expressions.OfType<LiteralExpression>().Any(l => l.Value is string text && text == function.Name))
                    throw new ArgumentException("Ime je uporabljeno kot besedilo in je lahko dinamični klic.");
                var edits = new List<ProjectTextEdit>();
                if (file == source)
                {
                    int removeTo = source.Text.AsSpan(end).StartsWith(source.Newline) ? end + source.Newline.Length : end;
                    edits.Add(new(start, source.Text[start..removeTo], ""));
                    var callers = expressions.OfType<CallExpression>().Where(c => c.Name == function.Name)
                        .Select(c => source.Offset(c.Span)).Where(at => at < start || at >= end).ToArray();
                    if (callers.Length > 0)
                    {
                        string alias = ImportAlias(file, destination, edits);
                        foreach (int at in callers)
                            edits.Add(new(at, function.Name, alias + "." + function.Name));
                    }
                }
                else
                {
                    var redirected = new List<NameExpression>();
                    foreach (ImportStatement import in incoming)
                    {
                        string alias = import.Alias!;
                        CheckAlias(file, alias);
                        var uses = expressions.OfType<MemberCallExpression>()
                            .Where(c => c.Target is NameExpression qualified && qualified.Name == alias).ToArray();
                        if (expressions.OfType<NameExpression>().Count(n => n.Name == alias) != uses.Length)
                            throw new ArgumentException($"Modul '{alias}' se uporablja kot vrednost. Klicev ni mogoče določiti.");
                        if (!uses.Any(c => c.Name == function.Name))
                            continue;
                        if (source.Body.Count == 1 && RedirectPath(file, import, destination) is { } pathEdit)
                        {
                            // The old module only declared this function. Preserve
                            // the original alias, comments and caller formatting.
                            edits.Add(pathEdit);
                        }
                        else
                            redirected.AddRange(uses.Where(c => c.Name == function.Name).Select(c => (NameExpression)c.Target));
                    }
                    if (redirected.Count > 0)
                    {
                        string alias = ImportAlias(file, destination, edits);
                        foreach (NameExpression old in redirected)
                            edits.Add(new(file.Offset(old.Span), old.Name, alias));
                    }
                }
                if (edits.Count > 0)
                    changes.Add(Apply(file, edits));
            }

            // An unaliased import shares its caller's scope and can expose a
            // module alias to callers not visible in the declaring source.
            var changedPaths = changes.Select(c => c.Path).ToHashSet(PathComparer);
            if (files.Values.Any(file => file.Imports.Any(i => i.Alias is null &&
                !i.Path.StartsWith("std:", StringComparison.Ordinal) && !i.Path.StartsWith("dep:", StringComparison.Ordinal) &&
                changedPaths.Contains(Path.GetFullPath(i.Path, Path.GetDirectoryName(file.Path)!)))))
                throw new ArgumentException("Spremenjeni moduli so uvoženi brez imena. Najprej dodaj 'as'.");
            Validate(changes.Select(c => c with { After = c.Before }));
            Validate(changes);
            return new(function.Name, destination, changes);
        }

        private static ProjectTextEdit? RedirectPath(Unit file, ImportStatement import, string destination)
        {
            int offset = file.Offset(import.PathSpan);
            Token[] parts = file.Tokens.SkipWhile(t => t.Span != import.PathSpan)
                .TakeWhile(t => t.Kind is TokenKind.Identifier or TokenKind.Dot or TokenKind.String).ToArray();
            if (parts.Length == 0)
                return null;
            int end = file.Offset(parts[^1].Span) + parts[^1].Lexeme.Length;
            string original = file.Text[offset..end];
            if (original.Length != parts.Sum(t => t.Lexeme.Length))
                return null; // Preserve inline comments by redirecting the calls instead.
            string alias = import.AliasSpan == parts[^1].Span ? $" as {import.Alias}" : "";
            return new(offset, original, $"\"{RelativePath(file, destination)}\"{alias}");
        }

        private (string Original, string Updated) CopyDependencies(Unit source, Unit target, Statement[] body)
        {
            var usedNames = body.SelectMany(statement => WalkExpressions(statement, cancellation))
                .OfType<NameExpression>().Select(read => read.Name).ToHashSet(StringComparer.Ordinal);
            var original = new System.Text.StringBuilder();
            var updated = new System.Text.StringBuilder();
            foreach (ImportStatement import in source.Imports.Where(i => usedNames.Contains(i.Alias!)))
            {
                string alias = import.Alias!;
                CheckAlias(source, alias);
                CheckAlias(target, alias);
                ImportStatement? existing = target.Imports.FirstOrDefault(i => i.Alias == alias);
                string before;
                string after;
                bool matches;
                if (import.Path.StartsWith("std:", StringComparison.Ordinal))
                {
                    before = after = import.Path;
                    matches = existing?.Path == import.Path;
                }
                else
                {
                    string path = Path.GetFullPath(import.Path, Path.GetDirectoryName(source.Path)!);
                    if (PathComparer.Equals(path, target.Path) || !files.TryGetValue(path, out Unit? helper) ||
                        !Declarative(helper, new HashSet<string>(PathComparer)))
                        throw new ArgumentException($"Uvoz '{alias}' ni primeren za premik v ta modul.");
                    before = RelativePath(source, path);
                    after = RelativePath(target, path);
                    matches = target.ImportsFrom(path).Any(i => i.Alias == alias);
                }
                original.Append($"import \"{before}\" as {alias};\n");
                if (existing is null)
                    updated.Append($"import \"{after}\" as {alias};{target.Newline}");
                else if (!matches)
                    throw new ArgumentException($"Cilj že uvaža drug modul z imenom '{alias}'.");
            }
            return (original.ToString(), updated.ToString());
        }

        private bool Declarative(Unit unit, HashSet<string> visited)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!visited.Add(unit.Path))
                return true; // ModuleLoader checks cycles during validation.
            if (visited.Count > 64 || unit.Body.Any(s => s is not (FunctionStatement or TypeStatement or ImportStatement)))
                return false;
            foreach (ImportStatement import in unit.Imports)
            {
                if (import.Alias is null)
                    return false;
                if (import.Path.StartsWith("std:", StringComparison.Ordinal))
                    continue;
                if (import.Path.StartsWith("dep:", StringComparison.Ordinal) ||
                    !files.TryGetValue(Path.GetFullPath(import.Path, Path.GetDirectoryName(unit.Path)!), out Unit? dependency) ||
                    !Declarative(dependency, visited))
                    return false;
            }
            return true;
        }

        private static (int Start, int End) FunctionRange(Unit source, FunctionStatement function)
        {
            int depth = 0;
            foreach (Token token in source.Tokens.SkipWhile(t => t.Span != function.Body.Span))
            {
                if (token.Kind == TokenKind.LeftBrace)
                    depth++;
                if (token.Kind == TokenKind.RightBrace && --depth == 0)
                    return (source.Offset(function.Span), source.Offset(token.Span) + 1);
            }
            throw new ArgumentException("Ne najdem zaključka funkcije.");
        }
    }
}
