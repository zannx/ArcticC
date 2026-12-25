using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

internal enum CompilerBackend { Auto, Self, Gcc }

internal static partial class NativeCompiler
{
    // A native parse can succeed even when a program needs the full numeric
    // model. Inspect the resolved syntax, including imported function bodies.
    // Avoid matching comments, quoted text or a similarly named identifier.
    private static string? CompatibilityReason(IReadOnlyList<Statement> program, CancellationToken token)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<IReadOnlyList<Statement>>();
        pending.Push(program);
        while (pending.TryPop(out var body))
        {
            foreach (Statement statement in SourceNavigation.WalkAll(body, token))
            {
                if (statement is ModuleStatement module && seen.Add(module.Key))
                    pending.Push(module.Statements);
                if (statement is FunctionStatement function)
                {
                    foreach (var value in function.Defaults)
                        if (value is not null && LiteralReason(value) is { } reason)
                            return reason;
                }

                foreach (Expression expression in SourceNavigation.WalkExpressions(statement, token))
                {
                    switch (expression)
                    {
                        case LiteralExpression literal when LiteralReason(literal) is { } reason:
                            return reason;
                        case BinaryExpression { Operator: "/" }:
                            return "fractional division";
                        case BinaryExpression { Operator: "%", Right: not LiteralExpression { Value: decimal } }
                            or BinaryExpression { Operator: "%", Right: LiteralExpression { Value: 0m } }:
                            return "checked remainder";
                        case BinaryExpression { Operator: "*" } product when !SmallProduct(product):
                            return "wide arithmetic";
                        case CallExpression { Name: "textBytes" or "readSource" or "writeImage" or "argsUnits"
                            or "openInput" or "createOutput" or "panic" or "__byteAt" or "__strLen" or "__fromBytes" }:
                            return "compiler-internal name in program";
                    }
                }
            }
        }
        return null;
    }

    private static string? LiteralReason(LiteralExpression literal) => literal.Value switch
    {
        null => "null value",
        decimal d when d != decimal.Truncate(d) => "decimal precision",
        decimal d when d < int.MinValue || d > int.MaxValue => "wide literal",
        _ => null
    };

    // The full runtime widens products outside the integer range. The
    // standalone compiler wraps at 64 bits, so defer unbounded products.
    private static bool SmallProduct(BinaryExpression product) =>
        product.Left is LiteralExpression { Value: decimal a } &&
        product.Right is LiteralExpression { Value: decimal b } &&
        a is >= int.MinValue and <= int.MaxValue && b is >= int.MinValue and <= int.MaxValue &&
        a * b is >= int.MinValue and <= int.MaxValue;

    // Return a language rejection to the selector. I/O, launch failures,
    // corrupted images and cancellation must never be treated as unsupported syntax.
    private static string? CompileSelfHosted(string source, string destination, string directory,
        bool overwrite, CancellationToken token)
    {
        string work = Directory.CreateTempSubdirectory("arcticc-build-").FullName;
        string staged = Path.Combine(work, OperatingSystem.IsWindows() ? "program.exe" : "program");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(CompilerTimeout);
            int exit;
            string diagnostic;
            try
            {
                exit = SelfHostCommand.Compile(source, staged, timeout.Token, out diagnostic);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new NativeCompilationException("The self-hosted compiler timed out.");
            }
            if (exit == 1 && diagnostic.StartsWith("line ", StringComparison.Ordinal)
                && !diagnostic.StartsWith("line 0 - cannot ", StringComparison.Ordinal))
                return diagnostic;
            if (exit != 0)
                throw new NativeCompilationException($"Self-hosted compiler exited with {exit}. {diagnostic}");
            VerifyExecutable(staged, NativeArchitecture.X64);
            Publish(staged, destination, directory, executable: true, overwrite, token);
            return null;
        }
        finally
        {
            DeleteTemporaryFile(staged);
            try { Directory.Delete(work); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
