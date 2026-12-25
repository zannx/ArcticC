using ArcticC.Syntax;

namespace ArcticC.Runtime;

internal interface IInterpreterDebugger
{
    // The stack and child accessors are only valid while this callback is paused.
    void BeforeStatement(SourceSpan span, int depth, Func<IReadOnlyList<DebugFrame>> getStack);
}

internal sealed class DebugFrame(string name, SourceSpan span,
    Func<IReadOnlyList<DebugVariable>> locals, Func<IReadOnlyList<DebugVariable>> globals)
{
    public string Name { get; } = name;
    public SourceSpan Span { get; } = span;
    public IReadOnlyList<DebugVariable> Locals => field ??= locals();
    public IReadOnlyList<DebugVariable> Globals => field ??= globals();
}

internal sealed record DebugVariable(string Name, string Value, string Type,
    Func<IReadOnlyList<DebugVariable>>? Children = null);

public sealed partial class Interpreter
{
    // Breakpoints and runtime hooks must use the same nodes, even if a file
    // changes between launch and configurationDone.
    internal sealed class DebugProgram
    {
        private readonly IReadOnlyList<Statement> expanded;
        private readonly DebugSites? sites;
        private readonly IInterpreterDebugger? debugger;

        public DebugProgram(IReadOnlyList<Statement> statements, string entryPath, IInterpreterDebugger? debugger)
        {
            expanded = Prepare(statements, entryPath, default);
            this.debugger = debugger;
            if (debugger is not null)
                sites = new DebugSites(expanded);
        }

        public IEnumerable<SourceSpan> Locations => sites?.Statements.Keys.Select(s => s.Span) ?? [];
        public void Execute(Interpreter interpreter) => interpreter.ExecuteExpanded(expanded, debugger, sites);
    }

    // Explicit locals are lowered to unique names by the parser and outlive their
    // lexical blocks in the runtime dictionary. Keep the bindings visible at each
    // stop, sharing the outer chain between statements.
    private sealed record LocalBinding(string Name, LocalBinding? Outer);

    private sealed class DebugSites
    {
        public readonly Dictionary<Statement, LocalBinding?> Statements = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<Statement, LocalBinding?> LoopBack = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<IReadOnlyList<Statement>> modules = new(ReferenceEqualityComparer.Instance);

        public DebugSites(IReadOnlyList<Statement> expanded) => Visit(expanded, null);

        private static LocalBinding? Bind(Statement? statement, LocalBinding? outer) =>
            statement is AssignmentStatement assignment && assignment.Name.IndexOf('$') > 0
                ? new LocalBinding(assignment.Name, outer) : outer;

        private void Visit(IEnumerable<Statement> statements, LocalBinding? locals)
        {
            foreach (Statement statement in statements)
            {
                if (statement.Span.FilePath?.StartsWith("std:", StringComparison.Ordinal) == true)
                    continue;

                switch (statement)
                {
                    case TypeStatement:
                        continue;
                    case FunctionStatement function:
                        Visit(function.Body.Statements, locals);
                        continue;
                    case ModuleStatement module:
                        if (modules.Add(module.Statements))
                            Visit(module.Statements, null);
                        continue;
                    case BlockStatement { IsElementLoop: true } block:
                        // ParseElementLoop lowers the header to a sequence assignment,
                        // a for loop and an item assignment. Stop once per header.
                        Statements[block] = locals;
                        var lowered = (ForStatement)block.Statements[1];
                        LoopBack[lowered] = locals;
                        Visit(lowered.Body.Statements.Skip(1), Bind(lowered.Body.Statements[0], locals));
                        continue;
                    case BlockStatement block:
                        Visit(block.Statements, locals);
                        continue;
                }

                Statements[statement] = locals;
                switch (statement)
                {
                    case AssignmentStatement:
                        locals = Bind(statement, locals);
                        break;
                    case IfStatement conditional:
                        Visit(conditional.Then.Statements, locals);
                        if (conditional.Else is not null)
                            Visit([conditional.Else], locals);
                        break;
                    case WhileStatement loop:
                        Visit(loop.Body.Statements, locals);
                        break;
                    case ForStatement loop:
                        if (loop.Initializer is { } init && init.Span.Line != loop.Span.Line)
                            Statements[init] = locals;
                        var loopLocals = Bind(loop.Initializer, locals);
                        LoopBack[loop] = loopLocals;
                        Visit(loop.Body.Statements, loopLocals);
                        if (loop.Increment is { } step && step.Span.Line != loop.Span.Line)
                            Statements[step] = loopLocals;
                        break;
                    case SwitchStatement selection:
                        foreach (var arm in selection.Arms)
                            Visit(arm.Body.Statements, locals);
                        break;
                }
            }
        }
    }

