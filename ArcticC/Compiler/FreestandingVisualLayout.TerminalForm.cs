namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string TerminalFormMinimized = "boot_terminal_form_minimized";
        private const string TerminalFormMaximized = "boot_terminal_form_maximized";
        private const string TerminalFormMinimize = "boot_terminal_form_minimize";
        private const string TerminalFormClose = "boot_terminal_form_close";
        private const string TerminalFormRestore = "boot_terminal_form_restore_text";
        private const string ManagedTerminalPainter = "boot_application_paint_terminal";
        private const string ManagedTerminalPress = "boot_application_press_terminal";
        private const string ManagedTerminalOpen = "boot_application_open_terminal";
        private const string ManagedTerminalSetFullMode = "boot_application_terminal_set_full_mode";
        private const int ManagedTerminalMinimumWidth = 360;
        private const int ManagedTerminalMinimumHeight = 200;
        private FormControls? terminalForm;
        private Bounds? standaloneTerminalEntry;

        private void EmitManagedTerminalPainter(Widget window, int dockHeight)
        {
            Line("    jmp .Lterminal_form_painter_end");
            Format($"{ManagedTerminalPainter}:");
            DrawTerminalForm(window, dockHeight, ScreenAnchor.Application);
            Line("    ret");
            Line(".Lterminal_form_painter_end:");
        }

        private void DrawTerminalForm(Widget window, int dockHeight, ScreenAnchor anchor = ScreenAnchor.Center)
        {
            Bounds normal = WindowBounds(window, ScreenHeight - dockHeight);
            var maximized = new Bounds(0, 0, ScreenWidth, FormHeaderHeight);
            (Bounds minimize, Bounds maximize, Bounds close) = FormTitleButtons(normal);
            (Bounds maxMinimize, Bounds maxRestore, Bounds maxClose) = FormTitleButtons(maximized);
            FormColors colors = ReadFormColors(window.Design);
            terminalForm = new FormControls(normal, minimize, maximize, close, maxMinimize, maxRestore, maxClose, window.Design);

            Format($"    cmpl $0, {Address(TerminalFormMaximized)}");
            Line("    je .Lterminal_form_normal");
            SetOrigin(null, null);
            DrawScreenStrip(0, FormHeaderHeight, colors.TitleBarBackground);
            DrawFormTitle(window, maximized, maxMinimize, colors.TitleBarForeground);
            SetOrigin("boot_gui_extra_x", null);
            DrawFormTitleButtons(maxMinimize, maxRestore, maxClose, colors, maximized: true);
            Format($"    movl $0, {Address("boot_terminal_view_x")}");
            Format($"    movl ${FormHeaderHeight}, {Address("boot_terminal_view_y")}");
            Format($"    movl $0, {Address("boot_terminal_view_width")}");
            Format($"    movl {Address("boot_gui_height")}, %eax");
            Format($"    subl ${dockHeight + FormHeaderHeight}, %eax");
            Format($"    movl %eax, {Address("boot_terminal_view_height")}");
            Line("    jmp .Lterminal_form_console");

            Line(".Lterminal_form_normal:");
            (string? xOrigin, string? yOrigin) = AnchorOrigin(anchor);
            DrawNormalFormChrome(window, normal, colors, window.Background ?? FormChromeColor, anchor, (minimize, maximize, close));

            const int border = 4;
            Format($"    movl {Address(xOrigin!)}, %eax");
            Format($"    addl ${normal.X + border}, %eax");
            Format($"    movl %eax, {Address("boot_terminal_view_x")}");
            Format($"    movl {Address(yOrigin!)}, %eax");
            Format($"    addl ${normal.Y + FormHeaderHeight}, %eax");
            Format($"    movl %eax, {Address("boot_terminal_view_y")}");
            if (anchor == ScreenAnchor.Application)
            {
                Format($"    movl {Address(ApplicationWindowWidth)}, %eax");
                Format($"    subl ${2 * border}, %eax");
                Format($"    movl %eax, {Address("boot_terminal_view_width")}");
                Format($"    movl {Address(ApplicationWindowHeight)}, %eax");
                Format($"    subl ${FormHeaderHeight + border}, %eax");
                Format($"    movl %eax, {Address("boot_terminal_view_height")}");
            }
            else
            {
                Format($"    movl ${normal.Width - 2 * border}, {Address("boot_terminal_view_width")}");
                Format($"    movl ${normal.Height - FormHeaderHeight - border}, {Address("boot_terminal_view_height")}");
            }
            Line(".Lterminal_form_console:");
            Line("    call boot_terminal_draw");
        }

        private void DrawStandaloneTerminalForm(Widget window)
        {
            int dockY = ScreenHeight - FormTaskbarHeight;
            DrawScreenBackground(DesktopColor);
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    je .Lterminal_form_standalone_dock");
            DrawTerminalForm(window, FormTaskbarHeight);
            Line(".Lterminal_form_standalone_dock:");
            SetOrigin(null, "boot_gui_extra_y");
            DrawScreenStrip(dockY, FormTaskbarHeight, PanelColor);
            SetOrigin("boot_gui_extra_x", "boot_gui_extra_y");
            standaloneTerminalEntry = TaskbarEntryBounds(dockY, FormTaskbarHeight);
            DrawRoundedRectangle(standaloneTerminalEntry.X, standaloneTerminalEntry.Y, standaloneTerminalEntry.Width,
                standaloneTerminalEntry.Height, FormControlColor, 5);
            DrawSystemIcon(standaloneTerminalEntry, "terminal");
        }

        private void EmitTerminalFormHitTests()
        {
            if (HasManagedTerminal || terminalForm is not { } controls)
                return;
            if (standaloneTerminalEntry is { } entry)
            {
                EmitHitTest(entry, ".Lterminal_form_test_visible", ScreenAnchor.BottomRight);
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Format($"    jne {TerminalFormMinimize}");
                Line("    jmp boot_terminal_form_open_standalone");
                Line(".Lterminal_form_test_visible:");
            }
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    je .Lterminal_form_hit_done");
            EmitTerminalFormChrome(controls, managed: false);
        }

        private void EmitTerminalFormChrome(FormControls controls, bool managed)
        {
            Format($"    cmpl $0, {Address(TerminalFormMaximized)}");
            Line("    jne .Lterminal_form_hit_maximized");
            EmitChrome(controls.Minimize, controls.Maximize, controls.Close,
                managed ? ScreenAnchor.ApplicationRight : ScreenAnchor.Center, "normal", canDrag: managed);
            Line(".Lterminal_form_hit_maximized:");
            EmitChrome(controls.MaxMinimize, controls.MaxRestore, controls.MaxClose, ScreenAnchor.TopRight, "max", canDrag: managed);
            Line(".Lterminal_form_hit_done:");
            if (managed)
                Line("    jmp boot_view_press_complete");

            void EmitChrome(Bounds minimize, Bounds maximize, Bounds close, ScreenAnchor anchor, string state, bool canDrag = false)
            {
                string next = $".Lterminal_form_test_{state}_maximize";
                string testClose = $".Lterminal_form_test_{state}_close";
                string testDrag = canDrag ? $".Lterminal_form_test_{state}_drag" : ".Lterminal_form_hit_done";
                EmitHitTest(minimize, next, anchor);
                Format($"    jmp {TerminalFormMinimize}");
                Format($"{next}:");
                EmitHitTest(maximize, testClose, anchor);
                Line("    jmp boot_terminal_form_toggle_maximize");
                Format($"{testClose}:");
                EmitHitTest(close, testDrag, anchor);
                Line("    call boot_terminal_form_close");
                Line("    jmp boot_view_press_complete");
                if (canDrag)
                {
                    Format($"{testDrag}:");
                    if (anchor == ScreenAnchor.TopRight)
                        EmitMaximizedFormTitleHitTest(".Lterminal_form_hit_done");
                    else
                        EmitResizableFormTitleHitTest(controls.Normal, ".Lterminal_form_hit_done");
                    Format($"    movl ${TerminalWindowId}, %eax");
                    Line("    call boot_app_window_drag_start");
                    Line("    jmp boot_view_press_complete");
                }
            }
        }

        private void EmitTerminalFormOpening()
        {
            if (terminalForm is not { } controls)
                return;
            Format($"    cmpl $0, {Address(TerminalFormMinimized)}");
            Line("    je .Lterminal_form_fresh_open");
            EmitAction(controls.Design?.OnRestore, "boot_view_press_complete");
            Format($"    movl $0, {Address(TerminalFormMinimized)}");
            Serial(TerminalFormRestore, FormRestoredMessage);
            Line(".Lterminal_form_fresh_open:");
        }

        private void EmitTerminalFormActions()
        {
            if (terminalForm is not { } controls)
                return;

            if (HasManagedTerminal)
            {
                Format($"{ManagedTerminalPress}:");
                EmitTerminalFormChrome(controls, managed: true);

                Format($"{ManagedTerminalOpen}:");
                EmitTerminalFormOpening();
                Format($"    movl $0, {Address("boot_shell_menu_open")}");
                Format($"    movl ${TerminalWindowId}, %eax");
                Line("    call boot_app_window_show");
                Line("    call boot_application_focus_window");
                Line("    call boot_view_redraw_scene");
                Serial("boot_shell_open_message", SettingsOpenedMessage);
                Line("    jmp boot_view_press_complete");
            }

            Format($"{TerminalFormMinimize}:");
            EmitAction(controls.Design?.OnMinimize, "boot_view_press_complete");
            Format($"    movl $1, {Address(TerminalFormMinimized)}");
            if (HasManagedTerminal)
                EmitManagedTerminalFocusAfter("boot_app_window_hide");
            else
            {
                Format($"    movl $0, {Address("boot_shell_settings_open")}");
                if (HasApplicationNavigation)
                    Line("    call boot_application_restore_parent");
            }
            Line("    call boot_view_redraw_scene");
            Serial("boot_terminal_form_minimized_text", FormMinimizedMessage);
            Line("    jmp boot_view_press_complete");

            if (HasManagedTerminal)
            {
                EmitManagedFormFullModeToggle("boot_terminal_form_toggle_maximize", ManagedTerminalSetFullMode,
                    TerminalFormMaximized, "boot_view_redraw_scene");
                EmitManagedFormFullMode(ManagedTerminalSetFullMode, TerminalFormMaximized,
                    controls.Design?.OnMaximize, controls.Design?.OnRestore,
                    "boot_terminal_form_maximized_text", FormMaximizedMessage, TerminalFormRestore, FormRestoredMessage);
            }
            else
            {
                Line("boot_terminal_form_toggle_maximize:");
                Format($"    cmpl $0, {Address(TerminalFormMaximized)}");
                Line("    jne .Lterminal_form_restore_size");
                EmitAction(controls.Design?.OnMaximize, "boot_view_press_complete");
                Format($"    movl $1, {Address(TerminalFormMaximized)}");
                Line("    call boot_view_redraw_scene");
                Serial("boot_terminal_form_maximized_text", FormMaximizedMessage);
                Line("    jmp boot_view_press_complete");
                Line(".Lterminal_form_restore_size:");
                EmitAction(controls.Design?.OnRestore, "boot_view_press_complete");
                Format($"    movl $0, {Address(TerminalFormMaximized)}");
                Line("    call boot_view_redraw_scene");
                Serial(TerminalFormRestore, FormRestoredMessage);
                Line("    jmp boot_view_press_complete");
            }

            Format($"{TerminalFormClose}:");
            EmitAction(controls.Design?.OnClose, ".Lterminal_form_close_done");
            Format($"    movl $0, {Address(TerminalFormMinimized)}");
            Format($"    movl $0, {Address(TerminalFormMaximized)}");
            if (HasManagedTerminal)
            {
                EmitManagedTerminalFocusAfter("boot_app_window_close");
                Line("    call boot_view_redraw_scene");
                Serial("boot_shell_close_message", SettingsClosedMessage);
            }
            else
                Line("    call boot_view_close_terminal_surface");
            Serial("boot_terminal_form_closed_text", FormClosedMessage);
            Line(".Lterminal_form_close_done:");
            Line("    ret");

            if (shell is null)
            {
                Line("boot_view_close_terminal_surface:");
                Format($"    movl $0, {Address("boot_shell_settings_open")}");
                Line("    jmp boot_view_redraw_scene");
                Line("boot_terminal_form_open_standalone:");
                EmitTerminalFormOpening();
                Format($"    movl $1, {Address("boot_shell_settings_open")}");
                Line("    call boot_view_redraw_scene");
                Line("    jmp boot_view_press_complete");
            }
        }

        private void EmitManagedTerminalFocusAfter(string action)
        {
            Format($"    movl ${TerminalWindowId}, %eax");
            Format($"    call {action}");
            Line("    call boot_application_focus_window");
        }

        private void EmitTerminalFormData()
        {
            if (terminalForm is null)
                return;

            Line(".balign 4");
            Format($"{TerminalFormMinimized}: .long 0");
            Format($"{TerminalFormMaximized}: .long 0");
            EmitText("boot_terminal_form_minimized_text", FormMinimizedMessage);
            EmitText("boot_terminal_form_maximized_text", FormMaximizedMessage);
            EmitText(TerminalFormRestore, FormRestoredMessage);
            EmitText("boot_terminal_form_closed_text", FormClosedMessage);
        }
    }
}
