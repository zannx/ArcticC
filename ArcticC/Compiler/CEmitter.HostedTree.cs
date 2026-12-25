using System.Globalization;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Compiler;

internal static partial class CEmitter
{
    // Reuse the native layout pass (including deduplication of module bodies).
    // Only the tree goes to the ArcticC lowering pass. Strings, source positions
    // and declaration tables travel unchanged to the standalone runtime.
    internal sealed record HostedLayout(int Strings, int Spans, int Literals, int[] TableLengths,
        int Functions, int Types, int[] ModuleSlots);

    internal static (byte[] Metadata, byte[] Tree, HostedLayout Layout) HostedTree(
        IReadOnlyList<Statement> program, string sourceName, CancellationToken token, List<int>? starts = null) =>
        new Emitter(sourceName, false).Serialize(program, token, starts);

    private sealed partial class Emitter
    {
        public (byte[], byte[], HostedLayout) Serialize(IReadOnlyList<Statement> program, CancellationToken token, List<int>? starts)
        {
            DiscoverStatements(program, _programLayout, 0);
            return new TreeWriter(this, token, starts).Write(program);
        }

        // ABI shared with compiler/hosted/lower.arcticc and NativeHosted.c.
        // See compiler/hosted/format.md. Metadata uses zero-based table indices.
        private sealed class TreeWriter(Emitter owner, CancellationToken token, List<int>? starts)
        {
            private readonly Dictionary<string, int> strings = new(StringComparer.Ordinal) { [""] = 0 };
            private readonly Dictionary<SourceSpan, int> spans = [];
            private readonly List<(int Kind, int Data)> literals = [(0, 0)];
            private readonly List<int[]> names = [[]];
            private readonly List<int[]> modules = [];
            private readonly Dictionary<FunctionInfo, int> functions = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<TypeInfo, int> types = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<ModuleInfo, int> bodies = new(ReferenceEqualityComparer.Instance);
            private readonly MemoryStream tree = new();
            private ScopeLayout layout = owner._programLayout;
            private int loops, switches;

            private int Text(string text)
            {
                if (!strings.TryGetValue(text, out int id))
                    strings.Add(text, id = strings.Count);
                return id;
            }

            private int SpanId(SourceSpan span)
            {
                if (!spans.TryGetValue(span, out int id))
                {
                    Text(span.FilePath ?? owner._sourceName);
                    spans.Add(span, id = spans.Count);
                }
                return id;
            }

            private int Table(IReadOnlyList<string?> entries)
            {
                if (entries.Count == 0 || entries.All(n => n is null))
                    return 0;
                names.Add(entries.Select(n => n is null ? 0 : Text(n)).ToArray());
                return names.Count - 1;
            }

            private int Literal(LiteralExpression literal)
            {
                if (literal.Value is null)
                    return 0;
                literals.Add(literal.Value switch
                {
                    bool b => (1, b ? 1 : 0),
                    decimal n when TryGetInt32(n, out int i) => (2, i),
                    decimal n => (3, Text(n.ToString(CultureInfo.InvariantCulture))),
                    string s => (4, Text(s)),
                    char c => (5, Text(c.ToString())),
                    _ => throw Unsupported(literal.Span, literal.Value.GetType().Name)
                });
                return literals.Count - 1;
            }

