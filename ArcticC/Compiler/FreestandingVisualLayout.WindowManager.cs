namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private void EmitWindowManager()
        {
            foreach (ApplicationView view in applicationViews.Where(view => view.IsManagedWindow))
                updateBufferBytes = Math.Max(updateBufferBytes, view.Bounds.Width * view.Bounds.Height * sizeof(int));
            if (managedTerminalBounds is { } terminalBounds)
                updateBufferBytes = Math.Max(updateBufferBytes, terminalBounds.Width * terminalBounds.Height * sizeof(int));

            Line($$"""
                .section .text
                .code32
                .set APP_WINDOW_STATIC_COUNT, {{applicationViews.Count + (HasManagedTerminal ? 1 : 0)}}
                .set APP_WINDOW_PROCESS_BASE, APP_WINDOW_STATIC_COUNT + 1
                .ifdef ARCTICC_BOOT_SHARED_WINDOWS
                .set APP_WINDOW_COUNT, APP_WINDOW_STATIC_COUNT + PROCESS_WINDOW_COUNT
                .else
                .set APP_WINDOW_COUNT, APP_WINDOW_STATIC_COUNT
                .endif
                .set APP_WINDOW_TASKBAR_HEIGHT, {{applicationTaskbarHeight}}
                .set APP_WINDOW_BASE_X, 0
                .set APP_WINDOW_BASE_Y, 4
                .set APP_WINDOW_WIDTH, 8
                .set APP_WINDOW_HEIGHT, 12
                .set APP_WINDOW_PAINTER, 16
                .set APP_WINDOW_MAXIMIZED, 20
                .set APP_WINDOW_DELTA_X, 24
                .set APP_WINDOW_DELTA_Y, 28
                .set APP_WINDOW_STATE, 32
                .set APP_WINDOW_AUTHORED_WIDTH, 36
                .set APP_WINDOW_AUTHORED_HEIGHT, 40
                .set APP_WINDOW_MIN_WIDTH, 44
                .set APP_WINDOW_MIN_HEIGHT, 48
                .set APP_WINDOW_SNAP, 52
                .set APP_WINDOW_BYTES, 56
                .set APP_WINDOW_CLOSED, 0
                .set APP_WINDOW_VISIBLE, 1
                .set APP_WINDOW_MINIMIZED, 2
                .set APP_WINDOW_SNAP_NONE, 0
                .set APP_WINDOW_SNAP_LEFT, 1
                .set APP_WINDOW_SNAP_RIGHT, 2
                .set APP_WINDOW_SNAP_EDGE, 8
                .set APP_WINDOW_DETACH_THRESHOLD, 5
                .set APP_WINDOW_DETACH_SIDE, 1
                .set APP_WINDOW_DETACH_FULL, 2
                .set APP_WINDOW_DETACH_VETOED, 3
                .set APP_WINDOW_RESIZE_EDGE, 6
                .set APP_WINDOW_EDGE_LEFT, 1
                .set APP_WINDOW_EDGE_RIGHT, 2
                .set APP_WINDOW_EDGE_TOP, 4
                .set APP_WINDOW_EDGE_BOTTOM, 8
                .set APP_WINDOW_TABLE, {{Address("boot_app_window_table")}}
                .set APP_WINDOW_ORDER, {{Address("boot_app_window_order")}}
                .set APP_WINDOW_VISIBLE_COUNT, {{Address("boot_app_window_visible_count")}}
                .set APP_WINDOW_DRAG, {{Address("boot_app_window_drag")}}
                .set APP_WINDOW_GRAB_X, {{Address("boot_app_window_grab_x")}}
                .set APP_WINDOW_GRAB_Y, {{Address("boot_app_window_grab_y")}}
                .set APP_WINDOW_DRAG_MOVED, {{Address("boot_app_window_drag_moved")}}
                .set APP_WINDOW_DRAG_START_X, {{Address("boot_app_window_drag_start_x")}}
                .set APP_WINDOW_DRAG_START_Y, {{Address("boot_app_window_drag_start_y")}}
                .set APP_WINDOW_DRAG_FREE_X, {{Address("boot_app_window_drag_free_x")}}
                .set APP_WINDOW_DRAG_FREE_Y, {{Address("boot_app_window_drag_free_y")}}
                .set APP_WINDOW_DRAG_TITLE_WIDTH, {{Address("boot_app_window_drag_title_width")}}
                .set APP_WINDOW_DETACH, {{Address("boot_app_window_detach")}}
                .set APP_WINDOW_RESIZING, {{Address("boot_app_window_resizing")}}
                .set APP_WINDOW_RESIZE_LEFT, {{Address("boot_app_window_resize_left")}}
                .set APP_WINDOW_RESIZE_TOP, {{Address("boot_app_window_resize_top")}}
                .set APP_WINDOW_RESIZE_RIGHT, {{Address("boot_app_window_resize_right")}}
                .set APP_WINDOW_RESIZE_BOTTOM, {{Address("boot_app_window_resize_bottom")}}
                .set APP_WINDOW_CAPTURE_WIDTH, {{Address("boot_app_window_capture_width")}}
                .set APP_WINDOW_CAPTURE_HEIGHT, {{Address("boot_app_window_capture_height")}}
                .set APP_WINDOW_OFFSET_X, {{Address("boot_app_window_offset_x")}}
                .set APP_WINDOW_OFFSET_Y, {{Address("boot_app_window_offset_y")}}
                .set APP_WINDOW_DRAW_WIDTH, {{Address("boot_app_window_width")}}
                .set APP_WINDOW_DRAW_HEIGHT, {{Address("boot_app_window_height")}}
                .set APP_WINDOW_EXTRA_X, {{Address("boot_app_window_extra_x")}}
                .set APP_WINDOW_EXTRA_Y, {{Address("boot_app_window_extra_y")}}
                .set APP_WINDOW_RIGHT_X, {{Address("boot_app_window_right_x")}}

                # All public functions preserve EBX, ESI, EDI and EBP.
                # EAX is an application ID. ECX returns its descriptor or zero.
                .Lapp_window_lookup:
                    leal -1(%eax), %ecx
                    cmpl $APP_WINDOW_COUNT, %ecx
                    jae .Lapp_window_missing
                    imull $APP_WINDOW_BYTES, %ecx
                    addl $APP_WINDOW_TABLE, %ecx
                    cmpl $0, APP_WINDOW_PAINTER(%ecx)
                    jne .Lapp_window_lookup_done
                .Lapp_window_missing:
                    xorl %ecx, %ecx
                .Lapp_window_lookup_done:
                    ret

                boot_app_window_is_open:
                    call .Lapp_window_lookup
                    xorl %eax, %eax
                    testl %ecx, %ecx
                    jz .Lapp_window_is_open_done
                    cmpl $APP_WINDOW_CLOSED, APP_WINDOW_STATE(%ecx)
                    setne %al
                .Lapp_window_is_open_done:
                    ret

                # Normal positions are authored bounds plus the framebuffer's
                # center offset and a per-window translation. Clamp to the
                # current workspace without changing the saved translation.
                # EDI descriptor, EAX/EDX absolute coordinates in and out.
                .Lapp_window_clamp:
                    xorl %ecx, %ecx
                    testl %eax, %eax
                    cmovl %ecx, %eax
                    testl %edx, %edx
                    cmovl %ecx, %edx
                    movl {{Address("boot_gui_width")}}, %ecx
                    subl APP_WINDOW_WIDTH(%edi), %ecx
                    cmpl %ecx, %eax
                    cmovg %ecx, %eax
                    movl {{Address("boot_gui_height")}}, %ecx
                    subl $APP_WINDOW_TASKBAR_HEIGHT, %ecx
                    subl APP_WINDOW_HEIGHT(%edi), %ecx
                    cmpl %ecx, %edx
                    cmovg %ecx, %edx
                    xorl %ecx, %ecx
                    testl %eax, %eax
                    cmovl %ecx, %eax
                    testl %edx, %edx
                    cmovl %ecx, %edx
                    ret

                .Lapp_window_position:
                    cmpl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    je .Lapp_window_free_position
                    xorl %eax, %eax
                    xorl %edx, %edx
                    cmpl $APP_WINDOW_SNAP_RIGHT, APP_WINDOW_SNAP(%edi)
                    jne .Lapp_window_snap_position_done
                    movl {{Address("boot_gui_width")}}, %eax
                    shrl $1, %eax
                .Lapp_window_snap_position_done:
                    ret
                .Lapp_window_free_position:
                    movl APP_WINDOW_BASE_X(%edi), %eax
                    addl {{Address("boot_gui_center_x")}}, %eax
                    addl APP_WINDOW_DELTA_X(%edi), %eax
                    movl APP_WINDOW_BASE_Y(%edi), %edx
                    addl {{Address("boot_gui_center_y")}}, %edx
                    addl APP_WINDOW_DELTA_Y(%edi), %edx
                    jmp .Lapp_window_clamp

                # The saved normal size survives changes in display mode. Only
                # the rendered size is limited by the current workspace.
                .Lapp_window_dimensions:
                    cmpl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    jne .Lapp_window_half_dimensions
                    movl APP_WINDOW_WIDTH(%edi), %eax
                    cmpl {{Address("boot_gui_width")}}, %eax
                    cmovg {{Address("boot_gui_width")}}, %eax
                    movl {{Address("boot_gui_height")}}, %edx
                    subl $APP_WINDOW_TASKBAR_HEIGHT, %edx
                    xorl %ecx, %ecx
                    testl %edx, %edx
                    cmovl %ecx, %edx
                    cmpl APP_WINDOW_HEIGHT(%edi), %edx
                    cmovg APP_WINDOW_HEIGHT(%edi), %edx
                    ret

                .Lapp_window_half_dimensions:
                    movl {{Address("boot_gui_width")}}, %eax
                    movl %eax, %ecx
                    shrl $1, %ecx
                    subl %ecx, %eax
                    cmpl $APP_WINDOW_SNAP_LEFT, APP_WINDOW_SNAP(%edi)
                    cmove %ecx, %eax
                    movl {{Address("boot_gui_height")}}, %edx
                    subl $APP_WINDOW_TASKBAR_HEIGHT, %edx
                    ret

                # Set coordinate offsets for this view without changing focus.
                # Maximized content uses its existing centered reference.
                boot_app_window_select:
                    pushl %eax
                    pushl %edi
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_clear_dimensions
                    movl %ecx, %edi
                    call .Lapp_window_dimensions
                    movl %eax, APP_WINDOW_DRAW_WIDTH
                    movl %edx, APP_WINDOW_DRAW_HEIGHT
                    subl APP_WINDOW_AUTHORED_WIDTH(%edi), %eax
                    subl APP_WINDOW_AUTHORED_HEIGHT(%edi), %edx
                    movl %eax, APP_WINDOW_EXTRA_X
                    movl %edx, APP_WINDOW_EXTRA_Y
                    movl APP_WINDOW_MAXIMIZED(%edi), %eax
                    cmpl $0, (%eax)
                    jne .Lapp_window_center
                    call .Lapp_window_position
                    subl APP_WINDOW_BASE_X(%edi), %eax
                    subl APP_WINDOW_BASE_Y(%edi), %edx
                    jmp .Lapp_window_save_origin
                .Lapp_window_clear_dimensions:
                    xorl %eax, %eax
                    movl %eax, APP_WINDOW_DRAW_WIDTH
                    movl %eax, APP_WINDOW_DRAW_HEIGHT
                    movl %eax, APP_WINDOW_EXTRA_X
                    movl %eax, APP_WINDOW_EXTRA_Y
                .Lapp_window_center:
                    movl {{Address("boot_gui_center_x")}}, %eax
                    movl {{Address("boot_gui_center_y")}}, %edx
                .Lapp_window_save_origin:
                    movl %eax, APP_WINDOW_OFFSET_X
                    movl %edx, APP_WINDOW_OFFSET_Y
                    addl APP_WINDOW_EXTRA_X, %eax
                    movl %eax, APP_WINDOW_RIGHT_X
                    popl %edi
                    popl %eax
                    ret

                # Open, restore or raise. Only a genuinely new window cascades.
                boot_app_window_show:
                    pushl %ebx
                    pushl %edi
                    movl %eax, %ebx
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_show_missing
                    movl %ecx, %edi
                    cmpl $APP_WINDOW_CLOSED, APP_WINDOW_STATE(%edi)
                    jne .Lapp_window_raise
                    movl APP_WINDOW_AUTHORED_WIDTH(%edi), %eax
                    movl %eax, APP_WINDOW_WIDTH(%edi)
                    movl APP_WINDOW_AUTHORED_HEIGHT(%edi), %eax
                    movl %eax, APP_WINDOW_HEIGHT(%edi)
                    movl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    .ifdef ARCTICC_BOOT_SHARED_WINDOWS
                    cmpl $APP_WINDOW_PROCESS_BASE, %ebx
                    jae .Lapp_window_raise
                    .endif
                    movl APP_WINDOW_VISIBLE_COUNT, %edx
                    andl $3, %edx
                    imull $20, %edx, %eax
                    shll $4, %edx
                    movl %eax, APP_WINDOW_DELTA_X(%edi)
                    movl %edx, APP_WINDOW_DELTA_Y(%edi)
                .Lapp_window_raise:
                    call .Lapp_window_remove_from_order
                    movl APP_WINDOW_VISIBLE_COUNT, %ecx
                    movl %ebx, APP_WINDOW_ORDER(,%ecx,4)
                    incl APP_WINDOW_VISIBLE_COUNT
                    movl $APP_WINDOW_VISIBLE, APP_WINDOW_STATE(%edi)
                    movl %ebx, %eax
                    jmp .Lapp_window_show_return
                .Lapp_window_show_missing:
                    xorl %eax, %eax
                .Lapp_window_show_return:
                    popl %edi
                    popl %ebx
                    ret

                boot_app_window_hide:
                    movl $APP_WINDOW_MINIMIZED, %edx
                    jmp .Lapp_window_hide_or_close
                boot_app_window_close:
                    movl $APP_WINDOW_CLOSED, %edx
                .Lapp_window_hide_or_close:
                    pushl %ebx
                    movl %eax, %ebx
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_hide_done
                    cmpl $APP_WINDOW_CLOSED, APP_WINDOW_STATE(%ecx)
                    je .Lapp_window_hide_done
                    movl %edx, APP_WINDOW_STATE(%ecx)
                    cmpl %ebx, APP_WINDOW_DRAG
                    jne .Lapp_window_hide_remove
                    call boot_app_window_drag_cancel
                .Lapp_window_hide_remove:
                    call .Lapp_window_remove_from_order
                .Lapp_window_hide_done:
                    popl %ebx
                    jmp boot_app_window_top

                # Stable removal from a compact bottom-to-top stack. EBX ID.
                .Lapp_window_remove_from_order:
                    movl APP_WINDOW_VISIBLE_COUNT, %ecx
                    xorl %edx, %edx
                .Lapp_window_find_in_order:
                    cmpl %ecx, %edx
                    jae .Lapp_window_order_removed
                    cmpl APP_WINDOW_ORDER(,%edx,4), %ebx
                    je .Lapp_window_remove_at
                    incl %edx
                    jmp .Lapp_window_find_in_order
                .Lapp_window_remove_at:
                    decl %ecx
                    movl %ecx, APP_WINDOW_VISIBLE_COUNT
                .Lapp_window_move_down:
                    cmpl %ecx, %edx
                    jae .Lapp_window_order_removed
                    movl APP_WINDOW_ORDER + 4(,%edx,4), %eax
                    movl %eax, APP_WINDOW_ORDER(,%edx,4)
                    incl %edx
                    jmp .Lapp_window_move_down
                .Lapp_window_order_removed:
                    ret

                boot_app_window_top:
                    movl APP_WINDOW_VISIBLE_COUNT, %ecx
                    xorl %eax, %eax
                    testl %ecx, %ecx
                    jz .Lapp_window_top_done
                    movl APP_WINDOW_ORDER - 4(,%ecx,4), %eax
                .Lapp_window_top_done:
                    ret

                # Test topmost first. The live taskbar is always outside the
                # workspace, including when a Form is maximized.
                boot_app_window_at:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    cmpl {{Address("boot_gui_width")}}, %eax
                    jae .Lapp_window_hit_none
                    movl {{Address("boot_gui_height")}}, %eax
                    subl $APP_WINDOW_TASKBAR_HEIGHT, %eax
                    jle .Lapp_window_hit_none
                    cmpl %eax, {{Address("boot_gui_mouse_y")}}
                    jae .Lapp_window_hit_none
                    movl APP_WINDOW_VISIBLE_COUNT, %ebx
                .Lapp_window_hit_next:
                    decl %ebx
                    js .Lapp_window_hit_none
                    movl APP_WINDOW_ORDER(,%ebx,4), %eax
                    movl %eax, %esi
                    call .Lapp_window_lookup
                    movl %ecx, %edi
                    movl APP_WINDOW_MAXIMIZED(%edi), %eax
                    cmpl $0, (%eax)
                    jne .Lapp_window_hit_found
                    cmpl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    jne .Lapp_window_hit_half
                    call .Lapp_window_position
                    movl {{Address("boot_gui_mouse_x")}}, %ecx
                    subl %eax, %ecx
                    cmpl APP_WINDOW_WIDTH(%edi), %ecx
                    jae .Lapp_window_hit_next
                    movl {{Address("boot_gui_mouse_y")}}, %ecx
                    subl %edx, %ecx
                    cmpl APP_WINDOW_HEIGHT(%edi), %ecx
                    jae .Lapp_window_hit_next
                    jmp .Lapp_window_hit_found
                .Lapp_window_hit_half:
                    movl {{Address("boot_gui_width")}}, %eax
                    shrl $1, %eax
                    cmpl $APP_WINDOW_SNAP_RIGHT, APP_WINDOW_SNAP(%edi)
                    je .Lapp_window_hit_right_half
                    cmpl %eax, {{Address("boot_gui_mouse_x")}}
                    jb .Lapp_window_hit_found
                    jmp .Lapp_window_hit_next
                .Lapp_window_hit_right_half:
                    cmpl %eax, {{Address("boot_gui_mouse_x")}}
                    jb .Lapp_window_hit_next
                .Lapp_window_hit_found:
                    movl %esi, %eax
                    jmp .Lapp_window_hit_done
                .Lapp_window_hit_none:
                    xorl %eax, %eax
                .Lapp_window_hit_done:
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                # Compose the managed views, then restore the geometry used by
                # focused controls, handlers and incremental redraw outside paint.
                boot_app_window_draw:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    xorl %ebx, %ebx
                .Lapp_window_draw_next:
                    cmpl APP_WINDOW_VISIBLE_COUNT, %ebx
                    jae .Lapp_window_draw_done
                    movl APP_WINDOW_ORDER(,%ebx,4), %eax
                    call .Lapp_window_lookup
                    movl %ecx, %edi
                    call boot_app_window_select
                    pushl %ebx
                    call *APP_WINDOW_PAINTER(%edi)
                    popl %ebx
                    incl %ebx
                    jmp .Lapp_window_draw_next
                .Lapp_window_draw_done:
                    movl {{Address("boot_application_focused_window")}}, %eax
                    call boot_app_window_select
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                # Capture a point within the title bar in window coordinates.
                boot_app_window_drag_start:
                    pushl %ebx
                    pushl %edi
                    movl %eax, %ebx
                    call boot_app_window_drag_cancel
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_drag_start_done
                    movl %ecx, %edi
                    cmpl $APP_WINDOW_VISIBLE, APP_WINDOW_STATE(%edi)
                    jne .Lapp_window_drag_start_done
                    testb $1, {{Address("boot_gui_buttons_down")}}
                    jz .Lapp_window_drag_start_done
                    movl APP_WINDOW_DELTA_X(%edi), %eax
                    movl %eax, APP_WINDOW_DRAG_FREE_X
                    movl APP_WINDOW_DELTA_Y(%edi), %edx
                    movl %edx, APP_WINDOW_DRAG_FREE_Y
                    movl APP_WINDOW_MAXIMIZED(%edi), %eax
                    cmpl $0, (%eax)
                    jne .Lapp_window_drag_from_full
                    cmpl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    je .Lapp_window_drag_from_normal
                    call .Lapp_window_dimensions
                    movl %eax, APP_WINDOW_DRAG_TITLE_WIDTH
                    movl $APP_WINDOW_DETACH_SIDE, APP_WINDOW_DETACH
                .Lapp_window_drag_from_normal:
                    call .Lapp_window_position
                    jmp .Lapp_window_drag_record_grab
                .Lapp_window_drag_from_full:
                    movl {{Address("boot_gui_width")}}, %eax
                    movl %eax, APP_WINDOW_DRAG_TITLE_WIDTH
                    movl $APP_WINDOW_DETACH_FULL, APP_WINDOW_DETACH
                    xorl %eax, %eax
                    xorl %edx, %edx
                .Lapp_window_drag_record_grab:
                    movl {{Address("boot_gui_mouse_x")}}, %ecx
                    movl %ecx, APP_WINDOW_DRAG_START_X
                    subl %eax, %ecx
                    movl %ecx, APP_WINDOW_GRAB_X
                    movl {{Address("boot_gui_mouse_y")}}, %ecx
                    movl %ecx, APP_WINDOW_DRAG_START_Y
                    subl %edx, %ecx
                    movl %ecx, APP_WINDOW_GRAB_Y
                    movl %ebx, APP_WINDOW_DRAG
                .Lapp_window_drag_start_done:
                    popl %edi
                    popl %ebx
                    ret

                # Capture a resize from the six-pixel inside border. The
                # opposite edges and the exact grab offset stay fixed.
                boot_app_window_resize_start:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    subl $16, %esp
                    movl %eax, %ebx
                    testb $1, {{Address("boot_gui_buttons_down")}}
                    jz .Lapp_window_resize_miss
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_resize_miss
                    movl %ecx, %edi
                    cmpl $APP_WINDOW_VISIBLE, APP_WINDOW_STATE(%edi)
                    jne .Lapp_window_resize_miss
                    movl APP_WINDOW_MAXIMIZED(%edi), %eax
                    cmpl $0, (%eax)
                    jne .Lapp_window_resize_miss
                    call .Lapp_window_position
                    movl %eax, 0(%esp)
                    movl %edx, 4(%esp)
                    call .Lapp_window_dimensions
                    movl %eax, 8(%esp)
                    movl %edx, 12(%esp)

                    xorl %esi, %esi
                    movl {{Address("boot_gui_mouse_x")}}, %ecx
                    subl 0(%esp), %ecx
                    cmpl %eax, %ecx
                    jae .Lapp_window_resize_miss
                    cmpl $APP_WINDOW_RESIZE_EDGE, %ecx
                    jae .Lapp_window_resize_test_right
                    orl $APP_WINDOW_EDGE_LEFT, %esi
                    jmp .Lapp_window_resize_test_y
                .Lapp_window_resize_test_right:
                    subl $APP_WINDOW_RESIZE_EDGE, %eax
                    cmpl %eax, %ecx
                    jb .Lapp_window_resize_test_y
                    orl $APP_WINDOW_EDGE_RIGHT, %esi
                .Lapp_window_resize_test_y:
                    movl {{Address("boot_gui_mouse_y")}}, %ecx
                    subl 4(%esp), %ecx
                    cmpl %edx, %ecx
                    jae .Lapp_window_resize_miss
                    cmpl $APP_WINDOW_RESIZE_EDGE, %ecx
                    jae .Lapp_window_resize_test_bottom
                    orl $APP_WINDOW_EDGE_TOP, %esi
                    jmp .Lapp_window_resize_capture
                .Lapp_window_resize_test_bottom:
                    subl $APP_WINDOW_RESIZE_EDGE, %edx
                    cmpl %edx, %ecx
                    jb .Lapp_window_resize_capture
                    orl $APP_WINDOW_EDGE_BOTTOM, %esi
                .Lapp_window_resize_capture:
                    testl %esi, %esi
                    jz .Lapp_window_resize_miss
                    movl %ebx, APP_WINDOW_DRAG
                    movl %esi, APP_WINDOW_RESIZING
                    movl {{Address("boot_gui_width")}}, %eax
                    movl {{Address("boot_gui_height")}}, %edx
                    movl %eax, APP_WINDOW_CAPTURE_WIDTH
                    movl %edx, APP_WINDOW_CAPTURE_HEIGHT

                    movl 0(%esp), %eax
                    movl %eax, APP_WINDOW_RESIZE_LEFT
                    addl 8(%esp), %eax
                    movl %eax, APP_WINDOW_RESIZE_RIGHT
                    testl $APP_WINDOW_EDGE_LEFT, %esi
                    cmovnz 0(%esp), %eax
                    movl {{Address("boot_gui_mouse_x")}}, %ecx
                    subl %eax, %ecx
                    movl %ecx, APP_WINDOW_GRAB_X

                    movl 4(%esp), %edx
                    movl %edx, APP_WINDOW_RESIZE_TOP
                    addl 12(%esp), %edx
                    movl %edx, APP_WINDOW_RESIZE_BOTTOM
                    testl $APP_WINDOW_EDGE_TOP, %esi
                    cmovnz 4(%esp), %edx
                    movl {{Address("boot_gui_mouse_y")}}, %ecx
                    subl %edx, %ecx
                    movl %ecx, APP_WINDOW_GRAB_Y
                    movl $1, %eax
                    jmp .Lapp_window_resize_start_done
                .Lapp_window_resize_miss:
                    xorl %eax, %eax
                .Lapp_window_resize_start_done:
                    addl $16, %esp
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                boot_app_window_drag_cancel:
                    movl $0, APP_WINDOW_DRAG
                    movl $0, APP_WINDOW_RESIZING
                    movl $0, APP_WINDOW_DRAG_MOVED
                    movl $0, APP_WINDOW_DETACH
                    ret

                # Poll may still need EAX/EDX. An ordinary release, or a
                # click on a title with no movement, only ends capture.
                boot_app_window_release:
                    cmpl $0, APP_WINDOW_DRAG
                    je .Lapp_window_release_idle
                    testb $1, {{Address("boot_gui_buttons_down")}}
                    jnz .Lapp_window_release_idle
                    cmpl $0, APP_WINDOW_RESIZING
                    jne boot_app_window_drag_cancel
                    cmpl $0, APP_WINDOW_DETACH
                    jne boot_app_window_drag_cancel

                    pushl %eax
                    pushl %edx
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    pushl %ebp
                    # The release packet itself can contain the final motion.
                    call .Lapp_window_mark_pointer_move
                    cmpl $0, APP_WINDOW_DRAG_MOVED
                    je .Lapp_window_release_cancel
                    movl APP_WINDOW_DRAG, %eax
                    movl %eax, %ebx
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_release_cancel
                    movl %ecx, %edi
                    cmpl $APP_WINDOW_VISIBLE, APP_WINDOW_STATE(%edi)
                    jne .Lapp_window_release_cancel
                    movl APP_WINDOW_MAXIMIZED(%edi), %eax
                    cmpl $0, (%eax)
                    jne .Lapp_window_release_cancel

                    movl {{Address("boot_gui_height")}}, %eax
                    subl $APP_WINDOW_TASKBAR_HEIGHT, %eax
                    jle .Lapp_window_release_cancel
                    movl {{Address("boot_gui_mouse_y")}}, %edx
                    cmpl %eax, %edx
                    jae .Lapp_window_release_cancel
                    movl {{Address("boot_gui_width")}}, %ecx
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    cmpl %ecx, %eax
                    jae .Lapp_window_release_cancel
                    cmpl $APP_WINDOW_SNAP_EDGE, %edx
                    jb .Lapp_window_snap_full
                    movl $APP_WINDOW_SNAP_LEFT, %esi
                    cmpl $APP_WINDOW_SNAP_EDGE, %eax
                    jb .Lapp_window_snap_accept
                    subl $APP_WINDOW_SNAP_EDGE, %ecx
                    cmpl %ecx, %eax
                    jb .Lapp_window_release_cancel
                    movl $APP_WINDOW_SNAP_RIGHT, %esi
                    jmp .Lapp_window_snap_accept
                .Lapp_window_snap_full:
                    movl %ebx, %eax
                    movl $1, %edx
                    call boot_app_window_set_full_mode
                    testl %eax, %eax
                    jz .Lapp_window_release_cancel
                    movl $APP_WINDOW_SNAP_NONE, %esi
                .Lapp_window_snap_accept:
                    movl %esi, APP_WINDOW_SNAP(%edi)
                    movl APP_WINDOW_DRAG_FREE_X, %eax
                    movl %eax, APP_WINDOW_DELTA_X(%edi)
                    movl APP_WINDOW_DRAG_FREE_Y, %edx
                    movl %edx, APP_WINDOW_DELTA_Y(%edi)
                    call boot_app_window_drag_cancel
                    call boot_view_redraw_scene
                    jmp .Lapp_window_release_done
                .Lapp_window_release_cancel:
                    call boot_app_window_drag_cancel
                .Lapp_window_release_done:
                    popl %ebp
                    popl %edi
                    popl %esi
                    popl %ebx
                    popl %edx
                    popl %eax
                .Lapp_window_release_idle:
                    ret

                # Only changed geometry repaints. Unchanged resize motions are
                # still owned by the active capture and can't reach a widget.
                boot_app_window_drag_motion:
                    movl APP_WINDOW_DRAG, %eax
                    testl %eax, %eax
                    jz .Lapp_window_drag_idle
                    testb $1, {{Address("boot_gui_buttons_down")}}
                    jnz .Lapp_window_drag_held
                    call boot_app_window_release
                .Lapp_window_drag_idle:
                    xorl %eax, %eax
                    ret
                .Lapp_window_drag_held:
                    pushl %ebp
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    subl $32, %esp
                    call .Lapp_window_lookup
                    testl %ecx, %ecx
                    jz .Lapp_window_drag_invalid
                    movl %ecx, %edi
                    cmpl $APP_WINDOW_VISIBLE, APP_WINDOW_STATE(%edi)
                    jne .Lapp_window_drag_invalid
                    cmpl $0, APP_WINDOW_DETACH
                    jne .Lapp_window_drag_detach
                    movl APP_WINDOW_MAXIMIZED(%edi), %eax
                    cmpl $0, (%eax)
                    jne .Lapp_window_drag_invalid
                    call .Lapp_window_position
                    movl %eax, 0(%esp)
                    movl %edx, 4(%esp)
                    call .Lapp_window_dimensions
                    movl %eax, 8(%esp)
                    movl %edx, 12(%esp)
                    movl APP_WINDOW_RESIZING, %ebp
                    testl %ebp, %ebp
                    jnz .Lapp_window_resize_motion

                    movl %eax, 24(%esp)
                    movl %edx, 28(%esp)
                    call .Lapp_window_mark_pointer_move
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    subl APP_WINDOW_GRAB_X, %eax
                    movl {{Address("boot_gui_mouse_y")}}, %edx
                    subl APP_WINDOW_GRAB_Y, %edx
                    call .Lapp_window_clamp
                    movl %eax, 16(%esp)
                    movl %edx, 20(%esp)
                    jmp .Lapp_window_drag_compare

                .Lapp_window_resize_motion:
                    # The anchored edges refer to one framebuffer mode.
                    movl {{Address("boot_gui_width")}}, %esi
                    cmpl APP_WINDOW_CAPTURE_WIDTH, %esi
                    jne .Lapp_window_resize_mode_changed
                    movl {{Address("boot_gui_height")}}, %eax
                    cmpl APP_WINDOW_CAPTURE_HEIGHT, %eax
                    jne .Lapp_window_resize_mode_changed
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    subl APP_WINDOW_GRAB_X, %eax
                    movl APP_WINDOW_RESIZE_LEFT, %edx
                    movl APP_WINDOW_RESIZE_RIGHT, %ecx
                    movl APP_WINDOW_MIN_WIDTH(%edi), %ebx
                    call .Lapp_window_resize_axis
                    movl %edx, 16(%esp)
                    movl %ecx, 24(%esp)

                    shrl $2, %ebp
                    movl APP_WINDOW_CAPTURE_HEIGHT, %esi
                    subl $APP_WINDOW_TASKBAR_HEIGHT, %esi
                    movl {{Address("boot_gui_mouse_y")}}, %eax
                    subl APP_WINDOW_GRAB_Y, %eax
                    movl APP_WINDOW_RESIZE_TOP, %edx
                    movl APP_WINDOW_RESIZE_BOTTOM, %ecx
                    movl APP_WINDOW_MIN_HEIGHT(%edi), %ebx
                    call .Lapp_window_resize_axis
                    movl %edx, 20(%esp)
                    movl %ecx, 28(%esp)

                .Lapp_window_drag_compare:
                    movl 16(%esp), %eax
                    movl 20(%esp), %edx
                    cmpl 0(%esp), %eax
                    jne .Lapp_window_drag_moved
                    cmpl 4(%esp), %edx
                    jne .Lapp_window_drag_moved
                    movl 24(%esp), %ecx
                    cmpl 8(%esp), %ecx
                    jne .Lapp_window_drag_moved
                    movl 28(%esp), %ecx
                    cmpl 12(%esp), %ecx
                    jne .Lapp_window_drag_moved
                    xorl %eax, %eax
                    movl APP_WINDOW_RESIZING, %ecx
                    orl APP_WINDOW_DRAG_MOVED, %ecx
                    setne %al
                    jmp .Lapp_window_drag_done
                .Lapp_window_drag_moved:
                    cmpl $0, APP_WINDOW_RESIZING
                    je .Lapp_window_drag_save_move
                    movl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    call .Lapp_window_save_free_position
                    movl 24(%esp), %eax
                    movl %eax, APP_WINDOW_WIDTH(%edi)
                    movl 28(%esp), %edx
                    movl %edx, APP_WINDOW_HEIGHT(%edi)
                    jmp .Lapp_window_drag_repaint
                .Lapp_window_drag_save_move:
                    call .Lapp_window_save_free_position
                .Lapp_window_drag_repaint:
                    movl %esp, %esi
                    call .Lapp_window_repaint_change
                    movl $1, %eax
                    jmp .Lapp_window_drag_done

                # A cling to an edge or maximized title is only detached
                # after a deliberate motion. A veto applies to the whole drag.
                .Lapp_window_drag_detach:
                    cmpl $APP_WINDOW_DETACH_VETOED, APP_WINDOW_DETACH
                    je .Lapp_window_detach_done
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    subl APP_WINDOW_DRAG_START_X, %eax
                    addl $APP_WINDOW_DETACH_THRESHOLD, %eax
                    cmpl $(2 * APP_WINDOW_DETACH_THRESHOLD), %eax
                    ja .Lapp_window_detach_triggered
                    movl {{Address("boot_gui_mouse_y")}}, %eax
                    subl APP_WINDOW_DRAG_START_Y, %eax
                    addl $APP_WINDOW_DETACH_THRESHOLD, %eax
                    cmpl $(2 * APP_WINDOW_DETACH_THRESHOLD), %eax
                    jbe .Lapp_window_detach_done
                .Lapp_window_detach_triggered:
                    cmpl $APP_WINDOW_DETACH_FULL, APP_WINDOW_DETACH
                    jne .Lapp_window_detach_restore
                    movl APP_WINDOW_DRAG, %eax
                    xorl %edx, %edx
                    call boot_app_window_set_full_mode
                    testl %eax, %eax
                    jnz .Lapp_window_detach_restore
                    movl $APP_WINDOW_DETACH_VETOED, APP_WINDOW_DETACH
                    jmp .Lapp_window_detach_done
                .Lapp_window_detach_restore:
                    movl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%edi)
                    movl $0, APP_WINDOW_DETACH
                    call .Lapp_window_dimensions
                    # Preserve the horizontal fraction of the title that the
                    # user grabbed. Vertical offset is already title-relative.
                    movl APP_WINDOW_DRAG_TITLE_WIDTH, %ebx
                    movl APP_WINDOW_GRAB_X, %ecx
                    xorl %edx, %edx
                    testl %ecx, %ecx
                    cmovl %edx, %ecx
                    cmpl %ebx, %ecx
                    cmovg %ebx, %ecx
                    imull %ecx, %eax
                    divl %ebx
                    movl %eax, APP_WINDOW_GRAB_X
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    subl APP_WINDOW_GRAB_X, %eax
                    movl {{Address("boot_gui_mouse_y")}}, %edx
                    subl APP_WINDOW_GRAB_Y, %edx
                    call .Lapp_window_clamp
                    call .Lapp_window_save_free_position
                    movl $1, APP_WINDOW_DRAG_MOVED
                    call .Lapp_window_repaint_full
                .Lapp_window_detach_done:
                    movl $1, %eax
                    jmp .Lapp_window_drag_done
                .Lapp_window_resize_mode_changed:
                    call boot_app_window_drag_cancel
                    movl $1, %eax
                    jmp .Lapp_window_drag_done
                .Lapp_window_drag_invalid:
                    call boot_app_window_drag_cancel
                    xorl %eax, %eax
                .Lapp_window_drag_done:
                    addl $32, %esp
                    popl %edi
                    popl %esi
                    popl %ebx
                    popl %ebp
                    ret

                .Lapp_window_save_free_position:
                    subl APP_WINDOW_BASE_X(%edi), %eax
                    subl {{Address("boot_gui_center_x")}}, %eax
                    movl %eax, APP_WINDOW_DELTA_X(%edi)
                    subl APP_WINDOW_BASE_Y(%edi), %edx
                    subl {{Address("boot_gui_center_y")}}, %edx
                    movl %edx, APP_WINDOW_DELTA_Y(%edi)
                    ret

                # Count a real title gesture even if workspace bounds kept
                # the floating window at the same coordinates.
                .Lapp_window_mark_pointer_move:
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    cmpl APP_WINDOW_DRAG_START_X, %eax
                    jne .Lapp_window_mark_moved
                    movl {{Address("boot_gui_mouse_y")}}, %edx
                    cmpl APP_WINDOW_DRAG_START_Y, %edx
                    je .Lapp_window_mark_done
                .Lapp_window_mark_moved:
                    movl $1, APP_WINDOW_DRAG_MOVED
                .Lapp_window_mark_done:
                    ret

                # EAX desired edge, EDX/ECX initial bounds, EBX min size,
                # ESI workspace limit, and EBP with low bits negative/positive
                # edge. Return EDX origin and ECX size with opposite edge fixed.
                .Lapp_window_resize_axis:
                    pushl %eax
                    movl %ecx, %eax
                    subl %edx, %eax
                    cmpl %eax, %ebx
                    cmovg %eax, %ebx
                    popl %eax
                    testl $1, %ebp
                    jz .Lapp_window_resize_positive
                    movl %ecx, %edx
                    subl %ebx, %edx
                    cmpl %edx, %eax
                    cmovg %edx, %eax
                    xorl %edx, %edx
                    testl %eax, %eax
                    cmovns %eax, %edx
                    jmp .Lapp_window_resize_axis_done
                .Lapp_window_resize_positive:
                    testl $2, %ebp
                    jz .Lapp_window_resize_axis_done
                    cmpl %esi, %eax
                    cmovg %esi, %eax
                    leal (%edx,%ebx), %ecx
                    cmpl %ecx, %eax
                    cmovg %eax, %ecx
                .Lapp_window_resize_axis_done:
                    subl %edx, %ecx
                    ret

                # The two rectangles are already inside the workspace. Prefer
                # a smaller fitting union, then separate damage, then direct
                # painting if a resized window exceeds the damage buffer.
                .Lapp_window_repaint_change:
                    movl 8(%esi), %eax
                    imull 12(%esi), %eax
                    shll $2, %eax
                    cmpl $boot_view_update_bytes, %eax
                    ja .Lapp_window_repaint_full
                    movl 24(%esi), %edx
                    imull 28(%esi), %edx
                    shll $2, %edx
                    cmpl $boot_view_update_bytes, %edx
                    ja .Lapp_window_repaint_full
                    leal (%eax,%edx), %edi

                    movl 0(%esi), %eax
                    movl 16(%esi), %ecx
                    cmpl %eax, %ecx
                    cmovl %ecx, %eax
                    movl 0(%esi), %ebx
                    addl 8(%esi), %ebx
                    addl 24(%esi), %ecx
                    cmpl %ebx, %ecx
                    cmovg %ecx, %ebx
                    subl %eax, %ebx

                    movl 4(%esi), %edx
                    movl 20(%esi), %ecx
                    cmpl %edx, %ecx
                    cmovl %ecx, %edx
                    pushl %ebx
                    movl 4(%esi), %ebx
                    addl 12(%esi), %ebx
                    addl 28(%esi), %ecx
                    cmpl %ebx, %ecx
                    cmovl %ebx, %ecx
                    popl %ebx
                    subl %edx, %ecx

                    pushl %ecx
                    pushl %ebx
                    pushl %edx
                    pushl %eax
                    movl %ebx, %eax
                    imull %ecx, %eax
                    shll $2, %eax
                    cmpl $boot_view_update_bytes, %eax
                    ja .Lapp_window_repaint_separate
                    cmpl %edi, %eax
                    jae .Lapp_window_repaint_separate
                    call boot_gui_update_begin
                    addl $16, %esp
                    jmp .Lapp_window_repaint_scene
                .Lapp_window_repaint_separate:
                    addl $16, %esp
                    call .Lapp_window_repaint_rect
                    addl $16, %esi
                .Lapp_window_repaint_rect:
                    pushl %esi
                    pushl 12(%esi)
                    pushl 8(%esi)
                    pushl 4(%esi)
                    pushl 0(%esi)
                    call boot_gui_update_begin
                    addl $16, %esp
                    call .Lapp_window_repaint_scene
                    popl %esi
                    ret
                .Lapp_window_repaint_scene:
                    call boot_view_paint_scene
                    jmp boot_gui_update_end
                .Lapp_window_repaint_full:
                    call boot_gui_cursor_restore
                .ifdef ARCTICC_BOOT_ZOOM
                    call boot_view_paint_scene
                    jmp boot_gui_present
                .else
                    jmp boot_view_paint_scene
                .endif

                .ifdef ARCTICC_BOOT_SHARED_WINDOWS
                # EAX is the native process slot. ECX points to the four
                # normal bounds words. Anchor those bounds to the current
                # center before applying the same drag translation as Forms.
                boot_app_process_window_register:
                    pushl %esi
                    movl %ecx, %esi
                    addl $APP_WINDOW_PROCESS_BASE, %eax
                    call .Lapp_window_lookup
                    movl 0(%esi), %edx
                    subl {{Address("boot_gui_center_x")}}, %edx
                    movl %edx, APP_WINDOW_BASE_X(%ecx)
                    movl 4(%esi), %edx
                    subl {{Address("boot_gui_center_y")}}, %edx
                    movl %edx, APP_WINDOW_BASE_Y(%ecx)
                    movl 8(%esi), %edx
                    movl %edx, APP_WINDOW_WIDTH(%ecx)
                    movl %edx, APP_WINDOW_AUTHORED_WIDTH(%ecx)
                    cmpl $180, %edx
                    jle .Lapp_process_min_width
                    movl $180, %edx
                .Lapp_process_min_width:
                    movl %edx, APP_WINDOW_MIN_WIDTH(%ecx)
                    movl 12(%esi), %edx
                    movl %edx, APP_WINDOW_HEIGHT(%ecx)
                    movl %edx, APP_WINDOW_AUTHORED_HEIGHT(%ecx)
                    cmpl $130, %edx
                    jle .Lapp_process_min_height
                    movl $130, %edx
                .Lapp_process_min_height:
                    movl %edx, APP_WINDOW_MIN_HEIGHT(%ecx)
                    movl $0, APP_WINDOW_DELTA_X(%ecx)
                    movl $0, APP_WINDOW_DELTA_Y(%ecx)
                    movl $APP_WINDOW_SNAP_NONE, APP_WINDOW_SNAP(%ecx)
                    movl APP_WINDOW_MAXIMIZED(%ecx), %edx
                    movl $0, (%edx)
                    popl %esi
                    jmp boot_app_window_show

                boot_app_process_window_set_maximized:
                    addl $APP_WINDOW_PROCESS_BASE, %eax
                    call .Lapp_window_lookup
                    movl APP_WINDOW_MAXIMIZED(%ecx), %ecx
                    movl %edx, (%ecx)
                    ret

                boot_app_process_window_position:
                    pushl %edi
                    addl $APP_WINDOW_PROCESS_BASE, %eax
                    call .Lapp_window_lookup
                    movl %ecx, %edi
                    call .Lapp_window_position
                    popl %edi
                    ret

                # Return the current normal window dimensions after clipping.
                boot_app_process_window_size:
                    pushl %edi
                    addl $APP_WINDOW_PROCESS_BASE, %eax
                    call .Lapp_window_lookup
                    movl %ecx, %edi
                    call .Lapp_window_dimensions
                    popl %edi
                    ret
                .endif

                .balign 4
                boot_application_focused_window: .long 0
                boot_app_window_offset_x: .long 0
                boot_app_window_offset_y: .long 0
                boot_app_window_width: .long 0
                boot_app_window_height: .long 0
                boot_app_window_extra_x: .long 0
                boot_app_window_extra_y: .long 0
                boot_app_window_right_x: .long 0
                boot_app_window_visible_count: .long 0
                boot_app_window_drag: .long 0
                boot_app_window_grab_x: .long 0
                boot_app_window_grab_y: .long 0
                boot_app_window_drag_moved: .long 0
                boot_app_window_drag_start_x: .long 0
                boot_app_window_drag_start_y: .long 0
                boot_app_window_drag_free_x: .long 0
                boot_app_window_drag_free_y: .long 0
                boot_app_window_drag_title_width: .long 0
                boot_app_window_detach: .long 0
                boot_app_window_resizing: .long 0
                boot_app_window_resize_left: .long 0
                boot_app_window_resize_top: .long 0
                boot_app_window_resize_right: .long 0
                boot_app_window_resize_bottom: .long 0
                boot_app_window_capture_width: .long 0
                boot_app_window_capture_height: .long 0
                boot_app_window_order: .zero APP_WINDOW_COUNT * 4
                boot_app_window_table:
                """);
            foreach (ApplicationView view in applicationViews)
            {
                if (!view.IsManagedWindow)
                {
                    Line("    .zero APP_WINDOW_BYTES");
                    continue;
                }

                EmitWindowDescriptor(view.Bounds, view.PaintLabel, view.FormMaximizedLabel, 320, 220);
            }
            if (managedTerminalBounds is { } terminal)
            {
                EmitWindowDescriptor(terminal, ManagedTerminalPainter, TerminalFormMaximized,
                    ManagedTerminalMinimumWidth, ManagedTerminalMinimumHeight);
                Line(".ifdef ARCTICC_BOOT_SHARED_WINDOWS");
                Line(".set .Lapp_window_process_slot, 0");
                Line(".rept PROCESS_WINDOW_COUNT");
                Format($"    .long 0, 0, 0, 0, {Address("boot_process_window_view_draw_one")}");
                Format($"    .long {Address("boot_app_window_process_max")} + .Lapp_window_process_slot * 4, 0, 0, APP_WINDOW_CLOSED");
                Line("    .long 0, 0, 0, 0, APP_WINDOW_SNAP_NONE");
                Line(".set .Lapp_window_process_slot, .Lapp_window_process_slot + 1");
                Line(".endr");
                Line("boot_app_window_process_max: .zero PROCESS_WINDOW_COUNT * 4");
                Line(".endif");
            }

            void EmitWindowDescriptor(Bounds bounds, string painter, string maximized, int minimumWidth, int minimumHeight)
            {
                Format($"    .long {bounds.X}, {bounds.Y}, {bounds.Width}, {bounds.Height}");
                Format($"    .long {Address(painter)}, {Address(maximized)}, 0, 0, APP_WINDOW_CLOSED");
                Format($"    .long {bounds.Width}, {bounds.Height}, {Math.Min(bounds.Width, minimumWidth)}, {Math.Min(bounds.Height, minimumHeight)}");
                Line("    .long APP_WINDOW_SNAP_NONE");
            }
        }
    }
}
