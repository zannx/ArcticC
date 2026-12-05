.section .text
.code32

# All storage is bounded. Text output is kept as logical UTF-8 lines and
# wrapped for the active display width when painted.
.set TERM_ROWS, 128
.set TERM_ROW_SIZE, 512
.set TERM_ROW_BYTES, TERM_ROW_SIZE - 5
.set TERM_VISUAL_ROWS, 256
.set TERM_HISTORY_COUNT, 16
.set TERM_HISTORY_SIZE, 4 + GUI_EDIT_BYTE_LIMIT + 1
.set TERM_PROMPT_BYTES, 128
.set TERM_TRACE_BYTES, 4096
.set TERM_MARGIN, 18
.set TERM_SCALE, 2
.set TERM_CELL_WIDTH, TERM_SCALE * GUI_CELL_WIDTH
.set TERM_LINE_HEIGHT, 20
.set TERM_PRESENT_ROWS, GUI_LOGICAL_MAX_HEIGHT / TERM_LINE_HEIGHT + 1
.set TERM_MAX_PROMPT_COLUMNS, (GUI_WIDTH - 2 * TERM_MARGIN) / TERM_CELL_WIDTH - 8
.set TERM_PAUSE_TICKS, 6000
.set TERM_BACKGROUND, 0x10191e
.set TERM_FOREGROUND, 0xd8eaec
.set TERM_PROMPT_COLOR, 0x79d0c2
.set TERM_INPUT_DIRTY, 1
.set TERM_FULL_DIRTY, 2
.set TERM_KEY, GUI_DOCUMENT_KEY_BASE

.set TERM_VIEW_X, BOOT_LOAD_ADDRESS + (boot_terminal_view_x - multiboot_header)
.set TERM_VIEW_Y, BOOT_LOAD_ADDRESS + (boot_terminal_view_y - multiboot_header)
.set TERM_VIEW_WIDTH, BOOT_LOAD_ADDRESS + (boot_terminal_view_width - multiboot_header)
.set TERM_VIEW_HEIGHT, BOOT_LOAD_ADDRESS + (boot_terminal_view_height - multiboot_header)
.set TERM_PAINT_WIDTH, BOOT_LOAD_ADDRESS + (.Lterminal_paint_width - multiboot_header)
.set TERM_PAINT_HEIGHT, BOOT_LOAD_ADDRESS + (.Lterminal_paint_height - multiboot_header)
.set TERM_LAYOUT_READY, BOOT_LOAD_ADDRESS + (.Lterminal_layout_ready - multiboot_header)
.set TERM_INITIALIZED, BOOT_LOAD_ADDRESS + (.Lterminal_initialized - multiboot_header)
.set TERM_DIRTY, BOOT_LOAD_ADDRESS + (.Lterminal_dirty - multiboot_header)
.set TERM_STYLE_DIRTY, BOOT_LOAD_ADDRESS + (.Lterminal_style_dirty - multiboot_header)
.set TERM_ACTIVE_BACKGROUND, BOOT_LOAD_ADDRESS + (.Lterminal_active_background - multiboot_header)
.set TERM_ACTIVE_FOREGROUND, BOOT_LOAD_ADDRESS + (.Lterminal_active_foreground - multiboot_header)
.set TERM_ACTIVE_PROMPT, BOOT_LOAD_ADDRESS + (.Lterminal_active_prompt - multiboot_header)
.set TERM_HEADER_HEIGHT, BOOT_LOAD_ADDRESS + (.Lterminal_header_height - multiboot_header)
.set TERM_TITLE, BOOT_LOAD_ADDRESS + (.Lterminal_title - multiboot_header)
.set TERM_PAUSED, BOOT_LOAD_ADDRESS + (.Lterminal_paused - multiboot_header)
.set TERM_EARLY_ACK, BOOT_LOAD_ADDRESS + (boot_terminal_early_key_ack - multiboot_header)
.set TERM_SUBMITTING, BOOT_LOAD_ADDRESS + (boot_terminal_submitting - multiboot_header)
.set TERM_HEAD, BOOT_LOAD_ADDRESS + (.Lterminal_head - multiboot_header)
.set TERM_USED, BOOT_LOAD_ADDRESS + (.Lterminal_used - multiboot_header)
.set TERM_LINES, BOOT_LOAD_ADDRESS + (.Lterminal_lines - multiboot_header)
.set TERM_COLUMNS, BOOT_LOAD_ADDRESS + (.Lterminal_columns - multiboot_header)
.set TERM_VISIBLE, BOOT_LOAD_ADDRESS + (.Lterminal_visible - multiboot_header)
.set TERM_INPUT_Y, BOOT_LOAD_ADDRESS + (.Lterminal_input_y - multiboot_header)
.set TERM_SCROLL, BOOT_LOAD_ADDRESS + (.Lterminal_scroll - multiboot_header)
.set TERM_VISUAL_NEXT, BOOT_LOAD_ADDRESS + (.Lterminal_visual_next - multiboot_header)
.set TERM_VISUAL_USED, BOOT_LOAD_ADDRESS + (.Lterminal_visual_used - multiboot_header)
.set TERM_VISUAL, BOOT_LOAD_ADDRESS + (.Lterminal_visual - multiboot_header)
.set TERM_PRESENT_COUNT, BOOT_LOAD_ADDRESS + (.Lterminal_present_count - multiboot_header)
.set TERM_PRESENT, BOOT_LOAD_ADDRESS + (.Lterminal_present - multiboot_header)
.set TERM_PROMPT, BOOT_LOAD_ADDRESS + (.Lterminal_prompt - multiboot_header)
.set TERM_PROMPT_LENGTH, BOOT_LOAD_ADDRESS + (.Lterminal_prompt_length - multiboot_header)
.set TERM_PROMPT_COLUMNS, BOOT_LOAD_ADDRESS + (.Lterminal_prompt_columns - multiboot_header)
.set TERM_PROMPT_CAPTURE, BOOT_LOAD_ADDRESS + (.Lterminal_prompt_capture - multiboot_header)
.set TERM_DISPLAY_TEXT, BOOT_LOAD_ADDRESS + (.Lterminal_display_text - multiboot_header)
.set TERM_EDITOR, BOOT_LOAD_ADDRESS + (.Lterminal_editor - multiboot_header)
.set TERM_HISTORY, BOOT_LOAD_ADDRESS + (.Lterminal_history - multiboot_header)
.set TERM_HISTORY_NEXT, BOOT_LOAD_ADDRESS + (.Lterminal_history_next - multiboot_header)
.set TERM_HISTORY_USED, BOOT_LOAD_ADDRESS + (.Lterminal_history_used - multiboot_header)
.set TERM_HISTORY_OFFSET, BOOT_LOAD_ADDRESS + (.Lterminal_history_offset - multiboot_header)
.set TERM_DRAFT, BOOT_LOAD_ADDRESS + (.Lterminal_draft - multiboot_header)
.set TERM_COMMAND, BOOT_LOAD_ADDRESS + (.Lterminal_command - multiboot_header)
.set TERM_TRACE_REMAINING, BOOT_LOAD_ADDRESS + (.Lterminal_trace_remaining - multiboot_header)
.set TERM_TRACE_PENDING, BOOT_LOAD_ADDRESS + (.Lterminal_trace_pending - multiboot_header)
.set TERM_BACKGROUND_REPORT, BOOT_LOAD_ADDRESS + (.Lterminal_background_report - multiboot_header)
.set TERM_ORIGIN_X, BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header)
.set TERM_ORIGIN_Y, BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header)
.set TERM_SCREEN_WIDTH, BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header)
.set TERM_SCREEN_HEIGHT, BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header)

