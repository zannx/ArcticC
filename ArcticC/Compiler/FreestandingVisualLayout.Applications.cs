using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private static readonly StringComparer ApplicationPathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static IReadOnlyList<string> GetApplicationLayoutPaths(string desktopLayoutPath)
    {
        string layoutPath = Path.GetFullPath(desktopLayoutPath);
        try
        {
            VisualDesignNode desktop = VisualMarkup.Load(layoutPath).Root;
            return ReadApplicationGraph(desktop, layoutPath).Select(application => application.Path).ToArray();
        }
        catch (VisualMarkupException exception)
        {
            throw new NativeCompilationException(exception.Message);
        }
    }

    private static IEnumerable<string> DeclaredApplicationLayouts(VisualDesignNode node)
    {
        if (node.OpenLayout is { } route)
            yield return route;
        foreach (VisualDesignNode child in node.Children)
            foreach (string childRoute in DeclaredApplicationLayouts(child))
                yield return childRoute;
    }

    private static IReadOnlyList<(string Path, VisualMarkup Markup)> ReadApplicationGraph(VisualDesignNode desktop, string desktopPath)
    {
        var result = new List<(string, VisualMarkup)>();
        var visited = new HashSet<string>(ApplicationPathComparer);
        var visiting = new HashSet<string>(ApplicationPathComparer) { desktopPath };
        Visit(desktopPath, desktop);
        return result;

        void Visit(string source, VisualDesignNode layout)
        {
            foreach (string route in DeclaredApplicationLayouts(layout).Distinct(ApplicationPathComparer))
            {
                string path = ResolveApplicationLayout(source, route);
                if (visited.Contains(path))
                    continue;
                if (!visiting.Add(path))
                    throw new NativeCompilationException($"{source}: Open creates a cycle through '{route}'.");
                VisualMarkup markup = VisualMarkup.Load(path);
                result.Add((path, markup));
                Visit(path, markup.Root);
                visiting.Remove(path);
                visited.Add(path);
            }
        }
    }

    private static (IReadOnlyList<ApplicationScreen> Applications, string? TerminalRoute) ReadApplicationLayouts(
        VisualDesignNode desktop, string desktopPath, string? mainLayoutPath)
    {
        var applications = new List<ApplicationScreen>();
        string projectDirectory = Path.GetDirectoryName(desktopPath)!;
        string? terminalRoute = null;
        foreach ((string path, VisualMarkup markup) in ReadApplicationGraph(desktop, desktopPath))
        {
            string route = ProjectRoute(projectDirectory, path);
            if (markup.Root.Terminal)
            {
                if (mainLayoutPath is null || !ApplicationPathComparer.Equals(path, mainLayoutPath))
                    throw new NativeCompilationException($"{path}: Only the project's main terminal layout can be opened from the desktop.");
                terminalRoute = route;
                continue;
            }
            if (mainLayoutPath is not null && ApplicationPathComparer.Equals(path, mainLayoutPath))
                throw new NativeCompilationException($"{path}: Use the desktop Settings button to open the main layout.");

            FreestandingVisualLayout layout = Load(path, bootScreen: false, allowWorkspace: true, projectDirectory, markup);
            applications.Add(new ApplicationScreen(route, layout.window, layout.HasTextBox));
        }
        return (applications, terminalRoute);
    }

    private static string ProjectRoute(string directory, string path) => Path.GetRelativePath(directory, path).Replace('\\', '/');

    private static T? FindBuiltInApplication<T>(IEnumerable<T> applications, string fileName, Func<T, string> route) where T : class
    {
        T? nested = null;
        bool ambiguous = false;
        foreach (T application in applications)
        {
            string path = route(application);
            if (ApplicationPathComparer.Equals(path, fileName))
                return application;
            if (!ApplicationPathComparer.Equals(Path.GetFileName(path), fileName))
                continue;

            ambiguous |= nested is not null;
            nested = application;
        }
        return ambiguous ? null : nested;
    }

    private static string ResolveApplicationLayout(string desktopPath, string route)
    {
        string directory = Path.GetDirectoryName(desktopPath)!;
        return VisualMarkup.TryResolveApplicationLayoutPath(directory, route, out string? path) ? path :
            throw new NativeCompilationException($"{desktopPath}: Open must point to a readable regular project layout: '{route}'.");
    }

    private sealed record ApplicationScreen(string Route, Widget Window, bool HasTextBox);

    private sealed partial class ApplicationView(int id, ApplicationScreen screen, Bounds bounds, int editorWindowOrdinal = 0)
    {
        internal int Id { get; } = id;
        internal ApplicationScreen Screen { get; } = screen;
        internal IReadOnlyList<string> Tabs { get; } = FindTabLabels(screen.Window);
        internal string? ManagedSaveDocument { get; } = FindManagedSaveDocument(screen.Window);
        internal bool HasFileDialogs { get; } = ContainsFileDialog(screen.Window);
        internal bool HasEditorCommands { get; } = ContainsEditorCommands(screen.Window);
        internal int EditorWindowOrdinal { get; } = editorWindowOrdinal;
        internal int EditorWindowCount => Screen.Window.Design?.EditorWindows ?? 1;
        internal bool IsEditorWindowClone => EditorWindowOrdinal != 0;
        internal Bounds Bounds { get; } = bounds;
        internal bool IsWorkspace => Screen.Window.Design?.Workspace == true;
        internal bool IsManagedWindow => IsForm && !IsWorkspace;
        internal ScreenAnchor Anchor => IsManagedWindow ? ScreenAnchor.ApplicationContent
            : IsWorkspace ? ScreenAnchor.TopCenter : ScreenAnchor.Center;
        internal List<ButtonTarget> Buttons { get; } = [];
        internal List<Bounds> BoundCaptions { get; } = [];
        internal List<ConstraintCaption> ConstraintCaptions { get; } = [];
        internal bool HasResponsiveContent => Screen.Window.Children is [{ Constraints: not null }];
        internal bool HasResponsiveExplorer => Screen.Window.Children is [{ Constraints: not null } panel] &&
            panel.Children.Any(child => child.Design is { Kind: VisualWidgetKind.FileExplorer, ExplorerResponsive: true });
        internal FieldPlacement? InputField { get; set; }
        internal (Bounds Bounds, bool ReadOnly)? PixelCanvas { get; set; }
        internal Bounds? InstalledAppsBounds { get; set; }
        internal Bounds? WifiNetworksBounds { get; set; }
        internal Bounds? BrowserPageBounds { get; set; }
        internal FileExplorerGeometry? FileExplorerLayout { get; set; }
        internal Bounds? FileExplorerBounds => FileExplorerLayout?.Frame;
        internal Bounds? FileExplorerSearchBounds { get; set; }
        internal string PaintPointLabel => Label("paint_point", Id);
        internal string OpenLabel { get; } = Label("open", id);
        internal string NavigateLabel { get; } = Label("navigate", id);
        internal string TaskbarResumeLabel { get; } = Label("taskbar_resume", id);
        internal string CounterLabel { get; } = Label("counter", id);
        internal string EditStateLabel { get; } = Label("edit_state", id);
        internal string DrawFieldLabel { get; } = Label("draw_field", id);
        internal string RedrawFieldLabel { get; } = Label("redraw_field", id);
        internal string FieldHitLabel { get; } = Label("press_field", id);
        internal string NextKeyLabel { get; } = Label("key_next", id);
        internal string PaintLabel => Label("paint", Id);
        internal string ViewportLabel => Label("viewport", Id);
        internal string DrawNextLabel { get; } = Label("draw_next", id);
        internal string TestNextLabel { get; } = Label("test_next", id);
        internal string MessageLabel { get; } = Label("message", id);
        internal string Message { get; } = $"GUI app opened: {screen.Route}\n";

        private static string Label(string action, int id) => FormattableString.Invariant($"boot_application_{action}_{id}");
    }

    private sealed partial class AssemblyOutput
    {
        private const string ApplicationClosedMessage = "GUI app closed\n";
        private const string ApplicationResultMessage = "GUI app result: ";
        private const string ApplicationInputLoadedMessage = "GUI app input loaded\n";
        private const string ApplicationInvalidCounterResult = "GUI app handler must return an integer\n";
        private const string ApplicationInvalidTextResult = "GUI app handler must return text\n";
        private const string MainEditStateLabel = "boot_application_main_edit_state";
        private readonly List<ApplicationView> applicationViews = [];
        private readonly Dictionary<string, ApplicationView> applicationByPath = new(ApplicationPathComparer);
        private Bounds? applicationWorkspace;
        private int applicationTaskbarHeight;
        private ApplicationView? drawingApplication;
        private string? terminalLaunchRoute;
        private bool HasApplicationTextInput => applicationViews.Any(view =>
            view.Screen.HasTextBox || view.FileExplorerSearchBounds is not null);

        private ApplicationView? FindBuiltInView(string fileName) =>
            FindBuiltInApplication(applicationViews.Where(view => !view.IsEditorWindowClone), fileName, view => view.Screen.Route);
        private bool HasManagedWindows => applicationViews.Any(view => view.IsManagedWindow);

        private void PrepareApplicationViews(IReadOnlyList<ApplicationScreen> applications, Bounds mainWindow, int taskbarY)
        {
            if (applications.Count == 0)
                return;

            applicationTaskbarHeight = ScreenHeight - taskbarY;
            int left = mainWindow.X;
            int top = mainWindow.Y;
            int right = mainWindow.X + mainWindow.Width;
            int bottom = mainWindow.Y + mainWindow.Height;
            foreach (ApplicationScreen application in applications)
            {
                Widget window = application.Window;
                bool workspace = window.Design?.Workspace == true;
                if (workspace && window.Height > taskbarY)
                    throw new NativeCompilationException($"{application.Route}: The workspace layout must fit above the desktop taskbar.");
                Bounds bounds = workspace ? new Bounds((ScreenWidth - window.Width) / 2, 0, window.Width, window.Height)
                    : WindowBounds(window, taskbarY);
                var view = new ApplicationView(applicationViews.Count + 1, application, bounds);
                applicationByPath.Add(application.Route, view);
                applicationViews.Add(view);
                if (workspace)
                    continue;
                left = Math.Min(left, bounds.X);
                top = Math.Min(top, bounds.Y);
                right = Math.Max(right, bounds.X + bounds.Width);
                bottom = Math.Max(bottom, bounds.Y + bounds.Height);
            }
            PrepareEditorWindowClones();
            applicationWorkspace = new Bounds(left, top, right - left, bottom - top);
        }

        private void DrawApplicationWindows()
        {
            if (HasWindowManager)
                Line("    call boot_app_window_draw");
            if (HasManagedWindows)
                Line("    call boot_app_content_restore_active");
            foreach (ApplicationView view in applicationViews.Where(view => !view.IsManagedWindow))
            {
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {view.DrawNextLabel}");
                Format($"    call {view.PaintLabel}");
                Line("    jmp boot_shell_draw_taskbar");
                Format($"{view.DrawNextLabel}:");
            }
            Line("    jmp .Lapplication_painters_end");
            foreach (ApplicationView view in applicationViews)
            {
                Format($"{view.PaintLabel}:");
                Widget window = view.Screen.Window;
                if (view.IsWorkspace)
                {
                    DrawApplicationWorkspaceBackground(window.Background ?? WindowColor);
                    window = window with { Background = null };
                }
                (string? x, string? y) = AnchorOrigin(view.Anchor);
                SetOrigin(x, y);
                drawingApplication = view;
                bool preserveFocus = view.IsManagedWindow && view.Screen.HasTextBox;
                if (preserveFocus)
                    Format($"    pushl {Address("boot_gui_edit_focused")}");
                if (view.HasDocumentTabs)
                    EmitPinContext(view.DocumentContextLabel);
                else if (preserveFocus)
                {
                    Line("    call boot_gui_edit_get_context");
                    Line("    pushl %eax");
                    Format($"    movl ${Address(view.EditStateLabel)}, %eax");
                    Line("    call boot_gui_edit_use_context");
                }
                if (preserveFocus)
                {
                    Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                    Format($"    je {view.PaintLabel}_content");
                    Format($"    movl $0, {Address("boot_gui_edit_focused")}");
                    Format($"{view.PaintLabel}_content:");
                }
                if (view.IsForm)
                    DrawApplicationForm(view);
                else
                    DrawWidget(window, view.Bounds.X, view.Bounds.Y);
                if (view.HasManagedTabs)
                {
                    Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                    Format($"    jne {view.PaintLabel}_done");
                    if (view.HasFileDialogs)
                    {
                        string picker = DocumentPickerLabel(view, "draw_picker");
                        string done = DocumentPickerLabel(view, "draw_dialog_done");
                        Format($"    cmpl $0, {Address("boot_file_picker_mode")}");
                        Format($"    jne {picker}");
                        DrawManagedTabModal(view);
                        DrawEditorOverlays(view);
                        Format($"    jmp {done}");
                        Line($"{picker}:");
                        DrawFileDialog(view);
                        Line($"{done}:");
                    }
                    else
                        DrawManagedTabModal(view);
                    Format($"{view.PaintLabel}_done:");
                }
                if (view.HasDocumentTabs || preserveFocus)
                    EmitUnpinContext();
                if (preserveFocus)
                    Format($"    popl {Address("boot_gui_edit_focused")}");
                drawingApplication = null;
                Line("    ret");
            }
            Line(".Lapplication_painters_end:");
        }

        private void DrawApplicationWorkspaceBackground(int color)
        {
            SetOrigin(null, null);
            Push(color);
            Format($"    movl {Address("boot_gui_height")}, %eax");
            Format($"    subl ${applicationTaskbarHeight}, %eax");
            Line("    pushl %eax");
            DrawScreenWidth(y: 0);
        }

        private void DrawApplicationClose(Bounds close)
        {
            Format($"    cmpl $0, {Address("boot_application_active")}");
            Line("    je boot_shell_draw_menu");
            EmitActiveApplicationFormJump("boot_shell_draw_menu");
            DrawRectangle(close.X, close.Y, close.Width, close.Height, ButtonColor);
            DrawSystemIcon(close, "action-cancel");
        }

        private void EmitApplicationHitTests(Bounds close)
        {
            if (HasWindowManager)
                EmitManagedWindowHitTest();
            if (applicationViews.Count == 0)
            {
                Line("boot_application_done:");
                return;
            }
            Format($"    cmpl $0, {Address("boot_application_active")}");
            Line("    je boot_application_done");
            EmitActiveApplicationFormJump("boot_application_test_buttons");
            EmitHitTest(close, "boot_application_test_buttons", ScreenAnchor.BottomRight);
            Line("    call boot_application_close");
            Line("    jmp boot_view_press_complete");
            Line("boot_application_test_buttons:");
            foreach (ApplicationView view in applicationViews)
            {
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {view.TestNextLabel}");
                EmitApplicationFormHitTests(view);
                if (view.IsManagedWindow)
                {
                    Line("    call boot_app_content_press");
                    Line("    testl %eax, %eax");
                    Line("    jnz boot_view_press_complete");
                    EmitLoadWindowPointer();
                    Line("    call boot_app_content_contains_pointer");
                    Line("    testl %ecx, %ecx");
                    Line("    jz boot_view_press_complete");
                }
                if (view.HasDocumentTabs)
                    EmitTabbedHitTests(view);
                else if (view.InputField is { } field)
                    EmitEditFieldHitTest(field.Bounds, view.FieldHitLabel, view.RedrawFieldLabel, view.Anchor);
                EmitInstalledAppsInput(view);
                EmitWifiNetworksInput(view);
                EmitBrowserInput(view);
                EmitFileExplorerInput(view);
                EmitPixelCanvasHit(view);
                foreach ((ButtonTarget button, int index) in ButtonHitOrder(view.Buttons).Select((button, index) => (button, index)))
                {
                    string next = FormattableString.Invariant($"boot_application_next_button_{view.Id}_{index}");
                    EmitButtonHitTest(button, next, view.Anchor);
                    EmitApplicationSubmit(view, button);
                    Format($"{next}:");
                }
                Line("    jmp boot_view_press_complete");
                Format($"{view.TestNextLabel}:");
            }
            Line("boot_application_done:");
        }

        private void EmitApplicationSubmit(ApplicationView view, ButtonTarget button)
        {
            if (button.EditorCommand != VisualEditorCommand.None)
            {
                RunEditorCommand(view, button.EditorCommand, "boot_view_press_complete");
                return;
            }
            if (button.OpenLayout is { } route)
            {
                EmitOpenApplicationRoute(route, nested: true);
                return;
            }
            if (button.FileDialog != VisualFileDialog.None)
            {
                EmitFileDialogButton(view, button);
                return;
            }
            if (view.HasManagedTabs && string.Equals(button.Handler, view.ManagedSaveDocument, StringComparison.Ordinal))
            {
                Format($"    call {view.ManagedSaveCurrentLabel}");
                Line("    jmp boot_view_press_complete");
                return;
            }

            (string handler, int arity) = handlerLabel(button.Handler!, view.HasDocumentTabs);
            string valueTag = view.Screen.HasTextBox ? "BOOT_TEXT" : "BOOT_INT";
            bool password = view.InputField?.Field.Password == true;
            if (view.HasDocumentTabs)
                EmitTabbedSubmit(view, handler, arity);
            else
            {
                if (view.Screen.HasTextBox)
                    EmitSubmitInputArgument(password);
                else
                    Format($"    pushl {Address(view.CounterLabel)}");
                Format($"    pushl ${valueTag}");
                Format($"    call {handler}");
                Line("    addl $8, %esp");
                if (password)
                    EmitPasswordSubmitCleanup(view.RedrawFieldLabel);
            }
            if (button.ResultTargetInput)
            {
                if (view.InputField is not { } field)
                    throw new NativeCompilationException($"{view.Screen.Route}: ResultTarget=Input requires a TextBox.");
                Line("    cmpl $BOOT_NULL, %edx");
                Line("    je boot_view_press_complete");
                Line("    cmpl $BOOT_TEXT, %edx");
                Line("    jne boot_application_invalid_text");
                if (view.HasDocumentTabs)
                    EmitPinDocumentValue(view);
                Format($"    movl ${(field.Field.Multiline ? 1 : 0)}, %edx");
                Line("    call boot_gui_edit_load_document");
                if (view.HasDocumentTabs)
                {
                    EmitClearDocumentFeedback(view);
                    EmitRestoreSelectedContext(view);
                }
                if (view.HasManagedTabs)
                    Format($"    call {view.ManagedMarkCleanLabel}");
                Format($"    call {view.RedrawFieldLabel}");
                Serial("boot_application_input_loaded_text", ApplicationInputLoadedMessage);
                Line("    jmp boot_view_press_complete");
                return;
            }

            Format($"    cmpl ${valueTag}, %edx");
            Line(view.Screen.HasTextBox ? "    jne boot_application_invalid_text" : "    jne boot_application_invalid_result");
            if (view.HasDocumentTabs)
                EmitPinDocumentValue(view);
            Format($"    call boot_application_save_{view.Id.ToString(CultureInfo.InvariantCulture)}");
            EmitPixelCanvasRefresh(view);
            if (contextDesktop?.HasDesktopFiles == true && FindBuiltInView("namizje-novo.arcticui") == view &&
                button.Handler is "NovaNamiznaMapa" or "NovNamizniDokument")
            {
                EmitDesktopFilesRefresh();
            }
            Serial("boot_application_result_text", ApplicationResultMessage);
            if (view.Screen.HasTextBox)
            {
                if (!password)
                    EmitSerialEditResult();
            }
            else
            {
                Format($"    movl {Address(view.CounterLabel)}, %eax");
                Line("    call boot_write_int");
            }
            Line("    movb $10, %al");
            Line("    call boot_write_byte");
            if (view.HasDocumentTabs)
                EmitRestoreSelectedContext(view);
            Line("    jmp boot_view_press_complete");
        }

        private void EmitApplicationKeys()
        {
            foreach (ApplicationView view in applicationViews)
            {
                if (view.InputField is not { } field)
                    continue;

                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {view.NextKeyLabel}");
                EmitBrowserKeys(view);
                EmitEditorShortcuts(view);
                if (view.HasDocumentTabs)
                    EmitTabbedPathKeys(view);
                bool clearFeedback = view.HasDocumentTabs && HasDocumentFeedback(view);
                bool trackEdit = clearFeedback || view.HasManagedTabs;
                string revision = field.Field.Multiline ? "boot_gui_document_revision" : "boot_gui_edit_input";
                if (trackEdit)
                    Format($"    pushl {Address(revision)}");
                Line("    movl %edx, %eax");
                Line(field.Field.Multiline ? "    call boot_gui_edit_key_multiline" : "    call boot_gui_edit_key");
                if (trackEdit)
                    Line("    popl %ecx");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_key_complete");
                if (trackEdit)
                {
                    string redraw = TabControlLabel(view, 0, "redraw_after_document_key");
                    Format($"    cmpl {Address(revision)}, %ecx");
                    Format($"    je {redraw}");
                    // The document revision includes edits that retain its byte length.
                    if (view.HasManagedTabs)
                        Format($"    call {view.ManagedMarkDirtyLabel}");
                    if (clearFeedback)
                        EmitClearDocumentFeedback(view);
                    Line($"{redraw}:");
                }
                EmitEditorDocumentRedraw(view, field);
                Line("    jmp boot_view_key_complete");
                Format($"{view.NextKeyLabel}:");
            }
        }

        private static bool HasDocumentFeedback(ApplicationView view) =>
            view.BoundCaptions.Count != 0 && (view.HasManagedTabs || view.Buttons.Any(button => !button.ResultTargetInput));

        private void EmitClearDocumentFeedback(ApplicationView view)
        {
            if (!HasDocumentFeedback(view))
                return;
            Format($"    movl ${Address("boot_application_empty_text")}, %eax");
            Format($"    call boot_application_save_{view.Id}");
        }

        private void EmitEditContext(string? label)
        {
            if (label is not null)
                Format($"    movl ${Address(label)}, %eax");
            else
                Line("    xorl %eax, %eax");
            Line("    call boot_gui_edit_select_context");
        }

        private void EmitApplicationActions(Bounds close)
        {
            ApplicationView[] workspaces = applicationViews.Where(view => view.IsWorkspace).ToArray();
            bool trackPrevious = workspaces.Length != 0 || HasApplicationForms;
            foreach (ApplicationView view in applicationViews)
            {
                Format($"{view.OpenLabel}:");
                if (!view.IsManagedWindow)
                    ClearApplicationNavigation();
                if (HasApplicationNavigation)
                    Format($"{view.NavigateLabel}:");
                if (view.IsManagedWindow)
                {
                    Format($"    movl ${view.Id}, %eax");
                    Line("    call boot_app_window_is_open");
                    Line("    testl %eax, %eax");
                    if (view.WifiNetworksBounds is null)
                        Format($"    jnz {view.NavigateLabel}_restore");
                    else
                    {
                        string scan = $"{view.NavigateLabel}_wifi_scan";
                        Format($"    jz {scan}");
                        // The terminal can enable the radio while this window is in the background.
                        // Keep a populated list so returning to the window preserves its selection.
                        Line("    call boot_wifi_count");
                        Line("    testl %eax, %eax");
                        Format($"    jnz {view.NavigateLabel}_restore");
                        Format($"{scan}:");
                    }
                }
                if (view.FileExplorerBounds is not null)
                {
                    string ready = $"{view.OpenLabel}_explorer_ready";
                    if (view.IsForm)
                    {
                        Format($"    cmpl $0, {Address(view.FormMinimizedLabel)}");
                        Format($"    jne {ready}");
                    }
                    if (view.FileExplorerSearchBounds is not null)
                        EmitExplorerSearchBlur();
                    Line("    call boot_file_explorer_reset");
                    Format($"    movl $0, {Address("boot_file_explorer_reported_path")}");
                    Line("    call boot_file_explorer_report_directory");
                    if (view.IsForm)
                        Format($"{ready}:");
                }
                if (view.InstalledAppsBounds is not null)
                    Line("    call boot_installed_apps_view_reset");
                if (view.WifiNetworksBounds is not null)
                    Line("    call boot_wifi_scan");
                if (view.IsManagedWindow)
                    Format($"{view.NavigateLabel}_restore:");
                EmitBrowserControlReport(view);
                EmitApplicationFormOpening(view);
                Format($"{view.TaskbarResumeLabel}:");
                if (hasTerminal)
                    Format($"    pushl {Address("boot_shell_settings_open")}");
                if (trackPrevious)
                    Format($"    pushl {Address("boot_application_active")}");
                if (view.IsManagedWindow)
                {
                    Line("    call boot_application_record_unmanaged_parent");
                    EmitManagedWindowShow(view);
                }
                else if (HasWindowManager)
                {
                    Format($"    movl ${view.Id}, %eax");
                    Line("    call boot_application_focus_window");
                }
                if (!HasManagedTerminal)
                    Format($"    movl $0, {Address("boot_shell_settings_open")}");
                if (!HasWindowManager)
                {
                    Format($"    movl ${view.Id}, {Address("boot_application_active")}");
                    if (view.HasDocumentTabs)
                    {
                        Format($"    call {view.SelectedContextLabel}");
                        Line("    call boot_gui_edit_select_context");
                    }
                    else if (HasApplicationTextInput)
                        EmitEditContext(view.Screen.HasTextBox ? view.EditStateLabel : null);
                }
                if (!HasApplicationTextInput && hasTextBox)
                    Format($"    movl $0, {Address("boot_gui_edit_focused")}");
                Line("    call boot_shell_hide_menu");
                if (trackPrevious)
                    Line("    popl %eax");
                if (hasTerminal)
                {
                    Line("    popl %edx");
                    Line("    testl %edx, %edx");
                    Format($"    je {view.OpenLabel}_repaint");
                    Line("    call boot_view_redraw_scene");
                    Format($"    jmp {view.OpenLabel}_ready");
                    Format($"{view.OpenLabel}_repaint:");
                }
                Line("    call boot_application_repaint");
                if (hasTerminal)
                    Format($"{view.OpenLabel}_ready:");
                Serial(view.MessageLabel, view.Message);
                Line("    jmp boot_view_press_complete");

                if (view.HasManagedTabs || view.Buttons.Any(button => button.OpenLayout is null && !button.ResultTargetInput))
                    EmitApplicationResult(view);
                if (view.HasDocumentTabs)
                    EmitApplicationTabActions(view);
                else if (view.InputField is { } field)
                {
                    EmitFieldPainter(field, view.DrawFieldLabel);
                    EmitRedrawField(field, view.RedrawFieldLabel, view.DrawFieldLabel, view.Anchor);
                }
                if (view.HasFileDialogs)
                {
                    EmitFileDialogActions(view);
                    EmitDocumentFileDialogActions(view);
                }
                if (view.HasEditorCommands)
                    EmitEditorCommandDispatch(view);
                EmitFileExplorerActions(view);
                EmitBrowserActions(view);
            }

            Line("boot_application_invalid_result:");
            Serial("boot_application_invalid_result_text", ApplicationInvalidCounterResult);
            Line("    jmp boot_view_press_complete");
            if (HasApplicationTextInput)
            {
                Line("boot_application_invalid_text:");
                Serial("boot_application_invalid_text_message", ApplicationInvalidTextResult);
                Line("    jmp boot_view_press_complete");
            }

            Line("boot_application_close:");
            Format($"    cmpl $0, {Address("boot_application_active")}");
            Line("    je boot_application_close_done");
            ResetActiveEditorOverlays();
            EmitClosingApplicationForm();
            foreach (ApplicationView view in applicationViews.Where(view => view.InputField?.Field.Password == true))
            {
                string next = $"boot_application_skip_reset_password_{view.Id}";
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Format($"    movl ${Address(view.EditStateLabel)}, %eax");
                Line("    call boot_gui_edit_reset_context");
                Format($"{next}:");
            }
            if (HasManagedWindows)
            {
                Format($"    movl {Address("boot_application_active")}, %eax");
                Line("    call boot_app_window_close");
            }
            Line("    call boot_application_leave");
            Serial("boot_application_close_text", ApplicationClosedMessage);
            Line("boot_application_close_done:");
            Line("    ret");

            Line("boot_application_leave:");
            if (trackPrevious)
                Format($"    pushl {Address("boot_application_active")}");
            if (HasManagedWindows)
            {
                foreach (ApplicationView view in applicationViews.Where(view => view.IsManagedWindow))
                {
                    Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                    Line("    je .Lapplication_leave_window");
                }
                Line("    jmp .Lapplication_leave_parent");
                Line(".Lapplication_leave_window:");
                Format($"    movl {Address("boot_application_active")}, %eax");
                Line("    call boot_taskbar_remove_parent");
                Line("    call boot_app_window_top");
                Line("    testl %eax, %eax");
                Line("    jz .Lapplication_leave_parent");
                Line("    call boot_application_focus_window");
                Line("    jmp .Lapplication_leave_repaint");
                Line(".Lapplication_leave_parent:");
            }
            if (HasApplicationNavigation)
                Line("    call boot_application_restore_parent");
            else
            {
                Format($"    movl $0, {Address("boot_application_active")}");
                if (HasApplicationTextInput)
                    EmitEditContext(hasTextBox ? MainEditStateLabel : null);
            }
            if (HasManagedWindows)
                Line(".Lapplication_leave_repaint:");
            if (trackPrevious)
                Line("    popl %eax");
            Line("    jmp boot_application_repaint");

            Line("boot_application_repaint:");
            if (hasTerminal)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne boot_view_redraw_scene");
            }
            foreach (ApplicationView workspace in workspaces)
            {
                // Replacing a physical workspace changes pixels beyond the centered reference layout.
                Format($"    cmpl ${workspace.Id}, %eax");
                Line("    je boot_view_redraw_scene");
                Format($"    cmpl ${workspace.Id}, {Address("boot_application_active")}");
                Line("    je boot_view_redraw_scene");
            }
            EmitApplicationFormRepaintDispatch();
            if (form is not null)
            {
                Format($"    cmpl $0, {Address("boot_form_maximized")}");
                Line("    jne boot_view_redraw_scene");
            }
            EmitRegionUpdate(applicationWorkspace!);
            EmitRegionUpdate(close, anchor: ScreenAnchor.BottomRight);
            EmitTaskbarApplicationUpdate();
            Line("    ret");
            EmitApplicationNavigationActions();
            EmitApplicationFormActions();
            if (applicationViews.Any(view => view.HasManagedTabs))
                EmitManagedTabSharedActions();
        }

        private void EmitApplicationResult(ApplicationView view)
        {
            string id = view.Id.ToString(CultureInfo.InvariantCulture);
            string done = $"boot_application_saved_{id}";
            Line($"boot_application_save_{id}:");
            if (view.Screen.HasTextBox)
            {
                Line("    call boot_gui_edit_save");
                if (view.BoundCaptions.Count != 0)
                    Line("    testl %eax, %eax");
            }
            else
            {
                if (view.BoundCaptions.Count != 0 || view.ConstraintCaptions.Count != 0)
                    Format($"    cmpl %eax, {Address(view.CounterLabel)}");
                Format($"    movl %eax, {Address(view.CounterLabel)}");
            }
            if (view.BoundCaptions.Count != 0 || view.ConstraintCaptions.Count != 0)
            {
                Line($"    je {done}");
                Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
                Line($"    jne {done}");
                foreach (Bounds bounds in view.BoundCaptions)
                    EmitRegionUpdate(bounds, anchor: view.Anchor);
                EmitConstraintCaptionUpdates(view.ConstraintCaptions);
                Line($"{done}:");
            }
            Line("    ret");
        }

        private void EmitApplicationData()
        {
            Line(".balign 4");
            Line("boot_application_active:");
            Line("    .long 0");
            EmitApplicationNavigationData();
            EmitApplicationFormData();
            foreach (ApplicationView view in applicationViews)
            {
                if (view.HasDocumentTabs)
                    EmitApplicationTabsData(view);
                else if (view.Screen.HasTextBox)
                    EmitApplicationEditState(view.EditStateLabel);
                else
                {
                    Format($"{view.CounterLabel}:");
                    Line("    .long 0");
                }
                if (view.HasFileDialogs)
                    EmitDocumentFileDialogData(view);
            }
            if (HasApplicationTextInput)
            {
                if (hasTextBox)
                    EmitApplicationEditState(MainEditStateLabel);
                EmitText("boot_application_invalid_text_message", ApplicationInvalidTextResult);
            }
            if (applicationViews.Any(view => view.HasDocumentTabs))
            {
                EmitText("boot_application_tab_message", "GUI document tab: ");
                Line(".balign 4");
                Line("boot_application_empty_text:");
                Line("    .long 0");
            }
            if (applicationViews.Any(view => view.HasManagedTabs))
                EmitManagedTabSharedData();
            EmitFileDialogData();
            if (applicationViews.Any(view => view.HasFileDialogs))
                EmitText("boot_application_file_picker_opened_text", "GUI file picker opened: ");
            foreach (ApplicationView view in applicationViews)
                EmitText(view.MessageLabel, view.Message);
            if (applicationViews.Any(view => view.HasFileDialogs || view.Buttons.Any(button => button.ResultTargetInput)))
                EmitText("boot_application_input_loaded_text", ApplicationInputLoadedMessage);
            EmitText("boot_application_close_text", ApplicationClosedMessage);
            EmitText("boot_application_result_text", ApplicationResultMessage);
            EmitText("boot_application_invalid_result_text", ApplicationInvalidCounterResult);
        }

        private void EmitApplicationEditState(string label)
        {
            Format($"{label}:");
            Line("    .zero GUI_EDIT_STATE_SIZE");
        }
    }
}
