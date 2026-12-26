using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

// There is no window-opening intrinsic. In particular importing std:desktop
// from an ordinary run, browser or restricted worker cannot launch this host.
internal static class DesktopCommand
{
    internal static int Run(ReadOnlySpan<string> args, TextReader input, TextWriter output, TextWriter error)
    {
        bool headless = args is [_, "--headless"];
        if ((!headless && args.Length != 1) || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith('-'))
        {
            error.WriteLine("Usage: arcticc desktop <file|project> [--headless]");
            return 2;
        }
        if (SafeExecutionPolicy.ProjectRoot is not null || OperatingSystem.IsBrowser())
        {
            error.WriteLine("Desktop sessions require trusted local execution.");
            return 2;
        }
        if (!headless && !OperatingSystem.IsWindows())
        {
            error.WriteLine("Native windows require Windows. Use --headless for JSON line replay.");
            return 2;
        }
        try
        {
            var session = new DesktopSession(Path.GetFullPath(ProjectWorkspace.ResolveEntry(args[0])));
            if (headless)
            {
                while (true)
                {
                    output.WriteLine(session.View?.Json ?? "null");
                    output.Flush();
                    if (session.View is null || input.ReadLine() is not string line) break;
                    session.Replay(line);
                }
            }
            else if (session.View is not null)
            {
                using var window = new DesktopWindow(session);
                window.Show();
            }
            return 0;
        }
        catch (LanguageException e)
        {
            error.WriteLine($"{e.Span.FilePath ?? args[0]}:{e.Span.Line}:{e.Span.Column}: {e.Message}");
            return 1;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or
            ProjectManifestException or Win32Exception or ArithmeticException or InvalidDataException or
            JsonException or InvalidOperationException or OperationCanceledException)
        {
            error.WriteLine(e is OperationCanceledException ? "Desktop handler timed out." : e.Message);
            return 2;
        }
    }
}

internal sealed class DesktopSession
{
    private readonly Interpreter.VisualSession runtime;
    private readonly FunctionStatement handler;
    internal DesktopView? View { get; private set; }

    internal DesktopSession(string entry)
    {
        using var source = new StreamReader(entry, new UTF8Encoding(false, true));
        char[] buffer = new char[1024 * 1024 + 1];
        int size = source.ReadBlock(buffer, 0, buffer.Length);
        if (size == buffer.Length) throw new InvalidDataException("Desktop entry exceeds one million characters.");
        var program = Parser.Parse(Lexer.Tokenize(new string(buffer, 0, size), entry));
        var declarations = program.OfType<FunctionStatement>().Where(f => f.Name == "desktop").ToArray();
        if (declarations.Length != 1 || declarations[0].Parameters.Count != 2)
            throw new InvalidDataException($"Declare one func desktop(action, fields) in '{entry}'.");
        handler = declarations[0];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        runtime = new Interpreter.VisualSession(program, entry, timeout.Token);
        Render("", new Dictionary<string, string>());
    }

    private void Render(string action, Dictionary<string, string> fields)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        string json = runtime.InvokeText(handler, action, timeout.Token, fields: fields)!;
        View = DesktopView.Parse(json);
    }

    internal void Click(string id, IReadOnlyDictionary<string, string> changes)
    {
        if (View is null || !View.Controls.Any(c => c.Kind == "button" && c.Id == id && c.Enabled))
            throw new InvalidDataException($"Unknown or disabled desktop button '{id}'.");
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var control in View.Controls)
        {
            if (control.Kind is not ("input" or "checkbox" or "listbox")) continue;
            string value = changes.GetValueOrDefault(control.Id, control.Value);
            bool valid = control.Kind switch
            {
                "checkbox" => value is "true" or "false",
                "listbox" => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                    out int index) && index >= -1 && index < control.Items.Length &&
                    index.ToString(CultureInfo.InvariantCulture) == value,
                _ => DesktopView.ValidText(value) && value.Length <= control.Limit
            };
            if (!valid) throw new InvalidDataException($"Invalid value for desktop field '{control.Id}'.");
            fields.Add(control.Id, value);
        }
        if (changes.Keys.Any(key => !fields.ContainsKey(key)))
            throw new InvalidDataException("Unknown desktop field.");
        Render(id, fields);
    }

    internal void Replay(string line)
    {
        using var doc = DesktopView.ReadJson(line);
        var root = doc.RootElement;
        string click = DesktopView.Text(root, "click");
        if (root.EnumerateObject().Any(p => p.Name is not ("click" or "fields")))
            throw new InvalidDataException("A desktop event only accepts click and fields.");
        var changes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("fields", out var fields))
        {
            if (fields.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Expected an object for desktop fields.");
            foreach (var pair in fields.EnumerateObject())
            {
                if (pair.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("Expected a string for each desktop field.");
                changes.Add(pair.Name, pair.Value.GetString()!);
            }
        }
        Click(click, changes);
    }
}

