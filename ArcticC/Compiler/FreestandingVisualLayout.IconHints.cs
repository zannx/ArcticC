namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string IconHintText = "boot_icon_hint_text";
        private readonly List<IconHint> iconHints = [];
        private Bounds? iconHintBounds;
        private int iconHintBackground;

        private enum HintScope { Desk, Close, Application, Picker, Confirm }
        private sealed record IconHint(Bounds Bounds, string Text, ScreenAnchor Anchor, HintScope Scope,
            ApplicationView? View = null, string? State = null, int StateValue = 0, Widget? ExplorerPart = null,
            bool ExplorerFullBounds = false);

        private void RegisterIconHint(Widget widget, Bounds bounds)
        {
            if (widget.Design is not { ButtonImage: not null, ShowButtonImageCaption: false } node)
                return;
            if (drawingApplication is { } view)
                iconHints.Add(new IconHint(bounds, node.Text, view.Anchor, HintScope.Application, view));
            else if (drawingDesktopLayer == DesktopLayer.Taskbar)
                iconHints.Add(new IconHint(bounds, node.Text, ScreenAnchor.BottomLeft, HintScope.Desk));
        }

        private void RegisterFileDialogHints(ApplicationView view, Bounds frame)
        {
            Add(FileDialogParent(frame), "Nadrejena mapa");
            Add(FileDialogPrevious(frame), "Prejšnja stran");
            Add(FileDialogNext(frame), "Naslednja stran");
            Add(FileDialogNewFolder(frame), "Nova mapa", FileDialogModeLabel, 2);
            Add(FileDialogCancel(frame), "Nazaj", FileDialogFolderModeLabel, 1);
            Add(FileDialogCancel(frame), "Prekliči");
            Add(FileDialogConfirm(frame), "Ustvari mapo", FileDialogFolderModeLabel, 1);
            Add(FileDialogConfirm(frame), "Prepiši datoteko", FileDialogOverwriteLabel, 1);
            Add(FileDialogConfirm(frame), "Odpri datoteko", FileDialogModeLabel, 1);
            Add(FileDialogConfirm(frame), "Shrani datoteko");

            void Add(Bounds bounds, string text, string? state = null, int value = 0) =>
                iconHints.Add(new IconHint(bounds, text, ScreenAnchor.TopCenter, HintScope.Picker, view, state, value));
        }

        private void RegisterInstalledAppHints(ApplicationView view, Bounds bounds)
        {
            int y = bounds.Y + bounds.Height - 49;
            Add(12, 112, "Prejšnja stran");
            Add(132, 112, "Naslednja stran");
            Add(bounds.Width - 224, 96, "Prekliči odstranitev", confirmation: true);
            Add(bounds.Width - 224, 96, "Zaženi aplikacijo");
            Add(bounds.Width - 120, 108, "Potrdi odstranitev", confirmation: true);
            Add(bounds.Width - 120, 108, "Odstrani aplikacijo");

            void Add(int x, int width, string text, bool confirmation = false) =>
                iconHints.Add(new IconHint(new Bounds(bounds.X + x, y, width, 36), text, view.Anchor, HintScope.Application,
                    view, confirmation ? "boot_installed_apps_view_confirm" : null, 1));
        }

        private void EmitIconHintRoutines()
        {
            if (iconHintBounds is not { } target)
                return;
            const int scale = 2;
            int spacing = DefaultLetterSpacing(scale);
            int columns = TextColumns(target.Width - 12, scale, spacing);

            Line("boot_icon_hint_draw:");
            Format($"    pushl {Address("boot_gui_origin_x")}");
            Format($"    pushl {Address("boot_gui_origin_y")}");
            SetOrigin(null, "boot_gui_extra_y");
            DrawRectangle(target.X, target.Y, target.Width, target.Height, iconHintBackground);
            Format($"    movl {Address(IconHintText)}, %eax");
            Line("    testl %eax, %eax");
            Line("    je boot_icon_hint_draw_done");
            Push(spacing, scale, 0xD5E4F0);
            Line("    pushl %eax");
            Push(target.Y + (target.Height - CellHeight * 2) / 2, target.X + 8);
            Line("    call boot_gui_text_spaced");
            Line("    addl $24, %esp");
            Line("boot_icon_hint_draw_done:");
            Format($"    popl {Address("boot_gui_origin_y")}");
            Format($"    popl {Address("boot_gui_origin_x")}");
            Line("    ret");

            Line("boot_icon_hint_update:");
            Format($"    movl {Address("boot_gui_mouse_x")}, %eax");
            Format($"    movl {Address("boot_gui_mouse_y")}, %edx");
            foreach ((IconHint hint, int index) in iconHints.Select((hint, index) => (hint, index)))
            {
                string next = $"boot_icon_hint_next_{index}";
                if (hint.Scope == HintScope.Close)
                {
                    EmitActiveApplicationFormJump(next);
                    if (applicationViews.Count != 0)
                    {
                        Format($"    cmpl $0, {Address("boot_application_active")}");
                        Format($"    jne {next}_active");
                    }
                    Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                    Format($"    je {next}");
                    Format($"{next}_active:");
                }
                if (hint.View is { } view)
                {
                    Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                    if (hint.Scope == HintScope.Picker && view == DesktopFileNotesView)
                    {
                        Format($"    je {next}_active");
                        Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
                        Format($"    je {next}");
                        Format($"{next}_active:");
                    }
                    else
                        Format($"    jne {next}");
                    Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
                    Format($"    jne {next}");
                    if (desktopClock is not null)
                    {
                        Format($"    cmpl $0, {Address("boot_calendar_open")}");
                        Format($"    jne {next}");
                    }
                    if (view.HasFileDialogs)
                    {
                        Format($"    cmpl $0, {Address(FileDialogModeLabel)}");
                        Format($"    {(hint.Scope == HintScope.Picker ? "je" : "jne")} {next}");
                    }
                    if (view.HasManagedTabs && hint.Scope != HintScope.Picker)
                    {
                        Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
                        Format($"    {(hint.Scope == HintScope.Confirm ? "je" : "jne")} {next}");
                    }
                }
                if (hint.State is { } state)
                {
                    Format($"    cmpl ${hint.StateValue}, {Address(state)}");
                    Format($"    jne {next}");
                }
                if (hint.Anchor == ScreenAnchor.ApplicationContent)
                {
                    Line("    call boot_app_content_contains_pointer");
                    Line("    testl %ecx, %ecx");
                    Format($"    jz {next}");
                }
                if (hint.View is { } explorer && hint.ExplorerPart is { } part)
                    EmitExplorerBoundsHitTest(explorer, part, hint.Bounds, next, growWidth: hint.ExplorerFullBounds,
                        growHeight: hint.ExplorerFullBounds);
                else
                    EmitHitTest(hint.Bounds, next, hint.Anchor);
                Format($"    movl ${Address($"boot_icon_hint_caption_{index}")}, %ecx");
                Line("    jmp boot_icon_hint_set");
                Format($"{next}:");
            }
            EmitTaskbarRunningHints("boot_icon_hint_set");
            if (hasTerminal)
            {
                Line(".ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW");
                if (!HasManagedTerminal)
                {
                    Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                    Line("    jne boot_icon_hint_clear");
                }
                Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
                Line("    jne boot_icon_hint_clear");
                if (!HasManagedTerminal && applicationViews.Count != 0)
                {
                    Format($"    cmpl $0, {Address("boot_application_active")}");
                    Line("    jne boot_icon_hint_clear");
                }
                if (HasManagedTerminal && applicationViews.Any(view => view.HasFileDialogs))
                {
                    Format($"    cmpl $0, {Address(FileDialogModeLabel)}");
                    Line("    jne boot_icon_hint_clear");
                }
                if (desktopClock is not null)
                {
                    Format($"    cmpl $0, {Address("boot_calendar_open")}");
                    Line("    jne boot_icon_hint_clear");
                }
                if (ContextDesktopEnabled)
                {
                    Format($"    cmpl $0, {Address(ContextPageLabel)}");
                    Line("    jne boot_icon_hint_clear");
                }
                if (DesktopFileNotesView is not null)
                {
                    Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
                    Line("    jne boot_icon_hint_clear");
                }
                Format($"    movl ${columns}, %ecx");
                Line("    call boot_process_window_view_hint");
                Line("    movl %eax, %ecx");
                Line("    jmp boot_icon_hint_set");
                Line(".endif");
            }
            Line("boot_icon_hint_clear:");
            Line("    xorl %ecx, %ecx");
            Line("boot_icon_hint_set:");
            Format($"    cmpl %ecx, {Address(IconHintText)}");
            Line("    je boot_icon_hint_update_done");
            Format($"    movl %ecx, {Address(IconHintText)}");
            EmitRegionUpdate(target, "boot_icon_hint_draw", ScreenAnchor.BottomLeft);
            Line("boot_icon_hint_update_done:");
            Line("    ret");
            Line(".balign 4");
            Format($"{IconHintText}:");
            Line("    .long 0");
            foreach ((IconHint hint, int index) in iconHints.Select((hint, index) => (hint, index)))
            {
                string label = LayoutMeasure.ToDisplayText(hint.Text);
                if (label.Length > columns)
                    label = label[..(columns - 3)] + "...";
                EmitText($"boot_icon_hint_caption_{index}", label);
            }
        }
    }
}
