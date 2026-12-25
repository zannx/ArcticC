using System.Text;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

// WebAssembly MVP, no imports, memory, JS glue or runtime. A deliberately
// numeric ABI keeps unsupported hosted operations out of the generated module.
internal static class WasmCompiler
{
    internal static byte[] Compile(IReadOnlyList<Statement> program)
    {
        if (program.Count == 0) throw new LanguageException(new(1, 1), "Expected an export func declaration.");
        var functions = new Dictionary<string, int>(StringComparer.Ordinal);
        var declarations = new List<FunctionStatement>();
        foreach (Statement statement in program)
        {
            if (statement is not FunctionStatement f)
                throw Error(statement.Span, "Only top-level functions are supported.");
            if (!functions.TryAdd(f.Name, functions.Count))
                throw Error(f.Span, $"Duplicate function '{f.Name}'.");
            if (f.Parameters.Count > 1000 || f.Defaults.Any(d => d is not null))
                throw Error(f.Span, "Use at most 1000 required parameters.");
            RequireNumber(f.ReturnType);
            foreach (var type in f.ParameterTypes) RequireNumber(type);
            declarations.Add(f);
        }
        int exports = declarations.Count(f => f.IsExported);
        if (exports == 0) throw Error(program[0].Span, "Mark at least one function with 'export func'.");
        SemanticCheck.ValidateTypes(program, freestanding: false, default);
        var types = new Bytes();
        var indices = new Bytes();
        var names = new Bytes();
        var bodies = new Bytes();
        types.UInt(program.Count);
        indices.UInt(program.Count);
        names.UInt(exports);
        bodies.UInt(program.Count);
        foreach (var f in declarations)
        {
            types.Add(0x60);
            types.UInt(f.Parameters.Count);
            foreach (var _ in f.Parameters) types.Add(0x7c); // f64
            types.AddRange([1, 0x7c]);
            indices.UInt(functions[f.Name]);
            if (f.IsExported)
            {
                names.Vector(Encoding.UTF8.GetBytes(f.Name));
                names.Add(0);
                names.UInt(functions[f.Name]);
            }
            bodies.Vector(new Body(functions, declarations).Emit(f));
        }
        var module = new Bytes { 0, 0x61, 0x73, 0x6d, 1, 0, 0, 0 };
        module.Section(1, types);
        module.Section(3, indices);
        module.Section(7, names);
        module.Section(10, bodies);
        return module.ToArray();
    }

    private static LanguageException Error(SourceSpan span, string detail) =>
        new(span, $"WebAssembly: {detail} Use 'export browser' for interpreted programs.");

    private static void RequireNumber(TypeAnnotation? type)
    {
        if (type is not null && (type.Module is not null || (type.Builtin ?? type.Name) != "number"))
            throw Error(type.Span, "Only numeric types are supported.");
    }

    private sealed class Bytes : List<byte>
    {
        // Unsigned LEB128 is used for indices, counts and section sizes.
        internal void UInt(int value)
        {
            while (value >= 128)
            {
                Add((byte)((value & 127) | 128));
                value >>= 7;
            }
            Add((byte)value);
        }
        internal void Vector(IReadOnlyCollection<byte> data) { UInt(data.Count); AddRange(data); }
        internal void Section(byte id, Bytes payload) { Add(id); Vector(payload); }
    }

    private sealed class Body(Dictionary<string, int> functions, List<FunctionStatement> declarations)
    {
        private readonly Dictionary<string, int> locals = new(StringComparer.Ordinal);
        private readonly Bytes code = new();

        internal Bytes Emit(FunctionStatement function)
        {
            foreach (string name in function.Parameters)
                if (!locals.TryAdd(name, locals.Count)) throw Error(function.Span, "Duplicate parameter.");
            if (!Returns(function.Body)) throw Error(function.Span, "End every path with a numeric return.");
            StatementCode(function.Body);
            var result = new Bytes();
            int count = locals.Count - function.Parameters.Count;
            result.UInt(count == 0 ? 0 : 1);
            if (count > 0) { result.UInt(count); result.Add(0x7c); }
            result.AddRange(code);
            // An if with two returning arms still needs an unreachable fallthrough
            // for the structured validator when its own block type is empty.
            result.AddRange([0x00, 0x0b]);
            return result;
        }