.globl boot_terminal_view_x
.globl boot_terminal_view_y
.globl boot_terminal_view_width
.globl boot_terminal_view_height
.globl boot_terminal_init
.globl boot_terminal_draw
.globl boot_terminal_redraw
.globl boot_terminal_key
.globl boot_terminal_write
.globl boot_terminal_write_background
.globl boot_terminal_newline
.globl boot_terminal_clear
.globl boot_terminal_set_colors
.globl boot_terminal_reset_colors
.globl boot_terminal_set_title
.globl boot_terminal_write_history
.globl boot_terminal_get_mode
.globl boot_terminal_wait_key
.globl boot_terminal_early_key_ack
.globl boot_terminal_submitting

.macro terminal_origin_begin
    pushl TERM_ORIGIN_X
    pushl TERM_ORIGIN_Y
    pushl TERM_VIEW_X
    popl TERM_ORIGIN_X
    pushl TERM_VIEW_Y
    popl TERM_ORIGIN_Y
.endm

.macro terminal_origin_end
    popl TERM_ORIGIN_Y
    popl TERM_ORIGIN_X
.endm

boot_terminal_init:
    cmpl $0, TERM_INITIALIZED
    jne .Lterminal_init_done
    movl $1, TERM_INITIALIZED
    call boot_terminal_clear
    call .Lterminal_read_prompt
.Lterminal_init_done:
    ret

boot_terminal_clear:
    movl $0, TERM_HEAD
    movl $1, TERM_USED
    movl $0, TERM_LINES
    movb $0, TERM_LINES + 4
    movl $0, TERM_SCROLL
    movl $TERM_FULL_DIRTY, TERM_DIRTY
    ret

# EAX foreground, EDX background. COLOR also changes the prompt text color.
boot_terminal_set_colors:
    movl %eax, TERM_ACTIVE_PROMPT
    jmp .Lterminal_store_palette
boot_terminal_reset_colors:
    movl $TERM_PROMPT_COLOR, TERM_ACTIVE_PROMPT
    movl $TERM_FOREGROUND, %eax
    movl $TERM_BACKGROUND, %edx
.Lterminal_store_palette:
    movl %eax, TERM_ACTIVE_FOREGROUND
    movl %edx, TERM_ACTIVE_BACKGROUND
    movl $1, TERM_STYLE_DIRTY
    ret

# ESI and ECX describe a bounded title, with an empty value hiding the header.
boot_terminal_set_title:
    pushl %esi
    pushl %edi
    movl $GUI_EDIT_BYTE_LIMIT, %eax
    cmpl %eax, %ecx
    cmoval %eax, %ecx
    xorl %eax, %eax
    movl $TERM_LINE_HEIGHT, %edx
    testl %ecx, %ecx
    cmovnzl %edx, %eax
    movl %eax, TERM_HEADER_HEIGHT
    movl $TERM_TITLE, %edi
    cld
    rep movsb
    movb $0, (%edi)
    movl $1, TERM_STYLE_DIRTY
    popl %edi
    popl %esi
    ret

# Return the current character viewport in EAX columns and EDX rows.
boot_terminal_get_mode:
    movl TERM_PAINT_HEIGHT, %eax
    subl $(2 * TERM_MARGIN), %eax
    subl TERM_HEADER_HEIGHT, %eax
    xorl %edx, %edx
    testl %eax, %eax
    jle .Lterminal_mode_columns
    movl $TERM_LINE_HEIGHT, %ecx
    divl %ecx
    movl %eax, %edx
.Lterminal_mode_columns:
    movl TERM_COLUMNS, %eax
    ret

boot_terminal_write_history:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl TERM_HISTORY_USED, %edi
    movl TERM_HISTORY_NEXT, %ebx
    subl %edi, %ebx
    andl $(TERM_HISTORY_COUNT - 1), %ebx
    testl %edi, %edi
    jz .Lterminal_history_written
.Lterminal_history_write:
    imull $TERM_HISTORY_SIZE, %ebx, %eax
    movl TERM_HISTORY(%eax), %ecx
    leal TERM_HISTORY + 4(%eax), %esi
    call boot_terminal_write
    call boot_terminal_newline
    incl %ebx
    andl $(TERM_HISTORY_COUNT - 1), %ebx
    decl %edi
    jnz .Lterminal_history_write
.Lterminal_history_written:
    popl %edi
    popl %esi
    popl %ebx
    ret

