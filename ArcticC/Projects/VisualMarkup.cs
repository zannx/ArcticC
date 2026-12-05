using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml;
using System.Xml.Linq;

namespace ArcticC.Projects;

internal sealed record VisualStarFlight(int FromX, int FromY, int ToX, int ToY);
internal enum VisualMotionEasing { Linear, EaseIn, EaseOut, EaseInOut }
internal sealed record VisualMotionPoint(int X, int Y, int DurationMs, VisualMotionEasing Easing);
internal sealed record VisualLayoutWarning(int Line, int Column, string Message);

internal sealed class VisualMarkup
{
    internal const int MaxWidgetSize = 1600;
    internal const int MinFontSize = 8;
    internal const int MaxFontSize = 128;
    internal const int MinLetterSpacing = -3;
    internal const int MaxLetterSpacing = 8;
    internal const int MaxCornerRadius = 128;
    internal const int MaxWallpaperLayers = 24;
    internal const int DefaultWallpaperCanvasWidth = 1024;
    internal const int DefaultWallpaperCanvasHeight = 768;
    internal const int MaxWallpaperCanvasDimension = 2048;
    internal const int MaxWallpaperXy = 4096;
    internal const int MaxWallpaperLayerWidth = 2048;
    internal const int MaxWallpaperLayerHeight = MaxWallpaperCanvasDimension;
    internal const int MinWallpaperZIndex = -32768;
    internal const int MaxWallpaperZIndex = 32767;
    internal const int MaxWallpaperAnimationSize = 192;
    private const int MaxWallpaperAnimationInterval = 86400;
    private const int MaxWallpaperAnimationDuration = 10000;
    internal const int MaxBootAnimationX = 1023;
    internal const int MaxBootAnimationY = 767;
    internal const int MinBootFrameMs = 20;
    internal const int MaxBootFrameMs = 1000;
    internal const string ClockHourMinuteFormat = "HH:mm";
    internal const string ClockHourMinuteSecondFormat = "HH:mm:ss";
    internal const string ClockDayMonthYearDottedFormat = "dd.MM.yyyy";
    internal const string ClockDayMonthYearSlashedFormat = "dd/MM/yyyy";
    internal const string ClockYearMonthDayFormat = "yyyy-MM-dd";
    internal const string CounterToken = "{counter}";
    internal const string ResultToken = "{result}";
    internal const string ZoomToken = "{zoom}";
    internal const string HandlerField = "handler";
    internal const string InputHandlerField = "inputHandler";
    internal static IReadOnlyList<string> FormOnlyAttributes { get; } =
    [
        "TitleBarBackground", "TitleBarForeground", "ControlBackground", "ControlForeground", "CloseBackground",
        "OnMinimize", "OnMaximize", "OnRestore", "OnClose",
    ];
    private const int MaxLayoutCharacters = 64 * 1024;
    private const int MaxWidgetDepth = 24;
    private const int MaxMotionPoints = 32;
    private const int MinMotionDurationMs = 20;
    private const int MaxMotionDurationMs = 10_000;
    private const string Styles = """
        <style>
        :root { color-scheme: light; font-family: system-ui, sans-serif; color: #172433; background: #edf2f2; }
        body { margin: 0; padding: clamp(1rem, 7vw, 4rem); }
        main { box-sizing: border-box; max-width: 39rem; margin: 0 auto; padding: clamp(1.25rem, 5vw, 2.75rem);
               background: #fff; border: 1px solid #d5e0df; border-radius: 1rem; }
        h1 { margin: 0 0 1.5rem; font-size: clamp(1.7rem, 6vw, 2.4rem); line-height: 1.15; }
        h1, p, label, output { overflow-wrap: anywhere; }
        form, .stack { display: grid; gap: 1rem; }
        .stack-horizontal { display: flex; flex-direction: row; justify-content: center; align-items: center; }
        .tab-strip { display: flex; gap: .3rem; align-items: stretch; overflow-x: auto; }
        .tab-strip [role="tab"] { display: flex; align-items: center; gap: .6rem; }
        .tab-strip [aria-selected="true"] { background: #dcebe8; border-color: #14554e; }
        p { margin: 0; line-height: 1.5; }
        label { display: grid; gap: .4rem; font-weight: 600; }
        input, textarea, button { box-sizing: border-box; min-height: 2.75rem; padding: .6rem .8rem;
                        border: 1px solid #79918f; border-radius: .45rem; font: inherit; letter-spacing: inherit; }
        input, textarea { width: 100%; }
        textarea { resize: vertical; }
        button { justify-self: start; border-color: #14554e; background: #14554e; color: #fff; cursor: pointer; }
        button:hover { background: #0e453f; }
        button:disabled { border-color: #bac9c8; background: #edf2f2; color: #556765; cursor: default; }
        button.image-button { display: inline-grid; place-items: center; width: 104px; height: 44px;
                              padding: 4px 6px; overflow: hidden; }
        .image-button img { display: block; width: 100%; height: 100%; min-width: 0; min-height: 0;
                            max-width: 192px; max-height: 192px; object-fit: scale-down; }
        button.image-launcher { grid-template-columns: 22px 1fr; justify-items: start; gap: .55rem; text-align: left; }
        :focus-visible { outline: 3px solid #067c71; outline-offset: 3px; }
        output { display: block; margin-top: 1.25rem; padding: .8rem 1rem; border-radius: .45rem;
                 background: #e4f2ee; white-space: pre-wrap; }
        .boot-preview { box-sizing: border-box; display: grid; min-height: 100vh; place-items: center; background: #dce7e8; }
        .boot-preview main { width: min(520px, 100%); border: 0; border-radius: 0; padding: 20px; }
        .boot-preview h1 { margin: 0 0 12px; }
        .boot-preview form, .boot-preview .stack { gap: 12px; justify-items: center; }
        .boot-preview .stack { box-sizing: border-box; width: 100%; padding: 12px; }
        .boot-preview h1, .boot-preview p { text-align: center; }
        .boot-preview p { width: 100%; }
        .boot-preview label { width: 100%; }
        .boot-preview input, .boot-preview textarea, .boot-preview button { border-radius: 0; }
        .boot-preview button { justify-self: center; }
        .boot-preview output { color: #172433; }
        .workspace-preview { display: block; min-height: 100dvh; padding: 0; }
        .workspace-preview main { width: 100% !important; height: auto !important; min-height: 100dvh;
                                  max-width: none !important; border: 0; border-radius: 0; }
        </style>
        """;
    private const string FormStyles = """
        <style>
        main.arctic-form { display: flex; flex-direction: column; padding: 0; width: min(520px, 100%);
                           max-width: 100%; max-height: calc(100dvh - 2rem); overflow: hidden; }
        .arctic-form > header { display: flex; align-items: center; justify-content: space-between;
                                color: var(--form-title-foreground, #fff);
                                background: var(--form-title-background, #193744); }
        .arctic-form > header h1 { margin: 0; padding: 0.35rem 0.75rem; min-width: 0; font-size: 1.15rem;
                                  overflow: hidden; text-overflow: ellipsis; white-space: nowrap; text-align: left; }
        .arctic-form-actions { display: flex; align-self: stretch; flex: none; }
        .arctic-form-actions label { display: grid; place-items: center; padding: 0.35rem;
                                     width: 2rem; cursor: pointer; font-size: 1.1rem;
                                     color: var(--form-control-foreground, inherit);
                                     background: var(--form-control-background, transparent); }
        .arctic-form-actions label[for="arctic-form-closed"] { background: var(--form-close-background,
          var(--form-control-background, transparent)); }
        .arctic-form-actions label:hover { background: var(--form-control-background, #2f5868); }
        .arctic-form-actions label[for="arctic-form-closed"]:hover { background: var(--form-close-background, #9c3336); }
        .arctic-form-client { min-height: 0; overflow: auto; padding: clamp(0.9rem, 3vw, 1.75rem); }
        .arctic-form-option { position: absolute; width: 1px; height: 1px; margin: 0;
                              padding: 0; overflow: hidden; clip-path: inset(50%); }
        .arctic-form-dock, .arctic-form-dock label, .arctic-form-unmaximize { display: none; }
        .arctic-form-dock label { width: fit-content; margin: auto; padding: 0.55rem 1rem;
                                  border-radius: 0.4rem; color: white; background: #14554e; cursor: pointer; }
        #arctic-form-maximized:checked ~ main.arctic-form { position: fixed; inset: 0; width: 100% !important;
          height: 100% !important; max-height: 100%; border: 0; border-radius: 0; }
        #arctic-form-maximized:checked ~ main .arctic-form-maximize { display: none; }
        #arctic-form-maximized:checked ~ main .arctic-form-unmaximize { display: inline; }
        #arctic-form-minimized:checked ~ main.arctic-form, #arctic-form-closed:checked ~ main.arctic-form,
        body:has(#arctic-form-minimized:checked) #arctic-form-closed,
        body:has(#arctic-form-closed:checked) #arctic-form-minimized,
        body:has(#arctic-form-minimized:checked, #arctic-form-closed:checked) #arctic-form-maximized { display: none; }
        #arctic-form-minimized:checked ~ .arctic-form-dock,
        #arctic-form-minimized:checked ~ .arctic-form-dock [for="arctic-form-minimized"],
        #arctic-form-closed:checked ~ .arctic-form-dock,
        #arctic-form-closed:checked ~ .arctic-form-dock [for="arctic-form-closed"] { display: block; }
        #arctic-form-minimized:focus-visible ~ * label[for="arctic-form-minimized"],
        #arctic-form-maximized:focus-visible ~ * label[for="arctic-form-maximized"],
        #arctic-form-closed:focus-visible ~ * label[for="arctic-form-closed"] { outline: 2px solid #649dfa; outline-offset: -2px; }
        </style>
        """;
    private const string FormOptions = """
        <input type="checkbox" class="arctic-form-option" id="arctic-form-minimized" aria-label="Pomanjšaj ali obnovi obrazec">
        <input type="checkbox" class="arctic-form-option" id="arctic-form-maximized" aria-label="Preklopi povečanje obrazca">
        <input type="checkbox" class="arctic-form-option" id="arctic-form-closed" aria-label="Zapri ali odpri obrazec">
        """;
    private const string FormActions = """
        <div class="arctic-form-actions">
          <label for="arctic-form-minimized" title="Pomanjšaj" aria-hidden="true">−</label>
          <label for="arctic-form-maximized" title="Povečaj ali obnovi" aria-hidden="true">
            <span class="arctic-form-maximize">□</span><span class="arctic-form-unmaximize">❐</span>
          </label>
          <label for="arctic-form-closed" title="Zapri" aria-hidden="true">×</label>
        </div></header><div class="arctic-form-client">
        """;
    private const string FormDock = """
        <div class="arctic-form-dock">
          <label for="arctic-form-minimized" aria-hidden="true">Obnovi obrazec</label>
          <label for="arctic-form-closed" aria-hidden="true">Odpri obrazec</label>
        </div>
        """;

    private readonly IReadOnlySet<string> feedbackHandlers;
    private readonly IReadOnlySet<string> inputHandlers;

