.section .text
.code32
.ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW

.set PROC_VIEW_MAX_WIDTH, 448
.set PROC_VIEW_MAX_HEIGHT, 320
.set PROC_VIEW_DAMAGE_BYTES, PROC_VIEW_MAX_WIDTH * PROC_VIEW_MAX_HEIGHT * 4
.set PROC_VIEW_MARGIN, 16
.set PROC_VIEW_HEADER, 36
.set PROC_VIEW_CONTROL_WIDTH, 30
.set PROC_VIEW_CONTROL_HEIGHT, 26
.set PROC_VIEW_CONTROL_PITCH, 35
.set PROC_VIEW_DOCK_WIDTH, 32
.set PROC_VIEW_DOCK_BUTTON_HEIGHT, 30
.set PROC_VIEW_DOCK_PITCH, 36
.set PROC_VIEW_TEXT_HEIGHT, GUI_CELL_HEIGHT * 2
.set PROC_VIEW_X, 0
.set PROC_VIEW_Y, 4
.set PROC_VIEW_W, 8
.set PROC_VIEW_H, 12
.set PROC_VIEW_BUTTON_X, 16
.set PROC_VIEW_BUTTON_Y, 20
.set PROC_VIEW_BUTTON_W, 24
.set PROC_VIEW_BUTTON_H, 28
.set PROC_VIEW_CLOSE_X, 32
.set PROC_VIEW_CLOSE_Y, 36
.set PROC_VIEW_LABEL_Y, 40
.set PROC_VIEW_IS_MAXIMIZED, 44
.set PROC_VIEW_BOUNDS_BYTES, 48
.set PROC_VIEW_CACHE_OWNER, 0
.set PROC_VIEW_CACHE_LAYOUT, 4
.set PROC_VIEW_CACHE_BYTES, 4 + PROCESS_WINDOW_LAYOUT_BYTES
.set PROC_VIEW_STATE_PID, 0
.set PROC_VIEW_STATE_MODE, 4
.set PROC_VIEW_STATE_RESUME, 8
.set PROC_VIEW_STATE_BYTES, 12
.set PROC_VIEW_NORMAL, 0
.set PROC_VIEW_MAXIMIZED, 1
.set PROC_VIEW_MINIMIZED, 2
.set PROC_VIEW_STATE, BOOT_LOAD_ADDRESS + (.Lproc_view_state - multiboot_header)
.set PROC_VIEW_STATE_END, PROC_VIEW_STATE + PROCESS_WINDOW_COUNT * PROC_VIEW_STATE_BYTES
.set PROC_VIEW_MAX_PID, BOOT_LOAD_ADDRESS + (.Lproc_view_max_pid - multiboot_header)
.set PROC_VIEW_DOCK_LEFT, BOOT_LOAD_ADDRESS + (.Lproc_view_dock_left - multiboot_header)
.set PROC_VIEW_DOCK_TOP, BOOT_LOAD_ADDRESS + (.Lproc_view_dock_top - multiboot_header)
.set PROC_VIEW_DOCK_COUNT, BOOT_LOAD_ADDRESS + (.Lproc_view_dock_count - multiboot_header)
.set PROC_VIEW_DOCK_PIDS, BOOT_LOAD_ADDRESS + (.Lproc_view_dock_pids - multiboot_header)
.set PROC_VIEW_HINT_A, BOOT_LOAD_ADDRESS + (.Lproc_view_hint_a - multiboot_header)
.set PROC_VIEW_HINT_B, BOOT_LOAD_ADDRESS + (.Lproc_view_hint_b - multiboot_header)
.set PROC_VIEW_HINT_CURRENT, BOOT_LOAD_ADDRESS + (.Lproc_view_hint_current - multiboot_header)
.set PROC_VIEW_DOCK_HEIGHT, BOOT_LOAD_ADDRESS + (.Lproc_view_dock_height - multiboot_header)
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
.set PROC_VIEW_FOCUSED, BOOT_LOAD_ADDRESS + (boot_application_focused_window - multiboot_header)
.endif

# EAX PID. Report lifecycle/clicks without moving the terminal prompt.
.macro proc_view_trace action
    pushl %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lproc_view_trace_\action - multiboot_header)), %esi
    movl $(.Lproc_view_trace_\action\()_end - .Lproc_view_trace_\action), %ecx
    call boot_write_bytes
    call boot_write_int
    movb $10, %al
    call boot_write_byte
    popl %esi
.endm

# EAX PID, EBX slot index, EDI descriptor, ESI bounds destination -> EAX visible.
.Lproc_view_measure:
    movl $0, PROC_VIEW_IS_MAXIMIZED(%esi)
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    call .Lproc_view_get_state
    cmpl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_no_bounds
    cmpl $PROC_VIEW_MAXIMIZED, PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_max_bounds
.else
    movl PROC_VIEW_MAX_PID, %edx
    testl %edx, %edx
    jz .Lproc_view_measure_mode
    cmpl %edx, %eax
    jne .Lproc_view_no_bounds
    jmp .Lproc_view_max_bounds
.Lproc_view_measure_mode:
    imull $PROC_VIEW_STATE_BYTES, %ebx, %edx
    cmpl PROC_VIEW_STATE + PROC_VIEW_STATE_PID(%edx), %eax
    jne .Lproc_view_normal_bounds
    cmpl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE + PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_no_bounds
.endif
    call .Lproc_view_measure_normal_frame
    testl %eax, %eax
    jz .Lproc_view_no_bounds
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    movl %ebx, %eax
    call boot_app_process_window_position
    movl %eax, PROC_VIEW_X(%esi)
    movl %edx, PROC_VIEW_Y(%esi)
    movl %ebx, %eax
    call boot_app_process_window_size
    movl %eax, PROC_VIEW_W(%esi)
    movl %edx, PROC_VIEW_H(%esi)
.endif
    jmp .Lproc_view_content_bounds