# No arguments. A command can end a line without providing its own LF.
boot_terminal_newline:
    pushl %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lterminal_lf - multiboot_header)), %esi
    movl $1, %ecx
    call boot_terminal_write
    popl %esi
    ret

# ESI bytes, ECX count. Prompt and intermediate pipeline output have their
# own destinations. Normalize controls only for visible terminal output.
boot_terminal_write:
    testl %ecx, %ecx
    jz .Lterminal_write_empty
    cmpl $0, TERM_BACKGROUND_REPORT
    jne boot_terminal_write_background
    cmpl $0, TERM_PROMPT_CAPTURE
    jne .Lterminal_capture_prompt
    pushl %esi
    pushl %ecx
    call boot_terminal_pipeline_capture
    popl %ecx
    popl %esi
    testl %eax, %eax
    jnz .Lterminal_write_empty
    movl TERM_TRACE_REMAINING, %eax
    testl %eax, %eax
    jz .Lterminal_write_buffer
    pushl %ecx
    cmpl %ecx, %eax
    cmovll %eax, %ecx
    subl %ecx, TERM_TRACE_REMAINING
    call boot_write_bytes
    popl %ecx
    jmp .Lterminal_write_buffer

# Asynchronous output is not part of a command's trace or pipeline; its
# complete lines go straight to serial and the same transcript buffer.
boot_terminal_write_background:
    testl %ecx, %ecx
    jz .Lterminal_write_empty
    call boot_write_bytes
.Lterminal_write_buffer:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %ecx, %ebx
    call .Lterminal_current_row
    cld
.Lterminal_write_next:
    lodsb
    cmpb $10, %al
    je .Lterminal_write_newline
    cmpb $13, %al
    je .Lterminal_write_advance
    cmpb $32, %al
    jae .Lterminal_write_byte
    movb $32, %al
.Lterminal_write_byte:
    movl (%edi), %edx
    cmpl $(TERM_ROW_BYTES - 3), %edx
    jb .Lterminal_append_byte
    cmpl $TERM_ROW_BYTES, %edx
    jae .Lterminal_write_wrap
    movb %al, %cl
    andb $0xc0, %cl
    cmpb $0x80, %cl
    je .Lterminal_append_byte
.Lterminal_write_wrap:
    pushl %eax
    call .Lterminal_next_row
    popl %eax
    xorl %edx, %edx
.Lterminal_append_byte:
    movb %al, 4(%edi,%edx)
    incl %edx
    movl %edx, (%edi)
    movb $0, 4(%edi,%edx)
    jmp .Lterminal_write_advance
.Lterminal_write_newline:
    call .Lterminal_next_row
.Lterminal_write_advance:
    decl %ebx
    jnz .Lterminal_write_next
    movl $TERM_FULL_DIRTY, TERM_DIRTY
    popl %edi
    popl %esi
    popl %ebx
.Lterminal_write_empty:
    ret

.Lterminal_next_row:
    movl TERM_HEAD, %eax
    incl %eax
    andl $(TERM_ROWS - 1), %eax
    movl %eax, TERM_HEAD
    cmpl $TERM_ROWS, TERM_USED
    jae .Lterminal_new_row_clear
    incl TERM_USED
.Lterminal_new_row_clear:
    call .Lterminal_current_row
    movl $0, (%edi)
    movb $0, 4(%edi)
    ret

.Lterminal_current_row:
    movl TERM_HEAD, %edi
    imull $TERM_ROW_SIZE, %edi
    addl $TERM_LINES, %edi
    ret

.Lterminal_capture_prompt:
    pushl %esi
    pushl %edi
    movl TERM_PROMPT_LENGTH, %eax
    movl $(TERM_PROMPT_BYTES - 1), %edx
    subl %eax, %edx
    cmpl %edx, %ecx
    jbe .Lterminal_prompt_append
    movl %edx, %ecx
.Lterminal_prompt_boundary:
    testl %ecx, %ecx
    jz .Lterminal_prompt_append
    movzbl (%esi,%ecx), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    jne .Lterminal_prompt_append
    decl %ecx
    jmp .Lterminal_prompt_boundary
.Lterminal_prompt_append:
    leal TERM_PROMPT(%eax), %edi
    addl %ecx, TERM_PROMPT_LENGTH
    cld
    rep movsb
    movb $0, (%edi)
    popl %edi
    popl %esi
    ret

.Lterminal_read_prompt:
    movl $0, TERM_PROMPT_LENGTH
    movb $0, TERM_PROMPT
    movl $1, TERM_PROMPT_CAPTURE
.ifdef ARCTICC_BOOT_PRESENTATION
    call boot_terminal_write_custom_prompt
    testl %eax, %eax
    jnz .Lterminal_prompt_captured
.endif
    call boot_terminal_write_prompt
.Lterminal_prompt_captured:
    movl $0, TERM_PROMPT_CAPTURE
    xorl %ecx, %ecx
    xorl %edx, %edx
.Lterminal_prompt_count:
    cmpl TERM_PROMPT_LENGTH, %ecx
    jae .Lterminal_prompt_counted
    movzbl TERM_PROMPT(%ecx), %eax
    incl %ecx
    andb $0xc0, %al
    cmpb $0x80, %al
    je .Lterminal_prompt_count
    cmpl $TERM_MAX_PROMPT_COLUMNS, %edx
    jae .Lterminal_prompt_clip
    incl %edx
    jmp .Lterminal_prompt_count
.Lterminal_prompt_clip:
    decl %ecx
    movl %ecx, TERM_PROMPT_LENGTH
    movb $0, TERM_PROMPT(%ecx)
.Lterminal_prompt_counted:
    ret

# EDX is the key from boot_gui_poll. Return 0 when unchanged, 1 when the
# view is dirty, or 2 to close it. Do not retain another app's edit context.
boot_terminal_key:
    cmpl $27, %edx
    je .Lterminal_exit
    cmpl $12, %edx
    je .Lterminal_clear_transcript
    cmpl $(TERM_KEY | 0x49), %edx
    je .Lterminal_page_up
    cmpl $(TERM_KEY | 0x51), %edx
    je .Lterminal_page_down
    pushl %ebx
    movl %edx, %ebx
    call boot_gui_edit_get_context
    pushl %eax
    pushl GUI_DOCUMENT_FOCUS
    movl $TERM_EDITOR, %eax
    call boot_gui_edit_use_context
    movl $1, GUI_DOCUMENT_FOCUS
