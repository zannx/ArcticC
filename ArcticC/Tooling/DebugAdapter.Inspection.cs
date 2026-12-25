using System.Text.Json;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed partial class DebugAdapter
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, HashSet<int>> locations = new(Paths);
    private readonly Dictionary<string, HashSet<int>> breakpoints = new(Paths);
    private readonly Dictionary<int, Func<IReadOnlyList<DebugVariable>>> references = [];
    private IReadOnlyList<DebugFrame> frames = [];
    private int stoppedDepth;
    private int firstFrameId;
    private int nextHandle = 1;

    private object SetBreakpoints(JsonElement args)
    {
        string path = Path.GetFullPath(Text(Property(args, "source"), "path"));
        var lines = new HashSet<int>();
        var results = new List<object>();
        locations.TryGetValue(path, out var executable);
        if (Property(args, "breakpoints") is { ValueKind: JsonValueKind.Array } points)
        {
            foreach (var point in points.EnumerateArray())
            {
                int line = Number(point, "line");
                if (point.TryGetProperty("condition", out _) || point.TryGetProperty("hitCondition", out _) ||
                    point.TryGetProperty("logMessage", out _))
                    results.Add(new { verified = false, line, message = "Only unconditional line breakpoints are supported." });
                else if (executable?.Contains(line + lineOffset) == true)
                {
                    lines.Add(line + lineOffset);
                    results.Add(new { verified = true, line });
                }
                else
                    results.Add(new { verified = false, line, message = "No executable ArcticC statement on this line." });
            }
        }
        // DAP sends the complete replacement set for this source, including removals.
        breakpoints[path] = lines;
        return new { breakpoints = results };
    }

    public void BeforeStatement(SourceSpan span, int depth, Func<IReadOnlyList<DebugFrame>> getStack)
    {
        lock (gate)
        {
            cancellation.Token.ThrowIfCancellationRequested();
            string? reason = pendingStop;
            if (breakpoints.TryGetValue(span.FilePath!, out var lines) && lines.Contains(span.Line))
                reason = "breakpoint";
            else if (reason is null && depth <= stepDepth)
                reason = "step";
            if (reason is null) return;

            pendingStop = null;
            stoppedDepth = depth;
            frames = getStack();
            firstFrameId = nextHandle;
            nextHandle += frames.Count;
            state = State.Paused;
            Event("stopped", new { reason, threadId = 1, allThreadsStopped = true });
            while (state == State.Paused)
                Monitor.Wait(gate);
            cancellation.Token.ThrowIfCancellationRequested();
        }
    }

    private object StackTrace(JsonElement args)
    {
        int start = Math.Clamp(Number(args, "startFrame"), 0, frames.Count);
        int levels = Number(args, "levels");
        return new
        {
            totalFrames = frames.Count,
            stackFrames = frames.Skip(start).Take(levels > 0 ? levels : frames.Count)
                .Select((frame, i) => new
                {
                    id = firstFrameId + start + i,
                    name = frame.Name,
                    source = new { name = Path.GetFileName(frame.Span.FilePath), path = frame.Span.FilePath },
                    line = frame.Span.Line - lineOffset,
                    column = frame.Span.Column - columnOffset
                })
        };
    }

    private DebugFrame Frame(JsonElement args)
    {
        int index = Number(args, "frameId", firstFrameId) - firstFrameId;
        if ((uint)index >= frames.Count)
            throw new ArgumentException("This stack frame is no longer available.");
        return frames[index];
    }

    private int Reference(Func<IReadOnlyList<DebugVariable>>? getChildren)
    {
        if (getChildren is null) return 0;
        references.Add(nextHandle, getChildren);
        return nextHandle++;
    }

    private object Scopes(DebugFrame frame)
    {
        var scopes = new List<object>
        {
            new { name = "Locals", variablesReference = Reference(() => frame.Locals), expensive = false }
        };
        if (frame.Globals.Count > 0)
            scopes.Add(new { name = "Globals", variablesReference = Reference(() => frame.Globals), expensive = false });
        return new { scopes };
    }

    private object Variables(JsonElement args)
    {
        if (!references.TryGetValue(Number(args, "variablesReference"), out var read))
            throw new ArgumentException("This variable is no longer available.");
        int count = Number(args, "count");
        return new
        {
            variables = read().Skip(Number(args, "start")).Take(count > 0 ? count : int.MaxValue)
                .Select(v => new { v.Name, v.Type, v.Value, variablesReference = Reference(v.Children) })
        };
    }

    private object Evaluate(JsonElement args)
    {
        // Hover and watch are read-only. Never execute source supplied by the editor.
        string name = Text(args, "expression").Trim();
        DebugFrame frame = Frame(args);
        var variable = frame.Locals.Concat(frame.Globals).FirstOrDefault(v => v.Name == name)
            ?? throw new ArgumentException("Enter a variable name visible in the selected frame.");
        return new { result = variable.Value, variable.Type, variablesReference = Reference(variable.Children) };
    }
}