# Authored normal geometry used on first registration. The window manager
# then tracks its position independently of the process descriptor.
.Lproc_view_measure_normal_frame:
.Lproc_view_normal_bounds:
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %eax
    shrl $1, %eax
    leal -2 * PROC_VIEW_MARGIN(%eax), %ecx
    cmpl $116, %ecx
    jl .Lproc_view_no_bounds
    movl $PROC_VIEW_MAX_WIDTH, %edx
    cmpl %edx, %ecx
    cmovgl %edx, %ecx
    movl PROCESS_WINDOW_WIDTH(%edi), %edx
    cmpl %edx, %ecx
    cmovgl %edx, %ecx
    movl %ecx, PROC_VIEW_W(%esi)
    movl %eax, %edx
    subl %ecx, %edx
    shrl $1, %edx
    testl %ebx, %ebx
    jz 1f
    addl %eax, %edx
1:
    movl %edx, PROC_VIEW_X(%esi)
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %eax
    subl PROC_VIEW_DOCK_HEIGHT, %eax
    leal -2 * PROC_VIEW_MARGIN(%eax), %ecx
    cmpl $112, %ecx
    jl .Lproc_view_no_bounds
    movl $PROC_VIEW_MAX_HEIGHT, %edx
    cmpl %edx, %ecx
    cmovgl %edx, %ecx
    movl PROCESS_WINDOW_HEIGHT(%edi), %edx
    cmpl %edx, %ecx
    cmovgl %edx, %ecx
    movl %ecx, PROC_VIEW_H(%esi)
    subl %ecx, %eax
    shrl $1, %eax
    movl %eax, PROC_VIEW_Y(%esi)
    movl $1, %eax
    ret
.Lproc_view_max_bounds:
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %eax
    movl %eax, PROC_VIEW_W(%esi)
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %ecx
    subl PROC_VIEW_DOCK_HEIGHT, %ecx
    cmpl $112, %ecx
    jl .Lproc_view_no_bounds
    movl %ecx, PROC_VIEW_H(%esi)
    movl $0, PROC_VIEW_X(%esi)
    movl $0, PROC_VIEW_Y(%esi)
    movl $1, PROC_VIEW_IS_MAXIMIZED(%esi)

.Lproc_view_content_bounds:
    movl PROC_VIEW_X(%esi), %edx
    movl PROC_VIEW_W(%esi), %ecx
    leal -PROC_VIEW_CONTROL_PITCH(%edx,%ecx), %eax
    movl %eax, PROC_VIEW_CLOSE_X(%esi)
    subl $2 * PROC_VIEW_MARGIN, %ecx
    movl PROCESS_WINDOW_BUTTON_WIDTH(%edi), %eax
    cmpl %eax, %ecx
    cmovgl %eax, %ecx
    movl %ecx, PROC_VIEW_BUTTON_W(%esi)
    movl PROC_VIEW_W(%esi), %eax
    subl %ecx, %eax
    shrl $1, %eax
    addl %edx, %eax
    movl %eax, PROC_VIEW_BUTTON_X(%esi)

    movl PROC_VIEW_Y(%esi), %eax
    movl PROC_VIEW_H(%esi), %ecx
    leal 5(%eax), %edx
    movl %edx, PROC_VIEW_CLOSE_Y(%esi)
    leal -PROC_VIEW_HEADER - PROC_VIEW_MARGIN - 28(%ecx), %edx
    movl PROCESS_WINDOW_BUTTON_HEIGHT(%edi), %ecx
    cmpl %ecx, %edx
    cmovgl %ecx, %edx
    movl %edx, PROC_VIEW_BUTTON_H(%esi)
    neg %edx
    addl PROC_VIEW_H(%esi), %edx
    leal -PROC_VIEW_MARGIN(%eax,%edx), %edx
    movl %edx, PROC_VIEW_BUTTON_Y(%esi)
    leal PROC_VIEW_HEADER - PROC_VIEW_TEXT_HEIGHT(%eax,%edx), %eax
    shrl $1, %eax
    movl %eax, PROC_VIEW_LABEL_Y(%esi)
    movl $1, %eax
    ret
.Lproc_view_no_bounds:
    xorl %eax, %eax
    ret

.macro proc_view_fill x, y, width, height, color
    pushl \color
    pushl \height
    pushl \width
    pushl \y
    pushl \x
    call boot_gui_fill
    addl $20, %esp
.endm

.ifdef ARCTICC_BOOT_SHARED_WINDOWS
.globl boot_process_window_view_set_dock_height
boot_process_window_view_set_dock_height:
    movl %eax, PROC_VIEW_DOCK_HEIGHT
    ret

# Draw only the unified window in EAX. Process bounds are always absolute.
.globl boot_process_window_view_draw_one
boot_process_window_view_draw_one:
    subl $APP_WINDOW_PROCESS_BASE, %eax
    cmpl $PROCESS_WINDOW_COUNT, %eax
    jae .Lproc_view_draw_one_done
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $PROC_VIEW_BOUNDS_BYTES, %esp
    movl %eax, %ebx
    movl %esp, %esi
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header)
    call .Lproc_view_draw_slot
    addl $PROC_VIEW_BOUNDS_BYTES, %esp
    popl %edi
    popl %esi
    popl %ebx
.Lproc_view_draw_one_done:
    ret
.else
# EAX taskbar height. Caller selects absolute coordinates and scene clip.
boot_process_window_view_draw:
    movl %eax, PROC_VIEW_DOCK_HEIGHT
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $PROC_VIEW_BOUNDS_BYTES, %esp
    movl %esp, %esi
    xorl %ebx, %ebx
.Lproc_view_draw_next:
    call .Lproc_view_draw_slot
    incl %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jb .Lproc_view_draw_next
    addl $PROC_VIEW_BOUNDS_BYTES, %esp
    popl %edi
    popl %esi
    popl %ebx
    ret
.endif

.Lproc_view_draw_slot:
    movl %ebx, %eax
    call boot_process_window_at
    testl %eax, %eax
    jz .Lproc_view_draw_advance
    movl %edx, %edi
    call .Lproc_view_measure
    testl %eax, %eax
    jz .Lproc_view_draw_advance
    movl PROC_VIEW_X(%esi), %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header), %eax
    jge .Lproc_view_draw_advance
    addl PROC_VIEW_W(%esi), %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header), %eax
    jle .Lproc_view_draw_advance
    movl PROC_VIEW_Y(%esi), %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header), %eax
    jge .Lproc_view_draw_advance
    addl PROC_VIEW_H(%esi), %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header), %eax
    jle .Lproc_view_draw_advance
    jmp .Lproc_view_draw_window
