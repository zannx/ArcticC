using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal static class SafeRun
{
    internal const int OutputLimit = 1024 * 1024;
    private const string Ready = "ArcticC supervised run 1";
    private sealed record Options(string Entry, bool Check, bool Write, bool Network, ExecutionLimits Limits);

    private static Options Parse(string[] command)
    {
        bool check = command.Length > 0 && command[0].Equals("check", StringComparison.OrdinalIgnoreCase);
        if (!check && (command.Length == 0 || !command[0].Equals("run", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Expected run or check.");
        string? path = null;
        HashSet<string> flags = new(StringComparer.Ordinal);
        ExecutionLimits limits = new();
        for (int i = 1; i < command.Length; ++i)
        {
            string flag = command[i];
            if (!flag.StartsWith('-') && path is null && flag.Length != 0) { path = flag; continue; }
            if (!flags.Add(flag)) throw new ArgumentException($"Duplicate option '{flag}'.");
            int Number(int min, int max)
            {
                if (++i >= command.Length || !int.TryParse(command[i], NumberStyles.None, CultureInfo.InvariantCulture,
                        out int n) || n < min || n > max)
                    throw new ArgumentException($"{flag} requires an integer from {min} to {max}.");
                return n;
            }
            limits = flag switch
            {
                "--safe" or "--allow-write" or "--allow-network" => limits,
                "--memory-mb" => limits with { MemoryMiB = Number(128, 1024) },
                "--timeout" => limits with { TimeoutSeconds = Number(1, 300) },
                "--cpu-seconds" => limits with { CpuSeconds = Number(1, 300) },
                _ => throw new ArgumentException($"Unexpected safe mode argument '{flag}'.")
            };
        }
        if (!flags.Contains("--safe") || path is null)
            throw new ArgumentException("Expected run|check --safe <file|directory>.");
        return new(path, check, flags.Contains("--allow-write"), flags.Contains("--allow-network"), limits);
    }

    internal static int Launch(string[] command, string[] arguments, TextReader input, TextWriter output, TextWriter error)
    {
        try
        {
            Options options = Parse(command);
            if (options.Check && arguments.Length != 0) throw new ArgumentException("check takes no program arguments.");
            string executable = Environment.ProcessPath ?? throw new IOException("Cannot locate ArcticC.");
            bool framework = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
            if (!framework && System.Reflection.Assembly.GetEntryAssembly() != typeof(Program).Assembly)
            {
                executable = "dotnet";
                framework = true;
            }
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (framework) start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--safe-worker");
            foreach (string part in command) start.ArgumentList.Add(part);
            start.ArgumentList.Add("--");
            foreach (string part in arguments) start.ArgumentList.Add(part);
            options.Limits.Configure(start);
            using var worker = Process.Start(start) ?? throw new IOException("Cannot start the safe worker.");
            using var budget = new ExecutionBudget(worker, options.Limits);
            int total = 0;
            async Task Drain(StreamReader stream, TextWriter target)
            {
                char[] buffer = new char[4096];
                int n;
                while ((n = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    if (Interlocked.Add(ref total, n) > OutputLimit)
                    {
                        budget.Stop("Output limit exceeded.");
                        continue;
                    }
                    // Never forward terminal escape commands from a restricted
                    // program, including text from a path in a diagnostic.
                    for (int i = 0; i < n; i++)
                        if (char.IsControl(buffer[i]) && buffer[i] is not ('\t' or '\r' or '\n'))
                            buffer[i] = '\uFFFD';
                    target.Write(buffer, 0, n);
                    target.Flush();
                }
            }

            try
            {
                var stdout = Drain(worker.StandardOutput, output);
                var stderr = Drain(worker.StandardError, error);
                StreamWriter pipe = worker.StandardInput;
                pipe.AutoFlush = true;
                pipe.WriteLine(Ready);
                // Console reads may block indefinitely. Never delay process shutdown for stdin.
                if (options.Check) pipe.Close();
                else _ = Task.Run(() =>
                {
                    try
                    {
                        char[] buffer = new char[4096];
                        int length;
                        while (!worker.HasExited && (length = input.Read(buffer, 0, buffer.Length)) > 0)
                            pipe.Write(buffer, 0, length);
                        pipe.Close();
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
                });
                Task.WhenAll(stdout, stderr, worker.WaitForExitAsync()).GetAwaiter().GetResult();
                if (budget.Failure is { } failure) { error.WriteLine(failure); return 124; }
                if (worker.ExitCode is 0 or 1 or 2) return worker.ExitCode;
                error.WriteLine($"Safe worker stopped unexpectedly or reached a system resource limit ({worker.ExitCode}).");
                return 124;
            }
            finally
            {
                if (!worker.HasExited) budget.Stop("Run cancelled.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or ArgumentException or
            InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            error.WriteLine($"Safe run failed: {ex.Message}");
            return 2;
        }
    }

    internal static int Worker(string[] args)
    {
        Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
        if (Console.In.ReadLine() != Ready) return 2;
        try
        {
            int split = Array.IndexOf(args, "--");
            if (split < 0) return 2;
            Options options = Parse(args[..split]);
            return WindowsRestrictions.Run(options.Write && !options.Check, () =>
            {
                (string root, string path) = SafeExecutionPolicy.ResolveEntry(options.Entry,
                    new SourceSpan(1, 1) { FilePath = options.Entry });
                using var scope = SafeExecutionPolicy.Enter(root, options.Write, options.Network);
                LinuxRestrictions.Apply(root, options.Write && !options.Check, options.Network && !options.Check);
                string source = SafeExecutionPolicy.ReadSource(path, new SourceSpan(1, 1) { FilePath = path });
                Execute(source, path, Console.In, Console.Out, Console.Error, args[(split + 1)..], options.Check);
                if (options.Check)
                    Console.Out.WriteLine($"Safe preflight OK. Root: {root}. Write: {options.Write}. Network: {options.Network}. Dynamic accesses are checked at runtime.");
                return 0;
            });
        }
        catch (LanguageException ex)
        {
            Console.Error.WriteLine($"{ex.Span.FilePath}:{ex.Span.Line}:{ex.Span.Column}: {ex.Message}");
            return 1;
        }
        catch (OutOfMemoryException) { Console.Error.WriteLine("Memory limit exceeded."); return 124; }
        catch (Exception ex) { Console.Error.WriteLine($"Safe run failed: {ex.Message}"); return 2; }
    }

    internal static void Execute(string source, string path, TextReader input, TextWriter output, TextWriter error,
        IReadOnlyList<string> args, bool checkOnly = false)
    {
        if (SafeExecutionPolicy.ProjectRoot is null) throw new InvalidOperationException("Missing project boundary.");
        path = SafeExecutionPolicy.ResolvePath(path, new SourceSpan(1, 1));
        if (Encoding.UTF8.GetByteCount(source) > 4 * 1024 * 1024)
            throw new LanguageException(new(1, 1), "Source exceeds 4 MiB.");
        var program = Parser.Parse(Lexer.Tokenize(source, path));
        var expanded = ModuleLoader.Expand(program, path);
        SemanticCheck.ValidateTypes(expanded, false, default);
        SemanticCheck.Validate(expanded, false, default);
        Inspect(expanded, new(StringComparer.Ordinal));
        if (!checkOnly) new Interpreter(output, input, error, args).ExecuteExpanded(expanded);
    }

    // Reject visible effects before the first statement. Dynamic dispatch, paths and
    // arguments are always checked again by the interpreter at the actual operation.
    private static void Inspect(IReadOnlyList<Statement> body, HashSet<string> seen)
    {
        const string prefix = "library:std:";
        Dictionary<string, string> libraries = new(StringComparer.Ordinal);
        foreach (var module in body.OfType<ModuleStatement>())
        {
            if (module.Key.StartsWith(prefix, StringComparison.Ordinal))
                libraries[module.Alias] = module.Key[prefix.Length..];
            else if (seen.Add(module.Key)) Inspect(module.Statements, seen);
        }
        foreach (Statement statement in SourceNavigation.WalkAll(body, default))
        {
            if (statement.Span.FilePath?.StartsWith("std:", StringComparison.Ordinal) == true) continue;
            foreach (Expression expr in SourceNavigation.WalkExpressions(statement, default))
            {
                string operation;
                IReadOnlyList<Expression> args;
                if (expr is MemberCallExpression { Target: NameExpression alias } call &&
                    libraries.TryGetValue(alias.Name, out var library))
                {
                    operation = library + "." + call.Name;
                    if (operation is "web.serve" or "web.serveReport" or "web.serveJson") operation = "http.serve";
                    args = call.Arguments;
                }
                else if (expr is CallExpression raw)
                {
                    operation = raw.Name;
                    args = raw.Arguments;
                    if (operation == "__stdlib" && args.FirstOrDefault() is LiteralExpression { Value: string name })
                    {
                        operation = name;
                        args = [];
                    }
                }
                else continue;
                SafeExecutionPolicy.DemandOperation(operation, expr.Span);
                if ((operation.StartsWith("fs.", StringComparison.Ordinal) || operation is "__fs_readText" or "__fs_writeText")
                    && args.FirstOrDefault() is LiteralExpression { Value: string path })
                    SafeExecutionPolicy.ResolvePath(path, expr.Span);
            }
        }
    }
}