            public (byte[], byte[], HostedLayout) Write(IReadOnlyList<Statement> program)
            {
                token.ThrowIfCancellationRequested();
                SpanId(default);
                foreach (var f in owner._functions)
                    functions.Add(f, functions.Count);
                foreach (var t in owner._types)
                    types.Add(t, types.Count);
                foreach (var m in owner._modules)
                    bodies.Add(m, 1 + functions.Count + bodies.Count);

                Words(1 + functions.Count + bodies.Count);
                Body(owner._programLayout, program);
                foreach (var f in owner._functions)
                    Body(f.Layout, f.Function.Body.Statements);
                foreach (var m in owner._modules)
                    Body(m.Layout, m.Module.Statements);

                // Finish interning parameters, default literals and fields before
                // writing their pools. Required parameters always precede defaults.
                var declarations = new List<int[]>();
                foreach (var info in owner._functions)
                {
                    var f = info.Function;
                    int[] defaults = f.Defaults.OfType<LiteralExpression>().Select(Literal).ToArray();
                    declarations.Add([Text(f.Name), Table(f.Parameters), f.Parameters.Count - defaults.Length,
                        f.IsExported ? 1 : 0, functions[info] + 1, .. defaults]);
                }
                var records = owner._types.Select(info => new[] {
                    Text(info.Type.Name), Table(info.Type.Fields), info.Type.IsExported ? 1 : 0 }).ToList();

                using var metadata = new MemoryStream();
                using var output = new BinaryWriter(metadata, Encoding.UTF8, leaveOpen: true);
                output.Write(strings.Count);
                foreach (var text in strings.OrderBy(pair => pair.Value))
                {
                    byte[] data = Encoding.UTF8.GetBytes(text.Key);
                    output.Write(data.Length);
                    output.Write(data);
                }
                output.Write(spans.Count);
                foreach (var entry in spans.OrderBy(pair => pair.Value))
                {
                    var span = entry.Key;
                    output.Write(strings[span.FilePath ?? owner._sourceName]);
                    output.Write(Math.Max(1, span.Line));
                    output.Write(Math.Max(1, span.Column));
                }
                output.Write(literals.Count);
                foreach (var (kind, data) in literals)
                {
                    output.Write(kind);
                    output.Write(data);
                }
                EmitTable(names, counted: true);
                EmitTable(declarations);
                EmitTable(records);
                EmitTable(modules);
                return (metadata.ToArray(), tree.ToArray(), new HostedLayout(
                    strings.Count, spans.Count, literals.Count, names.Select(n => n.Length).ToArray(),
                    declarations.Count, records.Count, modules.Select(m => m[2]).ToArray()));

                void EmitTable(List<int[]> rows, bool counted = false)
                {
                    output.Write(rows.Count);
                    foreach (var row in rows)
                    {
                        if (counted)
                            output.Write(row.Length);
                        foreach (int i in row)
                            output.Write(i);
                    }
                }
            }

            private void Words(params ReadOnlySpan<int> values)
            {
                Span<byte> word = stackalloc byte[4];
                foreach (int value in values)
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(word, value);
                    tree.Write(word);
                }
            }

            private int Slot(string name) => layout.TryGetSlot(name, out int slot) ? slot : -1;

            private void Body(ScopeLayout scope, IReadOnlyList<Statement> statements)
            {
                starts?.Add(checked((int)tree.Position));
                layout = scope;
                Words(scope.Count);
                Sequence(statements, 0);
            }

            private void Sequence(IReadOnlyList<Statement> statements, int span)
            {
                Words(30, span, statements.Count);
                foreach (var statement in statements)
                    Stmt(statement);
            }

