namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private Bounds? managedTerminalBounds;
        private int existingWindowCount;
        private bool HasManagedTerminal => managedTerminalBounds is not null;
        private bool HasWindowManager => HasManagedWindows || HasManagedTerminal;
        private int TerminalWindowId => applicationViews.Count + 1;

        private void EmitManagedWindowHitTest()
        {
            if (!HasManagedTerminal)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne .Lwindow_hit_ready");
            }
            foreach (ApplicationView view in applicationViews.Where(view => !view.IsManagedWindow))
            {
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Line("    je .Lwindow_hit_ready");
            }
            Line("    call boot_app_window_at");
            Line("    testl %eax, %eax");
            Line("    jz .Lwindow_hit_desktop");
            Format($"    cmpl {Address("boot_application_focused_window")}, %eax");
            Line("    je .Lwindow_hit_dispatch");
            Line("    call boot_app_window_show");
            Line("    call boot_application_focus_window");
            Line("    pushl %eax");
            Line("    call boot_view_redraw_scene");
            Line("    popl %eax");
            Line(".Lwindow_hit_dispatch:");
            Line("    pushl %eax");
            Line("    call boot_app_window_resize_start");
            Line("    testl %eax, %eax");
            Line("    popl %eax");
            Line("    jnz boot_view_press_complete");
            if (HasManagedTerminal)
            {
                Format($"    cmpl ${TerminalWindowId}, %eax");
                Line("    je .Lwindow_hit_terminal");
                Format($"    jb .Lwindow_hit_reload_pointer");
                Line("    call boot_process_window_view_press_one");
                Line("    jmp boot_view_press_complete");
                Line(".Lwindow_hit_terminal:");
                EmitLoadWindowPointer();
                Format($"    jmp {ManagedTerminalPress}");
            }
            Line("    jmp .Lwindow_hit_reload_pointer");
            Line(".Lwindow_hit_desktop:");
            EmitLoadWindowPointer();
            Line("    jmp boot_application_done");
            Line(".Lwindow_hit_reload_pointer:");
            EmitLoadWindowPointer();
            Line(".Lwindow_hit_ready:");
        }

        private void EmitLoadWindowPointer()
        {
            Format($"    movl {Address("boot_gui_mouse_x")}, %eax");
            Format($"    movl {Address("boot_gui_mouse_y")}, %edx");
        }

        private void EmitManagedWindowShow(ApplicationView view)
        {
            if (!view.IsManagedWindow)
                return;
            string existing = view.ViewportLabel + "_existing_" + existingWindowCount++;
            Format($"    movl ${view.Id}, %eax");
            Line("    call boot_app_window_is_open");
            Line("    testl %eax, %eax");
            Format($"    jnz {existing}");
            Format($"    movl $0, {Address(view.ViewportLabel)} + APP_CONTENT_SCROLL_X");
            Format($"    movl $0, {Address(view.ViewportLabel)} + APP_CONTENT_SCROLL_Y");
            Format($"{existing}:");
            if (view.EditorWindowCount > 1)
                Format($"    movl $1, {Address(view.EditorWindowUsedLabel)}");
            Format($"    movl ${view.Id}, %eax");
            Line("    call boot_app_window_show");
            Line("    call boot_application_focus_window");
        }

        private void EmitWindowFullModeActions()
        {
            Line("boot_app_window_set_full_mode:");
            foreach (ApplicationView view in applicationViews.Where(view => view.IsManagedWindow))
            {
                Format($"    cmpl ${view.Id}, %eax");
                Format($"    je {view.FormSetFullModeLabel}");
            }
            if (HasManagedTerminal)
            {
                Format($"    cmpl ${TerminalWindowId}, %eax");
                Format($"    je {ManagedTerminalSetFullMode}");
                Line("    ja boot_process_window_view_set_full_mode");
            }
            Line("    xorl %eax, %eax");
            Line("    ret");
        }

        private void EmitWindowFocusActions()
        {
            Line("boot_application_focus_window:");
            Format($"    movl %eax, {Address("boot_application_focused_window")}");
            Line("    pushl %eax");
            Line("    call boot_app_window_select");
            if (HasManagedTerminal)
            {
                Line("    xorl %ecx, %ecx");
                Format($"    cmpl ${TerminalWindowId}, %eax");
                Line("    sete %cl");
                Format($"    movl %ecx, {Address("boot_shell_settings_open")}");
                Format($"    cmpl ${applicationViews.Count}, %eax");
                Line("    jbe .Lwindow_focus_editor");
                Line("    xorl %eax, %eax");
                Line(".Lwindow_focus_editor:");
            }
            if (HasApplicationNavigation)
                Line("    call boot_application_select_active");
            else
                Format($"    movl %eax, {Address("boot_application_active")}");
            Line("    popl %eax");
            Line("    ret");

            if (!HasManagedTerminal)
                return;

            // A new process normally takes focus. Keep modal dialogs above it.
            Line("boot_application_focus_new_process:");
            foreach (ApplicationView view in applicationViews.Where(view => view.HasManagedTabs))
            {
                Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
                Line("    jne .Lwindow_focus_keep_modal");
            }
            if (applicationViews.Any(view => view.HasFileDialogs))
            {
                Format($"    cmpl $0, {Address(FileDialogModeLabel)}");
                Line("    jne .Lwindow_focus_keep_modal");
            }
            Line("    jmp boot_application_focus_window");
            Line(".Lwindow_focus_keep_modal:");
            Format($"    movl {Address("boot_application_focused_window")}, %eax");
            Line("    testl %eax, %eax");
            Line("    jz .Lwindow_focus_modal_done");
            Line("    call boot_app_window_show");
            Line(".Lwindow_focus_modal_done:");
            Line("    ret");
        }
    }
}
