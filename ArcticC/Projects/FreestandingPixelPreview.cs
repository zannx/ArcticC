using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using ArcticC.Compiler;

namespace ArcticC.Projects;

internal static class FreestandingPixelPreview
{
    private const string FrameRoute = "/frame.png";
    private const string VersionedFrameRoute = FrameRoute + "?generation=";

    internal static Task RunAsync(FreestandingReloadingPreview session, string address, int port, TextWriter output,
        CancellationToken token, Action<Uri>? onReady = null)
    {
        IPAddress binding = VisualHttp.ParseAddress(address);
        if (!IPAddress.IsLoopback(binding))
            throw new ArgumentException("The pixel preview only listens on a loopback IPv4 address.", nameof(address));

        string formToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        return VisualHttp.ListenAsync(binding, port, output,
            (request, log, stop) => ServeAsync(request, session, formToken, log, stop), token, onReady);
    }

    private static async Task<VisualHttp.Response> ServeAsync(VisualHttp.Request request, FreestandingReloadingPreview session,
        string formToken, TextWriter log, CancellationToken token)
    {
        bool versionedFrame = request.Route.StartsWith(VersionedFrameRoute, StringComparison.Ordinal);
        bool frameRoute = request.Route == FrameRoute || versionedFrame;
        try
        {
            if (request.Method is "GET" or "HEAD")
            {
                switch (request.Route)
                {
                    case "/":
                        return VisualHttp.Response.Text(HttpStatusCode.OK, Page(formToken), "text/html", pixelPreview: true);
                    case "/preview.js":
                        return VisualHttp.Response.Text(HttpStatusCode.OK, Script, "text/javascript", pixelPreview: true);
                    case "/status":
                        var status = session.Status;
                        string body = JsonSerializer.Serialize(new
                        {
                            generation = status.Generation,
                            phase = status.Phase,
                            message = status.Message,
                        });
                        return VisualHttp.Response.Text(HttpStatusCode.OK, body, "application/json", pixelPreview: true);
                }

                if (frameRoute)
                {
                    int? generation = versionedFrame ? ParseGeneration(request.Route[VersionedFrameRoute.Length..]) : null;
                    if (generation is not null && generation != session.Status.Generation)
                        return StaleFrame();

                    var frame = await session.CaptureAsync(token).ConfigureAwait(false);
                    return generation is null || generation == session.Status.Generation
                        ? new VisualHttp.Response(HttpStatusCode.OK, "image/png", frame, PixelPreview: true)
                        : StaleFrame();
                }
            }
            if (request.Route == "/input" && request.Method == "POST")
            {
                bool sent = await SendInputAsync(request, session, formToken, token).ConfigureAwait(false);
                return sent
                    ? new VisualHttp.Response(HttpStatusCode.NoContent, "text/plain", ReadOnlyMemory<byte>.Empty)
                    : StaleFrame();
            }
        }
        catch (IOException exception) when (!token.IsCancellationRequested)
        {
            await log.WriteLineAsync($"QEMU preview {request.Method} {request.Route}: {exception.Message}").ConfigureAwait(false);
            throw new VisualHttp.RequestException(HttpStatusCode.ServiceUnavailable, "Predogled QEMU ni na voljo.");
        }

        if (request.Route == "/input")
            throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Use POST /input.", "POST");
        if (frameRoute || request.Route is "/" or "/preview.js" or "/status")
            throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Use GET or HEAD.", "GET, HEAD");
        throw new VisualHttp.RequestException(HttpStatusCode.NotFound, "Page not found.");
    }

