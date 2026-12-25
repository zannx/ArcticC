using System.Globalization;
using System.Xml;

namespace ArcticC.Projects;

internal enum VisualWidgetKind { Window, StackPanel, TextBlock, TextBox, Button, Form, Clock, Calendar, TabStrip, PixelCanvas, InstalledApps, FileExplorer, ConstraintLayout, Guideline, Barrier, Chain }
internal enum VisualWidgetRole { None, Desktop, Taskbar, StartMenu, Start, Settings }
internal enum VisualOrientation { Vertical, Horizontal }
internal enum VisualFileDialog { None, Open, SaveAs }
internal enum VisualWidgetProperty
{
    Text, Placeholder, Field, Width, Height, FontSize, LetterSpacing, Foreground, Background, InputForeground,
    TitleBarBackground, TitleBarForeground, ControlBackground, ControlForeground, CloseBackground, Accent,
    Click, OnMinimize, OnMaximize, OnRestore, OnClose, OnShown, OnReady,
    Image, Animation, AnimationImage, AnimationX, AnimationY, FrameDurationMs, ClockFormat, ClockDateFormat, OpenLayout,
    Orientation, Multiline, Workspace, ResultTarget, TabLabels, CornerRadius, ButtonImage, SaveDocument, FileDialog, ContextMenu,
    Terminal, BackgroundImage, CanvasReadOnly, ShowShortcuts, WallpaperCanvasWidth, WallpaperCanvasHeight, WallpaperFit,
    LayoutId, LeftTo, RightTo, TopTo, BottomTo, LeftMargin, RightMargin, TopMargin, BottomMargin,
    HorizontalBias, VerticalBias, ConstraintWidth, ConstraintHeight,
    GuideOrientation, GuidePosition, BarrierEdge, BarrierReferences, BarrierMargin, ChainStyle, ChainReferences, ChainGap, ChainBias,
}

internal sealed record VisualWallpaperLayer(string Image, int ZIndex, int X, int Y, int Width, int Height);
internal sealed record VisualWallpaperAnimation(string Image, int X, int Y, int ToX, int ToY, int Width, int Height,
    int IntervalSeconds, int DurationMs);

internal sealed record VisualDesignNode(int Id, VisualWidgetKind Kind, string Text, string? Placeholder,
    string? Handler, IReadOnlyList<VisualDesignNode> Children)
{
    internal VisualWidgetRole Role { get; init; }
    internal VisualConstraints? Constraints { get; init; }
    internal VisualConstraintLayout? ConstraintLayout { get; init; }
    internal VisualConstraintGuide? ConstraintGuide { get; init; }
    internal VisualConstraintBarrier? ConstraintBarrier { get; init; }
    internal VisualConstraintChain? ConstraintChain { get; init; }
    internal VisualOrientation Orientation { get; init; } = VisualOrientation.Vertical;
    internal bool Multiline { get; init; }
    internal bool Workspace { get; init; }
    internal bool Terminal { get; init; }
    internal bool ProcessWindow { get; init; }
    internal bool CanvasReadOnly { get; init; }
    internal bool ContextMenu { get; init; }
    internal bool ShowShortcuts { get; init; } = true;
    internal bool ResultTargetInput { get; init; }
    internal bool DocumentPath { get; init; }
    internal string? Field { get; init; }
    internal IReadOnlyList<string> TabLabels { get; init; } = [];
    internal string? SaveDocument { get; init; }
    internal int? Width { get; init; }
    internal int? Height { get; init; }
    internal int? FontSize { get; init; }
    internal int? LetterSpacing { get; init; }
    internal int? CornerRadius { get; init; }
    internal string? Foreground { get; init; }
    internal string? Background { get; init; }
    internal string? BackgroundImage { get; init; }
    internal IReadOnlyList<VisualWallpaperLayer> WallpaperLayers { get; init; } = [];
    internal VisualWallpaperAnimation? WallpaperAnimation { get; init; }
    internal int WallpaperCanvasWidth { get; init; } = VisualMarkup.DefaultWallpaperCanvasWidth;
    internal int WallpaperCanvasHeight { get; init; } = VisualMarkup.DefaultWallpaperCanvasHeight;
    internal bool WallpaperCover { get; init; }
    internal string? InputForeground { get; init; }
    internal string? TitleBarBackground { get; init; }
    internal string? TitleBarForeground { get; init; }
    internal string? ControlBackground { get; init; }
    internal string? ControlForeground { get; init; }
    internal string? CloseBackground { get; init; }
    internal string? Accent { get; init; }
    internal string? OnMinimize { get; init; }
    internal string? OnMaximize { get; init; }
    internal string? OnRestore { get; init; }
    internal string? OnClose { get; init; }
    internal string? OnShown { get; init; }
    internal string? OnReady { get; init; }
    internal string? Image { get; init; }
    internal string? ButtonImage { get; init; }
    internal bool ShowButtonImageCaption => !IsTaskbarLauncher &&
        (OpenLayout is not null || IsStartMenuLauncher || Role == VisualWidgetRole.Settings);
    internal VisualFileDialog FileDialog { get; init; }
    internal string? Animation { get; init; }
    internal string? AnimationImage { get; init; }
    internal int? AnimationX { get; init; }
    internal int? AnimationY { get; init; }
    internal int? FrameDurationMs { get; init; }
    internal string ClockFormat { get; init; } = VisualMarkup.ClockHourMinuteFormat;
    internal string? ClockDateFormat { get; init; }
    internal IReadOnlyList<VisualMotionPoint> MotionPath { get; init; } = [];
    internal bool IsStartMenuLauncher { get; init; }
    internal bool IsTaskbarLauncher { get; init; }
    internal bool CanOpenLayout { get; init; }
    internal string? OpenLayout { get; init; }
}

