using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int CanvasColumns = 40;
    private const int CanvasRows = 28;

    private sealed partial class LayoutMeasure
    {
        private Widget MeasurePixelCanvas(VisualDesignNode node, int availableWidth)
        {
            int width = node.Width ?? 480;
            int height = node.Height ?? 336;
            if (width > availableWidth || width < 160 || width > 640 || width % CanvasColumns != 0 ||
                height < 112 || height > 448 || height % CanvasRows != 0)
                throw Error("A PixelCanvas needs a width from 160 to 640 divisible by 40 and a height from 112 to 448 divisible by 28.");
            return new Widget(width, height, 0, null, null, TextColor, 1, null, [], null, node.Role, Design: node);
        }
    }

    private sealed partial class AssemblyOutput
    {
        private void DrawPixelCanvas(Widget widget, int x, int y)
        {
            if (drawingApplication is not { PixelCanvas: null } view)
                throw new NativeCompilationException("A desktop application Window can contain one PixelCanvas.");
            bool readOnly = widget.Design!.CanvasReadOnly;
            view.PixelCanvas = (new Bounds(x, y, widget.Width, widget.Height), readOnly);
            Push(readOnly ? 1 : 0, widget.Height / CanvasRows, widget.Width / CanvasColumns, y, x);
            Line("    call boot_pixel_tools_draw");
            Line("    addl $20, %esp");
        }

        private void EmitPixelCanvasHit(ApplicationView view)
        {
            if (view.PixelCanvas is not { ReadOnly: false } canvas)
                return;
            string outside = view.PaintPointLabel + "_outside";
            EmitHitTest(canvas.Bounds, outside, view.Anchor);
            Line("    call boot_pixel_tools_begin_stroke");
            Format($"    call {view.PaintPointLabel}");
            Line("    jmp boot_view_press_complete");
            Format($"{outside}:");
        }

        private void EmitPixelCanvasPointerPress()
        {
            if (applicationViews.Any(view => view.PixelCanvas is { ReadOnly: false }))
                Line("    call boot_pixel_tools_end_stroke");
        }

        private void EmitPixelCanvasMotion()
        {
            ApplicationView[] editable = applicationViews.Where(view => view.PixelCanvas is { ReadOnly: false }).ToArray();
            if (editable.Length == 0)
                return;
            Format($"    testb $1, {Address("boot_gui_buttons_down")}");
            Line("    jz boot_pixel_motion_done");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    jne boot_pixel_motion_done");
            if (desktopClock is not null)
            {
                Format($"    cmpl $0, {Address("boot_calendar_open")}");
                Line("    jne boot_pixel_motion_done");
            }
            foreach (ApplicationView view in editable)
            {
                string next = view.PaintPointLabel + "_motion_next";
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                if (view.IsManagedWindow)
                {
                    EmitLoadWindowPointer();
                    Line("    call boot_app_content_contains_pointer");
                    Line("    testl %ecx, %ecx");
                    Line("    jz boot_pixel_motion_done");
                }
                Format($"    call {view.PaintPointLabel}");
                Line("    jmp boot_pixel_motion_done");
                Format($"{next}:");
            }
            Line("boot_pixel_motion_done:");
        }

        private void EmitPixelCanvasActions()
        {
            foreach (ApplicationView view in applicationViews)
            {
                if (view.PixelCanvas is not { ReadOnly: false } canvas)
                    continue;
                Bounds bounds = canvas.Bounds;
                int cellWidth = bounds.Width / CanvasColumns;
                int cellHeight = bounds.Height / CanvasRows;
                (string? xOrigin, string? yOrigin) = AnchorOrigin(view.Anchor);
                string noChange = view.PaintPointLabel + "_unchanged";
                Format($"{view.PaintPointLabel}:");
                Push(cellHeight, cellWidth);
                RelativeMouse("boot_gui_mouse_y", bounds.Y, yOrigin);
                RelativeMouse("boot_gui_mouse_x", bounds.X, xOrigin);
                Line("    call boot_pixel_tools_mark");
                Line("    addl $16, %esp");
                Line("    testl %eax, %eax");
                Format($"    jz {noChange}");
                Push(cellHeight, cellWidth);
                AbsoluteCell("%edx", bounds.Y, yOrigin);
                AbsoluteCell("%ecx", bounds.X, xOrigin);
                if (view.IsManagedWindow)
                    EmitViewportUpdate("boot_view_paint_scene");
                else
                {
                    Line("    call boot_gui_update_begin");
                    Line("    addl $16, %esp");
                    Line("    call boot_view_paint_scene");
                    Line("    call boot_gui_update_end");
                }
                Format($"{noChange}:");
                Line("    ret");
            }

            void RelativeMouse(string field, int offset, string? origin)
            {
                Format($"    movl {Address(field)}, %eax");
                Format($"    subl ${offset}, %eax");
                if (origin is not null)
                    Format($"    subl {Address(origin)}, %eax");
                Line("    pushl %eax");
            }

            void AbsoluteCell(string register, int offset, string? origin)
            {
                Format($"    addl ${offset}, {register}");
                if (origin is not null)
                    Format($"    addl {Address(origin)}, {register}");
                Format($"    pushl {register}");
            }
        }

        private void EmitPixelCanvasRefresh(ApplicationView view)
        {
            if (view.PixelCanvas is not { } canvas)
                return;
            string done = view.PaintPointLabel + "_refresh_done_" + pixelCanvasRefreshCount++;
            Format($"    movl ${(canvas.ReadOnly ? 1 : 0)}, %eax");
            Line("    call boot_pixel_tools_take_dirty");
            Line("    testl %eax, %eax");
            Format($"    jz {done}");
            EmitRegionUpdate(canvas.Bounds, anchor: view.Anchor);
            Format($"{done}:");
        }

        private int pixelCanvasRefreshCount;
    }
}