    private static Task<bool> SendInputAsync(VisualHttp.Request request, FreestandingReloadingPreview session,
        string formToken, CancellationToken token)
    {
        Dictionary<string, string> fields = VisualHttp.ReadForm(request, "token", "action", "x", "y", "key", "generation");
        VisualHttp.RequireFormToken(fields, formToken);
        int? generation = fields.Remove("generation", out string? value) ? ParseGeneration(value) : null;
        string? action = fields.GetValueOrDefault("action");
        switch (action)
        {
            case "click" or "right-click" when fields.Count == 4 &&
                TryCoordinate(fields, "x", FreestandingVisualLayout.ScreenWidth, out int x) &&
                TryCoordinate(fields, "y", FreestandingVisualLayout.ScreenHeight, out int y):
                return session.ClickAsync(x, y, generation, token, rightButton: action == "right-click");
            case "key" when fields.Count == 3 && fields.TryGetValue("key", out string? key) && FreestandingQemuSession.IsSupportedKey(key):
                return session.KeyAsync(key, generation, token);
            default:
                throw new VisualHttp.RequestException(HttpStatusCode.BadRequest, "Invalid framebuffer input.");
        }
    }

    private static VisualHttp.Response StaleFrame() =>
        VisualHttp.Response.Text(HttpStatusCode.Conflict, "Osveži predogled in poskusi znova.", pixelPreview: true);

    private static int ParseGeneration(string value)
    {
        if (!value.Contains('\0') &&
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int generation) && generation > 0)
            return generation;

