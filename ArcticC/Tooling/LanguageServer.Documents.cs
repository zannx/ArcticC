using System.Text.Json;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed partial class LanguageServer
{
    private static readonly StringComparer Paths =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, Document> documents = new(StringComparer.Ordinal);

    private readonly record struct Position(int Line, int Character);
    private readonly record struct TextRange(Position Start, Position End);

    // LSP positions use zero-based lines and UTF-16 code units within each
    // line. Keep offsets into the original text so CRLF survives edits.
    private sealed class Document
    {
        private readonly List<int> starts = [0];
        internal string Uri { get; }
        internal string? FilePath { get; }
        internal string Text { get; }
        internal int Version { get; }
        internal HashSet<string> Imports { get; } = new(Paths);

        internal Document(string uri, string text, int version)
        {
            var location = new Uri(uri, UriKind.Absolute);
            Uri = uri;
            FilePath = location.IsFile ? Path.GetFullPath(location.LocalPath) : null;
            Text = text;
            Version = version;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] is not ('\r' or '\n'))
                    continue;
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                starts.Add(i + 1);
            }
        }

        internal bool IsFreestanding()
        {
            try
            {
                return FilePath != null &&
                    ProjectManifest.FindNearest(Path.GetDirectoryName(FilePath)!) is { } path &&
                    ProjectManifest.Load(path).IsFreestanding;
            }
            catch (ProjectManifestException) { return false; }
        }

        internal int Offset(JsonElement position)
        {
            int line = position.GetProperty("line").GetInt32();
            int character = position.GetProperty("character").GetInt32();
            if (line < 0 || line >= starts.Count || character < 0)
                throw new ArgumentOutOfRangeException(nameof(position));
            int end = line + 1 < starts.Count ? starts[line + 1] : Text.Length;
            while (end > starts[line] && Text[end - 1] is '\r' or '\n')
                end--;
            return starts[line] + Math.Min(end - starts[line], character);
        }

        private Position At(int offset)
        {
            int index = starts.BinarySearch(offset);
            int line = index < 0 ? ~index - 1 : index;
            return new(line, offset - starts[line]);
        }

        internal TextRange Range(int start, int length) => new(At(start), At(start + length));

        internal TextRange DiagnosticRange(SourceSpan span)
        {
            Position position = PositionOf(span);
            if (position.Line >= starts.Count)
                return Range(Text.Length, 0);
            int end = position.Line + 1 == starts.Count ? Text.Length : starts[position.Line + 1];
            int start = starts[position.Line] + Math.Min(end - starts[position.Line], position.Character);
            int length = 0;
            if (start < end && Text[start] is not ('\r' or '\n'))
            {
                if (Text[start] == '_' || char.IsLetterOrDigit(Text[start]))
                    while (start + length < end && (Text[start + length] == '_' || char.IsLetterOrDigit(Text[start + length])))
                        length++;
                else
                    length = char.IsSurrogatePair(Text, start) ? 2 : 1;
            }
            return Range(start, length);
        }
    }

    private static string RequiredString(JsonElement value, string name) =>
        value.GetProperty(name).GetString() ?? throw new ArgumentException($"Missing {name}.");

    private void Notify(string method, JsonElement parameters)
    {
        if (method is not ("textDocument/didOpen" or "textDocument/didChange" or
            "textDocument/didSave" or "textDocument/didClose"))
            return;

        JsonElement identifier = parameters.GetProperty("textDocument");
        string uri = RequiredString(identifier, "uri");
        Document current;
        if (method == "textDocument/didOpen")
        {
            current = new Document(uri, RequiredString(identifier, "text"), identifier.GetProperty("version").GetInt32());
            documents[uri] = current;
        }
        else
        {
            if (!documents.TryGetValue(uri, out var existing))
                return;
            current = existing;
            if (method == "textDocument/didClose")
            {
                documents.Remove(uri);
                Publish(uri, current.Version, []);
            }
            else if (method == "textDocument/didChange")
            {
                int version = identifier.GetProperty("version").GetInt32();
                if (version <= existing.Version)
                    return;
                // Each range addresses the result of the preceding edit.
                // Commit only after the entire notification has been applied.
                foreach (var change in parameters.GetProperty("contentChanges").EnumerateArray())
                {
                    string text = RequiredString(change, "text");
                    if (change.TryGetProperty("range", out var range))
                    {
                        int start = current.Offset(range.GetProperty("start"));
                        int end = current.Offset(range.GetProperty("end"));
                        if (end < start)
                            throw new ArgumentException("Reversed edit range.");
                        text = string.Concat(current.Text.AsSpan(0, start), text, current.Text.AsSpan(end));
                    }
                    if (text.Length > EditorMessage.MaxMessageBytes)
                        throw new ArgumentException("Document too large.");
                    current = new Document(uri, text, version);
                }
                documents[uri] = current;
            }
        }

        if (method != "textDocument/didClose")
            Check(current);
        if (current.FilePath is { } changed)
        {
            foreach (var other in documents.Values)
                if (other != current && other.Imports.Contains(changed))
                    Check(other);
        }
    }

    private void Publish(string uri, int version, object[] diagnostics) =>
        Send(new { jsonrpc = "2.0", method = "textDocument/publishDiagnostics", @params = new { uri, version, diagnostics } });

    private Document? OpenFile(string path) => documents.Values.FirstOrDefault(d => Paths.Equals(path, d.FilePath));

    private void Check(Document document)
    {
        document.Imports.Clear();
        IReadOnlyList<Statement> ReadModule(string path)
        {
            document.Imports.Add(path);
            string text = OpenFile(path)?.Text ?? File.ReadAllText(path);
            return Parser.Parse(Lexer.Tokenize(text, path));
        }

        var diagnostic = SourceCheck.FindError(document.Text, document.FilePath, readSourceModule: ReadModule, strict: true);
        object[] diagnostics = [];
        if (diagnostic is { Span: var span, Message: var message })
        {
            // Avoid attributing an imported file's coordinates to this buffer.
            bool foreign = span.FilePath is { } file && !Paths.Equals(file, document.FilePath);
            var range = foreign ? document.Range(0, 0) : document.DiagnosticRange(span);
            if (foreign)
                message = $"{span.FilePath}:{span.Line}:{span.Column}: {message}";
            diagnostics = [new { range, severity = 1, source = "ArcticC", message }];
        }
        Publish(document.Uri, document.Version, diagnostics);
    }

    private static Position PositionOf(SourceSpan span) => new(Math.Max(0, span.Line - 1), Math.Max(0, span.Column - 1));
}
