using System.Text.Json;
using System.Xml.Linq;

namespace ArcticC.Tooling;

internal static class GraphCommand
{
    internal static int Run(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
    {
        string? path = null;
        string? format = null;
        foreach (string arg in args)
        {
            if (format is null && arg is "--json" or "--dot" or "--svg")
                format = arg;
            else if (path is null && !string.IsNullOrWhiteSpace(arg) && !arg.StartsWith('-'))
                path = arg;
            else
            {
                error.WriteLine("Usage: arcticc graph [directory|file] [--json|--dot|--svg]");
                return 2;
            }
        }
        try
        {
            ModuleGraph graph = ModuleGraph.Read(path ?? ".");
            switch (format)
            {
                case "--json":
                    output.WriteLine(JsonSerializer.Serialize(new
                    {
                        nodes = graph.Nodes.Select(n => new { n.Id, n.Name, n.Kind }),
                        edges = graph.Edges,
                        issues = graph.Issues
                    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));
                    break;
                case "--svg":
                    output.WriteLine(Svg(graph));
                    break;
                case "--dot":
                    output.WriteLine("digraph ArcticC {\n  rankdir=LR;");
                    foreach (var node in graph.Nodes)
                        output.WriteLine($"  n{node.Id} [label=\"{Quote(node.Name)}\"];");
                    foreach (var edge in graph.Edges)
                        output.WriteLine($"  n{edge.From} -> n{edge.To} [label=\"{Quote(edge.Alias ?? "")}\"{(edge.Cycle ? ",color=red" : "")}];");
                    output.WriteLine("}");
                    break;
                default:
                    output.WriteLine(graph.Nodes[0].Name);
                    foreach (var edge in graph.Edges)
                        output.WriteLine($"{graph.Nodes[edge.From].Name}:{edge.Line} -> {graph.Nodes[edge.To].Name}" +
                            (edge.Alias is null ? "" : $" as {edge.Alias}") + (edge.Cycle ? " [cycle]" : ""));
                    break;
            }
            foreach (var issue in graph.Issues)
                error.WriteLine($"{graph.Nodes[issue.Node].Name}:{issue.Line}: {issue.Message}");
            return graph.Issues.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error.WriteLine($"Cannot inspect graph: {ex.Message}");
            return 2;
        }
    }

    private static string Quote(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");

    private static XElement Svg(ModuleGraph graph)
    {
        var grid = graph.Layout();
        int width = 300 * (1 + grid.Max(p => p.Column));
        int height = 88 * (1 + grid.Max(p => p.Row)) + 48;
        int X(int id) => grid[id].Column * 300 + 20;
        int Y(int id) => grid[id].Row * 88 + 48;
        XNamespace svg = "http://www.w3.org/2000/svg";
        var root = new XElement(svg + "svg", new XAttribute("viewBox", $"0 0 {width} {height}"),
            new XAttribute("width", width), new XAttribute("height", height), new XAttribute("font-family", "monospace"),
            new XElement(svg + "title", "ArcticC module dependencies"),
            new XElement(svg + "rect", new XAttribute("width", "100%"), new XAttribute("height", "100%"), new XAttribute("fill", "#0c1727")));
        XElement Text(int x, int y, string value, string fill, int size) =>
            new(svg + "text", new XAttribute("x", x), new XAttribute("y", y), new XAttribute("fill", fill), new XAttribute("font-size", size), value);
        root.Add(Text(20, 27, $"ArcticC   /   {graph.Nodes.Count} modules   /   {graph.Edges.Count} imports", "#c5e1fc", 13));
        foreach (var edge in graph.Edges)
        {
            int x = X(edge.From) + 224, y = Y(edge.From) + 28;
            int u = X(edge.To), v = Y(edge.To) + 28;
            string stroke = edge.Cycle ? "#ff8c82" : "#79aec7";
            string path = edge.Cycle
                ? $"M{x} {y} h12 V{y + 40} H{u - 14} V{v} H{u}"
                : $"M{x} {y} C{x + 40} {y} {u - 40} {v} {u} {v}";
            root.Add(new XElement(svg + "path", new XAttribute("d", path + $" M{u - 7} {v - 5} L{u} {v} l-7 5"),
                new XAttribute("fill", "none"), new XAttribute("stroke", stroke), new XAttribute("stroke-width", 2),
                new XElement(svg + "title", $"Line {edge.Line} {edge.Alias}")));
        }
        var invalid = graph.Issues.Select(i => i.Node).ToHashSet();
        foreach (var node in graph.Nodes)
        {
            int x = X(node.Id), y = Y(node.Id);
            string color = invalid.Contains(node.Id) || node.Kind == "unresolved" ? "#ff8c82"
                : node.Kind == "entry" ? "#59debc" : "#9bcdf2";
            var group = new XElement(svg + "g", new XElement(svg + "title", node.Name),
                new XElement(svg + "rect", new XAttribute("x", x), new XAttribute("y", y),
                    new XAttribute("width", 224), new XAttribute("height", 56), new XAttribute("rx", 8),
                    new XAttribute("fill", "#15283e"), new XAttribute("stroke", color)),
                Text(x + 12, y + 19, node.Kind.ToUpperInvariant(), color, 11),
                Text(x + 12, y + 41, node.Name.Length <= 26 ? node.Name : "…" + node.Name[^25..], "#f3f8ff", 13));
            root.Add(group);
        }
        return root;
    }
}
