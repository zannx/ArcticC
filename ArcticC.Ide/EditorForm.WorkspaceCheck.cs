using System.Text.Json;
using System.Xml;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const string WorkspaceCheckSource = "Preverjanje projekta";
    private const int WorkspaceCheckMaximumFiles = 1000;
    private const int WorkspaceCheckMaximumFileBytes = 2 * 1024 * 1024;
    private const int WorkspaceCheckMaximumInputBytes = 24 * 1024 * 1024;
    private const int WorkspaceCheckMaximumParsedCharacters = 48 * 1024 * 1024;
    private const int WorkspaceCheckMaximumImports = 16_000;

    private CancellationTokenSource? workspaceCheck;
    private string? WorkspaceCheckRoot => workspaceProjectRoot ?? explorer.RootPath;

    private async Task CheckWorkspaceAsync()
    {
        CancelWorkspaceCheck();
        ShowProblemsPane();
        if (WorkspaceCheckRoot is not { } root)
        {
            SetWorkspaceProblems([], "Za preverjanje odpri projekt ali mapo.");
            return;
        }

        Dictionary<string, string?> buffers = CaptureWorkspaceCheckBuffers();
        SetWorkspaceProblems([], "Preverjam projekt …");
        using var work = new CancellationTokenSource();
        workspaceCheck = work;
        try
        {
            WorkspaceCheckResult result = await Task.Run(() => CollectWorkspaceProblems(root, buffers, work.Token), work.Token);
            if (!IsCurrentWorkspaceCheck(root, work))
                return;
            if (!WorkspaceCheckBuffersMatch(buffers))
            {
                SetWorkspaceProblems([], "Vsebina se je med preverjanjem spremenila. Ponovi preverjanje.");
                return;
            }

            string summary = $"Preverjene datoteke: {result.CheckedFiles} · Napake: {result.Problems.Count}";
            if (result.SkippedFiles != 0)
                summary += $" · Preskočene datoteke: {result.SkippedFiles}";
            if (result.Limited)
                summary += " · Dosežena je meja preverjanja.";
            SetWorkspaceProblems(result.Problems, summary);
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            if (IsCurrentWorkspaceCheck(root, work))
                SetWorkspaceProblems([], $"Projekta ni bilo mogoče preveriti. {exception.Message}");
        }
        finally
        {
            if (ReferenceEquals(workspaceCheck, work))
                workspaceCheck = null;
        }
    }

    private bool IsCurrentWorkspaceCheck(string root, CancellationTokenSource work) =>
        !Disposing && !IsDisposed && !work.IsCancellationRequested && ReferenceEquals(workspaceCheck, work) &&
        string.Equals(root, WorkspaceCheckRoot, StringComparison.OrdinalIgnoreCase);

    private void CancelWorkspaceCheck()
    {
        CancellationTokenSource? work = workspaceCheck;
        workspaceCheck = null;
        work?.Cancel();
    }

    private Dictionary<string, string?> CaptureWorkspaceCheckBuffers()
    {
        var buffers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        int remaining = WorkspaceCheckMaximumInputBytes / sizeof(char);
        foreach (EditorDocument document in OpenDocuments.OrderBy(document => document != activeDocument))
        {
            if (document.FilePath is not { } path || !IsQuickOpenSource(path))
                continue;

            string? source = document.Editor.TextLength <= Math.Min(WorkspaceCheckMaximumFileBytes / sizeof(char), remaining)
                ? document.Editor.Text : null;
            if (source is not null && source.Length <= remaining)
                remaining -= source.Length;
            else
                source = null;
            buffers.TryAdd(path, source);
        }
        return buffers;
    }

    private bool WorkspaceCheckBuffersMatch(IReadOnlyDictionary<string, string?> original)
    {
        Dictionary<string, string?> current = CaptureWorkspaceCheckBuffers();
        return current.Count == original.Count &&
            current.All(pair => original.TryGetValue(pair.Key, out string? text) && pair.Value == text);
    }

    private static WorkspaceCheckResult CollectWorkspaceProblems(string root, IReadOnlyDictionary<string, string?> buffers,
        CancellationToken cancellation)
    {
        List<string> diskFiles = CollectQuickOpenFiles(root, cancellation, out bool limited);
        string[] files = buffers.Keys.Where(path => ProjectEntries.ContainsPath(root, path, isFolder: true))
            .Concat(diskFiles).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var inputs = new WorkspaceCheckInputs(buffers, cancellation);
        var problems = new Dictionary<string, IdeProblem>(StringComparer.OrdinalIgnoreCase);
        var layoutWarnings = new List<IdeProblem>();
        int checkedFiles = 0;
        int skipped = Math.Max(0, files.Length - WorkspaceCheckMaximumFiles);
        limited |= skipped != 0;
        foreach (string path in files.Take(WorkspaceCheckMaximumFiles))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                if (IsQuickOpenManifest(path))
                    _ = inputs.ReadManifest(path);
                else if (string.Equals(Path.GetExtension(path), ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase))
                {
                    VisualMarkup layout = inputs.ReadLayout(path);
                    foreach (VisualLayoutWarning warning in layout.LayoutWarnings)
                    {
                        if (layoutWarnings.Count >= OperationProblemLimit)
                        {
                            limited = true;
                            break;
                        }
                        layoutWarnings.Add(WorkspaceProblem(path, $"Opozorilo postavitve · {warning.Message}", warning.Line, warning.Column));
                    }
                }
                else if (inputs.CheckSource(path) is { } diagnostic)
                {
                    SourceSpan span = diagnostic.Span;
                    string location = span.FilePath is { } actual && Path.IsPathFullyQualified(actual) ? actual : path;
                    problems.TryAdd(location, new IdeProblem(WorkspaceCheckSource, diagnostic.Message, span with { FilePath = location }));
                }
                checkedFiles++;
            }
            catch (VisualMarkupException exception)
            {
                problems.TryAdd(path, WorkspaceMarkupProblem(path, exception));
                checkedFiles++;
            }
            catch (ProjectManifestException exception)
            {
                int line = exception.InnerException is JsonException { LineNumber: { } jsonLine } ? (int)jsonLine + 1 : 1;
                problems.TryAdd(path, WorkspaceProblem(path, exception.Message, line, 1));
                checkedFiles++;
            }
            catch (WorkspaceCheckLimitException)
            {
                skipped++;
                limited = true;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                problems.TryAdd(path, WorkspaceProblem(path, exception.Message));
                skipped++;
            }
        }

        return new(problems.Values.Concat(layoutWarnings).ToArray(), checkedFiles, skipped, limited);
    }

    private static IdeProblem WorkspaceMarkupProblem(string path, VisualMarkupException exception)
    {
        if (exception.InnerException is XmlException xml)
            return WorkspaceProblem(path, xml.Message, Math.Max(1, xml.LineNumber), Math.Max(1, xml.LinePosition));

        string prefix = path + ":";
        if (exception.Message.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            string detail = exception.Message[prefix.Length..];
            string[] parts = detail.Split(':', 3);
            if (parts.Length == 3 && int.TryParse(parts[0], out int line) && int.TryParse(parts[1], out int column))
                return WorkspaceProblem(path, parts[2].TrimStart(), line, column);
            return WorkspaceProblem(path, detail.TrimStart());
        }
        return WorkspaceProblem(path, exception.Message);
    }

    private static IdeProblem WorkspaceProblem(string path, string message, int line = 1, int column = 1) =>
        new(WorkspaceCheckSource, message, new SourceSpan(line, column) { FilePath = path });

    private sealed record WorkspaceCheckResult(IReadOnlyList<IdeProblem> Problems, int CheckedFiles, int SkippedFiles, bool Limited);

    private sealed class WorkspaceCheckLimitException : Exception { }

    private sealed class WorkspaceCheckInputs(IReadOnlyDictionary<string, string?> buffers, CancellationToken cancellation)
    {
        private readonly Dictionary<string, string> texts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ProjectManifest> manifests = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ProjectManifest?> configurations = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, VisualMarkup> visualLayouts = new(StringComparer.OrdinalIgnoreCase);
        private long remainingBytes = WorkspaceCheckMaximumInputBytes - buffers.Values.Sum(text => (long)(text?.Length ?? 0) * sizeof(char));
        private int remainingParseCharacters = WorkspaceCheckMaximumParsedCharacters;
        private int remainingImports = WorkspaceCheckMaximumImports;

        internal SourceDiagnostic? CheckSource(string path)
        {
            string source = TextForParsing(path);
            ProjectManifest? configuration = FindConfiguration(path);
            VisualDesignNode? window = FindProcessWindow(path);
            if (window is not null || configuration?.Applications.Values.Contains(path, StringComparer.OrdinalIgnoreCase) == true)
                return CheckProcessSource(source, path, window);

            return SourceCheck.FindError(source, path, configuration?.IsFreestanding == true,
                ReadModule, cancellation, ReadManifest, ManifestExists);
        }

        internal VisualMarkup ReadLayout(string path)
        {
            if (!visualLayouts.TryGetValue(path, out VisualMarkup? layout))
            {
                layout = VisualMarkup.Parse(ReadText(path), path);
                visualLayouts.Add(path, layout);
            }
            return layout;
        }

        private VisualDesignNode? FindProcessWindow(string sourcePath)
        {
            string path = ProcessWindowLayout.SidecarPath(sourcePath);
            if (!buffers.ContainsKey(path) && !File.Exists(path))
                return null;

            try { return ReadLayout(path).Root is { ProcessWindow: true } window ? window : null; }
            catch (Exception exception) when (exception is VisualMarkupException || IsFileError(exception))
            {
                // Invalid layouts have their own diagnostics.
                return null;
            }
        }

        private static SourceDiagnostic? CheckProcessSource(string source, string path, VisualDesignNode? window)
        {
            try
            {
                IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize(source, path));
                string? click = window?.Children.FirstOrDefault()?.Children
                    .FirstOrDefault(child => child.Kind == VisualWidgetKind.Button)?.Handler;
                _ = FreestandingEmitter.EmitUserProgram(program, click);
                return null;
            }
            catch (LanguageException exception)
            {
                return new SourceDiagnostic(exception.Span, exception.Message);
            }
        }

        private string ReadText(string path)
        {
            cancellation.ThrowIfCancellationRequested();
            if (buffers.TryGetValue(path, out string? buffer))
                return buffer ?? throw new WorkspaceCheckLimitException();
            if (texts.TryGetValue(path, out string? source))
                return source;

            using FileStream stream = OpenFile(path);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            source = reader.ReadToEnd();
            texts.Add(path, source);
            return source;
        }

        internal ProjectManifest ReadManifest(string path)
        {
            cancellation.ThrowIfCancellationRequested();
            if (manifests.TryGetValue(path, out ProjectManifest? manifest))
                return manifest;

            try
            {
                if (buffers.TryGetValue(path, out string? buffer))
                {
                    manifest = ProjectManifest.Parse(buffer ?? throw new WorkspaceCheckLimitException(), path);
                }
                else
                {
                    using FileStream stream = OpenFile(path);
                    var bytes = new byte[checked((int)stream.Length)];
                    stream.ReadExactly(bytes);
                    manifest = ProjectManifest.Parse(bytes, path);
                }
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                throw new ProjectManifestException($"Projektne datoteke ni bilo mogoče prebrati. {exception.Message}", path, exception);
            }

            manifests.Add(path, manifest);
            return manifest;
        }

        private string TextForParsing(string path)
        {
            string source = ReadText(path);
            if (source.Length > remainingParseCharacters)
                throw new WorkspaceCheckLimitException();
            remainingParseCharacters -= source.Length;
            return source;
        }

        private IReadOnlyList<Statement> ReadModule(string path)
        {
            if (remainingImports-- <= 0)
                throw new WorkspaceCheckLimitException();
            return Parser.Parse(Lexer.Tokenize(TextForParsing(path), path));
        }

        private bool ManifestExists(string path) => buffers.ContainsKey(path) || File.Exists(path);

        private ProjectManifest? FindConfiguration(string path)
        {
            string directory = Path.GetDirectoryName(path)!;
            if (configurations.TryGetValue(directory, out ProjectManifest? configuration))
                return configuration;

            try
            {
                if (ProjectManifest.FindNearest(directory, ManifestExists) is { } manifest)
                    configuration = ReadManifest(manifest);
            }
            catch (ProjectManifestException)
            {
                // Invalid manifests have their own diagnostics. Still report local syntax errors.
            }

            configurations.Add(directory, configuration);
            return configuration;
        }

        private FileStream OpenFile(string path)
        {
            const FileAttributes unsupported = FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device;
            if ((File.GetAttributes(path) & unsupported) != 0)
                throw new IOException("Za preverjanje je potrebna navadna datoteka.");

            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try
            {
                long length = stream.Length;
                if (length > Math.Min(WorkspaceCheckMaximumFileBytes, remainingBytes))
                    throw new WorkspaceCheckLimitException();
                remainingBytes -= length;
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }
}