.ifdef ARCTICC_BOOT_MANAGEMENT
    cmpl $3, %ebx
    je .Lterminal_cancel_input
.endif
    cmpl $10, %ebx
    je .Lterminal_submit
    cmpl $13, %ebx
    je .Lterminal_submit
    cmpl $(TERM_KEY | 0x48), %ebx
    je .Lterminal_history_older
    cmpl $(TERM_KEY | 0x50), %ebx
    je .Lterminal_history_newer
    movl %ebx, %eax
    call boot_gui_edit_key_multiline
    testl %eax, %eax
    jz .Lterminal_key_restore
    jmp .Lterminal_key_changed
.Lterminal_submit:
    call .Lterminal_submit_input
    jmp .Lterminal_key_restore
.ifdef ARCTICC_BOOT_MANAGEMENT
.Lterminal_cancel_input:
    call boot_terminal_interrupt_idle
    pushl %esi
    movl $TERM_PROMPT, %esi
    movl TERM_PROMPT_LENGTH, %ecx
    call boot_terminal_write
    movl $GUI_DOCUMENT_BYTES, %esi
    movl GUI_DOCUMENT_LENGTH, %ecx
    call boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lterminal_cancel_marker - multiboot_header)), %esi
    movl $(.Lterminal_cancel_marker_end - .Lterminal_cancel_marker), %ecx
    call boot_terminal_write
    popl %esi
    call .Lterminal_reset_editor
    movl $0, TERM_SCROLL
    movl $1, %eax
    jmp .Lterminal_key_restore
.endif
.Lterminal_history_older:
    movl TERM_HISTORY_OFFSET, %eax
    cmpl TERM_HISTORY_USED, %eax
    jae .Lterminal_key_unchanged
    testl %eax, %eax
    jnz .Lterminal_history_inc
    movl $TERM_DRAFT, %edx
    call .Lterminal_copy_editor
.Lterminal_history_inc:
    incl TERM_HISTORY_OFFSET
    jmp .Lterminal_history_read
.Lterminal_history_newer:
    cmpl $0, TERM_HISTORY_OFFSET
    je .Lterminal_key_unchanged
    decl TERM_HISTORY_OFFSET
.Lterminal_history_read:
    movl TERM_HISTORY_OFFSET, %ecx
    movl $TERM_DRAFT, %eax
    testl %ecx, %ecx
    jz .Lterminal_history_load
    movl TERM_HISTORY_NEXT, %eax
    subl %ecx, %eax
    andl $(TERM_HISTORY_COUNT - 1), %eax
    imull $TERM_HISTORY_SIZE, %eax
    addl $TERM_HISTORY, %eax
.Lterminal_history_load:
    movl $1, %edx
    call boot_gui_edit_load_document
    movl GUI_DOCUMENT_LENGTH, %eax
    movl %eax, GUI_DOCUMENT_CURSOR
.Lterminal_key_changed:
    movl $TERM_INPUT_DIRTY, TERM_DIRTY
    cmpl $0, TERM_SCROLL
    je .Lterminal_key_redraw
    movl $0, TERM_SCROLL
    movl $TERM_FULL_DIRTY, TERM_DIRTY
.Lterminal_key_redraw:
    movl $1, %eax
    jmp .Lterminal_key_restore
.Lterminal_key_unchanged:
    xorl %eax, %eax
.Lterminal_key_restore:
    movl %eax, %ebx
    movl 4(%esp), %eax
    call boot_gui_edit_use_context
    popl %eax
    movl %eax, GUI_DOCUMENT_FOCUS
    addl $4, %esp
    movl %ebx, %eax
    popl %ebx
    ret
.Lterminal_exit:
    movl $2, %eax
    ret

.Lterminal_clear_transcript:
    call boot_terminal_clear
    movl $1, %eax
    ret

.Lterminal_page_up:
    movl TERM_VISUAL_USED, %eax
    subl TERM_VISIBLE, %eax
    cmpl TERM_SCROLL, %eax
    jle .Lterminal_page_unchanged
    movl TERM_SCROLL, %edx
    addl TERM_VISIBLE, %edx
    cmpl %eax, %edx
    cmovgl %eax, %edx
    jmp .Lterminal_set_scroll
.Lterminal_page_down:
    movl TERM_SCROLL, %edx
    testl %edx, %edx
    jz .Lterminal_page_unchanged
    subl TERM_VISIBLE, %edx
    xorl %eax, %eax
    testl %edx, %edx
    cmovll %eax, %edx
.Lterminal_set_scroll:
    movl %edx, TERM_SCROLL
    movl $TERM_FULL_DIRTY, TERM_DIRTY
    movl $1, %eax
    ret
.Lterminal_page_unchanged:
    xorl %eax, %eax
    ret

# Copy a tagged editor value into one fixed-capacity terminal slot.
.Lterminal_copy_editor:
    pushl %esi
    pushl %edi
    movl %edx, %edi
    movl $GUI_DOCUMENT_LENGTH, %esi
    movl GUI_DOCUMENT_LENGTH, %ecx
    addl $5, %ecx
    cld
    rep movsb
    popl %edi
    popl %esi
    ret

.Lterminal_submit_input:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $0, TERM_SCROLL
    movl $TERM_COMMAND, %edx
    call .Lterminal_copy_editor
    movl $TERM_PROMPT, %esi
    movl TERM_PROMPT_LENGTH, %ecx
    call boot_terminal_write
    movl $(TERM_COMMAND + 4), %esi
    movl TERM_COMMAND, %ecx
    call boot_terminal_write
    call boot_terminal_newline
    xorl %ebx, %ebx
    cmpl $0, TERM_COMMAND
    je .Lterminal_submit_reset

    movl TERM_HISTORY_NEXT, %edx
    imull $TERM_HISTORY_SIZE, %edx
    addl $TERM_HISTORY, %edx
    call .Lterminal_copy_editor
    movl TERM_HISTORY_NEXT, %eax
    incl %eax
    andl $(TERM_HISTORY_COUNT - 1), %eax
    movl %eax, TERM_HISTORY_NEXT
    cmpl $TERM_HISTORY_COUNT, TERM_HISTORY_USED
    jae .Lterminal_submit_trace
    incl TERM_HISTORY_USED
