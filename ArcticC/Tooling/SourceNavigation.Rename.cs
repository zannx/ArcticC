using System.Text;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed record SourceRenameEdit(SourceSpan Span, int Offset, int Length, string Replacement);
internal sealed record SourceRenamePlan(SourceDefinition Definition, string OriginalName, string NewName, string SourceText,
    IReadOnlyList<SourceRenameEdit> Edits);
internal sealed record SourceRenameResult(SourceRenamePlan? Plan, string? RejectionReason);

internal static partial class SourceNavigation
{
    private const int RenameMaximumSourceCharacters = 512_000;
    private const int RenameMaximumEdits = 4_096;

    internal static SourceRenameResult PlanRename(string source, string? sourcePath, int position, string newName,
        bool freestanding, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (freestanding)
            return RejectRename("Rename preview is currently available for hosted ArcticC functions.");
        if (position < 0 || position > source.Length || source.Length > RenameMaximumSourceCharacters)
            return RejectRename("The source exceeds the preview limit or the selection is outside it.");
        if (sourcePath is not null && !string.Equals(Path.GetExtension(sourcePath), ".arcticc", StringComparison.OrdinalIgnoreCase))
            return RejectRename("Rename preview requires an ArcticC source document.");

        try
        {
            string? path = sourcePath is null ? null : Path.GetFullPath(sourcePath);
            IReadOnlyList<Token> originalTokens = Lexer.Tokenize(source, path);
            IReadOnlyList<Statement> originalProgram = Parser.Parse(originalTokens);
            if (originalProgram.Any(statement => statement is ImportStatement))
                return RejectRename("Rename preview is limited to a source document without imports.");
            if (TokenAt(source, path, position) is not { Kind: TokenKind.Identifier } selected)
                return RejectRename("Select a function declaration or one of its direct calls.");
            if (!IsValidRenameIdentifier(newName, originalTokens[0].Kind == TokenKind.LanguageDirective))
                return RejectRename("The new name must be an identifier in this ArcticC language dialect.");
            if (newName == selected.Lexeme)
                return RejectRename("The new name is identical to the existing name.");

            RenameModel before = BuildRenameModel(source, originalProgram, cancellationToken);
            RenameCallable? callable = before.Declarations.FirstOrDefault(declaration => declaration.Span == selected.Span) ??
                before.Calls.FirstOrDefault(call => call.Span == selected.Span)?.Target;
            if (callable is not { Statement: FunctionStatement { IsExported: false } })
                return RejectRename("Select a uniquely resolved function declared in this document.");
            if (path is not null && !callable.Nested)
                return RejectRename("A top-level function in a saved file may be used by imports or Designer events. Select a nested function.");

            RenameCall[] usages = before.Calls.Where(call => call.Target?.Id == callable.Id).ToArray();
            if (usages.Length >= RenameMaximumEdits)
                return RejectRename("The function has too many usages for a rename preview.");

            SourceRenameEdit[] edits = usages.Select(call => new SourceRenameEdit(call.Span, call.Offset, callable.Name.Length, newName))
                .Append(new SourceRenameEdit(callable.Span, callable.Offset, callable.Name.Length, newName))
                .OrderBy(edit => edit.Offset).ToArray();
            string updated = ApplyRenameForVerification(source, callable.Name, edits, cancellationToken);

            RenameModel after = BuildRenameModel(updated, Parser.Parse(Lexer.Tokenize(updated, path)), cancellationToken);
            if (!HasSameRenameBindings(before, after, callable, newName, edits, cancellationToken))
                return RejectRename("The new name would change which declaration a call uses.");

            var definition = new SourceDefinition(callable.Span, callable.Name.Length, source);
            return new(new SourceRenamePlan(definition, callable.Name, newName, source, Array.AsReadOnly(edits)), null);
        }
        catch (RenameScopeException exception)
        {
            return RejectRename(exception.Message);
        }
        catch (LanguageException)
        {
            return RejectRename("Rename preview requires complete, valid ArcticC syntax.");
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return RejectRename("The source path is invalid.");
        }
    }

    private static SourceRenameResult RejectRename(string reason) => new(null, reason);

    private static bool IsValidRenameIdentifier(string name, bool slovenian)
    {
        if (name.Length is 0 or > 256 || Interpreter.IsPrintAlias(name))
            return false;
        try
        {
            IReadOnlyList<Token> tokens = Lexer.Tokenize(slovenian ? "#jezik sl\n" + name : name);
            int start = slovenian ? 1 : 0;
            return tokens.Count == start + 2 && tokens[start].Kind == TokenKind.Identifier && tokens[start].Lexeme == name;
        }
        catch (LanguageException)
        {
            return false;
        }
    }

