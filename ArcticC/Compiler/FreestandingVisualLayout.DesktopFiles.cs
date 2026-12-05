namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int DesktopFileWidth = 180;
        private const int DesktopFileHeight = 48;
        private const int DesktopFileBackground = 0x1B3B50;
        private const int DesktopFileSelectedBackground = 0x2F6372;
        private const int DesktopFolderIcon = 0xF5C771;
        private const int DesktopFileIcon = 0xCFE5F4;
        private const string DesktopFileCount = "boot_desktop_files_count";
        private DesktopFileGrid? desktopFileGrid;

        private sealed record DesktopFileGrid(Bounds First, int Rows, int Columns, Bounds Previous, Bounds Next)
        {
            internal int Capacity => Rows * Columns;
            internal int ColumnHeight => Rows * (First.Height + ShortcutGap) - ShortcutGap;
            internal Bounds Footer => Previous with { Width = Next.X + Next.Width - Previous.X };

            internal Bounds At(int slot) => First with
            {
                X = First.X + slot / Rows * (First.Width + ShortcutGap),
                Y = First.Y + slot % Rows * (First.Height + ShortcutGap),
            };
        }

        private static string DesktopTileState(string field) => Address($"boot_desktop_tile_{field}");

        private void DrawDesktopFiles(DesktopScene desktop)
        {
            if (!desktop.HasDesktopFiles)
                return;

            int shortcutRight = desktopShortcutLayouts.SelectMany(layout => layout.Items)
                .Select(item => item.Bounds.X + item.Bounds.Width).DefaultIfEmpty(0).Max();
            int left = Math.Max(225, shortcutRight + ShortcutMargin);
            int workspaceHeight = ScreenHeight - desktop.Taskbar.Height;
            int areaWidth = ScreenWidth - left - ShortcutMargin;
            int footerHeight = Math.Min(30, workspaceHeight / 4);
            int footerY = workspaceHeight - ShortcutMargin - footerHeight;
            int width = Math.Min(DesktopFileWidth, areaWidth);
            int height = Math.Min(DesktopFileHeight, footerY - ShortcutMargin - ShortcutGap);
            int rows = (footerY - ShortcutMargin) / (height + ShortcutGap);
            int columns = (areaWidth + ShortcutGap) / (width + ShortcutGap);
            int pageButtonWidth = Math.Min(112, (areaWidth - ShortcutGap) / 2);
            var grid = new DesktopFileGrid(new Bounds(left, ShortcutMargin, width, height), rows, columns,
                new Bounds(left, footerY, pageButtonWidth, footerHeight),
                new Bounds(left + pageButtonWidth + ShortcutGap, footerY, pageButtonWidth, footerHeight));
            desktopFileGrid = grid;
            updateBufferBytes = Math.Max(updateBufferBytes,
                Math.Max(width * grid.ColumnHeight, grid.Footer.Width * grid.Footer.Height) * sizeof(int));

            Line($$"""
                    movl {{Address(ContextShortcutSortLabel)}}, %eax
                    cmpl {{DesktopTileState("order")}}, %eax
                    je .Ldesktop_tile_refresh
                    movl %eax, {{DesktopTileState("order")}}
                    call boot_desktop_tile_reset_page
                .Ldesktop_tile_refresh:
                    call boot_desktop_files_refresh
                    movl {{DesktopTileState("page")}}, %ecx
                    testl %ecx, %ecx
                    jz .Ldesktop_tile_draw_begin
                    cmpl %eax, %ecx
                    jb .Ldesktop_tile_draw_begin
                    call boot_desktop_tile_reset_page
                .Ldesktop_tile_draw_begin:
                    pushl %esi
                    xorl %esi, %esi
                .Ldesktop_tile_draw_next:
                    movl %esi, %eax
                    addl {{DesktopTileState("page")}}, %eax
                    cmpl {{Address(DesktopFileCount)}}, %eax
                    jae .Ldesktop_tile_draw_paging
                    call boot_desktop_files_item
                    pushl %eax
                    pushl %edx
                    movl %ecx, %eax
                    call boot_desktop_tile_matches_selection
                    pushl %eax
                    movl %esi, %eax
                    call boot_desktop_tile_position
                    movl %eax, {{Address("boot_gui_origin_x")}}
                    movl %edx, {{Address("boot_gui_origin_y")}}
                    popl %eax
                    testl %eax, %eax
                    jz .Ldesktop_tile_unselected
                """);
            DrawRoundedRectangle(0, 0, width, height, DesktopFileSelectedBackground, radius: 8);
            Line("    jmp .Ldesktop_tile_icon");
            Line(".Ldesktop_tile_unselected:");
            DrawRoundedRectangle(0, 0, width, height, DesktopFileBackground, radius: 8);
            Line(".Ldesktop_tile_icon:");
            Line("    popl %edx");
            Line("    cmpl $1, %edx");
            Line("    jne .Ldesktop_tile_file_icon");
            int iconHeight = Math.Min(21, height - 6);
            int iconY = (height - iconHeight) / 2;
            DrawRoundedRectangle(11, iconY, 12, 9, DesktopFolderIcon, radius: 2);
            DrawRoundedRectangle(10, iconY + 5, 25, iconHeight - 5, DesktopFolderIcon, radius: 3);
            Line("    jmp .Ldesktop_tile_text");
            Line(".Ldesktop_tile_file_icon:");
            DrawRoundedRectangle(13, iconY, 19, iconHeight, DesktopFileIcon, radius: 3);
            DrawRectangle(17, iconY + 5, 11, 2, DesktopFileSelectedBackground);
            DrawRectangle(17, iconY + 9, 8, 2, DesktopFileSelectedBackground);
            Line(".Ldesktop_tile_text:");
            Line("    popl %eax");
            DrawFileDialogValue("%eax", 43, (height - CellHeight * 2) / 2, ShortcutForeground, (width - 51) / (CellWidth * 2));
            Line("    incl %esi");
            Format($"    cmpl ${grid.Capacity}, %esi");
            Line("    jb .Ldesktop_tile_draw_next");
            Line(".Ldesktop_tile_draw_paging:");
            Line("    popl %esi");
            SetOrigin(null, null);
            Format($"    cmpl $0, {DesktopTileState("page")}");
            Line("    je .Ldesktop_tile_skip_previous");
            DrawFileDialogButton(grid.Previous, "action-back", DesktopFileBackground, ShortcutForeground);
            Line(".Ldesktop_tile_skip_previous:");
            EmitDesktopFilesNextPageTest(".Ldesktop_tile_draw_done");
            DrawFileDialogButton(grid.Next, "action-next", DesktopFileBackground, ShortcutForeground);
            Line(".Ldesktop_tile_draw_done:");
        }

        private void EmitDesktopFilesRefresh()
        {
            if (desktopFileGrid is not null)
                Line("    call boot_desktop_tile_repaint_grid");
        }

        private void EmitDesktopFilesHitTests()
        {
            if (desktopFileGrid is not { } grid)
                return;

            const string done = ".Ldesktop_tile_hit_done";
            foreach (string flag in new[] { ContextPageLabel, "boot_shell_menu_open" })
            {
                Format($"    cmpl $0, {Address(flag)}");
                Format($"    jne {done}");
            }
            if (!HasManagedTerminal)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Format($"    jne {done}");
            }
            if (!HasWindowManager)
            {
                Format($"    cmpl $0, {Address("boot_application_active")}");
                Format($"    jne {done}");
            }
            if (desktopClock is not null)
            {
                Format($"    cmpl $0, {Address("boot_calendar_open")}");
                Format($"    jne {done}");
            }
            EmitHitTest(grid.Previous, ".Ldesktop_tile_hit_next_page", ScreenAnchor.TopLeft);
            Format($"    cmpl $0, {DesktopTileState("page")}");
            Format($"    je {done}");
            Format($"    subl ${grid.Capacity}, {DesktopTileState("page")}");
            Line("    jmp boot_desktop_tile_new_page");
            Line(".Ldesktop_tile_hit_next_page:");
            EmitHitTest(grid.Next, ".Ldesktop_tile_hit_slots", ScreenAnchor.TopLeft);
            // The test uses ECX so normal wallpaper/shortcut hit tests still receive the original mouse coordinates.
            EmitDesktopFilesNextPageTest(done);
            Format($"    movl %ecx, {DesktopTileState("page")}");
            Line("    jmp boot_desktop_tile_new_page");
            Line(".Ldesktop_tile_hit_slots:");

            for (int slot = 0; slot < grid.Capacity; slot++)
            {
                string next = FormattableString.Invariant($".Ldesktop_tile_hit_slot_{slot + 1}");
                EmitHitTest(grid.At(slot), next, ScreenAnchor.TopLeft);
                Format($"    movl {DesktopTileState("page")}, %ecx");
                Format($"    addl ${slot}, %ecx");
                Format($"    cmpl {Address(DesktopFileCount)}, %ecx");
                Format($"    jae {done}");
                Format($"    movl ${slot}, %eax");
                Line("    jmp boot_desktop_tile_press");
                Format($"{next}:");
            }
            Format($"{done}:");
        }

        private void EmitDesktopFilesNextPageTest(string ifUnavailable)
        {
            Format($"    movl {DesktopTileState("page")}, %ecx");
            Format($"    addl ${desktopFileGrid!.Capacity}, %ecx");
            Format($"    cmpl {Address(DesktopFileCount)}, %ecx");
            Format($"    jae {ifUnavailable}");
        }

        private void EmitDesktopFilesData()
        {
            if (desktopFileGrid is not { } grid)
                return;

            Line($$"""
                # Translate a slot on the visible page into its framebuffer coordinates.
                boot_desktop_tile_position:
                    xorl %edx, %edx
                    movl ${{grid.Rows}}, %ecx
                    divl %ecx
                    imull ${{grid.First.Width + ShortcutGap}}, %eax
                    addl ${{grid.First.X}}, %eax
                    imull ${{grid.First.Height + ShortcutGap}}, %edx
                    addl ${{grid.First.Y}}, %edx
                    ret

                # Compare the tagged text contents, because snapshot pointers can be reused after a catalog change.
                boot_desktop_tile_matches_selection:
                    cmpl {{DesktopTileState("kind")}}, %edx
                    jne .Ldesktop_tile_select_no_match
                    testl %edx, %edx
                    jz .Ldesktop_tile_select_no_match
                    movl (%eax), %ecx
                    cmpl {{DesktopTileState("path")}}, %ecx
                    jne .Ldesktop_tile_select_no_match
                    pushl %esi
                    pushl %edi
                    leal 4(%eax), %esi
                    movl ${{DesktopTileState("path")}} + 4, %edi
                    cld
                    repe cmpsb
                    sete %al
                    movzbl %al, %eax
                    popl %edi
                    popl %esi
                    ret
                .Ldesktop_tile_select_no_match:
                    xorl %eax, %eax
                    ret

                boot_desktop_tile_reset_page:
                    movl $0, {{DesktopTileState("page")}}
                boot_desktop_tile_clear_selection:
                    movl $-1, {{DesktopTileState("slot")}}
                    movl $0, {{DesktopTileState("kind")}}
                    ret

                boot_desktop_tile_clear_visual_selection:
                    cmpl $0, {{DesktopTileState("kind")}}
                    je .Ldesktop_tile_clear_visual_done
                    pushl %eax
                    pushl %edx
                    pushl %esi
                    movl {{DesktopTileState("slot")}}, %eax
                    call boot_desktop_tile_clear_selection
                    testl %eax, %eax
                    js .Ldesktop_tile_clear_visual_restore
                    call boot_desktop_tile_repaint
                .Ldesktop_tile_clear_visual_restore:
                    popl %esi
                    popl %edx
                    popl %eax
                .Ldesktop_tile_clear_visual_done:
                    ret

                boot_desktop_tile_new_page:
                    call boot_desktop_tile_clear_selection
                    call boot_desktop_tile_repaint_grid
                    jmp boot_view_press_complete

                # EAX is the clicked slot. EBX, ESI and EDI keep the slot and the validated snapshot item.
                boot_desktop_tile_press:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl %eax, %ebx
                    addl {{DesktopTileState("page")}}, %eax
                    call boot_desktop_files_item
                    testl %ecx, %ecx
                    jz .Ldesktop_tile_press_done
                    movl %ecx, %esi
                    movl %edx, %edi
                    movl %esi, %eax
                    call boot_desktop_tile_matches_selection
                    testl %eax, %eax
                    jz .Ldesktop_tile_select
                    movl ${{DesktopTileState("last_press")}}, %eax
                    call boot_desktop_click_is_double
                    testl %eax, %eax
                    jz .Ldesktop_tile_select

                    call boot_desktop_tile_clear_selection
                    movl %ebx, %eax
                    call boot_desktop_tile_repaint
                    movl ${{DesktopTileState("path")}}, %eax
                    movl %edi, %edx
                    popl %edi
                    popl %esi
                    popl %ebx
                    jmp boot_desktop_open_item

                .Ldesktop_tile_select:
                    movl (%esi), %ecx
                    cmpl $FS_PATH_MAX, %ecx
                    ja .Ldesktop_tile_press_done
                    pushl {{DesktopTileState("slot")}}
                    movl %ebx, {{DesktopTileState("slot")}}
                    movl %edi, {{DesktopTileState("kind")}}
                    movl ${{DesktopTileState("path")}}, %edi
                    movl %ecx, (%edi)
                    addl $4, %esi
                    addl $4, %edi
                    cld
                    rep movsb
                    movl ${{DesktopTileState("last_press")}}, %eax
                    call boot_desktop_click_record
                    popl %eax
                    cmpl $0, %eax
                    jl .Ldesktop_tile_repaint_current
                    cmpl %ebx, %eax
                    je .Ldesktop_tile_repaint_current
                    call boot_desktop_tile_repaint
                .Ldesktop_tile_repaint_current:
                    movl %ebx, %eax
                    call boot_desktop_tile_repaint
                .Ldesktop_tile_press_done:
                    popl %edi
                    popl %esi
                    popl %ebx
                    jmp boot_view_press_complete

                boot_desktop_tile_repaint:
                    call boot_desktop_tile_position
                    pushl ${{grid.First.Height}}
                    pushl ${{grid.First.Width}}
                    pushl %edx
                    pushl %eax
                    call boot_gui_update_begin
                    addl $16, %esp
                    call boot_view_paint_scene
                    jmp boot_gui_update_end
                """);

            Line("boot_desktop_tile_repaint_grid:");
            for (int column = 0; column < grid.Columns; column++)
                EmitRegionUpdate(grid.At(column * grid.Rows) with { Height = grid.ColumnHeight }, anchor: ScreenAnchor.TopLeft);
            EmitRegionUpdate(grid.Footer, anchor: ScreenAnchor.TopLeft);
            Line("    ret");

            Line(".balign 4");
            foreach (string field in new[] { "page", "last_press", "tick", "x", "y", "kind" })
                Line($"boot_desktop_tile_{field}: .long 0");
            Line("boot_desktop_tile_order: .long -1");
            Line("boot_desktop_tile_slot: .long -1");
            Line("boot_desktop_tile_path: .long 0");
            Line("    .space FS_PATH_MAX");
        }
    }
}