.Lterminal_submit_trace:
    movl $(BOOT_LOAD_ADDRESS + (.Lterminal_trace_command - multiboot_header)), %esi
    movl $(.Lterminal_trace_command_end - .Lterminal_trace_command), %ecx
    call boot_write_bytes
    movl $(TERM_COMMAND + 4), %esi
    movl TERM_COMMAND, %ecx
    call boot_write_bytes
    movb $10, %al
    call boot_write_byte
    movl $TERM_TRACE_BYTES, TERM_TRACE_REMAINING
    movl $TERM_COMMAND, %eax
    movl $1, TERM_SUBMITTING
    call boot_terminal_execute
    movl $0, TERM_SUBMITTING
    movl %eax, %ebx
    movl $0, TERM_TRACE_REMAINING
    movl $1, TERM_TRACE_PENDING
    testl %ebx, %ebx
    jz .Lterminal_submit_prompt
    call .Lterminal_trace_completed
.Lterminal_submit_prompt:
    call .Lterminal_read_prompt
    jmp .Lterminal_submit_reset

.Lterminal_trace_completed:
    cmpl $0, TERM_TRACE_PENDING
    je .Lterminal_trace_done
    movl $0, TERM_TRACE_PENDING
    pushl %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lterminal_trace_complete - multiboot_header)), %esi
    movl $(.Lterminal_trace_complete_end - .Lterminal_trace_complete), %ecx
    call boot_write_bytes
    popl %esi
.Lterminal_trace_done:
    ret

.Lterminal_submit_reset:
    call .Lterminal_current_row
    cmpl $0, (%edi)
    je .Lterminal_submit_empty_line
    call .Lterminal_next_row
.Lterminal_submit_empty_line:
    call .Lterminal_reset_editor
    movl $TERM_FULL_DIRTY, TERM_DIRTY
    testl %ebx, %ebx
    setne %al
    movzbl %al, %eax
    incl %eax
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lterminal_reset_editor:
    movl $0, TERM_HISTORY_OFFSET
    movl $0, TERM_DRAFT
    movl $TERM_DRAFT, %eax
    movl $1, %edx
    jmp boot_gui_edit_load_document

# Draw using the caller's existing framebuffer clip and the terminal viewport.
boot_terminal_draw:
    movl $0, TERM_LAYOUT_READY
    movl $0, TERM_PAINT_WIDTH
    movl $0, TERM_PAINT_HEIGHT
    movl $0, TERM_COLUMNS
    movl $0, TERM_VISIBLE
    movl TERM_VIEW_X, %edx
    testl %edx, %edx
    js .Lterminal_draw_done
    movl TERM_SCREEN_WIDTH, %eax
    subl %edx, %eax
    jle .Lterminal_draw_done
    movl TERM_VIEW_WIDTH, %ecx
    testl %ecx, %ecx
    jle .Lterminal_draw_width
    cmpl %ecx, %eax
    cmovgl %ecx, %eax
.Lterminal_draw_width:
    movl %eax, TERM_PAINT_WIDTH
    movl TERM_VIEW_Y, %edx
    testl %edx, %edx
    js .Lterminal_draw_done
    movl TERM_SCREEN_HEIGHT, %eax
    subl %edx, %eax
    jle .Lterminal_draw_done
    cmpl TERM_VIEW_HEIGHT, %eax
    cmovgl TERM_VIEW_HEIGHT, %eax
    testl %eax, %eax
    jle .Lterminal_draw_done
    movl %eax, TERM_PAINT_HEIGHT

    terminal_origin_begin
    pushl TERM_ACTIVE_BACKGROUND
    pushl TERM_PAINT_HEIGHT
    pushl TERM_PAINT_WIDTH
    pushl $0
    pushl $0
    call boot_gui_fill
    addl $20, %esp

    movl TERM_PAINT_WIDTH, %eax
    subl $(2 * TERM_MARGIN), %eax
    cmpl $TERM_CELL_WIDTH, %eax
    jl .Lterminal_draw_finish
    xorl %edx, %edx
    movl $TERM_CELL_WIDTH, %ecx
    divl %ecx
    movl %eax, TERM_COLUMNS
    movl TERM_PAINT_HEIGHT, %eax
    subl $(2 * TERM_MARGIN), %eax
    subl TERM_HEADER_HEIGHT, %eax
    jle .Lterminal_draw_finish
    xorl %edx, %edx
    movl $TERM_LINE_HEIGHT, %ecx
    divl %ecx
    testl %eax, %eax
    jz .Lterminal_draw_finish
    decl %eax                        # Reserve one visible row for the prompt.
    movl %eax, TERM_VISIBLE
    movl $1, TERM_LAYOUT_READY
    cmpl $0, TERM_HEADER_HEIGHT
    je .Lterminal_draw_body
    movl $TERM_TITLE, %eax
    movl TERM_COLUMNS, %ecx
    call .Lterminal_copy_display_text
    pushl $TERM_SCALE
    pushl TERM_ACTIVE_PROMPT
    pushl %eax
    pushl $TERM_MARGIN
    pushl $TERM_MARGIN
    call boot_gui_text
    addl $20, %esp
.Lterminal_draw_body:
    call .Lterminal_build_visual
    xorl %eax, %eax                   # The caller already painted the backdrop.
    call .Lterminal_draw_transcript
    call .Lterminal_draw_input
.Lterminal_draw_finish:
    movl $0, TERM_DIRTY
    movl $0, TERM_STYLE_DIRTY
    terminal_origin_end
.Lterminal_draw_done:
    ret

