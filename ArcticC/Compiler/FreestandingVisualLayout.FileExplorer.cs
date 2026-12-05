using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int FileExplorerWidth = 880;
    private const int FileExplorerHeight = 446;
    private const int FileExplorerMinimumWidth = 720;
    private const int FileExplorerMinimumHeight = 410;
    private const int FileExplorerRows = 10;
    private const int FileExplorerRowHeight = 28;
    private const int FileExplorerIndent = 12;
    private const int FileExplorerIndentLimit = 9;
    private const int FileExplorerArrowWidth = 20;

    private sealed partial class LayoutMeasure
    {
        private Widget MeasureFileExplorer(VisualDesignNode node, int availableWidth, int foreground, int background)
        {
            int width = node.Width ?? Math.Min(FileExplorerWidth, availableWidth);
            int height = node.Height ?? FileExplorerHeight;
            if (width < FileExplorerMinimumWidth || width > availableWidth || height is < FileExplorerMinimumHeight or > 580)
                throw Error("FileExplorer requires at least 720 pixels of width and a height from 410 to 580 pixels.");
            return new Widget(width, height, 0, background, null, foreground, 2, null, [], null, node.Role, Design: node);
        }
    }

    private readonly record struct FileExplorerGeometry(Bounds Frame)
    {
        private int TreeWidth => Math.Clamp(Frame.Width / 3, 224, 276);
        internal Bounds Up => Box(12, 10, 52, 36);
        internal Bounds Path => Box(74, 10, Frame.Width - 86, 36);
        internal Bounds Tree => Box(12, 55, TreeWidth, 306);
        internal Bounds Items => Box(24 + TreeWidth, 55, Frame.Width - TreeWidth - 36, 306);
        internal int FooterY => Frame.Y + Frame.Height - 40;
        internal Bounds Pane(bool tree) => tree ? Tree : Items;
        internal Bounds Row(bool tree, int index)
        {
            Bounds pane = Pane(tree);
            return new Bounds(pane.X + 2, pane.Y + 24 + index * FileExplorerRowHeight, pane.Width - 4, FileExplorerRowHeight);
        }
        internal Bounds Page(bool tree, bool next) => new(Pane(tree).X + (next ? 50 : 2), FooterY, 42, 30);
        private Bounds Box(int x, int y, int width, int height) => new(Frame.X + x, Frame.Y + y, width, height);
    }

    private sealed partial class AssemblyOutput
    {
        private const string ExplorerOpenError = "boot_file_explorer_open_error";
        private const string ExplorerPathPrefix = "boot_file_explorer_path_prefix";
        private const string ExplorerPathLabel = "boot_file_explorer_path";
        private bool emittedFileExplorerHelpers;

        private static string ExplorerLabel(ApplicationView view, string action) =>
            FormattableString.Invariant($"boot_file_explorer_view_{view.Id}_{action}");

        private static string ExplorerOffset(bool tree) => tree ? "boot_file_explorer_tree_offset" : "boot_file_explorer_item_offset";
        private static string ExplorerCount(bool tree) => tree ? "boot_file_explorer_tree_count" : "boot_file_explorer_item_count";

        private void DrawFileExplorer(Widget widget, int x, int y)
        {
            if (drawingApplication is not { IsWorkspace: false, FileExplorerBounds: null } view)
                throw new NativeCompilationException("Place one FileExplorer in a centered desktop application Window or Form.");

            var frame = new Bounds(x, y, widget.Width, widget.Height);
            view.FileExplorerBounds = frame;
            var grid = new FileExplorerGeometry(frame);
            int foreground = widget.Foreground;
            int background = widget.Background ?? 0x172C42;
            int paneInk = ExplorerMix(background, foreground, 9);
            int chrome = ExplorerMix(background, foreground, 17);
            int highlight = ExplorerMix(background, 0x357D99, 60);
            int spacing = widget.PreferredLetterSpacing ?? DefaultLetterSpacing(2);
            string offline = ExplorerLabel(view, "offline");
            string footer = ExplorerLabel(view, "footer");
            string rowsDone = ExplorerLabel(view, "rows_done");
            string noError = ExplorerLabel(view, "no_error");

            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            DrawRoundedRectangle(x, y, widget.Width, widget.Height, background, 10);
            DrawRoundedRectangle(grid.Path.X, grid.Path.Y, grid.Path.Width, grid.Path.Height, paneInk, 6);
            DrawExplorerPane(grid.Tree, "Mape", paneInk, chrome, foreground, spacing);
            DrawExplorerPane(grid.Items, "Vsebina", paneInk, chrome, foreground, spacing);
            Line("    call boot_file_explorer_refresh");
            Line("    movl %eax, %ebx");
            DrawExplorerValue($"${Address(ExplorerPathLabel)}", FormattableString.Invariant($"${grid.Path.X + 12}"),
                grid.Path.Y + 10, foreground, TextColumns(grid.Path.Width - 24, 2, spacing), spacing);
            Line("    testl %ebx, %ebx");
            Format($"    jz {offline}");
            for (int row = 0; row < FileExplorerRows; row++)
                DrawExplorerTreeRow(view, grid.Row(tree: true, row), row, foreground, highlight, spacing);
            for (int row = 0; row < FileExplorerRows; row++)
                DrawExplorerItemRow(view, grid.Row(tree: false, row), row, foreground, highlight, spacing);
            Format($"    cmpl $0, {Address(ExplorerCount(tree: false))}");
            Format($"    jne {rowsDone}");
            DrawExplorerText("Mapa je prazna.", grid.Items.X + 12, grid.Items.Y + 42, foreground, spacing);
            Format($"{rowsDone}:");
            Format($"    jmp {footer}");
            Format($"{offline}:");
            DrawExplorerText("Trajni disk ni priklopljen.", grid.Items.X + 12, grid.Items.Y + 42, foreground, spacing);
            Format($"{footer}:");
            DrawExplorerButton(view, grid.Up, "up", "action-up", chrome, paneInk, foreground, () =>
            {
                Format($"    cmpl $1, {Address(ExplorerPathLabel)}");
                Format($"    jle {ExplorerLabel(view, "up_disabled")}");
            });
            foreach (bool tree in new[] { true, false })
            {
                DrawExplorerPage(view, grid, tree, next: false, chrome, paneInk, foreground);
                DrawExplorerPage(view, grid, tree, next: true, chrome, paneInk, foreground);
            }
            Format($"    cmpl $0, {Address(ExplorerOpenError)}");
            Format($"    je {noError}");
            DrawExplorerText("Datoteke ni mogoče odpreti.", grid.Items.X + 110, grid.FooterY + 7, foreground, spacing);
            Format($"{noError}:");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
        }

        private void DrawExplorerPane(Bounds pane, string caption, int background, int header, int foreground, int spacing)
        {
            DrawRoundedRectangle(pane.X, pane.Y, pane.Width, pane.Height, background, 5);
            DrawRoundedRectangle(pane.X, pane.Y, pane.Width, 24, header, 5);
            DrawExplorerText(caption, pane.X + 10, pane.Y + 4, foreground, spacing);
        }

        private void DrawExplorerTreeRow(ApplicationView view, Bounds bounds, int row, int foreground, int highlight, int spacing)
        {
            string end = ExplorerLabel(view, $"tree_row_{row}_done");
            string noArrow = ExplorerLabel(view, $"tree_row_{row}_no_arrow");
            string expanded = ExplorerLabel(view, $"tree_row_{row}_expanded");
            string folder = ExplorerLabel(view, $"tree_row_{row}_folder");
            string name = ExplorerLabel(view, $"tree_row_{row}_name");
            ExplorerRowIndex(tree: true, row);
            Line("    call boot_file_explorer_tree_row");
            Line("    testl %eax, %eax");
            Format($"    jz {end}");
            Line("    movl %eax, %esi");
            Line("    movl %ecx, %edi");
            ExplorerIndentPixels();
            Line("    movl %edx, %ebx");
            DrawExplorerSelection(view, bounds, $"tree_{row}", highlight, tree: true);

            Line("    testl $2, %edi");
            Format($"    jz {noArrow}");
            Line("    testl $4, %edi");
            Format($"    jnz {expanded}");
            DrawExplorerRowIcon("action-next", bounds.X + 1, bounds.Y + 2, "%ebx", foreground);
            Format($"    jmp {noArrow}");
            Format($"{expanded}:");
            DrawExplorerRowIcon("action-down", bounds.X + 1, bounds.Y + 2, "%ebx", foreground);
            Format($"{noArrow}:");
            Line("    testl %ebx, %ebx");
            Format($"    jnz {folder}");
            DrawExplorerRowIcon("disk", bounds.X + 24, bounds.Y + 2, "%ebx");
            Format($"    jmp {name}");
            Format($"{folder}:");
            DrawExplorerRowIcon("files", bounds.X + 24, bounds.Y + 2, "%ebx");
            Format($"{name}:");

            // Reserve the space consumed by indents, including on the deepest visible folders.
            int advance = TextAdvance(2, spacing);
            Format($"    movl ${bounds.Width - 56 - 2 * CellWidth}, %eax");
            Line("    subl %ebx, %eax");
            Line("    xorl %edx, %edx");
            Format($"    movl ${advance}, %ecx");
            Line("    divl %ecx");
            Line("    incl %eax");
            Format($"    leal {bounds.X + 52}(%ebx), %ecx");
            DrawExplorerValue("%esi", "%ecx", bounds.Y + 6, foreground, "%eax", spacing);
            Format($"{end}:");
        }

        private void DrawExplorerItemRow(ApplicationView view, Bounds bounds, int row, int foreground, int highlight, int spacing)
        {
            string end = ExplorerLabel(view, $"item_row_{row}_done");
            string folder = ExplorerLabel(view, $"item_row_{row}_folder");
            string package = ExplorerLabel(view, $"item_row_{row}_package");
            string name = ExplorerLabel(view, $"item_row_{row}_name");
            ExplorerRowIndex(tree: false, row);
            Line("    call boot_file_explorer_item_row");
            Line("    testl %eax, %eax");
            Format($"    jz {end}");
            Line("    movl %eax, %esi");
            Line("    movl %edx, %ebx");
            Line("    movl %ecx, %edi");
            DrawExplorerSelection(view, bounds, $"item_{row}", highlight, tree: false);
            Line("    cmpl $FS_DIRECTORY, %ebx");
            Format($"    je {folder}");
            Line("    cmpl $FS_BINARY, %ebx");
            Format($"    je {package}");
            DrawSystemIcon(new Bounds(bounds.X + 5, bounds.Y + 2, 24, 24), "note");
            Format($"    jmp {name}");
            Format($"{folder}:");
            DrawSystemIcon(new Bounds(bounds.X + 5, bounds.Y + 2, 24, 24), "files");
            Format($"    jmp {name}");
            Format($"{package}:");
            DrawSystemIcon(new Bounds(bounds.X + 5, bounds.Y + 2, 24, 24), "apps");
            Format($"{name}:");
            DrawExplorerValue("%esi", FormattableString.Invariant($"${bounds.X + 36}"), bounds.Y + 6,
                foreground, TextColumns(bounds.Width - 44, 2, spacing), spacing);
            Format($"{end}:");
        }

        private void DrawExplorerSelection(ApplicationView view, Bounds bounds, string key, int highlight, bool tree)
        {
            string done = ExplorerLabel(view, key + "_unselected");
            Line(tree ? "    testl $1, %edi" : "    testl %edi, %edi");
            Format($"    jz {done}");
            DrawRoundedRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, highlight, 5);
            Format($"{done}:");
        }

        private void DrawExplorerPage(ApplicationView view, FileExplorerGeometry grid, bool tree, bool next,
            int active, int disabled, int foreground)
        {
            string key = (tree ? "tree" : "item") + (next ? "_next" : "_previous");
            DrawExplorerButton(view, grid.Page(tree, next), key, next ? "action-next" : "action-back", active, disabled,
                foreground, () => ExplorerPageDisabled(tree, next, ExplorerLabel(view, key + "_disabled")));
        }

        private void DrawExplorerButton(ApplicationView view, Bounds box, string key, string icon, int active,
            int disabled, int foreground, Action jumpWhenDisabled)
        {
            string dim = ExplorerLabel(view, key + "_disabled");
            string done = ExplorerLabel(view, key + "_face_done");
            jumpWhenDisabled();
            DrawRoundedRectangle(box.X, box.Y, box.Width, box.Height, active, 6);
            DrawSystemIcon(box, icon, foreground);
            Format($"    jmp {done}");
            Format($"{dim}:");
            DrawRoundedRectangle(box.X, box.Y, box.Width, box.Height, disabled, 6);
            DrawSystemIcon(box, icon, ExplorerMix(disabled, foreground, 52));
            Format($"{done}:");
        }

        private void ExplorerPageDisabled(bool tree, bool next, string destination)
        {
            if (next)
            {
                Format($"    movl {Address(ExplorerOffset(tree))}, %ecx");
                Format($"    addl ${FileExplorerRows}, %ecx");
                Format($"    cmpl {Address(ExplorerCount(tree))}, %ecx");
                Format($"    jae {destination}");
            }
            else
            {
                Format($"    cmpl $0, {Address(ExplorerOffset(tree))}");
                Format($"    je {destination}");
            }
        }

        private void DrawExplorerRowIcon(string name, int x, int y, string indent, int? foreground = null)
        {
            WidgetImage icon = GetBuiltInIcon(name, foreground);
            string data = RegisterWidgetImage(icon);
            Format($"    leal {x + (24 - icon.Width) / 2}({indent}), %eax");
            Format($"    pushl ${Address(data)}");
            Push(icon.Height, icon.Width, y + (24 - icon.Height) / 2);
            Line("    pushl %eax");
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
        }

        private void DrawExplorerText(string text, int x, int y, int color, int spacing) =>
            DrawText(text, y, color, 2, FormattableString.Invariant($"${x}"), spacing);

        private void DrawExplorerValue(string value, string x, int y, int color, int columns, int spacing) =>
            DrawExplorerValue(value, x, y, color, FormattableString.Invariant($"${columns}"), spacing);

        private void DrawExplorerValue(string value, string x, int y, int color, string columns, int spacing)
        {
            Push(spacing);
            Format($"    pushl {columns}");
            Push(color);
            Format($"    pushl {value}");
            Push(y);
            Format($"    pushl {x}");
            Line("    call .Lfile_explorer_draw_text");
            Line("    addl $24, %esp");
        }

        private void ExplorerRowIndex(bool tree, int row)
        {
            Format($"    movl {Address(ExplorerOffset(tree))}, %eax");
            if (row != 0)
                Format($"    addl ${row}, %eax");
        }

        private void ExplorerIndentPixels()
        {
            Format($"    movl ${FileExplorerIndentLimit}, %eax");
            Line("    cmpl %eax, %edx");
            Line("    cmova %eax, %edx");
            Format($"    imull ${FileExplorerIndent}, %edx");
        }

        private static int ExplorerMix(int background, int foreground, int percent)
        {
            int result = 0;
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int from = background >> shift & 255;
                int to = foreground >> shift & 255;
                result |= (from + (to - from) * percent / 100) << shift;
            }
            return result;
        }

        private void EmitFileExplorerInput(ApplicationView view)
        {
            if (view.FileExplorerBounds is not { } frame)
                return;

            var grid = new FileExplorerGeometry(frame);
            string outside = ExplorerLabel(view, "outside");
            string redraw = ExplorerLabel(view, "repaint");
            string navigate = ExplorerLabel(view, "navigate");
            string cancel = ExplorerLabel(view, "cancel_click");
            string notUp = ExplorerLabel(view, "not_up");
            string open = ExplorerLabel(view, "open_file");
            EmitHitTest(frame, outside, view.Anchor);
            EmitHitTest(grid.Up, notUp, view.Anchor);
            Line("    call boot_file_explorer_parent");
            Line("    testl %eax, %eax");
            Format($"    jnz {navigate}");
            Format($"    jmp {cancel}");
            Format($"{notUp}:");
            foreach (bool tree in new[] { true, false })
            {
                EmitExplorerPageHit(view, grid, tree, next: false, redraw, cancel);
                EmitExplorerPageHit(view, grid, tree, next: true, redraw, cancel);
            }
            for (int row = 0; row < FileExplorerRows; row++)
                EmitExplorerTreeHit(view, grid.Row(tree: true, row), row, navigate, cancel);
            for (int row = 0; row < FileExplorerRows; row++)
            {
                string next = ExplorerLabel(view, $"different_item_{row}");
                EmitHitTest(grid.Row(tree: false, row), next, view.Anchor);
                ExplorerRowIndex(tree: false, row);
                Line("    call boot_file_explorer_item_press");
                Line("    cmpl $2, %eax");
                Format($"    je {open}");
                Line("    cmpl $1, %eax");
                Format($"    je {navigate}");
                Format($"    jmp {cancel}");
                Format($"{next}:");
            }
            Format($"{cancel}:");
            Line("    call boot_file_explorer_cancel_click");
            Line("    jmp boot_view_press_complete");
            Format($"{open}:");
            Line("    call boot_file_explorer_open_file");
            Line("    testl %eax, %eax");
            Line("    jnz boot_view_press_complete");
            Format($"    movl $1, {Address(ExplorerOpenError)}");
            Format($"    jmp {redraw}");
            Format($"{navigate}:");
            Format($"    movl $0, {Address(ExplorerOpenError)}");
            Line("    call boot_file_explorer_report_directory");
            Format($"{redraw}:");
            EmitRegionUpdate(frame, anchor: view.Anchor);
            Line("    call boot_view_move_cursor");
            Line("    jmp boot_view_press_complete");
            Format($"{outside}:");
        }

        private void EmitExplorerTreeHit(ApplicationView view, Bounds bounds, int row, string navigate, string cancel)
        {
            string next = ExplorerLabel(view, $"different_tree_{row}");
            string missing = ExplorerLabel(view, $"missing_tree_{row}");
            string press = ExplorerLabel(view, $"press_tree_{row}");
            EmitHitTest(bounds, next, view.Anchor);
            Line("    pushl %eax");
            ExplorerRowIndex(tree: true, row);
            Line("    pushl %eax");
            Line("    call boot_file_explorer_tree_row");
            Line("    testl %eax, %eax");
            Format($"    jz {missing}");
            ExplorerIndentPixels();
            Format($"    addl ${bounds.X + 1}, %edx");
            Line("    movl 4(%esp), %eax");
            if (AnchorOrigin(view.Anchor).X is { } origin)
                Format($"    subl {Address(origin)}, %eax");
            Line("    subl %edx, %eax");
            Line("    xorl %edx, %edx");
            Line("    testl $2, %ecx");
            Format($"    jz {press}");
            Format($"    cmpl ${FileExplorerArrowWidth}, %eax");
            Line("    setb %dl");
            Format($"{press}:");
            Line("    popl %eax");
            Line("    addl $4, %esp");
            Line("    call boot_file_explorer_tree_press");
            Line("    testl %eax, %eax");
            Format($"    jnz {navigate}");
            Format($"    jmp {cancel}");
            Format($"{missing}:");
            Line("    addl $8, %esp");
            Format($"    jmp {cancel}");
            Format($"{next}:");
        }

        private void EmitExplorerPageHit(ApplicationView view, FileExplorerGeometry grid, bool tree, bool next,
            string redraw, string cancel)
        {
            string after = ExplorerLabel(view, $"skip_{(tree ? "tree" : "item")}_{(next ? "next" : "previous")}_press");
            EmitHitTest(grid.Page(tree, next), after, view.Anchor);
            ExplorerPageDisabled(tree, next, cancel);
            string operation = next ? "addl" : "subl";
            Format($"    {operation} ${FileExplorerRows}, {Address(ExplorerOffset(tree))}");
            Format($"    movl $0, {Address(ExplorerOpenError)}");
            Line("    call boot_file_explorer_cancel_click");
            Format($"    jmp {redraw}");
            Format($"{after}:");
        }

        private void EmitFileExplorerActions(ApplicationView view)
        {
            if (view.FileExplorerBounds is null || emittedFileExplorerHelpers)
                return;
            emittedFileExplorerHelpers = true;
            Format($$"""
                boot_file_explorer_report_directory:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl ${{Address(ExplorerPathLabel)}}, %esi
                    movl (%esi), %ebx
                    testl %ebx, %ebx
                    jz .Lfile_explorer_report_done
                    cmpl $FS_PATH_MAX, %ebx
                    ja .Lfile_explorer_report_done
                    movl ${{Address("boot_file_explorer_reported_path")}}, %edi
                    cmpl (%edi), %ebx
                    jne .Lfile_explorer_report_changed
                    addl $4, %esi
                    addl $4, %edi
                    movl %ebx, %ecx
                    cld
                    repe cmpsb
                    je .Lfile_explorer_report_done
                .Lfile_explorer_report_changed:
                    movl ${{Address(ExplorerPathLabel)}}, %esi
                    movl ${{Address("boot_file_explorer_reported_path")}}, %edi
                    leal 4(%ebx), %ecx
                    cld
                    rep movsb
                """);
            Serial(ExplorerPathPrefix, "GUI file explorer directory: ");
            Format($"    movl $({Address("boot_file_explorer_reported_path")} + 4), %esi");
            Line("    movl %ebx, %ecx");
            Line("    call boot_write_bytes");
            Line("    movb $10, %al");
            Line("    call boot_write_byte");
            Line(".Lfile_explorer_report_done:");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("    ret");

            // Keep complete UTF-8 characters when a path or filename exceeds a pane's width.
            Line("""
                .Lfile_explorer_draw_text:
                    pushl %ebp
                    movl %esp, %ebp
                    pushl %esi
                    pushl %edi
                    subl $FS_PATH_MAX + 1, %esp
                    movl 16(%ebp), %esi
                    testl %esi, %esi
                    jz .Lfile_explorer_text_return
                    movl 24(%ebp), %ecx
                    testl %ecx, %ecx
                    jle .Lfile_explorer_text_return
                    movl (%esi), %eax
                    movl $FS_PATH_MAX, %edx
                    cmpl %edx, %eax
                    cmova %edx, %eax
                    addl $4, %esi
                    leal (%esi,%eax), %edx
                    movl %esp, %edi
                    cld
                .Lfile_explorer_text_character:
                    cmpl %edx, %esi
                    jae .Lfile_explorer_text_done
                    testl %ecx, %ecx
                    jz .Lfile_explorer_text_done
                    movsb
                    decl %ecx
                .Lfile_explorer_text_continuation:
                    cmpl %edx, %esi
                    jae .Lfile_explorer_text_done
                    movb (%esi), %al
                    andb $0xc0, %al
                    cmpb $0x80, %al
                    jne .Lfile_explorer_text_character
                    movsb
                    jmp .Lfile_explorer_text_continuation
                .Lfile_explorer_text_done:
                    movb $0, (%edi)
                    movl %esp, %eax
                    pushl 28(%ebp)
                    pushl $2
                    pushl 20(%ebp)
                    pushl %eax
                    pushl 12(%ebp)
                    pushl 8(%ebp)
                    call boot_gui_text_spaced
                .Lfile_explorer_text_return:
                    leal -8(%ebp), %esp
                    popl %edi
                    popl %esi
                    leave
                    ret
                .balign 4
                """);
            Format($"{ExplorerOpenError}: .long 0");
            Line("boot_file_explorer_reported_path: .zero 4 + FS_PATH_MAX");
            EmitText(ExplorerPathPrefix, "GUI file explorer directory: ");
        }
    }
}
