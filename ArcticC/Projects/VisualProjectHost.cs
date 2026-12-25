using System.Net;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Projects;

internal static partial class VisualProjectHost
{
    private const int SourceLimit = 1024 * 1024;
    private const int InlineImageBytes = 2 * 1024 * 1024;
    private const int InlineImageDimension = 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static async Task RunAsync(string rootPath, string address, int port, TextWriter output, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, IPEndPoint.MinPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        IPAddress binding = VisualHttp.ParseAddress(address);
        token.ThrowIfCancellationRequested();

        ProjectManifest manifest = ProjectManifest.Load(Path.Combine(rootPath, ProjectManifest.ManifestFileName));
        if (manifest.IsFreestanding && !IPAddress.IsLoopback(binding))
            throw new ArgumentException("The freestanding browser preview only listens on a loopback IPv4 address.", nameof(address));

        string layout = ProjectWorkspace.VisualFilePath(manifest.DirectoryPath, ProjectWorkspace.LayoutFileName);
        VisualMarkup markup = VisualMarkup.Load(layout);
        ValidateHostedMarkup(markup, layout);
        string entry = ProjectWorkspace.SourceFilePath(manifest.DirectoryPath);
        var program = Parser.Parse(Lexer.Tokenize(ReadSource(entry), entry));
        using Preview? preview = manifest.IsFreestanding
            ? await StartPreviewAsync(program, entry, layout, token).ConfigureAwait(false)
            : null;
        var visualProject = new Project(markup, entry, program, FindHandlers(markup, program, entry),
            NewFormToken(), preview, LoadButtonImages(markup.Root, layout));

        using InspectorPreview? inspector = AllowsInspector(binding, manifest.IsFreestanding)
            ? new InspectorPreview(visualProject, layout)
            : null;
        await VisualHttp.ListenAsync(binding, port, output, async (request, log, stop) =>
        {
            string? script = request.Route switch
            {
                VisualConstraintBrowser.ScriptPath when markup.HasConstraintLayout => VisualConstraintBrowser.Script,
                VisualLayoutInspector.ConstraintPath when inspector is not null => VisualConstraintBrowser.Script,
                VisualLayoutInspector.ScriptPath when inspector is not null => VisualLayoutInspector.Script,
                _ => null,
            };
            if (script is not null)
            {
                RequireReadMethod(request);
                return VisualHttp.Response.Text(HttpStatusCode.OK, script, "text/javascript");
            }

            if (inspector is not null && request.Route is (VisualLayoutInspector.PagePath or VisualLayoutInspector.EventPath
                or VisualLayoutInspector.StatePath))
                return await inspector.ServeAsync(request, log, stop).ConfigureAwait(false);

            var (status, page) = await ServeAsync(request, visualProject, log, stop).ConfigureAwait(false);
            return VisualHttp.Response.Text(status, page, "text/html", hostedScript: markup.HasConstraintLayout);
        }, token).ConfigureAwait(false);
    }

    internal static bool AllowsInspector(IPAddress binding, bool freestanding) =>
        !freestanding && IPAddress.IsLoopback(binding);

    private static void RequireReadMethod(VisualHttp.Request request)
    {
        if (request.Method is not ("GET" or "HEAD"))
            throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Use GET or HEAD.", "GET, HEAD");
    }

    private static string NewFormToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private static void ValidateHostedMarkup(VisualMarkup markup, string layout)
    {
        if (markup.Root.Terminal)
            throw new VisualMarkupException($"{layout}: Terminal requires the freestanding framebuffer. For browser preview, run 'arcticc serve <project> --pixels'.");
        if (markup.HasDocumentTabs)
            throw new VisualMarkupException($"{layout}: Document tabs run in application windows opened from the freestanding desktop.");
    }

    private static Dictionary<string, string> LoadButtonImages(VisualDesignNode root, string layout)
    {
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        int remaining = InlineImageBytes;
        foreach (string image in ButtonImages(root).Distinct(StringComparer.Ordinal))
        {
            if (!VisualMarkup.TryResolveButtonImagePath(Path.GetDirectoryName(layout)!, image, out string? fullPath))
                throw new VisualMarkupException($"{layout}: Cannot read button PNG '{image}' from the project.");
            try
            {
                BootPng.Load(fullPath, remaining, InlineImageDimension, out byte[] bytes);
                remaining -= bytes.Length;
                images.Add(image, "data:image/png;base64," + Convert.ToBase64String(bytes));
            }
            catch (NativeCompilationException exception)
            {
                throw new VisualMarkupException(exception.Message, exception);
            }
        }
        return images;

        static IEnumerable<string> ButtonImages(VisualDesignNode widget)
        {
            if (widget.ButtonImage is { } image)
                yield return image;
            foreach (string nested in widget.Children.SelectMany(ButtonImages))
                yield return nested;
        }
    }