        private static bool Returns(Statement statement) => statement switch
        {
            ReturnStatement { Value: not null } => true,
            BlockStatement block => block.Statements.Count > 0 && Returns(block.Statements[^1]),
            IfStatement { Else: not null } test => Returns(test.Then) && Returns(test.Else),
            _ => false
        };

        private void StatementCode(Statement statement)
        {
            switch (statement)
            {
                case BlockStatement block:
                    foreach (var child in block.Statements) StatementCode(child);
                    break;
                case AssignmentStatement assignment:
                    RequireNumber(assignment.DeclaredType);
                    Number(assignment.Value);
                    // The parser gives lexical locals a private name, unique even
                    // across nested scopes. Never silently turn a global into one.
                    if (!locals.ContainsKey(assignment.Name) && !assignment.Name.Contains('$'))
                        throw Error(assignment.Span, "Declare variables with 'local'.");
                    locals.TryAdd(assignment.Name, locals.Count);
                    code.Add(0x21);
                    code.UInt(locals[assignment.Name]);
                    break;
                case ReturnStatement { Value: not null } ret:
                    Number(ret.Value);
                    code.Add(0x0f);
                    break;
                case IfStatement branch:
                    Condition(branch.Condition);
                    code.AddRange([0x04, 0x40]);
                    StatementCode(branch.Then);
                    if (branch.Else is not null) { code.Add(0x05); StatementCode(branch.Else); }
                    code.Add(0x0b);
                    break;
                case WhileStatement loop:
                    Loop(loop.Condition, loop.Body, null);
                    break;
                case ForStatement { Condition: not null } loop:
                    if (loop.Initializer is not null) StatementCode(loop.Initializer);
                    Loop(loop.Condition, loop.Body, loop.Increment);
                    break;
                default:
                    throw Error(statement.Span, "Unsupported statement in numeric function.");
            }
        }

        private void Loop(Expression test, BlockStatement body, Statement? increment)
        {
            code.AddRange([0x02, 0x40, 0x03, 0x40]); // block, loop
            Condition(test);
            code.AddRange([0x45, 0x0d, 1]); // eqz, br_if out of block
            StatementCode(body);
            if (increment is not null) StatementCode(increment);
            code.AddRange([0x0c, 0, 0x0b, 0x0b]);
        }

        private void Condition(Expression expression)
        {
            if (expression is not BinaryExpression condition)
                throw Error(expression.Span, "Use a numeric comparison for a condition.");
            Number(condition.Left);
            Number(condition.Right);
            code.Add(condition.Operator switch
            {
                "==" => 0x61, "!=" => 0x62, "<" => 0x63, ">" => 0x64,
                "<=" => 0x65, ">=" => 0x66,
                _ => throw Error(expression.Span, "Unsupported comparison.")
            });
        }

        private void Number(Expression expression)
        {
            switch (expression)
            {
                case LiteralExpression { Value: decimal value }:
                    code.Add(0x44);
                    long bits = BitConverter.DoubleToInt64Bits((double)value);
                    for (int i = 0; i < 8; i++) code.Add((byte)(bits >> (8 * i)));
                    break;
                case NameExpression name when locals.TryGetValue(name.Name, out int index):
                    code.Add(0x20);
                    code.UInt(index);
                    break;
                case UnaryExpression { Operator: "-" } minus:
                    Number(minus.Operand);
                    code.Add(0x9a);
                    break;
                case BinaryExpression binary:
                    Number(binary.Left);
                    Number(binary.Right);
                    code.Add(binary.Operator switch
                    {
                        "+" => 0xa0, "-" => 0xa1, "*" => 0xa2, "/" => 0xa3,
                        _ => throw Error(binary.Span, "Unsupported numeric operator.")
                    });
                    break;
                case CallExpression call when functions.TryGetValue(call.Name, out int target):
                    if (call.Arguments.Count != declarations[target].Parameters.Count ||
                        call.ArgumentNames.Any(name => name != null))
                        throw Error(call.Span, "Supply every argument in positional order.");
                    foreach (var arg in call.Arguments) Number(arg);
                    code.Add(0x10);
                    code.UInt(target);
                    break;
                default:
                    throw Error(expression.Span, "Expected a number, local, parameter or numeric function call.");
            }
        }
    }
}