internal sealed partial class VisualDesignerLayout
{
    private readonly string source;
    private readonly string path;
    private readonly VisualMarkup markup;
    private readonly Dictionary<int, VisualDesignNode> nodes = [];
    private readonly Dictionary<int, VisualDesignNode> parents = [];
    private readonly int[] lineStarts;
    private readonly string newline;

    private VisualDesignerLayout(string source, string path, VisualMarkup markup)
    {
        this.source = source;
        this.path = path;
        this.markup = markup;
        lineStarts = FindLineStarts(source);
        newline = lineStarts.Length > 1 && source[lineStarts[1] - 1] == '\n' &&
            lineStarts[1] > 1 && source[lineStarts[1] - 2] == '\r' ? "\r\n" :
            lineStarts.Length > 1 && source[lineStarts[1] - 1] == '\r' ? "\r" : "\n";
        IndexNodes(markup.Root);
    }

    internal VisualDesignNode Root => markup.Root;

    internal int? GetInheritedLetterSpacing(int id)
    {
        TryFindInheritedLetterSpacing(Root, id, inherited: null, out int? spacing);
        return spacing;
    }

    private static bool TryFindInheritedLetterSpacing(VisualDesignNode node, int id, int? inherited, out int? spacing)
    {
        if (node.Id == id)
        {
            spacing = inherited;
            return true;
        }

        foreach (VisualDesignNode child in node.Children)
        {
            if (TryFindInheritedLetterSpacing(child, id, node.LetterSpacing ?? inherited, out spacing))
                return true;
        }
        spacing = null;
        return false;
    }
    internal bool HasDocumentTabs => markup.HasDocumentTabs;
    internal IReadOnlyList<string> FieldNames => markup.FieldNames;
    internal string? ManagedSaveHandler => nodes.Values.FirstOrDefault(node => node.Kind == VisualWidgetKind.TabStrip)?.SaveDocument;
    internal IReadOnlySet<string> Handlers => markup.Handlers.Concat(new[]
    {
        Root.OnMinimize, Root.OnMaximize, Root.OnRestore, Root.OnClose, Root.OnShown, Root.OnReady, ManagedSaveHandler,
    }.OfType<string>()).ToHashSet(StringComparer.Ordinal);

    internal static VisualDesignerLayout Parse(string source, string path) =>
        new(source, path, VisualMarkup.Parse(source, path));

    internal VisualDesignNode GetNode(int id) => nodes.TryGetValue(id, out VisualDesignNode? node)
        ? node : throw new VisualMarkupException("Izbrani gradnik ni več v postavitvi.");

    internal VisualDesignNode? GetParent(int id) => parents.GetValueOrDefault(id);

    internal string SetForm(bool enabled)
    {
        VisualWidgetKind kind = enabled ? VisualWidgetKind.Form : VisualWidgetKind.Window;
        if (Root.Kind == kind)
            return source;
        if (Root.Role == VisualWidgetRole.Desktop || markup.StarFlight is not null || Root.Image is not null ||
            Root.Animation is not null || Root.AnimationImage is not null ||
            string.Equals(Path.GetFileName(path), ProjectWorkspace.BootLayoutFileName, StringComparison.OrdinalIgnoreCase))
            throw new VisualMarkupException("Obrazec je na voljo v glavni postavitvi projekta.");

        VisualDesignerLayout layout = this;
        IReadOnlyList<string> removedAttributes = enabled ? ["Workspace"] : VisualMarkup.FormOnlyAttributes;
        foreach (string attribute in removedAttributes)
        {
            string updated = layout.UpdateAttribute(layout.Root.Id, attribute, null, validate: false);
            if (!ReferenceEquals(updated, layout.source))
                layout = new VisualDesignerLayout(updated, path, markup);
        }
        if (!enabled && HasDocumentTabs)
        {
            string updated = layout.UpdateAttribute(layout.Root.Id, "Workspace", "true", validate: false);
            layout = new VisualDesignerLayout(updated, path, markup);
        }
        return layout.RenameRoot(kind);
    }

