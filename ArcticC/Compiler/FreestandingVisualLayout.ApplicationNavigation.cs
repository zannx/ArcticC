namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ApplicationNavigationDepth = "boot_application_navigation_depth";
        private const string ApplicationNavigationParents = "boot_application_navigation_parents";
        private const int TerminalNavigationParent = -1;
        private bool HasApplicationNavigation => applicationViews.Count != 0;

        private bool IsTerminalRoute(string? route) => route is not null && ApplicationPathComparer.Equals(route, terminalLaunchRoute);

        private void EmitOpenApplicationRoute(string route, bool nested)
        {
            bool terminal = IsTerminalRoute(route);
            if (terminal && HasManagedTerminal)
            {
                Line("    jmp boot_shell_open_settings");
                return;
            }
            applicationByPath.TryGetValue(route, out ApplicationView? application);
            int destination = terminal ? TerminalNavigationParent : application?.Id ??
                throw new NativeCompilationException($"Unknown desktop application route '{route}'.");
            if (nested && application is not { IsManagedWindow: true })
            {
                Format($"    movl ${destination}, %eax");
                Line("    call boot_taskbar_remove_parent");
                Line("    call boot_application_push_parent");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_press_complete");
            }
            if (terminal)
            {
                // The terminal uses the shell surface. Save the launcher in
                // the same history so the close button can reveal it again.
                if (nested)
                {
                    Format($"    movl $0, {Address("boot_application_active")}");
                    if (HasApplicationTextInput)
                        EmitEditContext(hasTextBox ? MainEditStateLabel : null);
                }
                Line(nested ? "    jmp boot_shell_open_settings_from_app" : "    jmp boot_shell_open_settings");
                return;
            }
            Format($"    jmp {(nested ? application!.NavigateLabel : application!.OpenLabel)}");
        }

        private void ClearApplicationNavigation()
        {
            if (HasApplicationNavigation)
                Format($"    movl $0, {Address(ApplicationNavigationDepth)}");
        }

        private void EmitApplicationNavigationActions()
        {
            if (!HasApplicationNavigation)
                return;

            // Authored Open routes are acyclic. Keep a bounded history for
            // taskbar navigation too, where users can revisit the same view.
            Line("boot_application_push_parent:");
            Format($"    movl {Address(ApplicationNavigationDepth)}, %ecx");
            Format($"    cmpl ${applicationViews.Count}, %ecx");
            Line("    jae boot_application_history_full");
            Format($"    movl {Address("boot_application_active")}, %eax");
            if (hasTerminal && !HasManagedTerminal)
            {
                Line("    testl %eax, %eax");
                Line("    jnz boot_application_record_parent");
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    je boot_application_record_parent");
                Format($"    movl ${TerminalNavigationParent}, %eax");
                Line("boot_application_record_parent:");
            }
            Format($"    movl %eax, {Address(ApplicationNavigationParents)}(,%ecx,4)");
            Format($"    incl {Address(ApplicationNavigationDepth)}");
            Line("    movl $1, %eax");
            Line("    ret");
            Line("boot_application_history_full:");
            Line("    xorl %eax, %eax");
            Line("    ret");

            Line("boot_application_restore_parent:");
            Format($"    movl {Address(ApplicationNavigationDepth)}, %ecx");
            Line("boot_application_parent_next:");
            Line("    xorl %eax, %eax");
            Line("    testl %ecx, %ecx");
            Line("    jz boot_application_parent_selected");
            Line("    decl %ecx");
            Format($"    movl %ecx, {Address(ApplicationNavigationDepth)}");
            Format($"    movl {Address(ApplicationNavigationParents)}(,%ecx,4), %eax");
            Line("    testl %eax, %eax");
            Line("    jz boot_application_parent_selected");
            Format($"    cmpl {Address("boot_application_active")}, %eax");
            Line("    je boot_application_parent_next");
            foreach (ApplicationView view in ApplicationForms)
            {
                string skip = ApplicationFormLabel(view, "parent_not_this_form");
                Format($"    cmpl ${view.Id}, %eax");
                Format($"    jne {skip}");
                Format($"    cmpl $0, {Address(view.FormMinimizedLabel)}");
                Line("    jne boot_application_parent_next");
                Line("    jmp boot_application_parent_selected");
                Format($"{skip}:");
            }
            if (hasTerminal && !HasManagedTerminal)
            {
                Format($"    cmpl ${TerminalNavigationParent}, %eax");
                Line("    jne boot_application_parent_selected");
                Format($"    movl $1, {Address("boot_shell_settings_open")}");
                Line("    xorl %eax, %eax");
            }
            Line("boot_application_parent_selected:");
            if (HasWindowManager)
            {
                Line("    testl %eax, %eax");
                Line("    jnz boot_application_focus_window");
                if (hasTerminal && !HasManagedTerminal)
                {
                    Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                    Line("    jne boot_application_select_active");
                }
                Line("    call boot_app_window_top");
                Line("    jmp boot_application_focus_window");
            }
            Line("boot_application_select_active:");
            Format($"    movl %eax, {Address("boot_application_active")}");
            if (HasApplicationTextInput)
            {
                foreach (ApplicationView view in applicationViews.Where(view => view.Screen.HasTextBox))
                {
                    string skip = view.NavigateLabel + "_edit_skip";
                    Format($"    cmpl ${view.Id}, %eax");
                    Format($"    jne {skip}");
                    if (view.HasDocumentTabs)
                    {
                        Format($"    call {view.SelectedContextLabel}");
                        Line("    jmp boot_gui_edit_select_context");
                    }
                    else
                    {
                        EmitEditContext(view.EditStateLabel);
                        Line("    ret");
                    }
                    Format($"{skip}:");
                }
                if (hasTextBox)
                {
                    Line("    testl %eax, %eax");
                    Line("    jnz boot_application_parent_no_edit");
                    EmitEditContext(MainEditStateLabel);
                    Line("    ret");
                    Line("boot_application_parent_no_edit:");
                }
                EmitEditContext(null);
            }
            Line("    ret");

            if (HasManagedWindows)
            {
                Line("boot_application_record_unmanaged_parent:");
                Format($"    movl {Address("boot_application_active")}, %eax");
                foreach (ApplicationView view in applicationViews.Where(view => view.IsManagedWindow))
                {
                    Format($"    cmpl ${view.Id}, %eax");
                    Line("    je .Lapplication_unmanaged_parent_done");
                }
                Line("    testl %eax, %eax");
                Line("    jnz boot_application_push_parent");
                if (hasTerminal && !HasManagedTerminal)
                {
                    Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                    Line("    jne .Lapplication_record_terminal_parent");
                }
                Line(".Lapplication_unmanaged_parent_done:");
                Line("    ret");
                if (hasTerminal && !HasManagedTerminal)
                {
                    Line(".Lapplication_record_terminal_parent:");
                    Format($"    movl ${TerminalNavigationParent}, %eax");
                    Line("    call boot_taskbar_remove_parent");
                    Line("    jmp boot_application_push_parent");
                }
            }
        }

        private void EmitApplicationNavigationData()
        {
            if (!HasApplicationNavigation)
                return;
            Format($"{ApplicationNavigationDepth}:");
            Line("    .long 0");
            Format($"{ApplicationNavigationParents}:");
            Format($"    .zero {applicationViews.Count * sizeof(int)}");
        }
    }
}
