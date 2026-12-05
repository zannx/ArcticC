namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ApplicationFormMinimizedMessage = "GUI application form minimized\n";
        private const string ApplicationFormMaximizedMessage = "GUI application form maximized\n";
        private const string ApplicationFormRestoredMessage = "GUI application form restored\n";

        private IEnumerable<ApplicationView> ApplicationForms => applicationViews.Where(view => view.IsForm);
        private bool HasApplicationForms => ApplicationForms.Any();

        private void EmitActiveApplicationFormJump(string target)
        {
            foreach (ApplicationView view in ApplicationForms)
            {
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    je {target}");
            }
        }

        private const string ApplicationRestoreApproved = "boot_application_form_restore_approved";
        private int taskbarFormActivationCount;

        private void EmitMinimizedFormTaskbarActivate(ApplicationView view)
        {
            string activation = ApplicationFormLabel(view, $"taskbar_activate_{taskbarFormActivationCount++}");
            string push = activation + "_record_parent";
            string ready = activation + "_parent_ready";

            // A veto must not put an extra parent on the navigation stack.
            string? restore = view.Screen.Window.Design?.OnRestore;
            EmitAction(restore, "boot_view_press_complete");
            Format($"    cmpl $0, {Address("boot_application_active")}");
            Format($"    jne {push}");
            if (hasTerminal)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Format($"    jne {push}");
            }
            Format($"    jmp {ready}");
            Format($"{push}:");
            Line("    call boot_application_push_parent");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_press_complete");
            Format($"{ready}:");
            if (restore is not null)
                Format($"    movl $1, {Address(ApplicationRestoreApproved)}");
            Format($"    jmp {view.NavigateLabel}");
        }

        private void EmitApplicationFormOpening(ApplicationView view)
        {
            if (!view.IsForm)
                return;
            string ready = ApplicationFormLabel(view, "open_ready");
            Format($"    cmpl $0, {Address(view.FormMinimizedLabel)}");
            Format($"    je {ready}");
            if (view.Screen.Window.Design?.OnRestore is { } restore)
            {
                string approved = ApplicationFormLabel(view, "restore_approved");
                Format($"    cmpl $0, {Address(ApplicationRestoreApproved)}");
                Format($"    jne {approved}");
                EmitAction(restore, "boot_view_press_complete");
                Format($"{approved}:");
                Format($"    movl $0, {Address(ApplicationRestoreApproved)}");
            }
            Format($"    movl $0, {Address(view.FormMinimizedLabel)}");
            Serial("boot_application_form_restored_text", ApplicationFormRestoredMessage);
            Format($"{ready}:");
        }

        private void EmitClosingApplicationForm()
        {
            foreach (ApplicationView view in ApplicationForms)
            {
                string next = ApplicationFormLabel(view, "close_next");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                EmitAction(view.Screen.Window.Design?.OnClose, "boot_application_close_done");
                Format($"    movl $0, {Address(view.FormMaximizedLabel)}");
                Format($"    movl $0, {Address(view.FormMinimizedLabel)}");
                Format($"{next}:");
            }
        }

        private void EmitApplicationFormRepaintDispatch()
        {
            foreach (ApplicationView view in ApplicationForms)
            {
                Format($"    cmpl ${view.Id}, %eax");
                Line("    je boot_application_form_repaint");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Line("    je boot_application_form_repaint");
            }
        }

        private void EmitApplicationFormActions()
        {
            if (!HasApplicationForms)
                return;

            foreach (ApplicationView view in ApplicationForms)
            {
                Format($"{view.FormCloseLabel}:");
                Line("    call boot_application_close");
                Line("    jmp boot_view_press_complete");

                Format($"{view.FormMinimizeLabel}:");
                EmitAction(view.Screen.Window.Design?.OnMinimize, "boot_view_press_complete");
                Format($"    movl $1, {Address(view.FormMinimizedLabel)}");
                if (view.IsManagedWindow)
                {
                    Format($"    movl ${view.Id}, %eax");
                    Line("    call boot_app_window_hide");
                }
                Line("    call boot_application_leave");
                Serial("boot_application_form_minimized_text", ApplicationFormMinimizedMessage);
                Line("    jmp boot_view_press_complete");

                if (view.IsManagedWindow)
                {
                    EmitManagedFormFullModeToggle(view.FormToggleMaximizeLabel, view.FormSetFullModeLabel,
                        view.FormMaximizedLabel, "boot_application_form_repaint");
                    EmitManagedFormFullMode(view.FormSetFullModeLabel, view.FormMaximizedLabel,
                        view.Screen.Window.Design?.OnMaximize, view.Screen.Window.Design?.OnRestore,
                        "boot_application_form_maximized_text", ApplicationFormMaximizedMessage,
                        "boot_application_form_restored_text", ApplicationFormRestoredMessage);
                    continue;
                }

                string restore = ApplicationFormLabel(view, "restore_size");
                Format($"{view.FormToggleMaximizeLabel}:");
                Format($"    cmpl $0, {Address(view.FormMaximizedLabel)}");
                Format($"    jne {restore}");
                EmitAction(view.Screen.Window.Design?.OnMaximize, "boot_view_press_complete");
                Format($"    movl $1, {Address(view.FormMaximizedLabel)}");
                Line("    call boot_application_form_repaint");
                Serial("boot_application_form_maximized_text", ApplicationFormMaximizedMessage);
                Line("    jmp boot_view_press_complete");

                Format($"{restore}:");
                EmitAction(view.Screen.Window.Design?.OnRestore, "boot_view_press_complete");
                Format($"    movl $0, {Address(view.FormMaximizedLabel)}");
                Line("    call boot_application_form_repaint");
                Serial("boot_application_form_restored_text", ApplicationFormRestoredMessage);
                Line("    jmp boot_view_press_complete");
            }

            Line("boot_application_form_repaint:");
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    jne boot_view_paint_display");
            Line("    jmp boot_view_redraw_scene");
        }

        private void EmitManagedFormFullModeToggle(string toggle, string setMode, string maximized, string repaint)
        {
            Format($"{toggle}:");
            Format($"    movl {Address(maximized)}, %edx");
            Line("    xorl $1, %edx");
            Format($"    call {setMode}");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_press_complete");
            Format($"    call {repaint}");
            Line("    jmp boot_view_press_complete");
        }

        private void EmitManagedFormFullMode(string setMode, string maximized, string? onMaximize, string? onRestore,
            string maximizedText, string maximizedMessage, string restoredText, string restoredMessage)
        {
            string restore = setMode + "_restore";
            string accepted = setMode + "_accepted";
            string vetoed = setMode + "_vetoed";
            Format($"{setMode}:");
            Line("    pushl %esi");
            Line("    testl %edx, %edx");
            Format($"    jz {restore}");
            Format($"    cmpl $0, {Address(maximized)}");
            Format($"    jne {accepted}");
            EmitAction(onMaximize, vetoed);
            Format($"    movl $1, {Address(maximized)}");
            Serial(maximizedText, maximizedMessage);
            Format($"    jmp {accepted}");

            Format($"{restore}:");
            Format($"    cmpl $0, {Address(maximized)}");
            Format($"    je {accepted}");
            EmitAction(onRestore, vetoed);
            Format($"    movl $0, {Address(maximized)}");
            Serial(restoredText, restoredMessage);

            Format($"{accepted}:");
            Line("    popl %esi");
            Line("    movl $1, %eax");
            Line("    ret");
            Format($"{vetoed}:");
            Line("    popl %esi");
            Line("    xorl %eax, %eax");
            Line("    ret");
        }

        private void EmitApplicationFormData()
        {
            if (!HasApplicationForms)
                return;
            foreach (ApplicationView view in ApplicationForms)
            {
                Format($"{view.FormMaximizedLabel}:");
                Line("    .long 0");
                Format($"{view.FormMinimizedLabel}:");
                Line("    .long 0");
            }
            if (ApplicationForms.Any(view => view.Screen.Window.Design?.OnRestore is not null))
                Format($"{ApplicationRestoreApproved}: .long 0");
            EmitText("boot_application_form_minimized_text", ApplicationFormMinimizedMessage);
            EmitText("boot_application_form_maximized_text", ApplicationFormMaximizedMessage);
            EmitText("boot_application_form_restored_text", ApplicationFormRestoredMessage);
            Line(".balign 4");
        }
    }
}
