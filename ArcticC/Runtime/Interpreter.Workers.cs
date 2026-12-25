using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    // Only the entry thread owns this table. Worker interpreters have fresh
    // scopes, their own module cache and no reference to the parent's jobs.
    private sealed class WorkerGroup(Scope global, Interpreter owner) : IDisposable
    {
        private readonly Dictionary<int, Task<object?>> jobs = [];
        private CancellationTokenSource? stop;
        private int lastId;

        public object? Invoke(string operation, object?[] args, SourceSpan span)
        {
            if (operation == "async.spawn")
            {
                StandardArity(operation, args, 2, span);
                string name = StandardString(args[0], operation, span);
                object? argument = Scalar(args[1], span);
                if (jobs.Count >= 32 || lastId == int.MaxValue)
                    throw new LanguageException(span, "Worker limit reached. Join outstanding jobs first.");

                Scope snapshot = global.CopyDeclarations();
                if (snapshot.FindCallable(name) is not Function function ||
                    function.Declaration.Parameters.Count != 1)
                    throw new LanguageException(span, "Expected a top-level worker function with one parameter.");

                stop ??= CancellationTokenSource.CreateLinkedTokenSource(owner.executionCancellation);
                var worker = new Interpreter(owner.output, TextReader.Null, owner.error, [], stop.Token);
                int id = ++lastId;
                jobs.Add(id, Task.Factory.StartNew(() =>
                {
                    object? value = worker.CallCallable(name, [new LiteralExpression(argument, span)], [],
                        span, function, snapshot, callDepth: 0, depth: 0);
                    return Scalar(value, span);
                }, stop.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default));
                return (decimal)id;
            }

            StandardArity(operation, args, 1, span);
            int handle = StandardInteger(args[0], operation, 1, int.MaxValue, span);
            if (!jobs.TryGetValue(handle, out var job))
                throw new LanguageException(span, "Unknown or already joined worker.");
            if (operation == "async.isDone")
                return job.IsCompleted;
            jobs.Remove(handle);
            return job.GetAwaiter().GetResult();
        }

        private static object? Scalar(object? value, SourceSpan span) =>
            value is null or decimal or bool or string or char
                ? value
                : throw new LanguageException(span, "Worker arguments and results must be scalar values.");

        public void Drain()
        {
            if (jobs.Count == 0)
                return;
            var pending = jobs.Values.ToList();
            while (pending.Count != 0)
            {
                var completed = Task.WhenAny(pending).GetAwaiter().GetResult();
                completed.GetAwaiter().GetResult();
                pending.Remove(completed);
            }
            jobs.Clear();
        }

        public void Dispose()
        {
            if (stop == null)
                return;
            // On a program error stop outstanding workers, then preserve the
            // original diagnostic even if another worker also faulted.
            stop.Cancel();
            foreach (var job in jobs.Values)
            {
                try { job.GetAwaiter().GetResult(); }
                catch (Exception) when (job.IsFaulted || job.IsCanceled) { }
            }
            stop.Dispose();
        }
    }
}