.Lproc_view_draw_advance:
    ret

.Lproc_view_draw_window:
    proc_view_fill PROC_VIEW_X(%esi), PROC_VIEW_Y(%esi), PROC_VIEW_W(%esi), PROC_VIEW_H(%esi), PROCESS_WINDOW_BACKGROUND(%edi)
    proc_view_fill PROC_VIEW_X(%esi), PROC_VIEW_Y(%esi), PROC_VIEW_W(%esi), $PROC_VIEW_HEADER, $0x274155
    proc_view_fill PROC_VIEW_BUTTON_X(%esi), PROC_VIEW_BUTTON_Y(%esi), PROC_VIEW_BUTTON_W(%esi), PROC_VIEW_BUTTON_H(%esi), PROCESS_WINDOW_BUTTON_BACKGROUND(%edi)
    call .Lproc_view_draw_controls

    # Title is left-aligned and clipped before the kernel-owned controls.
    movsbl PROCESS_WINDOW_TITLE_SPACING(%edi), %eax
    pushl %eax
    movl PROC_VIEW_W(%esi), %ecx
    subl $(3 * PROC_VIEW_CONTROL_PITCH + 15), %ecx
    movl PROC_VIEW_Y(%esi), %edx
    addl $(PROC_VIEW_HEADER - PROC_VIEW_TEXT_HEIGHT) / 2, %edx
    movl PROC_VIEW_X(%esi), %eax
    addl $10, %eax
    pushl $0
    pushl $0xf1f6fa
    leal PROCESS_WINDOW_TITLE_LENGTH(%edi), %edi
    pushl %edi
    subl $PROCESS_WINDOW_TITLE_LENGTH, %edi
    pushl %ecx
    pushl %edx
    pushl %eax
    call .Lproc_view_draw_text
    addl $28, %esp

    movsbl PROCESS_WINDOW_LABEL_SPACING(%edi), %eax
    pushl %eax
    movl PROC_VIEW_W(%esi), %ecx
    subl $2 * PROC_VIEW_MARGIN, %ecx
    movl PROC_VIEW_X(%esi), %eax
    addl $PROC_VIEW_MARGIN, %eax
    pushl $1
    pushl PROCESS_WINDOW_FOREGROUND(%edi)
    leal PROCESS_WINDOW_LABEL_LENGTH(%edi), %edx
    pushl %edx
    pushl %ecx
    pushl PROC_VIEW_LABEL_Y(%esi)
    pushl %eax
    call .Lproc_view_draw_text
    addl $28, %esp

    movzbl PROCESS_WINDOW_ICON_WIDTH(%edi), %eax
    testl %eax, %eax
    jnz .Lproc_view_draw_icon
    movsbl PROCESS_WINDOW_BUTTON_SPACING(%edi), %eax
    pushl %eax

    movl PROC_VIEW_BUTTON_W(%esi), %ecx
    subl $12, %ecx
    movl PROC_VIEW_BUTTON_H(%esi), %edx
    subl $PROC_VIEW_TEXT_HEIGHT, %edx
    sarl $1, %edx
    addl PROC_VIEW_BUTTON_Y(%esi), %edx
    movl PROC_VIEW_BUTTON_X(%esi), %eax
    addl $6, %eax
    pushl $1
    pushl PROCESS_WINDOW_BUTTON_FOREGROUND(%edi)
    leal PROCESS_WINDOW_BUTTON_LENGTH(%edi), %edi
    pushl %edi
    subl $PROCESS_WINDOW_BUTTON_LENGTH, %edi
    pushl %ecx
    pushl %edx
    pushl %eax
    call .Lproc_view_draw_text
    addl $28, %esp
    ret

.Lproc_view_draw_icon:
    movl PROC_VIEW_BUTTON_W(%esi), %ecx
    subl %eax, %ecx
    shrl $1, %ecx
    addl PROC_VIEW_BUTTON_X(%esi), %ecx
    leal PROCESS_WINDOW_ICON_PIXELS(%edi), %edx
    pushl %edx
    movzbl PROCESS_WINDOW_ICON_HEIGHT(%edi), %edx
    pushl %edx
    pushl %eax
    movl PROC_VIEW_BUTTON_H(%esi), %eax
    subl %edx, %eax
    shrl $1, %eax
    addl PROC_VIEW_BUTTON_Y(%esi), %eax
    pushl %eax
    pushl %ecx
    call boot_gui_draw_alpha_pixels
    addl $20, %esp
    ret

.macro proc_view_title_mark x, y, width, height
    leal \x(%ebx), %eax
    movl PROC_VIEW_CLOSE_Y(%esi), %edx
    addl $\y, %edx
    proc_view_fill %eax, %edx, $\width, $\height, $0xf1f6fa
.endm

.Lproc_view_draw_controls:
    proc_view_fill PROC_VIEW_CLOSE_X(%esi), PROC_VIEW_CLOSE_Y(%esi), $PROC_VIEW_CONTROL_WIDTH, $PROC_VIEW_CONTROL_HEIGHT, $0x8c3546
    movl PROC_VIEW_CLOSE_X(%esi), %eax
    addl $(PROC_VIEW_CONTROL_WIDTH - GUI_CELL_WIDTH * 2) / 2, %eax
    movl PROC_VIEW_CLOSE_Y(%esi), %edx
    addl $(PROC_VIEW_CONTROL_HEIGHT - PROC_VIEW_TEXT_HEIGHT) / 2, %edx
    pushl $2
    pushl $0xffffff
    pushl $(BOOT_LOAD_ADDRESS + (.Lproc_view_close_symbol - multiboot_header))
    pushl %edx
    pushl %eax
    call boot_gui_text
    addl $20, %esp

    pushl %ebx
    movl PROC_VIEW_CLOSE_X(%esi), %ebx
    subl $PROC_VIEW_CONTROL_PITCH, %ebx
    proc_view_fill %ebx, PROC_VIEW_CLOSE_Y(%esi), $PROC_VIEW_CONTROL_WIDTH, $PROC_VIEW_CONTROL_HEIGHT, $0x365568
    cmpl $0, PROC_VIEW_IS_MAXIMIZED(%esi)
    je .Lproc_view_draw_max_icon
    proc_view_title_mark 11, 6, 11, 1
    proc_view_title_mark 21, 7, 1, 9
    proc_view_title_mark 18, 15, 3, 1
    subl $3, %ebx