    private string RenameRoot(VisualWidgetKind kind)
    {
        ElementPosition root = FindElementPositions()[0];
        string name = kind.ToString();
        int openingName = root.Start + 1;
        int nameLength = Root.Kind.ToString().Length;
        if (root.CloseStart < 0)
            return Replace(openingName, openingName + nameLength, name);

        int closingName = root.CloseStart + 2;
        string contents = source[(openingName + nameLength)..closingName];
        return Replace(openingName, closingName + nameLength, name + contents + name);
    }

    internal string Insert(int containerId, int index, VisualWidgetKind kind, bool documentPath = false, bool namedField = false)
    {
        VisualDesignNode container = GetNode(containerId);
        if (namedField && (kind != VisualWidgetKind.TextBox || documentPath))
            throw new VisualMarkupException("Poimenovano polje zahteva navadno vnosno polje.");
        if (container.Kind is not (VisualWidgetKind.Window or VisualWidgetKind.Form or VisualWidgetKind.StackPanel or
            VisualWidgetKind.ConstraintLayout or VisualWidgetKind.Clock) ||
            index < 0 || index > container.Children.Count)
            throw new VisualMarkupException("Izberi veljavno mesto za gradnik.");
        if (kind == VisualWidgetKind.Guideline && container.Kind != VisualWidgetKind.ConstraintLayout)
            throw new VisualMarkupException("Vodilo dodaj neposredno v ConstraintLayout.");

        if (kind == VisualWidgetKind.Calendar)
        {
            if (!CanInsertCalendar(container))
                throw new VisualMarkupException("Koledar lahko dodaš enkrat, neposredno v gradnik Ura.");
        }
        else if (container.Kind == VisualWidgetKind.Clock)
        {
            throw new VisualMarkupException("V gradnik Ura lahko dodaš koledar.");
        }
        else if (kind == VisualWidgetKind.Clock)
        {
            if (!CanInsertClock(container))
                throw new VisualMarkupException("Uro lahko dodaš enkrat, neposredno v opravilno vrstico namizja.");
            index = container.Children.Count;
        }
        else if (Root.Role == VisualWidgetRole.Desktop &&
            kind is not (VisualWidgetKind.StackPanel or VisualWidgetKind.TextBlock or VisualWidgetKind.Button))
            throw new VisualMarkupException("Na namizje lahko dodaš besedilo, gumb ali skupino gradnikov.");

        string addition = kind switch
        {
            VisualWidgetKind.StackPanel => "<StackPanel />",
            VisualWidgetKind.ConstraintLayout => "<ConstraintLayout Height=\"240\" />",
            VisualWidgetKind.Guideline => NewGuidelineMarkup(container),
            VisualWidgetKind.TextBlock => "<TextBlock Text=\"Besedilo\" />",
            VisualWidgetKind.TextBox when documentPath => "<TextBox DocumentPath=\"true\" Label=\"Pot dokumenta\" Placeholder=\"/zapiski.txt\" />",
            VisualWidgetKind.TextBox when namedField =>
                $"<TextBox Field=\"{NextName(FieldNames.ToHashSet(StringComparer.Ordinal), "field")}\" Placeholder=\"Vnesi besedilo\" />",
            VisualWidgetKind.TextBox => "<TextBox Name=\"input\" Label=\"Vnos\" Placeholder=\"Vnesi besedilo\" />",
            VisualWidgetKind.Button => "<Button Text=\"Gumb\" />",
            VisualWidgetKind.Clock => "<Clock Align=\"Right\" Format=\"HH:mm\" DateFormat=\"dd.MM.yyyy\" FontSize=\"16\" />",
            VisualWidgetKind.Calendar => "<Calendar />",
            VisualWidgetKind.TabStrip => "<TabStrip Labels=\"Beležka|Osnutek|Tretji\" Height=\"42\" />",
            VisualWidgetKind.PixelCanvas => "<PixelCanvas Width=\"480\" Height=\"336\" />",
            VisualWidgetKind.InstalledApps => "<InstalledApps Height=\"336\" />",
            VisualWidgetKind.FileExplorer => "<FileExplorer Height=\"446\" />",
            _ => throw new VisualMarkupException("Tega gradnika ni mogoče dodati v postavitev."),
        };

        if (container.Kind == VisualWidgetKind.ConstraintLayout && kind != VisualWidgetKind.Guideline)
        {
            int top = Math.Min(1200, 12 + index * 44);
            addition = addition.Insert(addition.Length - 3, FormattableString.Invariant(
                $" LeftTo=\"parent.Left\" TopTo=\"parent.Top\" LeftMargin=\"12\" TopMargin=\"{top}\""));
        }
        return InsertChild(container, index, addition);
    }