        throw new VisualHttp.RequestException(HttpStatusCode.BadRequest, "Invalid framebuffer generation.");
    }

    private static bool TryCoordinate(Dictionary<string, string> fields, string name, int limit, out int coordinate)
    {
        coordinate = 0;
        return fields.TryGetValue(name, out string? text) && !text.Contains('\0') &&
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out coordinate) &&
            coordinate >= 0 && coordinate < limit;
    }

    private static string Page(string formToken) => FormattableString.Invariant($$"""
        <!doctype html>
        <html lang="sl">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>ArcticC · QEMU</title>
        <style>
        :root { color-scheme: dark; font: 14px system-ui, sans-serif; color: #e6ecf3; background: #0e1721; }
        body { margin: 0; padding: 1rem; }
        main { width: min({{FreestandingVisualLayout.ScreenWidth}}px, 100%); margin: 0 auto; }
        p { min-height: 1.5em; margin: 0 0 .65rem; }
        img { display: block; width: 100%; height: auto; background: #070b10; cursor: crosshair;
              aspect-ratio: {{FreestandingVisualLayout.ScreenWidth}} / {{FreestandingVisualLayout.ScreenHeight}}; }
        img:focus { outline: 2px solid #6ddbc9; outline-offset: 3px; }
        </style>
        <script type="module" src="/preview.js"></script>
        </head>
        <body><main>
        <p id="status" role="status">Povezovanje s QEMU …</p>
        <img id="screen" alt="Zaslon ArcticC OS v QEMU" aria-describedby="status" data-token="{{formToken}}"
             width="{{FreestandingVisualLayout.ScreenWidth}}" height="{{FreestandingVisualLayout.ScreenHeight}}"
             tabindex="0" draggable="false">
        </main></body></html>
        """);

    private const string Script = """
        const screen = document.querySelector("#screen");
        const status = document.querySelector("#status");
        const keys = new Set(["Backspace", "Enter", "Escape", "Tab", "ArrowLeft", "ArrowRight",
            "ArrowUp", "ArrowDown", "Home", "End", "Delete", "PageUp", "PageDown"]);
        const shortcuts = new Map([
            ["Ctrl+a", "Ctrl+a"],
            ["Ctrl+c", "ControlC"],
            ["Ctrl+v", "Ctrl+v"],
            ["Ctrl+Shift+n", "Ctrl+Shift+n"],
            ["Shift+F10", "Shift+F10"],
            ["F2", "F2"]
        ]);
        let queue = Promise.resolve();
        let framePending = false;
        let frameUrl;
        let frameGeneration = 0;
        let previewState;

        function showStatus(message) {
            if (status.textContent !== message) status.textContent = message;
        }

        function showFocus() {
            if (previewState?.phase === "building") {
                showStatus("Prevajanje shranjenih sprememb …");
                return;
            }
            if (previewState?.phase === "restarting") {
                showStatus("Zaganjanje osveženega predogleda …");
                return;
            }
            if (previewState?.phase === "error") {
                showStatus(previewState.message || "Predogleda ni bilo mogoče osvežiti.");
                return;
            }
            const active = document.activeElement === screen;
            showStatus(active ? "Tipkovnica je usmerjena v QEMU." : "Klikni sliko za miško in tipkovnico.");
        }

        async function updatePreviewState() {
            const response = await fetch("/status", { cache: "no-store" });
            if (!response.ok) throw new Error("status");
            previewState = await response.json();
            showFocus();
        }

        function enqueue(action) {
            queue = queue.then(action).catch(() => {
                showStatus("Povezava s predogledom QEMU ni na voljo.");
            });
        }

        function refresh() {
            if (framePending || document.hidden) return;
            framePending = true;
            enqueue(async () => {
                try {
                    await updatePreviewState();
                    const { generation, phase } = previewState;
                    if (phase === "restarting" || generation <= 0) return;

                    const response = await fetch(`/frame.png?generation=${generation}`, { cache: "no-store" });
                    if (response.status === 409 || response.status === 503) {
                        await updatePreviewState();
                        if (response.status === 409 || previewState.phase !== "ready") return;
                    }
                    if (!response.ok) throw new Error("frame");

                    const nextUrl = URL.createObjectURL(await response.blob());
                    const previousUrl = frameUrl;
                    if (frameGeneration !== generation) frameGeneration = 0;
                    screen.src = nextUrl;
                    frameUrl = nextUrl;
                    try {
                        await screen.decode();
                        frameGeneration = generation;
                    } finally {
                        if (previousUrl) URL.revokeObjectURL(previousUrl);
                    }
                } finally {
                    framePending = false;
                }
            });
        }

        function send(fields) {
            const generation = frameGeneration;
            if (generation === 0 || previewState?.phase === "restarting") return;

            enqueue(async () => {
                if (frameGeneration !== generation) return;
                const body = new URLSearchParams({ token: screen.dataset.token, generation, ...fields });
                const response = await fetch("/input", { method: "POST", body });
                if (response.status === 409) {
                    frameGeneration = 0;
                    refresh();
                    return;
                }
                if (!response.ok) throw new Error("input");
                refresh();
            });
        }

        function sendClick(event, action) {
            screen.focus({ preventScroll: true });
            const bounds = screen.getBoundingClientRect();
            const width = screen.naturalWidth;
            const height = screen.naturalHeight;
            if (!width || !height) return;
            const x = Math.floor((event.clientX - bounds.left) * width / bounds.width);
            const y = Math.floor((event.clientY - bounds.top) * height / bounds.height);
            if (x >= 0 && x < width && y >= 0 && y < height) send({ action, x, y });
        }

        screen.addEventListener("click", event => sendClick(event, "click"));
        screen.addEventListener("mousedown", event => {
            if (event.button !== 2) return;
            event.preventDefault();
            sendClick(event, "right-click");
        });
        screen.addEventListener("contextmenu", event => event.preventDefault());
        screen.addEventListener("keydown", event => {
            if (!event.altKey && !event.metaKey) {
                const key = event.key.length === 1 ? event.key.toLowerCase() : event.key;
                const chord = `${event.ctrlKey ? "Ctrl+" : ""}${event.shiftKey ? "Shift+" : ""}${key}`;
                const shortcut = shortcuts.get(chord);
                if (shortcut) {
                    event.preventDefault();
                    send({ action: "key", key: shortcut });
                    return;
                }
            }
            const slovenian = /^[ČčŠšŽž]$/.test(event.key);
            const altGrLetter = slovenian && event.getModifierState("AltGraph");
            if (event.metaKey || (event.ctrlKey || event.altKey) && !altGrLetter || event.key === "Tab" && event.shiftKey) return;
            if (!keys.has(event.key) && !slovenian && !/^[ -~]$/.test(event.key)) return;
            event.preventDefault();
            send({ action: "key", key: event.key });
        });
        screen.addEventListener("focus", showFocus);
        screen.addEventListener("blur", showFocus);
        document.addEventListener("visibilitychange", refresh);
        window.addEventListener("pagehide", () => { if (frameUrl) URL.revokeObjectURL(frameUrl); });
        setInterval(refresh, 450);
        refresh();
        """;
}
