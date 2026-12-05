namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int ExplorerGalleryPadding = 8;
        private const int ExplorerGalleryTileWidth = 128;
        private const int ExplorerGalleryTileHeight = 104;
        private const int ExplorerGalleryColumnPitch = ExplorerGalleryTileWidth + ExplorerGalleryPadding;
        private const int ExplorerGalleryRowPitch = ExplorerGalleryTileHeight + ExplorerGalleryPadding;
        private const int ExplorerGalleryArtworkSize = 64;

        private void EmitExplorerGalleryPageSize(ApplicationView view, FileExplorerGeometry grid)
        {
            if (grid.Items.Width <= 0 || grid.Items.Height <= 0)
            {
                Line("    xorl %eax, %eax");
                Line("    xorl %ecx, %ecx");
                return;
            }

            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, grid.PaneWidget(tree: false));
            EmitAxis(grid.Items.Width, live?.WidthGrowth, ExplorerGalleryColumnPitch);
            Line("    pushl %eax");
            EmitAxis(grid.Items.Height, live?.HeightGrowth, ExplorerGalleryRowPitch);
            Line("    popl %ecx");
            Line("    imull %ecx, %eax");

            // EAX is the number of whole tiles and ECX is the column count.
            void EmitAxis(int extent, string? growth, int pitch)
            {
                Format($"    movl ${extent - ExplorerGalleryPadding}, %eax");
                if (growth is not null)
                    Format($"    addl {Address(growth)}, %eax");
                Line("    xorl %edx, %edx");
                Line("    testl %eax, %eax");
                Line("    cmovs %edx, %eax");
                Format($"    movl ${pitch}, %ecx");
                Line("    divl %ecx");
            }
        }

        private void DrawExplorerGallery(ApplicationView view, FileExplorerGeometry grid, int foreground, int highlight, int spacing)
        {
            const int columns = -16;
            const int capacity = -20;
            const int originalX = -24;
            const int originalY = -28;
            const int kind = -32;
            string originX = Address("boot_gui_origin_x");
            string originY = Address("boot_gui_origin_y");
            string loop = ExplorerLabel(view, "gallery_next_tile");
            string advance = ExplorerLabel(view, "gallery_advance");
            string plain = ExplorerLabel(view, "gallery_unselected");
            string fallback = ExplorerLabel(view, "gallery_fallback_icon");
            string caption = ExplorerLabel(view, "gallery_caption");
            string done = ExplorerLabel(view, "gallery_paint_done");
            var tile = new Bounds(grid.Items.X + ExplorerGalleryPadding, grid.Items.Y + ExplorerGalleryPadding,
                ExplorerGalleryTileWidth, ExplorerGalleryTileHeight);

            Line("    pushl %ebp");
            Line("    movl %esp, %ebp");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            Line("    subl $20, %esp");
            Format($"    movl {originX}, %eax");
            Format($"    movl %eax, {originalX}(%ebp)");
            Format($"    movl {originY}, %eax");
            Format($"    movl %eax, {originalY}(%ebp)");
            EmitExplorerGalleryPageSize(view, grid);
            Format($"    movl %ecx, {columns}(%ebp)");
            Format($"    movl %eax, {capacity}(%ebp)");
            Line("    xorl %edi, %edi");

            Line($"{loop}:");
            Format($"    cmpl {capacity}(%ebp), %edi");
            Format($"    jae {done}");
            Format($"    movl {Address(ExplorerOffset(tree: false))}, %ebx");
            Line("    addl %edi, %ebx");
            Format($"    cmpl {Address(ExplorerCount(tree: false))}, %ebx");
            Format($"    jae {done}");
            Line("    movl %edi, %eax");
            Line("    xorl %edx, %edx");
            Format($"    divl {columns}(%ebp)");
            Format($"    imull ${ExplorerGalleryRowPitch}, %eax");
            Format($"    addl {originalY}(%ebp), %eax");
            Format($"    movl %eax, {originY}");
            SkipClipped("%eax", tile.Y, tile.Height, "boot_gui_clip_top", "boot_gui_clip_bottom");
            Format($"    imull ${ExplorerGalleryColumnPitch}, %edx");
            Format($"    addl {originalX}(%ebp), %edx");
            Format($"    movl %edx, {originX}");
            SkipClipped("%edx", tile.X, tile.Width, "boot_gui_clip_left", "boot_gui_clip_right");

            Line("    movl %ebx, %eax");
            Line("    call boot_file_explorer_item_row");
            Line("    testl %eax, %eax");
            Format($"    jz {done}");
            Line("    movl %eax, %esi");
            Format($"    movl %edx, {kind}(%ebp)");
            Line("    testl %ecx, %ecx");
            Format($"    je {plain}");
            DrawRoundedRectangle(tile.X, tile.Y, tile.Width, tile.Height, highlight, 6);
            Line($"{plain}:");
            Format($"    cmpl $EXPLORER_KIND_IMAGE, {kind}(%ebp)");
            Format($"    jne {fallback}");
            Line("    movl %ebx, %eax");
            Line("    call boot_file_explorer_item_thumbnail");
            Line("    testl %eax, %eax");
            Format($"    jz {fallback}");
            Line("    pushl %eax");
            Line("    pushl %ecx");
            Line("    pushl %edx");
            Format($"    movl ${ExplorerGalleryArtworkSize}, %eax");
            Line("    subl %ecx, %eax");
            Line("    shrl $1, %eax");
            Format($"    addl ${tile.Y + 4}, %eax");
            Line("    pushl %eax");
            Format($"    movl ${tile.Width}, %eax");
            Line("    subl %edx, %eax");
            Line("    shrl $1, %eax");
            Format($"    addl ${tile.X}, %eax");
            Line("    pushl %eax");
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
            Format($"    jmp {caption}");

            Line($"{fallback}:");
            Format($"    movl {kind}(%ebp), %edx");
            const int fallbackSize = 48;
            DrawExplorerKindIcon(view, "gallery_large_icon", new Bounds(tile.X + (tile.Width - fallbackSize) / 2,
                tile.Y + 4 + (ExplorerGalleryArtworkSize - fallbackSize) / 2, fallbackSize, fallbackSize));
            Line($"{caption}:");
            DrawExplorerGalleryCaption(view, tile, foreground, spacing);
            Line($"{advance}:");
            Line("    incl %edi");
            Format($"    jmp {loop}");
            Line($"{done}:");
            Format($"    movl {originalX}(%ebp), %eax");
            Format($"    movl %eax, {originX}");
            Format($"    movl {originalY}(%ebp), %eax");
            Format($"    movl %eax, {originY}");
            Line("    addl $20, %esp");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("    popl %ebp");

            void SkipClipped(string position, int start, int size, string clipStart, string clipEnd)
            {
                Format($"    leal {start}({position}), %ecx");
                Format($"    cmpl {Address(clipEnd)}, %ecx");
                Format($"    jge {advance}");
                Format($"    addl ${size}, %ecx");
                Format($"    cmpl {Address(clipStart)}, %ecx");
                Format($"    jle {advance}");
            }
        }

        private void DrawExplorerGalleryCaption(ApplicationView view, Bounds tile, int foreground, int spacing)
        {
            int columns = TextColumns(tile.Width - 16, 2, spacing);
            int ellipsis = Math.Min(3, columns);
            string x = FormattableString.Invariant($"${tile.X + 8}");
            int textY = tile.Y + 70;
            string scan = ExplorerLabel(view, "gallery_caption_scan");
            string nextByte = scan + "_next";
            string scanEnd = scan + "_end";
            string copy = ExplorerLabel(view, "gallery_caption_copy");
            string release = ExplorerLabel(view, "gallery_caption_release");
            string done = ExplorerLabel(view, "gallery_caption_done");

            DrawExplorerValue("%esi", x, textY, foreground, columns, spacing);
            Format($"""
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    subl $(FS_PATH_MAX + 8), %esp
                    movl (%esi), %edx
                    movl $FS_PATH_MAX, %ecx
                    cmpl %ecx, %edx
                    cmova %ecx, %edx
                    leal 4(%esi), %eax
                    addl %eax, %edx
                    movl ${columns}, %ecx
                    call {scan}
                    cmpl %edx, %eax
                    jae {release}

                    movl %eax, %esi
                    movl ${columns}, %ecx
                    call {scan}
                    xorl %ebx, %ebx
                    cmpl %edx, %eax
                    jae {copy}
                    movl ${ellipsis}, %ebx
                    movl %esi, %eax
                    movl ${columns - ellipsis}, %ecx
                    call {scan}
                {copy}:
                    subl %esi, %eax
                    movl %eax, %ecx
                    addl %ebx, %eax
                    movl %eax, (%esp)
                    leal 4(%esp), %edi
                    cld
                    rep movsb
                    movl %ebx, %ecx
                    movb $'.', %al
                    rep stosb
                    movl %esp, %eax
                """);
            DrawExplorerValue("%eax", x, textY + 2 * CellHeight, foreground, columns, spacing);
            Format($"""
                {release}:
                    addl $(FS_PATH_MAX + 8), %esp
                    popl %edi
                    popl %esi
                    popl %ebx
                    jmp {done}

                # Advance EAX by ECX whole UTF-8 glyphs without going past EDX.
                {scan}:
                    pushl %ebx
                    testl %ecx, %ecx
                    jz {scanEnd}
                    cmpl %edx, %eax
                    jae {scanEnd}
                {nextByte}:
                    incl %eax
                    cmpl %edx, %eax
                    jae {scanEnd}
                    movzbl (%eax), %ebx
                    andl $0xc0, %ebx
                    cmpl $0x80, %ebx
                    je {nextByte}
                    decl %ecx
                    jnz {nextByte}
                {scanEnd}:
                    popl %ebx
                    ret
                {done}:
                """);
        }

        private int explorerGalleryHitCount;

        private void EmitExplorerGalleryHitIndex(ApplicationView view, FileExplorerGeometry grid, string outside)
        {
            Widget? pane = grid.PaneWidget(tree: false);
            EmitExplorerPartHitTest(view, pane, grid.Items, outside, growWidth: true, growHeight: true);
            string key = ExplorerLabel(view, "gallery_hit_" + explorerGalleryHitCount++);
            string miss = key + "_miss";
            string found = key + "_found";
            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, pane);
            (string? xOrigin, string? yOrigin) = AnchorOrigin(view.Anchor);

            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %eax");
            Line("    pushl %edx");
            EmitExplorerGalleryPageSize(view, grid);
            Line("    pushl %eax");
            Line("    testl %eax, %eax");
            Format($"    jz {miss}");
            Line("    movl %ecx, %ebx");
            Line("    movl 8(%esp), %eax");
            EmitAxis(grid.Items.X, live?.X ?? xOrigin, ExplorerGalleryColumnPitch, ExplorerGalleryTileWidth);
            Line("    cmpl %ebx, %eax");
            Format($"    jae {miss}");
            Line("    movl %eax, %esi");
            Line("    movl 4(%esp), %eax");
            EmitAxis(grid.Items.Y, live?.Y ?? yOrigin, ExplorerGalleryRowPitch, ExplorerGalleryTileHeight);
            Line("    imull %ebx, %eax");
            Line("    addl %esi, %eax");
            Line("    cmpl (%esp), %eax");
            Format($"    jae {miss}");
            Format($"    addl {Address(ExplorerOffset(tree: false))}, %eax");
            Format($"    cmpl {Address(ExplorerCount(tree: false))}, %eax");
            Format($"    jae {miss}");
            Line("    movl 4(%esp), %edx");
            Line("    addl $12, %esp");
            Line("    popl %esi");
            Line("    popl %ebx");
            Format($"    jmp {found}");
            Line($"{miss}:");
            Line("    addl $4, %esp");
            Line("    popl %edx");
            Line("    popl %eax");
            Line("    popl %esi");
            Line("    popl %ebx");
            Format($"    jmp {outside}");
            Line($"{found}:");

            void EmitAxis(int start, string? origin, int pitch, int tileSize)
            {
                if (origin is not null)
                    Format($"    subl {Address(origin)}, %eax");
                Format($"    subl ${start + ExplorerGalleryPadding}, %eax");
                Format($"    jl {miss}");
                Line("    xorl %edx, %edx");
                Format($"    movl ${pitch}, %ecx");
                Line("    divl %ecx");
                Format($"    cmpl ${tileSize}, %edx");
                Format($"    jae {miss}");
            }
        }
    }
}
