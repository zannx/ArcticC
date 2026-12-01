using System.Globalization;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Compiler;

internal static class FreestandingEmitter
{
    private const uint LoadAddress = 0x00100000;
    private const int BytesPerDirective = 16;

    internal static string Emit(IReadOnlyList<Statement> program)
    {
        ArgumentNullException.ThrowIfNull(program);

        var outputBytes = new List<byte>();
        foreach (Statement statement in program)
            CollectOutput(statement, outputBytes);

        var assembly = new StringBuilder();
        Line(assembly, ".section .text");
        Line(assembly, ".code32");
        Line(assembly, ".globl entry");
        Line(assembly, "multiboot_header:");
        Line(assembly, "    .long 0x1badb002");
        Line(assembly, "    .long 0x00010000");
        Line(assembly, "    .long 0xe4514ffe");
        Line(assembly, $"    .long 0x{LoadAddress:x8}");
        Line(assembly, $"    .long 0x{LoadAddress:x8}");
        Line(assembly, "    .long 0");
        Line(assembly, "    .long 0");
        Line(assembly, $"    .long 0x{LoadAddress:x8} + (entry - multiboot_header)");
        Line(assembly, "entry:");
        Line(assembly, "    cli");
        Line(assembly, "    cld");
        Line(
            assembly,
            $"    movl $(0x{LoadAddress:x8} + (output_bytes - multiboot_header)), %esi");
        Line(assembly, $"    movl ${outputBytes.Count}, %ecx");
        Line(assembly, "    testl %ecx, %ecx");
        Line(assembly, "    jz output_done");
        Line(assembly, "output_loop:");
        Line(assembly, "    lodsb");
        Line(assembly, "    outb %al, $0xe9");
        Line(assembly, "    loop output_loop");
        Line(assembly, "output_done:");
        Line(assembly, "    movl $0x10, %eax");
        Line(assembly, "    outl %eax, $0xf4");
        Line(assembly, "halt_loop:");
        Line(assembly, "    hlt");
        Line(assembly, "    jmp halt_loop");
        Line(assembly, "output_bytes:");
        AppendBytes(assembly, outputBytes);
        return assembly.ToString();
    }

    private static void CollectOutput(Statement statement, List<byte> output)
    {
        if (statement is not ExpressionStatement
            {
                Expression: CallExpression call
            })
        {
            throw Unsupported(
                statement.Span,
                "Only top-level izpisi calls are supported by the freestanding profile.");
        }

        if (!string.Equals(call.Name, "izpisi", StringComparison.Ordinal))
        {
            throw Unsupported(
                call.Span,
                "Only top-level izpisi calls are supported by the freestanding profile.");
        }

        if (call.Arguments.Count != 1)
        {
            throw Unsupported(
                call.Span,
                "Freestanding izpisi requires exactly one argument.");
        }

        Expression argument = call.Arguments[0];
        if (argument is not LiteralExpression literal)
        {
            throw Unsupported(
                argument.Span,
                "Freestanding izpisi only accepts a string or character literal.");
        }

        string text = literal.Value switch
        {
            string value => value,
            char value => value.ToString(),
            _ => throw Unsupported(
                literal.Span,
                "Freestanding izpisi only accepts a string or character literal."),
        };

        output.AddRange(Encoding.UTF8.GetBytes(text));
    }

    private static void AppendBytes(StringBuilder output, IReadOnlyList<byte> bytes)
    {
        for (int offset = 0; offset < bytes.Count; offset += BytesPerDirective)
        {
            int count = Math.Min(BytesPerDirective, bytes.Count - offset);
            output.Append("    .byte ");
            for (int index = 0; index < count; index++)
            {
                if (index != 0)
                    output.Append(", ");
                output.Append("0x");
                output.Append(bytes[offset + index].ToString("x2", CultureInfo.InvariantCulture));
            }
            output.Append('\n');
        }
    }

    private static LanguageException Unsupported(SourceSpan span, string message) =>
        new(span, message);

    private static void Line(StringBuilder output, string line)
    {
        output.Append(line);
        output.Append('\n');
    }
}