.Lproc_view_draw_max_icon:
    proc_view_title_mark 9, 8, 12, 1
    proc_view_title_mark 9, 9, 1, 8
    proc_view_title_mark 20, 9, 1, 8
    proc_view_title_mark 9, 17, 12, 1
    cmpl $0, PROC_VIEW_IS_MAXIMIZED(%esi)
    je .Lproc_view_draw_min_icon
    addl $3, %ebx
.Lproc_view_draw_min_icon:
    subl $PROC_VIEW_CONTROL_PITCH, %ebx
    proc_view_fill %ebx, PROC_VIEW_CLOSE_Y(%esi), $PROC_VIEW_CONTROL_WIDTH, $PROC_VIEW_CONTROL_HEIGHT, $0x365568
    proc_view_title_mark 9, 15, 12, 2
    popl %ebx
    ret

# cdecl draw_text(left, top, width, length-plus-UTF8, color, centered, spacing).
# Keep every copied UTF-8 character complete and bounded to its widget width.
.Lproc_view_draw_text:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $65, %esp
    movl 16(%ebp), %eax
    subl $GUI_CELL_WIDTH * 2, %eax
    jl .Lproc_view_text_return
    xorl %edx, %edx
    movl 32(%ebp), %ecx
    addl $GUI_CELL_WIDTH * 2, %ecx
    divl %ecx
    leal 1(%eax), %ecx
    movl 20(%ebp), %esi
    movl %esp, %edi
    call .Lproc_view_copy_caption
    movl 8(%ebp), %eax
    cmpl $0, 28(%ebp)
    je .Lproc_view_text_draw
    testl %ecx, %ecx
    jz .Lproc_view_text_return
    decl %ecx
    movl 32(%ebp), %edx
    addl $GUI_CELL_WIDTH * 2, %edx
    imull %edx, %ecx
    addl $GUI_CELL_WIDTH * 2, %ecx
    movl 16(%ebp), %edx
    subl %ecx, %edx
    shrl $1, %edx
    addl %edx, %eax
.Lproc_view_text_draw:
    movl %esp, %edx
    pushl 32(%ebp)
    pushl $2
    pushl 24(%ebp)
    pushl %edx
    pushl 12(%ebp)
    pushl %eax
    call boot_gui_text_spaced
    addl $24, %esp
.Lproc_view_text_return:
    addl $65, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Copy up to ECX code points from length-prefixed ESI, NUL-terminate at
# EDI, and return the copied code point count in ECX.
.Lproc_view_copy_caption:
    pushl %ebx
    movl %ecx, %ebx
    cld
    lodsl
    movl $64, %ecx
    cmpl %ecx, %eax
    cmoval %ecx, %eax
    leal (%esi,%eax), %edx
    xorl %ecx, %ecx
.Lproc_view_text_char:
    cmpl %edx, %esi
    jae .Lproc_view_text_end
    cmpl %ebx, %ecx
    jae .Lproc_view_text_end
    cmpb $0, (%esi)
    je .Lproc_view_text_end
    incl %ecx
    movsb
.Lproc_view_text_continuation:
    cmpl %edx, %esi
    jae .Lproc_view_text_end
    movb (%esi), %al
    andb $0xc0, %al
    cmpb $0x80, %al
    jne .Lproc_view_text_char
    movsb
    jmp .Lproc_view_text_continuation
.Lproc_view_text_end:
    movb $0, (%edi)
    popl %ebx
    ret

.macro proc_view_hit x, y, width, height, miss
    movl 8(%ebp), %eax
    subl \x, %eax
    cmpl \width, %eax
    jae \miss
    movl 12(%ebp), %eax
    subl \y, %eax
    cmpl \height, %eax
    jae \miss
.endm

# EAX mouse X, EDX mouse Y, ECX maximum columns. Return a safe NUL-terminated
# hint only for a hit on an icon button. The pointer changes with visible text.
.globl boot_process_window_view_hint
boot_process_window_view_hint:
    pushl %ecx
    pushl %edx
    pushl %eax
    call .Lproc_view_hint_at
    addl $12, %esp
    ret
.Lproc_view_hint_at:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $PROC_VIEW_BOUNDS_BYTES, %esp
    cmpl $0, 16(%ebp)
    jle .Lproc_view_hint_empty
    movl %esp, %esi
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    call boot_app_window_at
    subl $APP_WINDOW_PROCESS_BASE, %eax
    cmpl $PROCESS_WINDOW_COUNT, %eax
    jae .Lproc_view_hint_empty
    movl %eax, %ebx
.else
    xorl %ebx, %ebx
.endif
.Lproc_view_hint_next:
    movl %ebx, %eax
    call boot_process_window_at
    testl %eax, %eax
    jz .Lproc_view_hint_advance
    movl %edx, %edi
    cmpb $0, PROCESS_WINDOW_ICON_WIDTH(%edi)
    je .Lproc_view_hint_advance
    call .Lproc_view_measure
    testl %eax, %eax
    jz .Lproc_view_hint_advance
    proc_view_hit PROC_VIEW_BUTTON_X(%esi), PROC_VIEW_BUTTON_Y(%esi), PROC_VIEW_BUTTON_W(%esi), PROC_VIEW_BUTTON_H(%esi), .Lproc_view_hint_advance
    leal PROCESS_WINDOW_BUTTON_LENGTH(%edi), %esi
    movl $PROC_VIEW_HINT_A, %edi
    cmpl %edi, PROC_VIEW_HINT_CURRENT
    jne .Lproc_view_hint_copy
    movl $PROC_VIEW_HINT_B, %edi
.Lproc_view_hint_copy:
    movl 16(%ebp), %ecx
    pushl %edi
    call .Lproc_view_copy_caption
    popl %esi
    cmpb $0, (%esi)
    je .Lproc_view_hint_empty
    movl %edi, %ecx
    subl %esi, %ecx
    incl %ecx
    movl %esi, %eax
    movl PROC_VIEW_HINT_CURRENT, %edi
    testl %edi, %edi
    jz .Lproc_view_hint_set
    repe cmpsb
    jne .Lproc_view_hint_set
    movl PROC_VIEW_HINT_CURRENT, %eax
    jmp .Lproc_view_hint_done
