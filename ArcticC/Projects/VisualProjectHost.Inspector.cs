using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Projects;

internal static partial class VisualProjectHost
{
    private sealed class InspectorPreview(Project initial, string layout) : IDisposable
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(600);
        private const int PreviousTokenLimit = 4;
        private const int ModuleLimit = 64;
        private const long ModuleByteLimit = 4L * SourceLimit;

        private readonly SemaphoreSlim gate = new(1, 1);
        private InspectorRevision revision = new(initial with { FormToken = NewFormToken() }, 0, null, []);
        private FileRevision? attempted;
        private long lastCheck;

        internal async Task<VisualHttp.Response> ServeAsync(VisualHttp.Request request, TextWriter log, CancellationToken stop)
        {
            bool isEvent = request.Route == VisualLayoutInspector.EventPath;
            if (isEvent)
            {
                if (request.Method != "POST")
                    throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Use POST.", "POST");
            }
            else
                RequireReadMethod(request);

            Dictionary<string, string>? fields = isEvent ? ReadEventFields(request) : null;
            InspectorRevision current = await RefreshAsync(force: isEvent, stop).ConfigureAwait(false);
            if (request.Route == VisualLayoutInspector.StatePath)
                return VisualHttp.Response.Text(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    version = current.Version,
                    diagnostic = current.Diagnostic,
                }), "application/json");

            if (fields is null)
                return InspectorPage(HttpStatusCode.OK, current.Project.Render(inspectorVersion: current.Version));

            string? submittedToken = fields.GetValueOrDefault("token");
            string input = fields.GetValueOrDefault("input", "");
            if (current.PreviousTokens.Any(token => VisualHttp.MatchesFormToken(submittedToken, token)))
            {
                const string message = "Predogled se je medtem osvežil. Vnos je ohranjen. Ponovi dejanje.";
                return InspectorPage(HttpStatusCode.Conflict,
                    current.Project.RenderFailure(message, input, current.Version, FieldValues(fields, current.Project.Markup)));
            }

            VisualHttp.RequireFormToken(fields, current.Project.FormToken);
            if (current.Version == 0)
            {
                const string message = "Predogled čaka na veljavno različico. Vnos je ohranjen.";
                return InspectorPage(HttpStatusCode.Conflict,
                    current.Project.RenderFailure(message, input, current.Version, FieldValues(fields, current.Project.Markup)));
            }

            // This local reference stays valid even if another tab publishes a revision during the handler.
            var (status, page) = await ServeRequestAsync(request with { Route = "/event" },
                current.Project, log, stop, current.Version, fields).ConfigureAwait(false);
            return InspectorPage(status, page);
        }

        private static VisualHttp.Response InspectorPage(HttpStatusCode status, string page) =>
            VisualHttp.Response.Text(status, page, "text/html", inspector: true);

        private async Task<InspectorRevision> RefreshAsync(bool force, CancellationToken stop)
        {
            await gate.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                if (!force && lastCheck != 0 && Stopwatch.GetElapsedTime(lastCheck) < PollInterval)
                    return revision;
                lastCheck = Stopwatch.GetTimestamp();

                FileRevision? observed = null;
                try
                {
                    FileRevision before = ObserveFiles();
                    observed = before;
                    if (before == attempted)
                        return revision;

                    VisualMarkup markup = VisualMarkup.Load(layout);
                    ValidateHostedMarkup(markup, layout);
                    IReadOnlyList<Statement> program = ParseSource(initial.EntryPath);
                    Dictionary<string, FunctionStatement> handlers = FindHandlers(markup, program, initial.EntryPath);
                    program = FreezeImports(program, stop);
                    Dictionary<string, string> images = LoadButtonImages(markup.Root, layout);
                    stop.ThrowIfCancellationRequested();

                    // An editor can replace one or both files while parsing is in progress. Try again on the next poll.
                    if (before != ObserveFiles())
                        return revision;

                    var project = new Project(markup, initial.EntryPath, program, handlers, NewFormToken(), null, images);
                    var recentTokens = revision.PreviousTokens.Prepend(revision.Project.FormToken).Take(PreviousTokenLimit).ToArray();
                    revision = new InspectorRevision(project, revision.Version + 1, null, recentTokens);
                    attempted = before;
                }
                catch (Exception exception) when (exception is LanguageException or VisualMarkupException or IOException or
                    UnauthorizedAccessException or DecoderFallbackException or ProjectManifestException)
                {
                    // A missing file or sharing violation can be transient even without a new timestamp.
                    attempted = exception is IOException or UnauthorizedAccessException ? null : observed;
                    string message = exception.Message;
                    revision = revision with { Diagnostic = message.Length > 800 ? message[..800] + "…" : message };
                }

                return revision;
            }
            finally
            {
                gate.Release();
            }
        }

        private IReadOnlyList<Statement> FreezeImports(IReadOnlyList<Statement> program, CancellationToken stop)
        {
            int files = 0;
            long bytes = 0;
            return ModuleLoader.Expand(program, initial.EntryPath, readSourceModule: path =>
            {
                if (++files > ModuleLimit || (bytes += new FileInfo(path).Length) > ModuleByteLimit)
                    throw new IOException("The live visual preview supports up to 64 imported sources and 4 MiB of imported source files.");
                return ParseSource(path);
            }, cancellationToken: stop);
        }

        private static IReadOnlyList<Statement> ParseSource(string path) => Parser.Parse(Lexer.Tokenize(ReadSource(path), path));

        private FileRevision ObserveFiles() => new(FileStamp.Read(layout), FileStamp.Read(initial.EntryPath));

        public void Dispose() => gate.Dispose();

        private sealed record InspectorRevision(Project Project, long Version, string? Diagnostic, string[] PreviousTokens);

        private readonly record struct FileRevision(FileStamp Layout, FileStamp Source);

        private readonly record struct FileStamp(long Length, DateTime WriteTimeUtc, DateTime CreationTimeUtc)
        {
            internal static FileStamp Read(string path)
            {
                var file = new FileInfo(path);
                return file.Exists ? new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc) : new(-1, default, default);
            }
        }
    }
}
