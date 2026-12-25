using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class InterpreterDebuggerTests
{
    [Fact]
    public void HeadersStopOncePerIterationAndOnlyExposeActiveBindings()
    {
        var trace = Trace("""
            n = 0;
            for (local i = 0; i < 2; i = i + 1) {
                n = n + i;
            }
            for (item : [7, 8]) {
                n = n + item;
            }
            print(n);
            """);
        Assert.Equal(new[] { 1, 2, 3, 2, 3, 2, 5, 6, 5, 6, 5, 8 },
            trace.Select(frame => frame.Span.Line));
        Assert.Equal(new[] { "0", "1" }, ValuesAt(3, "i"));
        Assert.Equal(new[] { "7", "8" }, ValuesAt(6, "item"));
        Assert.All(trace.SelectMany(frame => frame.Locals), local => Assert.DoesNotContain('$', local.Name));
        Assert.Equal("16", Assert.Single(trace[^1].Locals).Value);

        IEnumerable<string> ValuesAt(int line, string name) =>
            trace.Where(frame => frame.Span.Line == line)
                .Select(frame => frame.Locals.Single(variable => variable.Name == name).Value);
    }

    [Fact]
    public void RestoresShadowedVariablesAndStopsBeforeAssignments()
    {
        var trace = Trace("""
            local count = 10;
            func show(n) {
                local x = n;
                {
                    local x = x + count;
                    print(x);
                }
                print(x);
            }
            show(2);
            """);
        Assert.Equal(new[] { 1, 10, 3, 5, 6, 8 }, trace.Select(frame => frame.Span.Line));
        Assert.Empty(trace[0].Locals);
        Assert.Equal("show", trace[2].Name);
        Assert.Equal("n", Assert.Single(trace[2].Locals).Name);
        Assert.Equal("10", Assert.Single(trace[2].Globals).Value);
        Assert.Equal(new[] { "2", "12", "2" }, trace.Skip(3).Select(frame =>
            frame.Locals.Single(local => local.Name == "x").Value));
    }

    [Fact]
    public void ExpandsNestedValuesWithoutRecursingThroughCycles()
    {
        Trace("""
            type Box { name; }
            d = dict();
            d["items"] = [Box("šola"), d];
            print(d);
            """, frame =>
            {
                if (frame.Span.Line != 4) return;
                var entry = Assert.Single(Assert.Single(frame.Locals).Children!());
                Assert.Equal("items", entry.Name);
                var items = entry.Children!();
                var field = Assert.Single(items[0].Children!());
                Assert.Equal("name", field.Name);
                Assert.Equal("\"šola\"", field.Value);
                Assert.Equal("<cycle>", items[1].Value);
                Assert.Null(items[1].Children);
            });
    }

    [Fact]
    public void WorkerAndBundledModuleCodeDoNotInterruptTheMainThread()
    {
        var trace = Trace("""
            import "std:async" as tasks;
            func work(x) {
                return x + 1;
            }
            id = tasks.spawn("work", 4);
            assert(tasks.join(id) == 5);
            """);
        Assert.Equal(new[] { 5, 6 }, trace.Select(frame => frame.Span.Line));
    }

    private static List<DebugFrame> Trace(string source, Action<DebugFrame>? inspect = null)
    {
        var program = Parser.Parse(Lexer.Tokenize(source, "test.arcticc"));
        var observer = new Observer(inspect);
        new Interpreter.DebugProgram(program, "test.arcticc", observer).Execute(new Interpreter(TextWriter.Null));
        return observer.Trace;
    }

    private sealed class Observer(Action<DebugFrame>? inspect) : IInterpreterDebugger
    {
        public List<DebugFrame> Trace { get; } = [];

        public void BeforeStatement(SourceSpan span, int depth, Func<IReadOnlyList<DebugFrame>> getStack)
        {
            var stack = getStack();
            Assert.Equal(depth + 1, stack.Count);
            Assert.Equal(span, stack[0].Span);
            Assert.Equal("test.arcticc", span.FilePath);
            // Materialize the variables before the interpreter resumes.
            _ = stack[0].Locals;
            _ = stack[0].Globals;
            inspect?.Invoke(stack[0]);
            Trace.Add(stack[0]);
        }
    }
}