.Lproc_view_hint_set:
    movl %eax, PROC_VIEW_HINT_CURRENT
    jmp .Lproc_view_hint_done
.Lproc_view_hint_advance:
.ifndef ARCTICC_BOOT_SHARED_WINDOWS
    incl %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jb .Lproc_view_hint_next
.endif
.Lproc_view_hint_empty:
    xorl %eax, %eax
.Lproc_view_hint_done:
    addl $PROC_VIEW_BOUNDS_BYTES, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Return EAX=1 for clicks on the process Form, including inert content.
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
.globl boot_process_window_view_press_one
boot_process_window_view_press_one:
    pushl %eax
    pushl BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)
    pushl BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)
    call .Lproc_view_press_at
    addl $12, %esp
    ret
.else
# EAX mouse X, EDX mouse Y.
boot_process_window_view_press:
    pushl %edx
    pushl %eax
    call .Lproc_view_press_at
    addl $8, %esp
    ret
.endif
.Lproc_view_press_at:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $PROC_VIEW_BOUNDS_BYTES + 4, %esp
    leal 4(%esp), %esi
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    movl 16(%ebp), %ebx
    subl $APP_WINDOW_PROCESS_BASE, %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jae .Lproc_view_hit_advance
.else
    xorl %ebx, %ebx
.endif
.Lproc_view_hit_next:
    movl %ebx, %eax
    call boot_process_window_at
    testl %eax, %eax
    jz .Lproc_view_hit_advance
    movl %eax, (%esp)
    movl %edx, %edi
    call .Lproc_view_measure
    testl %eax, %eax
    jz .Lproc_view_hit_advance
    proc_view_hit PROC_VIEW_X(%esi), PROC_VIEW_Y(%esi), PROC_VIEW_W(%esi), PROC_VIEW_H(%esi), .Lproc_view_hit_advance
    proc_view_hit PROC_VIEW_CLOSE_X(%esi), PROC_VIEW_CLOSE_Y(%esi), $PROC_VIEW_CONTROL_WIDTH, $PROC_VIEW_CONTROL_HEIGHT, .Lproc_view_hit_check_max
    movl (%esp), %eax
    call boot_process_stop_background
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    # Removal from the shared stack and focus changes are committed by poll.
    jmp .Lproc_view_hit_handled
.else
    testl %eax, %eax
    jz .Lproc_view_hit_handled
    movl (%esp), %eax
    call .Lproc_view_minimize
    jmp .Lproc_view_hit_redraw
.endif
.Lproc_view_hit_check_max:
    movl PROC_VIEW_CLOSE_X(%esi), %ecx
    subl $PROC_VIEW_CONTROL_PITCH, %ecx
    proc_view_hit %ecx, PROC_VIEW_CLOSE_Y(%esi), $PROC_VIEW_CONTROL_WIDTH, $PROC_VIEW_CONTROL_HEIGHT, .Lproc_view_hit_check_min
    movl (%esp), %eax
    call .Lproc_view_toggle_max
    jmp .Lproc_view_hit_redraw
.Lproc_view_hit_check_min:
    movl PROC_VIEW_CLOSE_X(%esi), %ecx
    subl $2 * PROC_VIEW_CONTROL_PITCH, %ecx
    proc_view_hit %ecx, PROC_VIEW_CLOSE_Y(%esi), $PROC_VIEW_CONTROL_WIDTH, $PROC_VIEW_CONTROL_HEIGHT, .Lproc_view_hit_check_button
    movl (%esp), %eax
    call .Lproc_view_minimize
    jmp .Lproc_view_hit_redraw
.Lproc_view_hit_check_button:
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    proc_view_hit PROC_VIEW_X(%esi), PROC_VIEW_Y(%esi), PROC_VIEW_W(%esi), $PROC_VIEW_HEADER, .Lproc_view_hit_content
    leal APP_WINDOW_PROCESS_BASE(%ebx), %eax
    call boot_app_window_drag_start
    jmp .Lproc_view_hit_handled
.Lproc_view_hit_content:
.endif
    proc_view_hit PROC_VIEW_BUTTON_X(%esi), PROC_VIEW_BUTTON_Y(%esi), PROC_VIEW_BUTTON_W(%esi), PROC_VIEW_BUTTON_H(%esi), .Lproc_view_hit_handled
    movl (%esp), %eax
    call boot_process_window_click
    testl %eax, %eax
    jz .Lproc_view_hit_handled
    movl (%esp), %eax
    proc_view_trace click
    jmp .Lproc_view_hit_handled
.Lproc_view_hit_redraw:
    call boot_view_redraw_scene
.Lproc_view_hit_handled:
    movl $1, %eax
    jmp .Lproc_view_hit_return
.Lproc_view_hit_advance:
.ifndef ARCTICC_BOOT_SHARED_WINDOWS
    incl %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jb .Lproc_view_hit_next
.endif
    xorl %eax, %eax
.Lproc_view_hit_return:
    addl $PROC_VIEW_BOUNDS_BYTES + 4, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Store compact dock bounds on each draw. Inputs are absolute left and top
# in EAX/EDX, plus the number of available 36-pixel slots in ECX.
.globl boot_process_window_view_taskbar_draw
boot_process_window_view_taskbar_draw:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, PROC_VIEW_DOCK_LEFT
    movl %edx, PROC_VIEW_DOCK_TOP
    movl $0, PROC_VIEW_DOCK_COUNT
    testl %ecx, %ecx
    jle .Lproc_view_dock_draw_done
    movl %ecx, %ebp
    movl %eax, %esi
    xorl %ebx, %ebx
.Lproc_view_dock_draw_next:
    cmpl PROC_VIEW_DOCK_COUNT, %ebp
    jle .Lproc_view_dock_draw_done
    movl %ebx, %eax
    call boot_process_window_at
    testl %eax, %eax
    jz .Lproc_view_dock_draw_advance
    movl %edx, %edi
    movl PROC_VIEW_DOCK_COUNT, %ecx
    movl %eax, PROC_VIEW_DOCK_PIDS(,%ecx,4)
    incl PROC_VIEW_DOCK_COUNT
    call .Lproc_view_get_state
    movl $0x2d6875, %ecx
    cmpl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_dock_min_color
    cmpl $PROC_VIEW_MAXIMIZED, PROC_VIEW_STATE_MODE(%edx)
    jne .Lproc_view_dock_draw_button
    movl $0x327e87, %ecx
    jmp .Lproc_view_dock_draw_button
