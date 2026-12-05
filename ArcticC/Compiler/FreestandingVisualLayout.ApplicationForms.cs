namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal bool IsForm => Screen.Window.IsForm;
        internal string FormMaximizedLabel => Label("form_maximized", Id);
        internal string FormMinimizedLabel => Label("form_minimized", Id);
        internal string FormMinimizeLabel => Label("form_minimize", Id);
        internal string FormToggleMaximizeLabel => Label("form_toggle_maximize", Id);
        internal string FormSetFullModeLabel => Label("form_set_full_mode", Id);
        internal string FormCloseLabel => Label("form_close", Id);
    }

    private sealed partial class AssemblyOutput
    {
        private static readonly Bounds MaximizedApplicationFormTitle = new(0, 0, ScreenWidth, FormHeaderHeight);

        private void DrawApplicationForm(ApplicationView view)
        {
            Widget window = view.Screen.Window;
            Bounds normal = view.Bounds;
            (Bounds minimize, Bounds maximize, Bounds close) = FormTitleButtons(normal);
            (Bounds maxMinimize, Bounds maxRestore, Bounds maxClose) = FormTitleButtons(MaximizedApplicationFormTitle);
            FormColors colors = ReadFormColors(window.Design);
            int background = window.Background ?? WindowColor;
            bool explorer = ContainsLegacyFileExplorer(window);
            string drawNormal = ApplicationFormLabel(view, "draw_normal");
            string drawContent = ApplicationFormLabel(view, "draw_content");

            Format($"    cmpl $0, {Address(view.FormMaximizedLabel)}");
            Format($"    je {drawNormal}");
            DrawApplicationWorkspaceBackground(background);
            DrawScreenStrip(0, FormHeaderHeight, colors.TitleBarBackground);
            if (explorer)
                DrawExplorerTitleTabs(view, MaximizedApplicationFormTitle, colors, "maximized", "boot_gui_width");
            else
                DrawFormTitle(window, MaximizedApplicationFormTitle, maxMinimize, colors.TitleBarForeground);
            SetOrigin("boot_gui_extra_x", null);
            DrawFormTitleButtons(maxMinimize, maxRestore, maxClose, colors, maximized: true);
            Format($"    jmp {drawContent}");

            Format($"{drawNormal}:");
            ScreenAnchor normalAnchor = view.IsManagedWindow ? ScreenAnchor.Application : view.Anchor;
            DrawNormalFormChrome(window, normal, colors, background, normalAnchor, (minimize, maximize, close),
                showTitle: !explorer);
            if (explorer)
            {
                (string? x, string? y) = AnchorOrigin(normalAnchor);
                SetOrigin(x, y);
                DrawExplorerTitleTabs(view, normal, colors, "normal", view.IsManagedWindow ? ApplicationWindowWidth : null);
            }

            // Authored widgets keep the same reference bounds and edit targets.
            Format($"{drawContent}:");
            if (view.IsManagedWindow)
                EmitBeginApplicationContent(view);
            else
            {
                (string? x, string? y) = AnchorOrigin(view.Anchor);
                SetOrigin(x, y);
            }
            DrawWidget(window with { Height = window.Height - FormHeaderHeight, Background = null, Caption = null },
                normal.X, normal.Y + FormHeaderHeight);
            if (view.IsManagedWindow)
                EmitEndApplicationContent(view);
        }

        private void EmitApplicationFormHitTests(ApplicationView view)
        {
            if (!view.IsForm)
                return;

            string testMaximized = ApplicationFormLabel(view, "test_maximized");
            string testContent = ApplicationFormLabel(view, "test_content");
            Format($"    cmpl $0, {Address(view.FormMaximizedLabel)}");
            Format($"    jne {testMaximized}");
            EmitChromeHits(view.Bounds, view.IsManagedWindow ? ScreenAnchor.ApplicationRight : view.Anchor,
                "normal", canDrag: view.IsManagedWindow);
            Format($"{testMaximized}:");
            EmitChromeHits(MaximizedApplicationFormTitle, ScreenAnchor.TopRight, "maximized", canDrag: view.IsManagedWindow);
            Format($"{testContent}:");

            void EmitChromeHits(Bounds bounds, ScreenAnchor anchor, string state, bool canDrag = false)
            {
                (Bounds minimize, Bounds maximize, Bounds close) = FormTitleButtons(bounds);
                string testMaximize = ApplicationFormLabel(view, $"{state}_test_maximize");
                string testClose = ApplicationFormLabel(view, $"{state}_test_close");
                bool explorer = view.FileExplorerLayout is { IsComposed: false };
                string testTitle = canDrag || explorer ? ApplicationFormLabel(view, $"{state}_test_title") : testContent;
                EmitHitTest(minimize, testMaximize, anchor);
                Format($"    jmp {view.FormMinimizeLabel}");
                Format($"{testMaximize}:");
                EmitHitTest(maximize, testClose, anchor);
                Format($"    jmp {view.FormToggleMaximizeLabel}");
                Format($"{testClose}:");
                EmitHitTest(close, testTitle, anchor);
                Format($"    jmp {view.FormCloseLabel}");
                if (canDrag || explorer)
                    Line($"{testTitle}:");
                if (explorer)
                {
                    bool maximized = anchor == ScreenAnchor.TopRight;
                    EmitExplorerTitleTabClicks(view, bounds, maximized ? ScreenAnchor.TopLeft :
                        view.IsManagedWindow ? ScreenAnchor.Application : view.Anchor, state,
                        maximized ? "boot_gui_width" : view.IsManagedWindow ? ApplicationWindowWidth : null);
                }
                if (canDrag)
                {
                    if (anchor == ScreenAnchor.TopRight)
                        EmitMaximizedFormTitleHitTest(testContent);
                    else
                        EmitResizableFormTitleHitTest(bounds, testContent);
                    Format($"    movl ${view.Id}, %eax");
                    Line("    call boot_app_window_drag_start");
                    Line("    jmp boot_view_press_complete");
                }
                else if (explorer)
                    Format($"    jmp {testContent}");
            }
        }

        private void EmitMaximizedFormTitleHitTest(string ifOutside)
        {
            Format($"    cmpl {Address("boot_gui_width")}, %eax");
            Format($"    jae {ifOutside}");
            Format($"    cmpl ${FormHeaderHeight}, %edx");
            Format($"    jae {ifOutside}");
        }

        private static string ApplicationFormLabel(ApplicationView view, string action) =>
            FormattableString.Invariant($"boot_application_form_{action}_{view.Id}");
    }
}