            private void Stmt(Statement? statement)
            {
                token.ThrowIfCancellationRequested();
                if (statement is null)
                {
                    Words(30, 0, 0);
                    return;
                }
                int at = SpanId(statement.Span);
                switch (statement)
                {
                    case BlockStatement block:
                        Sequence(block.Statements, at);
                        break;
                    case AssignmentStatement a:
                        Words(31, at, Slot(a.Name), Text(a.Name));
                        Expr(a.Value);
                        break;
                    case IndexAssignmentStatement a:
                        Words(32, at);
                        Expr(a.Target);
                        Expr(a.Index);
                        Expr(a.Value);
                        break;
                    case MemberAssignmentStatement a:
                        Words(33, at, Text(a.Name));
                        Expr(a.Target);
                        Expr(a.Value);
                        break;
                    case ExpressionStatement e:
                        Words(34, at);
                        Expr(e.Expression);
                        break;
                    case ReturnStatement r:
                        Words(35, at);
                        if (r.Value is null) Words(1, at, 0);
                        else Expr(r.Value);
                        break;
                    case FunctionStatement f:
                        Words(36, at, functions[owner._functionInfos[f]]);
                        break;
                    case TypeStatement t:
                        Words(37, at, types[owner._typeInfos[t]]);
                        break;
                    case ModuleStatement m:
                        Words(38, at, modules.Count);
                        modules.Add([Text(m.Key), Text(m.Alias), Slot(m.Alias),
                            m.HasExplicitExports ? 1 : 0, bodies[owner._moduleInfos[m]]]);
                        break;
                    case IfStatement i:
                        Words(39, at, Text("if"));
                        Expr(i.Condition);
                        Stmt(i.Then);
                        Stmt(i.Else);
                        break;
                    case WhileStatement w:
                        Words(40, at, Text("while"));
                        Expr(w.Condition);
                        loops++;
                        Stmt(w.Body);
                        loops--;
                        break;
                    case ForStatement f:
                        Words(41, at, Text("for"));
                        Stmt(f.Initializer);
                        Words(f.Condition is null ? 0 : 1);
                        if (f.Condition is not null) Expr(f.Condition);
                        loops++;
                        Stmt(f.Body);
                        loops--;
                        Stmt(f.Increment);
                        break;
                    case SwitchStatement s:
                        Words(42, at);
                        Expr(s.Value);
                        Words(s.Arms.Count);
                        foreach (var arm in s.Arms)
                        {
                            Words(arm.Label is null ? 0 : 1);
                            if (arm.Label is not null) Expr(arm.Label);
                        }
                        switches++;
                        foreach (var arm in s.Arms) Stmt(arm.Body);
                        switches--;
                        break;
                    case BreakStatement:
                        if (loops + switches == 0)
                            throw new LanguageException(statement.Span, "'break' is only valid inside a loop or switch.");
                        Words(43, at);
                        break;
                    case ContinueStatement:
                        if (loops == 0)
                            throw new LanguageException(statement.Span, "'continue' is only valid inside a loop.");
                        Words(44, at);
                        break;
                    case FallthroughStatement:
                        if (switches == 0)
                            throw new LanguageException(statement.Span, "'fallthrough' is only valid inside a switch.");
                        Words(45, at);
                        break;
                    default:
                        throw Unsupported(statement.Span, statement.GetType().Name);
                }
            }

            private void Expr(Expression expression)
            {
                int at = SpanId(expression.Span);
                switch (expression)
                {
                    case LiteralExpression l:
                        Words(1, at, Literal(l));
                        break;
                    case NameExpression n:
                        Words(2, at, Slot(n.Name), Text(n.Name));
                        break;
                    case UnaryExpression u:
                        Words(3, at, Text(u.Operator));
                        Expr(u.Operand);
                        break;
                    case BinaryExpression b:
                        if (b.Operator is "and" or "&&") Words(10, at, Text(b.Operator));
                        else if (b.Operator is "or" or "||") Words(11, at, Text(b.Operator));
                        else Words(4, at, BinaryOrdinal(b));
                        Expr(b.Left);
                        Expr(b.Right);
                        break;
                    case ArrayExpression a:
                        Words(5, at, a.Elements.Count);
                        foreach (var e in a.Elements) Expr(e);
                        break;
                    case IndexExpression i:
                        Words(6, at);
                        Expr(i.Target);
                        Expr(i.Index);
                        break;
                    case MemberExpression m:
                        Words(7, at, Text(m.Name));
                        Expr(m.Target);
                        break;
                    case CallExpression c:
                        Words(8, at, Text(c.Name), c.Arguments.Count, Table(c.ArgumentNames));
                        foreach (var e in c.Arguments) Expr(e);
                        break;
                    case MemberCallExpression c:
                        Words(9, at, Text(c.Name), c.Arguments.Count, Table(c.ArgumentNames));
                        Expr(c.Target);
                        foreach (var e in c.Arguments) Expr(e);
                        break;
                    default:
                        throw Unsupported(expression.Span, expression.GetType().Name);
                }
            }
        }
    }
}