.Lproc_view_dock_min_color:
    movl $0x1b354c, %ecx
.Lproc_view_dock_draw_button:
    proc_view_fill %esi, PROC_VIEW_DOCK_TOP, $PROC_VIEW_DOCK_WIDTH, $PROC_VIEW_DOCK_BUTTON_HEIGHT, %ecx
    movl PROC_VIEW_DOCK_TOP, %eax
    addl $(PROC_VIEW_DOCK_BUTTON_HEIGHT - PROC_VIEW_TEXT_HEIGHT) / 2, %eax
    leal PROCESS_WINDOW_TITLE_LENGTH(%edi), %edx
    pushl $-2
    pushl $1
    pushl $0xf1f6fa
    pushl %edx
    pushl $PROC_VIEW_DOCK_WIDTH
    pushl %eax
    pushl %esi
    call .Lproc_view_draw_text
    addl $28, %esp
    imull $PROC_VIEW_STATE_BYTES, %ebx, %eax
    cmpl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE + PROC_VIEW_STATE_MODE(%eax)
    je .Lproc_view_dock_draw_next_button
    leal 5(%esi), %eax
    movl PROC_VIEW_DOCK_TOP, %edx
    addl $(PROC_VIEW_DOCK_BUTTON_HEIGHT - 3), %edx
    proc_view_fill %eax, %edx, $(PROC_VIEW_DOCK_WIDTH - 10), $2, $0x9fe5e6
.Lproc_view_dock_draw_next_button:
    addl $PROC_VIEW_DOCK_PITCH, %esi
.Lproc_view_dock_draw_advance:
    incl %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jb .Lproc_view_dock_draw_next
.Lproc_view_dock_draw_done:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# EAX/EDX mouse cursor in absolute coordinates. Use the rendered PID, so a
# newly reused slot cannot intercept a click aimed at its previous owner.
.globl boot_process_window_view_taskbar_press
boot_process_window_view_taskbar_press:
    pushl %ebx
    pushl %esi
    subl PROC_VIEW_DOCK_TOP, %edx
    cmpl $PROC_VIEW_DOCK_BUTTON_HEIGHT, %edx
    jae .Lproc_view_dock_miss
    subl PROC_VIEW_DOCK_LEFT, %eax
    xorl %edx, %edx
    movl $PROC_VIEW_DOCK_PITCH, %ecx
    divl %ecx
    cmpl PROC_VIEW_DOCK_COUNT, %eax
    jae .Lproc_view_dock_miss
    cmpl $PROC_VIEW_DOCK_WIDTH, %edx
    jae .Lproc_view_dock_miss
    movl PROC_VIEW_DOCK_PIDS(,%eax,4), %esi
    xorl %ebx, %ebx
.Lproc_view_dock_find_pid:
    movl %ebx, %eax
    call boot_process_window_at
    cmpl %esi, %eax
    je .Lproc_view_dock_toggle
    incl %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jb .Lproc_view_dock_find_pid
    jmp .Lproc_view_dock_miss
.Lproc_view_dock_toggle:
    call .Lproc_view_get_state
    cmpl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_dock_restore
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    leal APP_WINDOW_PROCESS_BASE(%ebx), %eax
    cmpl PROC_VIEW_FOCUSED, %eax
    jne .Lproc_view_dock_focus
    movl %esi, %eax
    jmp .Lproc_view_dock_minimize
.else
    movl PROC_VIEW_MAX_PID, %ecx
    testl %ecx, %ecx
    jz .Lproc_view_dock_minimize
    cmpl %eax, %ecx
    je .Lproc_view_dock_minimize
    # A normal window can be fully hidden by another maximized process.
    xorl %eax, %eax
    call .Lproc_view_set_max_owner
    jmp .Lproc_view_dock_redraw
.endif
.Lproc_view_dock_restore:
    movl PROC_VIEW_STATE_RESUME(%edx), %ecx
    movl %ecx, PROC_VIEW_STATE_MODE(%edx)
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    leal APP_WINDOW_PROCESS_BASE(%ebx), %eax
.Lproc_view_dock_focus:
    call boot_app_window_show
    testl %eax, %eax
    jz .Lproc_view_dock_miss
    call boot_application_focus_window
.else
    cmpl $PROC_VIEW_MAXIMIZED, %ecx
    je .Lproc_view_dock_restore_max
    xorl %eax, %eax
.Lproc_view_dock_restore_max:
    call .Lproc_view_set_max_owner
.endif
    jmp .Lproc_view_dock_redraw
.Lproc_view_dock_minimize:
    call .Lproc_view_minimize
.Lproc_view_dock_redraw:
    call boot_view_redraw_scene
    movl $1, %eax
    jmp .Lproc_view_dock_press_done
.Lproc_view_dock_miss:
    xorl %eax, %eax
.Lproc_view_dock_press_done:
    popl %esi
    popl %ebx
    ret

# EAX PID and EBX slot. Start each reused slot in normal mode.
.Lproc_view_get_state:
    imull $PROC_VIEW_STATE_BYTES, %ebx, %edx
    addl $PROC_VIEW_STATE, %edx
    cmpl PROC_VIEW_STATE_PID(%edx), %eax
    je .Lproc_view_state_ready
    movl %eax, PROC_VIEW_STATE_PID(%edx)
    movl $PROC_VIEW_NORMAL, PROC_VIEW_STATE_MODE(%edx)
    movl $PROC_VIEW_NORMAL, PROC_VIEW_STATE_RESUME(%edx)
.Lproc_view_state_ready:
    ret

.Lproc_view_minimize:
    call .Lproc_view_get_state
    movl PROC_VIEW_STATE_MODE(%edx), %ecx
    movl %ecx, PROC_VIEW_STATE_RESUME(%edx)
    movl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE_MODE(%edx)
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    leal APP_WINDOW_PROCESS_BASE(%ebx), %eax
    call boot_app_window_hide
    jmp boot_application_focus_window
