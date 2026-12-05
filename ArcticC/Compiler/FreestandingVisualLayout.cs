using System.Globalization;
using System.Text;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    internal const int ScreenWidth = 1024;
    internal const int ScreenHeight = 768;
    private const int WindowPadding = 20;
    private const int PanelPadding = 12;
    private const int WidgetGap = 12;
    private const int CellWidth = 6;
    private static int DefaultLetterSpacing(int scale) => scale == 1 ? -1 : -2;
    private static int TextAdvance(int scale, int spacing) => CellWidth * scale + spacing;
    private static int TextWidth(int length, int scale, int spacing) => length == 0 ? 0 : length * TextAdvance(scale, spacing) - spacing;
    private static int TextColumns(int width, int scale, int spacing) => width < CellWidth * scale
        ? 0 : 1 + (width - CellWidth * scale) / TextAdvance(scale, spacing);
    private const int CellHeight = 8;
    private const int MaximumCounterDigits = 11;
    private const int FieldInset = 8;
    private const int FieldLabelGap = 6;
    private const int DesktopMargin = 12;
    private const int DesktopCloseWidth = 92;
    private const int DesktopCloseHeight = 32;
    internal const int TaskbarPinDefaultWidth = 44;
    internal const int TaskbarPinDefaultHeight = 38;
    private const int TaskbarIconSize = 26;
    private const int FormHeaderHeight = 30;
    private const int FormTaskbarHeight = 44;
    private const int MinimumFormWidth = 144;
    private const int DesktopColor = 0xDCE7E8;
    private const int WindowColor = 0xFFFFFF;
    private const int PanelColor = 0xF1F7F7;
    private const int TextColor = 0x172433;
    private const int ButtonColor = 0x14554E;
    private const int InactiveButtonColor = 0x55716F;
    private const int BootScreenMinimumTicks = 65;
    private const string BootScreenMessage = "GUI boot screen\n";
    private const string ReadyMessage = "GUI ready\n";
    private const string PackageInstallReadyMessage = "ACAPP install ready\n";
    private const string CounterMessage = "GUI counter: ";
    private const string TextResultMessage = "GUI result: ";
    private const string UnavailableMessage = "GUI unavailable\n";
    private const string StartMenuMessage = "GUI start menu\n";
    private const string SettingsOpenedMessage = "GUI settings opened\n";
    private const string SettingsClosedMessage = "GUI settings closed\n";

    private readonly Widget window;
    private readonly DesktopScene? desktop;

    private FreestandingVisualLayout(Widget window, bool hasTextBox, DesktopScene? desktop = null, BootArtwork? artwork = null,
        BootMedia? media = null)
    {
        this.window = window;
        HasTextBox = hasTextBox;
        this.desktop = desktop;
        Artwork = artwork;
        Media = media;
    }

    internal bool HasTextBox { get; }
    internal bool HasTerminal => window.Design?.Terminal == true;
    internal bool HasForm => window.IsForm;
    internal bool UsesTextInput => HasTextBox || HasTerminal;
    internal bool HasApplicationTextBox => desktop?.Applications.Any(application => application.HasTextBox) == true;
    internal bool HasApplicationEditorCommands => desktop?.Applications.Any(application => ContainsEditorCommands(application.Window)) == true;
    internal bool HasApplicationFileDialogs => desktop?.Applications.Any(application => ContainsFileDialog(application.Window)) == true;
    internal bool HasDesktopFiles => desktop?.HasDesktopFiles == true;
    internal bool HasDesktopShortcutStorage => desktop is { ContextMenu: true } scene &&
        scene.StartMenu.Children.Any(launcher => launcher.OpenLayout is not null);
    internal bool HasFileExplorer => desktop?.Applications.Any(application => ContainsFileExplorer(application.Window)) == true;
    internal bool HasPixelCanvas => desktop?.Applications.Any(application => ContainsPixelCanvas(application.Window)) == true;

    private static bool ContainsFileExplorer(Widget widget) => widget.Design?.Kind == VisualWidgetKind.FileExplorer ||
        widget.Children.Any(ContainsFileExplorer);

    private static bool ContainsLegacyFileExplorer(Widget widget) =>
        widget.Design?.Kind == VisualWidgetKind.FileExplorer && widget.Children.Count == 0 ||
        widget.Children.Any(ContainsLegacyFileExplorer);

    private static bool ContainsPixelCanvas(Widget widget) => widget.Design?.Kind == VisualWidgetKind.PixelCanvas ||
        widget.Children.Any(ContainsPixelCanvas);
    internal BootArtwork? Artwork { get; }
    internal BootMedia? Media { get; }

    internal static FreestandingVisualLayout Load(string layoutPath) => Load(layoutPath, bootScreen: false);

    internal static FreestandingVisualLayout LoadBootScreen(string layoutPath) => Load(layoutPath, bootScreen: true);

    private static bool ContainsFileDialog(Widget widget) =>
        widget.FileDialog != VisualFileDialog.None || widget.Children.Any(ContainsFileDialog);

    private static bool ContainsEditorCommands(Widget widget) =>
        widget.Design?.EditorCommand is not (null or VisualEditorCommand.None) || widget.Children.Any(ContainsEditorCommands);

    internal static FreestandingVisualLayout LoadDesktop(string layoutPath, string? mainLayoutPath = null)
    {
        string path = Path.GetFullPath(layoutPath);
        try
        {
            VisualDesignNode root = VisualMarkup.Load(path).Root;
            if (root.Role != VisualWidgetRole.Desktop)
                throw new NativeCompilationException($"{path}: The desktop layout requires a Window with Role=\"Desktop\".");
            ValidateBootOptions(root, path, bootScreen: false);
            ValidateStaticLayout(root, path, bootScreen: false);
            (IReadOnlyList<ApplicationScreen> applications, string? terminalRoute) = ReadApplicationLayouts(root, path,
                mainLayoutPath is null ? null : Path.GetFullPath(mainLayoutPath));
            if (applications.Count(application => ContainsFileExplorer(application.Window)) > 1)
                throw new NativeCompilationException($"{path}: A desktop supports one FileExplorer application.");
            DesktopScene scene = new LayoutMeasure(path, hasTextBox: false, Path.GetDirectoryName(path)!)
                .MeasureDesktop(root, applications, terminalRoute);
            return new FreestandingVisualLayout(scene.Wallpaper, hasTextBox: false, scene);
        }
        catch (VisualMarkupException exception)
        {
            throw new NativeCompilationException(exception.Message);
        }
    }

    private static FreestandingVisualLayout Load(string layoutPath, bool bootScreen, bool allowWorkspace = false,
        string? projectDirectory = null, VisualMarkup? parsedMarkup = null)
    {
        string path = Path.GetFullPath(layoutPath);
        try
        {
            VisualMarkup markup = parsedMarkup ?? VisualMarkup.Load(path);
            if (markup.Root.Role == VisualWidgetRole.Desktop)
                throw new NativeCompilationException($"{path}: Supply the desktop separately from the main and boot layouts.");
            if (markup.Root.ProcessWindow)
                throw new NativeCompilationException($"{path}: ProcessWindow layouts are built into applications with 'arcticc app build'.");
            if (markup.Root.Workspace && !allowWorkspace)
                throw new NativeCompilationException($"{path}: Workspace is supported on application windows opened from the desktop.");
            if (markup.HasDocumentTabs && !allowWorkspace)
                throw new NativeCompilationException($"{path}: Document tabs require an application window opened from the desktop.");
            if (!allowWorkspace && DeclaredApplicationLayouts(markup.Root).Any())
                throw new NativeCompilationException($"{path}: Open launchers belong in the desktop or a window opened by the desktop.");
            if (bootScreen)
            {
                if (markup.Root.Terminal)
                    throw new NativeCompilationException($"{path}: Terminal is not supported on the boot screen.");
                ValidateStaticLayout(markup.Root, path, bootScreen: true);
            }
            ValidateBootOptions(markup.Root, path, bootScreen);
            if (!bootScreen)
                ValidateConstraintLayouts(markup.Root, path);
            if (!bootScreen && markup.StarFlight is not null)
                throw new NativeCompilationException($"{path}: StarFrom and StarTo are only supported on the boot screen.");
            BootMedia? media = bootScreen ? BootMedia.Load(path, markup.Root) : null;
            BootArtwork? artwork = media is null && markup.StarFlight is { } flight ? BootArtwork.Load(path, flight) : null;
            Widget window = new LayoutMeasure(path, markup.HasTextBox, projectDirectory).Measure(markup.Root);
            if (ContainsFileExplorer(window) && !allowWorkspace)
                throw new NativeCompilationException($"{path}: FileExplorer belongs in a desktop application Window or Form.");
            return new FreestandingVisualLayout(window, markup.HasTextBox,
                artwork: artwork, media: media);
        }
        catch (VisualMarkupException exception)
        {
            throw new NativeCompilationException(exception.Message);
        }
    }

    internal string Emit(Func<string, bool, (string Label, int Arity)> handlerLabel, Func<string, string> actionLabel,
        FreestandingVisualLayout? desktop = null)
    {
        var assembly = new AssemblyOutput(handlerLabel, actionLabel, HasTextBox, hasTerminal: HasTerminal);
        return assembly.Emit(window, desktop?.desktop) + assembly.EmitWidgetGraphicsAssembly();
    }

    internal string EmitBootScreen(Func<string, string> actionLabel)
    {
        var assembly = new AssemblyOutput(
            static (_, _) => throw new InvalidOperationException("The boot screen has no button handlers."),
            actionLabel,
            hasTextBox: false, textLabelPrefix: "boot_splash_text_");
        string screen = Media is { } media ? assembly.EmitCustomSplash(window, media) : Artwork is null
            ? assembly.EmitSplash(window) : assembly.EmitIllustratedSplash(window, Artwork);
        return screen + assembly.EmitWidgetGraphicsAssembly();
    }

    private static void ValidateBootOptions(VisualDesignNode root, string path, bool bootScreen)
    {
        if (!bootScreen && (root.Accent is not null || root.OnShown is not null || root.OnReady is not null))
            throw new NativeCompilationException($"{path}: Accent, OnShown and OnReady are only supported on the boot screen.");
        if (!bootScreen && (root.Image is not null || root.Animation is not null || root.AnimationImage is not null || root.MotionPath.Count != 0))
            throw new NativeCompilationException($"{path}: Image, Animation, AnimationImage and MotionPath are only supported on the boot screen.");
    }

    private static void ValidateStaticLayout(VisualDesignNode widget, string path, bool bootScreen)
    {
        string layout = bootScreen ? "boot screen" : "desktop";
        if (widget.Kind == VisualWidgetKind.ConstraintLayout)
            throw new NativeCompilationException($"{path}: ConstraintLayout is not supported on the {layout}. Use it as the content of an ordinary Window or Form.");
        if (bootScreen && widget.Kind is not (VisualWidgetKind.Window or VisualWidgetKind.StackPanel or VisualWidgetKind.TextBlock))
            throw new NativeCompilationException($"{path}: The boot screen supports Window, StackPanel and TextBlock.");
        if (!bootScreen && widget.Kind == VisualWidgetKind.TextBox)
            throw new NativeCompilationException($"{path}: A desktop layout cannot contain a TextBox.");
        if (widget.Text.Contains(VisualMarkup.CounterToken, StringComparison.Ordinal) ||
            widget.Text.Contains(VisualMarkup.ResultToken, StringComparison.Ordinal) ||
            widget.Text.Contains(VisualMarkup.ZoomToken, StringComparison.Ordinal))
            throw new NativeCompilationException($"{path}: The {layout} cannot use runtime text bindings.");
        foreach (VisualDesignNode child in widget.Children)
            ValidateStaticLayout(child, path, bootScreen);
    }

    private sealed partial class LayoutMeasure(string path, bool hasTextBox, string? projectDirectory = null)
    {
        internal Widget Measure(VisualDesignNode root) => Measure(root, ScreenWidth, inheritedColor: TextColor, inheritedFont: null);

        internal DesktopScene MeasureDesktop(VisualDesignNode root, IReadOnlyList<ApplicationScreen> applications, string? terminalRoute)
        {
            VisualDesignNode taskbar = RequiredRole(root, VisualWidgetRole.Taskbar);
            VisualDesignNode menu = RequiredRole(root, VisualWidgetRole.StartMenu);
            _ = RequiredRole(taskbar, VisualWidgetRole.Start);
            if (terminalRoute is null)
                _ = RequiredRole(menu, VisualWidgetRole.Settings);

            int foreground = ParseColor(root.Foreground) ?? TextColor;
            int background = ParseColor(root.Background) ?? DesktopColor;
            Widget wallpaper = Measure(root with
            {
                Children = root.Children.Where(child => child.Role == VisualWidgetRole.None).ToArray(),
                Width = ScreenWidth,
                Height = null,
            }, ScreenWidth, foreground, inheritedFont: null) with { Background = null };
            Widget dock = MeasureTaskbar(taskbar, foreground, root.FontSize, root.LetterSpacing);
            Widget startMenu = Measure(menu with { Width = menu.Width ?? 288 }, ScreenWidth - 2 * DesktopMargin,
                foreground, root.FontSize, root.LetterSpacing);
            int workspaceHeight = ScreenHeight - dock.Height;
            if (wallpaper.Height > workspaceHeight || startMenu.Height + DesktopMargin > workspaceHeight)
                throw Error("The desktop and its Start menu must fit above the taskbar.");
            if (dock.Children.Any(child => child.Calendar is { } calendar && calendar.Height + 2 * DesktopMargin > workspaceHeight))
                throw Error("The Calendar must fit above the taskbar.");
            DesktopWallpaper? image = LoadDesktopWallpaper(path, root, background);
            return new DesktopScene(background, wallpaper, dock, startMenu, applications, root.ContextMenu, image,
                terminalRoute, root.ShowShortcuts, LoadDesktopWallpaperAnimation(path, root));
        }

        private VisualDesignNode RequiredRole(VisualDesignNode parent, VisualWidgetRole role)
        {
            VisualDesignNode[] matches = parent.Children.Where(child => child.Role == role).ToArray();
            return matches.Length == 1
                ? matches[0]
                : throw Error($"The desktop requires exactly one {role} in {parent.Role}.");
        }

        private Widget MeasureTaskbar(VisualDesignNode node, int inheritedColor, int? inheritedFont, int? inheritedSpacing)
        {
            const int minimumVerticalMargin = 2;
            const int defaultVerticalMargin = 8;
            int width = ScreenWidth;
            int innerWidth = width - 2 * DesktopMargin - DesktopCloseWidth - WidgetGap;
            if (innerWidth <= 0)
                throw Error("The taskbar is too narrow for its controls.");
            int foreground = ParseColor(node.Foreground) ?? inheritedColor;
            int? preferredFont = node.FontSize ?? inheritedFont;
            var children = new List<Widget>(node.Children.Count);
            foreach (VisualDesignNode child in node.Children)
            {
                Widget widget = Measure(child, innerWidth, foreground, preferredFont, node.LetterSpacing ?? inheritedSpacing);
                if (child.Kind == VisualWidgetKind.TextBlock && child.Width is null && widget.Caption is { } caption)
                    widget = widget with { Width = Math.Max(1, caption.MaximumWidth) };
                children.Add(widget);
            }
            if (children.Sum(child => child.Width) + Math.Max(0, children.Count - 1) * WidgetGap > innerWidth)
                throw Error("The taskbar does not have room for its controls.");
            int controlsHeight = Math.Max(DesktopCloseHeight, children.Max(child => child.Height));
            int minimumHeight = controlsHeight + 2 * minimumVerticalMargin;
            int height = FitHeight(node, minimumHeight, Math.Max(56, controlsHeight + 2 * defaultVerticalMargin));
            return new Widget(width, height, DesktopMargin, ParseColor(node.Background) ?? PanelColor, Caption: null,
                foreground, Scale: 1, Handler: null, children, Field: null, node.Role);
        }

        private Widget Measure(VisualDesignNode node, int availableWidth, int inheritedColor, int? inheritedFont, int? inheritedSpacing = null)
        {
            bool isForm = node.Kind == VisualWidgetKind.Form;
            bool isWindow = isForm || node.Kind == VisualWidgetKind.Window;
            int? preferredFont = node.FontSize ?? inheritedFont;
            int? preferredSpacing = node.LetterSpacing ?? inheritedSpacing;
            int scale = Math.Max(1, ((preferredFont ?? (isWindow ? 24 : 16)) + 4) / CellHeight);
            int spacing = preferredSpacing ?? DefaultLetterSpacing(scale);
            int foreground = ParseColor(node.Foreground) ?? (node.Kind == VisualWidgetKind.Button ? 0xFFFFFF : inheritedColor);
            int? background = ParseColor(node.Background);
            if (node.Kind == VisualWidgetKind.TextBox)
                return MeasureTextBox(node, availableWidth, scale, spacing, foreground, background ?? 0xFFFFFF);
            if (node.Kind == VisualWidgetKind.TabStrip)
                return MeasureTabStrip(node, availableWidth, scale, spacing, foreground, background ?? PanelColor);
            if (node.Kind == VisualWidgetKind.Clock)
                return MeasureClock(node, availableWidth, scale, spacing, preferredSpacing, foreground, background);
            if (node.Kind == VisualWidgetKind.PixelCanvas)
                return MeasurePixelCanvas(node, availableWidth);
            if (node.Kind == VisualWidgetKind.InstalledApps)
                return MeasureInstalledApps(node, availableWidth, foreground, background ?? 0x172C42) with { PreferredLetterSpacing = preferredSpacing };
            if (node.Kind == VisualWidgetKind.WifiNetworks)
                return MeasureWifiNetworks(node, availableWidth, foreground, background ?? 0x172C42);
            if (node.Kind == VisualWidgetKind.BrowserPage)
                return MeasureBrowserPage(node, availableWidth, foreground, background ?? 0xFFFFFF);
            if (node.Kind == VisualWidgetKind.FileExplorer)
                return MeasureFileExplorer(node, availableWidth, foreground, background ?? 0x172C42) with { PreferredLetterSpacing = preferredSpacing };

            bool taskbarPin = node.IsTaskbarLauncher;
            bool showLauncherCaption = node.ButtonImage is not null && node.ShowButtonImageCaption;
            Caption? caption = taskbarPin || node.Kind == VisualWidgetKind.StackPanel || (node.ButtonImage is not null && !showLauncherCaption) || node.Text.Length == 0
                ? null : MeasureText(node, scale, spacing);

            if (isWindow || node.Kind == VisualWidgetKind.StackPanel)
            {
                int padding = isWindow ? WindowPadding : PanelPadding;
                int defaultWidth = isWindow && !node.Workspace ? 520 : availableWidth;
                if (isForm && node.Terminal)
                    defaultWidth = 896;
                int width = Math.Min(availableWidth, node.Width ?? defaultWidth);
                int innerWidth = width - padding * 2;
                if (isForm && (width < MinimumFormWidth || node.Width > availableWidth))
                    throw Error($"A Form requires a width from {MinimumFormWidth} to {availableWidth} pixels.");
                if (innerWidth <= 0 || (!isForm && caption?.MaximumWidth > innerWidth))
                    throw Error($"The {node.Kind} is too narrow for its content.");

                bool horizontal = node.Orientation == VisualOrientation.Horizontal;
                bool bodyCaption = !isForm && caption is not null;
                int titleHeight = isForm ? FormHeaderHeight : bodyCaption ? CellHeight * scale : 0;
                Widget[] children = node.Children is [{ ConstraintLayout: not null } constrained]
                    ? [MeasureConstraintPanel(constrained, innerWidth,
                        node.Height is int authoredHeight
                            ? Math.Max(0, authoredHeight - 2 * padding - titleHeight - (bodyCaption ? WidgetGap : 0))
                            : null,
                        foreground, preferredFont, preferredSpacing)]
                    : horizontal
                        ? MeasureHorizontalChildren(node, innerWidth, foreground, preferredFont, preferredSpacing)
                        : node.Children.Select(child => Measure(child, innerWidth, foreground, preferredFont, preferredSpacing)).ToArray();
                int rows = (horizontal ? Math.Min(1, children.Length) : children.Length) + (bodyCaption ? 1 : 0);
                int childrenHeight = horizontal
                    ? children.Select(child => child.Height).DefaultIfEmpty().Max()
                    : children.Sum(child => child.Height);
                int naturalHeight = padding * 2 + childrenHeight + Math.Max(0, rows - 1) * WidgetGap +
                    titleHeight;
                int height = isForm && node.Terminal ? FitHeight(node, 196, 576) : FitHeight(node, naturalHeight);
                if (isForm && node.Terminal && width < 360)
                    throw Error("A Terminal Form requires at least 360 pixels of width.");
                return new Widget(width, height, padding, background ?? (isWindow ? WindowColor : PanelColor), caption, foreground,
                    scale, Handler: null, children, Field: null, node.Role, IsForm: isForm, Design: isWindow ? node : null,
                    Orientation: node.Orientation, CornerRadius: node.CornerRadius, LetterSpacing: spacing);
            }

            bool button = node.Kind == VisualWidgetKind.Button;
            int textInset = button ? 12 : 0;
            const int launcherIconColumn = 20;
            int minimumWidth = (caption?.MaximumWidth ?? 0) + textInset * 2 + (showLauncherCaption ? launcherIconColumn : 0);
            int defaultControlWidth = taskbarPin ? TaskbarPinDefaultWidth : button ? Math.Max(104, minimumWidth) : availableWidth;
            int widgetWidth = Math.Min(availableWidth, node.Width ?? defaultControlWidth);
            if (widgetWidth < minimumWidth)
                throw Error($"The {node.Kind} is too narrow for its text.");
            if (taskbarPin && widgetWidth < 28)
                throw Error("A pinned taskbar button requires at least 28 pixels of width.");

            int minimumHeight = taskbarPin ? 28 : CellHeight * scale + (button ? 12 : 0);
            int defaultHeight = taskbarPin ? TaskbarPinDefaultHeight : button ? Math.Max(minimumHeight, 44) : minimumHeight;
            int widgetHeight = FitHeight(node, minimumHeight, defaultHeight);
            WidgetImage? image = MeasureButtonImage(node, showLauncherCaption ? 22 : widgetWidth - 12, widgetHeight - 8);
            int taskbarSize = taskbarPin ? Math.Min(TaskbarIconSize, Math.Min(widgetWidth - 6, widgetHeight - 8)) : TaskbarIconSize;
            WidgetImage? taskbarImage = node.OpenLayout is not null || node.Role == VisualWidgetRole.Settings
                ? MeasureButtonImage(node, taskbarSize, taskbarSize) : null;
            int? defaultBackground = button && (node.Handler is not null || node.OpenLayout is not null || node.FileDialog != VisualFileDialog.None ||
                node.Role != VisualWidgetRole.None || node.EditorCommand != VisualEditorCommand.None) ? ButtonColor : button ? InactiveButtonColor : null;
            return new Widget(widgetWidth, widgetHeight, 0, background ?? defaultBackground,
                caption, foreground, scale, node.Handler, [], Field: null, node.Role,
                Design: button || node.EditorStatus ? node : null, OpenLayout: node.OpenLayout is { } route
                    ? ProjectRoute(projectDirectory!, Path.GetFullPath(route, Path.GetDirectoryName(path)!)) : null,
                ResultTargetInput: node.ResultTargetInput, CornerRadius: node.CornerRadius, Image: image, FileDialog: node.FileDialog,
                ShortcutImage: showLauncherCaption ? MeasureButtonImage(node, 32, 32) : null, LetterSpacing: spacing,
                PreferredLetterSpacing: preferredSpacing, TaskbarImage: taskbarImage);
        }

        private Widget[] MeasureHorizontalChildren(VisualDesignNode node, int innerWidth, int foreground, int? fontSize, int? spacing)
        {
            int gaps = Math.Max(0, node.Children.Count - 1) * WidgetGap;
            int available = innerWidth - gaps - node.Children.Sum(child => child.Width ?? 0);
            int flexible = node.Children.Count(child => child.Width is null);
            if (available < flexible)
                throw Error("The horizontal StackPanel does not have room for its controls.");

            int share = flexible == 0 ? 0 : available / flexible;
            return node.Children.Select(child => Measure(child, child.Width ?? share, foreground, fontSize, spacing)).ToArray();
        }

        private Widget MeasureTextBox(VisualDesignNode node, int availableWidth, int scale, int spacing, int foreground, int background)
        {
            string? label = node.ShowLabel ? ToDisplayText(node.Text) : null;
            int width = Math.Min(availableWidth, node.Width ?? availableWidth);
            int minimumHeight = CellHeight * scale * (node.Multiline ? 3 : 1) + FieldInset * 2;
            int fieldHeight = FitHeight(node, minimumHeight, Math.Max(node.Multiline ? 160 : 36, minimumHeight));
            int radius = Math.Min(node.CornerRadius ?? 0, Math.Min(width, fieldHeight) / 2);
            int inset = Math.Max(FieldInset, (radius + 2) / 3 + 2);
            int usableWidth = width - inset * 2;
            int columns = Math.Min(TextColumns(usableWidth, scale, spacing), usableWidth / TextAdvance(scale, spacing));
            if (columns <= 0 || (label is not null && TextWidth(label.Length, scale, spacing) > width))
                throw Error("The TextBox is too narrow for its label and input field.");
            string placeholder = ToDisplayText(node.Placeholder ?? string.Empty);
            var field = new TextField(fieldHeight, columns, background, VisualMarkup.ResolveInputForeground(node),
                label, placeholder[..Math.Min(placeholder.Length, columns)], node.Multiline, node.DocumentPath, radius, inset,
                LetterSpacing: spacing, Password: node.Password);
            int labelHeight = label is null ? 0 : CellHeight * scale + FieldLabelGap;
            return new Widget(width, fieldHeight + labelHeight, 0, Background: null, Caption: null, foreground,
                scale, Handler: null, [], field, LetterSpacing: spacing);
        }

        private Widget MeasureTabStrip(VisualDesignNode node, int availableWidth, int scale, int spacing, int foreground, int background)
        {
            string[] labels = node.TabLabels.Select(ToDisplayText).ToArray();
            int width = Math.Min(availableWidth, node.Width ?? availableWidth);
            bool managed = node.SaveDocument is not null;
            int buttonWidth = managed ? (width - 42) / labels.Length - 42 : width / labels.Length - 2;
            if (labels.Any(label => TextWidth(label.Length, scale, spacing) + 16 > buttonWidth))
                throw Error("The TabStrip is too narrow for its labels.");
            int height = FitHeight(node, CellHeight * scale + 12, Math.Max(42, CellHeight * scale + 12));
            return new Widget(width, height, Padding: 0, background, Caption: null, foreground, scale,
                Handler: null, [], Field: null, TabLabels: labels, SaveDocument: node.SaveDocument, CornerRadius: node.CornerRadius,
                LetterSpacing: spacing);
        }

        private int FitHeight(VisualDesignNode node, int minimum, int? preferred = null)
        {
            int height = node.Height ?? preferred ?? minimum;
            if (height < minimum || height > ScreenHeight)
                throw Error($"The {node.Kind} must fit the {ScreenWidth}x{ScreenHeight} framebuffer and have room for its content.");
            return height;
        }

        private Caption MeasureText(VisualDesignNode node, int scale, int spacing)
        {
            string text = ToDisplayText(node.Text);
            if (node.Kind != VisualWidgetKind.TextBlock)
                return new Caption(text, string.Empty, TextWidth(text.Length, scale, spacing), Binding: null);

            bool zoom = text.Contains(VisualMarkup.ZoomToken, StringComparison.Ordinal);
            if (zoom && (text.Contains(VisualMarkup.CounterToken, StringComparison.Ordinal) ||
                         text.Contains(VisualMarkup.ResultToken, StringComparison.Ordinal)))
                throw Error("A TextBlock using {zoom} cannot display another runtime binding.");
            if (text.Contains(VisualMarkup.CounterToken, StringComparison.Ordinal) && hasTextBox)
                throw Error("Use {result} to display a button's text result when the Window contains a TextBox.");
            if (text.Contains(VisualMarkup.ResultToken, StringComparison.Ordinal) && !hasTextBox)
                throw Error("A TextBlock using {result} requires a TextBox in the Window.");

            string marker = zoom ? VisualMarkup.ZoomToken : hasTextBox ? VisualMarkup.ResultToken : VisualMarkup.CounterToken;
            int token = text.IndexOf(marker, StringComparison.Ordinal);
            if (token < 0)
                return new Caption(text, string.Empty, TextWidth(text.Length, scale, spacing), Binding: null);

            string before = text[..token];
            string after = text[(token + marker.Length)..];
            if (after.Contains(marker, StringComparison.Ordinal))
                throw Error($"A TextBlock can display one {marker} token.");
            int requiredColumns = zoom ? 3 : hasTextBox ? 1 : MaximumCounterDigits;
            return new Caption(before, after, TextWidth(before.Length + requiredColumns + after.Length, scale, spacing),
                zoom ? CaptionBinding.Zoom : hasTextBox ? CaptionBinding.Result : CaptionBinding.Counter);
        }

        private NativeCompilationException Error(string reason) => new($"{path}: {reason}");

        private static int? ParseColor(string? color) => color is null ? null :
            int.Parse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        internal static string ToDisplayText(string content)
        {
            var display = new StringBuilder(content.Length);
            foreach (Rune character in content.Normalize(NormalizationForm.FormC).EnumerateRunes())
            {
                if (character.Value is >= ' ' and <= '~' or 'Č' or 'č' or 'Š' or 'š' or 'Ž' or 'ž')
                {
                    display.Append((char)character.Value);
                }
                else
                {
                    foreach (Rune component in character.ToString().Normalize(NormalizationForm.FormD).EnumerateRunes())
                    {
                        if (Rune.GetUnicodeCategory(component) != UnicodeCategory.NonSpacingMark)
                            display.Append(component.Value is >= ' ' and <= '~' ? (char)component.Value :
                                Rune.IsWhiteSpace(component) ? ' ' : '?');
                    }
                }
            }
            return display.ToString();
        }
    }

    private sealed partial class AssemblyOutput(Func<string, bool, (string Label, int Arity)> handlerLabel,
        Func<string, string> actionLabel, bool hasTextBox,
        string textLabelPrefix = "boot_view_text_", bool hasTerminal = false)
    {
        private readonly StringBuilder output = new();
        private readonly List<ButtonTarget> buttons = [];
        private readonly List<DesktopButtonTarget> desktopButtons = [];
        private readonly List<Bounds> boundCaptions = [];
        private readonly Dictionary<string, string> textLabels = new(StringComparer.Ordinal);
        private readonly string invalidResultMessage = hasTextBox ? "GUI handler must return text\n" : "GUI handler must return an integer\n";
        private int updateBufferBytes;
        private bool hasCounterCaption;
        private FieldPlacement? inputField;
        private ClockPlacement? desktopClock;
        private ShellControls? shell;
        private Bounds? startButton;
        private Bounds? settingsButton;
        private Bounds? formTaskbarEntry;
        private Bounds? processTaskbarBounds;
        private DesktopLayer? drawingDesktopLayer;
        private string? startAction;
        private string? settingsAction;
        private int nextUiAction;

        internal string Emit(Widget window, DesktopScene? desktop)
        {
            Line(".section .text");
            Line(".code32");
            Line(".p2align 2");
            Line("boot_view_paint_scene:");
            Line("    pushl %ebx");
            Line("    pushl %edi");
            if (desktop is null)
            {
                if (hasTerminal && window.IsForm)
                    DrawStandaloneTerminalForm(window);
                else if (hasTerminal)
                    DrawTerminal(taskbarHeight: 0);
                else if (window.IsForm)
                    DrawStandaloneForm(window);
                else
                {
                    DrawScreenBackground(DesktopColor);
                    SetOrigin("boot_gui_center_x", "boot_gui_center_y");
                    DrawWidget(window, (ScreenWidth - window.Width) / 2, (ScreenHeight - window.Height) / 2);
                }
            }
            else
                DrawDesktop(desktop, window);
            SetOrigin(null, null);
            Line("    popl %edi");
            Line("    popl %ebx");
            Line("    ret");

            Line("boot_view_draw_cursor:");
            Line("    pushl %ebx");
            Line("    pushl %edi");
            Line(".ifdef ARCTICC_BOOT_ZOOM");
            Line("    call boot_gui_zoom_draw_cursor");
            Line("    testl %eax, %eax");
            Line("    jnz .Lboot_view_cursor_drawn");
            Line(".endif");
            Line("    call boot_gui_cursor_save");
            DrawCursor();
            Line(".Lboot_view_cursor_drawn:");
            Line("    popl %edi");
            Line("    popl %ebx");
            Line("    ret");

            Line("boot_view_move_cursor:");
            Line("    call boot_gui_cursor_moved");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_cursor_still");
            Line("    call boot_gui_cursor_restore");
            Line("    jmp boot_view_draw_cursor");
            Line("boot_view_cursor_still:");
            Line("    ret");

            if (inputField is { } field)
                EmitFieldPainter(field, "boot_view_draw_field");
            if (buttons.Count != 0)
                EmitResultPainter();
            if (desktopClock is { } clock)
            {
                EmitDesktopClock(clock);
                EmitCalendar(clock.Calendar);
            }

            if (desktop?.WallpaperAnimation is { } wallpaperAnimation)
                EmitWallpaperAnimation(wallpaperAnimation);
            EmitRun(hasWallpaperAnimation: desktop?.WallpaperAnimation is not null);
            if (HasWindowManager)
            {
                EmitWindowManager();
                EmitWindowFocusActions();
                EmitWindowFullModeActions();
                EmitApplicationViewports();
            }
            EmitConstraintData();
            EmitRuntimeActionIcons();
            EmitIconHintRoutines();
            EmitDesktopShortcutActions();
            EmitDesktopShortcutStorage();
            EmitDesktopShortcutInputData();
            EmitDesktopClickHandling();
            Format($".set boot_view_update_bytes, {updateBufferBytes}");
            if (hasTerminal)
            {
                Line(".if GUI_MAX_WIDTH * TERM_LINE_HEIGHT * 4 > boot_view_update_bytes");
                Line(".set boot_view_update_bytes, GUI_MAX_WIDTH * TERM_LINE_HEIGHT * 4");
                Line(".endif");
                Line(".ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW");
                Line(".if PROC_VIEW_DAMAGE_BYTES > boot_view_update_bytes");
                Line(".set boot_view_update_bytes, PROC_VIEW_DAMAGE_BYTES");
                Line(".endif");
                Line(".endif");
            }
            if (hasCounterCaption)
                EmitCounterDigits();

            if (!hasTextBox)
            {
                Line(".balign 4");
                Line("boot_view_counter:");
                Line("    .long 0");
            }
            if (desktopClock is { } placedClock)
            {
                EmitClockState(placedClock);
                EmitCalendarState();
            }
            if (shell is not null)
            {
                Line(".balign 4");
                Line("boot_shell_menu_open:");
                Line("    .long 0");
                EmitText("boot_shell_start_message", StartMenuMessage);
                EmitText("boot_shell_open_message", SettingsOpenedMessage);
                EmitText("boot_shell_close_message", SettingsClosedMessage);
            }
            if (applicationViews.Count != 0)
                EmitApplicationData();
            else if (HasWindowManager)
                Line("boot_application_active: .long 0");
            if (hasTerminal)
                EmitOpenDocumentTable();
            EmitDesktopContextData();
            EmitExplorerPopupData();
            EmitDesktopFilesData();
            EmitDesktopFileActionData();
            EmitTaskbarApplicationData();
            if (shell is not null || form is not null || terminalForm is not null)
            {
                Line(".balign 4");
                Line("boot_shell_settings_open:");
                Format($"    .long {(shell is null ? 1 : 0)}");
            }
            if (form is not null)
            {
                Line("boot_form_maximized:");
                Line("    .long 0");
                Line("boot_form_minimized:");
                Line("    .long 0");
                EmitText("boot_form_minimized_message", FormMinimizedMessage);
                EmitText("boot_form_maximized_message", FormMaximizedMessage);
                EmitText("boot_form_restored_message", FormRestoredMessage);
                EmitText("boot_form_closed_message", FormClosedMessage);
            }
            EmitTerminalFormData();
            EmitText("boot_view_display_prefix", "GUI display: ");
            EmitText("boot_view_ready", ReadyMessage);
            EmitText("boot_view_package_install_ready", PackageInstallReadyMessage);
            EmitText("boot_view_result_prefix", hasTextBox ? TextResultMessage : CounterMessage);
            EmitText("boot_view_unavailable", UnavailableMessage);
            EmitText("boot_view_invalid_result_text", invalidResultMessage);
            foreach ((string text, string label) in textLabels)
                EmitText(label, text);
            EmitDesktopWallpaperData(desktop?.BackgroundImage);
            return output.ToString();
        }

        private void EmitOpenDocumentTable()
        {
            Line(".balign 4");
            Line("boot_guest_open_documents:");
            foreach (ApplicationView view in applicationViews.Where(view => view.HasManagedTabs && view.HasFileDialogs))
            {
                for (int index = 0; index < view.Tabs.Count; index++)
                    Format($"    .long {Address(view.ManagedOpenLabel)}, {1u << index}, {Address(view.TabStateLabel(index + 1, path: true))}");
            }
            Line("    .long 0, 0, 0");
        }

        private void DrawDesktop(DesktopScene desktop, Widget window)
        {
            Widget dock = desktop.Taskbar;
            Widget menu = desktop.StartMenu;
            int dockY = ScreenHeight - dock.Height;
            int menuY = dockY - DesktopMargin - menu.Height;
            Bounds settingsWindow = WindowBounds(window, dockY);
            terminalLaunchRoute = desktop.TerminalRoute;
            PrepareApplicationViews(desktop.Applications, settingsWindow, dockY);
            managedTerminalBounds = hasTerminal && window.IsForm ? settingsWindow : null;
            applicationTaskbarHeight = dock.Height;

            if (hasTerminal && !window.IsForm)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne boot_shell_draw_terminal");
            }
            else if (!hasTerminal && window.IsForm)
                JumpToMaximizedForm("boot_shell_draw_form");
            DrawDesktopContextBackground(desktop);
            SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            DrawDesktopWidget(desktop.Wallpaper, (ScreenWidth - desktop.Wallpaper.Width) / 2,
                (dockY - desktop.Wallpaper.Height) / 2, DesktopLayer.Wallpaper);
            if (desktop.ContextMenu)
            {
                PrepareDesktopShortcuts(desktop);
                DrawDesktopFiles(desktop);
                DrawDesktopShortcuts();
                SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            }

            if (hasTerminal)
            {
                Line(".ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW");
                SetOrigin(null, null);
                Format($"    movl ${dock.Height}, %eax");
                Line(HasManagedTerminal ? "    call boot_process_window_view_set_dock_height" : "    call boot_process_window_view_draw");
                SetOrigin("boot_gui_center_x", "boot_gui_center_y");
                Line(".endif");
            }
            if (HasManagedTerminal)
                EmitManagedTerminalPainter(window, dock.Height);
            if (applicationViews.Count != 0 || HasManagedTerminal)
                DrawApplicationWindows();
            if (hasTerminal)
            {
                Line("    jmp boot_shell_draw_taskbar");
                if (!HasManagedTerminal)
                {
                    Line("boot_shell_draw_terminal:");
                    DrawTerminal(dock.Height);
                }
            }
            else
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_shell_draw_taskbar");
                if (window.IsForm)
                {
                    Line("boot_shell_draw_form:");
                    DrawForm(window, settingsWindow);
                }
                else
                    DrawWidget(window, settingsWindow.X, settingsWindow.Y);
            }

            Line("boot_shell_draw_taskbar:");
            SetOrigin(null, "boot_gui_extra_y");
            DrawScreenStrip(dockY, dock.Height, dock.Background ?? PanelColor);
            int dockX = DesktopMargin;
            foreach (Widget child in dock.Children)
            {
                if (child.ClockFormat is { } clockFormat && child.Calendar is { } calendar)
                {
                    int clockX = ScreenWidth - DesktopMargin - child.Width;
                    int clockY = dockY + (dock.Height - child.Height) / 2;
                    var calendarBounds = new Bounds(ScreenWidth - DesktopMargin - calendar.Width,
                        dockY - DesktopMargin - calendar.Height, calendar.Width, calendar.Height);
                    desktopClock = new ClockPlacement(new Bounds(clockX, clockY, child.Width, child.Height),
                        child.Background ?? dock.Background ?? PanelColor, child.Foreground, child.Scale, clockFormat,
                        child.ClockDateFormat, new CalendarPlacement(calendarBounds, calendar), child.LetterSpacing);
                    continue;
                }
                if (child.Design?.TaskbarAlignRight == true)
                    continue;
                int childY = dockY + (dock.Height - child.Height) / 2;
                if (child.Design?.IsTaskbarLauncher == true)
                    DrawTaskbarPinned(child, new Bounds(dockX, childY, child.Width, child.Height));
                else
                    DrawDesktopWidget(child, dockX, childY, DesktopLayer.Taskbar);
                dockX += child.Width + WidgetGap;
            }

            Bounds close = TaskbarEntryBounds(dockY, dock.Height);
            int dockRight = ScreenWidth - DesktopMargin;
            SetOrigin("boot_gui_extra_x", "boot_gui_extra_y");
            if (desktopClock is { } clock)
            {
                Line("    call boot_clock_draw");
                dockRight = clock.Bounds.X - WidgetGap;
            }
            foreach (Widget child in dock.Children.Reverse().Where(child => child.Design?.TaskbarAlignRight == true))
            {
                int childY = dockY + (dock.Height - child.Height) / 2;
                DrawTaskbarPinned(child, new Bounds(dockRight - child.Width, childY, child.Width, child.Height),
                    ScreenAnchor.BottomRight);
                dockRight -= child.Width + WidgetGap;
            }
            close = close with { X = dockRight - close.Width };
            int applicationRight = close.X - WidgetGap;
            int hintRight = close.X;
            const int processButtonsWidth = 72;
            if (hasTerminal)
            {
                bool freeCloseLane = terminalForm is not null && applicationViews.All(view => view.IsForm);
                int processLeft = freeCloseLane ? close.X : close.X - WidgetGap - processButtonsWidth;
                if (processLeft >= dockX)
                {
                    processTaskbarBounds = new Bounds(processLeft, dockY + (dock.Height - 30) / 2, processButtonsWidth, 30);
                    if (!freeCloseLane)
                    {
                        applicationRight = processLeft - WidgetGap;
                        hintRight = processLeft;
                    }
                }
            }
            if (applicationRight - dockX >= 320)
                applicationRight -= 174;
            DrawTaskbarRunning(desktop, dockX, applicationRight, dockY, dock.Height);
            if (TaskbarApplicationBounds is { } entries)
                dockX = entries.X + entries.Width + WidgetGap;
            if (hintRight - dockX >= 150)
            {
                iconHintBounds = new Bounds(dockX, dockY, hintRight - dockX - WidgetGap, dock.Height);
                iconHintBackground = dock.Background ?? PanelColor;
            }
            if (processTaskbarBounds is { } processStrip)
            {
                Line(".ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW");
                SetOrigin(null, null);
                Format($"    movl {Address("boot_gui_extra_x")}, %eax");
                Format($"    addl ${processStrip.X}, %eax");
                Format($"    movl {Address("boot_gui_extra_y")}, %edx");
                Format($"    addl ${processStrip.Y}, %edx");
                Line("    movl $2, %ecx");
                Line("    call boot_process_window_view_taskbar_draw");
                Line(".endif");
            }
            SetOrigin("boot_gui_extra_x", "boot_gui_extra_y");
            if (window.IsForm && !hasTerminal)
            {
                formTaskbarEntry = close;
                DrawFormTaskbarEntry(close, showWhenClosed: false);
            }
            else
            {
                if (terminalForm is null)
                {
                    Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                    Line(applicationViews.Count != 0 ? "    je boot_shell_draw_application_close" : "    je boot_shell_draw_menu");
                    DrawRectangle(close.X, close.Y, close.Width, close.Height, ButtonColor);
                    DrawSystemIcon(close, "action-cancel");
                    iconHints.Add(new IconHint(close, "Zapri okno", ScreenAnchor.BottomRight, HintScope.Close));
                }
            }

            if (applicationViews.Count != 0)
            {
                Line("boot_shell_draw_application_close:");
                DrawApplicationClose(close);
            }

            Line("boot_shell_draw_menu:");
            if (iconHintBounds is not null)
                Line("    call boot_icon_hint_draw");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    je boot_shell_draw_complete");
            SetOrigin(null, "boot_gui_extra_y");
            DrawDesktopWidget(menu, DesktopMargin, menuY, DesktopLayer.Menu);
            Line("boot_shell_draw_complete:");
            if (desktopClock is not null)
                Line("    call boot_calendar_draw_if_open");
            DrawDesktopContextOverlay();
            DrawDesktopFolderBrowser();
            DrawExplorerPopup();

            shell = new ShellControls(
                startButton ?? throw new NativeCompilationException("The desktop requires a Start button."),
                settingsButton,
                new Bounds(DesktopMargin, menuY, menu.Width, menu.Height), settingsWindow, close);
        }

        private void DrawTerminal(int taskbarHeight)
        {
            SetOrigin(null, null);
            Format($"    movl {Address("boot_gui_height")}, %eax");
            Line("    xorl %edx, %edx");
            Format($"    subl ${taskbarHeight}, %eax");
            Line("    cmovs %edx, %eax");
            Format($"    movl %eax, {Address("boot_terminal_view_height")}");
            Line("    call boot_terminal_draw");
        }

        private void DrawDesktopWidget(Widget widget, int x, int y, DesktopLayer layer)
        {
            drawingDesktopLayer = layer;
            DrawWidget(widget, x, y);
            drawingDesktopLayer = null;
        }

        private void DrawStandaloneForm(Widget window)
        {
            int dockY = ScreenHeight - FormTaskbarHeight;
            JumpToMaximizedForm("boot_form_draw_visible");
            DrawScreenBackground(DesktopColor);
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    je boot_form_draw_taskbar");
            Line("boot_form_draw_visible:");
            DrawForm(window, WindowBounds(window, dockY));
            Line("boot_form_draw_taskbar:");
            SetOrigin(null, "boot_gui_extra_y");
            DrawScreenStrip(dockY, FormTaskbarHeight, PanelColor);
            SetOrigin("boot_gui_extra_x", "boot_gui_extra_y");
            formTaskbarEntry = TaskbarEntryBounds(dockY, FormTaskbarHeight);
            DrawFormTaskbarEntry(formTaskbarEntry, showWhenClosed: true);
        }

        private void JumpToMaximizedForm(string target)
        {
            // A visible maximized form supplies its own opaque background.
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    je boot_form_draw_backdrop");
            Format($"    cmpl $0, {Address("boot_form_maximized")}");
            Format($"    jne {target}");
            Line("boot_form_draw_backdrop:");
        }

        private static Bounds WindowBounds(Widget window, int dockY)
        {
            int top = Math.Min((ScreenHeight - window.Height) / 2, dockY - DesktopMargin - window.Height);
            if (top < 0)
                throw new NativeCompilationException("The window must fit above the desktop taskbar.");
            return new Bounds((ScreenWidth - window.Width) / 2, top, window.Width, window.Height);
        }

        private static Bounds TaskbarEntryBounds(int dockY, int dockHeight) =>
            new(ScreenWidth - DesktopMargin - DesktopCloseWidth,
                dockY + (dockHeight - DesktopCloseHeight) / 2, DesktopCloseWidth, DesktopCloseHeight);

        private void EmitRegionUpdate(Bounds bounds, string painter = "boot_view_paint_scene",
            ScreenAnchor anchor = ScreenAnchor.Center)
        {
            // Each painter composes from its opaque background. Only these pixels reach the display.
            updateBufferBytes = Math.Max(updateBufferBytes, bounds.Width * bounds.Height * sizeof(int));
            (string? x, string? y) = AnchorOrigin(anchor);
            Push(bounds.Height, bounds.Width);
            PushPosition(bounds.Y, y);
            PushPosition(bounds.X, x);
            if (anchor == ScreenAnchor.ApplicationContent)
            {
                EmitViewportUpdate("boot_view_paint_scene");
                return;
            }
            Line("    call boot_gui_update_begin");
            Line("    addl $16, %esp");
            Format($"    call {painter}");
            Line("    call boot_gui_update_end");
        }

        private static (string? X, string? Y) AnchorOrigin(ScreenAnchor anchor) => anchor switch
        {
            ScreenAnchor.TopLeft => (null, null),
            ScreenAnchor.BottomLeft => (null, "boot_gui_extra_y"),
            ScreenAnchor.BottomRight => ("boot_gui_extra_x", "boot_gui_extra_y"),
            ScreenAnchor.TopRight => ("boot_gui_extra_x", null),
            ScreenAnchor.TopCenter => ("boot_gui_center_x", null),
            ScreenAnchor.Application => ("boot_app_window_offset_x", "boot_app_window_offset_y"),
            ScreenAnchor.ApplicationRight => ("boot_app_window_right_x", "boot_app_window_offset_y"),
            ScreenAnchor.ApplicationContent => (ContentOriginX, ContentOriginY),
            _ => ("boot_gui_center_x", "boot_gui_center_y"),
        };

        private void SetOrigin(string? x, string? y)
        {
            SetAxis("boot_gui_origin_x", x);
            SetAxis("boot_gui_origin_y", y);

            void SetAxis(string destination, string? source)
            {
                if (source is null)
                    Format($"    movl $0, {Address(destination)}");
                else
                {
                    Format($"    movl {Address(source)}, %eax");
                    Format($"    movl %eax, {Address(destination)}");
                }
            }
        }

        private void PushPosition(int position, string? offset)
        {
            if (offset is null)
                Push(position);
            else
            {
                Format($"    movl {Address(offset)}, %eax");
                Format($"    addl ${position}, %eax");
                Line("    pushl %eax");
            }
        }

        private void DrawScreenBackground(int color)
        {
            SetOrigin(null, null);
            Push(color);
            Format($"    pushl {Address("boot_gui_height")}");
            DrawScreenWidth(y: 0);
        }

        private void DrawScreenStrip(int y, int height, int color)
        {
            Push(color, height);
            DrawScreenWidth(y);
        }

        private void DrawScreenWidth(int y)
        {
            Format($"    pushl {Address("boot_gui_width")}");
            Push(y, 0);
            Line("    call boot_gui_fill");
            Line("    addl $20, %esp");
        }

        internal string EmitSplash(Widget splash)
        {
            const int indicatorGap = 18;
            const int indicatorSize = 8;
            const int indicatorHeight = indicatorGap + indicatorSize;
            bool showIndicator = splash.Height <= ScreenHeight - indicatorHeight;
            int y = (ScreenHeight - splash.Height - (showIndicator ? indicatorHeight : 0)) / 2;
            int background = splash.Background ?? DesktopColor;

            Line(".section .text");
            Line(".code32");
            Line(".p2align 2");
            Line("boot_gui_show_boot_screen:");
            Line("    pushl %esi");
            Line("    call boot_gui_init");
            Line("    testl %eax, %eax");
            Line("    jz boot_splash_show_done");
            Line("    call boot_splash_paint");
            Line("    call boot_get_ticks");
            Format($"    movl %eax, {Address("boot_splash_started")}");
            Serial("boot_splash_shown_text", BootScreenMessage);
            Line("boot_splash_show_done:");
            Line("    popl %esi");
            Line("    ret");

            Line("boot_splash_paint:");
            DrawScreenBackground(background);
            SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            DrawWidget(splash, (ScreenWidth - splash.Width) / 2, y);
            if (showIndicator)
            {
                Line("    xorl %eax, %eax");
                Line("    call boot_splash_draw_indicator");
            }
            Format($"    movl $0, {Address("boot_gui_display_repaint")}");
            Line("    ret");

            Line("boot_gui_finish_boot_screen:");
            Format($"    cmpl $0, {Address("boot_gui_framebuffer")}");
            Line("    je boot_splash_finish_done");
            Line("    pushl %ebx");
            EmitAction(splash.Design?.OnShown);
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    je boot_splash_wait_start");
            Line("    call boot_splash_paint");
            Line("boot_splash_wait_start:");
            Line("    xorl %ebx, %ebx");
            Line("boot_splash_wait:");
            Line("    call boot_get_ticks");
            Format($"    subl {Address("boot_splash_started")}, %eax");
            Line("    andl $0x7fffffff, %eax");
            Format($"    cmpl ${BootScreenMinimumTicks}, %eax");
            Line("    jae boot_splash_wait_done");
            if (showIndicator)
            {
                // Bounce the active dot without implying an estimated percent.
                Line("    shrl $4, %eax");
                Line("    andl $3, %eax");
                Line("    cmpl $3, %eax");
                Line("    jne boot_splash_indicator_phase");
                Line("    movl $1, %eax");
                Line("boot_splash_indicator_phase:");
                Line("    cmpl %ebx, %eax");
                Line("    je boot_splash_wait_tick");
                Line("    movl %eax, %ebx");
                Line("    call boot_splash_draw_indicator");
                Line("boot_splash_wait_tick:");
            }
            Line("    hlt");
            Line("    jmp boot_splash_wait");
            Line("boot_splash_wait_done:");
            EmitAction(splash.Design?.OnReady);
            Line("    popl %ebx");
            Line("boot_splash_finish_done:");
            Line("    ret");

            if (showIndicator)
                EmitSplashIndicator(y + splash.Height + indicatorGap, indicatorSize,
                    ReadUiColor(splash.Design?.Accent) ?? splash.Foreground, background);

            Line(".balign 4");
            Line("boot_splash_started:");
            Line("    .long 0");
            EmitText("boot_splash_shown_text", BootScreenMessage);
            foreach ((string text, string label) in textLabels)
                EmitText(label, text);
            return output.ToString();
        }

        private void EmitSplashIndicator(int y, int size, int foreground, int background)
        {
            const int dotStride = 16;
            const int midpointMask = 0xFEFEFE;
            int idle = ((foreground & midpointMask) >> 1) + ((background & midpointMask) >> 1);
            int x = (ScreenWidth - size) / 2 - dotStride;
            Line("boot_splash_draw_indicator:");
            for (int dot = 0; dot < 3; dot++)
            {
                Format($"    movl ${idle}, %edx");
                Format($"    movl ${foreground}, %ecx");
                Format($"    cmpl ${dot}, %eax");
                Line("    cmove %ecx, %edx");
                Line("    pushl %eax");
                Line("    pushl %edx");
                Push(size, size, y, x + dot * dotStride);
                Line("    call boot_gui_fill");
                Line("    addl $20, %esp");
                Line("    popl %eax");
            }
            Line("    ret");
        }

        private void EmitRun(bool hasWallpaperAnimation)
        {
            Line(".p2align 2");
            Line("boot_gui_run:");
            Line("    pushl %esi");
            Line(".ifdef ARCTICC_BOOT_SPLASH");
            Format($"    cmpl $0, {Address("boot_gui_framebuffer")}");
            Line("    jne boot_view_draw_ready");
            Line(".endif");
            Line("    call boot_gui_init");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_failed");
            Line(".ifdef ARCTICC_BOOT_SPLASH");
            Line("boot_view_draw_ready:");
            Line(".endif");
            Line("    pushl $boot_view_update_bytes");
            Line("    call boot_gui_update_init");
            Line("    addl $4, %esp");
            if (hasTerminal)
            {
                Line("    call boot_terminal_init");
                Line(".ifdef ARCTICC_BOOT_HARDWARE_PREVIEW");
                Format($"    pushl ${Address("boot_gui_wifi_service")}");
                Line("    call boot_wifi_set_wait_service");
                Line("    addl $4, %esp");
                Line(".endif");
                Line("    call boot_wifi_initialize");
            }
            Line(".ifdef ARCTICC_BOOT_PACKAGE_INSTALL");
            Line("    call boot_package_install_init");
            Line("    testl %eax, %eax");
            Line("    je boot_view_package_install_unavailable");
            Serial("boot_view_package_install_ready", PackageInstallReadyMessage);
            Line("boot_view_package_install_unavailable:");
            Line(".endif");
            if (HasApplicationTextInput && hasTextBox)
                EmitEditContext(MainEditStateLabel);
            if (desktopClock is not null)
                Line("    call boot_clock_initialize");
            if (hasWallpaperAnimation)
                Line("    call boot_wallpaper_animation_initialize");
            if (desktopShortcutLayouts.Count != 0)
                Line("    call boot_desktop_shortcut_positions_load");
            EmitEditorSessionRestore();
            Line(".ifdef ARCTICC_BOOT_ZOOM");
            Line("    call boot_gui_zoom_load_preference");
            Line(".endif");
            Line("    call boot_view_paint_display");
            Serial("boot_view_ready", ReadyMessage);
            Line("boot_view_poll:");
            Line(".ifdef ARCTICC_BOOT_LIVE_DISPLAY");
            Line("    call boot_gui_poll_display_mode");
            Line("    testl %eax, %eax");
            Line("    jnz boot_view_display_changed");
            Line(".endif");
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    je boot_view_poll_input");
            Line("boot_view_display_changed:");
            Line("    call boot_view_paint_display");
            Line("boot_view_poll_input:");
            Line(".ifdef ARCTICC_BOOT_PACKAGE_INSTALL");
            Line("    call boot_package_install_poll");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_package_install_idle");
            EmitInstalledAppsUpdate();
            Line("boot_view_package_install_idle:");
            Line(".endif");
            if (desktopClock is not null)
                Line("    call boot_clock_poll");
            if (hasWallpaperAnimation)
                Line("    call boot_wallpaper_animation_poll");
            if (hasTerminal)
            {
                Line("    call boot_ar9565_tick");
                Line(".ifdef ARCTICC_BOOT_JOBS");
                if (!HasManagedTerminal)
                    EmitTerminalHiddenJump("boot_view_poll_events");
                Line("    call boot_terminal_jobs_poll");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_poll_events");
                if (HasManagedTerminal)
                    EmitTerminalHiddenJump("boot_view_poll_events");
                Line("    call boot_view_terminal_repaint");
                Line("boot_view_poll_events:");
                Line(".endif");
            }
            Line("    call boot_gui_poll");
            if (HasWindowManager || desktopShortcutLayouts.Count != 0 || HasEditorPointerSelection)
            {
                Format($"    testb $1, {Address("boot_gui_buttons_down")}");
                Line("    jnz .Lview_pointer_button_held");
                if (HasWindowManager)
                    Line("    call boot_app_window_release");
                if (desktopShortcutLayouts.Count != 0)
                    EmitViewShortcutReleaseDispatch();
                EmitEditorDocumentPointerRelease();
                Line(".Lview_pointer_button_held:");
            }
            EmitDesktopContextEventDispatch();
            Line("    cmpl $2, %eax");
            Line("    je boot_view_press");
            bool handlesKeys = hasTextBox || hasTerminal || shell is not null || HasExplorerContext;
            if (!handlesKeys)
                Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("    cmpl $3, %eax");
            Line("    je boot_view_key");
            if (!handlesKeys)
                Line(".endif");
            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("    cmpl $4, %eax");
            Line("    je boot_view_release");
            Line(".endif");
            Line("    cmpl $1, %eax");
            Line("    je boot_view_move");
            if (hasTerminal)
            {
                Line(".ifdef ARCTICC_BOOT_PROCESSES");
                Line("    call boot_terminal_poll_background_process");
                if (shell is not null)
                {
                    Line(".ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW");
                    Line("    pushl %eax");
                    if (HasManagedTerminal)
                        Line("    movl $1, %eax");
                    else
                    {
                        Line("    xorl %eax, %eax");
                        Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                        Line("    sete %al");
                    }
                    Line("    call boot_process_window_view_poll");
                    if (processTaskbarBounds is not null || iconHintBounds is not null)
                    {
                        Line("    testl %eax, %eax");
                        Line("    jz boot_view_process_hint_current");
                        if (processTaskbarBounds is { } processStrip)
                        {
                            EmitRegionUpdate(processStrip, anchor: ScreenAnchor.BottomRight);
                            Line("    call boot_view_move_cursor");
                        }
                        if (iconHintBounds is not null)
                            Line("    call boot_icon_hint_update");
                        Line("boot_view_process_hint_current:");
                    }
                    Line("    popl %eax");
                    Line(".endif");
                }
                Line("    testl %eax, %eax");
                Line("    jz boot_view_idle");
                EmitTerminalHiddenJump("boot_view_idle");
                Line("    call boot_view_terminal_repaint");
                Line("boot_view_idle:");
                Line(".endif");
            }
            Line("    pause");
            Line("    jmp boot_view_poll");

            Line("boot_view_press:");
            EmitPixelCanvasPointerPress();
            EmitDesktopPointerPress();
            EmitEditorDocumentPointerRelease();
            if (applicationViews.Any(view => view.FileExplorerBounds is not null))
                Format($"    incl {Address("boot_file_explorer_press_serial")}");
            Format($"    movl {Address("boot_gui_mouse_x")}, %eax");
            Format($"    movl {Address("boot_gui_mouse_y")}, %edx");
            EmitDesktopFolderBrowserHitTests();
            EmitExplorerPopupLeftClick();
            EmitDesktopContextLeftClick();
            EmitFileDialogHitTests();
            EmitManagedTabModalHitTests();
            EmitEditorOverlayHitTests();
            if (desktopClock is { } clock)
                EmitCalendarHitTests(clock);
            if (!HasManagedTerminal)
                EmitTerminalFormHitTests();
            if (shell is { } controls)
                EmitShellHitTests(controls);
            if (form is { } titlebar && formTaskbarEntry is { } taskbarEntry)
                EmitFormHitTests(titlebar, taskbarEntry);
            if (inputField is { } field)
                EmitEditFieldHitTest(field.Bounds, "boot_view_press_field", "boot_view_redraw_field");
            foreach ((ButtonTarget button, int index) in ButtonHitOrder(buttons).Select((button, index) => (button, index)))
            {
                string next = FormattableString.Invariant($"boot_view_next_{index}");
                EmitButtonHitTest(button, next, ScreenAnchor.Center);
                EmitSubmit(button);
                Format($"{next}:");
            }

            Line("boot_view_press_complete:");
            if (desktopShortcutLayouts.Count != 0)
                Line("    call boot_desktop_shortcut_clear_unless_current_press");
            if (iconHintBounds is not null)
                Line("    call boot_icon_hint_update");
            Line("    call boot_view_refresh_display");
            EmitViewPressAck();
            Line("    jmp boot_view_poll");

            Line("boot_view_move:");
            if (HasWindowManager)
            {
                Line("    call boot_app_window_drag_motion");
                Line("    testl %eax, %eax");
                Line("    jnz .Lview_pointer_move_complete");
            }
            EmitEditorDocumentPointerMotion();
            if (desktopShortcutLayouts.Count != 0)
            {
                Line("    call boot_desktop_shortcut_drag_motion");
                Line("    testl %eax, %eax");
                Line("    jnz .Lview_pointer_move_complete");
            }
            EmitPixelCanvasMotion();
            if (HasWindowManager || desktopShortcutLayouts.Count != 0 || HasEditorPointerSelection)
                Line(".Lview_pointer_move_complete:");
            if (iconHintBounds is not null)
                Line("    call boot_icon_hint_update");
            Line("    call boot_view_move_cursor");
            EmitInputAck('M');
            Line("    jmp boot_view_poll");

            if (!handlesKeys)
                Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("boot_view_key:");
            EmitDesktopFolderBrowserKeys();
            EmitDesktopContextKeys();
            EmitFileDialogKeys();
            EmitExplorerPopupKeys();
            EmitManagedTabModalKeys();
            EmitEditorOverlayKeys();
            if (desktopClock is not null)
                EmitCalendarKeyHandling();
            EmitExplorerSearchKeys();
            if (shell is not null)
            {
                Line("    cmpl $27, %edx");
                Line("    je boot_shell_escape");
                Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
                Line("    jne boot_view_key_complete");
                if (HasApplicationTextInput)
                    EmitApplicationKeys();
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_view_key_complete");
            }
            else if (form is not null && hasTextBox || terminalForm is not null)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_view_key_complete");
            }
            if (hasTerminal)
            {
                Line("    call boot_terminal_key");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_key_complete");
                Line("    cmpl $2, %eax");
                Line("    je boot_view_terminal_exit");
                Line("    call boot_view_terminal_repaint");
                Line("    jmp boot_view_key_complete");
                Line("boot_view_terminal_exit:");
                if (shell is not null || terminalForm is not null)
                {
                    Line(terminalForm is null ? "    call boot_shell_close_settings" : $"    call {TerminalFormClose}");
                    Line("    jmp boot_view_key_complete");
                }
                else
                {
                    EmitTerminalKeyAck();
                    Line("    popl %esi");
                    Line("    ret");
                }
            }
            else if (hasTextBox)
            {
                Line("    movl %edx, %eax");
                Line(inputField?.Field.Multiline == true ? "    call boot_gui_edit_key_multiline" : "    call boot_gui_edit_key");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_key_complete");
                Line("    call boot_view_redraw_field");
            }
            if (handlesKeys)
            {
                Line("boot_view_key_complete:");
                Line("    call boot_view_move_cursor");
            }
            if (hasTerminal)
                EmitTerminalKeyAck();
            else
                EmitInputAck('K');
            Line("    jmp boot_view_poll");
            if (!handlesKeys)
                Line(".endif");

            if (shell is { } shellControls)
            {
                EmitShellActions(shellControls);
                if (applicationViews.Count != 0)
                {
                    EmitApplicationActions(shellControls.Close);
                    EmitPixelCanvasActions();
                }
            }
            EmitDesktopContextActions();
            EmitExplorerPopupActions();
            EmitDesktopFileActions();
            EmitFileExplorerFileOpening();
            EmitTaskbarNavigationActions();
            EmitTerminalFormActions();
            if (form is { } formControls && formTaskbarEntry is { } restoreEntry)
                EmitFormActions(formControls, restoreEntry);

            if (inputField is { } fieldPainter)
                EmitRedrawField(fieldPainter, "boot_view_redraw_field", "boot_view_draw_field");

            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("boot_view_release:");
            Line("    testl %edx, %edx");
            Line("    jz boot_view_release_complete");
            Line("    call boot_view_move_cursor");
            Line("boot_view_release_complete:");
            EmitInputAck('R');
            Line("    jmp boot_view_poll");

            Line("boot_view_input_ack:");
            Line("    pushl %eax");
            Line("    movb $0x1e, %al");
            Line("    call boot_write_byte");
            Line("    popl %eax");
            Line("    jmp boot_write_byte");
            Line(".endif");

            Line("boot_view_invalid_result:");
            Serial("boot_view_invalid_result_text", invalidResultMessage);
            Line("    jmp boot_view_press_complete");
            Line("boot_view_failed:");
            Serial("boot_view_unavailable", UnavailableMessage);
            Line("    popl %esi");
            Line("    ret");

            Line("boot_view_refresh_display:");
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    je boot_view_move_cursor");
            Line("boot_view_paint_display:");
            Line("    call boot_view_redraw_scene");
            Format($"    movl $0, {Address("boot_gui_display_repaint")}");
            Serial("boot_view_display_prefix", "GUI display: ");
            Line(".ifdef ARCTICC_BOOT_ZOOM");
            Line("    call boot_display_width");
            Line(".else");
            Format($"    movl {Address("boot_gui_width")}, %eax");
            Line(".endif");
            Line("    call boot_write_int");
            Line("    movb $120, %al");
            Line("    call boot_write_byte");
            Line(".ifdef ARCTICC_BOOT_ZOOM");
            Line("    call boot_display_height");
            Line(".else");
            Format($"    movl {Address("boot_gui_height")}, %eax");
            Line(".endif");
            Line("    call boot_write_int");
            Line("    movb $10, %al");
            Line("    jmp boot_write_byte");
            Line("boot_view_redraw_scene:");
            Line("    call boot_view_paint_scene");
            Line(".ifdef ARCTICC_BOOT_ZOOM");
            Line("    call boot_gui_present");
            Line(".endif");
            Line("    jmp boot_view_draw_cursor");
            if (hasTerminal)
            {
                Line("boot_view_terminal_repaint:");
                SetOrigin(null, null);
                Line("    call boot_gui_cursor_restore");
                Line("    call boot_terminal_redraw");
                Line("    jmp boot_view_draw_cursor");
            }
        }

        private void EmitTerminalHiddenJump(string target)
        {
            if (shell is not null || terminalForm is not null)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Format($"    je {target}");
            }
            if (shell is not null)
            {
                Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
                Format($"    jne {target}");
            }
            if (desktopClock is not null)
            {
                Format($"    cmpl $0, {Address("boot_calendar_open")}");
                Format($"    jne {target}");
            }
        }

        private void EmitShellHitTests(ShellControls controls)
        {
            bool useTaskbarClose = form is null && terminalForm is null;
            EmitHitTest(controls.Start, useTaskbarClose ? "boot_shell_test_close" : "boot_shell_test_menu", ScreenAnchor.BottomLeft);
            Line("    jmp boot_shell_toggle_menu");
            if (useTaskbarClose)
            {
                Line("boot_shell_test_close:");
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_shell_test_menu");
                EmitHitTest(controls.Close, "boot_shell_test_menu", ScreenAnchor.BottomRight);
                Line("    call boot_shell_close_settings");
                Line("    jmp boot_view_press_complete");
            }

            Line("boot_shell_test_menu:");
            EmitDesktopHitTests(DesktopLayer.Taskbar);
            EmitTaskbarApplicationHitTests();
            if (HasManagedTerminal && processTaskbarBounds is not null)
            {
                Line("    call boot_process_window_view_taskbar_press");
                Line("    testl %eax, %eax");
                Line("    jnz boot_view_press_complete");
                EmitLoadWindowPointer();
            }
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    je boot_shell_test_settings");
            if (controls.Settings is { } settings)
            {
                EmitHitTest(settings, "boot_shell_test_menu_background", ScreenAnchor.BottomLeft);
                Line("    jmp boot_shell_open_settings");
                Line("boot_shell_test_menu_background:");
            }
            EmitDesktopHitTests(DesktopLayer.Menu);
            EmitHitTest(controls.Menu, "boot_shell_dismiss_menu", ScreenAnchor.BottomLeft);
            Line("    jmp boot_view_press_complete");
            Line("boot_shell_dismiss_menu:");
            Line("    call boot_shell_hide_menu");
            Line("    jmp boot_view_press_complete");
            Line("boot_shell_test_settings:");
            if (applicationViews.Count != 0 || HasManagedTerminal)
                EmitApplicationHitTests(controls.Close);
            if (hasTerminal && !HasManagedTerminal)
            {
                Line(".ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW");
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne boot_shell_test_desktop_files");
                if (processTaskbarBounds is not null)
                {
                    Line("    call boot_process_window_view_taskbar_press");
                    Line("    testl %eax, %eax");
                    Line("    jnz boot_view_press_complete");
                    Format($"    movl {Address("boot_gui_mouse_x")}, %eax");
                    Format($"    movl {Address("boot_gui_mouse_y")}, %edx");
                }
                Line("    call boot_process_window_view_press");
                Line("    testl %eax, %eax");
                Line("    jnz boot_view_press_complete");
                Format($"    movl {Address("boot_gui_mouse_x")}, %eax");
                Format($"    movl {Address("boot_gui_mouse_y")}, %edx");
                Line("boot_shell_test_desktop_files:");
                Line(".endif");
            }
            EmitDesktopShortcutHitTests();
            EmitDesktopFilesHitTests();
            if (desktopButtons.Any(button => button.Layer == DesktopLayer.Wallpaper))
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_shell_test_wallpaper");
                if (form is not null)
                {
                    Format($"    cmpl $0, {Address("boot_form_maximized")}");
                    Line("    jne boot_shell_settings_input");
                }
                if (!hasTerminal)
                    EmitHitTest(controls.SettingsWindow, "boot_shell_test_wallpaper");
                Line("    jmp boot_shell_settings_input");
                Line("boot_shell_test_wallpaper:");
                EmitDesktopHitTests(DesktopLayer.Wallpaper);
                Line("boot_shell_settings_input:");
            }
            if (form is null)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_view_press_complete");
            }
        }

        private void EmitDesktopHitTests(DesktopLayer layer)
        {
            ScreenAnchor anchor = layer == DesktopLayer.Wallpaper ? ScreenAnchor.Center : ScreenAnchor.BottomLeft;
            foreach ((DesktopButtonTarget button, int index) in desktopButtons.Select((button, index) => (button, index)))
            {
                if (button.Layer != layer)
                    continue;

                string next = FormattableString.Invariant($"boot_shell_desktop_next_{index}");
                EmitHitTest(button.Bounds, next, anchor);
                EmitAction(button.Handler, layer == DesktopLayer.Menu ? "boot_view_press_complete" : null);
                if (button.OpenLayout is { } route)
                    EmitOpenApplicationRoute(route, nested: false);
                else if (layer == DesktopLayer.Menu)
                    Line("    call boot_shell_hide_menu");
                Line("    jmp boot_view_press_complete");
                Format($"{next}:");
            }
        }

        private void EmitShellActions(ShellControls controls)
        {
            Line("boot_shell_toggle_menu:");
            EmitAction(startAction, "boot_view_press_complete");
            Format($"    xorl $1, {Address("boot_shell_menu_open")}");
            Line("    call boot_shell_redraw_menu");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    je boot_view_press_complete");
            Serial("boot_shell_start_message", StartMenuMessage);
            Line("    jmp boot_view_press_complete");

            EmitShellOpenSettings();

            Line("boot_shell_escape:");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    jne boot_shell_escape_menu");
            if (applicationViews.Count != 0)
            {
                Format($"    cmpl $0, {Address("boot_application_active")}");
                Line("    je boot_shell_escape_settings");
                Line("    call boot_application_close");
                Line("    jmp boot_view_key_complete");
                Line("boot_shell_escape_settings:");
            }
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    je boot_view_key_complete");
            Line("    call boot_shell_close_settings");
            Line("    jmp boot_view_key_complete");
            Line("boot_shell_escape_menu:");
            Line("    call boot_shell_hide_menu");
            Line("    jmp boot_view_key_complete");

            Line("boot_shell_close_settings:");
            if (terminalForm is not null)
            {
                Format($"    jmp {TerminalFormClose}");
                if (!HasManagedTerminal)
                    Line("boot_view_close_terminal_surface:");
            }
            if (!HasManagedTerminal && form is not null)
                Line("    jmp boot_form_close_window");
            else if (!HasManagedTerminal)
            {
                Format($"    movl $0, {Address("boot_shell_settings_open")}");
                if (inputField?.Field.Password == true)
                    Line("    call boot_gui_edit_clear_password");
                if (hasTextBox)
                    Format($"    movl $0, {Address("boot_gui_edit_focused")}");
                Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
                Line("    je boot_shell_finish_close_settings");
                Line("    call boot_shell_hide_menu");
                Line("boot_shell_finish_close_settings:");
                if (HasApplicationNavigation && hasTerminal)
                    Line("    call boot_application_restore_parent");
                Line("    call boot_shell_redraw_settings");
                Serial("boot_shell_close_message", SettingsClosedMessage);
                Line("    ret");
            }

            Line("boot_shell_hide_menu:");
            Format($"    movl $0, {Address("boot_shell_menu_open")}");
            Line("boot_shell_redraw_menu:");
            EmitRegionUpdate(controls.Menu, anchor: ScreenAnchor.BottomLeft);
            Line("    ret");

            Line("boot_shell_redraw_settings:");
            if (hasTerminal)
                Line("    jmp boot_view_redraw_scene");
            else if (form is not null)
                Line("    jmp boot_form_repaint");
            else
            {
                EmitRegionUpdate(controls.SettingsWindow);
                EmitRegionUpdate(controls.Close, anchor: ScreenAnchor.BottomRight);
                EmitTaskbarApplicationUpdate();
                Line("    ret");
            }
        }

        private void EmitShellOpenSettings()
        {
            Line("boot_shell_open_settings:");
            if (HasManagedTerminal)
            {
                EmitAction(settingsAction, "boot_view_press_complete");
                Format($"    jmp {ManagedTerminalOpen}");
                return;
            }

            ClearApplicationNavigation();
            if (HasApplicationNavigation)
                Line("boot_shell_open_settings_from_app:");
            EmitAction(settingsAction, "boot_view_press_complete");
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    jne boot_shell_settings_already_open");
            if (form?.Design?.OnRestore is { } restore)
            {
                Format($"    cmpl $0, {Address("boot_form_minimized")}");
                Line("    je boot_shell_open_fresh");
                EmitAction(restore, "boot_view_press_complete");
                Line("boot_shell_open_fresh:");
            }
            Format($"    movl $0, {Address("boot_shell_menu_open")}");
            Format($"    movl $1, {Address("boot_shell_settings_open")}");
            if (form is not null)
                Format($"    movl $0, {Address("boot_form_minimized")}");
            Line("    call boot_shell_redraw_menu");
            if (applicationViews.Count != 0)
            {
                Format($"    cmpl $0, {Address("boot_application_active")}");
                Line("    je boot_shell_redraw_settings_only");
                Line("    call boot_application_close");
                Line("    jmp boot_shell_settings_opened");
                Line("boot_shell_redraw_settings_only:");
            }
            Line("    call boot_shell_redraw_settings");
            Line("    jmp boot_shell_settings_opened");
            Line("boot_shell_settings_already_open:");
            Line("    call boot_shell_hide_menu");
            Line("boot_shell_settings_opened:");
            Serial("boot_shell_open_message", SettingsOpenedMessage);
            Line("    jmp boot_view_press_complete");
        }

        private void EmitInputAck(char code)
        {
            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Format($"    movb ${(int)code}, %al");
            Line("    call boot_view_input_ack");
            Line(".endif");
        }

        private void EmitTerminalKeyAck()
        {
            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Format($"    cmpl $0, {Address("boot_terminal_early_key_ack")}");
            Line("    je 1f");
            Format($"    movl $0, {Address("boot_terminal_early_key_ack")}");
            Line("    jmp 2f");
            Line("1:");
            EmitInputAck('K');
            Line("2:");
            Line(".endif");
        }

        private void EmitAction(string? handler, string? whenCancelled = null)
        {
            if (handler is null)
                return;

            Format($"    call {actionLabel(handler)}");
            if (whenCancelled is null)
                return;

            string continued = FormattableString.Invariant($"boot_view_action_continue_{nextUiAction++}");
            Line("    cmpl $BOOT_BOOL, %edx");
            Format($"    jne {continued}");
            Line("    testl %eax, %eax");
            Format($"    jz {whenCancelled}");
            Format($"{continued}:");
        }

        private void EmitHitTest(Bounds bounds, string ifOutside, ScreenAnchor anchor = ScreenAnchor.Center)
        {
            (string? x, string? y) = AnchorOrigin(anchor);
            TestAxis("%eax", bounds.X, bounds.Width, x);
            TestAxis("%edx", bounds.Y, bounds.Height, y);

            void TestAxis(string register, int start, int size, string? offset)
            {
                if (offset is not null)
                {
                    Format($"    movl {register}, %ecx");
                    Format($"    subl {Address(offset)}, %ecx");
                    register = "%ecx";
                }
                Format($"    cmpl ${start}, {register}");
                Format($"    jl {ifOutside}");
                Format($"    cmpl ${start + size}, {register}");
                Format($"    jge {ifOutside}");
            }
        }

        private void EmitSubmit(ButtonTarget button)
        {
            // ArcticC arguments use a pair of words, with the type tag at the lower address.
            string valueTag = hasTextBox ? "BOOT_TEXT" : "BOOT_INT";
            bool password = inputField?.Field.Password == true;
            if (hasTextBox)
            {
                EmitSubmitInputArgument(password);
            }
            else
                Format($"    pushl {Address("boot_view_counter")}");
            Format($"    pushl ${valueTag}");
            Format($"    call {handlerLabel(button.Handler!, false).Label}");
            Line("    addl $8, %esp");
            if (password)
                EmitPasswordSubmitCleanup("boot_view_redraw_field");
            if (button.ResultTargetInput && inputField is { } field)
            {
                Line("    cmpl $BOOT_NULL, %edx");
                Line("    je boot_view_press_complete");
                Line("    cmpl $BOOT_TEXT, %edx");
                Line("    jne boot_view_invalid_result");
                Format($"    movl ${(field.Field.Multiline ? 1 : 0)}, %edx");
                Line("    call boot_gui_edit_load_document");
                Line("    call boot_view_redraw_field");
                Line("    jmp boot_view_press_complete");
                return;
            }
            Format($"    cmpl ${valueTag}, %edx");
            Line("    jne boot_view_invalid_result");

            Line("    call boot_view_save_result");

            if (hasTextBox)
            {
                Serial("boot_view_result_prefix", TextResultMessage);
                if (!password)
                    EmitSerialEditResult();
            }
            else
            {
                Serial("boot_view_result_prefix", CounterMessage);
                Format($"    movl {Address("boot_view_counter")}, %eax");
                Line("    call boot_write_int");
            }
            Line("    movb $10, %al");
            Line("    call boot_write_byte");
            Line("    jmp boot_view_press_complete");
        }

        private void EmitSubmitInputArgument(bool password)
        {
            Line(password ? "    call boot_gui_edit_submit_password" : "    call boot_gui_edit_submit");
            Line("    pushl %eax");
        }

        private void EmitPasswordSubmitCleanup(string redrawField)
        {
            Line("    call boot_gui_edit_clear_password");
            Line("    pushl %eax");
            Line("    pushl %edx");
            Format($"    call {redrawField}");
            Line("    popl %edx");
            Line("    popl %eax");
        }

        private void EmitSerialEditResult()
        {
            Format($"    movl ${Address("boot_gui_edit_result")}, %esi");
            Line("    movl (%esi), %ecx");
            Line("    addl $4, %esi");
            Line("    call boot_write_bytes");
        }

        private void EmitResultPainter()
        {
            Line("boot_view_save_result:");
            if (hasTextBox)
            {
                Line("    call boot_gui_edit_save");
                if (boundCaptions.Count != 0)
                    Line("    testl %eax, %eax");
            }
            else
            {
                if (boundCaptions.Count != 0 || mainConstraintCaptions.Count != 0)
                    Format($"    cmpl %eax, {Address("boot_view_counter")}");
                Format($"    movl %eax, {Address("boot_view_counter")}");
            }

            if (boundCaptions.Count != 0 || mainConstraintCaptions.Count != 0)
            {
                Line("    je boot_view_result_saved");
                Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
                Line("    jne boot_view_result_saved");
                foreach (Bounds bounds in boundCaptions)
                    EmitRegionUpdate(bounds);
                EmitConstraintCaptionUpdates(mainConstraintCaptions);
                Line("boot_view_result_saved:");
            }
            Line("    ret");
        }

        private void DrawWidget(Widget widget, int x, int y)
        {
            if (widget.Constraints is { } constraints)
            {
                DrawConstraintPanel(widget, constraints, x, y);
                return;
            }
            if (widget.Design?.Kind == VisualWidgetKind.InstalledApps)
            {
                DrawInstalledApps(widget, x, y);
                return;
            }
            if (widget.Design?.Kind == VisualWidgetKind.WifiNetworks)
            {
                DrawWifiNetworks(widget, x, y);
                return;
            }
            if (widget.Design?.Kind == VisualWidgetKind.BrowserPage)
            {
                DrawBrowserPage(widget, x, y);
                return;
            }
            if (widget.Design?.Kind == VisualWidgetKind.FileExplorer)
            {
                DrawFileExplorer(widget, x, y);
                return;
            }
            if (widget.Design?.Kind == VisualWidgetKind.PixelCanvas)
            {
                DrawPixelCanvas(widget, x, y);
                return;
            }
            if (widget.TabLabels is not null)
            {
                DrawApplicationTabs(widget, x, y);
                return;
            }
            if (widget.Field is { } field)
            {
                DrawField(widget, field, x, y);
                return;
            }

            if (widget.Background is int color)
                DrawRoundedRectangle(x, y, widget.Width, widget.Height, color, widget.CornerRadius);
            if (widget.Image is { } image)
            {
                if (widget.Design?.ShowButtonImageCaption == true)
                    DrawWidgetImage(image, x + 8, y, 24, widget.Height);
                else
                    DrawWidgetImage(image, x, y, widget.Width, widget.Height, widget.CornerRadius);
                RegisterIconHint(widget, new Bounds(x, y, widget.Width, widget.Height));
            }

            int contentY = y + widget.Padding;
            if (widget.Caption is { } caption)
            {
                int captionHeight = widget.Scale * CellHeight;
                int captionY = widget.Padding == 0 ? y + (widget.Height - captionHeight) / 2 : contentY;
                if (widget.Image is not null && widget.Design?.ShowButtonImageCaption == true)
                    DrawText(caption.Prefix, captionY, widget.Foreground, widget.Scale, FormattableString.Invariant($"${x + 38}"), widget.LetterSpacing);
                else
                    DrawCaption(widget, caption, x, captionY);
                contentY += captionHeight + WidgetGap;
            }

            if (widget.Orientation == VisualOrientation.Horizontal)
            {
                int rowWidth = widget.Children.Sum(child => child.Width) + Math.Max(0, widget.Children.Count - 1) * WidgetGap;
                int childX = x + (widget.Width - rowWidth) / 2;
                foreach (Widget child in widget.Children)
                {
                    DrawWidget(child, childX, y + (widget.Height - child.Height) / 2);
                    childX += child.Width + WidgetGap;
                }
            }
            else
            {
                foreach (Widget child in widget.Children)
                {
                    int childX = child.Constraints is not null ? x + widget.Padding : x + (widget.Width - child.Width) / 2;
                    DrawWidget(child, childX, contentY);
                    contentY += child.Height + WidgetGap;
                }
            }

            if (widget.Role == VisualWidgetRole.Start)
            {
                startButton = new Bounds(x, y, widget.Width, widget.Height);
                startAction = widget.Handler;
            }
            else if (widget.Role == VisualWidgetRole.Settings)
            {
                settingsButton = new Bounds(x, y, widget.Width, widget.Height);
                settingsAction = widget.Handler;
            }
            else if (widget.Handler is not null || widget.OpenLayout is not null || widget.FileDialog != VisualFileDialog.None ||
                widget.Design?.EditorCommand is not (null or VisualEditorCommand.None))
            {
                var bounds = new Bounds(x, y, widget.Width, widget.Height);
                if (drawingDesktopLayer is { } layer)
                    desktopButtons.Add(new DesktopButtonTarget(bounds, widget.Handler, layer, widget.OpenLayout));
                else if (drawingApplication is { } view)
                    view.Buttons.Add(new ButtonTarget(bounds, widget.Handler, widget.ResultTargetInput, widget.FileDialog, widget.OpenLayout,
                        EditorCommand: widget.Design?.EditorCommand ?? VisualEditorCommand.None));
                else if (widget.Handler is { } handler)
                    buttons.Add(new ButtonTarget(bounds, handler, widget.ResultTargetInput));
            }
        }

        private void DrawCaption(Widget widget, Caption caption, int x, int y)
        {
            if (widget.Design?.EditorStatus == true && drawingApplication is { } editor)
            {
                DrawEditorStatus(editor, widget, caption, x, y);
                return;
            }
            if (caption.Binding is null)
            {
                int centered = x + (widget.Width - caption.MaximumWidth) / 2;
                DrawText(caption.Prefix, y, widget.Foreground, widget.Scale, FormattableString.Invariant($"${centered}"), widget.LetterSpacing);
                return;
            }

            (drawingApplication?.BoundCaptions ?? boundCaptions).Add(new Bounds(x, y, widget.Width, widget.Scale * CellHeight));
            bool isResult = caption.Binding == CaptionBinding.Result;
            string number = caption.Binding == CaptionBinding.Zoom
                ? "boot_gui_zoom_percent"
                : drawingApplication?.CounterLabel ?? "boot_view_counter";
            int spacing = widget.LetterSpacing;
            int cell = TextAdvance(widget.Scale, spacing);
            int prefixWidth = caption.Prefix.Length * cell;
            string after = caption.Suffix;
            int affixWidth = prefixWidth + after.Length * cell;
            int columns = TextColumns(widget.Width, widget.Scale, spacing) - caption.Prefix.Length - after.Length;
            if (isResult)
                EmitVisibleTextLength("boot_gui_edit_result", columns);
            else
            {
                hasCounterCaption = true;
                Format($"    movl {Address(number)}, %eax");
                Line("    call boot_view_counter_digits");
            }
            Format($"    imull ${cell}, %eax, %edi");
            Format($"    movl ${widget.Width - affixWidth + spacing}, %ebx");
            Line("    subl %edi, %ebx");
            Line("    shrl $1, %ebx");
            Format($"    addl ${x}, %ebx");
            if (caption.Prefix.Length != 0)
                DrawText(caption.Prefix, y, widget.Foreground, widget.Scale, "%ebx", spacing);

            Format($"    leal {prefixWidth}(%ebx), %eax");
            if (isResult)
                DrawEditText("boot_gui_edit_result", "%eax", y, widget.Foreground, widget.Scale, columns, spacing);
            else
            {
                Push(spacing, widget.Scale, widget.Foreground);
                Format($"    pushl {Address(number)}");
                Push(y);
                Line("    pushl %eax");
                Line("    call boot_gui_number_spaced");
                Line("    addl $24, %esp");
            }

            if (after.Length != 0)
            {
                Format($"    leal {prefixWidth}(%ebx,%edi), %eax");
                DrawText(after, y, widget.Foreground, widget.Scale, "%eax", spacing);
            }
        }

        private void DrawField(Widget widget, TextField field, int x, int y)
        {
            int fieldTop = y;
            if (field.Label is { } label)
            {
                DrawText(label, y, widget.Foreground, widget.Scale, FormattableString.Invariant($"${x}"), field.LetterSpacing);
                fieldTop += widget.Scale * CellHeight + FieldLabelGap;
            }
            var placement = new FieldPlacement(new Bounds(x, fieldTop, widget.Width, field.Height), field, widget.Scale);
            string painter = "boot_view_draw_field";
            if (drawingApplication is { } view)
            {
                if (view.HasDocumentTabs)
                {
                    DrawTabbedApplicationField(view, placement);
                    return;
                }
                view.InputField = placement;
                painter = view.DrawFieldLabel;
            }
            else
                inputField = placement;
            Line($"    call {painter}");
        }

        private void EmitEditFieldHitTest(Bounds bounds, string labelPrefix, string redraw, ScreenAnchor anchor = ScreenAnchor.Center)
        {
            string unfocus = labelPrefix + "_outside";
            string done = labelPrefix + "_done";
            EmitHitTest(bounds, unfocus, anchor);
            Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
            Line("    jne boot_view_press_complete");
            Format($"    movl $1, {Address("boot_gui_edit_focused")}");
            Line($"    call {redraw}");
            Line("    jmp boot_view_press_complete");
            Line($"{unfocus}:");
            Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
            Line($"    je {done}");
            Format($"    movl $0, {Address("boot_gui_edit_focused")}");
            Line("    pushl %eax");
            Line("    pushl %edx");
            Line($"    call {redraw}");
            Line("    popl %edx");
            Line("    popl %eax");
            Line($"{done}:");
        }

        private void EmitRedrawField(FieldPlacement field, string redraw, string painter, ScreenAnchor anchor = ScreenAnchor.Center)
        {
            Line($"{redraw}:");
            if (field.Field.CornerRadius > 0 || anchor == ScreenAnchor.ApplicationContent)
            {
                // A rounded field leaves parts of its bounding box to the parent background.
                EmitRegionUpdate(field.Bounds, anchor: anchor);
            }
            else
            {
                (string? x, string? y) = AnchorOrigin(anchor);
                SetOrigin(x, y);
                EmitRegionUpdate(field.Bounds, painter, anchor);
                SetOrigin(null, null);
            }
            Line("    ret");
        }

        private void EmitFieldPainter(FieldPlacement placement, string painter)
        {
            (Bounds bounds, TextField field, int scale) = placement;
            (int x, int fieldTop, int width, int height) = bounds;
            int textHeight = scale * CellHeight;
            int fieldTextY = field.Multiline ? fieldTop + field.Inset : fieldTop + (height - textHeight) / 2;
            string fieldTextX = FormattableString.Invariant($"${x + field.Inset}");

            string drawText = painter + "_text";
            string done = painter + "_done";
            Line($"{painter}:");
            Line("    movl $0x77928F, %eax");
            Line("    movl $0x1F7291, %edx");
            Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
            Line("    cmovne %edx, %eax");
            DrawRoundedRectangle(x, fieldTop, width, height, "%eax", field.CornerRadius);
            DrawRoundedRectangle(x + 2, fieldTop + 2, width - 4, height - 4, field.Background, Math.Max(0, field.CornerRadius - 2));

            if (field.Placeholder.Length != 0)
            {
                Format($"    cmpl $0, {Address("boot_gui_edit_input")}");
                Line($"    jne {drawText}");
                int placeholder = VisualMarkup.ContrastingInputForeground(field.Background) == 0 ? 0x546F74 : 0xC2D3D7;
                DrawText(field.Placeholder, fieldTextY, placeholder, scale, fieldTextX, field.LetterSpacing);
                Line($"{drawText}:");
            }
            if (field.Multiline || field.ReadOnly)
            {
                int rows = field.Multiline ? (height - 2 * field.Inset) / textHeight : 1;
                Push(field.LetterSpacing, rows, field.Columns, scale, field.InputForeground, fieldTextY, x + field.Inset);
                Line("    call boot_gui_edit_draw_multiline");
                Line("    addl $28, %esp");
                Line("    ret");
                return;
            }
            DrawEditText("boot_gui_edit_input", fieldTextX, fieldTextY, field.InputForeground, scale, field.Columns,
                field.LetterSpacing, field.Password);

            Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
            Line($"    je {done}");
            EmitVisibleTextLength("boot_gui_edit_input", field.Columns);
            Format($"    imull ${TextAdvance(scale, field.LetterSpacing)}, %eax");
            Format($"    addl ${x + field.Inset - 2}, %eax");
            Push(field.InputForeground, textHeight, 2, fieldTextY);
            Line("    pushl %eax");
            Line("    call boot_gui_fill");
            Line("    addl $20, %esp");
            Line($"{done}:");
            Line("    ret");
        }

        private void EmitVisibleTextLength(string label, int columns)
        {
            Format($"    movl {Address(label + "_columns")}, %eax");
            Format($"    movl ${columns}, %edx");
            Line("    cmpl %edx, %eax");
            Line("    cmova %edx, %eax");
        }

        private void DrawEditText(string label, string x, int y, int color, int scale, int columns, int spacing, bool password = false)
        {
            Push(spacing, columns, scale, color);
            Format($"    pushl ${Address(label)}");
            Push(y);
            Format($"    pushl {x}");
            Line(password ? "    call boot_gui_edit_draw_password" : "    call boot_gui_edit_draw");
            Line("    addl $28, %esp");
        }

        private void EmitCounterDigits()
        {
            Line("boot_view_counter_digits:");
            Line("    pushl %ebx");
            Line("    movl $1, %ecx");
            Line("    testl %eax, %eax");
            Line("    jns boot_view_counter_magnitude");
            Line("    incl %ecx");
            Line("    negl %eax");
            Line("boot_view_counter_magnitude:");
            Line("    movl $10, %ebx");
            Line("boot_view_counter_divide:");
            Line("    xorl %edx, %edx");
            Line("    divl %ebx");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_counter_digit_count");
            Line("    incl %ecx");
            Line("    jmp boot_view_counter_divide");
            Line("boot_view_counter_digit_count:");
            Line("    movl %ecx, %eax");
            Line("    popl %ebx");
            Line("    ret");
        }

        private void DrawRectangle(int x, int y, int width, int height, int color)
        {
            Push(color, height, width, y, x);
            Line("    call boot_gui_fill");
            Line("    addl $20, %esp");
        }

        private void DrawCursor()
        {
            Format($"    movl {Address("boot_gui_mouse_x")}, %ebx");
            Format($"    movl {Address("boot_gui_mouse_y")}, %edi");
            DrawBar(-6, -1, 13, 3, 0xFFFFFF);
            DrawBar(-1, -6, 3, 13, 0xFFFFFF);
            DrawBar(-5, 0, 11, 1, TextColor);
            DrawBar(0, -5, 1, 11, TextColor);

            void DrawBar(int x, int y, int width, int height, int color)
            {
                Push(color, height, width);
                Format($"    leal {y}(%edi), %eax");
                Line("    pushl %eax");
                Format($"    leal {x}(%ebx), %eax");
                Line("    pushl %eax");
                Line("    call boot_gui_fill");
                Line("    addl $20, %esp");
            }
        }

        private void DrawText(string text, int y, int color, int scale, string x, int spacing = 0) =>
            DrawText(text, FormattableString.Invariant($"${y}"), color, scale, x, spacing);

        private void DrawText(string text, string y, int color, int scale, string x, int spacing = 0)
        {
            if (!textLabels.TryGetValue(text, out string? label))
            {
                label = FormattableString.Invariant($"{textLabelPrefix}{textLabels.Count}");
                textLabels.Add(text, label);
            }

            if (spacing != 0)
                Push(spacing);
            Push(scale, color);
            Format($"    pushl ${Address(label)}");
            Format($"    pushl {y}");
            Format($"    pushl {x}");
            Line(spacing == 0 ? "    call boot_gui_text" : "    call boot_gui_text_spaced");
            Line(spacing == 0 ? "    addl $20, %esp" : "    addl $24, %esp");
        }

        private void Serial(string label, string message)
        {
            Format($"    movl ${Address(label)}, %esi");
            Format($"    movl ${Encoding.UTF8.GetByteCount(message)}, %ecx");
            Line("    call boot_write_bytes");
        }

        private void EmitText(string label, string text)
        {
            Format($"{label}:");
            byte[] data = Encoding.UTF8.GetBytes(text);
            foreach (byte[] row in data.Chunk(16))
                Line("    .byte " + string.Join(", ", row.Select(value => value.ToString(CultureInfo.InvariantCulture))));
            Line("    .byte 0");
        }

        private void Push(params int[] values)
        {
            foreach (int value in values)
                Format($"    pushl ${value}");
        }

        private void Line(string code) => output.AppendLine(code);
        private void Format(FormattableString code) => Line(FormattableString.Invariant(code));
        private static string Address(string label) => $"(BOOT_LOAD_ADDRESS + ({label} - multiboot_header))";
    }

    private enum CaptionBinding { Counter, Result, Zoom }
    private enum ScreenAnchor
    {
        Center, BottomLeft, BottomRight, TopRight, TopCenter, TopLeft, Application, ApplicationRight, ApplicationContent
    }
    private enum DesktopLayer { Wallpaper, Taskbar, Menu }
    private sealed record Caption(string Prefix, string Suffix, int MaximumWidth, CaptionBinding? Binding);
    private sealed record Widget(int Width, int Height, int Padding, int? Background, Caption? Caption, int Foreground,
        int Scale, string? Handler, IReadOnlyList<Widget> Children, TextField? Field, VisualWidgetRole Role = VisualWidgetRole.None,
        bool IsForm = false, VisualDesignNode? Design = null, string? ClockFormat = null, string? ClockDateFormat = null,
        CalendarStyle? Calendar = null, string? OpenLayout = null, VisualOrientation Orientation = VisualOrientation.Vertical,
        bool ResultTargetInput = false, IReadOnlyList<string>? TabLabels = null, string? SaveDocument = null,
        int? CornerRadius = null, WidgetImage? Image = null, VisualFileDialog FileDialog = VisualFileDialog.None,
        WidgetImage? ShortcutImage = null, int LetterSpacing = 0, int? PreferredLetterSpacing = null, WidgetImage? TaskbarImage = null, ConstraintPanel? Constraints = null);
    private sealed record DesktopScene(int Background, Widget Wallpaper, Widget Taskbar, Widget StartMenu,
        IReadOnlyList<ApplicationScreen> Applications, bool ContextMenu, DesktopWallpaper? BackgroundImage,
        string? TerminalRoute, bool ShowShortcuts, DesktopWallpaperAnimation? WallpaperAnimation)
    {
        internal bool HasDesktopFiles => ContextMenu &&
            FindBuiltInApplication(Applications, "belezka.arcticui", application => application.Route) is { } notes &&
            HasPickerOpenHandler(notes.Window);

        private static bool HasPickerOpenHandler(Widget widget) =>
            widget.FileDialog == VisualFileDialog.Open && widget.Handler is not null || widget.Children.Any(HasPickerOpenHandler);
    }
    private sealed record ShellControls(Bounds Start, Bounds? Settings, Bounds Menu, Bounds SettingsWindow, Bounds Close);
    private sealed record TextField(int Height, int Columns, int Background, int InputForeground, string? Label, string Placeholder,
        bool Multiline, bool DocumentPath, int CornerRadius, int Inset, bool ReadOnly = false, int LetterSpacing = 0,
        bool Password = false);
    private sealed record FieldPlacement(Bounds Bounds, TextField Field, int Scale);
    private sealed record Bounds(int X, int Y, int Width, int Height);
    private sealed record ButtonTarget(Bounds Bounds, string? Handler, bool ResultTargetInput,
        VisualFileDialog FileDialog = VisualFileDialog.None, string? OpenLayout = null, ConstraintHit? Constraint = null,
        VisualEditorCommand EditorCommand = VisualEditorCommand.None);
    private sealed record DesktopButtonTarget(Bounds Bounds, string? Handler, DesktopLayer Layer, string? OpenLayout = null);
}