# The caller restores the cursor before repainting. A keystroke changes one
# line, so its backing buffer is at most GUI_MAX_WIDTH by TERM_LINE_HEIGHT.
boot_terminal_redraw:
    cmpl $0, TERM_STYLE_DIRTY
    jne .Lterminal_update_style
    cmpl $0, TERM_LAYOUT_READY
    je .Lterminal_update_finish
    cmpl $TERM_FULL_DIRTY, TERM_DIRTY
    je .Lterminal_update_workspace
    cmpl $TERM_INPUT_DIRTY, TERM_DIRTY
    jne .Lterminal_trace_completed
    terminal_origin_begin
    jmp .Lterminal_update_input

.Lterminal_update_style:
    call boot_terminal_draw
.ifdef ARCTICC_BOOT_ZOOM
    call boot_gui_present
.endif
    jmp .Lterminal_trace_completed

.Lterminal_update_workspace:
    terminal_origin_begin
    call .Lterminal_build_visual
    movl $1, %eax                    # Present only rows that actually changed.
    call .Lterminal_draw_transcript
.Lterminal_update_input:
    movl TERM_INPUT_Y, %eax
    call .Lterminal_begin_row_update
    call .Lterminal_draw_input
    call boot_gui_update_end
    terminal_origin_end
.Lterminal_update_finish:
    movl $0, TERM_DIRTY
    jmp .Lterminal_trace_completed

.Lterminal_begin_row_update:
    addl TERM_VIEW_Y, %eax
    pushl $TERM_LINE_HEIGHT
    pushl TERM_PAINT_WIDTH
    pushl %eax
    pushl TERM_VIEW_X
    call boot_gui_update_begin
    addl $16, %esp
    ret

.Lterminal_clear_paint_row:
    pushl TERM_ACTIVE_BACKGROUND
    pushl $TERM_LINE_HEIGHT
    pushl TERM_PAINT_WIDTH
    pushl %eax
    pushl $0
    call boot_gui_fill
    addl $20, %esp
    ret

# Pause the synchronous shell (including batch execution) while maintaining
# pointer feedback. A PIT deadline prevents an unattended guest from waiting
# forever. The resume key is consumed, so it never enters the next command.
boot_terminal_wait_key:
    pushl %ebx
    pushl %edi
    movl $1, TERM_PAUSED
    call boot_gui_cursor_restore
    call boot_terminal_redraw
    call boot_view_draw_cursor
.ifdef ARCTICC_BOOT_INPUT_ACK
    cmpl $0, TERM_EARLY_ACK
    jne .Lterminal_wait_start
    movl $1, TERM_EARLY_ACK
    movb $'K', %al
    call boot_view_input_ack
.endif
.Lterminal_wait_start:
    call boot_get_ticks
    movl %eax, %ebx
.Lterminal_wait_poll:
    call boot_get_ticks
    subl %ebx, %eax
    andl $0x7fffffff, %eax
    cmpl $TERM_PAUSE_TICKS, %eax
    jae .Lterminal_wait_timeout
.ifdef ARCTICC_BOOT_LIVE_DISPLAY
    call boot_gui_poll_display_mode
    testl %eax, %eax
    jz .Lterminal_wait_input
    call boot_view_paint_display
.endif
.Lterminal_wait_input:
    call boot_gui_poll
    testl %eax, %eax
    jz .Lterminal_wait_idle
    cmpl $3, %eax
    je .Lterminal_wait_pressed
    movl %eax, %edi
    call boot_view_move_cursor
.ifdef ARCTICC_BOOT_INPUT_ACK
    cmpl $6, %edi
    ja .Lterminal_wait_poll
    movb BOOT_LOAD_ADDRESS + (.Lterminal_pause_ack - multiboot_header)(%edi), %al
    call boot_view_input_ack
.endif
    jmp .Lterminal_wait_poll
.Lterminal_wait_idle:
    hlt
    jmp .Lterminal_wait_poll
.Lterminal_wait_timeout:
    xorl %eax, %eax
    jmp .Lterminal_wait_done
.Lterminal_wait_pressed:
.ifdef ARCTICC_BOOT_MANAGEMENT
    cmpl $3, %edx
    jne .Lterminal_wait_ack_key
    call boot_terminal_note_batch_break
.Lterminal_wait_ack_key:
.endif
.ifdef ARCTICC_BOOT_INPUT_ACK
    movb $'K', %al
    call boot_view_input_ack
.endif
    movl $1, %eax
.Lterminal_wait_done:
    movl $0, TERM_PAUSED
    movl $TERM_FULL_DIRTY, TERM_DIRTY
    popl %edi
    popl %ebx
    ret

.Lterminal_build_visual:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $0, TERM_VISUAL_USED
    movl $0, TERM_VISUAL_NEXT
    movl TERM_USED, %ebp
    movl TERM_HEAD, %ebx
    subl %ebp, %ebx
    incl %ebx
    andl $(TERM_ROWS - 1), %ebx
.Lterminal_visual_line:
    imull $TERM_ROW_SIZE, %ebx, %esi
    addl $TERM_LINES, %esi
    movl (%esi), %edi
    leal 4(%esi,%edi), %edi
    addl $4, %esi
    cmpl $1, %ebp
    jne .Lterminal_visual_segment
    cmpl %esi, %edi
    je .Lterminal_visual_done       # The newest empty line is the prompt line.
.Lterminal_visual_segment:
    movl %esi, %eax
    xorl %ecx, %ecx
.Lterminal_visual_scan:
    cmpl %edi, %esi
    jae .Lterminal_visual_remember
    movzbl (%esi), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lterminal_visual_step
    cmpl TERM_COLUMNS, %ecx
    jae .Lterminal_visual_remember
    incl %ecx
.Lterminal_visual_step:
    incl %esi
    jmp .Lterminal_visual_scan
.Lterminal_visual_remember:
    movl TERM_VISUAL_NEXT, %ecx
    movl %eax, TERM_VISUAL(,%ecx,8)
    movl %esi, %edx
    subl %eax, %edx
    movl %edx, TERM_VISUAL + 4(,%ecx,8)
    incl %ecx
    andl $(TERM_VISUAL_ROWS - 1), %ecx
    movl %ecx, TERM_VISUAL_NEXT
    cmpl $TERM_VISUAL_ROWS, TERM_VISUAL_USED
    jae .Lterminal_visual_has_rows
    incl TERM_VISUAL_USED