.else
    cmpl PROC_VIEW_MAX_PID, %eax
    jne .Lproc_view_state_ready
    movl $0, PROC_VIEW_MAX_PID
    ret
.endif

.Lproc_view_toggle_max:
    call .Lproc_view_get_state
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    movl PROC_VIEW_STATE_MODE(%edx), %ecx
    xorl $1, %ecx
    jmp .Lproc_view_apply_full_mode

# EAX is the shared window ID and EDX the requested normal/maximized mode.
# Resolve the current slot owner before updating the process view and geometry.
boot_process_window_view_set_full_mode:
    pushl %ebx
    pushl %edx
    subl $APP_WINDOW_PROCESS_BASE, %eax
    cmpl $PROCESS_WINDOW_COUNT, %eax
    jae .Lproc_view_full_mode_reject
    movl %eax, %ebx
    call boot_process_window_at
    testl %eax, %eax
    jz .Lproc_view_full_mode_reject
    call .Lproc_view_get_state
    cmpl $PROC_VIEW_MINIMIZED, PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_full_mode_reject
    popl %ecx
    call .Lproc_view_apply_full_mode
    popl %ebx
    ret
.Lproc_view_full_mode_reject:
    addl $4, %esp
    popl %ebx
    xorl %eax, %eax
    ret
.Lproc_view_apply_full_mode:
    movl %ecx, PROC_VIEW_STATE_MODE(%edx)
    movl %ecx, %edx
    movl %ebx, %eax
    call boot_app_process_window_set_maximized
    movl $1, %eax
    ret
.else
    cmpl $PROC_VIEW_MAXIMIZED, PROC_VIEW_STATE_MODE(%edx)
    je .Lproc_view_normalize
    movl $PROC_VIEW_MAXIMIZED, PROC_VIEW_STATE_MODE(%edx)
    jmp .Lproc_view_set_max_owner
.Lproc_view_normalize:
    movl $PROC_VIEW_NORMAL, PROC_VIEW_STATE_MODE(%edx)
    movl $0, PROC_VIEW_MAX_PID
    ret

# Only one process can cover the workspace. Showing another restores the
# previous visible maximized owner to normal without touching minimized ones.
.Lproc_view_set_max_owner:
    movl PROC_VIEW_MAX_PID, %ecx
    cmpl %ecx, %eax
    je .Lproc_view_state_ready
    testl %ecx, %ecx
    jz .Lproc_view_max_owner_store
    movl $PROC_VIEW_STATE, %edx
.Lproc_view_max_owner_find:
    cmpl PROC_VIEW_STATE_PID(%edx), %ecx
    je .Lproc_view_max_owner_release
    addl $PROC_VIEW_STATE_BYTES, %edx
    cmpl $PROC_VIEW_STATE_END, %edx
    jb .Lproc_view_max_owner_find
    jmp .Lproc_view_max_owner_store
.Lproc_view_max_owner_release:
    movl $PROC_VIEW_NORMAL, PROC_VIEW_STATE_MODE(%edx)
.Lproc_view_max_owner_store:
    movl %eax, PROC_VIEW_MAX_PID
    ret
.endif

# EAX nonzero when the desktop is visible. Return 1 when the window generation
# advanced, so the caller can update any taskbar hint after repainting.
.set PROC_VIEW_POLL_DRAW, -16
.set PROC_VIEW_POLL_PID, -20
.set PROC_VIEW_POLL_LAYOUT, -24
.set PROC_VIEW_POLL_CACHE, -28
.set PROC_VIEW_POLL_SCENE, -32
.set PROC_VIEW_POLL_RECT, PROC_VIEW_POLL_SCENE - PROC_VIEW_BOUNDS_BYTES
boot_process_window_view_poll:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $PROC_VIEW_BOUNDS_BYTES + 20, %esp
    movl %eax, PROC_VIEW_POLL_DRAW(%ebp)
    movl $0, PROC_VIEW_POLL_SCENE(%ebp)
    call boot_process_window_generation
    cmpl BOOT_LOAD_ADDRESS + (.Lproc_view_generation - multiboot_header), %eax
    je .Lproc_view_poll_unchanged
    movl %eax, BOOT_LOAD_ADDRESS + (.Lproc_view_generation - multiboot_header)
    xorl %ebx, %ebx
.Lproc_view_poll_next:
    movl %ebx, %eax
    call boot_process_window_at
    movl %eax, PROC_VIEW_POLL_PID(%ebp)
    movl %edx, PROC_VIEW_POLL_LAYOUT(%ebp)
    imull $PROC_VIEW_CACHE_BYTES, %ebx, %esi
    addl $(BOOT_LOAD_ADDRESS + (.Lproc_view_cache - multiboot_header)), %esi
    movl %esi, PROC_VIEW_POLL_CACHE(%ebp)
    cmpl PROC_VIEW_CACHE_OWNER(%esi), %eax
    jne .Lproc_view_poll_owner_changed
    testl %eax, %eax
    jz .Lproc_view_poll_advance

    # An existing owner can change only the label. Compare its bounded bytes
    # before repainting the 16-pixel text band above the button.
    movl %edx, %edi
    addl $PROCESS_WINDOW_LABEL_LENGTH, %edi
    addl $PROC_VIEW_CACHE_LAYOUT + PROCESS_WINDOW_LABEL_LENGTH, %esi
    movl $(PROCESS_WINDOW_BUTTON_LENGTH - PROCESS_WINDOW_LABEL_LENGTH) / 4, %ecx
    cld
    repe cmpsl
    je .Lproc_view_poll_advance
    cmpl $0, PROC_VIEW_POLL_SCENE(%ebp)
    jne .Lproc_view_poll_store
    movl PROC_VIEW_POLL_LAYOUT(%ebp), %edi
    movl PROC_VIEW_POLL_PID(%ebp), %edx
    movl $1, %eax
    call .Lproc_view_damage_if_visible
    jmp .Lproc_view_poll_store

.Lproc_view_poll_owner_changed:
    movl PROC_VIEW_CACHE_OWNER(%esi), %eax
    testl %eax, %eax
    jz .Lproc_view_poll_open
    proc_view_trace closed
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    movl $1, PROC_VIEW_POLL_SCENE(%ebp)
    leal APP_WINDOW_PROCESS_BASE(%ebx), %eax
    cmpl PROC_VIEW_FOCUSED, %eax
    jne .Lproc_view_poll_remove_unfocused
    call boot_app_window_close
    call boot_application_focus_window
    jmp .Lproc_view_poll_open
