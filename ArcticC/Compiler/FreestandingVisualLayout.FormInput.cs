namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const string FormMinimizedMessage = "GUI form minimized\n";
    private const string FormMaximizedMessage = "GUI form maximized\n";
    private const string FormRestoredMessage = "GUI form restored\n";
    private const string FormClosedMessage = "GUI form closed\n";

    private sealed partial class AssemblyOutput
    {
        private void EmitFormHitTests(FormControls controls, Bounds taskbarEntry)
        {
            Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
            Line("    jne boot_form_test_visible");
            if (shell is not null)
            {
                Format($"    cmpl $0, {Address("boot_form_minimized")}");
                Line("    je boot_view_press_complete");
            }
            EmitHitTest(taskbarEntry, "boot_view_press_complete", ScreenAnchor.BottomRight);
            Line("    jmp boot_form_open_from_taskbar");

            Line("boot_form_test_visible:");
            Format($"    cmpl $0, {Address("boot_form_maximized")}");
            Line("    jne boot_form_test_maximized");
            EmitTitlebarHitTests(controls.Minimize, controls.Maximize, controls.Close, ScreenAnchor.Center, "normal");
            Line("boot_form_test_maximized:");
            EmitTitlebarHitTests(controls.MaxMinimize, controls.MaxRestore, controls.MaxClose, ScreenAnchor.TopRight, "maximized");
            Line("boot_form_test_content:");
        }

        private void EmitTitlebarHitTests(Bounds minimize, Bounds maximize, Bounds close, ScreenAnchor anchor, string state)
        {
            string testMaximize = $"boot_form_{state}_test_maximize";
            string testClose = $"boot_form_{state}_test_close";
            EmitHitTest(minimize, testMaximize, anchor);
            Line("    jmp boot_form_minimize");
            Line($"{testMaximize}:");
            EmitHitTest(maximize, testClose, anchor);
            Line("    jmp boot_form_toggle_maximize");
            Line($"{testClose}:");
            EmitHitTest(close, "boot_form_test_content", anchor);
            Line("    jmp boot_form_close_pressed");
        }

        private void EmitFormActions(FormControls controls, Bounds taskbarEntry)
        {
            Line("boot_form_minimize:");
            EmitAction(controls.Design?.OnMinimize, "boot_view_press_complete");
            Format($"    movl $0, {Address("boot_shell_settings_open")}");
            Format($"    movl $1, {Address("boot_form_minimized")}");
            Line("    call boot_form_repaint");
            Serial("boot_form_minimized_message", FormMinimizedMessage);
            Line("    jmp boot_view_press_complete");

            Line("boot_form_toggle_maximize:");
            if (controls.Design?.OnMaximize is not null || controls.Design?.OnRestore is not null)
            {
                Format($"    cmpl $0, {Address("boot_form_maximized")}");
                Line("    jne boot_form_before_restore");
                EmitAction(controls.Design?.OnMaximize, "boot_view_press_complete");
                Line("    jmp boot_form_apply_size");
                Line("boot_form_before_restore:");
                EmitAction(controls.Design?.OnRestore, "boot_view_press_complete");
                Line("boot_form_apply_size:");
            }
            Format($"    xorl $1, {Address("boot_form_maximized")}");
            Line("    call boot_form_redraw_screen");
            Format($"    cmpl $0, {Address("boot_form_maximized")}");
            Line("    je boot_form_restored");
            Serial("boot_form_maximized_message", FormMaximizedMessage);
            Line("    jmp boot_view_press_complete");

            Line("boot_form_open_from_taskbar:");
            if (controls.Design?.OnRestore is { } restore)
            {
                Format($"    cmpl $0, {Address("boot_form_minimized")}");
                Line("    je boot_form_open");
                EmitAction(restore, "boot_view_press_complete");
                Line("boot_form_open:");
            }
            Format($"    movl $1, {Address("boot_shell_settings_open")}");
            Format($"    movl $0, {Address("boot_form_minimized")}");
            Line("    call boot_form_repaint");
            Line("boot_form_restored:");
            Serial("boot_form_restored_message", FormRestoredMessage);
            Line("    jmp boot_view_press_complete");

            Line("boot_form_close_pressed:");
            Line("    call boot_form_close_window");
            Line("    jmp boot_view_press_complete");

            Line("boot_form_close_window:");
            EmitAction(controls.Design?.OnClose, "boot_form_close_done");
            if (inputField?.Field.Password == true)
                Line("    call boot_gui_edit_clear_password");
            Format($"    movl $0, {Address("boot_shell_settings_open")}");
            Format($"    movl $0, {Address("boot_form_minimized")}");
            if (hasTextBox)
                Format($"    movl $0, {Address("boot_gui_edit_focused")}");
            Line("    call boot_form_repaint");
            Format($"    movl $0, {Address("boot_form_maximized")}");
            Serial("boot_form_closed_message", FormClosedMessage);
            if (shell is not null)
                Serial("boot_shell_close_message", SettingsClosedMessage);
            Line("boot_form_close_done:");
            Line("    ret");

            Line("boot_form_repaint:");
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    jne boot_view_paint_display");
            Format($"    cmpl $0, {Address("boot_form_maximized")}");
            Line("    jne boot_view_redraw_scene");
            EmitRegionUpdate(controls.Normal);
            EmitRegionUpdate(taskbarEntry, anchor: ScreenAnchor.BottomRight);
            Line("    ret");

            Line("boot_form_redraw_screen:");
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    jne boot_view_paint_display");
            Line("    jmp boot_view_redraw_scene");
        }
    }
}
