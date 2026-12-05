namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int ApplicationScrollbarSize = 18;
        private const string ContentOriginX = "boot_app_content_offset_x";
        private const string ContentOriginY = "boot_app_content_offset_y";
        private static readonly string[] ApplicationClipEdges =
            ["boot_gui_clip_left", "boot_gui_clip_top", "boot_gui_clip_right", "boot_gui_clip_bottom"];
        private int viewportUpdateCount;

        private void EmitBeginApplicationContent(ApplicationView view)
        {
            Format($"    movl ${Address(view.ViewportLabel)}, %eax");
            Line("    call boot_app_content_select");
            foreach (string edge in ApplicationClipEdges)
                Format($"    pushl {Address(edge)}");
            SetOrigin(ContentOriginX, ContentOriginY);
            Line("    call boot_app_content_clip");
            Line("    testl %eax, %eax");
            Format($"    jz {ApplicationContentPaintEnd(view)}");
        }

        private void EmitEndApplicationContent(ApplicationView view)
        {
            Format($"{ApplicationContentPaintEnd(view)}:");
            for (int i = ApplicationClipEdges.Length - 1; i >= 0; i--)
                Format($"    popl {Address(ApplicationClipEdges[i])}");
            Line("    call boot_app_content_draw_scrollbars");
        }

        private static string ApplicationContentPaintEnd(ApplicationView view) =>
            FormattableString.Invariant($".Lapp_content_paint_end_{view.Id}");

        private void EmitViewportUpdate(string painter)
        {
            string done = FormattableString.Invariant($".Lapp_content_update_done_{viewportUpdateCount++}");
            Line("    call boot_app_content_update_begin");
            Line("    addl $16, %esp");
            Line("    testl %eax, %eax");
            Format($"    jz {done}");
            Format($"    call {painter}");
            Line("    call boot_gui_update_end");
            Format($"{done}:");
        }

        private void EmitApplicationViewports()
        {
            if (!HasManagedWindows)
                return;

            Line("boot_app_content_restore_active:");
            Format($"    movl {Address("boot_application_active")}, %eax");
            foreach (ApplicationView view in applicationViews.Where(view => view.IsManagedWindow))
            {
                string next = FormattableString.Invariant($".Lapp_content_active_next_{view.Id}");
                Format($"    cmpl ${view.Id}, %eax");
                Format($"    jne {next}");
                Line("    call boot_app_window_select");
                Format($"    movl ${Address(view.ViewportLabel)}, %eax");
                Line("    jmp boot_app_content_select");
                Format($"{next}:");
            }
            Format($"    movl $0, {Address("boot_app_content_view")}");
            Line("    ret");

            EmitApplicationViewportGeometry();
            EmitApplicationViewportInput();
            EmitApplicationViewportScrollbars();
            EmitApplicationViewportData();
        }

        private void EmitApplicationViewportGeometry()
        {
            Line($$"""
                .set APP_CONTENT_RAIL, {{ApplicationScrollbarSize}}
                .set APP_CONTENT_LEFT, {{Address("boot_app_content_left")}}
                .set APP_CONTENT_TOP, {{Address("boot_app_content_top")}}
                .set APP_CONTENT_RIGHT, {{Address("boot_app_content_right")}}
                .set APP_CONTENT_BOTTOM, {{Address("boot_app_content_bottom")}}
                .set APP_CONTENT_X, {{Address(ContentOriginX)}}
                .set APP_CONTENT_Y, {{Address(ContentOriginY)}}
                .set APP_CONTENT_MAX_X, {{Address("boot_app_content_max_x")}}
                .set APP_CONTENT_MAX_Y, {{Address("boot_app_content_max_y")}}
                .set APP_CONTENT_VIEW, {{Address("boot_app_content_view")}}
                .set APP_CONTENT_SCROLL_X, 20
                .set APP_CONTENT_SCROLL_Y, 24

                # EAX is the descriptor for the selected window geometry.
                boot_app_content_select:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl %eax, %edi
                    movl %eax, APP_CONTENT_VIEW
                    movl $0, APP_CONTENT_MAX_X
                    movl $0, APP_CONTENT_MAX_Y
                    movl {{Address("boot_app_window_offset_x")}}, %eax
                    movl {{Address("boot_app_window_offset_y")}}, %edx
                    movl %eax, APP_CONTENT_X
                    movl %edx, APP_CONTENT_Y
                    movl 16(%edi), %ecx
                    cmpl $0, (%ecx)
                    jne .Lapp_content_maximized

                    addl 0(%edi), %eax
                    addl 4(%edi), %edx
                    movl %eax, APP_CONTENT_LEFT
                    leal {{FormHeaderHeight}}(%edx), %ecx
                    movl %ecx, APP_CONTENT_TOP
                    movl {{Address("boot_app_window_width")}}, %ebx
                    movl {{Address("boot_app_window_height")}}, %esi
                    cmpl $1, 28(%edi)
                    jne .Lapp_content_check_rails
                    # Ordinary constraints fit the live area. Explorer retains rails below its baseline.
                    addl %ebx, %eax
                    addl %esi, %edx
                    movl %eax, APP_CONTENT_RIGHT
                    movl %edx, APP_CONTENT_BOTTOM
                    jmp .Lapp_content_geometry_done
                .Lapp_content_check_rails:

                    # Check each axis, including the space used by the opposite rail.
                    cmpl 12(%edi), %esi
                    jge .Lapp_content_check_horizontal
                    subl $APP_CONTENT_RAIL, %ebx
                .Lapp_content_check_horizontal:
                    cmpl 8(%edi), %ebx
                    jge .Lapp_content_rail_geometry
                    subl $APP_CONTENT_RAIL, %esi
                    cmpl {{Address("boot_app_window_width")}}, %ebx
                    jne .Lapp_content_rail_geometry
                    cmpl 12(%edi), %esi
                    jge .Lapp_content_rail_geometry
                    subl $APP_CONTENT_RAIL, %ebx
                .Lapp_content_rail_geometry:
                    addl %ebx, %eax
                    addl %esi, %edx
                    movl %eax, APP_CONTENT_RIGHT
                    movl %edx, APP_CONTENT_BOTTOM
                    movl 8(%edi), %eax
                    subl %ebx, %eax
                    movl 12(%edi), %edx
                    subl %esi, %edx
                    xorl %ecx, %ecx
                    testl %eax, %eax
                    cmovl %ecx, %eax
                    testl %edx, %edx
                    cmovl %ecx, %edx
                    movl %eax, APP_CONTENT_MAX_X
                    movl %edx, APP_CONTENT_MAX_Y
                    cmpl APP_CONTENT_SCROLL_X(%edi), %eax
                    cmovg APP_CONTENT_SCROLL_X(%edi), %eax
                    cmpl APP_CONTENT_SCROLL_Y(%edi), %edx
                    cmovg APP_CONTENT_SCROLL_Y(%edi), %edx
                    movl %eax, APP_CONTENT_SCROLL_X(%edi)
                    movl %edx, APP_CONTENT_SCROLL_Y(%edi)
                    subl %eax, APP_CONTENT_X
                    subl %edx, APP_CONTENT_Y
                    jmp .Lapp_content_geometry_done

                .Lapp_content_maximized:
                    movl $0, APP_CONTENT_LEFT
                    movl ${{FormHeaderHeight}}, APP_CONTENT_TOP
                    movl {{Address("boot_gui_width")}}, %eax
                    movl %eax, APP_CONTENT_RIGHT
                    movl {{Address("boot_gui_height")}}, %edx
                    subl ${{applicationTaskbarHeight}}, %edx
                    movl %edx, APP_CONTENT_BOTTOM
                .Lapp_content_geometry_done:
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                # Narrow the active graphics clip without changing its target buffer.
                boot_app_content_clip:
                    movl APP_CONTENT_LEFT, %eax
                    cmpl %eax, {{Address("boot_gui_clip_left")}}
                    jge .Lapp_content_clip_top
                    movl %eax, {{Address("boot_gui_clip_left")}}
                .Lapp_content_clip_top:
                    movl APP_CONTENT_TOP, %eax
                    cmpl %eax, {{Address("boot_gui_clip_top")}}
                    jge .Lapp_content_clip_right
                    movl %eax, {{Address("boot_gui_clip_top")}}
                .Lapp_content_clip_right:
                    movl APP_CONTENT_RIGHT, %eax
                    cmpl %eax, {{Address("boot_gui_clip_right")}}
                    jle .Lapp_content_clip_bottom
                    movl %eax, {{Address("boot_gui_clip_right")}}
                .Lapp_content_clip_bottom:
                    movl APP_CONTENT_BOTTOM, %eax
                    cmpl %eax, {{Address("boot_gui_clip_bottom")}}
                    jle .Lapp_content_clip_done
                    movl %eax, {{Address("boot_gui_clip_bottom")}}
                .Lapp_content_clip_done:
                    movl {{Address("boot_gui_clip_left")}}, %eax
                    cmpl {{Address("boot_gui_clip_right")}}, %eax
                    jge .Lapp_content_clip_empty
                    movl {{Address("boot_gui_clip_top")}}, %eax
                    cmpl {{Address("boot_gui_clip_bottom")}}, %eax
                    jge .Lapp_content_clip_empty
                    movl $1, %eax
                    ret
                .Lapp_content_clip_empty:
                    xorl %eax, %eax
                    ret

                # cdecl (x,y,w,h). Only activate the framebuffer patch on a
                # nonempty intersection. Arguments are in physical pixels.
                boot_app_content_update_begin:
                    cmpl $0, APP_CONTENT_VIEW
                    je .Lapp_content_update_empty
                    pushl %ebx
                    pushl %esi
                    movl 12(%esp), %eax
                    movl 16(%esp), %edx
                    movl 20(%esp), %ecx
                    movl 24(%esp), %ebx
                    addl %eax, %ecx
                    addl %edx, %ebx
                    movl APP_CONTENT_LEFT, %esi
                    cmpl %esi, %eax
                    cmovl %esi, %eax
                    movl APP_CONTENT_TOP, %esi
                    cmpl %esi, %edx
                    cmovl %esi, %edx
                    movl APP_CONTENT_RIGHT, %esi
                    cmpl %esi, %ecx
                    cmovg %esi, %ecx
                    movl APP_CONTENT_BOTTOM, %esi
                    cmpl %esi, %ebx
                    cmovg %esi, %ebx
                    subl %eax, %ecx
                    jle .Lapp_content_update_skip
                    subl %edx, %ebx
                    jle .Lapp_content_update_skip
                    pushl %ebx
                    pushl %ecx
                    pushl %edx
                    pushl %eax
                    call boot_gui_update_begin
                    addl $16, %esp
                    popl %esi
                    popl %ebx
                    movl $1, %eax
                    ret
                .Lapp_content_update_skip:
                    popl %esi
                    popl %ebx
                .Lapp_content_update_empty:
                    xorl %eax, %eax
                    ret
                """);
        }

        private void EmitApplicationViewportInput()
        {
            Line("""
                # Preserve the pointer in EAX/EDX and return a Boolean in ECX.
                boot_app_content_contains_pointer:
                    xorl %ecx, %ecx
                    cmpl $0, APP_CONTENT_VIEW
                    je .Lapp_content_contains_done
                    cmpl APP_CONTENT_LEFT, %eax
                    jl .Lapp_content_contains_done
                    cmpl APP_CONTENT_RIGHT, %eax
                    jge .Lapp_content_contains_done
                    cmpl APP_CONTENT_TOP, %edx
                    jl .Lapp_content_contains_done
                    cmpl APP_CONTENT_BOTTOM, %edx
                    jge .Lapp_content_contains_done
                    incl %ecx
                .Lapp_content_contains_done:
                    ret

                # The rail jumps in proportion to the pointer position.
                boot_app_content_press:
                    cmpl $0, APP_CONTENT_VIEW
                    je .Lapp_content_unhandled
                    cmpl $0, APP_CONTENT_MAX_Y
                    je .Lapp_content_press_horizontal
                    cmpl APP_CONTENT_RIGHT, %eax
                    jl .Lapp_content_press_horizontal
                    movl APP_CONTENT_RIGHT, %ecx
                    addl $APP_CONTENT_RAIL, %ecx
                    cmpl %ecx, %eax
                    jge .Lapp_content_press_horizontal
                    movl %edx, %eax
                    movl APP_CONTENT_BOTTOM, %ecx
                    subl APP_CONTENT_TOP, %eax
                    subl APP_CONTENT_TOP, %ecx
                    cmpl %ecx, %eax
                    jae .Lapp_content_unhandled
                    movl APP_CONTENT_MAX_Y, %edx
                    pushl $APP_CONTENT_SCROLL_Y
                    jmp .Lapp_content_press_choose
                .Lapp_content_press_horizontal:
                    cmpl $0, APP_CONTENT_MAX_X
                    je .Lapp_content_unhandled
                    cmpl APP_CONTENT_BOTTOM, %edx
                    jl .Lapp_content_unhandled
                    movl APP_CONTENT_BOTTOM, %ecx
                    addl $APP_CONTENT_RAIL, %ecx
                    cmpl %ecx, %edx
                    jge .Lapp_content_unhandled
                    movl APP_CONTENT_RIGHT, %ecx
                    subl APP_CONTENT_LEFT, %eax
                    subl APP_CONTENT_LEFT, %ecx
                    cmpl %ecx, %eax
                    jae .Lapp_content_unhandled
                    movl APP_CONTENT_MAX_X, %edx
                    pushl $APP_CONTENT_SCROLL_X
                .Lapp_content_press_choose:
                    subl $16, %eax
                    subl $33, %ecx
                    jle .Lapp_content_press_consumed
                    testl %eax, %eax
                    jns .Lapp_content_press_clamp_end
                    xorl %eax, %eax
                .Lapp_content_press_clamp_end:
                    cmpl %ecx, %eax
                    cmovg %ecx, %eax
                    imull %edx, %eax
                    xorl %edx, %edx
                    divl %ecx
                    movl APP_CONTENT_VIEW, %edx
                    movl (%esp), %ecx
                    cmpl %eax, (%edx,%ecx)
                    je .Lapp_content_press_consumed
                    movl %eax, (%edx,%ecx)
                    call boot_view_redraw_scene
                .Lapp_content_press_consumed:
                    addl $4, %esp
                    movl $1, %eax
                    ret
                .Lapp_content_unhandled:
                    xorl %eax, %eax
                    ret
                """);
        }

        private void EmitApplicationViewportScrollbars()
        {
            Line("boot_app_content_draw_scrollbars:");
            string originX = Address("boot_gui_origin_x");
            string originY = Address("boot_gui_origin_y");
            Format($"    pushl {originX}");
            Format($"    pushl {originY}");
            SetOrigin(null, null);
            EmitRail(horizontal: true);
            EmitRail(horizontal: false);
            Format($"    popl {originY}");
            Format($"    popl {originX}");
            Line("    ret");

            Line("""
                # EAX track length, ECX maximum scroll, EDX current scroll.
                # Return EAX thumb length and EDX distance from the track start.
                .Lapp_content_thumb:
                    pushl %ebx
                    pushl %esi
                    movl %eax, %esi
                    movl %edx, %ebx
                    pushl %ecx
                    addl %eax, %ecx
                    imull %eax, %eax
                    xorl %edx, %edx
                    divl %ecx
                    movl $24, %ecx
                    cmpl %ecx, %eax
                    cmovl %ecx, %eax
                    cmpl %esi, %eax
                    cmovg %esi, %eax
                    subl %eax, %esi
                    imull %ebx, %esi
                    movl %eax, %ebx
                    movl %esi, %eax
                    xorl %edx, %edx
                    divl (%esp)
                    movl %eax, %edx
                    movl %ebx, %eax
                    addl $4, %esp
                    popl %esi
                    popl %ebx
                    ret
                """);

            void EmitRail(bool horizontal)
            {
                string max = horizontal ? "APP_CONTENT_MAX_X" : "APP_CONTENT_MAX_Y";
                string scroll = horizontal ? "APP_CONTENT_SCROLL_X" : "APP_CONTENT_SCROLL_Y";
                string start = horizontal ? "APP_CONTENT_LEFT" : "APP_CONTENT_TOP";
                string end = horizontal ? "APP_CONTENT_RIGHT" : "APP_CONTENT_BOTTOM";
                string edge = horizontal ? "APP_CONTENT_BOTTOM" : "APP_CONTENT_RIGHT";
                string done = horizontal ? ".Lapp_content_horizontal_done" : ".Lapp_content_vertical_done";
                Format($"    cmpl $0, {max}");
                Format($"    je {done}");
                Format($"    movl {end}, %eax");
                Format($"    subl {start}, %eax");
                Line("    subl $8, %eax");
                Format($"    jle {done}");
                DrawRail(0xC0CDD7, thumb: false);
                Format($"    movl {end}, %eax");
                Format($"    subl {start}, %eax");
                Line("    subl $8, %eax");
                Format($"    movl {max}, %ecx");
                Line("    movl APP_CONTENT_VIEW, %edx");
                Format($"    movl {scroll}(%edx), %edx");
                Line("    call .Lapp_content_thumb");
                DrawRail(0x697F93, thumb: true);
                Format($"{done}:");

                void DrawRail(int color, bool thumb)
                {
                    if (thumb)
                        Format($"    addl {start}, %edx");
                    else
                        Format($"    movl {start}, %edx");
                    Line("    addl $4, %edx");
                    Format($"    movl {edge}, %ecx");
                    Line("    addl $2, %ecx");
                    Push(color);
                    if (horizontal)
                    {
                        Push(ApplicationScrollbarSize - 4);
                        Line("    pushl %eax");
                        Line("    pushl %ecx");
                        Line("    pushl %edx");
                    }
                    else
                    {
                        Line("    pushl %eax");
                        Push(ApplicationScrollbarSize - 4);
                        Line("    pushl %edx");
                        Line("    pushl %ecx");
                    }
                    Line("    call boot_gui_fill");
                    Line("    addl $20, %esp");
                }
            }
        }

        private void EmitApplicationViewportData()
        {
            Line(".balign 4");
            foreach (ApplicationView view in applicationViews.Where(view => view.IsManagedWindow))
            {
                Bounds bounds = view.Bounds;
                Format($"{view.ViewportLabel}:");
                Format($"    .long {bounds.X}, {bounds.Y}, {bounds.Width}, {bounds.Height}");
                int layoutMode = view.HasResponsiveExplorer ? 2 : view.HasResponsiveContent ? 1 : 0;
                Format($"    .long {Address(view.FormMaximizedLabel)}, 0, 0, {layoutMode}");
            }
            foreach (string state in new[] { "left", "top", "right", "bottom", "view", "offset_x", "offset_y", "max_x", "max_y" })
                Format($"boot_app_content_{state}: .long 0");
        }
    }
}