    private VisualMarkup(VisualDesignNode root, IReadOnlySet<string> feedbackHandlers, IReadOnlySet<string> inputHandlers,
        bool hasTextBox, bool hasPassword, bool hasDocumentTabs, VisualStarFlight? starFlight,
        IReadOnlyList<VisualLayoutWarning> layoutWarnings)
    {
        Root = root;
        this.feedbackHandlers = feedbackHandlers;
        this.inputHandlers = inputHandlers;
        Handlers = feedbackHandlers.Concat(inputHandlers).ToFrozenSet(StringComparer.Ordinal);
        HasTextBox = hasTextBox;
        HasPassword = hasPassword;
        HasDocumentTabs = hasDocumentTabs;
        HasConstraintLayout = ContainsConstraintLayout(root);
        StarFlight = starFlight;
        LayoutWarnings = layoutWarnings;
    }

    internal VisualDesignNode Root { get; }
    internal IReadOnlySet<string> Handlers { get; }
    internal bool HasTextBox { get; }
    internal bool HasPassword { get; }
    internal bool HasDocumentTabs { get; }
    internal bool HasConstraintLayout { get; }
    internal VisualStarFlight? StarFlight { get; }
    internal IReadOnlyList<VisualLayoutWarning> LayoutWarnings { get; }
    private static bool ContainsConstraintLayout(VisualDesignNode widget) =>
        widget.Kind == VisualWidgetKind.ConstraintLayout || widget.Children.Any(ContainsConstraintLayout);

    internal bool AllowsHandler(string name, bool replaceInput) =>
        (replaceInput ? inputHandlers : feedbackHandlers).Contains(name);

    internal static bool TryParseTabLabels(string value, out string[] labels)
    {
        labels = value.Split('|', StringSplitOptions.TrimEntries);
        return labels.Length is >= 2 and <= 6 && labels.All(label => label.Length > 0) &&
            labels.Distinct(StringComparer.Ordinal).Count() == labels.Length;
    }

    internal static VisualMarkup Load(string layoutPath)
    {
        using FileStream source = File.OpenRead(layoutPath);
        using XmlReader reader = XmlReader.Create(source, CreateReaderSettings());
        return Read(reader, layoutPath);
    }