    private static string NewGuidelineMarkup(VisualDesignNode container)
    {
        var names = container.Children.Select(child => child.Constraints?.LayoutId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        int index = 1;
        string id = "guide";
        while (names.Contains(id))
            id = FormattableString.Invariant($"guide{++index}");
        return $"<Guideline LayoutId=\"{id}\" Orientation=\"Vertical\" Percent=\"50\" />";
    }

    internal string AppendWidgetMarkup(int containerId, string markup)
    {
        VisualDesignNode container = GetNode(containerId);
        return InsertChild(container, container.Children.Count, markup);
    }

    private string InsertChild(VisualDesignNode container, int index, string addition)
    {
        ElementPosition[] positions = FindElementPositions();
        ElementPosition target = positions[container.Id];
        string containerIndent = LineIndent(target.Start) ?? string.Empty;
        string childIndent = container.Children.Select(child => LineIndent(positions[child.Id].Start))
            .OfType<string>().FirstOrDefault() ?? containerIndent + "    ";

        if (target.CloseStart < 0)
        {
            int slash = FindOpeningEnd(target.Start) - 1;
            return Replace(BeforeMarkupGap(slash), slash + 2,
                $">{newline}{childIndent}{addition}{newline}{containerIndent}</{container.Kind}>");
        }

        if (index < container.Children.Count)
        {
            int nextStart = positions[container.Children[index].Id].Start;
            string? nextIndent = LineIndent(nextStart);
            return Replace(nextStart, nextStart, nextIndent is null ? addition : addition + newline + nextIndent);
        }

        return AppendChild(target.CloseStart, childIndent, addition);
    }

    internal string UpdateWallpaperLayer(int index, VisualWallpaperLayer? layer)
    {
        if (Root.Role != VisualWidgetRole.Desktop || index < 0 || index > Root.WallpaperLayers.Count ||
            (layer is null && index == Root.WallpaperLayers.Count))
            throw new VisualMarkupException("Izberi veljavno plast ozadja namizja.");

        var layers = new List<ElementPosition>(Root.WallpaperLayers.Count);
        ElementPosition[] positions = FindElementPositions(wallpaperLayers: layers);
        string? markup = layer is null ? null : FormatWallpaperLayer(layer);
        if (index < layers.Count)
        {
            ElementPosition position = layers[index];
            int end = FindOpeningEnd(position.CloseStart < 0 ? position.Start : position.CloseStart) + 1;
            return markup is null ? RemoveLayer(position.Start, end) : Replace(position.Start, end, markup);
        }

        ElementPosition root = positions[0];
        string rootIndent = LineIndent(root.Start) ?? string.Empty;
        string childIndent = layers.Select(item => LineIndent(item.Start))
            .Concat(Root.Children.Select(child => LineIndent(positions[child.Id].Start)))
            .OfType<string>().FirstOrDefault() ?? rootIndent + "    ";
        if (root.CloseStart < 0)
        {
            int slash = FindOpeningEnd(root.Start) - 1;
            return Replace(BeforeMarkupGap(slash), slash + 2,
                $">{newline}{childIndent}{markup}{newline}{rootIndent}</Window>");
        }
        return AppendChild(root.CloseStart, childIndent, markup!);
    }

    private static string FormatWallpaperLayer(VisualWallpaperLayer layer) => FormattableString.Invariant(
        $"<WallpaperLayer Image=\"{EscapeAttribute(layer.Image, '"')}\" ZIndex=\"{layer.ZIndex}\" X=\"{layer.X}\" Y=\"{layer.Y}\" Width=\"{layer.Width}\" Height=\"{layer.Height}\" />");

    private string AppendChild(int closing, string indentation, string content)
    {
        if (LineIndent(closing) is not { } closingIndent)
            return Replace(closing, closing, content);

        int lineStart = closing - closingIndent.Length;
        return Replace(lineStart, lineStart, indentation + content + newline);
    }

    private string RemoveLayer(int start, int end)
    {
        (start, end) = RemovalRange(start, end);
        return Replace(start, end, string.Empty);
    }

    private (int Start, int End) RemovalRange(int start, int end)
    {
        int lineEnd = end;
        while (lineEnd < source.Length && source[lineEnd] is ' ' or '\t')
            lineEnd++;
        if (LineIndent(start) is { } indent && lineEnd < source.Length && source[lineEnd] is '\r' or '\n')
        {
            if (source[lineEnd++] == '\r' && lineEnd < source.Length && source[lineEnd] == '\n')
                lineEnd++;
            return (start - indent.Length, lineEnd);
        }
        return (start, end);
    }

    internal static bool CanInsertClock(VisualDesignNode container) =>
        container.Role == VisualWidgetRole.Taskbar && container.Children.All(child => child.Kind != VisualWidgetKind.Clock);

    internal static bool CanInsertCalendar(VisualDesignNode container) =>
        container.Kind == VisualWidgetKind.Clock && container.Children.Count == 0;

    internal string BindButton(int buttonId, string handler)
    {
        VisualDesignNode button = GetNode(buttonId);
        if (button.Kind != VisualWidgetKind.Button || !VisualMarkup.IsIdentifier(handler))
            throw new VisualMarkupException("Dogodek Click mora poimenovati veljavno funkcijo ArcticC na gumbu.");

        return UpdateAttribute(buttonId, "Click", handler);
    }

    internal string UpdateProperty(int id, VisualWidgetProperty property, string? value)
    {
        if (ConstraintPropertyAttribute(property) is { } constraint)
            return UpdateConstraintProperty(id, constraint, value);

        VisualDesignNode node = GetNode(id);
        string attribute = property switch
        {
            VisualWidgetProperty.Text when node.Kind is VisualWidgetKind.Window or VisualWidgetKind.Form => "Title",
            VisualWidgetProperty.Text when node.Kind == VisualWidgetKind.TextBox => "Label",
            VisualWidgetProperty.Text when node.Kind is VisualWidgetKind.TextBlock or VisualWidgetKind.Button => "Text",
            VisualWidgetProperty.Placeholder when node.Kind == VisualWidgetKind.TextBox => "Placeholder",
            VisualWidgetProperty.Field when node.Field is not null => "Field",
            VisualWidgetProperty.Width => "Width",
            VisualWidgetProperty.Height => "Height",
            VisualWidgetProperty.FontSize => "FontSize",
            VisualWidgetProperty.LetterSpacing => "LetterSpacing",
            VisualWidgetProperty.CornerRadius when VisualMarkup.SupportsCornerRadius(node.Kind) => "CornerRadius",
            VisualWidgetProperty.Foreground => "Foreground",
            VisualWidgetProperty.Background => "Background",
            VisualWidgetProperty.BackgroundImage or VisualWidgetProperty.WallpaperCanvasWidth or VisualWidgetProperty.WallpaperCanvasHeight or
                VisualWidgetProperty.WallpaperFit when node is { Id: 0, Kind: VisualWidgetKind.Window, Role: VisualWidgetRole.Desktop } => property.ToString(),
            VisualWidgetProperty.InputForeground when node.Kind == VisualWidgetKind.TextBox => "InputForeground",
            VisualWidgetProperty.Click when node.Kind == VisualWidgetKind.Button => "Click",
            VisualWidgetProperty.ButtonImage when node.Kind == VisualWidgetKind.Button => "Image",
            VisualWidgetProperty.FileDialog when node.Kind == VisualWidgetKind.Button && node.Role == VisualWidgetRole.None &&
                !node.IsStartMenuLauncher => "FileDialog",
            VisualWidgetProperty.OpenLayout when node.CanOpenLayout => "Open",
            VisualWidgetProperty.Orientation when node.Kind == VisualWidgetKind.StackPanel && node.Role == VisualWidgetRole.None => "Orientation",
            VisualWidgetProperty.Multiline when node.Kind == VisualWidgetKind.TextBox => "Multiline",
            VisualWidgetProperty.Workspace when node.Id == 0 && node.Kind == VisualWidgetKind.Window &&
                node.Role == VisualWidgetRole.None => "Workspace",
            VisualWidgetProperty.Terminal when node is { Id: 0, Kind: VisualWidgetKind.Window or VisualWidgetKind.Form,
                Role: VisualWidgetRole.None, ProcessWindow: false } => "Terminal",
            VisualWidgetProperty.ContextMenu when node.Id == 0 && node.Kind == VisualWidgetKind.Window &&
                node.Role == VisualWidgetRole.Desktop => "ContextMenu",
            VisualWidgetProperty.ShowShortcuts when node.Id == 0 && node.Kind == VisualWidgetKind.Window &&
                node.Role == VisualWidgetRole.Desktop => "ShowShortcuts",
            VisualWidgetProperty.ResultTarget when node.Kind == VisualWidgetKind.Button && node.Role == VisualWidgetRole.None => "ResultTarget",
            VisualWidgetProperty.TabLabels when node.Kind == VisualWidgetKind.TabStrip => "Labels",
            VisualWidgetProperty.SaveDocument when node.Kind == VisualWidgetKind.TabStrip => "SaveDocument",
            VisualWidgetProperty.CanvasReadOnly when node.Kind == VisualWidgetKind.PixelCanvas => "ReadOnly",
            VisualWidgetProperty.ClockFormat when node.Kind == VisualWidgetKind.Clock => "Format",
            VisualWidgetProperty.ClockDateFormat when node.Kind == VisualWidgetKind.Clock => "DateFormat",
            VisualWidgetProperty.TitleBarBackground or VisualWidgetProperty.TitleBarForeground or
                VisualWidgetProperty.ControlBackground or VisualWidgetProperty.ControlForeground or VisualWidgetProperty.CloseBackground
                or VisualWidgetProperty.OnMinimize or VisualWidgetProperty.OnMaximize or VisualWidgetProperty.OnRestore or
                VisualWidgetProperty.OnClose when node.Kind == VisualWidgetKind.Form => property.ToString(),
            VisualWidgetProperty.Accent when node.Kind is VisualWidgetKind.Window or VisualWidgetKind.Calendar => "Accent",
            VisualWidgetProperty.OnShown or VisualWidgetProperty.OnReady
                when node.Kind == VisualWidgetKind.Window => property.ToString(),
            VisualWidgetProperty.Image or VisualWidgetProperty.Animation or VisualWidgetProperty.AnimationImage or
                VisualWidgetProperty.AnimationX or VisualWidgetProperty.AnimationY or VisualWidgetProperty.FrameDurationMs
                when node.Id == 0 && node.Kind == VisualWidgetKind.Window && node.Role == VisualWidgetRole.None => property.ToString(),
            _ => throw new VisualMarkupException("Izbrani gradnik ne podpira te lastnosti."),
        };
        if (property == VisualWidgetProperty.Text && value is null)
            throw new VisualMarkupException("Za besedilo gradnika vnesi vrednost.");
        if (property == VisualWidgetProperty.Field && string.IsNullOrWhiteSpace(value))
            throw new VisualMarkupException("Vnesi ime polja.");
        if (string.IsNullOrWhiteSpace(value) && property is not (VisualWidgetProperty.Text or VisualWidgetProperty.Placeholder))
            value = null;

        return property switch
        {
            VisualWidgetProperty.Animation or VisualWidgetProperty.AnimationImage => UpdateAnimationSource(node, property, value),
            VisualWidgetProperty.AnimationX or VisualWidgetProperty.AnimationY => UpdateAnimationPosition(node, property, value),
            _ => UpdateAttribute(id, attribute, value),
        };
    }

    internal static string? ConstraintPropertyAttribute(VisualWidgetProperty property) => property switch
    {
        VisualWidgetProperty.ConstraintWidth => "Width",
        VisualWidgetProperty.ConstraintHeight => "Height",
        VisualWidgetProperty.GuideOrientation => "Orientation",
        VisualWidgetProperty.GuidePosition => "GuidePosition",
        VisualWidgetProperty.BarrierEdge => "Edge",
        VisualWidgetProperty.BarrierReferences or VisualWidgetProperty.ChainReferences => "References",
        VisualWidgetProperty.BarrierMargin => "Margin",
        VisualWidgetProperty.ChainStyle => "Style",
        VisualWidgetProperty.ChainGap => "Gap",
        VisualWidgetProperty.ChainBias => "Bias",
        VisualWidgetProperty.LayoutId or VisualWidgetProperty.LeftTo or VisualWidgetProperty.RightTo or
            VisualWidgetProperty.TopTo or VisualWidgetProperty.BottomTo or VisualWidgetProperty.LeftMargin or
            VisualWidgetProperty.RightMargin or VisualWidgetProperty.TopMargin or VisualWidgetProperty.BottomMargin or
            VisualWidgetProperty.HorizontalBias or VisualWidgetProperty.VerticalBias => property.ToString(),
        _ => null,
    };

    internal string UpdateConstraintProperty(int id, string attribute, string? value)
    {
        VisualDesignNode node = GetNode(id);
        bool supportsAttribute = node.Kind switch
        {
            VisualWidgetKind.Guideline => attribute is "LayoutId" or "Orientation" or "GuidePosition",
            VisualWidgetKind.Barrier => attribute is "LayoutId" or "Edge" or "References" or "Margin",
            VisualWidgetKind.Chain => attribute is "Style" or "References" or "Gap" or "Bias",
            _ => attribute is "LayoutId" or "LeftTo" or "RightTo" or "TopTo" or "BottomTo" or "LeftMargin" or
                "RightMargin" or "TopMargin" or "BottomMargin" or "HorizontalBias" or "VerticalBias" or "Width" or "Height",
        };
        if (GetParent(id) is not { Kind: VisualWidgetKind.ConstraintLayout } parent || !supportsAttribute)
            throw new VisualMarkupException("Izbrani gradnik ne podpira te omejitve postavitve.");

        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (attribute == "GuidePosition" && node.ConstraintGuide is { } guide)
            return UpdateGuidePosition(id, guide, value);
        if (attribute != "LayoutId" || node.Constraints?.LayoutId is not { } oldId || value == oldId)
            return UpdateAttribute(id, attribute, value);

        string updated = UpdateAttribute(id, attribute, value, validate: false);
        foreach (VisualDesignNode sibling in parent.Children)
        {
            if (sibling.ConstraintBarrier is { } barrier)
                RewriteReferences(sibling.Id, barrier.References);
            if (sibling.ConstraintChain is { } chain)
            {
                RewriteReferences(sibling.Id, chain.References);
                RewriteAnchor(sibling.Id, "StartTo", chain.Near);
                RewriteAnchor(sibling.Id, "EndTo", chain.Far);
            }
            if (sibling.Constraints is not { } siblingConstraints)
                continue;

            RewriteAnchor(sibling.Id, "LeftTo", siblingConstraints.LeftTo);
            RewriteAnchor(sibling.Id, "RightTo", siblingConstraints.RightTo);
            RewriteAnchor(sibling.Id, "TopTo", siblingConstraints.TopTo);
            RewriteAnchor(sibling.Id, "BottomTo", siblingConstraints.BottomTo);
        }

        _ = VisualMarkup.Parse(updated, path);
        return updated;

        void RewriteAnchor(int nodeId, string name, VisualConstraintAnchor? anchor)
        {
            if (anchor?.Target == oldId)
                RewriteAttribute(nodeId, name, $"{RequireNewId()}.{anchor.Edge}");
        }

        void RewriteReferences(int nodeId, IReadOnlyList<string> references)
        {
            if (!references.Contains(oldId, StringComparer.Ordinal))
                return;
            string newId = RequireNewId();
            RewriteAttribute(nodeId, "References", string.Join(',', references.Select(reference => reference == oldId ? newId : reference)));
        }

        void RewriteAttribute(int nodeId, string name, string text) => updated = new VisualDesignerLayout(updated, path, markup)
            .UpdateAttribute(nodeId, name, text, validate: false);

        string RequireNewId() => value ?? throw new VisualMarkupException(
            "ID je v uporabi. Najprej spremeni povezave, ki ga uporabljajo.");
    }

    private string UpdateGuidePosition(int id, VisualConstraintGuide guide, string? value)
    {
        string[] parts = value?.Split(':', StringSplitOptions.TrimEntries) ?? [];
        if (parts.Length != 2 || parts[0] is not ("Offset" or "EndOffset" or "Percent") ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            throw new VisualMarkupException("Položaj zapiši v obliki Offset:24, EndOffset:24 ali Percent:50.");

        string current = guide.PositionKind.ToString();
        if (parts[0] == current)
            return UpdateAttribute(id, current, parts[1]);

        string updated = UpdateAttribute(id, current, null, validate: false);
        return new VisualDesignerLayout(updated, path, markup).UpdateAttribute(id, parts[0], parts[1]);
    }

    private string UpdateAnimationSource(VisualDesignNode node, VisualWidgetProperty property, string? value)
    {
        bool isFolder = property == VisualWidgetProperty.Animation;
        if (value is not null)
        {
            return isFolder
                ? UpdateBootMediaProperties(("Animation", value), ("AnimationImage", null))
                : UpdateBootMediaProperties(("AnimationImage", value), ("Animation", null), ("FrameDurationMs", null));
        }

        string? current = isFolder ? node.Animation : node.AnimationImage;
        if (current is null)
            return source;
        if (node.MotionPath.Count > 0)
            throw new VisualMarkupException("Izberi drug vir animacije ali najprej odstrani MotionPath v zavihku XML.");

        return UpdateBootMediaProperties(
            (property.ToString(), null), ("AnimationX", null), ("AnimationY", null), ("FrameDurationMs", null));
    }

    private string UpdateAnimationPosition(VisualDesignNode node, VisualWidgetProperty property, string? value)
    {
        if (node.MotionPath.Count > 0)
            throw new VisualMarkupException("Položaj animacije določa MotionPath v zavihku XML.");
        if (value is null)
            return UpdateBootMediaProperties(("AnimationX", null), ("AnimationY", null));

        string x = property == VisualWidgetProperty.AnimationX ? value : node.AnimationX?.ToString(CultureInfo.InvariantCulture) ?? "0";
        string y = property == VisualWidgetProperty.AnimationY ? value : node.AnimationY?.ToString(CultureInfo.InvariantCulture) ?? "0";
        return UpdateBootMediaProperties(("AnimationX", x), ("AnimationY", y));
    }

    private string UpdateBootMediaProperties(params (string Name, string? Value)[] properties)
    {
        VisualDesignerLayout layout = this;
        foreach ((string name, string? value) in properties)
        {
            string updated = layout.UpdateAttribute(Root.Id, name, value, validate: false);
            layout = new VisualDesignerLayout(updated, path, markup);
        }
        _ = VisualMarkup.Parse(layout.source, path);
        return layout.source;
    }

    private string UpdateAttribute(int id, string name, string? value, bool validate = true)
    {
        ElementPosition position = FindElementPositions(id, name)[id];
        if (position.Attribute is { } attribute)
        {
            if (string.Equals(attribute.Value, value, StringComparison.Ordinal))
                return source;

            int equals = source.IndexOf('=', attribute.Start);
            int quote = equals + 1;
            while (char.IsWhiteSpace(source[quote]))
                quote++;
            int closingQuote = source.IndexOf(source[quote], quote + 1);
            return value is null
                ? Replace(BeforeMarkupGap(attribute.Start), closingQuote + 1, string.Empty, validate)
                : Replace(quote + 1, closingQuote, EscapeAttribute(value, source[quote]), validate);
        }

        if (value is null)
            return source;

        int end = FindOpeningEnd(position.Start);
        int delimiter = source[end - 1] == '/' ? end - 1 : end;
        int insertion = BeforeMarkupGap(delimiter);
        return Replace(insertion, insertion, $" {name}=\"{EscapeAttribute(value, '"')}\"", validate);
    }

    private static string EscapeAttribute(string value, char quote)
    {
        string escaped = value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\t", "&#x9;", StringComparison.Ordinal)
            .Replace("\n", "&#xA;", StringComparison.Ordinal)
            .Replace("\r", "&#xD;", StringComparison.Ordinal);
        return quote == '"' ? escaped.Replace("\"", "&quot;", StringComparison.Ordinal) :
            escaped.Replace("'", "&apos;", StringComparison.Ordinal);
    }

    private string Replace(int start, int end, string replacement, bool validate = true)
    {
        string updated = string.Concat(source.AsSpan(0, start), replacement.AsSpan(), source.AsSpan(end));
        // Check the resulting markup against the same constraints as the hosted page before changing the editor.
        if (validate)
            _ = VisualMarkup.Parse(updated, path);
        return updated;
    }

    private void IndexNodes(VisualDesignNode node)
    {
        nodes.Add(node.Id, node);
        foreach (VisualDesignNode child in node.Children)
        {
            parents.Add(child.Id, node);
            IndexNodes(child);
        }
    }

    private ElementPosition[] FindElementPositions(int attributeNodeId = -1, string? attributeName = null,
        List<ElementPosition>? wallpaperLayers = null)
    {
        var positions = new List<ElementPosition>(nodes.Count);
        var parents = new Stack<int>();
        using var text = new StringReader(source);
        using XmlReader reader = XmlReader.Create(text, VisualMarkup.CreateReaderSettings());
        var line = (IXmlLineInfo)reader;
        string? excluded = null;
        while (reader.Read())
        {
            if (excluded is not null)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1)
                {
                    if (excluded == "WallpaperLayer" && wallpaperLayers is not null)
                        wallpaperLayers[^1] = wallpaperLayers[^1] with { CloseStart = NamePosition(line) - 2 };
                    excluded = null;
                }
                continue;
            }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.Depth == 1 && reader.Name is "MotionPath" or "WallpaperLayer" or "WallpaperAnimation")
                {
                    if (reader.Name == "WallpaperLayer")
                        wallpaperLayers?.Add(new ElementPosition(NamePosition(line) - 1, CloseStart: -1, null));
                    if (!reader.IsEmptyElement)
                        excluded = reader.Name;
                    continue;
                }
                int start = NamePosition(line) - 1;
                if (!reader.IsEmptyElement)
                    parents.Push(positions.Count);
                AttributePosition? attribute = null;
                if (positions.Count == attributeNodeId && attributeName is not null && reader.MoveToAttribute(attributeName))
                {
                    attribute = new AttributePosition(NamePosition(line), reader.Value);
                    reader.MoveToElement();
                }
                positions.Add(new ElementPosition(start, CloseStart: -1, attribute));
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                int parent = parents.Pop();
                positions[parent] = positions[parent] with { CloseStart = NamePosition(line) - 2 };
            }
        }
        return positions.ToArray();
    }

