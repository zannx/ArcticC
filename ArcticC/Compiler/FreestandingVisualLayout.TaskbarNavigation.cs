namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private void EmitTaskbarActivate(string route, int id)
        {
            if (IsTerminalRoute(route) || hasTerminal && terminalLaunchRoute is null &&
                ApplicationPathComparer.Equals(route, TaskbarTerminalFallbackRoute))
            {
                if (HasManagedTerminal)
                {
                    Format($"    cmpl ${TerminalWindowId}, {Address("boot_application_focused_window")}");
                    Format($"    je {TerminalFormMinimize}");
                    Line("    jmp boot_shell_open_settings");
                    return;
                }
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Format($"    jne {(terminalForm is null ? "boot_view_press_complete" : TerminalFormMinimize)}");
                if (HasApplicationNavigation)
                {
                    Format($"    movl ${TerminalNavigationParent}, %eax");
                    Line("    call boot_taskbar_remove_parent");
                    Line("    call boot_application_push_parent");
                    Line("    testl %eax, %eax");
                    Line("    jz boot_view_press_complete");
                    Format($"    movl $0, {Address("boot_application_active")}");
                    if (HasApplicationTextInput)
                        EmitEditContext(hasTextBox ? MainEditStateLabel : null);
                    Line("    jmp boot_shell_open_settings_from_app");
                }
                else
                    Line("    jmp boot_shell_open_settings");
                return;
            }

            ApplicationView view = applicationViews[id - 1];
            string background = ApplicationFormLabel(view, "taskbar_background");
            string launch = ApplicationFormLabel(view, "taskbar_launch");
            Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
            Format($"    jne {background}");
            Format($"    jmp {(view.IsForm ? view.FormMinimizeLabel : "boot_view_press_complete")}");
            Format($"{background}:");
            if (view.IsManagedWindow)
            {
                Format($"    jmp {view.NavigateLabel}");
                return;
            }
            if (view.IsForm)
            {
                Format($"    cmpl $0, {Address(view.FormMinimizedLabel)}");
                Format($"    je {launch}");
                EmitMinimizedFormTaskbarActivate(view);
                Format($"{launch}:");
            }

            Format($"    movl ${view.Id}, %eax");
            Line("    call boot_taskbar_remove_parent");
            Line("    pushl %eax");
            Line("    call boot_application_push_parent");
            Line("    popl %ecx");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_press_complete");
            Line("    testl %ecx, %ecx");
            Format($"    jnz {view.TaskbarResumeLabel}");
            Format($"    jmp {view.NavigateLabel}");
        }

        private void EmitTaskbarNavigationActions()
        {
            if (applicationViews.Count == 0 && (!hasTerminal || shell is null))
                return;

            // EAX is an application id, or the terminal history sentinel.
            // Return 0 for closed, 1 for foreground, and 2 for open in the background.
            Line("boot_taskbar_route_state:");
            if (hasTerminal)
            {
                Format($"    cmpl ${TerminalNavigationParent}, %eax");
                Line("    jne .Ltaskbar_state_check_application");
                if (HasManagedTerminal)
                {
                    Format($"    movl ${TerminalWindowId}, %eax");
                    Format($"    cmpl {Address("boot_application_focused_window")}, %eax");
                    Line("    je .Ltaskbar_state_foreground");
                    Line("    call boot_app_window_is_open");
                    Line("    testl %eax, %eax");
                    Line("    jnz .Ltaskbar_state_background");
                    Line("    jmp .Ltaskbar_state_closed");
                }
                else
                {
                    Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                    Line("    jne .Ltaskbar_state_foreground");
                    if (terminalForm is not null)
                    {
                        Format($"    cmpl $0, {Address(TerminalFormMinimized)}");
                        Line("    jne .Ltaskbar_state_background");
                    }
                    Line("    jmp .Ltaskbar_state_check_history");
                }
                Line(".Ltaskbar_state_check_application:");
            }
            if (applicationViews.Count != 0)
            {
                Format($"    cmpl {Address("boot_application_active")}, %eax");
                Line("    je .Ltaskbar_state_foreground");
            }
            if (HasWindowManager)
            {
                Line("    pushl %eax");
                Line("    call boot_app_window_is_open");
                Line("    testl %eax, %eax");
                Line("    popl %eax");
                Line("    jnz .Ltaskbar_state_background");
            }
            foreach (ApplicationView view in ApplicationForms)
            {
                string next = ApplicationFormLabel(view, "taskbar_state_next");
                Format($"    cmpl ${view.Id}, %eax");
                Format($"    jne {next}");
                Format($"    cmpl $0, {Address(view.FormMinimizedLabel)}");
                Line("    jne .Ltaskbar_state_background");
                Line("    jmp .Ltaskbar_state_check_history");
                Format($"{next}:");
            }
            Line(".Ltaskbar_state_check_history:");
            if (HasApplicationNavigation)
            {
                Format($"    movl {Address(ApplicationNavigationDepth)}, %ecx");
                Line(".Ltaskbar_state_scan:");
                Line("    decl %ecx");
                Line("    js .Ltaskbar_state_closed");
                Format($"    cmpl %eax, {Address(ApplicationNavigationParents)}(,%ecx,4)");
                Line("    jne .Ltaskbar_state_scan");
                Line("    jmp .Ltaskbar_state_background");
            }
            Line(".Ltaskbar_state_closed:");
            Line("    xorl %eax, %eax");
            Line("    ret");
            Line(".Ltaskbar_state_background:");
            Line("    movl $2, %eax");
            Line("    ret");
            Line(".Ltaskbar_state_foreground:");
            Line("    movl $1, %eax");
            Line("    ret");

            if (HasApplicationNavigation)
                EmitTaskbarRemoveParent();
        }

        private void EmitTaskbarRemoveParent()
        {
            // Remove every occurrence before switching to a background view.
            // This prevents a later Close from resurrecting an older copy of that view.
            Format($$"""
                boot_taskbar_remove_parent:
                    pushl %ebx
                    pushl %esi
                    movl {{Address(ApplicationNavigationDepth)}}, %ecx
                    xorl %edx, %edx
                    xorl %ebx, %ebx
                .Ltaskbar_remove_next:
                    cmpl %ecx, %edx
                    jae .Ltaskbar_remove_done
                    movl {{Address(ApplicationNavigationParents)}}(,%edx,4), %esi
                    incl %edx
                    cmpl %eax, %esi
                    je .Ltaskbar_remove_next
                    movl %esi, {{Address(ApplicationNavigationParents)}}(,%ebx,4)
                    incl %ebx
                    jmp .Ltaskbar_remove_next
                .Ltaskbar_remove_done:
                    movl %ebx, {{Address(ApplicationNavigationDepth)}}
                    xorl %eax, %eax
                    cmpl %ecx, %ebx
                    setne %al
                    popl %esi
                    popl %ebx
                    ret
                """);
        }
    }
}