    internal static XmlReaderSettings CreateReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxLayoutCharacters,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
    };

    internal static VisualMarkup Parse(string source, string layoutPath)
    {
        using var text = new StringReader(source);
        using XmlReader reader = XmlReader.Create(text, CreateReaderSettings());
        return Read(reader, layoutPath);
    }

    private static VisualMarkup Read(XmlReader reader, string layoutPath)
    {
        try
        {
            XDocument document = XDocument.Load(reader, LoadOptions.SetLineInfo);
            return new LayoutParser(layoutPath).Parse(document.Root);
        }
        catch (XmlException exception)
        {
            throw new VisualMarkupException($"{layoutPath}:{exception.LineNumber}:{exception.LinePosition}: {exception.Message}", exception);
        }
    }

    internal string Render(string? message = null, string? input = null, string? formToken = null,
        bool freestanding = false, int counter = 0, string? notice = null, Func<string, string?>? buttonImageSource = null,
        long? inspectorVersion = null)
    {
        bool inspect = inspectorVersion.HasValue;
        bool isForm = Root.Kind == VisualWidgetKind.Form;
        string titleText = Escape(Root.Text);
        var html = new StringBuilder("<!doctype html><html lang=\"sl\"><head><meta charset=\"utf-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(titleText).Append("</title>").Append(Styles);
        if (isForm)
            html.Append(FormStyles);
        if (HasConstraintLayout)
            html.Append(VisualConstraintBrowser.Styles).Append("<script defer src=\"")
                .Append(inspect ? VisualLayoutInspector.ConstraintPath : VisualConstraintBrowser.ScriptPath).Append("\"></script>");
        if (inspect)
            html.Append(VisualLayoutInspector.Styles).Append("<script defer src=\"")
                .Append(VisualLayoutInspector.ScriptPath).Append("\"></script>");
        html.Append("</head><body");
        if (inspect)
            html.Append(" data-layout-inspector=\"").Append(inspectorVersion.GetValueOrDefault().ToString(CultureInfo.InvariantCulture)).Append('"');
        if (Root.Workspace)
            html.Append(freestanding ? " class=\"boot-preview workspace-preview\"" : " class=\"workspace-preview\"");
        else if (freestanding)
            html.Append(" class=\"boot-preview\"");
        html.Append('>');
        if (isForm)
            html.Append(FormOptions).Append("<main class=\"arctic-form\"");
        else
            html.Append("<main");
        AppendInspectorAttributes(html, Root, inspect);
        AppendStyle(html, Root).Append(isForm ? "><header><h1" : "><h1");
        AppendStyle(html, fontSize: Root.FontSize).Append('>').Append(titleText).Append("</h1>");
        if (isForm)
            html.Append(FormActions);
        html.Append("<form action=\"").Append(inspect ? VisualLayoutInspector.EventPath : "/event")
            .Append("\" method=\"post\">");
        if (formToken is not null)
        {
            html.Append("<input type=\"hidden\" name=\"token\" value=\"").Append(Escape(formToken)).Append("\">");
        }

        string? marker = null;
        if (freestanding)
            marker = HasTextBox ? ResultToken : CounterToken;
        string boundValue = freestanding && !HasTextBox
            ? counter.ToString(CultureInfo.InvariantCulture)
            : message ?? string.Empty;
        bool hasBinding = RenderWidgets(html, Root.Children, input, marker, boundValue, buttonImageSource, inspect);
        html.Append("</form>");
        string? feedback = notice ?? (hasBinding ? null : message);
        if (feedback is not null)
            html.Append("<output aria-live=\"polite\">").Append(Escape(feedback)).Append("</output>");

        if (isForm)
            html.Append("</div></main>").Append(FormDock);
        else
            html.Append("</main>");
        if (inspect)
            html.Append(VisualLayoutInspector.Panel);
        return html.Append("</body></html>").ToString();
    }

    private static StringBuilder AppendInspectorAttributes(StringBuilder html, VisualDesignNode node, bool inspect)
    {
        if (!inspect)
            return html;
        html.Append(" data-arctic-widget=\"").Append(node.Id.ToString(CultureInfo.InvariantCulture))
            .Append("\" data-arctic-kind=\"").Append(node.Kind).Append("\" data-arctic-label=\"")
            .Append(Escape(node.Text)).Append('"');
        if (node.Constraints?.LayoutId is { } name)
            html.Append(" data-arctic-name=\"").Append(Escape(name)).Append('"');
        return html;
    }

    private static bool RenderWidgets(StringBuilder html, IReadOnlyList<VisualDesignNode> widgets, string? input,
        string? marker, string boundValue, Func<string, string?>? buttonImageSource, bool inspect, bool constraintChildren = false)
    {
        bool hasBinding = false;
        foreach (VisualDesignNode widget in widgets)
        {
            if (constraintChildren)
            {
                html.Append("<div class=\"constraint-slot\"");
                if (widget.Kind is VisualWidgetKind.Guideline or VisualWidgetKind.Barrier or VisualWidgetKind.Chain)
                    AppendInspectorAttributes(html.Append(" aria-hidden=\"true\""), widget, inspect);
                html.Append('>');
            }

            switch (widget.Kind)
            {
                case VisualWidgetKind.ConstraintLayout:
                    html.Append("<div class=\"constraint-layout\" data-constraint-layout=\"")
                        .Append(Escape(VisualConstraintBrowser.SerializePlan(widget.ConstraintLayout!))).Append('"');
                    AppendStyle(AppendInspectorAttributes(html, widget, inspect), widget).Append('>');
                    hasBinding |= RenderWidgets(html, widget.Children, input, marker, boundValue, buttonImageSource, inspect,
                        constraintChildren: true);
                    html.Append("</div>");
                    break;
                case VisualWidgetKind.StackPanel:
                    string element = widget.Orientation == VisualOrientation.Horizontal
                        ? "<div class=\"stack stack-horizontal\""
                        : "<div class=\"stack\"";
                    AppendStyle(AppendInspectorAttributes(html.Append(element), widget, inspect), widget).Append('>');
                    hasBinding |= RenderWidgets(html, widget.Children, input, marker, boundValue, buttonImageSource, inspect);
                    html.Append("</div>");
                    break;
                case VisualWidgetKind.TextBlock:
                    {
                        AppendInspectorAttributes(html.Append("<p"), widget, inspect);
                        string caption = widget.EditorStatus && string.IsNullOrEmpty(boundValue)
                            ? "Vr. 1  St. 1  0 znakov   UTF-8" : widget.Text;
                        if (marker is not null)
                            caption = caption.Replace(ZoomToken, "100", StringComparison.Ordinal);
                        if (marker is not null && caption.Contains(marker, StringComparison.Ordinal))
                        {
                            hasBinding = true;
                            caption = caption.Replace(marker, boundValue, StringComparison.Ordinal);
                            html.Append(" aria-live=\"polite\"");
                        }
                        AppendStyle(html, widget).Append('>').Append(Escape(caption)).Append("</p>");
                        break;
                    }
                case VisualWidgetKind.TextBox:
                    RenderInput(html, widget, input, marker is not null, inspect);
                    break;
                case VisualWidgetKind.InstalledApps:
                    AppendStyle(AppendInspectorAttributes(html.Append("<p"), widget, inspect), widget)
                        .Append(">Nameščene aplikacije v ArcticC OS</p>");
                    break;
                case VisualWidgetKind.WifiNetworks:
                    AppendStyle(AppendInspectorAttributes(html.Append("<p"), widget, inspect), widget)
                        .Append(">Omrežja Wi-Fi v ArcticC OS</p>");
                    break;
                case VisualWidgetKind.BrowserPage:
                    AppendStyle(AppendInspectorAttributes(html.Append("<p"), widget, inspect), widget)
                        .Append(">Spletna stran</p>");
                    break;
                case VisualWidgetKind.FileExplorer:
                    AppendStyle(AppendInspectorAttributes(html.Append("<p"), widget, inspect), widget)
                        .Append(">Datoteke na virtualnem disku ArcticC OS</p>");
                    break;
                case VisualWidgetKind.TabStrip:
                    AppendStyle(AppendInspectorAttributes(
                        html.Append("<div class=\"tab-strip\" role=\"tablist\" aria-label=\"Zavihki dokumentov\""), widget, inspect), widget).Append('>');
                    for (int index = 0; index < widget.TabLabels.Count; index++)
                    {
                        html.Append(index == 0 ? "<button type=\"button\" role=\"tab\" aria-selected=\"true\" disabled>" :
                            "<button type=\"button\" role=\"tab\" aria-selected=\"false\" disabled>");
                        html.Append(Escape(widget.TabLabels[index]));
                        if (widget.SaveDocument is not null)
                            html.Append(" <span aria-hidden=\"true\">×</span>");
                        html.Append("</button>");
                    }
                    if (widget.SaveDocument is not null)
                        html.Append("<button type=\"button\" aria-label=\"Nov zavihek\" disabled>+</button>");
                    html.Append("</div>");
                    break;
                case VisualWidgetKind.Button:
                {
                    if (widget.OpenLayout is null && widget.FileDialog == VisualFileDialog.None && widget.Handler is { } handler)
                        html.Append("<button type=\"submit\" name=\"")
                            .Append(widget.ResultTargetInput ? InputHandlerField : HandlerField)
                            .Append("\" value=\"").Append(Escape(handler)).Append('"');
                    else
                        html.Append("<button type=\"button\" disabled");
                    string caption = Escape(widget.Text);
                    string? source = widget.ButtonImage is { } image ? buttonImageSource?.Invoke(image) : null;
                    if (source is not null)
                        html.Append(widget.ShowButtonImageCaption ? " class=\"image-button image-launcher\" aria-label=\"" : " class=\"image-button\" aria-label=\"").Append(caption)
                            .Append("\" title=\"").Append(caption).Append('"');
                    AppendStyle(AppendInspectorAttributes(html, widget, inspect), widget).Append('>');
                    if (source is not null)
                    {
                        html.Append("<img src=\"").Append(Escape(source)).Append("\" alt=\"\">");
                        if (widget.ShowButtonImageCaption)
                            html.Append("<span>").Append(caption).Append("</span>");
                    }
                    else
                        html.Append(caption);
                    html.Append("</button>");
                    break;
                }
            }

            if (constraintChildren)
                html.Append("</div>");
        }
        return hasBinding;
    }

    private static void RenderInput(StringBuilder html, VisualDesignNode widget, string? input, bool freestanding, bool inspect)
    {
        html.Append(widget.ShowLabel ? "<label" : "<label class=\"input-without-label\"");
        AppendStyle(AppendInspectorAttributes(html, widget, inspect), width: freestanding ? widget.Width : null,
                fontSize: widget.FontSize, foreground: widget.Foreground, letterSpacing: widget.LetterSpacing)
            .Append('>');
        if (widget.ShowLabel)
            html.Append(Escape(widget.Text));

        string value = widget.Password ? string.Empty : Escape(input ?? string.Empty);
        if (widget.DocumentPath)
            html.Append("<input type=\"text\" disabled");
        else if (widget.Password)
            html.Append("<input type=\"password\" name=\"input\" autocomplete=\"off\"");
        else if (widget.Multiline)
            html.Append("<textarea name=\"input\" rows=\"8\"");
        else
            html.Append("<input type=\"text\" name=\"input\" value=\"").Append(value).Append('"');

        if (!widget.ShowLabel)
            html.Append(" aria-label=\"").Append(Escape(widget.Text)).Append('"');
        html.Append(" placeholder=\"").Append(Escape(widget.Placeholder ?? string.Empty)).Append('"');
        AppendStyle(html, widget.Width, widget.Height, widget.FontSize,
            FormattableString.Invariant($"#{ResolveInputForeground(widget):X6}"), widget.Background,
            cornerRadius: widget.CornerRadius).Append('>');

        // HTML ignores the first line break after textarea's opening tag.
        if (widget.Multiline)
            html.Append('\n').Append(value).Append("</textarea>");
        html.Append("</label>");
    }

    private static StringBuilder AppendStyle(StringBuilder html, VisualDesignNode widget) =>
        AppendStyle(html, widget.Width, widget.Height, widget.FontSize, widget.Foreground, widget.Background,
            widget.CornerRadius, widget.LetterSpacing, widget);

    private static StringBuilder AppendStyle(StringBuilder html, int? width = null, int? height = null,
        int? fontSize = null, string? foreground = null, string? background = null, int? cornerRadius = null,
        int? letterSpacing = null, VisualDesignNode? widget = null)
    {
        bool hasFormColors = widget is { Kind: VisualWidgetKind.Form } &&
            (widget.TitleBarBackground is not null || widget.TitleBarForeground is not null ||
             widget.ControlBackground is not null || widget.ControlForeground is not null || widget.CloseBackground is not null);
        if (width is null && height is null && fontSize is null && foreground is null && background is null &&
            cornerRadius is null && letterSpacing is null && !hasFormColors)
            return html;

        html.Append(" style=\"");
        if (width is not null || height is not null)
            html.Append("box-sizing:border-box;");
        if (width is int widthPixels)
            html.Append("width:").Append(widthPixels.ToString(CultureInfo.InvariantCulture)).Append("px;max-width:100%;");
        if (height is int heightPixels)
            html.Append("height:").Append(heightPixels.ToString(CultureInfo.InvariantCulture)).Append("px;min-height:0;");
        if (fontSize is int fontPixels)
            html.Append("font-size:").Append(fontPixels.ToString(CultureInfo.InvariantCulture)).Append("px;");
        if (letterSpacing is int spacing)
            html.Append("letter-spacing:").Append(spacing.ToString(CultureInfo.InvariantCulture)).Append("px;");
        if (foreground is not null)
            html.Append("color:").Append(foreground).Append(';');
        if (background is not null)
            html.Append("background-color:").Append(background).Append(';');
        if (cornerRadius is int radius)
            html.Append("border-radius:").Append(radius.ToString(CultureInfo.InvariantCulture)).Append("px;");
        if (hasFormColors && widget is not null)
        {
            AppendColor("--form-title-background", widget.TitleBarBackground);
            AppendColor("--form-title-foreground", widget.TitleBarForeground);
            AppendColor("--form-control-background", widget.ControlBackground);
            AppendColor("--form-control-foreground", widget.ControlForeground);
            AppendColor("--form-close-background", widget.CloseBackground);
        }
        return html.Append('"');

        void AppendColor(string property, string? color)
        {
            if (color is not null)
                html.Append(property).Append(':').Append(color).Append(';');
        }
    }

    private static string Escape(string value) => HtmlEncoder.Default.Encode(value);

    internal static int ResolveInputForeground(VisualDesignNode widget)
    {
        if (widget.InputForeground is { } explicitColor)
            return ParseRgb(explicitColor);

        return ContrastingInputForeground(widget.Background is { } background ? ParseRgb(background) : 0xFFFFFF);
    }

    internal static int ContrastingInputForeground(int background)
    {
        double luminance =
            0.2126 * LinearChannel((background >> 16) & 0xFF) +
            0.7152 * LinearChannel((background >> 8) & 0xFF) +
            0.0722 * LinearChannel(background & 0xFF);
        double blackContrast = (luminance + 0.05) / 0.05;
        double whiteContrast = 1.05 / (luminance + 0.05);
        return blackContrast >= whiteContrast ? 0x000000 : 0xFFFFFF;

        static double LinearChannel(int channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }
    }

    private static int ParseRgb(string value) => int.Parse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    internal static bool IsBootMediaPath(string value, bool image) =>
        !string.IsNullOrWhiteSpace(value) && value == value.Trim() &&
        !value.Any(char.IsControl) && value.IndexOfAny([':', '"', '<', '>', '|', '*', '?']) < 0 &&
        value.Split(['/', '\\']).All(part => part.Length != 0 && part[^1] is not (' ' or '.')) &&
        (!image || value.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

    internal static bool SupportsCornerRadius(VisualWidgetKind kind) => VisualExplorerParts.IsPart(kind) || kind is VisualWidgetKind.Window or
        VisualWidgetKind.Form or VisualWidgetKind.StackPanel or VisualWidgetKind.ConstraintLayout or VisualWidgetKind.TextBlock or VisualWidgetKind.TextBox or
        VisualWidgetKind.Button or VisualWidgetKind.TabStrip or VisualWidgetKind.WifiNetworks or VisualWidgetKind.BrowserPage;

    internal static bool IsButtonImagePath(string value) => IsBootMediaPath(value, image: true) &&
        value.Split(['/', '\\']).All(ProjectEntries.IsValidName);

    internal static bool IsWallpaperImagePath(string value) => IsBootMediaPath(value, image: false) &&
        (value.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || value.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) &&
        value.Split(['/', '\\']).All(ProjectEntries.IsValidName);

    internal static bool TryResolveWallpaperImagePath(string layoutDirectory, string image, [NotNullWhen(true)] out string? fullPath) =>
        TryResolveLayoutFile(layoutDirectory, IsWallpaperImagePath(image) ? image : null, out fullPath);

    internal static bool TryResolveButtonImagePath(string layoutDirectory, string image, [NotNullWhen(true)] out string? fullPath) =>
        TryResolveLayoutFile(layoutDirectory, IsButtonImagePath(image) ? image : null, out fullPath);

    internal static bool TryResolveApplicationLayoutPath(string layoutDirectory, string layout, [NotNullWhen(true)] out string? fullPath) =>
        TryResolveLayoutFile(layoutDirectory, IsApplicationLayoutPath(layout) ? layout : null, out fullPath);

    private static bool IsApplicationLayoutPath(string path)
    {
        string[] segments = path.Split(['/', '\\']);
        return segments.All(ProjectEntries.IsValidName) &&
            segments[^1].EndsWith(ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(segments[^1], ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryResolveLayoutFile(string layoutDirectory, string? name, [NotNullWhen(true)] out string? fullPath)
    {
        fullPath = null;
        if (name is null)
            return false;

        try
        {
            string directory = Path.GetFullPath(layoutDirectory);
            const FileAttributes unsupported = FileAttributes.ReparsePoint | FileAttributes.Device;
            if ((File.GetAttributes(directory) & (FileAttributes.Directory | unsupported)) != FileAttributes.Directory)
                return false;

            string[] segments = name.Split(['/', '\\']);
            string candidate = directory;
            for (int index = 0; index < segments.Length; index++)
            {
                candidate = Path.Combine(candidate, segments[index]);
                FileAttributes attributes = File.GetAttributes(candidate);
                bool isDirectory = (attributes & FileAttributes.Directory) != 0;
                if ((attributes & unsupported) != 0 || isDirectory != (index < segments.Length - 1))
                    return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private sealed class LayoutParser(string path)
    {
        private readonly HashSet<string> feedbackHandlers = new(StringComparer.Ordinal);
        private readonly List<VisualLayoutWarning> layoutWarnings = [];
        private readonly HashSet<string> inputHandlers = new(StringComparer.Ordinal);
        private readonly HashSet<VisualWidgetRole> roles = [];
        private bool isDesktop;
        private bool isBootLayout;
        private bool processWindow;
        private bool hasTextBox;
        private XElement? passwordField;
        private XAttribute? inputResultTarget;
        private XAttribute? fileDialogButton;
        private XAttribute? editorCommandButton;
        private XAttribute? editorStatus;
        private XAttribute? editorNewWindowButton;
        private XElement? documentPathField;
        private XElement? tabStrip;
        private bool hasClock;
        private bool hasWifiNetworks;
        private bool hasBrowserPage;
        private int nextWidgetId = 1;

        internal VisualMarkup Parse(XElement? root)
        {
            if (root is null || (root.Name != "Window" && root.Name != "Form"))
                throw Error(root, "Visual markup requires a Window or Form as its root element.");

            bool isForm = root.Name == "Form";
            if (isForm)
                CheckAttributes(root, ["Title", "Terminal", "ProcessWindow", "EditorWindows", .. FormOnlyAttributes]);
            else
                CheckAttributes(root, "Title", "Role", "StarFrom", "StarTo", "Accent", "OnShown", "OnReady",
                    "Image", "Animation", "AnimationImage", "AnimationX", "AnimationY", "FrameDurationMs", "Workspace", "ContextMenu", "Terminal",
                    "BackgroundImage", "ProcessWindow", "ShowShortcuts", "WallpaperCanvasWidth", "WallpaperCanvasHeight", "WallpaperFit");
            VisualWidgetRole role = ReadRole(root);
            if (role is not (VisualWidgetRole.None or VisualWidgetRole.Desktop))
                throw Error(root.Attribute("Role"), "A Window can only have the Desktop role.");
            isDesktop = role == VisualWidgetRole.Desktop;
            XAttribute? workspace = root.Attribute("Workspace");
            if (workspace is not null && isDesktop)
                throw Error(workspace, "Workspace is only supported on an application Window.");
            if (!isDesktop && root.Attribute("ContextMenu") is { } contextMenu)
                throw Error(contextMenu, "ContextMenu is only supported on a Desktop Window.");
            XAttribute? showShortcuts = root.Attribute("ShowShortcuts");
            if (!isDesktop && showShortcuts is not null)
                throw Error(showShortcuts, "ShowShortcuts is only supported on a Desktop Window.");
            XAttribute? backgroundImage = root.Attribute("BackgroundImage");
            if (backgroundImage is not null)
            {
                if (!isDesktop)
                    throw Error(backgroundImage, "BackgroundImage is only supported on a Desktop Window.");
                if (!IsWallpaperImagePath(backgroundImage.Value))
                    throw Error(backgroundImage, "BackgroundImage must be a relative PNG or SVG file inside the layout folder.");
            }
            XAttribute? wallpaperFit = root.Attribute("WallpaperFit");
            XAttribute? wallpaperOption = root.Attribute("WallpaperCanvasWidth") ?? root.Attribute("WallpaperCanvasHeight") ?? wallpaperFit;
            if (!isDesktop && wallpaperOption is not null)
                throw Error(wallpaperOption, $"{wallpaperOption.Name} is only supported on a Desktop Window.");
            bool? wallpaperCover = wallpaperFit?.Value switch
            {
                null => null,
                "Stretch" => false,
                "Cover" => true,
                _ => throw Error(wallpaperFit, "WallpaperFit must be 'Stretch' or 'Cover'."),
            };
            isBootLayout = string.Equals(Path.GetFileName(path), ProjectWorkspace.BootLayoutFileName, StringComparison.OrdinalIgnoreCase);
            if ((isDesktop || isBootLayout) && root.Attribute("Terminal") is { } terminal)
                throw Error(terminal, "Terminal is only supported on an application Window or Form.");
            bool isTerminal = ReadBoolean(root, "Terminal");
            if (isTerminal && root.Elements().FirstOrDefault() is { } child)
                throw Error(child, "A Terminal Window or Form cannot contain child elements.");
            bool fillsWorkspace = ReadBoolean(root, "Workspace");
            processWindow = ReadBoolean(root, "ProcessWindow");
            if (processWindow && (isDesktop || isBootLayout || isTerminal || fillsWorkspace))
                throw Error(root.Attribute("ProcessWindow"), "ProcessWindow requires a separate application Window or Form.");
            VisualStarFlight? starFlight = ReadStarFlight(root);
            string? image = ReadBootMediaPath(root, "Image", image: true);
            string? animation = ReadBootMediaPath(root, "Animation", image: false);
            string? animationImage = ReadBootMediaPath(root, "AnimationImage", image: true);
            int? animationX = ReadInteger(root, "AnimationX", 0, MaxBootAnimationX);
            int? animationY = ReadInteger(root, "AnimationY", 0, MaxBootAnimationY);
            int? frameDuration = ReadInteger(root, "FrameDurationMs", MinBootFrameMs, MaxBootFrameMs, " milliseconds");
            if (isDesktop && (image is not null || animation is not null || animationImage is not null))
                throw Error(root, "Image, Animation and AnimationImage are only supported on a boot Window.");
            if (animation is not null && animationImage is not null)
                throw Error(root.Attribute("AnimationImage"), "Choose either Animation or AnimationImage for a boot Window.");
            bool hasAnimation = animation is not null || animationImage is not null;
            if (!hasAnimation && (animationX is not null || animationY is not null))
                throw Error(root, "AnimationX and AnimationY require Animation or AnimationImage.");
            if ((animationX is null) != (animationY is null))
                throw Error(root, "AnimationX and AnimationY must be supplied together.");
            if (animation is null && frameDuration is not null)
                throw Error(root.Attribute("FrameDurationMs"), "FrameDurationMs requires an Animation folder.");
            VisualMotionPoint[] motionPath = ReadMotionPath(root, isForm, hasAnimation);
            string title = root.Attribute("Title")?.Value ?? "ArcticC";
            VisualWidgetKind kind = isForm ? VisualWidgetKind.Form : VisualWidgetKind.Window;
            VisualWallpaperLayer[] wallpaperLayers = ReadWallpaperLayers(root);
            VisualWallpaperAnimation? wallpaperAnimation = ReadWallpaperAnimation(root);
            VisualDesignNode[] children = ParseChildren(root, depth: 0, parentRole: role);
            int editorWindows = ReadInteger(root, "EditorWindows", 2, 3) ?? 1;
            if (fileDialogButton is not null && tabStrip?.Attribute("SaveDocument") is null)
                throw Error(fileDialogButton, "FileDialog requires a TabStrip with SaveDocument in the same workspace.");
            if (editorCommandButton is not null && (tabStrip?.Attribute("SaveDocument") is null ||
                fileDialogButton is null || !hasTextBox))
                throw Error(editorCommandButton, "EditorCommand requires a managed document workspace with file dialogs.");
            if (editorStatus is not null && editorCommandButton is null)
                throw Error(editorStatus, "EditorStatus requires an EditorCommand button in the same workspace.");
            if (editorWindows > 1 && (editorCommandButton is null || isBootLayout || processWindow || isTerminal))
                throw Error(root.Attribute("EditorWindows"), "EditorWindows requires a desktop document Form with EditorCommand buttons.");
            if (editorNewWindowButton is not null && editorWindows == 1)
                throw Error(editorNewWindowButton, "The NewWindow command requires EditorWindows on the Form.");
            if (inputResultTarget is not null && !hasTextBox)
                throw Error(inputResultTarget, "ResultTarget='Input' requires a TextBox in the same layout.");
            if (passwordField is not null && (tabStrip is not null || inputResultTarget is not null))
                throw Error(passwordField.Attribute("Password"), "Password fields cannot be used with document tabs or ResultTarget='Input'.");
            if (tabStrip is not null)
            {
                if ((!isForm && !fillsWorkspace) || isDesktop || starFlight is not null || image is not null || hasAnimation ||
                    root.Attribute("OnShown") is not null || root.Attribute("OnReady") is not null || isBootLayout)
                    throw Error(tabStrip, "TabStrip is only supported in an application Window with Workspace='true' or a Form.");
                if (!hasTextBox)
                    throw Error(tabStrip, "TabStrip requires an editor TextBox in the same layout.");
            }
            else if (documentPathField is not null)
            {
                throw Error(documentPathField, "A DocumentPath TextBox requires a TabStrip in the same layout.");
            }
            var window = WithStyle(root, new VisualDesignNode(0, kind, title, null, null, children)
            {
                Role = role,
                Workspace = fillsWorkspace,
                Terminal = isTerminal,
                ProcessWindow = processWindow,
                EditorWindows = editorWindows,
                ContextMenu = ReadBoolean(root, "ContextMenu"),
                ShowShortcuts = showShortcuts is null || ReadBoolean(root, "ShowShortcuts"),
                BackgroundImage = backgroundImage?.Value.Replace('\\', '/'),
                WallpaperLayers = wallpaperLayers,
                WallpaperAnimation = wallpaperAnimation,
                WallpaperCanvasWidth = ReadPixels(root, "WallpaperCanvasWidth", 1, MaxWallpaperCanvasDimension) ?? DefaultWallpaperCanvasWidth,
                WallpaperCanvasHeight = ReadPixels(root, "WallpaperCanvasHeight", 1, MaxWallpaperCanvasDimension) ?? DefaultWallpaperCanvasHeight,
                WallpaperCover = wallpaperCover ?? (wallpaperLayers.Length == 0 &&
                    backgroundImage?.Value.EndsWith(".png", StringComparison.OrdinalIgnoreCase) == true),
                TitleBarBackground = ReadColor(root, "TitleBarBackground"),
                TitleBarForeground = ReadColor(root, "TitleBarForeground"),
                ControlBackground = ReadColor(root, "ControlBackground"),
                ControlForeground = ReadColor(root, "ControlForeground"),
                CloseBackground = ReadColor(root, "CloseBackground"),
                Accent = ReadColor(root, "Accent"),
                OnMinimize = ReadHandler(root, "OnMinimize"),
                OnMaximize = ReadHandler(root, "OnMaximize"),
                OnRestore = ReadHandler(root, "OnRestore"),
                OnClose = ReadHandler(root, "OnClose"),
                OnShown = ReadHandler(root, "OnShown"),
                OnReady = ReadHandler(root, "OnReady"),
                Image = image,
                Animation = animation,
                AnimationImage = animationImage,
                AnimationX = animationX,
                AnimationY = animationY,
                FrameDurationMs = frameDuration,
                MotionPath = motionPath,
            });
            return new VisualMarkup(window, feedbackHandlers.ToFrozenSet(StringComparer.Ordinal),
                inputHandlers.ToFrozenSet(StringComparer.Ordinal), hasTextBox, passwordField is not null,
                tabStrip is not null, starFlight, layoutWarnings.AsReadOnly());
        }

        private string? ReadBootMediaPath(XElement element, string name, bool image)
        {
            if (element.Attribute(name) is not { } attribute)
                return null;
            if (!IsBootMediaPath(attribute.Value, image))
                throw Error(attribute, image
                    ? $"{name} must be a relative path to a PNG file inside the project."
                    : $"{name} must be a relative path to a folder inside the project.");
            return attribute.Value;
        }

        private VisualMotionPoint[] ReadMotionPath(XElement root, bool isForm, bool hasAnimation)
        {
            XElement[] paths = root.Elements("MotionPath").Take(2).ToArray();
            if (paths.Length == 0)
                return [];

            XElement motionPath = paths[0];
            if (isForm || isDesktop)
                throw Error(motionPath, "MotionPath is only supported on a boot Window.");
            if (paths.Length > 1)
                throw Error(paths[1], "A boot Window supports one MotionPath.");
            if (!hasAnimation)
                throw Error(motionPath, "MotionPath requires Animation or AnimationImage.");
            CheckAttributes(motionPath, false);
            CheckText(motionPath);
            XElement[] points = motionPath.Elements().Take(MaxMotionPoints + 1).ToArray();
            if (points.Length < 2 || points.Length > MaxMotionPoints)
                throw Error(motionPath, $"MotionPath requires 2 to {MaxMotionPoints} Point elements.");

            var result = new VisualMotionPoint[points.Length];
            for (int index = 0; index < points.Length; index++)
            {
                XElement point = points[index];
                if (point.Name != "Point")
                    throw Error(point, "MotionPath can only contain Point elements.");
                CheckAttributes(point, false, index == 0 ? ["X", "Y"] : ["X", "Y", "DurationMs", "Easing"]);
                CheckText(point);
                if (point.Elements().FirstOrDefault() is { } child)
                    throw Error(child, "Point cannot contain child elements.");

                int x = ReadInteger(point, "X", 0, MaxBootAnimationX) ?? throw Error(point, "Point requires an X attribute.");
                int y = ReadInteger(point, "Y", 0, MaxBootAnimationY) ?? throw Error(point, "Point requires a Y attribute.");
                int duration = index == 0 ? 0 :
                    ReadInteger(point, "DurationMs", MinMotionDurationMs, MaxMotionDurationMs, " milliseconds") ??
                    throw Error(point, "Each Point after the first requires a DurationMs attribute.");
                XAttribute? easingAttribute = point.Attribute("Easing");
                VisualMotionEasing easing = easingAttribute?.Value switch
                {
                    null or "Linear" => VisualMotionEasing.Linear,
                    "EaseIn" => VisualMotionEasing.EaseIn,
                    "EaseOut" => VisualMotionEasing.EaseOut,
                    "EaseInOut" => VisualMotionEasing.EaseInOut,
                    _ => throw Error(easingAttribute, "Easing must be Linear, EaseIn, EaseOut or EaseInOut."),
                };
                result[index] = new VisualMotionPoint(x, y, duration, easing);
            }
            return result;
        }

        private VisualStarFlight? ReadStarFlight(XElement root)
        {
            XAttribute? from = root.Attribute("StarFrom");
            XAttribute? to = root.Attribute("StarTo");
            if (from is null && to is null)
                return null;
            if (isDesktop || from is null || to is null)
                throw Error(root, "StarFrom and StarTo must be supplied together on a boot Window.");
            (int fromX, int fromY) = ReadPoint(from);
            (int toX, int toY) = ReadPoint(to);
            return new VisualStarFlight(fromX, fromY, toX, toY);
        }

        private (int X, int Y) ReadPoint(XAttribute attribute)
        {
            string[] parts = attribute.Value.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y))
                throw Error(attribute, $"{attribute.Name} requires two nonnegative coordinates in x,y form.");
            return (x, y);
        }

        private VisualWallpaperLayer[] ReadWallpaperLayers(XElement root)
        {
            XElement[] elements = root.Elements("WallpaperLayer").ToArray();
            if (elements.Length != 0 && !isDesktop)
                throw Error(elements[0], "WallpaperLayer is only supported directly inside a Desktop Window.");
            if (elements.Length > MaxWallpaperLayers)
                throw Error(elements[MaxWallpaperLayers], $"A desktop supports at most {MaxWallpaperLayers} wallpaper layers.");

            return elements.Select(ReadLayer).ToArray();

            VisualWallpaperLayer ReadLayer(XElement element)
            {
                CheckAttributes(element, false, "Image", "ZIndex", "X", "Y", "Width", "Height");
                return new VisualWallpaperLayer(ReadWallpaperImage(element),
                    RequiredWallpaperNumber(element, "ZIndex", MinWallpaperZIndex, MaxWallpaperZIndex),
                    RequiredWallpaperNumber(element, "X", -MaxWallpaperXy, MaxWallpaperXy),
                    RequiredWallpaperNumber(element, "Y", -MaxWallpaperXy, MaxWallpaperXy),
                    RequiredWallpaperNumber(element, "Width", 1, MaxWallpaperLayerWidth),
                    RequiredWallpaperNumber(element, "Height", 1, MaxWallpaperLayerHeight));
            }
        }

        private VisualWallpaperAnimation? ReadWallpaperAnimation(XElement root)
        {
            XElement[] elements = root.Elements("WallpaperAnimation").Take(2).ToArray();
            if (elements.Length == 0)
                return null;

            XElement element = elements[0];
            if (!isDesktop)
                throw Error(element, "WallpaperAnimation is only supported directly inside a Desktop Window.");
            if (elements.Length > 1)
                throw Error(elements[1], "A desktop supports at most one WallpaperAnimation.");

            CheckAttributes(element, false, "Image", "X", "Y", "ToX", "ToY", "Width", "Height", "IntervalSeconds", "DurationMs");
            string image = ReadWallpaperImage(element);
            int interval = RequiredWallpaperNumber(element, "IntervalSeconds", 1, MaxWallpaperAnimationInterval);
            int duration = RequiredWallpaperNumber(element, "DurationMs", 1, MaxWallpaperAnimationDuration);
            if (duration > interval * 1000)
                throw Error(element.Attribute("DurationMs"), "WallpaperAnimation DurationMs cannot be longer than its interval.");

            return new VisualWallpaperAnimation(image,
                RequiredWallpaperNumber(element, "X", -MaxWallpaperXy, MaxWallpaperXy),
                RequiredWallpaperNumber(element, "Y", -MaxWallpaperXy, MaxWallpaperXy),
                RequiredWallpaperNumber(element, "ToX", -MaxWallpaperXy, MaxWallpaperXy),
                RequiredWallpaperNumber(element, "ToY", -MaxWallpaperXy, MaxWallpaperXy),
                RequiredWallpaperNumber(element, "Width", 1, MaxWallpaperAnimationSize),
                RequiredWallpaperNumber(element, "Height", 1, MaxWallpaperAnimationSize), interval, duration);
        }

        private string ReadWallpaperImage(XElement element)
        {
            CheckText(element);
            if (element.Elements().FirstOrDefault() is { } child)
                throw Error(child, $"{element.Name.LocalName} cannot contain child elements.");
            string image = RequiredAttribute(element, "Image");
            if (!IsWallpaperImagePath(image))
                throw Error(element.Attribute("Image"), $"{element.Name.LocalName} Image must be a relative PNG or SVG file inside the layout folder.");
            return image.Replace('\\', '/');
        }

        private int RequiredWallpaperNumber(XElement element, string name, int min, int max) =>
            ReadInteger(element, name, min, max) ?? throw Error(element, $"{element.Name.LocalName} requires the '{name}' attribute.");

        private VisualDesignNode[] ParseChildren(XElement element, int depth, VisualWidgetRole parentRole)
        {
            CheckText(element);
            return element.Elements().Where(child => depth != 0 ||
                    (child.Name != "MotionPath" && child.Name != "WallpaperLayer" && child.Name != "WallpaperAnimation"))
                .Select(child => ParseWidget(child, depth + 1, parentRole)).ToArray();
        }

        private VisualDesignNode ParseWidget(XElement element, int depth, VisualWidgetRole parentRole)
        {
            if (depth > MaxWidgetDepth)
                throw Error(element, $"Visual markup supports at most {MaxWidgetDepth} nested levels.");
            if (element.Name.Namespace != XNamespace.None)
                throw Error(element, "Visual markup uses element names without XML namespaces.");

            int id = nextWidgetId++;
            if (VisualExplorerParts.TryGetKind(element.Name.LocalName, out VisualWidgetKind explorerKind))
            {
                if (element.Parent?.Name != "FileExplorer")
                    throw Error(element, $"{explorerKind} belongs directly inside a FileExplorer.");
                return ReadExplorerPart(element, explorerKind, id);
            }
            VisualDesignNode widget;
            switch (element.Name.LocalName)
            {
                case "WallpaperAnimation":
                    throw Error(element, "WallpaperAnimation is only supported directly inside a Desktop Window.");
                case "ConstraintLayout":
                    widget = ParseConstraintLayout(element, depth, id);
                    break;
                case "Guideline":
                    return ReadConstraintGuide(element, id);
                case "Barrier":
                    return ReadConstraintBarrier(element, id);
                case "Chain":
                    return ReadConstraintChain(element, id);
                case "StackPanel":
                    {
                        CheckAttributes(element, "Role", "Orientation");
                        VisualWidgetRole role = ReadRole(element);
                        if (role != VisualWidgetRole.None && (parentRole != VisualWidgetRole.Desktop ||
                            role is not (VisualWidgetRole.Taskbar or VisualWidgetRole.StartMenu)))
                            throw Error(element.Attribute("Role"), "Taskbar and StartMenu must be StackPanels directly inside a Desktop Window.");
                        XAttribute? orientation = element.Attribute("Orientation");
                        if (orientation is not null && role != VisualWidgetRole.None)
                            throw Error(orientation, "Orientation is only supported on StackPanels without a desktop role.");
                        VisualOrientation direction = orientation?.Value switch
                        {
                            null or "Vertical" => VisualOrientation.Vertical,
                            "Horizontal" => VisualOrientation.Horizontal,
                            _ => throw Error(orientation, "Orientation must be 'Vertical' or 'Horizontal'."),
                        };
                        widget = new VisualDesignNode(id, VisualWidgetKind.StackPanel, "StackPanel", null, null,
                            ParseChildren(element, depth, role)) { Role = role, Orientation = direction };
                        break;
                    }
                case "TextBlock":
                    CheckLeaf(element, "Text", "EditorStatus");
                    bool showEditorStatus = ReadBoolean(element, "EditorStatus");
                    if (showEditorStatus)
                    {
                        if (editorStatus is not null)
                            throw Error(element.Attribute("EditorStatus"), "An editor supports one EditorStatus TextBlock.");
                        editorStatus = element.Attribute("EditorStatus");
                    }
                    widget = new(id, VisualWidgetKind.TextBlock, RequiredAttribute(element, "Text"), null, null, [])
                    {
                        EditorStatus = showEditorStatus,
                    };
                    break;
                case "TextBox":
                    widget = ReadTextBox(element, id);
                    break;
                case "TabStrip":
                    widget = ReadTabStrip(element, id);
                    break;
                case "InstalledApps":
                    CheckLeaf(element);
                    widget = new VisualDesignNode(id, VisualWidgetKind.InstalledApps, "Nameščene aplikacije", null, null, []);
                    break;
                case "WifiNetworks":
                    CheckLeaf(element);
                    if (isDesktop || isBootLayout || processWindow || hasWifiNetworks)
                        throw Error(element, "Place one WifiNetworks widget in a desktop application Window or Form.");
                    hasWifiNetworks = true;
                    widget = new VisualDesignNode(id, VisualWidgetKind.WifiNetworks, "Omrežja Wi-Fi", null, null, []);
                    break;
                case "BrowserPage":
                    CheckLeaf(element);
                    if (isDesktop || isBootLayout || processWindow || hasBrowserPage)
                        throw Error(element, "Place one BrowserPage widget in a desktop application Window or Form.");
                    hasBrowserPage = true;
                    widget = new VisualDesignNode(id, VisualWidgetKind.BrowserPage, "Spletna stran", null, null, []);
                    break;
                case "FileExplorer":
                    widget = ParseFileExplorer(element, depth, id);
                    break;
                case "PixelCanvas":
                    CheckLeaf(element, "ReadOnly");
                    widget = new VisualDesignNode(id, VisualWidgetKind.PixelCanvas, "Platno", null, null, [])
                    {
                        CanvasReadOnly = ReadBoolean(element, "ReadOnly"),
                    };
                    break;
                case "Button":
                    {
                        CheckLeaf(element, "Text", "Click", "Role", "Open", "Align", "ResultTarget", "Image", "ShowImageCaption", "FileDialog", "EditorCommand");
                        VisualWidgetRole role = ReadRole(element);
                        VisualWidgetRole expectedRole = parentRole switch
                        {
                            VisualWidgetRole.Taskbar => VisualWidgetRole.Start,
                            VisualWidgetRole.StartMenu => VisualWidgetRole.Settings,
                            _ => VisualWidgetRole.None,
                        };
                        if (role != VisualWidgetRole.None && role != expectedRole)
                            throw Error(element.Attribute("Role"), "Place the Start Button in the Taskbar and the Settings Button in the StartMenu.");
                        string caption = RequiredAttribute(element, "Text");
                        if (string.IsNullOrWhiteSpace(caption))
                            throw Error(element, "Button Text must contain a label.");
                        string? handler = ReadHandler(element, "Click");
                        XAttribute? image = element.Attribute("Image");
                        if (image is not null && !IsButtonImagePath(image.Value))
                            throw Error(image, "Button Image must be a relative PNG file path inside the layout directory.");
                        bool isStartMenuLauncher = parentRole == VisualWidgetRole.StartMenu && role == VisualWidgetRole.None;
                        bool canPinToTaskbar = parentRole == VisualWidgetRole.Taskbar && role == VisualWidgetRole.None && !isBootLayout;
                        bool canOpenLayout = isStartMenuLauncher || canPinToTaskbar ||
                            role == VisualWidgetRole.None && !isDesktop && !isBootLayout && !processWindow;
                        VisualFileDialog fileDialog = ReadFileDialog(element);
                        VisualEditorCommand editorCommand = ReadEditorCommand(element);
                        string? openLayout = ReadApplicationLayout(element, canOpenLayout, isStartMenuLauncher);
                        XAttribute? align = element.Attribute("Align");
                        if (align is not null && (!canPinToTaskbar || openLayout is null || align.Value != "Right"))
                            throw Error(align, "Align='Right' requires a Taskbar Button with Open.");
                        bool replaceInput = fileDialog == VisualFileDialog.Open || ReadResultTarget(element);
                        if (handler is not null)
                            (replaceInput ? inputHandlers : feedbackHandlers).Add(handler);
                        widget = new VisualDesignNode(id, VisualWidgetKind.Button, caption, null, handler, [])
                        {
                            Role = role,
                            IsStartMenuLauncher = isStartMenuLauncher,
                            IsTaskbarLauncher = canPinToTaskbar && openLayout is not null,
                            TaskbarAlignRight = align is not null,
                            CanOpenLayout = canOpenLayout && editorCommand == VisualEditorCommand.None,
                            OpenLayout = openLayout,
                            ResultTargetInput = replaceInput,
                            ButtonImage = image?.Value,
                            ImageCaption = element.Attribute("ShowImageCaption") is null ? null : ReadBoolean(element, "ShowImageCaption"),
                            FileDialog = fileDialog,
                            EditorCommand = editorCommand,
                        };
                        break;
                    }
                case "Clock":
                    widget = ParseClock(element, parentRole, id);
                    break;
                default:
                    throw Error(element, $"Unsupported visual widget '{element.Name.LocalName}'.");
            }
            return WithStyle(element, widget);
        }

        private VisualDesignNode ParseFileExplorer(XElement element, int depth, int id)
        {
            if (isDesktop || isBootLayout || processWindow)
                throw Error(element, "FileExplorer belongs in a desktop application Window or Form.");
            CheckAttributes(element, "Responsive");
            CheckText(element);
            var children = new List<VisualDesignNode>();
            var kinds = new HashSet<VisualWidgetKind>();
            var actions = new HashSet<VisualExplorerAction>();
            foreach (XElement part in element.Elements())
            {
                if (!VisualExplorerParts.TryGetKind(part.Name.LocalName, out _))
                    throw Error(part, "FileExplorer can contain only Explorer parts.");
                VisualDesignNode child = ParseWidget(part, depth + 1, VisualWidgetRole.None);
                if (child.Kind == VisualWidgetKind.ExplorerButton)
                {
                    if (!actions.Add(child.ExplorerAction))
                        throw Error(part.Attribute("Action"), $"FileExplorer already has an ExplorerButton for '{child.ExplorerAction}'.");
                }
                else if (!kinds.Add(child.Kind))
                    throw Error(part, $"FileExplorer supports one {child.Kind}.");
                children.Add(child);
            }
            return new VisualDesignNode(id, VisualWidgetKind.FileExplorer, "Raziskovalec datotek", null, null, children)
            {
                ExplorerResponsive = ReadBoolean(element, "Responsive"),
            };
        }

        private VisualDesignNode ReadExplorerPart(XElement element, VisualWidgetKind kind, int id)
        {
            VisualExplorerAction action = VisualExplorerAction.None;
            string? text = null;
            string? image = null;
            string? placeholder = null;
            switch (kind)
            {
                case VisualWidgetKind.ExplorerButton:
                    CheckLeaf(element, "X", "Y", "HorizontalAnchor", "VerticalAnchor", "Action", "Text", "Image");
                    string actionName = RequiredAttribute(element, "Action");
                    if (!Enum.TryParse(actionName, out action) || action == VisualExplorerAction.None ||
                        !Enum.IsDefined(action) || actionName != action.ToString())
                        throw Error(element.Attribute("Action"), $"Unknown ExplorerButton action '{actionName}'.");
                    text = element.Attribute("Text")?.Value;
                    if (element.Attribute("Image") is { } source)
                    {
                        if (!IsButtonImagePath(source.Value))
                            throw Error(source, "ExplorerButton Image must be a relative PNG file path inside the layout directory.");
                        image = source.Value;
                    }
                    break;
                case VisualWidgetKind.ExplorerSearch:
                    CheckLeaf(element, "X", "Y", "HorizontalAnchor", "VerticalAnchor", "Placeholder");
                    placeholder = element.Attribute("Placeholder")?.Value;
                    break;
                default:
                    CheckLeaf(element, "X", "Y", "HorizontalAnchor", "VerticalAnchor");
                    break;
            }

            var (defaultX, defaultY, width, height) = VisualExplorerParts.DefaultBounds(kind, action);
            var node = new VisualDesignNode(id, kind, text ?? string.Empty, placeholder, null, [])
            {
                ExplorerX = ReadPixels(element, "X", 0, MaxWidgetSize) ?? defaultX,
                ExplorerY = ReadPixels(element, "Y", 0, MaxWidgetSize) ?? defaultY,
                ExplorerAction = action,
                ExplorerButtonText = text,
                ExplorerHorizontalAnchor = ReadExplorerHorizontalAnchor(element),
                ExplorerVerticalAnchor = ReadExplorerVerticalAnchor(element),
                ButtonImage = image,
            };
            node = WithStyle(element, node);
            return node with { Width = node.Width ?? width, Height = node.Height ?? height };
        }

        private VisualExplorerHorizontalAnchor ReadExplorerHorizontalAnchor(XElement element)
        {
            XAttribute? anchor = element.Attribute("HorizontalAnchor");
            return anchor?.Value switch
            {
                null or "Left" => VisualExplorerHorizontalAnchor.Left,
                "Right" => VisualExplorerHorizontalAnchor.Right,
                "Stretch" => VisualExplorerHorizontalAnchor.Stretch,
                _ => throw Error(anchor, "HorizontalAnchor must be 'Left', 'Right', or 'Stretch'."),
            };
        }

        private VisualExplorerVerticalAnchor ReadExplorerVerticalAnchor(XElement element)
        {
            XAttribute? anchor = element.Attribute("VerticalAnchor");
            return anchor?.Value switch
            {
                null or "Top" => VisualExplorerVerticalAnchor.Top,
                "Bottom" => VisualExplorerVerticalAnchor.Bottom,
                "Stretch" => VisualExplorerVerticalAnchor.Stretch,
                _ => throw Error(anchor, "VerticalAnchor must be 'Top', 'Bottom', or 'Stretch'."),
            };
        }

        private VisualDesignNode ParseConstraintLayout(XElement element, int depth, int id)
        {
            CheckAttributes(element);
            VisualDesignNode[] children = ParseChildren(element, depth, VisualWidgetRole.None);
            try
            {
                VisualConstraintLayout plan = VisualConstraintLayout.Compile(children);
                if (plan.Warnings.Count != 0)
                {
                    XElement[] elements = element.Elements().ToArray();
                    foreach (VisualConstraintIssue issue in plan.Warnings)
                    {
                        XElement widget = elements[issue.Index];
                        var location = (IXmlLineInfo)((XObject?)widget.Attribute(issue.Attribute) ?? widget);
                        layoutWarnings.Add(new(Math.Max(1, location.LineNumber), Math.Max(1, location.LinePosition), issue.Message));
                    }
                }
                return new VisualDesignNode(id, VisualWidgetKind.ConstraintLayout, "ConstraintLayout", null, null, children)
                {
                    ConstraintLayout = plan,
                };
            }
            catch (InvalidVisualConstraintException exception)
            {
                VisualConstraintIssue issue = exception.Issue;
                XElement widget = element.Elements().ElementAt(issue.Index);
                throw Error((XObject?)widget.Attribute(issue.Attribute) ?? widget, issue.Message);
            }
        }

        private VisualDesignNode ReadConstraintGuide(XElement element, int id)
        {
            CheckConstraintHelper(element, "LayoutId", "Orientation", "Offset", "EndOffset", "Percent");
            string layoutId = ReadConstraintId(element) ?? throw Error(element, "Guideline requires a LayoutId.");
            VisualOrientation orientation = ReadConstraintOrientation(element);
            string[] positions = ["Offset", "EndOffset", "Percent"];
            string[] assigned = positions.Where(name => element.Attribute(name) is not null).ToArray();
            if (assigned.Length != 1)
                throw Error(element, "Guideline requires exactly one of Offset, EndOffset or Percent.");

            string attribute = assigned[0];
            var positionKind = Enum.Parse<VisualGuidePositionKind>(attribute);
            int position = ReadInteger(element, attribute, 0, positionKind == VisualGuidePositionKind.Percent ? 100 : MaxWidgetSize)!.Value;
            return new VisualDesignNode(id, VisualWidgetKind.Guideline, layoutId, null, null, [])
            {
                Constraints = new VisualConstraints { LayoutId = layoutId },
                ConstraintGuide = new VisualConstraintGuide(orientation, positionKind, position),
            };
        }

        private string? ReadConstraintId(XElement element)
        {
            XAttribute? layoutId = element.Attribute("LayoutId");
            if (layoutId is not null && (!IsIdentifier(layoutId.Value) || layoutId.Value == "parent"))
                throw Error(layoutId, "LayoutId must be an identifier other than 'parent'.");
            return layoutId?.Value;
        }

        private VisualDesignNode ReadConstraintBarrier(XElement element, int id)
        {
            CheckConstraintHelper(element, "LayoutId", "Edge", "References", "Margin");
            string layoutId = ReadConstraintId(element) ?? throw Error(element, "Barrier requires a LayoutId.");
            XAttribute edgeAttribute = element.Attribute("Edge") ?? throw Error(element, "Barrier requires an Edge.");
            VisualConstraintEdge edge = ReadConstraintEdge(edgeAttribute, edgeAttribute.Value);
            IReadOnlyList<string> targets = ReadConstraintReferences(element);
            int margin = ReadPixels(element, "Margin", 0, MaxWidgetSize) ?? 0;
            return new VisualDesignNode(id, VisualWidgetKind.Barrier, layoutId, null, null, [])
            {
                Constraints = new VisualConstraints { LayoutId = layoutId },
                ConstraintBarrier = new VisualConstraintBarrier(edge, targets, margin),
            };
        }

        private VisualDesignNode ReadConstraintChain(XElement element, int id)
        {
            CheckConstraintHelper(element, "Orientation", "References", "Style", "StartTo", "EndTo", "StartMargin",
                "EndMargin", "Bias", "Gap", "Weights");
            VisualOrientation orientation = ReadConstraintOrientation(element);
            bool horizontal = orientation == VisualOrientation.Horizontal;
            IReadOnlyList<string> members = ReadConstraintReferences(element);
            if (members.Count < 2)
                throw Error(element.Attribute("References"), "Chain requires at least two members.");
            XAttribute? styleAttribute = element.Attribute("Style");
            VisualConstraintChainStyle style = styleAttribute?.Value switch
            {
                null or "Spread" => VisualConstraintChainStyle.Spread,
                "SpreadInside" => VisualConstraintChainStyle.SpreadInside,
                "Packed" => VisualConstraintChainStyle.Packed,
                _ => throw Error(styleAttribute, "Chain Style must be Spread, SpreadInside or Packed."),
            };
            IReadOnlyList<int>? weights = null;
            if (element.Attribute("Weights") is { } weightsAttribute)
            {
                string[] entries = weightsAttribute.Value.Split(',', StringSplitOptions.TrimEntries);
                var parsed = new int[members.Count];
                if (entries.Length != members.Count)
                    throw Error(weightsAttribute, "Chain Weights requires a weight for each member.");
                for (int index = 0; index < parsed.Length; index++)
                    if (!int.TryParse(entries[index], NumberStyles.None, CultureInfo.InvariantCulture, out parsed[index]) || parsed[index] is < 1 or > 1000)
                        throw Error(weightsAttribute, "Chain weights must be whole numbers from 1 to 1000.");
                weights = Array.AsReadOnly(parsed);
            }

            return new VisualDesignNode(id, VisualWidgetKind.Chain, "Veriga", null, null, [])
            {
                ConstraintChain = new VisualConstraintChain(orientation, members,
                    ReadAnchor(element, "StartTo") ?? new(null, horizontal ? VisualConstraintEdge.Left : VisualConstraintEdge.Top),
                    ReadAnchor(element, "EndTo") ?? new(null, horizontal ? VisualConstraintEdge.Right : VisualConstraintEdge.Bottom),
                    ReadPixels(element, "StartMargin", 0, MaxWidgetSize) ?? 0, ReadPixels(element, "EndMargin", 0, MaxWidgetSize) ?? 0,
                    ReadInteger(element, "Bias", 0, 100) ?? 50, style, ReadPixels(element, "Gap", 0, MaxWidgetSize) ?? 0, weights),
            };
        }

        private void CheckConstraintHelper(XElement element, params string[] attributes)
        {
            if (!IsConstraintChild(element))
                throw Error(element, $"{element.Name} must be a direct child of a ConstraintLayout.");
            CheckAttributes(element, false, attributes);
            CheckText(element);
            if (element.Elements().FirstOrDefault() is { } child)
                throw Error(child, $"{element.Name} cannot contain child elements.");
        }

        private VisualOrientation ReadConstraintOrientation(XElement element)
        {
            XAttribute? attribute = element.Attribute("Orientation");
            return attribute?.Value switch
            {
                "Vertical" => VisualOrientation.Vertical,
                "Horizontal" => VisualOrientation.Horizontal,
                _ => throw Error((XObject?)attribute ?? element, $"{element.Name} Orientation must be Vertical or Horizontal."),
            };
        }

        private IReadOnlyList<string> ReadConstraintReferences(XElement element)
        {
            string value = RequiredAttribute(element, "References");
            string[] targets = value.Split(',', StringSplitOptions.TrimEntries);
            if (targets.Any(name => !IsIdentifier(name) || name == "parent") || targets.Distinct(StringComparer.Ordinal).Count() != targets.Length)
                throw Error(element.Attribute("References"), $"{element.Name} References must list distinct sibling LayoutIds separated by commas.");
            return Array.AsReadOnly(targets);
        }

        private VisualConstraints ReadConstraints(XElement element) => new()
            {
                LayoutId = ReadConstraintId(element),
                LeftTo = ReadAnchor(element, "LeftTo"),
                RightTo = ReadAnchor(element, "RightTo"),
                TopTo = ReadAnchor(element, "TopTo"),
                BottomTo = ReadAnchor(element, "BottomTo"),
                LeftMargin = ReadPixels(element, "LeftMargin", 0, MaxWidgetSize) ?? 0,
                RightMargin = ReadPixels(element, "RightMargin", 0, MaxWidgetSize) ?? 0,
                TopMargin = ReadPixels(element, "TopMargin", 0, MaxWidgetSize) ?? 0,
                BottomMargin = ReadPixels(element, "BottomMargin", 0, MaxWidgetSize) ?? 0,
                HorizontalBias = ReadInteger(element, "HorizontalBias", 0, 100) ?? 50,
                VerticalBias = ReadInteger(element, "VerticalBias", 0, 100) ?? 50,
                MatchWidth = ReadMatchDimension(element, "Width"),
                MatchHeight = ReadMatchDimension(element, "Height"),
            };

        private bool ReadMatchDimension(XElement element, string dimension)
        {
            if (element.Attribute(dimension + "Mode") is not { } mode)
                return element.Attribute(dimension)?.Value == "Match";
            return mode.Value switch
            {
                "Match" => true,
                "Content" => false,
                _ => throw Error(mode, $"{mode.Name} must be 'Content' or 'Match'."),
            };
        }

        private VisualConstraintAnchor? ReadAnchor(XElement element, string name)
        {
            if (element.Attribute(name) is not { } attribute)
                return null;

            string value = attribute.Value;
            int separator = value.IndexOf('.');
            if (separator <= 0 || !IsIdentifier(value[..separator]))
                throw Error(attribute, $"{name} must use 'parent.Edge' or 'LayoutId.Edge'.");

            string target = value[..separator];
            return new(target == "parent" ? null : target, ReadConstraintEdge(attribute, value[(separator + 1)..]));
        }

        private VisualConstraintEdge ReadConstraintEdge(XAttribute attribute, string value) => value switch
        {
            "Left" => VisualConstraintEdge.Left,
            "Right" => VisualConstraintEdge.Right,
            "Top" => VisualConstraintEdge.Top,
            "Bottom" => VisualConstraintEdge.Bottom,
            _ => throw Error(attribute, $"The edge in {attribute.Name} must be Left, Right, Top or Bottom."),
        };

        private VisualDesignNode ReadTextBox(XElement element, int id)
        {
            CheckLeaf(element, "Name", "Label", "ShowLabel", "Placeholder", "InputForeground", "Multiline", "DocumentPath", "Password");
            if (isDesktop)
                throw Error(element, "A Desktop layout cannot contain a TextBox.");

            bool isDocumentPath = ReadBoolean(element, "DocumentPath");
            bool multiline = ReadBoolean(element, "Multiline");
            bool password = ReadBoolean(element, "Password");
            if (password)
            {
                if (multiline || isDocumentPath || processWindow)
                    throw Error(element.Attribute("Password"), "Password requires a single-line application TextBox.");
                passwordField = element;
            }
            if (isDocumentPath)
            {
                if (documentPathField is not null)
                    throw Error(element, "Visual markup supports one DocumentPath TextBox per Window.");
                if (multiline)
                    throw Error(element.Attribute("Multiline"), "A DocumentPath TextBox must be single-line.");
                if (element.Attribute("Name") is { Value: not "path" } name)
                    throw Error(name, "A DocumentPath TextBox Name must be 'path' when specified.");
                documentPathField = element;
            }
            else
            {
                if (hasTextBox)
                    throw Error(element, "Visual markup supports one TextBox per Window.");
                if (element.Attribute("Name") is { Value: not "input" } name)
                    throw Error(name, "TextBox Name must be 'input' when specified.");
                hasTextBox = true;
            }

            string defaultLabel = isDocumentPath ? "Pot dokumenta" : "Vnos";
            string? label = element.Attribute("Label")?.Value;
            string placeholder = element.Attribute("Placeholder")?.Value ?? string.Empty;
            return new VisualDesignNode(id, VisualWidgetKind.TextBox,
                string.IsNullOrWhiteSpace(label) ? defaultLabel : label, placeholder, null, [])
            {
                DocumentPath = isDocumentPath,
                InputForeground = ReadColor(element, "InputForeground"),
                Multiline = multiline,
                Password = password,
                ShowLabel = element.Attribute("ShowLabel") is null || ReadBoolean(element, "ShowLabel"),
            };
        }

        private VisualDesignNode ReadTabStrip(XElement element, int id)
        {
            CheckLeaf(element, "Labels", "SaveDocument");
            if (isDesktop)
                throw Error(element, "TabStrip is only supported in an application Window or Form.");
            if (tabStrip is not null)
                throw Error(element, "Visual markup supports one TabStrip per layout.");
            string names = RequiredAttribute(element, "Labels");
            if (!TryParseTabLabels(names, out string[] labels))
                throw Error(element.Attribute("Labels"), "TabStrip Labels must contain two to six distinct nonempty names separated by '|'.");

            tabStrip = element;
            return new VisualDesignNode(id, VisualWidgetKind.TabStrip, "Zavihki", null, null, [])
            {
                TabLabels = labels,
                SaveDocument = ReadHandler(element, "SaveDocument"),
            };
        }

        private bool ReadResultTarget(XElement element)
        {
            if (element.Attribute("ResultTarget") is not { } target)
                return false;
            if (isDesktop)
                throw Error(target, "ResultTarget is only supported on application Buttons.");
            if (target.Value == "Result")
                return false;
            if (target.Value != "Input")
                throw Error(target, "ResultTarget must be 'Result' or 'Input'.");

            inputResultTarget ??= target;
            return true;
        }

        private VisualFileDialog ReadFileDialog(XElement element)
        {
            if (element.Attribute("FileDialog") is not { } attribute)
                return VisualFileDialog.None;
            if (isDesktop)
                throw Error(attribute, "FileDialog is only supported on application Buttons.");

            VisualFileDialog dialog = attribute.Value switch
            {
                "Open" => VisualFileDialog.Open,
                "SaveAs" => VisualFileDialog.SaveAs,
                _ => throw Error(attribute, "FileDialog must be 'Open' or 'SaveAs'."),
            };
            XAttribute? target = element.Attribute("ResultTarget");
            if (dialog == VisualFileDialog.Open && target is { Value: not "Input" })
                throw Error(target, "FileDialog='Open' only supports ResultTarget='Input'.");
            if (dialog == VisualFileDialog.SaveAs && (element.Attribute("Click") ?? target) is { } incompatible)
                throw Error(incompatible, "FileDialog='SaveAs' uses the TabStrip SaveDocument handler and cannot have Click or ResultTarget.");

            fileDialogButton ??= attribute;
            return dialog;
        }

        private VisualEditorCommand ReadEditorCommand(XElement element)
        {
            if (element.Attribute("EditorCommand") is not { } attribute)
                return VisualEditorCommand.None;
            if (isDesktop || isBootLayout || processWindow || element.Attribute("Click") is not null ||
                element.Attribute("Open") is not null || element.Attribute("FileDialog") is not null ||
                element.Attribute("ResultTarget") is not null)
                throw Error(attribute, "EditorCommand is a standalone command for a document application Button.");
            if (!Enum.TryParse(attribute.Value, out VisualEditorCommand command) || command == VisualEditorCommand.None ||
                !string.Equals(command.ToString(), attribute.Value, StringComparison.Ordinal))
                throw Error(attribute, "Unknown EditorCommand.");
            editorCommandButton ??= attribute;
            if (command == VisualEditorCommand.NewWindow)
                editorNewWindowButton ??= attribute;
            return command;
        }

        private string? ReadApplicationLayout(XElement element, bool canOpenLayout, bool isStartMenuLauncher)
        {
            if (element.Attribute("Open") is not { } attribute)
                return null;
            if (processWindow)
                throw Error(attribute, "Open is unavailable in a ProcessWindow. Use Click for the application action.");
            if (!canOpenLayout)
                throw Error(attribute, "Open is supported on ordinary application Buttons and custom Buttons directly in the desktop StartMenu or Taskbar.");
            if (element.Attribute("FileDialog") is { } fileDialog)
                throw Error(fileDialog, "A Button with Open cannot also have FileDialog.");
            if (!isStartMenuLauncher && (element.Attribute("Click") ?? element.Attribute("ResultTarget")) is { } incompatible)
                throw Error(incompatible, "A Button with Open cannot also have Click or ResultTarget.");
            if (!IsApplicationLayoutPath(attribute.Value))
                throw Error(attribute, "Open must be a relative path to an .arcticui file inside the project.");

            return attribute.Value.Replace('\\', '/');
        }

        private VisualDesignNode ParseClock(XElement element, VisualWidgetRole parentRole, int id)
        {
            CheckAttributes(element, "Align", "Format", "DateFormat");
            CheckText(element);
            if (parentRole != VisualWidgetRole.Taskbar)
                throw Error(element, "Place the Clock directly in the desktop Taskbar.");
            if (hasClock)
                throw Error(element, "The desktop Taskbar supports one Clock.");
            if (element.Attribute("Align") is { Value: not "Right" } align)
                throw Error(align, "Clock Align must be 'Right' when specified.");

            XAttribute? formatAttribute = element.Attribute("Format");
            string format = formatAttribute?.Value ?? ClockHourMinuteFormat;
            if (format is not (ClockHourMinuteFormat or ClockHourMinuteSecondFormat))
                throw Error(formatAttribute, "Clock Format must be 'HH:mm' or 'HH:mm:ss'.");

            XAttribute? dateFormatAttribute = element.Attribute("DateFormat");
            string? dateFormat = dateFormatAttribute?.Value;
            if (dateFormat is not (null or ClockDayMonthYearDottedFormat or ClockDayMonthYearSlashedFormat or ClockYearMonthDayFormat))
                throw Error(dateFormatAttribute, "Clock DateFormat must be 'dd.MM.yyyy', 'dd/MM/yyyy' or 'yyyy-MM-dd'.");

            XElement[] children = element.Elements().Take(2).ToArray();
            if (children.Length > 1)
                throw Error(children[1], "The Clock supports one Calendar.");
            VisualDesignNode[] calendar = children.Length == 0 ? [] : [ParseCalendar(children[0])];

            hasClock = true;
            return new VisualDesignNode(id, VisualWidgetKind.Clock, "Ura", null, null, calendar)
            {
                ClockFormat = format,
                ClockDateFormat = dateFormat,
            };
        }

        private VisualDesignNode ParseCalendar(XElement element)
        {
            if (element.Name != "Calendar")
                throw Error(element, "The Clock can only contain a Calendar.");
            CheckLeaf(element, "Accent");
            var calendar = new VisualDesignNode(nextWidgetId++, VisualWidgetKind.Calendar, "Koledar", null, null, [])
            {
                Accent = ReadColor(element, "Accent"),
            };
            return WithStyle(element, calendar);
        }

        private VisualWidgetRole ReadRole(XElement element)
        {
            if (element.Attribute("Role") is not { } attribute)
                return VisualWidgetRole.None;
            VisualWidgetRole role = attribute.Value switch
            {
                "Desktop" => VisualWidgetRole.Desktop,
                "Taskbar" => VisualWidgetRole.Taskbar,
                "StartMenu" => VisualWidgetRole.StartMenu,
                "Start" => VisualWidgetRole.Start,
                "Settings" => VisualWidgetRole.Settings,
                _ => throw Error(attribute, $"Unknown desktop role '{attribute.Value}'."),
            };
            if (!roles.Add(role))
                throw Error(attribute, $"The desktop role '{role}' can appear only once.");
            return role;
        }

        private VisualDesignNode WithStyle(XElement element, VisualDesignNode widget) => widget with
        {
            Width = ReadDimension(element, "Width"),
            Height = ReadDimension(element, "Height"),
            Constraints = IsConstraintChild(element) ? ReadConstraints(element) : null,
            FontSize = ReadPixels(element, "FontSize", MinFontSize, MaxFontSize),
            LetterSpacing = ReadPixels(element, "LetterSpacing", MinLetterSpacing, MaxLetterSpacing),
            CornerRadius = ReadPixels(element, "CornerRadius", 0, MaxCornerRadius),
            Foreground = ReadColor(element, "Foreground"),
            Background = ReadColor(element, "Background"),
        };

        private int? ReadDimension(XElement element, string name) =>
            IsConstraintChild(element) && element.Attribute(name)?.Value is "Content" or "Match"
                ? null : ReadPixels(element, name, 1, MaxWidgetSize);

        private static bool IsConstraintChild(XElement element) => element.Parent?.Name == "ConstraintLayout";

        private int? ReadPixels(XElement element, string name, int min, int max) =>
            ReadInteger(element, name, min, max, " in pixels");

        private bool ReadBoolean(XElement element, string name)
        {
            if (element.Attribute(name) is not { } attribute)
                return false;
            return attribute.Value switch
            {
                "true" => true,
                "false" => false,
                _ => throw Error(attribute, $"{name} must be 'true' or 'false'."),
            };
        }

        private int? ReadInteger(XElement element, string name, int min, int max, string unit = "")
        {
            if (element.Attribute(name) is not { } attribute)
                return null;
            NumberStyles styles = min < 0 ? NumberStyles.AllowLeadingSign : NumberStyles.None;
            if (!int.TryParse(attribute.Value, styles, CultureInfo.InvariantCulture, out int pixels) || pixels < min || pixels > max)
                throw Error(attribute, $"{name} must be a whole number from {min} to {max}{unit}.");
            return pixels;
        }

        private string? ReadColor(XElement element, string name)
        {
            if (element.Attribute(name) is not { } attribute)
                return null;
            string value = attribute.Value;
            if (value.Length != 7 || value[0] != '#' || !value.Skip(1).All(char.IsAsciiHexDigit))
                throw Error(attribute, $"{name} must be a color in #RRGGBB format.");
            return value.ToUpperInvariant();
        }

        private string? ReadHandler(XElement element, string name)
        {
            if (element.Attribute(name) is not { } attribute)
                return null;
            if (!IsIdentifier(attribute.Value))
                throw Error(attribute, $"{name} must name one ArcticC function.");
            return attribute.Value;
        }

        private void CheckAttributes(XElement element, params string[] allowed) => CheckAttributes(element, true, allowed);

        private void CheckAttributes(XElement element, bool supportsStyle, params string[] allowed)
        {
            foreach (XAttribute attribute in element.Attributes())
            {
                string name = attribute.Name.LocalName;
                bool isStyle = supportsStyle && name is ("Width" or "Height" or "FontSize" or "LetterSpacing" or "Foreground" or "Background");
                isStyle |= supportsStyle && name == "CornerRadius" &&
                    Enum.TryParse(element.Name.LocalName, out VisualWidgetKind kind) && SupportsCornerRadius(kind);
                isStyle |= supportsStyle && IsConstraintChild(element) && name is ("LayoutId" or "LeftTo" or "RightTo" or
                    "TopTo" or "BottomTo" or "LeftMargin" or "RightMargin" or "TopMargin" or "BottomMargin" or
                    "HorizontalBias" or "VerticalBias");
                isStyle |= supportsStyle && element.Name == "FileExplorer" && IsConstraintChild(element) &&
                    name is ("WidthMode" or "HeightMode");
                if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None ||
                    (!isStyle && !allowed.Contains(name, StringComparer.Ordinal)))
                    throw Error(attribute, $"Attribute '{attribute.Name}' is unsupported on '{element.Name}'.");
            }
        }

        private void CheckLeaf(XElement element, params string[] allowed)
        {
            CheckAttributes(element, allowed);
            CheckText(element);
            if (element.Elements().FirstOrDefault() is { } child)
                throw Error(child, $"'{element.Name}' cannot contain child elements.");
        }

        private void CheckText(XElement element)
        {
            XText? text = element.Nodes().OfType<XText>().FirstOrDefault(node => !string.IsNullOrWhiteSpace(node.Value));
            if (text is not null)
                throw Error(text, "Use attributes for visual text.");
        }

        private string RequiredAttribute(XElement element, string name) => element.Attribute(name)?.Value
            ?? throw Error(element, $"'{element.Name}' requires a {name} attribute.");

        private VisualMarkupException Error(XObject? node, string message)
        {
            string location = node is IXmlLineInfo line && line.HasLineInfo() ? $"{path}:{line.LineNumber}:{line.LinePosition}" : path;
            return new VisualMarkupException($"{location}: {message}");
        }

    }

    internal static bool IsIdentifier(string value) => value.Length > 0 && (value[0] == '_' || char.IsLetter(value[0])) &&
        value.All(character => character == '_' || char.IsLetterOrDigit(character));
}

internal sealed class VisualMarkupException(string message, Exception? inner = null) : Exception(message, inner);
