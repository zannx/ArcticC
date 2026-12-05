namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int DesktopShortcutDragThreshold = 6;

        private void EmitDesktopShortcutDrag()
        {
            int count = desktopShortcutLayouts[0].Items.Count;
            int maximumArea = desktopShortcutLayouts.SelectMany(layout => layout.Items)
                .Max(item => item.Bounds.Width * item.Bounds.Height);
            updateBufferBytes = Math.Max(updateBufferBytes, maximumArea * sizeof(int));

            Line($$"""
                .set DESKTOP_SHORTCUT_COUNT, {{count}}
                .set DESKTOP_SHORTCUT_DOCK_HEIGHT, {{desktopShortcutTaskbarHeight}}
                .set DESKTOP_SHORTCUT_THRESHOLD, {{DesktopShortcutDragThreshold}}
                .set DESKTOP_SHORTCUT_POSITIONS, {{Address("boot_desktop_shortcut_positions")}}
                .set DESKTOP_SHORTCUT_DEFAULTS, {{Address("boot_desktop_shortcut_defaults")}}
                .set DESKTOP_SHORTCUT_DIMENSIONS, {{Address("boot_desktop_shortcut_dimensions")}}
                .set DESKTOP_SHORTCUT_WIDTH, {{Address("boot_desktop_shortcut_width")}}
                .set DESKTOP_SHORTCUT_HEIGHT, {{Address("boot_desktop_shortcut_height")}}
                .set DESKTOP_SHORTCUT_OPEN_PENDING, {{Address("boot_desktop_shortcut_open_pending")}}
                .set DESKTOP_SHORTCUT_DRAG_ID, {{Address("boot_desktop_shortcut_drag_id")}}
                .set DESKTOP_SHORTCUT_DRAG_MOVED, {{Address("boot_desktop_shortcut_drag_moved")}}
                .set DESKTOP_SHORTCUT_DRAG_X, {{Address("boot_desktop_shortcut_drag_x")}}
                .set DESKTOP_SHORTCUT_DRAG_Y, {{Address("boot_desktop_shortcut_drag_y")}}
                .set DESKTOP_SHORTCUT_START_X, {{Address("boot_desktop_shortcut_start_x")}}
                .set DESKTOP_SHORTCUT_START_Y, {{Address("boot_desktop_shortcut_start_y")}}
                .set DESKTOP_SHORTCUT_PRESS_X, {{Address("boot_desktop_shortcut_press_x")}}
                .set DESKTOP_SHORTCUT_PRESS_Y, {{Address("boot_desktop_shortcut_press_y")}}
                .set DESKTOP_SHORTCUT_GRAB_X, {{Address("boot_desktop_shortcut_grab_x")}}
                .set DESKTOP_SHORTCUT_GRAB_Y, {{Address("boot_desktop_shortcut_grab_y")}}
                .set DESKTOP_SHORTCUT_POINTER_X, {{Address("boot_gui_mouse_x")}}
                .set DESKTOP_SHORTCUT_POINTER_Y, {{Address("boot_gui_mouse_y")}}
                .set DESKTOP_SHORTCUT_SCREEN_WIDTH, {{Address("boot_gui_width")}}
                .set DESKTOP_SHORTCUT_SCREEN_HEIGHT, {{Address("boot_gui_height")}}
                .set DESKTOP_SHORTCUT_STAMP, {{Address(DesktopShortcutClickStamp)}}

                # EAX=launcher ID. Return effective X/Y in EAX/EDX and
                # cache the current clipped dimensions for this tile.
                boot_desktop_shortcut_geometry:
                    pushl %ebx
                    movl %eax, %ebx
                    movl {{Address(ContextShortcutSizeLabel)}}, %ecx
                    cmpl $2, %ecx
                    jbe .Ldesktop_shortcut_geometry_size
                    movl $1, %ecx
                .Ldesktop_shortcut_geometry_size:
                    movl DESKTOP_SHORTCUT_DIMENSIONS(,%ecx,8), %eax
                    cmpl DESKTOP_SHORTCUT_SCREEN_WIDTH, %eax
                    cmovg DESKTOP_SHORTCUT_SCREEN_WIDTH, %eax
                    movl %eax, DESKTOP_SHORTCUT_WIDTH
                    movl DESKTOP_SHORTCUT_SCREEN_HEIGHT, %edx
                    subl $DESKTOP_SHORTCUT_DOCK_HEIGHT, %edx
                    jns .Ldesktop_shortcut_geometry_height
                    xorl %edx, %edx
                .Ldesktop_shortcut_geometry_height:
                    movl DESKTOP_SHORTCUT_DIMENSIONS+4(,%ecx,8), %eax
                    cmpl %edx, %eax
                    cmovg %edx, %eax
                    movl %eax, DESKTOP_SHORTCUT_HEIGHT
                    cmpl DESKTOP_SHORTCUT_DRAG_ID, %ebx
                    jne .Ldesktop_shortcut_geometry_saved
                    cmpl $0, DESKTOP_SHORTCUT_DRAG_MOVED
                    je .Ldesktop_shortcut_geometry_saved
                    movl DESKTOP_SHORTCUT_DRAG_X, %eax
                    movl DESKTOP_SHORTCUT_DRAG_Y, %edx
                    jmp .Ldesktop_shortcut_geometry_ready
                .Ldesktop_shortcut_geometry_saved:
                    movl DESKTOP_SHORTCUT_POSITIONS(,%ebx,8), %eax
                    movl DESKTOP_SHORTCUT_POSITIONS+4(,%ebx,8), %edx
                    testl %eax, %eax
                    js .Ldesktop_shortcut_geometry_default
                    testl %edx, %edx
                    jns .Ldesktop_shortcut_geometry_ready
                .Ldesktop_shortcut_geometry_default:
                    shll $1, %ecx
                    cmpl $0, {{Address(ContextShortcutSortLabel)}}
                    je .Ldesktop_shortcut_geometry_order
                    incl %ecx
                .Ldesktop_shortcut_geometry_order:
                    imull $((DESKTOP_SHORTCUT_COUNT + 1) * 8), %ecx
                    movl DESKTOP_SHORTCUT_DEFAULTS(%ecx,%ebx,8), %eax
                    movl DESKTOP_SHORTCUT_DEFAULTS+4(%ecx,%ebx,8), %edx
                .Ldesktop_shortcut_geometry_ready:
                    popl %ebx

                .Ldesktop_shortcut_clamp:
                    movl DESKTOP_SHORTCUT_SCREEN_WIDTH, %ecx
                    subl DESKTOP_SHORTCUT_WIDTH, %ecx
                    cmpl %ecx, %eax
                    cmovg %ecx, %eax
                    movl DESKTOP_SHORTCUT_SCREEN_HEIGHT, %ecx
                    subl $(DESKTOP_SHORTCUT_DOCK_HEIGHT), %ecx
                    subl DESKTOP_SHORTCUT_HEIGHT, %ecx
                    cmpl %ecx, %edx
                    cmovg %ecx, %edx
                    xorl %ecx, %ecx
                    testl %eax, %eax
                    cmovl %ecx, %eax
                    testl %edx, %edx
                    cmovl %ecx, %edx
                    ret

                # EAX=launcher ID; test the current physical pointer.
                boot_desktop_shortcut_contains:
                    call boot_desktop_shortcut_geometry
                    movl DESKTOP_SHORTCUT_POINTER_X, %ecx
                    subl %eax, %ecx
                    cmpl DESKTOP_SHORTCUT_WIDTH, %ecx
                    jae .Ldesktop_shortcut_miss
                    movl DESKTOP_SHORTCUT_POINTER_Y, %ecx
                    subl %edx, %ecx
                    cmpl DESKTOP_SHORTCUT_HEIGHT, %ecx
                    jae .Ldesktop_shortcut_miss
                    movl $1, %eax
                    ret
                .Ldesktop_shortcut_miss:
                    xorl %eax, %eax
                    ret

                boot_desktop_shortcut_capture:
                    movl $0, DESKTOP_SHORTCUT_DRAG_MOVED
                    movl %eax, DESKTOP_SHORTCUT_DRAG_ID
                    call boot_desktop_shortcut_geometry
                    movl %eax, DESKTOP_SHORTCUT_START_X
                    movl %edx, DESKTOP_SHORTCUT_START_Y
                    movl DESKTOP_SHORTCUT_POINTER_X, %ecx
                    movl %ecx, DESKTOP_SHORTCUT_PRESS_X
                    subl %eax, %ecx
                    movl %ecx, DESKTOP_SHORTCUT_GRAB_X
                    movl DESKTOP_SHORTCUT_POINTER_Y, %ecx
                    movl %ecx, DESKTOP_SHORTCUT_PRESS_Y
                    subl %edx, %ecx
                    movl %ecx, DESKTOP_SHORTCUT_GRAB_Y
                    ret

                boot_desktop_shortcut_drag_motion:
                    cmpl $0, DESKTOP_SHORTCUT_DRAG_ID
                    je .Ldesktop_shortcut_motion_inactive
                    testb $1, {{Address("boot_gui_buttons_down")}}
                    jnz .Ldesktop_shortcut_update_drag
                .Ldesktop_shortcut_motion_inactive:
                    xorl %eax, %eax
                    ret

                # Also reached on release: one PS/2 report can contain both
                # the final pointer movement and the button-up edge.
                .Ldesktop_shortcut_update_drag:
                    cmpl $0, {{Address(ContextShortcutVisibleLabel)}}
                    je .Ldesktop_shortcut_cancel_drag
                    cmpl $0, DESKTOP_SHORTCUT_DRAG_MOVED
                    jne .Ldesktop_shortcut_drag_position
                    movl DESKTOP_SHORTCUT_POINTER_X, %eax
                    subl DESKTOP_SHORTCUT_PRESS_X, %eax
                    addl $DESKTOP_SHORTCUT_THRESHOLD, %eax
                    cmpl $(2 * DESKTOP_SHORTCUT_THRESHOLD), %eax
                    ja .Ldesktop_shortcut_start_motion
                    movl DESKTOP_SHORTCUT_POINTER_Y, %eax
                    subl DESKTOP_SHORTCUT_PRESS_Y, %eax
                    addl $DESKTOP_SHORTCUT_THRESHOLD, %eax
                    cmpl $(2 * DESKTOP_SHORTCUT_THRESHOLD), %eax
                    jbe .Ldesktop_shortcut_motion_handled
                .Ldesktop_shortcut_start_motion:
                    movl $0, DESKTOP_SHORTCUT_OPEN_PENDING
                    movl $0, DESKTOP_SHORTCUT_STAMP
                    movl $0, DESKTOP_SHORTCUT_STAMP+4
                    movl $0, DESKTOP_SHORTCUT_STAMP+8
                    movl $0, DESKTOP_SHORTCUT_STAMP+12
                .Ldesktop_shortcut_drag_position:
                    pushl %ebp
                    movl %esp, %ebp
                    subl $16, %esp
                    movl DESKTOP_SHORTCUT_DRAG_ID, %eax
                    call boot_desktop_shortcut_geometry
                    movl %eax, -4(%ebp)
                    movl %edx, -8(%ebp)
                    movl DESKTOP_SHORTCUT_WIDTH, %ecx
                    movl %ecx, -12(%ebp)
                    movl DESKTOP_SHORTCUT_HEIGHT, %ecx
                    movl %ecx, -16(%ebp)
                    movl DESKTOP_SHORTCUT_POINTER_X, %eax
                    subl DESKTOP_SHORTCUT_GRAB_X, %eax
                    movl DESKTOP_SHORTCUT_POINTER_Y, %edx
                    subl DESKTOP_SHORTCUT_GRAB_Y, %edx
                    call .Ldesktop_shortcut_clamp
                    movl %eax, DESKTOP_SHORTCUT_DRAG_X
                    movl %edx, DESKTOP_SHORTCUT_DRAG_Y
                    movl $1, DESKTOP_SHORTCUT_DRAG_MOVED
                    cmpl -4(%ebp), %eax
                    jne .Ldesktop_shortcut_drag_repaint
                    cmpl -8(%ebp), %edx
                    je .Ldesktop_shortcut_drag_no_repaint
                .Ldesktop_shortcut_drag_repaint:
                    pushl -16(%ebp)
                    pushl -12(%ebp)
                    pushl -8(%ebp)
                    pushl -4(%ebp)
                    call .Ldesktop_shortcut_repaint_rect
                    addl $16, %esp
                    pushl -16(%ebp)
                    pushl -12(%ebp)
                    pushl DESKTOP_SHORTCUT_DRAG_Y
                    pushl DESKTOP_SHORTCUT_DRAG_X
                    call .Ldesktop_shortcut_repaint_rect
                    addl $16, %esp
                .Ldesktop_shortcut_drag_no_repaint:
                    leave
                .Ldesktop_shortcut_motion_handled:
                    movl $1, %eax
                    ret
                .Ldesktop_shortcut_cancel_drag:
                    movl $0, DESKTOP_SHORTCUT_DRAG_ID
                    movl $0, DESKTOP_SHORTCUT_OPEN_PENDING
                    xorl %eax, %eax
                    ret
                """);

            EmitDesktopShortcutRelease();
            EmitDesktopShortcutDragData();
        }

        private void EmitDesktopShortcutRelease()
        {
            Line($$"""
                boot_desktop_shortcut_release:
                    movl DESKTOP_SHORTCUT_DRAG_ID, %eax
                    testl %eax, %eax
                    jz .Ldesktop_shortcut_release_done
                    pushl %ebx
                    movl %eax, %ebx
                    call .Ldesktop_shortcut_update_drag
                    cmpl $0, DESKTOP_SHORTCUT_DRAG_ID
                    je .Ldesktop_shortcut_release_no_open
                    cmpl $0, DESKTOP_SHORTCUT_DRAG_MOVED
                    je .Ldesktop_shortcut_release_stationary

                    movl %ebx, %eax
                    call boot_desktop_shortcut_geometry
                    movl $0, DESKTOP_SHORTCUT_DRAG_ID
                    cmpl DESKTOP_SHORTCUT_START_X, %eax
                    jne .Ldesktop_shortcut_release_save
                    cmpl DESKTOP_SHORTCUT_START_Y, %edx
                    je .Ldesktop_shortcut_release_no_open
                .Ldesktop_shortcut_release_save:
                    movl %eax, DESKTOP_SHORTCUT_POSITIONS(,%ebx,8)
                    movl %edx, DESKTOP_SHORTCUT_POSITIONS+4(,%ebx,8)
                    movl %ebx, %eax
                    call boot_desktop_shortcut_positions_save
                    jmp .Ldesktop_shortcut_release_no_open

                .Ldesktop_shortcut_release_stationary:
                    movl $0, DESKTOP_SHORTCUT_DRAG_ID
                    cmpl DESKTOP_SHORTCUT_OPEN_PENDING, %ebx
                    jne .Ldesktop_shortcut_release_no_open
                    cmpl {{Address(DesktopShortcutSelection)}}, %ebx
                    jne .Ldesktop_shortcut_release_no_open
                    movl {{Address(DesktopPressSerial)}}, %eax
                    cmpl DESKTOP_SHORTCUT_STAMP, %eax
                    jne .Ldesktop_shortcut_release_no_open
                    movl %ebx, %eax
                    call boot_desktop_shortcut_contains
                    testl %eax, %eax
                    jz .Ldesktop_shortcut_release_no_open
                    movl $0, DESKTOP_SHORTCUT_OPEN_PENDING
                    movl %ebx, %eax
                    call .Ldesktop_shortcut_clear
                    movl %ebx, %eax
                    popl %ebx
                    ret
                .Ldesktop_shortcut_release_no_open:
                    movl $0, DESKTOP_SHORTCUT_OPEN_PENDING
                    xorl %eax, %eax
                    popl %ebx
                .Ldesktop_shortcut_release_done:
                    ret

                boot_desktop_shortcut_repaint:
                    testl %eax, %eax
                    jz .Ldesktop_shortcut_repaint_done
                    cmpl $0, {{Address(ContextShortcutVisibleLabel)}}
                    je .Ldesktop_shortcut_repaint_done
                    call boot_desktop_shortcut_geometry
                    pushl DESKTOP_SHORTCUT_HEIGHT
                    pushl DESKTOP_SHORTCUT_WIDTH
                    pushl %edx
                    pushl %eax
                    call .Ldesktop_shortcut_repaint_rect
                    addl $16, %esp
                .Ldesktop_shortcut_repaint_done:
                    ret

                # cdecl repaint_rect(x,y,w,h), all coordinates physical.
                .Ldesktop_shortcut_repaint_rect:
                    cmpl $0, 12(%esp)
                    jle .Ldesktop_shortcut_repaint_done
                    cmpl $0, 16(%esp)
                    jle .Ldesktop_shortcut_repaint_done
                    pushl %ebp
                    movl %esp, %ebp
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    pushl 20(%ebp)
                    pushl 16(%ebp)
                    pushl 12(%ebp)
                    pushl 8(%ebp)
                    call boot_gui_update_begin
                    addl $16, %esp
                    call boot_view_paint_scene
                    call boot_gui_update_end
                    popl %edi
                    popl %esi
                    popl %ebx
                    popl %ebp
                    ret
                """);
        }

        private void EmitDesktopShortcutDragData()
        {
            Line(".balign 4");
            Line("boot_desktop_shortcut_positions:");
            for (int id = 0; id <= desktopShortcutLayouts[0].Items.Count; id++)
                Line("    .long -1, -1");

            Line("boot_desktop_shortcut_dimensions:");
            foreach (DesktopShortcutLayout layout in desktopShortcutLayouts.Where(layout => !layout.ByName))
            {
                Bounds bounds = layout.Items[0].Bounds;
                Format($"    .long {bounds.Width}, {bounds.Height}");
            }

            Line("boot_desktop_shortcut_defaults:");
            foreach (DesktopShortcutLayout layout in desktopShortcutLayouts)
            {
                Line("    .long 0, 0");
                foreach ((DesktopShortcut _, Bounds bounds) in layout.Items.OrderBy(item => item.Shortcut.Id))
                    Format($"    .long {bounds.X}, {bounds.Y}");
            }

            foreach (string state in new[] { "width", "height", "open_pending", "drag_id", "drag_moved", "drag_x", "drag_y",
                "start_x", "start_y", "press_x", "press_y", "grab_x", "grab_y" })
                Format($"boot_desktop_shortcut_{state}: .long 0");
        }
    }
}