internal sealed record DesktopControl(string Kind, string Id, string Text, string Value, bool Enabled, string[] Items, int Limit);

internal sealed record DesktopView(string Title, DesktopControl[] Controls, string Json)
{
    internal const int TextLimit = 1024;

    internal static bool ValidText(string text) => text.Length <= TextLimit && !text.Any(char.IsControl);

    internal static JsonDocument ReadJson(string json)
    {
        if (json.Length > 256 * 1024 || json.AsSpan().ContainsAny('\n', '\r'))
            throw new InvalidDataException("Expected one desktop JSON line of at most 262144 characters.");
        return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 6, AllowDuplicateProperties = false });
    }

    internal static string Text(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var item) ||
            item.ValueKind != JsonValueKind.String || !ValidText(item.GetString()!))
            throw new InvalidDataException($"Invalid desktop property '{name}'. Expected a single line of text.");
        return item.GetString()!;
    }

    private static bool Flag(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var property) && property.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? property.GetBoolean() : throw new InvalidDataException($"Expected a boolean for '{name}'.");

    internal static DesktopView? Parse(string json)
    {
        using var doc = ReadJson(json);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Null) return null;
        string title = Text(root, "title");
        if (!root.TryGetProperty("controls", out var controls) || controls.ValueKind != JsonValueKind.Array ||
            controls.GetArrayLength() is < 1 or > 32)
            throw new InvalidDataException("A desktop window must have 1–32 controls.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var widgets = new List<DesktopControl>();
        foreach (var item in controls.EnumerateArray())
        {
            string kind = Text(item, "kind"), id = Text(item, "id"), text = Text(item, "text");
            if (kind != "label" && (string.IsNullOrWhiteSpace(id) || id.Length > 64 || !names.Add(id)))
                throw new InvalidDataException("Desktop controls need unique nonempty IDs of up to 64 characters.");
            string value = "";
            bool enabled = true;
            int limit = TextLimit;
            string[] choices = [];
            switch (kind)
            {
                case "label": break;
                case "button": enabled = Flag(item, "enabled"); break;
                case "input":
                    value = Text(item, "value");
                    if (!item.TryGetProperty("limit", out var maximum) || maximum.ValueKind != JsonValueKind.Number ||
                        !maximum.TryGetInt32(out limit) || limit is < 1 or > TextLimit || value.Length > limit)
                        throw new InvalidDataException("Input text must fit its limit of 1–1024 characters.");
                    break;
                case "checkbox": value = Flag(item, "checked") ? "true" : "false"; break;
                case "listbox":
                    if (!item.TryGetProperty("items", out var rows) || rows.ValueKind != JsonValueKind.Array ||
                        rows.GetArrayLength() > 1000)
                        throw new InvalidDataException("A desktop listbox requires at most 1,000 items.");
                    choices = rows.EnumerateArray().Select(row =>
                        row.ValueKind == JsonValueKind.String && ValidText(row.GetString()!)
                            ? row.GetString()! : throw new InvalidDataException("Invalid listbox item.")).ToArray();
                    if (!item.TryGetProperty("selected", out var selected) || selected.ValueKind != JsonValueKind.Number ||
                        !selected.TryGetInt32(out int index) || index < -1 || index >= choices.Length)
                        throw new InvalidDataException("Listbox selection must be -1 or a valid item index.");
                    value = index.ToString(CultureInfo.InvariantCulture);
                    break;
                default: throw new InvalidDataException($"Unsupported desktop control '{kind}'.");
            }
            widgets.Add(new DesktopControl(kind, id, text, value, enabled, choices, limit));
        }
        return new DesktopView(title, widgets.ToArray(), json);
    }
}