    private static async Task<Preview> StartPreviewAsync(IReadOnlyList<Statement> program, string entry,
        string layout, CancellationToken token)
    {
        try
        {
            // Validate the guest profile before running any code in the host interpreter.
            FreestandingEmitter.Emit(program, FreestandingVisualLayout.Load(layout));
        }
        catch (NativeCompilationException exception)
        {
            throw new VisualMarkupException(exception.Message, exception);
        }

        using var execution = CancellationTokenSource.CreateLinkedTokenSource(token);
        execution.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var runtime = await Task.Run(() => new Interpreter.VisualSession(program, entry, execution.Token),
                execution.Token).ConfigureAwait(false);
            execution.Token.ThrowIfCancellationRequested();
            return new Preview(runtime);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && execution.IsCancellationRequested)
        {
            throw new LanguageException(new SourceSpan(1, 1) { FilePath = entry },
                "The visual project took too long to start.");
        }
    }

    private static string ReadSource(string path)
    {
        using var reader = new StreamReader(path, StrictUtf8);
        var buffer = new char[SourceLimit + 1];
        int length = reader.ReadBlock(buffer, 0, buffer.Length);
        if (length > SourceLimit)
            throw new IOException("Visual projects support main.arcticc files up to one million characters.");
        return new string(buffer, 0, length);
    }

    private static Dictionary<string, FunctionStatement> FindHandlers(VisualMarkup markup,
        IReadOnlyList<Statement> program, string entry)
    {
        var handlers = new Dictionary<string, FunctionStatement>(StringComparer.Ordinal);
        foreach (string name in markup.Handlers)
        {
            FunctionStatement[] declarations = program.OfType<FunctionStatement>()
                .Where(function => function.Name == name).Take(2).ToArray();
            bool allowFields = markup.FieldNames.Count != 0;
            int parametersCount = declarations.Length == 1 ? declarations[0].Parameters.Count : 0;
            if (parametersCount < 1 || parametersCount > (allowFields ? 2 : 1))
            {
                SourceSpan span = declarations.Length == 0 ? new SourceSpan(1, 1) { FilePath = entry } : declarations[0].Span;
                string parameters = allowFields ? "one input parameter or two parameters (input, fields)" : "one input parameter";
                throw new LanguageException(span, $"Declare visual handler '{name}' once in main.arcticc with {parameters}.");
            }
            handlers.Add(name, declarations[0]);
        }
        return handlers;
    }

    private static async Task<(HttpStatusCode Status, string Page)> ServeAsync(VisualHttp.Request request,
        Project project, TextWriter log, CancellationToken token, long? inspectorVersion = null)
    {
        if (project.Preview is not { } preview)
            return await ServeRequestAsync(request, project, log, token, inspectorVersion).ConfigureAwait(false);

        await preview.Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await ServeRequestAsync(request, project, log, token, inspectorVersion).ConfigureAwait(false);
        }
        finally
        {
            preview.Gate.Release();
        }
    }

    private static async Task<(HttpStatusCode Status, string Page)> ServeRequestAsync(VisualHttp.Request request,
        Project project, TextWriter log, CancellationToken token, long? inspectorVersion = null,
        Dictionary<string, string>? submittedFields = null)
    {
        if (request.Route == "/" && request.Method is "GET" or "HEAD")
            return (HttpStatusCode.OK, project.Render(inspectorVersion: inspectorVersion));
        if (request.Route is not ("/" or "/event"))
            throw new VisualHttp.RequestException(HttpStatusCode.NotFound, "Page not found.");
        if (request.Route != "/event" || request.Method != "POST")
            throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Use GET / or POST /event.",
                request.Route == "/" ? "GET, HEAD" : "POST");
        Dictionary<string, string> fields = submittedFields ?? ReadEventFields(request);
        VisualHttp.RequireFormToken(fields, project.FormToken);
        bool replaceInput = fields.TryGetValue(VisualMarkup.InputHandlerField, out string? inputHandler);
        bool showFeedback = fields.TryGetValue(VisualMarkup.HandlerField, out string? feedbackHandler);
        string? name = replaceInput ? inputHandler : feedbackHandler;
        if (replaceInput == showFeedback || name is null || !project.Markup.AllowsHandler(name, replaceInput) ||
            !project.Handlers.TryGetValue(name, out FunctionStatement? handler))
            throw new VisualHttp.RequestException(HttpStatusCode.BadRequest, "This action is not declared in the visual project.");

        string input = fields.GetValueOrDefault("input", "");
        var values = FieldValues(fields, project.Markup);
        foreach (string key in fields.Keys)
            if (key.StartsWith(VisualMarkup.FieldPrefix, StringComparison.Ordinal) &&
                !values.ContainsKey(key[VisualMarkup.FieldPrefix.Length..]))
                throw new VisualHttp.RequestException(HttpStatusCode.BadRequest, "Unknown form field.");
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(token);
        execution.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            Preview? preview = project.Preview;
            if (preview is not null && !project.Markup.HasTextBox)
            {
                int counter = await Task.Run(() => preview.Runtime.InvokeCounter(handler, preview.Counter, execution.Token),
                    execution.Token).ConfigureAwait(false);
                execution.Token.ThrowIfCancellationRequested();
                preview.Counter = counter;
                return (HttpStatusCode.OK, project.Render(inspectorVersion: inspectorVersion));
            }

            string? message = await Task.Run(() => preview is null
                ? Interpreter.InvokeVisualHandler(project.Program, project.EntryPath, handler, input, execution.Token, values)
                : preview.Runtime.InvokeText(handler, input, execution.Token, requireText: !replaceInput), execution.Token).ConfigureAwait(false);
            if (message is { Length: > 32_768 })
                throw new LanguageException(handler.Span, "The visual handler response exceeds 32,768 characters.");
            string nextInput = replaceInput ? message ?? input : input;
            if (preview is not null)
            {
                execution.Token.ThrowIfCancellationRequested();
                preview.Input = nextInput;
                if (!replaceInput)
                    preview.Result = message;
            }
            return (HttpStatusCode.OK, project.Render(replaceInput ? null : message, nextInput, inspectorVersion, values));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && execution.IsCancellationRequested)
        {
            return (HttpStatusCode.ServiceUnavailable, project.RenderFailure("Dogodek je trajal predolgo.", input, inspectorVersion, values));
        }
        catch (Exception exception) when (exception is LanguageException or ArithmeticException or IOException or
            UnauthorizedAccessException or ArgumentException)
        {
            await log.WriteLineAsync($"Visual handler '{name}' failed. {exception.Message}").ConfigureAwait(false);
            return (HttpStatusCode.InternalServerError, project.RenderFailure("Izvajanje dogodka ni uspelo.", input, inspectorVersion, values));
        }
    }

    // A previous inspector revision may have different fields. Check keys against the
    // layout only after matching the form token so a stale submission can recover.
    private static Dictionary<string, string> ReadEventFields(VisualHttp.Request request) =>
        VisualHttp.ReadForm(request, static key =>
            key is VisualMarkup.HandlerField or VisualMarkup.InputHandlerField or "token" or "input" ||
            key.StartsWith(VisualMarkup.FieldPrefix, StringComparison.Ordinal) &&
            VisualMarkup.IsIdentifier(key[VisualMarkup.FieldPrefix.Length..]));

    // Only application fields enter the interpreter, in layout order. Missing fields are empty.
    private static Dictionary<string, string> FieldValues(Dictionary<string, string> form, VisualMarkup markup) =>
        markup.FieldNames.ToDictionary(key => key, key => form.GetValueOrDefault(VisualMarkup.FieldPrefix + key, ""),
            StringComparer.Ordinal);

    private sealed record Project(VisualMarkup Markup, string EntryPath, IReadOnlyList<Statement> Program,
        Dictionary<string, FunctionStatement> Handlers, string FormToken, Preview? Preview, Dictionary<string, string> ButtonImages)
    {
        internal string Render(string? message = null, string? input = null, long? inspectorVersion = null,
            IReadOnlyDictionary<string, string>? values = null) => Preview is { } preview
            ? Markup.Render(preview.Result, preview.Input, FormToken, freestanding: true, counter: preview.Counter, buttonImageSource: GetImage)
            : Markup.Render(message, input, FormToken, buttonImageSource: GetImage, inspectorVersion: inspectorVersion,
                fieldValues: values);

        internal string RenderFailure(string notice, string input, long? inspectorVersion, IReadOnlyDictionary<string, string> values) => Preview is { } preview
            ? Markup.Render(preview.Result, preview.Input, FormToken, freestanding: true, counter: preview.Counter, notice: notice,
                buttonImageSource: GetImage)
            : Render(notice, input, inspectorVersion, values);

        private string? GetImage(string path) => ButtonImages.GetValueOrDefault(path);
    }

    private sealed class Preview(Interpreter.VisualSession runtime) : IDisposable
    {
        internal Interpreter.VisualSession Runtime { get; } = runtime;
        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal int Counter { get; set; }
        internal string? Input { get; set; }
        internal string? Result { get; set; }

        public void Dispose() => Gate.Dispose();
    }
}
