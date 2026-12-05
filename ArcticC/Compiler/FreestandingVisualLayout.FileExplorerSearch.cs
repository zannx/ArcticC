using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ExplorerSearchQuery = "boot_file_explorer_search_query";
        private const string ExplorerSearchOwner = "boot_file_explorer_search_owner";
        private const string ExplorerSearchState = "boot_file_explorer_search_edit_state";
        private const string ExplorerSearchContext = "boot_file_explorer_search_edit_context";
        private const string ExplorerSearchFocus = "boot_file_explorer_search_focus";
        private const string ExplorerSearchEdit = "boot_file_explorer_search_edit_key";

        private void DrawExplorerSearch(ApplicationView view, Bounds search, int paneInk, int foreground, int spacing,
            string placeholder = "Išči v mapi", int radius = 6)
        {
            if (search.Width <= 0 || search.Height <= 0)
                return;
            view.FileExplorerSearchBounds = search;
            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, view.FileExplorerLayout?.Part(VisualWidgetKind.ExplorerSearch));
            string unfocused = ExplorerLabel(view, "search_shell_unfocused");
            string shell = ExplorerLabel(view, "search_shell");
            string committed = ExplorerLabel(view, "search_committed");
            string query = ExplorerLabel(view, "search_draw_query");
            string ready = ExplorerLabel(view, "search_draw_done");
            int muted = ExplorerMix(paneInk, foreground, 63);
            int textX = search.X + 32;
            int textY = search.Y + (search.Height - 2 * CellHeight) / 2;
            int columns = TextColumns(search.Width - 41, 2, spacing);
            string textPosition = FormattableString.Invariant($"${textX}");

            Format($"    cmpl ${view.Id}, {Address(ExplorerSearchOwner)}");
            Format($"    jne {unfocused}");
            Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
            Format($"    jne {unfocused}");
            DrawExplorerSurface(search, 0x4C9DB3, radius, live);
            Format($"    jmp {shell}");
            Line($"{unfocused}:");
            DrawExplorerSurface(search, ExplorerMix(paneInk, foreground, 22), radius, live);
            Format($"{shell}:");
            if (search.Width > 2 && search.Height > 2)
                DrawExplorerSurface(new Bounds(search.X + 1, search.Y + 1, search.Width - 2, search.Height - 2),
                    paneInk, Math.Max(0, radius - 1), live);
            if (search.Width >= 26 && search.Height >= 16)
            {
                int iconX = search.X + 11;
                int iconY = search.Y + (search.Height - 14) / 2;
                DrawRoundedRectangle(iconX, iconY, 11, 11, muted, 5);
                DrawRoundedRectangle(iconX + 2, iconY + 2, 7, 7, paneInk, 3);
                DrawRectangle(iconX + 9, iconY + 9, 3, 3, muted);
                DrawRectangle(iconX + 11, iconY + 11, 3, 3, muted);
            }
            if (columns == 0 || search.Height < 2 * CellHeight)
                return;

            Format($"    cmpl ${view.Id}, {Address(ExplorerSearchOwner)}");
            Format($"    jne {committed}");
            Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
            Format($"    jne {committed}");
            EmitPinContext(ExplorerSearchContext);
            DrawEditText("boot_gui_edit_input", textPosition, textY, foreground, 2, columns, spacing);
            EmitVisibleTextLength("boot_gui_edit_input", columns);
            Format($"    imull ${TextAdvance(2, spacing)}, %eax");
            Format($"    addl ${textX - 2}, %eax");
            Push(foreground, 2 * CellHeight, 2, textY);
            Line("    pushl %eax");
            Line("    call boot_gui_fill");
            Line("    addl $20, %esp");
            EmitUnpinContext();
            Format($"    jmp {ready}");

            Format($"{committed}:");
            Format($"    cmpl $0, {Address(ExplorerSearchQuery)}");
            Format($"    jne {query}");
            string prompt = LayoutMeasure.ToDisplayText(placeholder);
            if (prompt.Length != 0)
                DrawExplorerText(prompt[..Math.Min(prompt.Length, columns)], textX, textY, muted, spacing);
            Format($"    jmp {ready}");
            Format($"{query}:");
            DrawExplorerValue($"${Address(ExplorerSearchQuery)}", textPosition, textY, foreground, columns, spacing);
            Format($"{ready}:");
        }

        private void EmitExplorerSearchClick(ApplicationView view, Widget? part, Bounds search)
        {
            string miss = ExplorerLabel(view, "search_not_hit");
            string done = ExplorerLabel(view, "search_not_focused");
            EmitExplorerPartHitTest(view, part, search, miss, growWidth: true, growHeight: true);
            Format($"    movl ${view.Id}, %eax");
            Format($"    call {ExplorerSearchFocus}");
            EmitExplorerUpdate(view, search, part);
            Line("    jmp boot_view_press_complete");
            Format($"{miss}:");
            Format($"    cmpl ${view.Id}, {Address(ExplorerSearchOwner)}");
            Format($"    jne {done}");
            EmitExplorerSearchBlur();
            Line("    pushl %eax");
            Line("    pushl %edx");
            EmitExplorerUpdate(view, search, part);
            Line("    popl %edx");
            Line("    popl %eax");
            Format($"{done}:");
        }

        private void EmitExplorerSearchKeys()
        {
            if (!HasExplorerContext)
                return;
            if (shell is not null)
            {
                Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
                Line("    jne .Lfile_explorer_search_keys_done");
            }
            foreach (ApplicationView view in applicationViews)
            {
                if (view.FileExplorerSearchBounds is not { } search || view.FileExplorerLayout is not { } grid)
                    continue;
                Widget? part = grid.Part(VisualWidgetKind.ExplorerSearch);

                string focus = ExplorerLabel(view, "search_key_focus");
                string clear = ExplorerLabel(view, "search_key_clear");
                string finish = ExplorerLabel(view, "search_key_finish");
                string next = ExplorerLabel(view, "search_key_next");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Line("    cmpl $0x120066, %edx");
                Format($"    je {focus}");
                Line("    cmpl $0x13003d, %edx");
                Format($"    je {focus}");
                Line("    cmpl $27, %edx");
                Format($"    je {clear}");
                Format($"    cmpl ${view.Id}, {Address(ExplorerSearchOwner)}");
                Format($"    jne {next}");
                Line("    cmpl $10, %edx");
                Format($"    je {finish}");
                Line("    cmpl $13, %edx");
                Format($"    je {finish}");
                Line("    cmpl $9, %edx");
                Format($"    je {finish}");
                Line("    cmpl $0x110000, %edx");
                Format($"    jae {next}");
                Format($"    call {ExplorerSearchEdit}");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_key_complete");
                EmitExplorerUpdate(view, grid.Frame);
                EmitExplorerTitleRefresh(view);
                Line("    jmp boot_view_key_complete");

                Format($"{focus}:");
                Format($"    movl ${view.Id}, %eax");
                Format($"    call {ExplorerSearchFocus}");
                EmitExplorerUpdate(view, search, part);
                Line("    jmp boot_view_key_complete");

                Format($"{clear}:");
                Format($"    cmpl ${view.Id}, {Address(ExplorerSearchOwner)}");
                Format($"    je {clear}_query");
                Format($"    cmpl $0, {Address(ExplorerSearchQuery)}");
                Format($"    je {next}");
                Format($"{clear}_query:");
                EmitExplorerSearchBlur();
                Line("    xorl %eax, %eax");
                Line("    call boot_file_explorer_set_search");
                EmitExplorerUpdate(view, grid.Frame);
                EmitExplorerTitleRefresh(view);
                Line("    jmp boot_view_key_complete");

                Format($"{finish}:");
                EmitExplorerSearchBlur();
                EmitExplorerUpdate(view, search, part);
                Line("    jmp boot_view_key_complete");
                Format($"{next}:");
            }
            if (shell is not null)
                Line(".Lfile_explorer_search_keys_done:");
        }

        private void EmitExplorerSearchBlur() =>
            Format($"    movl $0, {Address(ExplorerSearchOwner)}");

        private void EmitExplorerSearchActions()
        {
            Format($"""
                {ExplorerSearchContext}:
                    movl ${Address(ExplorerSearchState)}, %eax
                    ret
                {ExplorerSearchFocus}:
                    cmpl %eax, {Address(ExplorerSearchOwner)}
                    je .Lfile_explorer_search_focus_done
                    movl %eax, {Address(ExplorerSearchOwner)}
                """);
            EmitPinContext(ExplorerSearchContext);
            Format($"    movl ${Address(ExplorerSearchQuery)}, %eax");
            Line("    xorl %edx, %edx");
            Line("    call boot_gui_edit_load_document");
            Format($"    movl $1, {Address("boot_gui_edit_focused")}");
            EmitUnpinContext();
            Line(".Lfile_explorer_search_focus_done:");
            Line("    ret");

            Format($"{ExplorerSearchEdit}:");
            Line("    pushl %edx");
            EmitPinContext(ExplorerSearchContext);
            Line("    movl 4(%esp), %eax");
            Line("    cmpl $8, %eax");
            Line("    je .Lfile_explorer_search_type");
            Format($"    movl {Address("boot_gui_edit_input")}, %ecx");
            Line("    cmpl $126, %eax");
            Line("    jbe .Lfile_explorer_search_check_limit");
            Line("    incl %ecx");
            Line(".Lfile_explorer_search_check_limit:");
            Line("    cmpl $FS_PATH_MAX, %ecx");
            Line("    jae .Lfile_explorer_search_unchanged");
            Line(".Lfile_explorer_search_type:");
            Line("    call boot_gui_edit_key");
            Line("    testl %eax, %eax");
            Line("    jz .Lfile_explorer_search_unchanged");
            Format($"    movl ${Address("boot_gui_edit_input")}, %eax");
            Line("    call boot_file_explorer_set_search");
            Line("    jmp .Lfile_explorer_search_key_result");
            Line(".Lfile_explorer_search_unchanged:");
            Line("    xorl %eax, %eax");
            Line(".Lfile_explorer_search_key_result:");
            Line("    movl %eax, 4(%esp)");
            EmitUnpinContext();
            Line("    popl %eax");
            Line("    ret");
            Format($"""
                .balign 4
                {ExplorerSearchOwner}:
                    .long 0
                {ExplorerSearchState}:
                    .zero GUI_EDIT_STATE_SIZE
                """);
        }
    }
}
