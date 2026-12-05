using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private readonly record struct ExplorerLiveBounds(string X, string Y, string? WidthGrowth, string? HeightGrowth);

        private static string ExplorerGrowthX(ApplicationView view) => ExplorerLabel(view, "growth_x");
        private static string ExplorerGrowthY(ApplicationView view) => ExplorerLabel(view, "growth_y");
        private static string ExplorerRightOrigin(ApplicationView view) => ExplorerLabel(view, "right_origin");
        private static string ExplorerBottomOrigin(ApplicationView view) => ExplorerLabel(view, "bottom_origin");
        private static string ExplorerPageRows(bool tree) => tree
            ? "boot_file_explorer_tree_rows_per_page" : "boot_file_explorer_item_rows_per_page";
        private static string ExplorerPaintingRow(ApplicationView view) => ExplorerLabel(view, "painting_row");

        private static ExplorerLiveBounds? ExplorerPartLiveBounds(ApplicationView view, Widget? part = null)
        {
            if (view.FileExplorerLayout?.ResponsiveRectangle is not { } rectangle)
                return null;

            var horizontal = part?.Design?.ExplorerHorizontalAnchor;
            var vertical = part?.Design?.ExplorerVerticalAnchor;
            return new ExplorerLiveBounds(
                horizontal == VisualExplorerHorizontalAnchor.Right ? ExplorerRightOrigin(view) : rectangle,
                vertical == VisualExplorerVerticalAnchor.Bottom ? ExplorerBottomOrigin(view) : rectangle + " + 4",
                part is null || horizontal == VisualExplorerHorizontalAnchor.Stretch ? ExplorerGrowthX(view) : null,
                part is null || vertical == VisualExplorerVerticalAnchor.Stretch ? ExplorerGrowthY(view) : null);
        }

        private void EmitExplorerLiveGeometry(ApplicationView view, FileExplorerGeometry grid, string rectangle)
        {
            EmitAxis(ConstraintX, ConstraintWidth, grid.Frame.Width, ExplorerGrowthX(view), ExplorerRightOrigin(view));
            EmitAxis(ConstraintY, ConstraintHeight, grid.Frame.Height, ExplorerGrowthY(view), ExplorerBottomOrigin(view));

            void EmitAxis(int position, int size, int authored, string growth, string endOrigin)
            {
                Format($"    movl {RectangleWord(rectangle, size)}, %eax");
                Format($"    subl ${authored}, %eax");
                Line("    xorl %ecx, %ecx");
                Line("    testl %eax, %eax");
                Line("    cmovl %ecx, %eax");
                Format($"    movl %eax, {Address(growth)}");
                Format($"    addl {RectangleWord(rectangle, position)}, %eax");
                Format($"    movl %eax, {Address(endOrigin)}");
            }
        }

        private void EmitExplorerPageGeometry(ApplicationView view, FileExplorerGeometry grid)
        {
            EmitPageRows(tree: true);
            Line("    pushl %eax");
            string list = ExplorerLabel(view, "list_page_geometry");
            string ready = ExplorerLabel(view, "item_page_geometry_ready");
            Format($"    cmpl ${ExplorerThumbnailView}, {Address(ExplorerViewMode)}");
            Format($"    jne {list}");
            EmitExplorerGalleryPageSize(view, grid);
            Line("    movl $1, %ecx");
            Line("    testl %eax, %eax");
            Line("    cmovz %ecx, %eax");
            Format($"    jmp {ready}");
            Line($"{list}:");
            EmitPageRows(tree: false);
            Line($"{ready}:");
            Line("    movl %eax, %edx");
            Line("    popl %eax");
            Line("    call boot_file_explorer_set_page_rows");

            void EmitPageRows(bool tree)
            {
                Format($"    movl ${grid.Pane(tree).Height - 24}, %eax");
                if (ExplorerPartLiveBounds(view, grid.PaneWidget(tree))?.HeightGrowth is { } growth && grid.Pane(tree).Height > 0)
                    Format($"    addl {Address(growth)}, %eax");
                Format($"    movl ${FileExplorerRowHeight}, %ecx");
                Line("    cltd");
                Line("    idivl %ecx");
                Line("    movl $1, %ecx");
                Line("    cmpl %ecx, %eax");
                Line("    cmovl %ecx, %eax");
                Format($"    movl ${ExplorerMaximumRows(tree)}, %ecx");
                Line("    cmpl %ecx, %eax");
                Line("    cmovg %ecx, %eax");
            }
        }

        private static int ExplorerMaximumRows(bool tree) => tree ? 65 : 64;

        private int ExplorerEmittedRows(ApplicationView view, FileExplorerGeometry grid, bool tree) =>
            grid.PaneWidget(tree) is { } part && ExplorerPartLiveBounds(view, part)?.HeightGrowth is not null
                ? ExplorerMaximumRows(tree) : grid.Rows(tree);

        private void EmitExplorerRowLimit(ApplicationView view, bool tree, int row, string done)
        {
            if (view.FileExplorerLayout is not { } grid || grid.PaneWidget(tree) is not { } part ||
                ExplorerPartLiveBounds(view, part)?.HeightGrowth is null)
                return;
            Format($"    cmpl ${row}, {Address(ExplorerPageRows(tree))}");
            Format($"    jbe {done}");
        }

        private void WithExplorerOrigins(ExplorerLiveBounds? live, Action paint)
        {
            if (live is not { } offset)
            {
                paint();
                return;
            }
            Format($"    pushl {Address("boot_gui_origin_x")}");
            Format($"    pushl {Address("boot_gui_origin_y")}");
            SetOrigin(offset.X, offset.Y);
            paint();
            Format($"    popl {Address("boot_gui_origin_y")}");
            Format($"    popl {Address("boot_gui_origin_x")}");
        }

        private void WithExplorerWidthShift(ExplorerLiveBounds? live, Action paint)
        {
            if (live?.WidthGrowth is not { } growth)
            {
                paint();
                return;
            }
            string origin = Address("boot_gui_origin_x");
            Format($"    pushl {origin}");
            Format($"    movl {Address(growth)}, %ecx");
            Format($"    addl %ecx, {origin}");
            paint();
            Format($"    popl {origin}");
        }

        private void DrawExplorerSurface(Bounds box, int color, int radius, ExplorerLiveBounds? live = null,
            bool growWidth = true, bool growHeight = true)
        {
            string? widthGrowth = growWidth ? live?.WidthGrowth : null;
            string? heightGrowth = growHeight ? live?.HeightGrowth : null;
            if (widthGrowth is null && heightGrowth is null)
            {
                DrawRoundedRectangle(box.X, box.Y, box.Width, box.Height, color, radius);
                return;
            }

            int corner = FitCornerRadius(box.Width, box.Height, radius);
            if (corner != 0)
            {
                if (!roundedBands.ContainsKey(corner))
                    roundedBands.Add(corner, RoundedCornerBands(corner));
                Format($"    pushl ${Address(RoundedTableLabel(corner))}");
                Push(corner);
            }
            Push(color);
            PushPosition(box.Height, heightGrowth);
            PushPosition(box.Width, widthGrowth);
            Push(box.Y, box.X);
            Line(corner == 0 ? "    call boot_gui_fill" : $"    call {RoundedFillLabel}");
            Line(corner == 0 ? "    addl $20, %esp" : "    addl $28, %esp");
        }

        private void EmitExplorerBoundsHitTest(ApplicationView view, Widget? part, Bounds bounds, string ifOutside,
            bool growWidth = false, bool growHeight = false, bool shiftXByWidth = false)
        {
            if (ExplorerPartLiveBounds(view, part) is not { } live)
            {
                EmitHitTest(bounds, ifOutside, view.Anchor);
                return;
            }

            TestAxis("%eax", bounds.X, bounds.Width, live.X, live.WidthGrowth, growWidth, shiftXByWidth);
            TestAxis("%edx", bounds.Y, bounds.Height, live.Y, live.HeightGrowth, growHeight, shift: false);

            void TestAxis(string pointer, int start, int extent, string origin, string? growth, bool stretch, bool shift)
            {
                Line($"    movl {pointer}, %ecx");
                Format($"    subl {Address(origin)}, %ecx");
                if (shift && growth is not null)
                    Format($"    subl {Address(growth)}, %ecx");
                Format($"    cmpl ${start}, %ecx");
                Format($"    jl {ifOutside}");
                if (stretch && growth is not null)
                    Format($"    subl {Address(growth)}, %ecx");
                Format($"    cmpl ${start + extent}, %ecx");
                Format($"    jge {ifOutside}");
            }
        }

        private void EmitExplorerUpdate(ApplicationView view, Bounds box, Widget? part = null)
        {
            if (ExplorerPartLiveBounds(view, part) is not { } live)
            {
                EmitRegionUpdate(box, anchor: view.Anchor);
                return;
            }
            if (!view.IsManagedWindow)
            {
                Line("    call boot_view_redraw_scene");
                return;
            }
            PushPosition(box.Height, live.HeightGrowth);
            PushPosition(box.Width, live.WidthGrowth);
            PushPosition(box.Y, live.Y);
            PushPosition(box.X, live.X);
            Line("    call boot_file_explorer_update_live_region");
            Line("    addl $16, %esp");
        }

        private void EmitExplorerLiveUpdate()
        {
            const int scratchBytes = 2 * 1024 * 1024;
            // Bound scratch memory by drawing large Explorer updates in bands.
            updateBufferBytes = Math.Max(updateBufferBytes, scratchBytes);
            Format($"""
                boot_file_explorer_update_live_region:
                    pushl %ebp
                    movl %esp, %ebp
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl 12(%ebp), %esi
                    movl 20(%ebp), %ebx
                    movl 16(%ebp), %ecx
                    testl %ecx, %ecx
                    jle .Lexplorer_update_live_done
                    movl ${scratchBytes / sizeof(int)}, %eax
                    xorl %edx, %edx
                    divl %ecx
                    pushl %eax
                .Lexplorer_update_band:
                    testl %ebx, %ebx
                    jle .Lexplorer_update_release_band
                    movl -16(%ebp), %edi
                    cmpl %edi, %ebx
                    cmovl %ebx, %edi
                    pushl %edi
                    pushl 16(%ebp)
                    pushl %esi
                    pushl 8(%ebp)
                    call boot_app_content_update_begin
                    addl $16, %esp
                    testl %eax, %eax
                    jz .Lexplorer_update_next
                    pushl %esi
                    pushl %ebp
                    call boot_view_paint_scene
                    popl %ebp
                    popl %esi
                    call boot_gui_update_end
                .Lexplorer_update_next:
                    addl %edi, %esi
                    subl %edi, %ebx
                    jmp .Lexplorer_update_band
                .Lexplorer_update_release_band:
                    addl $4, %esp
                .Lexplorer_update_live_done:
                    popl %edi
                    popl %esi
                    popl %ebx
                    leave
                    ret
                """);
        }
    }
}
