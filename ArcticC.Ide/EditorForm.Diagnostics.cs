using ArcticC.Syntax;
using ArcticC.Tooling;
using UiTimer = System.Windows.Forms.Timer;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly UiTimer diagnosticsTimer = new() { Interval = 325 };
    private readonly RowStyle diagnosticRow = new(SizeType.Absolute, 0);
    private readonly LinkLabel diagnosticLink = new()
    {
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
        Padding = new Padding(9, 0, 9, 0),
        TextAlign = ContentAlignment.MiddleLeft,
        LinkBehavior = LinkBehavior.HoverUnderline,
        BackColor = Color.FromArgb(57, 35, 44),
        ForeColor = Color.FromArgb(255, 184, 188),
        LinkColor = Color.FromArgb(255, 184, 188),
        ActiveLinkColor = Color.FromArgb(255, 224, 225),
        AutoEllipsis = true,
        Visible = false,
        AccessibleName = "Napaka v izvorni kodi",
    };
    private CancellationTokenSource? diagnosticWork;
    private SourceDiagnostic? displayedDiagnostic;

    private void InitializeDiagnostics()
    {
        diagnosticsTimer.Tick += async (_, _) => await RefreshDiagnostics();
        diagnosticLink.LinkClicked += (_, _) => NavigateToDiagnostic();
        Activated += (_, _) =>
        {
            if (CanChangeWorkspace && workspaceProjectRoot is { } root)
                SetWorkspaceProjectRoot(root, ReadFreestandingTarget(root));
            ScheduleDiagnostics();
        };
    }

    private void ScheduleDiagnostics()
    {
        if (Disposing || IsDisposed)
            return;

        diagnosticWork?.Cancel();
        diagnosticsTimer.Stop();
        if (displayedDiagnostic is not null)
            DisplayDiagnostic(null, string.Empty);
        else
            activeDocument?.Editor.SetDiagnosticRange(0, 0);
        if (activeDocument is { } document && HasArcticSource(document))
            diagnosticsTimer.Start();
    }

    private async Task RefreshDiagnostics()
    {
        diagnosticsTimer.Stop();
        if (activeDocument is not { } document || !HasArcticSource(document))
            return;

        string source = document.Editor.Text;
        string? path = document.FilePath;
        // A signature may already have changed in another tab without being saved yet.
        Dictionary<string, string>? buffers = OpenDocuments.Any(other => other != document && other.IsDirty && HasArcticSource(other))
            ? CaptureOpenSourceBuffers() : null;
        using var work = new CancellationTokenSource();
        diagnosticWork?.Cancel();
        diagnosticWork = work;
        try
        {
            (SourceDiagnostic? Diagnostic, bool ContextMatches) checkedSource = await Task.Run(() =>
            {
                DiagnosticProject context = ReadDiagnosticProject(path);
                work.Token.ThrowIfCancellationRequested();
                IReadOnlyList<Statement> ReadModule(string file) =>
                    Parser.Parse(Lexer.Tokenize(buffers!.TryGetValue(file, out string? text) ? text : File.ReadAllText(file), file));
                SourceDiagnostic? diagnostic = SourceCheck.FindError(source, path, context.Freestanding,
                    readSourceModule: buffers is null ? null : ReadModule, cancellationToken: work.Token, strict: true);
                work.Token.ThrowIfCancellationRequested();
                return (diagnostic, ReadDiagnosticProject(path) == context);
            }, work.Token);

            if (work.IsCancellationRequested || Disposing || IsDisposed || !ReferenceEquals(diagnosticWork, work) ||
                !ReferenceEquals(activeDocument, document) || document.FilePath != path || document.Editor.Text != source)
                return;

            if (checkedSource.ContextMatches && (buffers is null || OpenSourceBuffersMatch(buffers)))
                DisplayDiagnostic(checkedSource.Diagnostic, source);
            else
                ScheduleDiagnostics();
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(diagnosticWork, work))
                diagnosticWork = null;
        }
    }

    private static bool HasArcticSource(EditorDocument document) => !document.IsVisualLayout &&
        (document.FilePath is not { } path || string.Equals(Path.GetExtension(path), ".arcticc", StringComparison.OrdinalIgnoreCase));

    private static DiagnosticProject ReadDiagnosticProject(string? path)
    {
        string? root = FindDocumentProjectRoot(path);
        return new DiagnosticProject(root, ReadFreestandingTarget(root));
    }

    private readonly record struct DiagnosticProject(string? Root, bool Freestanding);

    private void DisplayDiagnostic(SourceDiagnostic? diagnostic, string source)
    {
        displayedDiagnostic = diagnostic;
        if (diagnostic is null)
        {
            SetEditorProblem(null);
            if (diagnosticLink.Visible)
                shortcuts.Hide(diagnosticLink);
            shortcuts.SetToolTip(diagnosticLink, null);
            diagnosticLink.Hide();
            diagnosticRow.Height = 0;
            activeDocument?.Editor.SetDiagnosticRange(0, 0);
            return;
        }

        SourceSpan span = diagnostic.Span;
        SetEditorProblem(new IdeProblem("Urejevalnik", diagnostic.Message, span with { FilePath = span.FilePath ?? documentPath }));
        string? path = span.FilePath ?? documentPath;
        string file = path is null ? "Brez naslova" : Path.GetFileName(path);
        string location = $"{file}:{span.Line}:{span.Column}";
        diagnosticLink.Text = $"Napaka · {location} — {diagnostic.Message}";
        diagnosticLink.LinkArea = new LinkArea(0, diagnosticLink.Text.Length);
        shortcuts.SetToolTip(diagnosticLink, $"{path ?? file}:{span.Line}:{span.Column}{Environment.NewLine}{diagnostic.Message}");
        diagnosticRow.Height = diagnosticLink.Font.Height + 14;
        diagnosticLink.Show();

        if (IsCurrentDiagnosticFile(span.FilePath) && source.Length > 0)
        {
            (int start, int length) = DiagnosticRange(source, PositionFromSpan(source, span));
            editor.SetDiagnosticRange(start, length);
        }
        else
        {
            editor.SetDiagnosticRange(0, 0);
        }
    }

    private void NavigateToDiagnostic()
    {
        if (displayedDiagnostic is { Span: var span })
            NavigateToSourceLocation(span, 0, activeDocument);
    }

    private bool IsCurrentDiagnosticFile(string? path) =>
        path is null || string.Equals(path, documentPath, StringComparison.OrdinalIgnoreCase);

    private static int PositionFromSpan(string source, SourceSpan span)
    {
        int position = 0;
        int line = 1;
        while (position < source.Length && line < span.Line)
        {
            char character = source[position++];
            if (character == '\r' && position < source.Length && source[position] == '\n')
                position++;
            if (character is '\r' or '\n')
                line++;
        }

        int end = position;
        while (end < source.Length && source[end] is not ('\r' or '\n'))
            end++;
        return position + Math.Clamp(span.Column - 1, 0, end - position);
    }

    private static (int Start, int Length) DiagnosticRange(string source, int position)
    {
        int start = Math.Min(position, source.Length - 1);
        if (position == source.Length || char.IsWhiteSpace(source[start]))
        {
            while (start > 0 && char.IsWhiteSpace(source[start]))
                start--;
            if (IsDiagnosticWordCharacter(source[start]))
            {
                while (start > 0 && IsDiagnosticWordCharacter(source[start - 1]))
                    start--;
            }
        }

        int end = start + 1;
        if (IsDiagnosticWordCharacter(source[start]))
        {
            while (end < source.Length && IsDiagnosticWordCharacter(source[end]))
                end++;
        }

        return (start, end - start);
    }

    private static bool IsDiagnosticWordCharacter(char character) =>
        character == '_' || char.IsLetterOrDigit(character);
}