    private static RenameModel BuildRenameModel(string source, IReadOnlyList<Statement> program, CancellationToken cancellationToken)
    {
        var declarations = new List<RenameCallable>();
        var calls = new List<RenameCall>();
        List<int> lineStarts = FindLineStarts(source);
        var pending = new Stack<(IReadOnlyList<Statement> Statements, RenameScope? Parent)>();
        pending.Push((program, null));
        while (pending.TryPop(out var context))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scope = new RenameScope(context.Parent);
            bool atDeclarations = true;
            foreach (Statement statement in context.Statements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (string? name, SourceSpan span) = RenameDeclaration(statement);
                if (name is null)
                {
                    atDeclarations = false;
                    continue;
                }

                // An interpreter scope registers declarations when it reaches them.
                // Leading declarations have executed before any call in that scope.
                if (!atDeclarations)
                    throw new RenameScopeException("Rename preview requires functions and types to be declared before executable statements in each scope.");

                var declaration = new RenameCallable(declarations.Count, name, span, Offset(span), statement, context.Parent is not null);
                if (Interpreter.IsPrintAlias(name) || !scope.Declarations.TryAdd(name, declaration))
                    throw new RenameScopeException($"The name '{name}' is reserved or declared multiple times in one scope.");
                declarations.Add(declaration);
            }

            foreach ((Statement statement, _) in WalkStatements(context.Statements, cancellationToken, includeFunctionBodies: false))
            {
                if (statement is ImportStatement or ModuleStatement)
                    throw new RenameScopeException("Rename preview is limited to a source document without imports.");
                if (RenameDeclaration(statement).Name is { } name &&
                    (!scope.Declarations.TryGetValue(name, out RenameCallable? declared) || !ReferenceEquals(declared.Statement, statement)))
                    throw new RenameScopeException("Rename preview cannot prove that a declaration inside conditional control flow has executed.");

                foreach (Expression expression in WalkExpressions(StatementExpressions(statement), cancellationToken))
                {
                    if (expression is CallExpression call)
                        calls.Add(new RenameCall(call.Name, call.Span, Offset(call.Span), scope.Find(call.Name)));
                }
            }

            foreach (FunctionStatement function in context.Statements.OfType<FunctionStatement>().Reverse())
                pending.Push((function.Body.Statements, scope));
        }

        return new RenameModel(declarations, calls.OrderBy(call => call.Offset).ToArray());

        int Offset(SourceSpan span) => lineStarts[span.Line - 1] + span.Column - 1;
    }

    private static (string? Name, SourceSpan Span) RenameDeclaration(Statement statement) => statement switch
    {
        FunctionStatement function => (function.Name, function.NameSpan),
        TypeStatement type => (type.Name, type.NameSpan),
        _ => (null, default),
    };

    private static List<int> FindLineStarts(string source)
    {
        var starts = new List<int> { 0 };
        for (int index = 0; index < source.Length; index++)
        {
            if (source[index] is not ('\r' or '\n'))
                continue;
            if (source[index] == '\r' && index + 1 < source.Length && source[index + 1] == '\n')
                index++;
            starts.Add(index + 1);
        }
        return starts;
    }

    private static string ApplyRenameForVerification(string source, string originalName,
        IReadOnlyList<SourceRenameEdit> edits, CancellationToken cancellationToken)
    {
        var preview = new StringBuilder(source.Length);
        int start = 0;
        foreach (SourceRenameEdit edit in edits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edit.Offset < start || !source.AsSpan(edit.Offset, edit.Length).SequenceEqual(originalName))
                throw new RenameScopeException("The selected source locations could not be verified.");

            preview.Append(source, start, edit.Offset - start).Append(edit.Replacement);
            start = edit.Offset + edit.Length;
        }
        return preview.Append(source, start, source.Length - start).ToString();
    }

    private static bool HasSameRenameBindings(RenameModel before, RenameModel after, RenameCallable target, string newName,
        IReadOnlyList<SourceRenameEdit> edits, CancellationToken cancellationToken)
    {
        if (before.Declarations.Count != after.Declarations.Count || before.Calls.Count != after.Calls.Count)
            return false;
        for (int index = 0; index < before.Declarations.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RenameCallable original = before.Declarations[index];
            RenameCallable updated = after.Declarations[index];
            string expected = original.Id == target.Id ? newName : original.Name;
            if (expected != updated.Name || original.Statement.GetType() != updated.Statement.GetType() ||
                original.Nested != updated.Nested || NewOffset(original.Offset) != updated.Offset)
                return false;
        }
        for (int index = 0; index < before.Calls.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RenameCall original = before.Calls[index];
            RenameCall updated = after.Calls[index];
            string expected = original.Target?.Id == target.Id ? newName : original.Name;
            if (expected != updated.Name || original.Target?.Id != updated.Target?.Id ||
                NewOffset(original.Offset) != updated.Offset)
                return false;
        }
        return true;

        int NewOffset(int originalOffset)
        {
            int from = 0;
            int to = edits.Count;
            while (from < to)
            {
                int middle = from + (to - from) / 2;
                if (edits[middle].Offset < originalOffset)
                    from = middle + 1;
                else
                    to = middle;
            }
            return originalOffset + from * (newName.Length - target.Name.Length);
        }
    }

    private sealed record RenameModel(IReadOnlyList<RenameCallable> Declarations, IReadOnlyList<RenameCall> Calls);
    private sealed record RenameCallable(int Id, string Name, SourceSpan Span, int Offset, Statement Statement, bool Nested);
    private sealed record RenameCall(string Name, SourceSpan Span, int Offset, RenameCallable? Target);
    private sealed class RenameScopeException(string message) : Exception(message);

    private sealed class RenameScope(RenameScope? parent)
    {
        internal Dictionary<string, RenameCallable> Declarations { get; } = new(StringComparer.Ordinal);

        internal RenameCallable? Find(string name)
        {
            for (RenameScope? scope = this; scope is not null; scope = scope.Parent)
                if (scope.Declarations.TryGetValue(name, out RenameCallable? callable))
                    return callable;
            return null;
        }

        private RenameScope? Parent { get; } = parent;
    }
}