    private sealed class DebugTrace
    {
        private sealed class Frame(string name, Scope scope)
        {
            public string Name { get; } = name;
            public Scope Scope { get; } = scope;
            public SourceSpan Span { get; set; }
            public LocalBinding? Locals { get; set; }
        }

        private readonly Stack<Frame> stack = new();
        private readonly DebugSites sites;
        private readonly IInterpreterDebugger debugger;
        private readonly Func<IReadOnlyList<DebugFrame>> getStack;

        public DebugTrace(IInterpreterDebugger debugger, DebugSites sites, Scope global)
        {
            this.debugger = debugger;
            this.sites = sites;
            stack.Push(new Frame("<main>", global));
            getStack = Snapshot;
        }

        public void Enter(string name, SourceSpan callSite, Scope scope)
        {
            stack.Peek().Span = callSite;
            stack.Push(new Frame(name, scope));
        }

        public void Leave() => stack.Pop();

        public void Before(Statement statement, bool repeat = false)
        {
            if (!(repeat ? sites.LoopBack : sites.Statements).TryGetValue(statement, out var locals))
                return;
            Frame current = stack.Peek();
            current.Span = statement.Span;
            current.Locals = locals;
            debugger.BeforeStatement(statement.Span, stack.Count - 1, getStack);
        }

        private IReadOnlyList<DebugFrame> Snapshot() => stack.Select(frame =>
            new DebugFrame(frame.Name, frame.Span,
                () => Variables(frame.Scope, frame.Locals, includeParents: false),
                () => Variables(frame.Scope.Parent, frame.Locals, includeParents: true))).ToArray();

        private static IReadOnlyList<DebugVariable> Variables(Scope? scope, LocalBinding? bindings, bool includeParents)
        {
            if (scope is null)
                return [];

            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (Scope? owner = scope; owner is not null; owner = includeParents ? owner.Parent : null)
            {
                // Innermost bindings shadow outer ones. Hide compiler temporaries.
                for (LocalBinding? local = bindings; local is not null; local = local.Outer)
                    if (owner.TryGetLocalValue(local.Name, out object? value))
                        values.TryAdd(local.Name[..local.Name.IndexOf('$')], value);
                foreach (var (name, value) in owner.Variables)
                    if (!name.Contains('$'))
                        values.TryAdd(name, value);
            }
            return values.Select(pair => Describe(pair.Key, pair.Value, null)).ToArray();
        }

        private sealed record Ancestor(object Value, Ancestor? Parent);

        private static DebugVariable Describe(string name, object? value, Ancestor? ancestors)
        {
            // Collections can be cyclic. Materialize just one level per expansion
            // and keep both the response and string previews bounded.
            for (var item = ancestors; item is not null; item = item.Parent)
                if (ReferenceEquals(item.Value, value))
                    return new(name, "<cycle>", "reference");

            return value switch
            {
                null => new(name, "null", "null"),
                decimal => new(name, Format(value), "number"),
                bool => new(name, Format(value), "bool"),
                string text => new(name, Quote(text, '"'), "string"),
                char ch => new(name, Quote(ch.ToString(), '\''), "char"),
                ArrayValue array => Collection($"array[{array.Count}]", "array", Indexed(array.Values)),
                ListValue list => Collection($"list[{list.Count}]", "list", Indexed(list.Items)),
                DictionaryValue dict => Collection($"dict[{dict.Count}]", "dict", dict.Entries),
                InstanceValue instance => Collection(Format(instance), instance.Type.Name, instance.Fields),
                ModuleValue module => Collection("<module>", "module",
                    module.Members.Variables.Where(pair => !pair.Key.Contains('$'))),
                _ => new(name, Format(value), "unknown")
            };

            DebugVariable Collection(string display, string type, IEnumerable<KeyValuePair<string, object?>> items) =>
                new(name, display, type, () =>
                {
                    const int limit = 256;
                    var parent = new Ancestor(value!, ancestors);
                    var children = new List<DebugVariable>();
                    foreach (var (key, child) in items)
                    {
                        if (children.Count == limit)
                        {
                            children.Add(new("…", "Additional items omitted", ""));
                            break;
                        }
                        children.Add(Describe(Preview(key), child, parent));
                    }
                    return children;
                });
        }

        private static IEnumerable<KeyValuePair<string, object?>> Indexed(IReadOnlyList<object?> items)
        {
            for (int i = 0; i < items.Count; i++)
                yield return new($"[{i}]", items[i]);
        }

        private static string Preview(string text) => text.Length <= 1024 ? text : text[..1024] + "…";

        private static string Quote(string text, char quote) => quote + Preview(text)
            .Replace("\\", "\\\\").Replace(quote.ToString(), "\\" + quote)
            .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + quote;
    }
}