.Lterminal_visual_has_rows:
    cmpl %edi, %esi
    jb .Lterminal_visual_segment
    incl %ebx
    andl $(TERM_ROWS - 1), %ebx
    decl %ebp
    jnz .Lterminal_visual_line
.Lterminal_visual_done:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.set TERM_DRAW_Y, -16
.set TERM_DRAW_ROW, -20
.set TERM_DRAW_COUNT, -24
.set TERM_DRAW_INDEX, -28
.set TERM_DRAW_DIFF, -32
.set TERM_DRAW_OLD_COUNT, -36

# EAX selects clipped row updates. Cache exact UTF-8 bytes for each display
# row because the logical line ring can reuse a previous row's address.
.Lterminal_draw_transcript:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $24, %esp
    movl %eax, TERM_DRAW_DIFF(%ebp)
    movl TERM_HEADER_HEIGHT, %eax
    addl $TERM_MARGIN, %eax
    movl %eax, TERM_DRAW_Y(%ebp)
    movl $0, TERM_DRAW_ROW(%ebp)
    movl TERM_VISUAL_USED, %eax
    movl TERM_VISIBLE, %ecx
    movl TERM_SCROLL, %edx
    movl %eax, %ebx
    subl %ecx, %ebx
    jns .Lterminal_scroll_cap
    xorl %ebx, %ebx
.Lterminal_scroll_cap:
    cmpl %ebx, %edx
    cmovgl %ebx, %edx
    movl %edx, TERM_SCROLL
    subl %edx, %eax
    cmpl %eax, %ecx
    cmovgl %eax, %ecx
    movl %ecx, TERM_DRAW_COUNT(%ebp)
    movl TERM_VISUAL_NEXT, %eax
    subl %edx, %eax
    subl %ecx, %eax
    andl $(TERM_VISUAL_ROWS - 1), %eax
    movl %eax, TERM_DRAW_INDEX(%ebp)
    testl %ecx, %ecx
    jz .Lterminal_transcript_done
.Lterminal_transcript_row:
    movl TERM_DRAW_ROW(%ebp), %ebx
    imull $TERM_ROW_SIZE, %ebx
    addl $TERM_PRESENT, %ebx
    movl TERM_DRAW_INDEX(%ebp), %eax
    movl TERM_VISUAL(,%eax,8), %esi
    movl TERM_VISUAL + 4(,%eax,8), %ecx
    cmpl $0, TERM_DRAW_DIFF(%ebp)
    je .Lterminal_transcript_copy
    movl TERM_DRAW_ROW(%ebp), %eax
    cmpl TERM_PRESENT_COUNT, %eax
    jae .Lterminal_transcript_copy
    cmpl (%ebx), %ecx
    jne .Lterminal_transcript_copy
    pushl %esi
    pushl %ecx
    leal 4(%ebx), %edi
    cld
    repe cmpsb
    popl %ecx
    popl %esi
    je .Lterminal_transcript_advance

.Lterminal_transcript_copy:
    movl %ecx, (%ebx)
    leal 4(%ebx), %edi
    cld
    rep movsb
    movb $0, (%edi)
    cmpl $0, TERM_DRAW_DIFF(%ebp)
    je .Lterminal_transcript_text
    movl TERM_DRAW_Y(%ebp), %eax
    call .Lterminal_begin_row_update
    movl TERM_DRAW_Y(%ebp), %eax
    call .Lterminal_clear_paint_row
.Lterminal_transcript_text:
    leal 4(%ebx), %eax
    pushl $TERM_SCALE
    pushl TERM_ACTIVE_FOREGROUND
    pushl %eax
    pushl TERM_DRAW_Y(%ebp)
    pushl $TERM_MARGIN
    call boot_gui_text
    addl $20, %esp
    cmpl $0, TERM_DRAW_DIFF(%ebp)
    je .Lterminal_transcript_advance
    call boot_gui_update_end
.Lterminal_transcript_advance:
    addl $TERM_LINE_HEIGHT, TERM_DRAW_Y(%ebp)
    incl TERM_DRAW_ROW(%ebp)
    incl TERM_DRAW_INDEX(%ebp)
    andl $(TERM_VISUAL_ROWS - 1), TERM_DRAW_INDEX(%ebp)
    decl TERM_DRAW_COUNT(%ebp)
    jnz .Lterminal_transcript_row

.Lterminal_transcript_done:
    movl TERM_DRAW_Y(%ebp), %eax
    movl %eax, TERM_INPUT_Y
    movl TERM_DRAW_ROW(%ebp), %eax
    imull $TERM_ROW_SIZE, %eax
    movl $-1, TERM_PRESENT(%eax)    # Tag the input row separately from output.
    incl TERM_DRAW_ROW(%ebp)
    movl TERM_PRESENT_COUNT, %eax
    movl %eax, TERM_DRAW_OLD_COUNT(%ebp)
    movl TERM_DRAW_ROW(%ebp), %eax
    movl %eax, TERM_PRESENT_COUNT
    cmpl $0, TERM_DRAW_DIFF(%ebp)
    je .Lterminal_transcript_finish
    addl $TERM_LINE_HEIGHT, TERM_DRAW_Y(%ebp)
.Lterminal_transcript_clear:
    movl TERM_DRAW_ROW(%ebp), %eax
    cmpl TERM_DRAW_OLD_COUNT(%ebp), %eax
    jae .Lterminal_transcript_finish
    movl TERM_DRAW_Y(%ebp), %eax
    call .Lterminal_begin_row_update
    movl TERM_DRAW_Y(%ebp), %eax
    call .Lterminal_clear_paint_row
    call boot_gui_update_end
    incl TERM_DRAW_ROW(%ebp)
    addl $TERM_LINE_HEIGHT, TERM_DRAW_Y(%ebp)
    jmp .Lterminal_transcript_clear

