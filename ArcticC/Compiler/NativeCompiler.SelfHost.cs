using System.Buffers.Binary;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

internal enum CompilerBackend { Auto, Self, Gcc, Aot, Bytecode }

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
            // Only propagate bounds across straight-line code and counted loops.
            // A branch, closure or imported function could change a binding.
            var bounds = new Dictionary<string, IntegerBounds>(StringComparer.Ordinal);
            HashSet<Statement>? topLevel = body.All(IsSimpleStatement)
                ? new(body, ReferenceEqualityComparer.Instance) : null;
            foreach (Statement statement in SourceNavigation.WalkAll(body, token))
            {
                if (topLevel != null && statement is ForStatement loop && !BoundLoop(loop, bounds, token))
                {
                    bounds.Clear();
                    topLevel = null;
                }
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
                        case BinaryExpression { Operator: "+" or "-" or "*" } arithmetic
                            when !IsStringAddition(arithmetic) && BoundInteger(arithmetic, bounds) == null:
                            return "wide arithmetic";
                        case IndexExpression or CallExpression { Name: "assert" or "push" or "pop" }:
                            return "checked runtime operation";
                        case CallExpression { Name: "textBytes" or "readSource" or "writeImage" or "argsUnits"
                            or "openInput" or "createOutput" or "panic" or "__byteAt" or "__strLen" or "__fromBytes" }:
                            return "compiler-internal name in program";
                    }
                }
                if (statement is AssignmentStatement assignment && topLevel?.Contains(statement) == true)
                {
                    if (BoundInteger(assignment.Value, bounds) is { } value)
                        bounds[assignment.Name] = value;
                    else
                        bounds.Remove(assignment.Name);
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

    private static bool IsSimpleStatement(Statement statement) =>
        statement is AssignmentStatement or ExpressionStatement ||
        statement is ForStatement { Initializer: AssignmentStatement, Increment: AssignmentStatement } loop &&
        loop.Body.Statements.All(s => s is AssignmentStatement or ExpressionStatement);

    private static bool IsStringAddition(BinaryExpression expression) =>
        expression.Operator == "+" && (expression.IsInterpolation ||
            expression.Left is LiteralExpression { Value: string } ||
            expression.Right is LiteralExpression { Value: string });

    // Keep every intermediate within int32. Operations on two such endpoints
    // always fit in a long, including multiplication and unary negation.
    private readonly record struct IntegerBounds(long Min, long Max)
    {
        public IntegerBounds? Narrow() => Min >= int.MinValue && Max <= int.MaxValue ? this : null;
    }

    private static IntegerBounds? BoundInteger(Expression expression, Dictionary<string, IntegerBounds> bounds,
        int depth = 0)
    {
        if (depth > 80) // Direct compiler's expression height limit.
            return null;
        switch (expression)
        {
            case LiteralExpression { Value: decimal n } literal when LiteralReason(literal) == null:
                return new((long)n, (long)n);
            case NameExpression name when bounds.TryGetValue(name.Name, out var value):
                return value;
            case UnaryExpression { Operator: "-" } unary when BoundInteger(unary.Operand, bounds, depth + 1) is { } x:
                return new IntegerBounds(-x.Max, -x.Min).Narrow();
            case BinaryExpression { Operator: "+" or "-" or "*" } binary
                when BoundInteger(binary.Left, bounds, depth + 1) is { } a &&
                    BoundInteger(binary.Right, bounds, depth + 1) is { } b:
                if (binary.Operator == "+")
                    return new IntegerBounds(a.Min + b.Min, a.Max + b.Max).Narrow();
                if (binary.Operator == "-")
                    return new IntegerBounds(a.Min - b.Max, a.Max - b.Min).Narrow();
                long p = a.Min * b.Min, q = a.Min * b.Max, r = a.Max * b.Min, s = a.Max * b.Max;
                return new IntegerBounds(Math.Min(Math.Min(p, q), Math.Min(r, s)),
                    Math.Max(Math.Max(p, q), Math.Max(r, s))).Narrow();
            default:
                return null;
        }
    }

    // A unit-step loop may update independent sums once per iteration. Remove
    // every assigned name before bounding the limit or any term. In particular
    // x = x + x must never use x's pre-loop value as a bound for later terms.
    private static bool BoundLoop(ForStatement loop, Dictionary<string, IntegerBounds> bounds, CancellationToken token)
    {
        if (loop.Initializer is not AssignmentStatement start ||
            loop.Condition is not BinaryExpression { Left: NameExpression index, Operator: "<" or "<=" } test ||
            loop.Increment is not AssignmentStatement { Value: BinaryExpression
                { Left: NameExpression counter, Operator: "+", Right: LiteralExpression { Value: 1m } } } step ||
            index.Name != start.Name || step.Name != start.Name || counter.Name != start.Name ||
            BoundInteger(start.Value, bounds) is not { } first)
            return false;
        bounds.Remove(start.Name);
        var sums = new Dictionary<string, IntegerBounds>(StringComparer.Ordinal);
        foreach (var write in loop.Body.Statements.OfType<AssignmentStatement>())
        {
            token.ThrowIfCancellationRequested();
            if (!bounds.Remove(write.Name, out var initial))
                return false;
            sums.Add(write.Name, initial);
        }
        if (BoundInteger(test.Right, bounds) is not { } limit)
            return false;
        long end = Math.Max(first.Max, limit.Max + (test.Operator == "<=" ? 1 : 0));
        if (end > int.MaxValue)
            return false;
        bounds[start.Name] = new(first.Min, end);
        long iterations = end - first.Min;
        foreach (var write in loop.Body.Statements.OfType<AssignmentStatement>())
        {
            token.ThrowIfCancellationRequested();
            if (write.Value is not BinaryExpression { Left: NameExpression sum, Operator: "+" or "-" } update ||
                sum.Name != write.Name || BoundInteger(update.Right, bounds) is not { } term)
                return false;
            long min = update.Operator == "+" ? term.Min : -term.Max;
            long max = update.Operator == "+" ? term.Max : -term.Min;
            IntegerBounds initial = sums[write.Name];
            var range = new IntegerBounds(initial.Min + iterations * Math.Min(min, 0),
                initial.Max + iterations * Math.Max(max, 0));
            if (range.Narrow() == null)
                return false;
            sums[write.Name] = range;
        }
        foreach (var (name, range) in sums)
            bounds[name] = range;
        return true;
    }

    private static bool CompileHosted(IReadOnlyList<Statement> program, string source, string destination,
        string directory, bool overwrite, StandardFeatures features, CancellationToken token,
        bool incremental, bool debug, Action<string>? report, CompilerBackend backend)
    {
        List<int>? starts = incremental ? [] : null;
        var (metadata, tree, layout) = CEmitter.HostedTree(program, source, token, starts);
        string work = Directory.CreateTempSubdirectory("arcticc-hosted-").FullName;
        string staged = Path.Combine(work, OperatingSystem.IsWindows() ? "program.exe" : "program");
        bool native;
        try
        {
            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var runtime = SelfHostCommand.OpenRuntime(
                    (features & (StandardFeatures.Http | StandardFeatures.Crypto)) != 0);
                using var lowered = new MemoryStream();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(CompilerTimeout);
                try
                {
                    if (starts is null) LowerTree(tree, lowered, timeout.Token);
                    else LowerIncrementally(source, tree, starts, lowered, timeout.Token, report);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw new NativeCompilationException("The hosted compiler timed out.");
                }
                if (lowered.Length < 24 || lowered.Length % 4 != 0)
                    throw new NativeCompilationException("Invalid hosted compiler output size.");
                var image = new byte[checked((int)runtime.Length)];
                runtime.ReadExactly(image);
                byte[]? descriptors = null;
                native = backend != CompilerBackend.Bytecode && X64.Emit(image,
                    lowered.GetBuffer().AsSpan(0, (int)lowered.Length), layout, debug, token, out descriptors);
                if (!native && backend == CompilerBackend.Aot)
                    throw new NativeCompilationException("The x64 runtime lacks an AOT section or the program exceeds its capacity.");
                file.Write(image);
                file.Write(metadata);
                if (native) file.Write(descriptors!);
                else lowered.WriteTo(file);
                long length = file.Position - image.Length;
                Span<byte> size = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)length);
                file.Write(size);
                if (native) file.Write(debug ? "AC64A00D"u8 : "AC64A001"u8);
                else file.Write(debug ? "ACBC000D"u8 : "ACBC0001"u8);
            }
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(staged, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
            VerifyExecutable(staged, NativeArchitecture.X64);
            Publish(staged, destination, directory, executable: true, overwrite, token);
            return native;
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
