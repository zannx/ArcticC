using System.Buffers.Binary;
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
                {
                    if (module.Key.StartsWith("library:", StringComparison.Ordinal))
                        return "standard library";
                    pending.Push(module.Statements);
                }
                if (statement is IndexAssignmentStatement)
                    return "checked indexing";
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
                        case BinaryExpression { Operator: "+" or "-" or "*" } arithmetic when !CompactArithmetic(arithmetic):
                            return "wide arithmetic";
                        case IndexExpression or CallExpression { Name: "assert" or "push" or "pop" }:
                            return "checked runtime operation";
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

    // The compact compiler wraps at 64 bits. Even repeated addition without
    // any multiplication can escape that range. Only keep bounded operations
    // and known string concatenations on the direct machine-code path.
    private static bool CompactArithmetic(BinaryExpression expression)
    {
        if (expression.Operator == "+" && (expression.IsInterpolation ||
            expression.Left is LiteralExpression { Value: string } ||
            expression.Right is LiteralExpression { Value: string }))
            return true;
        if (expression.Left is not LiteralExpression { Value: decimal a } ||
            expression.Right is not LiteralExpression { Value: decimal b } ||
            a is < int.MinValue or > int.MaxValue || b is < int.MinValue or > int.MaxValue)
            return false;
        decimal result = expression.Operator switch { "+" => a + b, "-" => a - b, _ => a * b };
        return result is >= int.MinValue and <= int.MaxValue;
    }

    private static void CompileHosted(IReadOnlyList<Statement> program, string source, string destination,
        string directory, bool overwrite, StandardFeatures features, CancellationToken token)
    {
        var (metadata, tree) = CEmitter.HostedTree(program, source, token);
        string work = Directory.CreateTempSubdirectory("arcticc-hosted-").FullName;
        string staged = Path.Combine(work, OperatingSystem.IsWindows() ? "program.exe" : "program");
        try
        {
            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var runtime = SelfHostCommand.OpenRuntime(
                    (features & (StandardFeatures.Http | StandardFeatures.Crypto)) != 0);
                runtime.CopyTo(file);
                long payload = file.Position;
                file.Write(metadata);
                long blocks = file.Position;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(CompilerTimeout);
                try
                {
                    int exit = SelfHostCommand.Lower(tree, file, timeout.Token, out string diagnostic);
                    if (exit != 0)
                        throw new NativeCompilationException($"Hosted compiler exited with {exit}. {diagnostic}");
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw new NativeCompilationException("The hosted compiler timed out.");
                }
                long length = file.Position - payload;
                if (length > uint.MaxValue || file.Position - blocks < 24 || (file.Position - blocks) % 4 != 0)
                    throw new NativeCompilationException("Invalid hosted compiler output size.");
                Span<byte> size = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)length);
                file.Write(size);
                file.Write("ACBC0001"u8);
            }
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(staged, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
            VerifyExecutable(staged, NativeArchitecture.X64);
            Publish(staged, destination, directory, executable: true, overwrite, token);
        }
        finally
        {
            DeleteTemporaryFile(staged);
            try { Directory.Delete(work); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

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