.Lterminal_transcript_finish:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lterminal_draw_input:
    movl TERM_INPUT_Y, %eax
    call .Lterminal_clear_paint_row
    cmpl $0, TERM_PAUSED
    jne .Lterminal_draw_input_done
    movl TERM_COLUMNS, %ecx
    subl $8, %ecx                     # Keep room for editable command text.
    jns .Lterminal_draw_prompt
    xorl %ecx, %ecx
.Lterminal_draw_prompt:
    movl $TERM_PROMPT, %eax
    call .Lterminal_copy_display_text
    movl %ecx, TERM_PROMPT_COLUMNS
    pushl $TERM_SCALE
    pushl TERM_ACTIVE_PROMPT
    pushl %eax
    pushl TERM_INPUT_Y
    pushl $TERM_MARGIN
    call boot_gui_text
    addl $20, %esp

    call boot_gui_edit_get_context
    pushl %eax
    pushl GUI_DOCUMENT_FOCUS
    movl $TERM_EDITOR, %eax
    call boot_gui_edit_use_context
    movl $1, GUI_DOCUMENT_FOCUS
    movl TERM_COLUMNS, %edx
    movl TERM_PROMPT_COLUMNS, %eax
    subl %eax, %edx
    jle .Lterminal_draw_edit_done
    imull $TERM_CELL_WIDTH, %eax
    addl $TERM_MARGIN, %eax
    pushl $0
    pushl $1
    pushl %edx
    pushl $TERM_SCALE
    pushl TERM_ACTIVE_FOREGROUND
    pushl TERM_INPUT_Y
    pushl %eax
    call boot_gui_edit_draw_multiline
    addl $28, %esp
.Lterminal_draw_edit_done:
    movl 4(%esp), %eax
    call boot_gui_edit_use_context
    popl %eax
    movl %eax, GUI_DOCUMENT_FOCUS
    addl $4, %esp
.Lterminal_draw_input_done:
    ret

# Copy at most ECX characters of a bounded NUL-terminated UTF-8 string at EAX.
# Return the complete display substring in EAX and its column count in ECX.
.Lterminal_copy_display_text:
    pushl %esi
    pushl %edi
    movl %eax, %esi
    movl $TERM_DISPLAY_TEXT, %edi
    movl %ecx, %edx
    xorl %ecx, %ecx
.Lterminal_display_character:
    movb (%esi), %al
    testb %al, %al
    jz .Lterminal_display_text_done
    movb %al, %ah
    andb $0xc0, %ah
    cmpb $0x80, %ah
    je .Lterminal_display_byte
    testl %edx, %edx
    jz .Lterminal_display_text_done
    decl %edx
    incl %ecx
.Lterminal_display_byte:
    movb %al, (%edi)
    incl %esi
    incl %edi
    jmp .Lterminal_display_character
.Lterminal_display_text_done:
    movb $0, (%edi)
    movl $TERM_DISPLAY_TEXT, %eax
    popl %edi
    popl %esi
    ret

.Lterminal_trace_command:
    .ascii "GUI terminal command: "
.Lterminal_trace_command_end:
.Lterminal_trace_complete:
    .ascii "\nGUI terminal command complete\n"
.Lterminal_trace_complete_end:
.Lterminal_lf:
    .byte 10
.Lterminal_pause_ack:
    .ascii "\0MPKRQU"
.Lterminal_cancel_marker:
    .ascii "^C\n"
.Lterminal_cancel_marker_end:

.balign 4
boot_terminal_view_x:
    .long 0
boot_terminal_view_y:
    .long 0
boot_terminal_view_width:
    .long 0
boot_terminal_view_height:
    .long 0
.Lterminal_paint_width:
    .long 0
.Lterminal_paint_height:
    .long 0
.Lterminal_layout_ready:
    .long 0
.Lterminal_initialized:
    .long 0
.Lterminal_dirty:
    .long TERM_FULL_DIRTY
.Lterminal_style_dirty:
    .long 0
.Lterminal_active_background:
    .long TERM_BACKGROUND
.Lterminal_active_foreground:
    .long TERM_FOREGROUND
.Lterminal_active_prompt:
    .long TERM_PROMPT_COLOR
.Lterminal_header_height:
    .long 0
.Lterminal_paused:
    .long 0
boot_terminal_early_key_ack:
    .long 0
boot_terminal_submitting:
    .long 0
.Lterminal_head:
    .long 0
.Lterminal_used:
    .long 1
.Lterminal_columns:
    .long 1
.Lterminal_visible:
    .long 0
.Lterminal_input_y:
    .long TERM_MARGIN
.Lterminal_scroll:
    .long 0
.Lterminal_visual_next:
    .long 0
.Lterminal_visual_used:
    .long 0
.Lterminal_present_count:
    .long 0
.Lterminal_prompt_length:
    .long 0
.Lterminal_prompt_columns:
    .long 0
.Lterminal_prompt_capture:
    .long 0
.Lterminal_history_next:
    .long 0
.Lterminal_history_used:
    .long 0
.Lterminal_history_offset:
    .long 0
.Lterminal_trace_remaining:
    .long 0
.Lterminal_trace_pending:
    .long 0
.Lterminal_background_report:
    .long 0
.Lterminal_prompt:
    .zero TERM_PROMPT_BYTES
.Lterminal_title:
    .zero GUI_EDIT_BYTE_LIMIT + 1
.Lterminal_display_text:
    .zero GUI_EDIT_BYTE_LIMIT + 1
.balign 4
.Lterminal_editor:
    .zero GUI_EDIT_STATE_SIZE
.Lterminal_command:
    .zero TERM_HISTORY_SIZE
.Lterminal_draft:
    .zero TERM_HISTORY_SIZE
.Lterminal_history:
    .zero TERM_HISTORY_COUNT * TERM_HISTORY_SIZE
.balign 4
.Lterminal_visual:
    .zero TERM_VISUAL_ROWS * 8
.Lterminal_present:
    .zero TERM_PRESENT_ROWS * TERM_ROW_SIZE
.Lterminal_lines:
    .zero TERM_ROWS * TERM_ROW_SIZE