.Lproc_view_poll_remove_unfocused:
    call boot_app_window_close
.else
    movl PROC_VIEW_POLL_CACHE(%ebp), %edi
    movl PROC_VIEW_CACHE_OWNER(%edi), %edx
    cmpl PROC_VIEW_MAX_PID, %edx
    jne .Lproc_view_poll_close_damage
    movl $0, PROC_VIEW_MAX_PID
    cmpl $0, PROC_VIEW_POLL_DRAW(%ebp)
    je .Lproc_view_poll_open
    call boot_view_redraw_scene
    jmp .Lproc_view_poll_open
.Lproc_view_poll_close_damage:
    addl $PROC_VIEW_CACHE_LAYOUT, %edi
    xorl %eax, %eax
    call .Lproc_view_damage_if_visible
.endif
.Lproc_view_poll_open:
    movl PROC_VIEW_POLL_PID(%ebp), %eax
    testl %eax, %eax
    jz .Lproc_view_poll_store
    proc_view_trace opened
    movl PROC_VIEW_POLL_LAYOUT(%ebp), %edi
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    leal PROC_VIEW_POLL_RECT(%ebp), %esi
    call .Lproc_view_measure_normal_frame
    testl %eax, %eax
    jz .Lproc_view_poll_store
    movl %ebx, %eax
    movl %esi, %ecx
    call boot_app_process_window_register
    testl %eax, %eax
    jz .Lproc_view_poll_store
    movl $1, PROC_VIEW_POLL_SCENE(%ebp)
    call boot_application_focus_new_process
.else
    movl PROC_VIEW_POLL_PID(%ebp), %edx
    xorl %eax, %eax
    call .Lproc_view_damage_if_visible
.endif

.Lproc_view_poll_store:
    movl PROC_VIEW_POLL_CACHE(%ebp), %edi
    movl PROC_VIEW_POLL_PID(%ebp), %eax
    movl %eax, PROC_VIEW_CACHE_OWNER(%edi)
    testl %eax, %eax
    jz .Lproc_view_poll_advance
    addl $PROC_VIEW_CACHE_LAYOUT, %edi
    movl PROC_VIEW_POLL_LAYOUT(%ebp), %esi
    movl $PROCESS_WINDOW_LAYOUT_BYTES / 4, %ecx
    cld
    rep movsl
.Lproc_view_poll_advance:
    incl %ebx
    cmpl $PROCESS_WINDOW_COUNT, %ebx
    jb .Lproc_view_poll_next
.ifdef ARCTICC_BOOT_SHARED_WINDOWS
    cmpl $0, PROC_VIEW_POLL_DRAW(%ebp)
    je .Lproc_view_poll_finished
    cmpl $0, PROC_VIEW_POLL_SCENE(%ebp)
    je .Lproc_view_poll_finished
    call boot_view_redraw_scene
.Lproc_view_poll_finished:
.endif
    movl $1, %eax
    jmp .Lproc_view_poll_return
.Lproc_view_poll_unchanged:
    xorl %eax, %eax
.Lproc_view_poll_return:
    addl $PROC_VIEW_BOUNDS_BYTES + 20, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# EDI old/new descriptor, EDX PID, EBX slot, EAX label-only flag.
.Lproc_view_damage_if_visible:
    cmpl $0, PROC_VIEW_POLL_DRAW(%ebp)
    je .Lproc_view_damage_done
    leal PROC_VIEW_POLL_RECT(%ebp), %esi
    pushl %eax
    movl %edx, %eax
    call .Lproc_view_measure
    movl %eax, %edx
    popl %eax
    testl %edx, %edx
    jz .Lproc_view_damage_done
    testl %eax, %eax
    jz .Lproc_view_damage_whole
    movl PROC_VIEW_W(%esi), %ecx
    subl $2 * PROC_VIEW_MARGIN, %ecx
    movl PROC_VIEW_X(%esi), %eax
    addl $PROC_VIEW_MARGIN, %eax
    pushl $PROC_VIEW_TEXT_HEIGHT
    pushl %ecx
    pushl PROC_VIEW_LABEL_Y(%esi)
    pushl %eax
    jmp .Lproc_view_damage_paint
.Lproc_view_damage_whole:
    pushl PROC_VIEW_H(%esi)
    pushl PROC_VIEW_W(%esi)
    pushl PROC_VIEW_Y(%esi)
    pushl PROC_VIEW_X(%esi)
.Lproc_view_damage_paint:
    call boot_gui_update_begin
    addl $16, %esp
    call boot_view_paint_scene
    call boot_gui_update_end
    # `update_end` clears the cursor save only if it uncovered the pointer.
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)
    jne .Lproc_view_damage_done
    call boot_view_draw_cursor
.Lproc_view_damage_done:
    ret

.Lproc_view_close_symbol: .asciz "X"
.Lproc_view_trace_opened: .ascii "GUI process window opened: "
.Lproc_view_trace_opened_end:
.Lproc_view_trace_click: .ascii "GUI process window click: "
.Lproc_view_trace_click_end:
.Lproc_view_trace_closed: .ascii "GUI process window closed: "
.Lproc_view_trace_closed_end:
.balign 4
.Lproc_view_dock_height: .long 0
.Lproc_view_generation: .long 0
.Lproc_view_max_pid: .long 0
.Lproc_view_dock_left: .long 0
.Lproc_view_dock_top: .long 0
.Lproc_view_dock_count: .long 0
.Lproc_view_dock_pids: .space PROCESS_WINDOW_COUNT * 4
.Lproc_view_state: .space PROCESS_WINDOW_COUNT * PROC_VIEW_STATE_BYTES
.Lproc_view_hint_current: .long 0
.Lproc_view_hint_a: .space PROCESS_WINDOW_BUTTON_MAX + 1
.Lproc_view_hint_b: .space PROCESS_WINDOW_BUTTON_MAX + 1
.balign 4
.Lproc_view_cache: .space PROCESS_WINDOW_COUNT * PROC_VIEW_CACHE_BYTES
.endif
