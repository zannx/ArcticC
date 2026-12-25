using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

// Imports are read from syntax, never by running module initializers. Standard
// libraries are leaves. Keep the failing edge so the editor can show cycles.
internal sealed class ModuleGraph
{
    internal sealed record Node(int Id, string Name, string? File, string Kind);
    internal sealed record Edge(int From, int To, string? Alias, int Line, bool Cycle);
    internal sealed record Issue(int Node, int Line, string Message);
    internal List<Node> Nodes { get; } = [];
    internal List<Edge> Edges { get; } = [];
    internal List<Issue> Issues { get; } = [];

    internal static ModuleGraph Read(string path, IReadOnlyDictionary<string, string>? buffers = null,
        CancellationToken cancellation = default)
    {
        string entry = Path.GetFullPath(ProjectWorkspace.ResolveEntry(path));
        string root = Path.GetDirectoryName(entry)!;
        var graph = new ModuleGraph();
        var paths = new Dictionary<string, int>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var libraries = new Dictionary<string, int>(StringComparer.Ordinal);
        var active = new HashSet<int>();

        int Add(string name, string? file, string kind)
        {
            int id = graph.Nodes.Count;
            graph.Nodes.Add(new(id, name, file, kind));
            return id;
        }

        int FileNode(string file)
        {
            string label = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            int id = Add(label, file, paths.Count == 0 ? "entry" : "source");
            paths.Add(file, id);
            return id;
        }

        void Visit(int id)
        {
            cancellation.ThrowIfCancellationRequested();
            string file = graph.Nodes[id].File!;
            if (active.Count > 64)
            {
                graph.Issues.Add(new(id, 1, "Maximum import depth of 64 exceeded."));
                return;
            }

            IReadOnlyList<Statement> statements;
            try
            {
                string source = buffers?.TryGetValue(file, out string? text) == true ? text : File.ReadAllText(file);
                statements = Parser.Parse(Lexer.Tokenize(source, file));
            }
            catch (Exception ex) when (ex is LanguageException or IOException or UnauthorizedAccessException)
            {
                graph.Issues.Add(new(id, ex is LanguageException e ? e.Span.Line : 1, ex.Message));
                return;
            }

            active.Add(id);
            foreach (ImportStatement import in statements.OfType<ImportStatement>())
            {
                cancellation.ThrowIfCancellationRequested();
                int target;
                bool visit = false;
                try
                {
                    bool builtin = FreestandingEmitter.IsTargetLibrary(import.Path) || import.Path == "std:process";
                    string? resolved = builtin ? null : ModuleLoader.ResolveImportFile(import, file);
                    if (resolved is null)
                    {
                        if (!libraries.TryGetValue(import.Path, out target))
                            libraries.Add(import.Path, target = Add(import.Path, null, "standard"));
                    }
                    else if (!paths.TryGetValue(resolved, out target))
                    {
                        target = FileNode(resolved);
                        visit = true;
                    }
                }
                catch (LanguageException ex)
                {
                    graph.Issues.Add(new(id, import.Span.Line, ex.Message));
                    target = Add(import.Path, null, "unresolved");
                }
                bool cycle = active.Contains(target);
                graph.Edges.Add(new(id, target, import.Alias, import.Span.Line, cycle));
                if (cycle)
                    graph.Issues.Add(new(id, import.Span.Line, $"Circular import of '{graph.Nodes[target].Name}'."));
                if (visit)
                    Visit(target);
            }
            active.Remove(id);
        }

        Visit(FileNode(entry));
        return graph;
    }

    // Longest path in the DAG after excluding back edges. Shared dependencies
    // have a single box, even if a shallower path was discovered first.
    internal (int Column, int Row)[] Layout()
    {
        var incoming = new int[Nodes.Count];
        var columns = new int[Nodes.Count];
        var positions = new (int, int)[Nodes.Count];
        var outgoing = Edges.Where(edge => !edge.Cycle).ToLookup(edge => edge.From);
        foreach (Edge edge in Edges)
            if (!edge.Cycle) incoming[edge.To]++;
        var queue = new Queue<int>(Nodes.Where(n => incoming[n.Id] == 0).Select(n => n.Id));
        while (queue.TryDequeue(out int id))
        {
            foreach (Edge edge in outgoing[id])
            {
                columns[edge.To] = Math.Max(columns[edge.To], columns[id] + 1);
                if (--incoming[edge.To] == 0) queue.Enqueue(edge.To);
            }
        }
        var rows = new int[Nodes.Count];
        foreach (Node node in Nodes)
            positions[node.Id] = (columns[node.Id], rows[columns[node.Id]]++);
        return positions;
    }
}
