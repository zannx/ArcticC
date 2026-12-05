using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int ExplorerPopupWidth = 308;
        private const int ExplorerPopupMargin = 8;
        private const int ExplorerMenuTop = 42;
        private const int ExplorerMenuRowHeight = 34;
        private const int ExplorerPopupInk = 0xDDEEF4;
        private const int ExplorerPopupMuted = 0x74939F;
        private const int ExplorerPopupAccent = 0x8BDBCF;
        private const string ExplorerPopupMode = "boot_explorer_popup_mode";
        private const string ExplorerPopupX = "boot_explorer_popup_x";
        private const string ExplorerPopupY = "boot_explorer_popup_y";
        private const string ExplorerPopupRow = "boot_explorer_popup_row";
        private const string ExplorerPopupError = "boot_explorer_popup_error";
        private const string ExplorerNameState = "boot_explorer_name_state";
        private const string ExplorerPopupDraw = "boot_explorer_popup_draw";
        private const string ExplorerPopupClose = "boot_explorer_popup_close";
        private const string ExplorerPopupInvoke = "boot_explorer_popup_invoke";
        private const string ExplorerPopupRepaint = "boot_explorer_popup_repaint";
        private const string ExplorerPopupClamp = "boot_explorer_popup_clamp";
        private const string ExplorerPopupSize = "boot_explorer_popup_size";
        private const string ExplorerPopupOpenMenu = "boot_explorer_popup_open_menu";
        private const string ExplorerPopupOpenName = "boot_explorer_popup_open_name";
        private const string ExplorerPopupCommit = "boot_explorer_popup_commit";
        private const string ExplorerPopupNameContext = "boot_explorer_popup_name_context";
        private const string ExplorerPopupNamePainter = "boot_explorer_popup_name_painter";
        private const string ExplorerRightComplete = "boot_desktop_context_right_press_complete";

        private enum ExplorerPopup { File = 1, Folder, Background, New, Sort, View, Rename, NewFolder, NewFile, Properties }
        private sealed record ExplorerMenuEntry(string Title, string Icon, string Action);
        private sealed record ExplorerMenu(ExplorerPopup Mode, string Title, ExplorerMenuEntry[] Entries)
        {
            internal Bounds Bounds => new(0, 0, ExplorerPopupWidth,
                ExplorerMenuTop + Entries.Length * ExplorerMenuRowHeight + ExplorerPopupMargin);
        }

        private static readonly ExplorerMenu[] ExplorerMenus =
        [
            new(ExplorerPopup.File, "Datoteka", [
                new("Odpri", "action-open", "OPEN"),
                new("Izreži", "action-cut", "CUT"),
                new("Kopiraj", "action-copy", "COPY"),
                new("Preimenuj", "action-rename", "rename"),
                new("Kopiraj pot", "action-copy", "path"),
                new("Premakni v koš", "action-trash", "TRASH"),
                new("Lastnosti", "action-info", "properties"),
            ]),
            new(ExplorerPopup.Folder, "Mapa", [
                new("Odpri mapo", "action-open", "OPEN"),
                new("Preimenuj", "action-rename", "rename"),
                new("Kopiraj pot", "action-copy", "path"),
                new("Lastnosti", "action-info", "properties"),
            ]),
            new(ExplorerPopup.Background, "Trenutna mapa", [
                new("Nova mapa", "action-new-folder", "folder"),
                new("Prilepi", "action-paste", "PASTE"),
                new("Razvrsti po imenu", "action-sort", "sort"),
                new("Osveži", "action-refresh", "REFRESH"),
            ]),
            new(ExplorerPopup.New, "Novo", [
                new("Mapa", "action-new-folder", "folder"),
                new("Besedilna datoteka", "note", "file"),
            ]),
            new(ExplorerPopup.Sort, "Razvrsti po", [
                new("Ime", "action-sort", "sort-1"),
                new("Datum spremembe", "action-sort", "sort-2"),
                new("Vrsta", "action-sort", "sort-3"),
                new("Velikost", "action-sort", "sort-4"),
            ]),
            new(ExplorerPopup.View, "Pogled", [
                new("Podrobni seznam", "action-grid", "view-details"),
                new("Samo imena", "action-open", "view-names"),
                new("Velike sličice", "action-grid", "view-thumbnails"),
            ]),
        ];

        private bool HasExplorerContext => applicationViews.Any(view => view.FileExplorerBounds is not null);
        private static readonly Bounds ExplorerNameBounds = new(0, 0, 460, 178);
        private static readonly Bounds ExplorerPropertiesBounds = new(0, 0, 724, 168);
        private static readonly Bounds ExplorerNameInputBounds = new(18, 60, 424, 36);
        private static readonly Bounds ExplorerNameCancelBounds = new(188, 130, 116, 34);
        private static readonly Bounds ExplorerNameConfirmBounds = new(314, 130, 128, 34);
        private static readonly Bounds ExplorerPropertiesCloseBounds = new(582, 118, 124, 34);

        private static Bounds ExplorerMenuRow(int row) =>
            new(8, ExplorerMenuTop + row * ExplorerMenuRowHeight, ExplorerPopupWidth - 16, ExplorerMenuRowHeight);

        private void EmitExplorerRightPress()
        {
            if (!HasExplorerContext)
                return;

            Format($"    cmpl ${(int)ExplorerPopup.Rename}, {Address(ExplorerPopupMode)}");
            Format($"    jae {ExplorerRightComplete}");
            Format($"    cmpl $0, {Address(ExplorerPopupMode)}");
            Line("    je .Lexplorer_right_no_popup");
            Format($"    call {ExplorerPopupClose}");
            Line(".Lexplorer_right_no_popup:");
            SkipWhenActive("boot_shell_menu_open");
            if (applicationViews.Any(view => view.HasFileDialogs))
                SkipWhenActive(FileDialogModeLabel);
            foreach (ApplicationView view in applicationViews.Where(view => view.HasManagedTabs))
            {
                SkipWhenActive(view.ManagedPendingLabel);
                if (view.HasEditorCommands)
                    SkipWhenActive(view.EditorMenuLabel);
            }
            if (desktopClock is not null)
                SkipWhenActive("boot_calendar_open");
            if (contextDesktop?.HasDesktopFiles == true)
                SkipWhenActive("boot_desktop_folder_browser");

            foreach (ApplicationView view in applicationViews.Where(view => view.FileExplorerBounds is not null))
            {
                string next = ExplorerLabel(view, "context_next_view");
                if (view.IsManagedWindow)
                {
                    Line("    call boot_app_window_at");
                    Format($"    cmpl ${view.Id}, %eax");
                    Format($"    jne {next}");
                    string focused = ExplorerLabel(view, "context_focused");
                    Format($"    cmpl {Address("boot_application_focused_window")}, %eax");
                    Format($"    je {focused}");
                    Line("    call boot_app_window_show");
                    Line("    call boot_application_focus_window");
                    Line("    call boot_view_redraw_scene");
                    Line($"{focused}:");
                }
                else
                {
                    Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                    Format($"    jne {next}");
                }
                EmitLoadWindowPointer();
                if (view.IsManagedWindow)
                {
                    Line("    call boot_app_content_contains_pointer");
                    Line("    testl %ecx, %ecx");
                    Format($"    jz {next}");
                }
                Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
                Format($"    jne {next}");
                var grid = view.FileExplorerLayout!.Value;
                EmitExplorerBoundsHitTest(view, null, grid.Frame, next, growWidth: true, growHeight: true);
                EmitExplorerPartHitOrder(view, grid, rightClick: true);
                foreach (bool tree in new[] { false, true })
                {
                    string rowsDone = ExplorerLabel(view, $"context_rows_done_{tree}");
                    if (!tree && grid.Items.Width > 0)
                    {
                        string list = ExplorerLabel(view, "context_item_list");
                        Format($"    cmpl ${ExplorerThumbnailView}, {Address(ExplorerViewMode)}");
                        Format($"    jne {list}");
                        EmitExplorerGalleryHitIndex(view, grid, rowsDone);
                        Line("    call boot_file_explorer_select_row");
                        OpenSelectedMenu();
                        Line($"{list}:");
                    }
                    for (int row = 0; row < ExplorerEmittedRows(view, grid, tree); row++)
                    {
                        EmitExplorerRowLimit(view, tree, row, rowsDone);
                        string miss = ExplorerLabel(view, $"context_{tree}_{row}");
                        EmitExplorerPartHitTest(view, grid.PaneWidget(tree), grid.Row(tree, row), miss, growWidth: true);
                        ExplorerRowIndex(tree, row);
                        Line(tree ? "    call boot_file_explorer_select_tree_row" : "    call boot_file_explorer_select_row");
                        if (tree)
                        {
                            Line("    testl %eax, %eax");
                            Format($"    jz {ExplorerRightComplete}");
                        }
                        OpenSelectedMenu();
                        Line($"{miss}:");
                    }
                    Line($"{rowsDone}:");
                }
                EmitExplorerPartHitTest(view, grid.PaneWidget(tree: false), grid.Items, next, growWidth: true, growHeight: true);
                Line("    movl $-1, %eax");
                Line("    call boot_file_explorer_select_row");
                OpenSelectedMenu();
                Line($"{next}:");
            }

            void SkipWhenActive(string label)
            {
                Format($"    cmpl $0, {Address(label)}");
                Format($"    jne {ExplorerRightComplete}");
            }

            void OpenSelectedMenu()
            {
                if (ContextDesktopEnabled)
                {
                    string keep = $".Lexplorer_desktop_clear_{explorerMenuOpenCount++}";
                    Format($"    cmpl $0, {Address(ContextPageLabel)}");
                    Format($"    je {keep}");
                    Line("    call boot_desktop_context_close");
                    Line($"{keep}:");
                }
                Format($"    call {ExplorerPopupOpenMenu}");
                Format($"    jmp {ExplorerRightComplete}");
            }
        }

        private int explorerMenuOpenCount;

        private void EmitExplorerPopupLeftClick()
        {
            if (!HasExplorerContext)
                return;

            Format($"    cmpl $0, {Address(ExplorerPopupMode)}");
            Line("    je .Lexplorer_popup_click_done");
            Format($"    subl {Address(ExplorerPopupX)}, %eax");
            Format($"    subl {Address(ExplorerPopupY)}, %edx");
            foreach (ExplorerMenu menu in ExplorerMenus)
            {
                string next = $".Lexplorer_menu_click_after_{menu.Mode}";
                CompareMenu(menu.Mode, next);
                for (int row = 0; row < menu.Entries.Length; row++)
                {
                    string miss = $".Lexplorer_menu_miss_{menu.Mode}_{row}";
                    EmitDesktopContextHitTest(ExplorerMenuRow(row), miss);
                    Format($"    movl ${row}, {Address(ExplorerPopupRow)}");
                    Format($"    call {ExplorerPopupInvoke}");
                    Line("    jmp boot_view_press_complete");
                    Line($"{miss}:");
                }
                EmitDesktopContextHitTest(menu.Bounds, ".Lexplorer_popup_click_close");
                Line("    jmp boot_view_press_complete");
                Line($"{next}:");
            }
            CompareMenu(ExplorerPopup.Properties, ".Lexplorer_popup_click_name");
            EmitDesktopContextHitTest(ExplorerPropertiesCloseBounds, "boot_view_press_complete");
            Line("    jmp .Lexplorer_popup_click_close");
            Line(".Lexplorer_popup_click_name:");
            EmitDesktopContextHitTest(ExplorerNameConfirmBounds, ".Lexplorer_popup_click_cancel");
            Format($"    call {ExplorerPopupCommit}");
            Line("    jmp boot_view_press_complete");
            Line(".Lexplorer_popup_click_cancel:");
            EmitDesktopContextHitTest(ExplorerNameCancelBounds, "boot_view_press_complete");
            Line(".Lexplorer_popup_click_close:");
            Format($"    call {ExplorerPopupClose}");
            Line("    jmp boot_view_press_complete");
            Line(".Lexplorer_popup_click_done:");
        }

        private void CompareMenu(ExplorerPopup mode, string next)
        {
            Format($"    cmpl ${(int)mode}, {Address(ExplorerPopupMode)}");
            Format($"    jne {next}");
        }

        private void DrawExplorerPopup()
        {
            if (HasExplorerContext)
                Format($"    call {ExplorerPopupDraw}");
        }

        private void EmitExplorerPopupDrawing()
        {
            Line($"{ExplorerPopupDraw}:");
            Format($"    cmpl $0, {Address(ExplorerPopupMode)}");
            Line("    je .Lexplorer_popup_draw_done");
            Format($"    call {ExplorerPopupClamp}");
            SetOrigin(ExplorerPopupX, ExplorerPopupY);
            foreach (ExplorerMenu menu in ExplorerMenus)
            {
                string next = $".Lexplorer_menu_draw_after_{menu.Mode}";
                CompareMenu(menu.Mode, next);
                DrawExplorerPopupPanel(menu.Bounds, menu.Title);
                for (int row = 0; row < menu.Entries.Length; row++)
                {
                    Bounds bounds = ExplorerMenuRow(row);
                    ExplorerMenuEntry entry = menu.Entries[row];
                    string noHighlight = $".Lexplorer_menu_unselected_{menu.Mode}_{row}";
                    string disabled = $".Lexplorer_menu_disabled_{menu.Mode}_{row}";
                    string done = $".Lexplorer_menu_draw_row_done_{menu.Mode}_{row}";
                    Format($"    cmpl ${row}, {Address(ExplorerPopupRow)}");
                    Format($"    jne {noHighlight}");
                    DrawRoundedRectangle(bounds.X, bounds.Y + 1, bounds.Width, bounds.Height - 2, 0x244B59, 7);
                    Line($"{noHighlight}:");
                    if (entry.Action == "rename" || char.IsUpper(entry.Action[0]))
                    {
                        EmitExplorerMenuDisabled(entry, disabled);
                        DrawExplorerMenuItem(bounds, entry, ExplorerPopupInk);
                        Format($"    jmp {done}");
                        Line($"{disabled}:");
                        DrawExplorerMenuItem(bounds, entry, ExplorerPopupMuted);
                        Line($"{done}:");
                    }
                    else
                        DrawExplorerMenuItem(bounds, entry, ExplorerPopupInk);
                }
                Line("    jmp .Lexplorer_popup_draw_reset");
                Line($"{next}:");
            }
            CompareMenu(ExplorerPopup.Properties, ".Lexplorer_popup_draw_name");
            DrawExplorerProperties();
            Line("    jmp .Lexplorer_popup_draw_reset");
            Line(".Lexplorer_popup_draw_name:");
            DrawExplorerNameModal();
            Line(".Lexplorer_popup_draw_reset:");
            SetOrigin(null, null);
            Line(".Lexplorer_popup_draw_done:");
            Line("    ret");
        }

        private void DrawExplorerPopupPanel(Bounds panel, string title)
        {
            DrawRoundedRectangle(0, 0, panel.Width, panel.Height, 0x497180, 11);
            DrawRoundedRectangle(1, 1, panel.Width - 2, panel.Height - 2, 0x142C3B, 10);
            DrawExplorerText(title, 14, 12, ExplorerPopupAccent, DefaultLetterSpacing(2));
            DrawRectangle(14, 34, panel.Width - 28, 1, 0x315367);
        }

        private void DrawExplorerMenuItem(Bounds row, ExplorerMenuEntry entry, int foreground)
        {
            DrawSystemIcon(new Bounds(row.X + 8, row.Y + 5, 24, 24), entry.Icon, foreground);
            DrawExplorerText(entry.Title, row.X + 43, row.Y + 9, foreground, DefaultLetterSpacing(2));
            bool column = entry.Action.StartsWith("sort-", StringComparison.Ordinal);
            bool viewMode = entry.Action.StartsWith("view-", StringComparison.Ordinal);
            if (!viewMode && !column && entry.Action != "sort")
                return;
            string uncheckedLabel = ".Lexplorer_context_sort_unchecked_" + entry.Action.Replace('-', '_');
            int current = viewMode ? ExplorerModeForMenuAction(entry.Action) : column ? entry.Action[^1] - '0' : 1;
            string setting = viewMode ? ExplorerViewMode : "boot_file_explorer_sort_column";
            Format($"    cmpl ${current}, {Address(setting)}");
            Format($"    jne {uncheckedLabel}");
            DrawSystemIcon(new Bounds(row.X + row.Width - 36, row.Y + 5, 24, 24), "action-check", foreground);
            Line($"{uncheckedLabel}:");
        }

        private static int ExplorerModeForMenuAction(string action) => action switch
        {
            "view-names" => ExplorerNamesView,
            "view-thumbnails" => ExplorerThumbnailView,
            _ => ExplorerDetailsView,
        };

        private void EmitExplorerMenuDisabled(ExplorerMenuEntry entry, string disabled)
        {
            if (entry.Action == "rename")
            {
                Line("    call boot_file_explorer_properties");
                Line("    testl %eax, %eax");
                Format($"    jz {disabled}");
                Line("    cmpl $1, (%eax)");
                Format($"    je {disabled}");
            }
            else if (char.IsUpper(entry.Action[0]))
            {
                Format($"    movl $EXPLORER_{entry.Action}, %eax");
                Line("    call boot_file_explorer_action_enabled");
                Line("    testl %eax, %eax");
                Format($"    jz {disabled}");
            }
        }

        private void DrawExplorerNameModal()
        {
            CompareMenu(ExplorerPopup.Rename, ".Lexplorer_name_new_title");
            DrawExplorerPopupPanel(ExplorerNameBounds, "Preimenuj");
            Line("    jmp .Lexplorer_name_input");
            Line(".Lexplorer_name_new_title:");
            CompareMenu(ExplorerPopup.NewFile, ".Lexplorer_name_new_folder_title");
            DrawExplorerPopupPanel(ExplorerNameBounds, "Nova besedilna datoteka");
            Line("    jmp .Lexplorer_name_input");
            Line(".Lexplorer_name_new_folder_title:");
            DrawExplorerPopupPanel(ExplorerNameBounds, "Nova mapa");
            Line(".Lexplorer_name_input:");
            DrawExplorerText("Ime", 18, 40, ExplorerPopupMuted, DefaultLetterSpacing(2));
            EmitPinContext(ExplorerPopupNameContext);
            Format($"    call {ExplorerPopupNamePainter}");
            EmitUnpinContext();
            DrawNameError(-1, "To ime je že zasedeno.");
            DrawNameError(-2, "Vpiši veljavno ime.");
            DrawNameError(-3, "Preimenuješ lahko prazno mapo.");
            DrawNameError(1, "Sprememba ni uspela.");
            DrawExplorerPopupButton(ExplorerNameCancelBounds, "Prekliči", 0x294555);
            DrawExplorerPopupButton(ExplorerNameConfirmBounds, "Potrdi", 0x2C645B);

            void DrawNameError(int error, string message)
            {
                string next = $".Lexplorer_name_after_error_${error + 4}";
                Format($"    cmpl ${error}, {Address(ExplorerPopupError)}");
                Format($"    jne {next}");
                DrawExplorerText(message, 20, 103, 0xF5B7A8, DefaultLetterSpacing(2));
                Line($"{next}:");
            }
        }

        private void DrawExplorerProperties()
        {
            int spacing = DefaultLetterSpacing(2);
            DrawExplorerPopupPanel(ExplorerPropertiesBounds, "Lastnosti");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            Line("    call boot_file_explorer_properties");
            Line("    testl %eax, %eax");
            Line("    jz .Lexplorer_properties_empty");
            Line("    movl %eax, %esi");
            Line("    movl %edx, %ebx");
            Line("    movl %ecx, %edi");
            DrawExplorerText("Pot", 18, 47, ExplorerPopupMuted, spacing);
            DrawExplorerValue("%esi", "$18", 69, ExplorerPopupInk, TextColumns(ExplorerPropertiesBounds.Width - 36, 2, spacing), spacing);
            DrawExplorerText("Vrsta", 18, 100, ExplorerPopupMuted, spacing);
            Line("    cmpl $FS_DIRECTORY, %ebx");
            Line("    je .Lexplorer_properties_folder");
            Line("    cmpl $FS_LINK, %ebx");
            Line("    je .Lexplorer_properties_link");
            DrawExplorerText("Datoteka", 18, 123, ExplorerPopupInk, spacing);
            Line("    jmp .Lexplorer_popup_properties_size");
            Line(".Lexplorer_properties_folder:");
            DrawExplorerText("Mapa", 18, 123, ExplorerPopupInk, spacing);
            Line("    jmp .Lexplorer_popup_properties_size");
            Line(".Lexplorer_properties_link:");
            DrawExplorerText("Povezava", 18, 123, ExplorerPopupInk, spacing);
            Line(".Lexplorer_popup_properties_size:");
            Line("    testl %edi, %edi");
            Line("    js .Lexplorer_properties_empty");
            DrawExplorerText("Velikost (B)", 246, 100, ExplorerPopupMuted, spacing);
            Push(spacing, 2, ExplorerPopupInk);
            Line("    pushl %edi");
            Push(123, 246);
            Line("    call boot_gui_number_spaced");
            Line("    addl $24, %esp");
            Line(".Lexplorer_properties_empty:");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            DrawExplorerPopupButton(ExplorerPropertiesCloseBounds, "Zapri", 0x2C645B);
        }

        private void DrawExplorerPopupButton(Bounds bounds, string caption, int color)
        {
            DrawRoundedRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, color, 7);
            int spacing = DefaultLetterSpacing(2);
            DrawExplorerText(caption, bounds.X + (bounds.Width - TextWidth(caption.Length, 2, spacing)) / 2,
                bounds.Y + (bounds.Height - 2 * CellHeight) / 2, ExplorerPopupInk, spacing);
        }

        private void EmitExplorerPopupKeys()
        {
            if (!HasExplorerContext)
                return;
            Format($"    cmpl $0, {Address(ExplorerPopupMode)}");
            Line("    je .Lexplorer_popup_shortcuts");
            Line("    cmpl $10, %edx");
            Line("    jne .Lexplorer_popup_key_code");
            Line("    movl $13, %edx");
            Line(".Lexplorer_popup_key_code:");
            Line("    cmpl $27, %edx");
            Line("    jne .Lexplorer_popup_other_key");
            Format($"    call {ExplorerPopupClose}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_other_key:");
            CompareMenu(ExplorerPopup.Properties, ".Lexplorer_popup_name_keys");
            Line("    cmpl $13, %edx");
            Line("    jne boot_view_key_complete");
            Format($"    call {ExplorerPopupClose}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_name_keys:");
            Format($"    cmpl ${(int)ExplorerPopup.Rename}, {Address(ExplorerPopupMode)}");
            Line("    jb .Lexplorer_popup_menu_keys");
            Line("    cmpl $13, %edx");
            Line("    jne .Lexplorer_popup_name_edit");
            Format($"    call {ExplorerPopupCommit}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_name_edit:");
            Line("    cmpl $9, %edx");
            Line("    je boot_view_key_complete");
            Line("    pushl %edx");
            EmitPinContext(ExplorerPopupNameContext);
            Line("    movl 4(%esp), %eax");
            Line("    call boot_explorer_name_key");
            EmitUnpinContext();
            Line("    addl $4, %esp");
            Format($"    movl $0, {Address(ExplorerPopupError)}");
            Format($"    call {ExplorerPopupRepaint}");
            Line("    jmp boot_view_key_complete");

            Line(".Lexplorer_popup_menu_keys:");
            Line("    cmpl $13, %edx");
            Line("    jne .Lexplorer_popup_move_key");
            Format($"    call {ExplorerPopupInvoke}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_move_key:");
            Line("    cmpl $0x110048, %edx");
            Line("    je .Lexplorer_popup_move");
            Line("    cmpl $0x110050, %edx");
            Line("    jne boot_view_key_complete");
            Line(".Lexplorer_popup_move:");
            Format($"    movl {Address(ExplorerPopupRow)}, %eax");
            Format($"    cmpl $0x110048, %edx");
            Line("    je .Lexplorer_popup_move_up");
            Line("    incl %eax");
            Line("    jmp .Lexplorer_popup_move_wrap");
            Line(".Lexplorer_popup_move_up:");
            Line("    decl %eax");
            Line(".Lexplorer_popup_move_wrap:");
            foreach (ExplorerMenu menu in ExplorerMenus)
            {
                string next = $".Lexplorer_popup_move_after_{menu.Mode}";
                CompareMenu(menu.Mode, next);
                Format($"    movl ${menu.Entries.Length}, %ecx");
                Line("    jmp .Lexplorer_popup_store_row");
                Line($"{next}:");
            }
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_store_row:");
            Line("    testl %eax, %eax");
            Line("    jns .Lexplorer_popup_check_last");
            Line("    leal -1(%ecx), %eax");
            Line(".Lexplorer_popup_check_last:");
            Line("    cmpl %ecx, %eax");
            Line("    jb .Lexplorer_popup_save_row");
            Line("    xorl %eax, %eax");
            Line(".Lexplorer_popup_save_row:");
            Format($"    movl %eax, {Address(ExplorerPopupRow)}");
            Format($"    call {ExplorerPopupRepaint}");
            Line("    jmp boot_view_key_complete");

            Line(".Lexplorer_popup_shortcuts:");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    jne .Lexplorer_popup_keys_done");
            if (desktopClock is not null)
            {
                Format($"    cmpl $0, {Address("boot_calendar_open")}");
                Line("    jne .Lexplorer_popup_keys_done");
            }
            Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
            Line("    jne .Lexplorer_popup_keys_done");
            foreach (ApplicationView view in applicationViews.Where(view => view.FileExplorerBounds is not null))
            {
                string next = ExplorerLabel(view, "toolbar_keys_next");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                EmitExplorerTabKeys(view);
                Line("    jmp .Lexplorer_popup_app_key");
                Line($"{next}:");
            }
            Line("    jmp .Lexplorer_popup_keys_done");
            Line(".Lexplorer_popup_app_key:");
            Line("    cmpl $0x130144, %edx"); // Shift+F10
            Line("    jne .Lexplorer_popup_f2");
            Format($"    call {ExplorerPopupOpenMenu}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_f2:");
            Line("    cmpl $0x13003c, %edx");
            Line("    jne .Lexplorer_popup_ctrl_n");
            Line("    call boot_file_explorer_properties");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_key_complete");
            Line("    cmpl $1, (%eax)");
            Line("    je boot_view_key_complete");
            Format($"    movl ${(int)ExplorerPopup.Rename}, %eax");
            Format($"    call {ExplorerPopupOpenName}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_ctrl_n:");
            Line("    cmpl $0x12016e, %edx"); // Ctrl+Shift+N
            Line("    jne .Lexplorer_refresh_key");
            Format($"    movl ${(int)ExplorerPopup.NewFolder}, %eax");
            Format($"    call {ExplorerPopupOpenName}");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_refresh_key:");
            Line("    cmpl $0x13003f, %edx"); // F5
            Line("    jne .Lexplorer_popup_keys_done");
            Line("    movl $EXPLORER_REFRESH, %eax");
            Line("    call boot_file_explorer_action");
            Line("    call boot_view_redraw_scene");
            Line("    jmp boot_view_key_complete");
            Line(".Lexplorer_popup_keys_done:");
        }

        private void EmitExplorerPopupActions()
        {
            if (!HasExplorerContext)
                return;
            EmitExplorerPopupDrawing();
            EmitExplorerMenuInvoke();
            EmitExplorerNameActions();
            EmitExplorerPopupPosition();
            int columns = TextColumns(ExplorerNameInputBounds.Width - 16, 2, DefaultLetterSpacing(2));
            EmitFieldPainter(new FieldPlacement(ExplorerNameInputBounds,
                new TextField(36, columns, 0xF5FAFC, 0x102632, null, "", false, false, 6, 8,
                    ReadOnly: true, LetterSpacing: DefaultLetterSpacing(2)), 2), ExplorerPopupNamePainter);

            Line($"{ExplorerPopupOpenMenu}:");
            EmitLoadWindowPointer();
            Format($"    movl %eax, {Address(ExplorerPopupX)}");
            Format($"    movl %edx, {Address(ExplorerPopupY)}");
            Format($"    movl $0, {Address(ExplorerPopupRow)}");
            Line("    call boot_file_explorer_cancel_click");
            Line("    call boot_file_explorer_properties");
            Line("    testl %eax, %eax");
            Line("    jz .Lexplorer_popup_background");
            Line("    cmpl $FS_DIRECTORY, %edx");
            Line("    je .Lexplorer_popup_folder");
            EmitShowMenu(ExplorerPopup.File, "file");
            Line(".Lexplorer_popup_folder:");
            EmitShowMenu(ExplorerPopup.Folder, "folder");
            Line(".Lexplorer_popup_background:");
            EmitShowMenu(ExplorerPopup.Background, "background");

            Line("boot_explorer_open_toolbar_menu:");
            Format($"    movl %eax, {Address(ExplorerPopupMode)}");
            Format($"    movl $0, {Address(ExplorerPopupRow)}");
            EmitLoadWindowPointer();
            Format($"    movl %eax, {Address(ExplorerPopupX)}");
            Format($"    addl $18, %edx");
            Format($"    movl %edx, {Address(ExplorerPopupY)}");
            Line("    call boot_file_explorer_cancel_click");
            Format($"    call {ExplorerPopupClamp}");
            Line("    jmp boot_view_redraw_scene");

            Line("boot_explorer_open_properties:");
            Format($"    movl ${(int)ExplorerPopup.Properties}, {Address(ExplorerPopupMode)}");
            Line("    call .Lexplorer_popup_center");
            Serial("boot_explorer_properties_text", "GUI explorer properties opened\n");
            Line("    jmp boot_view_redraw_scene");

            Line($"{ExplorerPopupClose}:");
            Format($"    movl $0, {Address(ExplorerPopupMode)}");
            Line("    jmp boot_view_redraw_scene");

            void EmitShowMenu(ExplorerPopup mode, string name)
            {
                Format($"    movl ${(int)mode}, {Address(ExplorerPopupMode)}");
                Serial("boot_explorer_popup_open_" + name, $"GUI explorer context: {name}\n");
                Line("    jmp boot_view_redraw_scene");
            }
        }

        private void EmitExplorerMenuInvoke()
        {
            Line($"{ExplorerPopupInvoke}:");
            foreach (ExplorerMenu menu in ExplorerMenus)
            {
                string next = $".Lexplorer_invoke_after_{menu.Mode}";
                CompareMenu(menu.Mode, next);
                for (int row = 0; row < menu.Entries.Length; row++)
                {
                    ExplorerMenuEntry entry = menu.Entries[row];
                    string miss = $".Lexplorer_invoke_after_{menu.Mode}_{row}";
                    Format($"    cmpl ${row}, {Address(ExplorerPopupRow)}");
                    Format($"    jne {miss}");
                    EmitExplorerMenuDisabled(entry, ".Lexplorer_invoke_return");
                    EmitExplorerMenuAction(entry.Action);
                    Line($"{miss}:");
                }
                Line("    ret");
                Line($"{next}:");
            }
            Line(".Lexplorer_invoke_return:");
            Line("    ret");

            Line(".Lexplorer_invoke_native:");
            Format($"    movl $0, {Address(ExplorerPopupMode)}");
            Line("    call boot_file_explorer_action");
            Line("    cmpl $2, %eax");
            Line("    jne .Lexplorer_invoke_repaint");
            Line("    call boot_file_explorer_open_file");
            Line("    testl %eax, %eax");
            Line("    jnz .Lexplorer_invoke_return");
            Format($"    movl $EXPLORER_OPEN, {Address(ExplorerActionStatus)}");
            Line(".Lexplorer_invoke_repaint:");
            Line("    call boot_file_explorer_report_directory");
            Line("    jmp boot_view_redraw_scene");

            Line(".Lexplorer_copy_path:");
            Line("    pushl %esi");
            Line("    pushl %edi");
            Line("    call boot_file_explorer_properties");
            Line("    testl %eax, %eax");
            Line("    jz .Lexplorer_copy_path_done");
            Line("    movl (%eax), %ecx");
            Line("    leal 4(%eax), %esi");
            Format($"    movl %ecx, {Address("boot_gui_document_clipboard_length")}");
            Format($"    movl ${Address("boot_gui_document_clipboard")}, %edi");
            Line("    cld");
            Line("    rep movsb");
            Format($"    movl $EXPLORER_PATH_COPIED, {Address(ExplorerActionStatus)}");
            Serial("boot_explorer_path_copied_text", "GUI explorer path copied\n");
            Line(".Lexplorer_copy_path_done:");
            Line("    popl %edi");
            Line("    popl %esi");
            Format($"    jmp {ExplorerPopupClose}");

            void EmitExplorerMenuAction(string action)
            {
                switch (action)
                {
                    case "rename":
                        Format($"    movl ${(int)ExplorerPopup.Rename}, %eax");
                        Format($"    jmp {ExplorerPopupOpenName}");
                        break;
                    case "folder":
                        Format($"    movl ${(int)ExplorerPopup.NewFolder}, %eax");
                        Format($"    jmp {ExplorerPopupOpenName}");
                        break;
                    case "file":
                        Format($"    movl ${(int)ExplorerPopup.NewFile}, %eax");
                        Format($"    jmp {ExplorerPopupOpenName}");
                        break;
                    case "path":
                        Line("    jmp .Lexplorer_copy_path");
                        break;
                    case "sort":
                        Line("    call boot_file_explorer_toggle_sort");
                        Serial("boot_explorer_sort_text", "GUI explorer sort toggled\n");
                        Format($"    jmp {ExplorerPopupClose}");
                        break;
                    case "sort-1":
                    case "sort-2":
                    case "sort-3":
                    case "sort-4":
                        Format($"    movl ${action[^1]}, %eax");
                        Line("    call boot_file_explorer_sort_by_column");
                        Serial("boot_explorer_sort_text", "GUI explorer sort toggled\n");
                        Format($"    jmp {ExplorerPopupClose}");
                        break;
                    case "view-details":
                    case "view-names":
                    case "view-thumbnails":
                        EmitExplorerViewChange(ExplorerModeForMenuAction(action), ExplorerPopupClose);
                        break;
                    case "properties":
                        Line("    jmp boot_explorer_open_properties");
                        break;
                    default:
                        if (action == "OPEN")
                            Format($"    movl $0, {Address(ExplorerActionStatus)}");
                        Format($"    movl $EXPLORER_{action}, %eax");
                        Line("    jmp .Lexplorer_invoke_native");
                        break;
                }
            }
        }

        private void EmitExplorerNameActions()
        {
            Line("boot_explorer_name_key:");
            foreach ((int key, VisualEditorCommand command) in EditorShortcuts)
            {
                int code = (int)command;
                if (code < (int)VisualEditorCommand.SelectAll || code > (int)VisualEditorCommand.Redo)
                    continue;
                string next = $".Lexplorer_name_key_{key}";
                Format($"    cmpl ${key}, %eax");
                Format($"    jne {next}");
                Format($"    movl ${code}, %eax");
                Line("    jmp boot_gui_document_edit_command");
                Line($"{next}:");
            }
            Line("    jmp boot_gui_edit_key_multiline");

            Line($"{ExplorerPopupNameContext}:");
            Format($"    movl ${Address(ExplorerNameState)}, %eax");
            Line("    ret");

            Line($"{ExplorerPopupOpenName}:");
            Format($"    movl %eax, {Address(ExplorerPopupMode)}");
            Format($"    movl $0, {Address(ExplorerPopupError)}");
            Format($"    call {ExplorerPopupNameContext}");
            Line("    call boot_gui_edit_reset_context");
            EmitPinContext(ExplorerPopupNameContext);
            CompareMenu(ExplorerPopup.Rename, ".Lexplorer_name_focus");
            Line("    call boot_file_explorer_selected_name");
            Line("    testl %eax, %eax");
            Line("    jz .Lexplorer_name_focus");
            Line("    movl $1, %edx");
            Line("    call boot_gui_edit_load_document");
            Format($"    movl {Address("boot_gui_edit_input")}, %edx");
            Line("    xorl %eax, %eax");
            Line("    call boot_gui_document_set_selection");
            Line(".Lexplorer_name_focus:");
            Format($"    movl $1, {Address("boot_gui_edit_focused")}");
            EmitUnpinContext();
            Line("    call .Lexplorer_popup_center");
            Line("    jmp boot_view_redraw_scene");

            Line($"{ExplorerPopupCommit}:");
            EmitPinContext(ExplorerPopupNameContext);
            Format($"    movl ${Address("boot_gui_edit_input")}, %eax");
            CompareMenu(ExplorerPopup.Rename, ".Lexplorer_name_commit_folder");
            Line("    call boot_file_explorer_rename");
            Line("    jmp .Lexplorer_name_result");
            Line(".Lexplorer_name_commit_folder:");
            CompareMenu(ExplorerPopup.NewFile, ".Lexplorer_name_store_folder");
            Line("    call boot_file_explorer_make_file");
            Line("    jmp .Lexplorer_name_result");
            Line(".Lexplorer_name_store_folder:");
            Line("    call boot_file_explorer_new_folder");
            Line(".Lexplorer_name_result:");
            Line("    popl %ecx");
            Line("    pushl %eax");
            Line("    movl %ecx, %eax");
            Line("    call boot_gui_edit_use_context");
            Line("    popl %eax");
            Line("    cmpl $1, %eax");
            Line("    je .Lexplorer_name_committed");
            Line("    testl %eax, %eax");
            Line("    jnz .Lexplorer_name_store_error");
            Line("    movl $1, %eax");
            Line(".Lexplorer_name_store_error:");
            Format($"    movl %eax, {Address(ExplorerPopupError)}");
            Serial("boot_explorer_name_rejected_text", "GUI explorer name rejected\n");
            Format($"    jmp {ExplorerPopupRepaint}");
            Line(".Lexplorer_name_committed:");
            CompareMenu(ExplorerPopup.Rename, ".Lexplorer_name_created");
            Format($"    movl $EXPLORER_RENAMED, {Address(ExplorerActionStatus)}");
            Serial("boot_explorer_renamed_text", "GUI explorer item renamed\n");
            Line("    jmp .Lexplorer_name_close");
            Line(".Lexplorer_name_created:");
            CompareMenu(ExplorerPopup.NewFile, ".Lexplorer_name_folder_created");
            Format($"    movl $EXPLORER_FILE_CREATED, {Address(ExplorerActionStatus)}");
            Serial("boot_explorer_file_created_text", "GUI explorer file created\n");
            Line("    jmp .Lexplorer_name_close");
            Line(".Lexplorer_name_folder_created:");
            Format($"    movl $EXPLORER_FOLDER_CREATED, {Address(ExplorerActionStatus)}");
            Serial("boot_explorer_folder_created_text", "GUI explorer folder created\n");
            Line(".Lexplorer_name_close:");
            Line("    call boot_file_explorer_report_directory");
            Format($"    jmp {ExplorerPopupClose}");
        }

        private void EmitExplorerPopupPosition()
        {
            Line($"{ExplorerPopupSize}:");
            foreach (ExplorerMenu menu in ExplorerMenus)
                EmitSize(menu.Mode, menu.Bounds);
            EmitSize(ExplorerPopup.Properties, ExplorerPropertiesBounds);
            EmitDimensions(ExplorerNameBounds);

            Line(".Lexplorer_popup_center:");
            Format($"    call {ExplorerPopupSize}");
            Format($"    movl {Address("boot_gui_width")}, %ecx");
            Line("    subl %eax, %ecx");
            Line("    sarl $1, %ecx");
            Format($"    movl %ecx, {Address(ExplorerPopupX)}");
            Format($"    movl {Address("boot_gui_height")}, %ecx");
            Format($"    subl ${applicationTaskbarHeight}, %ecx");
            Line("    subl %edx, %ecx");
            Line("    sarl $1, %ecx");
            Format($"    movl %ecx, {Address(ExplorerPopupY)}");
            Line("    ret");

            Line($"{ExplorerPopupClamp}:");
            Format($"    call {ExplorerPopupSize}");
            Clamp("boot_gui_width", ExplorerPopupX, "%eax", 0);
            Clamp("boot_gui_height", ExplorerPopupY, "%edx", applicationTaskbarHeight);
            Line("    ret");

            Line($"{ExplorerPopupRepaint}:");
            Format($"    call {ExplorerPopupClamp}");
            Format($"    call {ExplorerPopupSize}");
            Line("    pushl %edx");
            Line("    pushl %eax");
            Format($"    pushl {Address(ExplorerPopupY)}");
            Format($"    pushl {Address(ExplorerPopupX)}");
            Line("    call boot_gui_update_begin");
            Line("    addl $16, %esp");
            Line("    call boot_view_paint_scene");
            Line("    jmp boot_gui_update_end");

            int menuBytes = ExplorerMenus.Max(menu => menu.Bounds.Width * menu.Bounds.Height * sizeof(int));
            updateBufferBytes = Math.Max(updateBufferBytes, Math.Max(menuBytes,
                ExplorerPropertiesBounds.Width * ExplorerPropertiesBounds.Height * sizeof(int)));

            void EmitSize(ExplorerPopup mode, Bounds bounds)
            {
                string next = $".Lexplorer_size_after_{mode}";
                CompareMenu(mode, next);
                EmitDimensions(bounds);
                Line($"{next}:");
            }

            void EmitDimensions(Bounds bounds)
            {
                Format($"    movl ${bounds.Width}, %eax");
                Format($"    movl ${bounds.Height}, %edx");
                Line("    ret");
            }

            void Clamp(string size, string position, string extent, int reserved)
            {
                Format($"    movl {Address(size)}, %ecx");
                Format($"    subl {extent}, %ecx");
                Format($"    subl ${reserved + ExplorerPopupMargin}, %ecx");
                Format($"    cmpl %ecx, {Address(position)}");
                string inside = ".Lexplorer_popup_inside_" + position;
                Format($"    jle {inside}");
                Format($"    movl %ecx, {Address(position)}");
                Line($"{inside}:");
                string aboveMinimum = ".Lexplorer_popup_minimum_" + position;
                Format($"    cmpl ${ExplorerPopupMargin}, {Address(position)}");
                Format($"    jge {aboveMinimum}");
                Format($"    movl ${ExplorerPopupMargin}, {Address(position)}");
                Line($"{aboveMinimum}:");
            }
        }

        private void EmitExplorerPopupData()
        {
            if (!HasExplorerContext)
                return;
            Line(".set EXPLORER_PATH_COPIED, 9");
            Line(".set EXPLORER_RENAMED, 10");
            Line(".set EXPLORER_FOLDER_CREATED, 11");
            Line(".set EXPLORER_FILE_CREATED, 12");
            Line(".balign 4");
            foreach (string state in new[] { ExplorerPopupMode, ExplorerPopupX, ExplorerPopupY, ExplorerPopupRow, ExplorerPopupError })
                Line($"{state}: .long 0");
            Line($"{ExplorerNameState}: .zero GUI_EDIT_STATE_SIZE");
            foreach (string name in new[] { "file", "folder", "background" })
                EmitText("boot_explorer_popup_open_" + name, $"GUI explorer context: {name}\n");
            EmitText("boot_explorer_path_copied_text", "GUI explorer path copied\n");
            EmitText("boot_explorer_sort_text", "GUI explorer sort toggled\n");
            EmitText("boot_explorer_properties_text", "GUI explorer properties opened\n");
            EmitText("boot_explorer_name_rejected_text", "GUI explorer name rejected\n");
            EmitText("boot_explorer_renamed_text", "GUI explorer item renamed\n");
            EmitText("boot_explorer_folder_created_text", "GUI explorer folder created\n");
            EmitText("boot_explorer_file_created_text", "GUI explorer file created\n");
        }
    }
}