    private int NamePosition(IXmlLineInfo info) => lineStarts[info.LineNumber - 1] + info.LinePosition - 1;

    private int FindOpeningEnd(int start)
    {
        // The markup has already passed the XML parser, so the opening tag always has a closing delimiter.
        char quote = '\0';
        for (int index = start + 1; index < source.Length; index++)
        {
            char character = source[index];
            if (quote != '\0')
            {
                if (character == quote)
                    quote = '\0';
            }
            else if (character == '>')
                return index;
            else if (character is '\'' or '"')
                quote = character;
        }

        throw new VisualMarkupException("Značka gradnika ni zaključena.");
    }

    private int BeforeMarkupGap(int index)
    {
        while (char.IsWhiteSpace(source[index - 1]))
            index--;
        return index;
    }

    private string? LineIndent(int offset)
    {
        int line = Array.BinarySearch(lineStarts, offset);
        int lineStart = lineStarts[line < 0 ? ~line - 1 : line];
        ReadOnlySpan<char> prefix = source.AsSpan(lineStart, offset - lineStart);
        return prefix.IndexOfAnyExcept(' ', '\t') < 0 ? prefix.ToString() : null;
    }

    private static int[] FindLineStarts(string value)
    {
        var starts = new List<int> { 0 };
        for (int index = 0; index < value.Length; index++)
        {
            if (value[index] == '\r' && index + 1 < value.Length && value[index + 1] == '\n')
                index++;
            if (value[index] is '\r' or '\n')
                starts.Add(index + 1);
        }
        return starts.ToArray();
    }

    private readonly record struct ElementPosition(int Start, int CloseStart, AttributePosition? Attribute);
    private readonly record struct AttributePosition(int Start, string Value);
}
