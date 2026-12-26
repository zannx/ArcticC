using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    private const string WorkerProgram = """
        import "std:async" as tasks;
        func identity(x) { return x; }
        func plus(x) { return x + 1; }
        type Box { text; }
        func work(x) {
            assert(len(args()) == 0);
            assert(readLine() == null);
            values = list();
            for (i = 0; i < 2000; i = i + 1) {
                push(values, Box(x + "!"));
            }
            return values[plus(10)].text;
        }
        func capture(x) { return secret; }
        func wrong() { return null; }
        func mutable(x) { return [x]; }
        func finish(x) { print(x); }
        secret = "private";
        mode = args()[0];
        if (mode == "missing") { tasks.spawn("unknown", 1); }
        if (mode == "wrong") { tasks.spawn("wrong", 1); }
        if (mode == "capture") { tasks.join(tasks.spawn("capture", 1)); }
        if (mode == "input") { tasks.spawn("identity", []); }
        if (mode == "output") { tasks.join(tasks.spawn("mutable", 1)); }
        if (mode == "stale") {
            old = tasks.spawn("identity", 1);
            tasks.join(old);
            nextJob = tasks.spawn("identity", 2);
            tasks.isDone(old);
        }
        if (mode == "limit") {
            for (i = 0; i < 33; i = i + 1) { tasks.spawn("identity", i); }
        }
        if (mode == "failure") { tasks.spawn("capture", 1); }
        if (mode == "ok") {
            assert(tasks.waitAnyJob([]) == -1);
            assert(len(tasks.joinAll([])) == 0);
            jobs = list();
            for (i = 0; i < 6; i = i + 1) {
                push(jobs, tasks.spawn("work", "Ž" + "ivjo"));
            }
            first = tasks.waitAnyJob(jobs);
            assert(tasks.isDone(jobs[first]));
            results = tasks.joinAll(jobs);
            assert(len(results) == 6);
            for (item : results) { assert(item == "Živjo!"); }
            assert(tasks.join(tasks.spawn("identity", null)) == null);
            assert(tasks.join(tasks.spawn("identity", true)));
            assert(tasks.join(tasks.spawn("identity", 'x')) == 'x');
            for (i = 0; i < 40; i = i + 1) {
                assert(tasks.join(tasks.spawn("identity", i + 0.25)) == i + 0.25);
            }
            print("ok");
            tasks.spawn("finish", "!");
        }
        """;

    private static readonly (string Mode, string? Message)[] WorkerCases =
    [
        ("ok", null),
        ("missing", "top-level worker function"),
        ("wrong", "top-level worker function"),
        ("capture", "Unknown variable 'secret'"),
        ("input", "scalar values"),
        ("output", "scalar values"),
        ("stale", "already joined worker"),
        ("limit", "Worker limit reached"),
        ("failure", "Unknown variable 'secret'")
    ];

    [Fact]
    public void InterpreterWorkerIsolationAndLifetime()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("workers.arcticc", WorkerProgram);
        foreach (var (mode, expected) in WorkerCases)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("private");
            int status = Program.Run(["run", source, "--", mode], input, output, error);
            CheckWorkerResult(status, output.ToString(), error.ToString(), expected);
            Assert.Equal("private", input.ReadToEnd());
        }
    }

    [WithTestGcc]
    public async Task NativeWorkerIsolationAndLifetime()
    {
        using var scratch = new ScratchDirectory();
        // Only "ok" spawns workers that try to read stdin. Verify the parent
        // still receives the sentinel after joining them. Short-lived error
        // cases can exit before a pipe write, so send just EOF to those.
        string source = scratch.Write("workers.arcticc", WorkerProgram +
            "\nif (mode == \"ok\") { assert(readLine() == \"private\"); }\n");
        string target = Path.Combine(scratch.Path, "workers.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var compile = Compile("--gcc", gcc, source, "-o", target);
        Assert.True(compile.ExitCode == 0, compile.Error);
        foreach (var (mode, expected) in WorkerCases)
        {
            var run = await RunNative(target, scratch.Path, mode == "ok" ? "private" : "", mode);
            CheckWorkerResult(run.ExitCode, run.Output, run.Error, expected);
        }
    }

    private static void CheckWorkerResult(int status, string output, string error, string? expected)
    {
        if (expected is null)
        {
            Assert.True(status == 0, error);
            Assert.Equal("ok!", output);
        }
        else
        {
            Assert.Equal(1, status);
            Assert.Contains(expected, error);
        }
    }

    [Fact]
    public void InterpreterObservesWorkerFailureWhileAnEarlierJobIsStillRunning()
    {
        var program = Parser.Parse(Lexer.Tokenize("""
            import "std:async" as tasks;
            func slow(x) { sleep(60000); }
            func fail(x) { assert(false); }
            tasks.spawn("slow", 1);
            tasks.spawn("fail", 2);
            """));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var interpreter = new Interpreter(TextWriter.Null, TextReader.Null, TextWriter.Null, [], timeout.Token);
        var failure = Assert.Throws<LanguageException>(() => interpreter.Execute(program));
        Assert.Contains("Assertion failed", failure.Message);
        Assert.False(timeout.IsCancellationRequested);
    }

    [Fact]
    public void InterpreterRunsUserFunctionsOnIndependentThreads()
    {
        var program = Parser.Parse(Lexer.Tokenize("""
            import "std:async" as tasks;
            func report(x) { print(x); }
            tasks.spawn("report", "first");
            tasks.spawn("report", "second");
            """));
        using var output = new ThreadRecordingWriter();
        new Interpreter(output).Execute(program);
        Assert.Equal(2, output.Threads.Count);
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, output.Threads);
    }

    private sealed class ThreadRecordingWriter : StringWriter
    {
        public HashSet<int> Threads { get; } = [];
        public override void Write(string? value) => Threads.Add(Environment.CurrentManagedThreadId);
    }
}
