.section .text
.code32

# Single-line fields retain their original glyph limit. A document can hold
# as many UTF-8 bytes as one std:fs file.
.set GUI_EDIT_CHAR_LIMIT, 128
.set GUI_EDIT_SINGLE_BYTE_LIMIT, 2 * GUI_EDIT_CHAR_LIMIT
.set GUI_EDIT_BYTE_LIMIT, 432
.set GUI_EDIT_SLOT_SIZE, 4 + GUI_EDIT_BYTE_LIMIT
.set GUI_DOCUMENT_KEY_BASE, 0x110000
.set GUI_DOCUMENT_FOCUS, BOOT_LOAD_ADDRESS + (boot_gui_edit_focused - multiboot_header)
.set GUI_DOCUMENT_LENGTH, BOOT_LOAD_ADDRESS + (boot_gui_edit_input - multiboot_header)
.set GUI_DOCUMENT_BYTES, GUI_DOCUMENT_LENGTH + 4
.set GUI_DOCUMENT_CURSOR, BOOT_LOAD_ADDRESS + (boot_gui_document_cursor - multiboot_header)
.set GUI_DOCUMENT_GOAL, BOOT_LOAD_ADDRESS + (boot_gui_document_goal - multiboot_header)
.set GUI_DOCUMENT_TOP, BOOT_LOAD_ADDRESS + (boot_gui_document_top - multiboot_header)
.set GUI_DOCUMENT_LEFT, BOOT_LOAD_ADDRESS + (boot_gui_document_left - multiboot_header)
.set GUI_DOCUMENT_ANCHOR, BOOT_LOAD_ADDRESS + (boot_gui_document_anchor - multiboot_header)
.set GUI_DOCUMENT_REVISION, BOOT_LOAD_ADDRESS + (boot_gui_document_revision - multiboot_header)
.set GUI_DOCUMENT_WRAP, BOOT_LOAD_ADDRESS + (boot_gui_document_wrap - multiboot_header)
.set GUI_DOCUMENT_ZOOM, BOOT_LOAD_ADDRESS + (boot_gui_document_zoom - multiboot_header)
.set GUI_DOCUMENT_PREVIEW, BOOT_LOAD_ADDRESS + (boot_gui_document_preview - multiboot_header)
.set GUI_DOCUMENT_UNDO_COUNT, BOOT_LOAD_ADDRESS + (boot_gui_document_undo_count - multiboot_header)
.set GUI_DOCUMENT_REDO_COUNT, BOOT_LOAD_ADDRESS + (boot_gui_document_redo_count - multiboot_header)
.set GUI_DOCUMENT_UNDO, BOOT_LOAD_ADDRESS + (boot_gui_document_undo - multiboot_header)
.set GUI_DOCUMENT_REDO, BOOT_LOAD_ADDRESS + (boot_gui_document_redo - multiboot_header)
.set GUI_DOCUMENT_CLIPBOARD_LENGTH, BOOT_LOAD_ADDRESS + (boot_gui_document_clipboard_length - multiboot_header)
.set GUI_DOCUMENT_CLIPBOARD, BOOT_LOAD_ADDRESS + (boot_gui_document_clipboard - multiboot_header)
.set GUI_DOCUMENT_HISTORY_LIMIT, 8
.set GUI_DOCUMENT_HISTORY_BYTES, 12
.set GUI_DOCUMENT_HISTORY_ENTRY, (GUI_DOCUMENT_HISTORY_BYTES + GUI_EDIT_BYTE_LIMIT + 4) & ~3

.globl boot_gui_edit_focused
.globl boot_gui_edit_input
.globl boot_gui_edit_result
.globl boot_gui_edit_key
.globl boot_gui_edit_submit
.globl boot_gui_edit_submit_password
.globl boot_gui_edit_submit_reserved
.globl boot_gui_edit_snapshot
.globl boot_gui_edit_save
.globl boot_gui_edit_draw
.globl boot_gui_edit_draw_password
.globl boot_gui_edit_clear_password
.globl boot_gui_edit_select_context
.globl boot_gui_edit_get_context
.globl boot_gui_edit_use_context
.globl boot_gui_edit_reset_context
.globl boot_gui_edit_key_multiline
.globl boot_gui_edit_draw_multiline
.globl boot_gui_edit_load_document
.globl boot_gui_document_edit_command
.globl boot_gui_document_replace_range
.globl boot_gui_document_selection_range
.globl boot_gui_document_set_selection
.globl boot_gui_document_revision
.globl boot_gui_document_pointer
.globl boot_gui_document_pointer_capture

# EAX is a Unicode scalar or control key. Return 1 if the field changed.
boot_gui_edit_key:
    cmpl $9, %eax
    je .Lgui_edit_focus
    cmpl $27, %eax
    je .Lgui_edit_blur
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_edit_focused - multiboot_header)
    je .Lgui_edit_unchanged

    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_input - multiboot_header)), %edx
    movl (%edx), %ecx
    cmpl $8, %eax
    je .Lgui_edit_backspace
    cmpl $32, %eax
    jb .Lgui_edit_unchanged
    cmpl $GUI_EDIT_CHAR_LIMIT, BOOT_LOAD_ADDRESS + (boot_gui_edit_input_columns - multiboot_header)
    jae .Lgui_edit_unchanged
    cmpl $126, %eax
    ja .Lgui_edit_accent
    movb %al, 4(%edx,%ecx)
    incl %ecx
    jmp .Lgui_edit_added
.Lgui_edit_accent:
    cmpl $0x010c, %eax
    je .Lgui_edit_encode
    cmpl $0x010d, %eax
    je .Lgui_edit_encode
    cmpl $0x0160, %eax
    je .Lgui_edit_encode
    cmpl $0x0161, %eax
    je .Lgui_edit_encode
    cmpl $0x017d, %eax
    je .Lgui_edit_encode
    cmpl $0x017e, %eax
    jne .Lgui_edit_unchanged
.Lgui_edit_encode:
    movb %al, 5(%edx,%ecx)
    andb $0x3f, 5(%edx,%ecx)
    orb $0x80, 5(%edx,%ecx)
    shrl $6, %eax
    orb $0xc0, %al
    movb %al, 4(%edx,%ecx)
    addl $2, %ecx
.Lgui_edit_added:
    incl BOOT_LOAD_ADDRESS + (boot_gui_edit_input_columns - multiboot_header)
    jmp .Lgui_edit_length
.Lgui_edit_backspace:
    testl %ecx, %ecx
    jz .Lgui_edit_unchanged
    decl %ecx
    testb $0x80, 4(%edx,%ecx)
    jz .Lgui_edit_removed
    movb $0, 4(%edx,%ecx)
    decl %ecx
.Lgui_edit_removed:
    decl BOOT_LOAD_ADDRESS + (boot_gui_edit_input_columns - multiboot_header)
.Lgui_edit_length:
    movl %ecx, (%edx)
    movb $0, 4(%edx,%ecx)
    movl $1, %eax
    ret
.Lgui_edit_focus:
    movl $1, %eax
    jmp .Lgui_edit_set_focus
.Lgui_edit_blur:
    xorl %eax, %eax
.Lgui_edit_set_focus:
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_focused - multiboot_header)), %edx
    cmpl %eax, (%edx)
    je .Lgui_edit_unchanged
    movl %eax, (%edx)
    movl $1, %eax
    ret
.Lgui_edit_unchanged:
    xorl %eax, %eax
    ret

# The document caret is a UTF-8 byte boundary. Only current-line home/end are
# special; left and right can cross a real line break.
boot_gui_edit_key_multiline:
    cmpl $9, %eax
    je .Lgui_edit_focus
    cmpl $27, %eax
    je .Lgui_edit_blur
    cmpl $0, GUI_DOCUMENT_FOCUS
    je .Lgui_edit_unchanged
.ifdef ARCTICC_BOOT_NOTEPAD
    # Preview hides the source caret; text keys resume after returning to source.
    cmpl $0, GUI_DOCUMENT_PREVIEW
    jne .Lgui_edit_unchanged
.endif
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl GUI_DOCUMENT_CURSOR, %ebp
    cmpl $0x120008, %eax
    je .Lgui_document_backspace
    cmpl $8, %eax
    je .Lgui_document_backspace
    cmpl $10, %eax
    je .Lgui_document_newline
    cmpl $13, %eax
    je .Lgui_document_newline
    cmpl $GUI_DOCUMENT_KEY_BASE, %eax
    jae .Lgui_document_navigation
    cmpl $32, %eax
    jb .Lgui_document_no_change
    cmpl $126, %eax
    jbe .Lgui_document_single_byte

    movl %eax, %edx
    andl $~1, %edx
    cmpl $0x010c, %edx
    je .Lgui_document_encode
    cmpl $0x0160, %edx
    je .Lgui_document_encode
    cmpl $0x017d, %eax
    je .Lgui_document_encode
    cmpl $0x017e, %eax
    jne .Lgui_document_no_change
.Lgui_document_encode:
    movl %eax, %ebx
    shrl $6, %ebx
    orb $0xc0, %bl
    andb $0x3f, %al
    orb $0x80, %al
    movb %al, %bh
    movl $2, %edx
    jmp .Lgui_document_insert
.Lgui_document_newline:
    movl $10, %eax
.Lgui_document_single_byte:
    movl %eax, %ebx
    movl $1, %edx
.Lgui_document_insert:
    pushl %ebx                        # The encoded glyph starts at this stack address.
    movl %esp, %esi
    movl %edx, %edi
    call boot_gui_document_selection_range
    pushl %edi
    pushl %esi
    pushl %edx
    pushl %eax
    call boot_gui_document_replace_range
    addl $20, %esp
    jmp .Lgui_document_finish_key

.Lgui_document_backspace:
    call boot_gui_document_selection_range
    cmpl %edx, %eax
    jne .Lgui_document_remove
    testl %ebp, %ebp
    jz .Lgui_document_no_change
    movl %ebp, %eax
    testb $GUI_KEY_CTRL, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_backspace_word
    call .Lgui_document_previous
    jmp .Lgui_document_backspace_end
.Lgui_document_backspace_word:
    call .Lgui_document_previous_word
.Lgui_document_backspace_end:
    movl %ebp, %edx
    jmp .Lgui_document_remove
.Lgui_document_delete:
    call boot_gui_document_selection_range
    cmpl %edx, %eax
    jne .Lgui_document_remove
    cmpl GUI_DOCUMENT_LENGTH, %ebp
    jae .Lgui_document_no_change
    movl %ebp, %eax
    testb $GUI_KEY_CTRL, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_delete_word
    call .Lgui_document_next
    jmp .Lgui_document_delete_end
.Lgui_document_delete_word:
    call .Lgui_document_next_word
.Lgui_document_delete_end:
    movl %eax, %edx
    movl %ebp, %eax
.Lgui_document_remove:
    pushl $0
    pushl $0
    pushl %edx
    pushl %eax
    call boot_gui_document_replace_range
    addl $16, %esp
    jmp .Lgui_document_finish_key

.Lgui_document_navigation:
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x47), %eax
    je .Lgui_document_home
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x48), %eax
    je .Lgui_document_up
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x4b), %eax
    je .Lgui_document_left_key
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x4d), %eax
    je .Lgui_document_right_key
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x4f), %eax
    je .Lgui_document_end
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x50), %eax
    je .Lgui_document_down
    cmpl $(GUI_DOCUMENT_KEY_BASE | 0x53), %eax
    je .Lgui_document_delete
    jmp .Lgui_document_no_change
.Lgui_document_home:
    xorl %eax, %eax
    testb $GUI_KEY_CTRL, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_move_cursor
    movl %ebp, %eax
    call .Lgui_document_line_start
    jmp .Lgui_document_move_cursor
.Lgui_document_end:
    movl GUI_DOCUMENT_LENGTH, %eax
    testb $GUI_KEY_CTRL, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_move_cursor
    movl %ebp, %eax
    call .Lgui_document_line_end
    jmp .Lgui_document_move_cursor
.Lgui_document_left_key:
    testb $GUI_KEY_SHIFT, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_left_glyph
    call boot_gui_document_selection_range
    cmpl %edx, %eax
    jne .Lgui_document_move_cursor
.Lgui_document_left_glyph:
    testl %ebp, %ebp
    jz .Lgui_document_no_change
    movl %ebp, %eax
    testb $GUI_KEY_CTRL, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_left_word
    call .Lgui_document_previous
    jmp .Lgui_document_move_cursor
.Lgui_document_left_word:
    call .Lgui_document_previous_word
    jmp .Lgui_document_move_cursor
.Lgui_document_right_key:
    testb $GUI_KEY_SHIFT, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_right_glyph
    call boot_gui_document_selection_range
    cmpl %edx, %eax
    cmovnel %edx, %eax
    jne .Lgui_document_move_cursor
.Lgui_document_right_glyph:
    cmpl GUI_DOCUMENT_LENGTH, %ebp
    jae .Lgui_document_no_change
    movl %ebp, %eax
    testb $GUI_KEY_CTRL, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_right_word
    call .Lgui_document_next
    jmp .Lgui_document_move_cursor
.Lgui_document_right_word:
    call .Lgui_document_next_word
    jmp .Lgui_document_move_cursor

.Lgui_document_up:
    movl %ebp, %eax
    call .Lgui_document_line_start
    testl %eax, %eax
    jz .Lgui_document_no_change
    decl %eax
    call .Lgui_document_line_start
    jmp .Lgui_document_move_vertical
.Lgui_document_down:
    movl %ebp, %eax
    call .Lgui_document_line_end
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_no_change
    incl %eax
.Lgui_document_move_vertical:
    movl %eax, %ebx
    movl GUI_DOCUMENT_GOAL, %ecx
    testl %ecx, %ecx
    jnz .Lgui_document_vertical_goal
    movl %ebp, %eax
    call .Lgui_document_line_start
    movl $1, %ecx                     # Store the remembered column plus one.
.Lgui_document_column_count:
    cmpl %ebp, %eax
    jae .Lgui_document_store_goal
    call .Lgui_document_next
    incl %ecx
    jmp .Lgui_document_column_count
.Lgui_document_store_goal:
    movl %ecx, GUI_DOCUMENT_GOAL
.Lgui_document_vertical_goal:
    decl %ecx
    movl %ebx, %eax
    call .Lgui_document_advance
    jmp .Lgui_document_move_with_goal
.Lgui_document_move_cursor:
    movl $0, GUI_DOCUMENT_GOAL
.Lgui_document_move_with_goal:
    testb $GUI_KEY_SHIFT, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_commit_cursor
    cmpl GUI_DOCUMENT_ANCHOR, %eax
    movl %eax, GUI_DOCUMENT_ANCHOR
    jne .Lgui_document_commit_redraw
.Lgui_document_commit_cursor:
    cmpl GUI_DOCUMENT_CURSOR, %eax
    je .Lgui_document_no_change
.Lgui_document_commit_redraw:
    movl %eax, GUI_DOCUMENT_CURSOR
.Lgui_document_redraw:
    movl $1, %eax
    jmp .Lgui_document_finish_key
.Lgui_document_no_change:
    xorl %eax, %eax
.Lgui_document_finish_key:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# These helpers take and return document byte offsets in EAX.
# The character step helpers are called only when a character exists.
.Lgui_document_previous:
    decl %eax
.Lgui_document_previous_byte:
    movzbl GUI_DOCUMENT_BYTES(%eax), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    jne .Lgui_document_boundary
    decl %eax
    jmp .Lgui_document_previous_byte
.Lgui_document_next:
    incl %eax
.Lgui_document_next_byte:
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_boundary
    movzbl GUI_DOCUMENT_BYTES(%eax), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lgui_document_next
.Lgui_document_boundary:
    ret

# Word navigation treats spaces and line breaks as boundaries and advances by
# complete UTF-8 glyphs. EAX is an already validated byte position.
.Lgui_document_previous_word:
    testl %eax, %eax
    jz .Lgui_document_boundary
    call .Lgui_document_previous
    cmpb $32, GUI_DOCUMENT_BYTES(%eax)
    jbe .Lgui_document_previous_word
.Lgui_document_previous_word_glyph:
    testl %eax, %eax
    jz .Lgui_document_boundary
    movl %eax, %ecx
    call .Lgui_document_previous
    cmpb $32, GUI_DOCUMENT_BYTES(%eax)
    ja .Lgui_document_previous_word_glyph
    movl %ecx, %eax
    ret
.Lgui_document_next_word:
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_boundary
    cmpb $32, GUI_DOCUMENT_BYTES(%eax)
    jbe .Lgui_document_next_word_space
    call .Lgui_document_next
    jmp .Lgui_document_next_word
.Lgui_document_next_word_space:
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_boundary
    cmpb $32, GUI_DOCUMENT_BYTES(%eax)
    ja .Lgui_document_boundary
    call .Lgui_document_next
    jmp .Lgui_document_next_word_space

.Lgui_document_line_start:
    testl %eax, %eax
    jz .Lgui_document_boundary
    cmpb $10, GUI_DOCUMENT_BYTES - 1(%eax)
    je .Lgui_document_boundary
    decl %eax
    jmp .Lgui_document_line_start
.Lgui_document_line_end:
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_boundary
    cmpb $10, GUI_DOCUMENT_BYTES(%eax)
    je .Lgui_document_boundary
    incl %eax
    jmp .Lgui_document_line_end
.Lgui_document_advance:
    testl %ecx, %ecx
    jz .Lgui_document_boundary
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_boundary
    cmpb $10, GUI_DOCUMENT_BYTES(%eax)
    je .Lgui_document_boundary
    call .Lgui_document_next
    decl %ecx
    jmp .Lgui_document_advance

# The anchor and caret are byte offsets. A collapsed range follows the caret.
boot_gui_document_selection_range:
    movl GUI_DOCUMENT_ANCHOR, %eax
    movl GUI_DOCUMENT_CURSOR, %edx
    cmpl %edx, %eax
    jbe .Lgui_document_selection_ordered
    xchgl %eax, %edx
.Lgui_document_selection_ordered:
    ret

# EAX is the anchor; EDX is the caret. Preserve direction for Shift+arrow.
boot_gui_document_set_selection:
    pushl %eax
    call .Lgui_document_check_boundary
    testl %eax, %eax
    jz .Lgui_document_invalid_selection
    movl %edx, %eax
    call .Lgui_document_check_boundary
    testl %eax, %eax
    jz .Lgui_document_invalid_selection
    popl GUI_DOCUMENT_ANCHOR
    movl %edx, GUI_DOCUMENT_CURSOR
    movl $0, GUI_DOCUMENT_GOAL
    ret
.Lgui_document_invalid_selection:
    addl $4, %esp
    ret

# Check a UTF-8 byte boundary in EAX. EDX and all nonvolatile registers survive.
.Lgui_document_check_boundary:
    cmpl GUI_DOCUMENT_LENGTH, %eax
    ja .Lgui_document_bad_boundary
    je .Lgui_document_valid_boundary
    movb GUI_DOCUMENT_BYTES(%eax), %cl
    andb $0xc0, %cl
    cmpb $0x80, %cl
    je .Lgui_document_bad_boundary
.Lgui_document_valid_boundary:
    movl $1, %eax
    ret
.Lgui_document_bad_boundary:
    xorl %eax, %eax
    ret

# cdecl replace_range(start, end, bytes, count). Validate offsets, UTF-8 and
# capacity before changing state. The source may point into the document, so
# stage it before moving the old tail.
boot_gui_document_replace_range:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl 8(%ebp), %eax
    cmpl 12(%ebp), %eax
    ja .Lgui_document_replace_reject
    call .Lgui_document_check_boundary
    testl %eax, %eax
    jz .Lgui_document_replace_reject
    movl 12(%ebp), %eax
    call .Lgui_document_check_boundary
    testl %eax, %eax
    jz .Lgui_document_replace_reject
    movl 20(%ebp), %ecx
    cmpl $GUI_EDIT_BYTE_LIMIT, %ecx
    ja .Lgui_document_replace_reject
    movl 12(%ebp), %ebx
    subl 8(%ebp), %ebx                # Removed byte count.
    movl %ebx, %eax
    orl %ecx, %eax
    jz .Lgui_document_replace_reject
    movl GUI_DOCUMENT_LENGTH, %eax
    subl %ebx, %eax
    addl %ecx, %eax
    cmpl $GUI_EDIT_BYTE_LIMIT, %eax
    ja .Lgui_document_replace_reject

    subl $GUI_EDIT_BYTE_LIMIT, %esp
    movl 16(%ebp), %esi
    testl %esi, %esi
    jnz .Lgui_document_replace_stage
    testl %ecx, %ecx
    jnz .Lgui_document_replace_reject
.Lgui_document_replace_stage:
    movl %esp, %edi
    cld
    rep movsb
    movl %esp, %esi
    movl 20(%ebp), %ecx
    call .Lgui_document_validate_replacement
    testl %eax, %eax
    jz .Lgui_document_replace_reject
    movl $GUI_DOCUMENT_UNDO, %eax
    movl $GUI_DOCUMENT_UNDO_COUNT, %edx
    call .Lgui_document_record_history
    movl $0, GUI_DOCUMENT_REDO_COUNT

    movl GUI_DOCUMENT_LENGTH, %ecx
    subl 12(%ebp), %ecx
    incl %ecx                        # The tail includes the NUL terminator.
    movl 12(%ebp), %esi
    addl $GUI_DOCUMENT_BYTES, %esi
    movl 8(%ebp), %edi
    addl 20(%ebp), %edi
    movl %edi, GUI_DOCUMENT_CURSOR
    movl %edi, GUI_DOCUMENT_ANCHOR
    addl $GUI_DOCUMENT_BYTES, %edi
    cmpl %esi, %edi
    jbe .Lgui_document_replace_tail
    leal -1(%esi,%ecx), %esi
    leal -1(%edi,%ecx), %edi
    std
.Lgui_document_replace_tail:
    rep movsb
    cld
    movl 8(%ebp), %edi
    addl $GUI_DOCUMENT_BYTES, %edi
    movl %esp, %esi
    movl 20(%ebp), %ecx
    rep movsb
    movl GUI_DOCUMENT_LENGTH, %eax
    subl %ebx, %eax
    addl 20(%ebp), %eax
    movl %eax, GUI_DOCUMENT_LENGTH
    movl $0, GUI_DOCUMENT_GOAL
    incl GUI_DOCUMENT_REVISION
    movl $1, %eax
    jmp .Lgui_document_replace_return
.Lgui_document_replace_reject:
    xorl %eax, %eax
.Lgui_document_replace_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# ESI and ECX describe staged bytes. Match the editor's LF/printable text
# model, and reject incomplete, overlong or out-of-range UTF-8 sequences.
.Lgui_document_validate_replacement:
    testl %ecx, %ecx
    jz .Lgui_document_valid_boundary
    movzbl (%esi), %eax
    cmpb $0x80, %al
    jae .Lgui_document_validate_utf8
    cmpb $10, %al
    je .Lgui_document_validate_ascii
    cmpb $32, %al
    jb .Lgui_document_bad_boundary
    cmpb $127, %al
    je .Lgui_document_bad_boundary
.Lgui_document_validate_ascii:
    incl %esi
    decl %ecx
    jmp .Lgui_document_validate_replacement
.Lgui_document_validate_utf8:
    cmpb $0xc2, %al
    jb .Lgui_document_bad_boundary
    cmpb $0xf4, %al
    ja .Lgui_document_bad_boundary
    movl $2, %edx
    cmpb $0xe0, %al
    jb .Lgui_document_validate_utf8_length
    incl %edx
    cmpb $0xf0, %al
    jb .Lgui_document_validate_utf8_length
    incl %edx
.Lgui_document_validate_utf8_length:
    cmpl %edx, %ecx
    jb .Lgui_document_bad_boundary
    movzbl 1(%esi), %edi
    cmpb $0xe0, %al
    jne .Lgui_document_validate_ed
    cmpl $0xa0, %edi
    jb .Lgui_document_bad_boundary
.Lgui_document_validate_ed:
    cmpb $0xed, %al
    jne .Lgui_document_validate_f0
    cmpl $0x9f, %edi
    ja .Lgui_document_bad_boundary
.Lgui_document_validate_f0:
    cmpb $0xf0, %al
    jne .Lgui_document_validate_f4
    cmpl $0x90, %edi
    jb .Lgui_document_bad_boundary
.Lgui_document_validate_f4:
    cmpb $0xf4, %al
    jne .Lgui_document_validate_continuations
    cmpl $0x8f, %edi
    ja .Lgui_document_bad_boundary
.Lgui_document_validate_continuations:
    movl %edx, %edi
.Lgui_document_validate_continuation:
    decl %edi
    movb (%esi,%edi), %al
    andb $0xc0, %al
    cmpb $0x80, %al
    jne .Lgui_document_bad_boundary
    cmpl $1, %edi
    ja .Lgui_document_validate_continuation
    addl %edx, %esi
    subl %edx, %ecx
    jmp .Lgui_document_validate_replacement

# EAX is the snapshot array and EDX its count pointer. Once the buffer is
# full, discard the oldest item. Views each keep their own bounded history.
.Lgui_document_record_history:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    movl (%edx), %eax
    cmpl $GUI_DOCUMENT_HISTORY_LIMIT, %eax
    jb .Lgui_document_history_room
    leal GUI_DOCUMENT_HISTORY_ENTRY(%ebx), %esi
    movl %ebx, %edi
    movl $((GUI_DOCUMENT_HISTORY_LIMIT - 1) * GUI_DOCUMENT_HISTORY_ENTRY / 4), %ecx
    cld
    rep movsl
    decl %eax
.Lgui_document_history_room:
    leal 1(%eax), %ecx
    movl %ecx, (%edx)
    imull $GUI_DOCUMENT_HISTORY_ENTRY, %eax, %eax
    leal (%ebx,%eax), %edi
    movl GUI_DOCUMENT_LENGTH, %ecx
    movl %ecx, (%edi)
    movl GUI_DOCUMENT_CURSOR, %eax
    movl %eax, 4(%edi)
    movl GUI_DOCUMENT_ANCHOR, %eax
    movl %eax, 8(%edi)
    addl $GUI_DOCUMENT_HISTORY_BYTES, %edi
    incl %ecx
    movl $GUI_DOCUMENT_BYTES, %esi
    cld
    rep movsb
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lgui_document_restore_history:
    pushl %esi
    pushl %edi
    decl (%edx)
    imull $GUI_DOCUMENT_HISTORY_ENTRY, (%edx), %ecx
    leal (%eax,%ecx), %esi
    movl (%esi), %ecx
    movl %ecx, GUI_DOCUMENT_LENGTH
    movl 4(%esi), %eax
    movl %eax, GUI_DOCUMENT_CURSOR
    movl 8(%esi), %eax
    movl %eax, GUI_DOCUMENT_ANCHOR
    addl $GUI_DOCUMENT_HISTORY_BYTES, %esi
    incl %ecx
    movl $GUI_DOCUMENT_BYTES, %edi
    cld
    rep movsb
    movl $0, GUI_DOCUMENT_GOAL
    incl GUI_DOCUMENT_REVISION
    popl %edi
    popl %esi
    movl $1, %eax
    ret

# EAX selects Select All, Cut, Copy, Paste, Undo or Redo (1..6). Only
# operations which edit bytes return 1. Selection changes also need a redraw.
boot_gui_document_edit_command:
    cmpl $1, %eax
    je .Lgui_document_select_all
    cmpl $2, %eax
    je .Lgui_document_cut
    cmpl $3, %eax
    je .Lgui_document_copy
    cmpl $4, %eax
    je .Lgui_document_paste
    cmpl $5, %eax
    je .Lgui_document_undo
    cmpl $6, %eax
    je .Lgui_document_redo
.Lgui_document_edit_unchanged:
    xorl %eax, %eax
    ret
.Lgui_document_select_all:
    movl $0, GUI_DOCUMENT_ANCHOR
    movl GUI_DOCUMENT_LENGTH, %eax
    movl %eax, GUI_DOCUMENT_CURSOR
    movl $0, GUI_DOCUMENT_GOAL
    jmp .Lgui_document_edit_unchanged
.Lgui_document_copy:
    call .Lgui_document_copy_selection
    jmp .Lgui_document_edit_unchanged
.Lgui_document_cut:
    call .Lgui_document_copy_selection
    call boot_gui_document_selection_range
    pushl $0
    pushl $0
    jmp .Lgui_document_edit_replace
.Lgui_document_paste:
    cmpl $0, GUI_DOCUMENT_CLIPBOARD_LENGTH
    je .Lgui_document_edit_unchanged
    call boot_gui_document_selection_range
    pushl GUI_DOCUMENT_CLIPBOARD_LENGTH
    pushl $GUI_DOCUMENT_CLIPBOARD
.Lgui_document_edit_replace:
    pushl %edx
    pushl %eax
    call boot_gui_document_replace_range
    addl $16, %esp
    ret
.Lgui_document_undo:
    cmpl $0, GUI_DOCUMENT_UNDO_COUNT
    je .Lgui_document_edit_unchanged
    movl $GUI_DOCUMENT_REDO, %eax
    movl $GUI_DOCUMENT_REDO_COUNT, %edx
    call .Lgui_document_record_history
    movl $GUI_DOCUMENT_UNDO, %eax
    movl $GUI_DOCUMENT_UNDO_COUNT, %edx
    jmp .Lgui_document_restore_history
.Lgui_document_redo:
    cmpl $0, GUI_DOCUMENT_REDO_COUNT
    je .Lgui_document_edit_unchanged
    movl $GUI_DOCUMENT_UNDO, %eax
    movl $GUI_DOCUMENT_UNDO_COUNT, %edx
    call .Lgui_document_record_history
    movl $GUI_DOCUMENT_REDO, %eax
    movl $GUI_DOCUMENT_REDO_COUNT, %edx
    jmp .Lgui_document_restore_history

.Lgui_document_copy_selection:
    call boot_gui_document_selection_range
    subl %eax, %edx
    jz .Lgui_document_copy_done
    pushl %esi
    pushl %edi
    movl %edx, GUI_DOCUMENT_CLIPBOARD_LENGTH
    movl %edx, %ecx
    leal GUI_DOCUMENT_BYTES(%eax), %esi
    movl $GUI_DOCUMENT_CLIPBOARD, %edi
    cld
    rep movsb
    popl %edi
    popl %esi
.Lgui_document_copy_done:
    ret

.set GUI_DOCUMENT_LOAD_MODE, -16
.set GUI_DOCUMENT_LOAD_COLUMNS, -20
.set GUI_DOCUMENT_LOAD_LIMIT, -24
.set GUI_DOCUMENT_LOAD_SEQUENCE, -28

# EAX is an immutable BOOT_TEXT value; EDX selects single-line (0) or
# multiline (1). Normalize CRLF/CR, enforce the destination capacity,
# and preserve complete valid UTF-8 glyphs without splitting them.
boot_gui_edit_load_document:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $16, %esp
    movl %edx, GUI_DOCUMENT_LOAD_MODE(%ebp)
    movl $0, GUI_DOCUMENT_LOAD_COLUMNS(%ebp)
    movl $(GUI_DOCUMENT_BYTES + GUI_EDIT_SINGLE_BYTE_LIMIT), %ecx
    testl %edx, %edx
    jz .Lgui_document_load_limit
    movl $(GUI_DOCUMENT_BYTES + GUI_EDIT_BYTE_LIMIT), %ecx
.Lgui_document_load_limit:
    movl %ecx, GUI_DOCUMENT_LOAD_LIMIT(%ebp)
    leal 4(%eax), %esi
    movl (%eax), %ebx
    addl %esi, %ebx
    movl $GUI_DOCUMENT_BYTES, %edi
    cld
.Lgui_document_load_next:
    cmpl %ebx, %esi
    jae .Lgui_document_load_done
    cmpl GUI_DOCUMENT_LOAD_LIMIT(%ebp), %edi
    jae .Lgui_document_load_done
    cmpl $0, GUI_DOCUMENT_LOAD_MODE(%ebp)
    jne .Lgui_document_load_read
    cmpl $GUI_EDIT_CHAR_LIMIT, GUI_DOCUMENT_LOAD_COLUMNS(%ebp)
    jae .Lgui_document_load_done
.Lgui_document_load_read:
    movzbl (%esi), %eax
    testb $0x80, %al
    jnz .Lgui_document_load_unicode
    incl %esi
    cmpb $13, %al
    jne .Lgui_document_load_lf
    cmpl %ebx, %esi
    jae .Lgui_document_load_cr
    cmpb $10, (%esi)
    jne .Lgui_document_load_cr
    incl %esi
.Lgui_document_load_cr:
    movb $10, %al
.Lgui_document_load_lf:
    cmpb $10, %al
    jne .Lgui_document_load_printable
    cmpl $0, GUI_DOCUMENT_LOAD_MODE(%ebp)
    jne .Lgui_document_load_one
.Lgui_document_load_space:
    movb $32, %al
    jmp .Lgui_document_load_one
.Lgui_document_load_printable:
    cmpb $32, %al
    jb .Lgui_document_load_space
    cmpb $127, %al
    je .Lgui_document_load_space
.Lgui_document_load_one:
    stosb
    jmp .Lgui_document_load_glyph

.Lgui_document_load_unicode:
    cmpb $0xc2, %al
    jb .Lgui_document_load_bad_byte
    cmpb $0xf4, %al
    ja .Lgui_document_load_bad_byte
    movl $2, %ecx
    cmpb $0xe0, %al
    jb .Lgui_document_load_length
    incl %ecx
    cmpb $0xf0, %al
    jb .Lgui_document_load_length
    incl %ecx
.Lgui_document_load_length:
    leal (%esi,%ecx), %edx
    cmpl %ebx, %edx
    ja .Lgui_document_load_bad_byte
    movl %ecx, GUI_DOCUMENT_LOAD_SEQUENCE(%ebp)
    movzbl 1(%esi), %edx
    cmpb $0xe0, %al
    jne .Lgui_document_load_check_ed
    cmpb $0xa0, %dl
    jb .Lgui_document_load_bad_byte
.Lgui_document_load_check_ed:
    cmpb $0xed, %al
    jne .Lgui_document_load_check_f0
    cmpb $0x9f, %dl
    ja .Lgui_document_load_bad_byte
.Lgui_document_load_check_f0:
    cmpb $0xf0, %al
    jne .Lgui_document_load_check_f4
    cmpb $0x90, %dl
    jb .Lgui_document_load_bad_byte
.Lgui_document_load_check_f4:
    cmpb $0xf4, %al
    jne .Lgui_document_load_continuations
    cmpb $0x8f, %dl
    ja .Lgui_document_load_bad_byte
.Lgui_document_load_continuations:
    decl %ecx
    movzbl (%esi,%ecx), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    jne .Lgui_document_load_bad_byte
    cmpl $1, %ecx
    ja .Lgui_document_load_continuations
    movl GUI_DOCUMENT_LOAD_SEQUENCE(%ebp), %ecx
    cmpl $0, GUI_DOCUMENT_LOAD_MODE(%ebp)
    jne .Lgui_document_load_copy

    # Single-line paint and editing support the original six two-byte letters.
    cmpl $2, %ecx
    jne .Lgui_document_load_replace
    movzwl (%esi), %eax
    movl %eax, %edx
    andl $0xfeff, %edx
    cmpl $0x8cc4, %edx
    je .Lgui_document_load_copy
    cmpl $0xa0c5, %edx
    je .Lgui_document_load_copy
    cmpl $0xbdc5, %eax
    je .Lgui_document_load_copy
    cmpl $0xbec5, %eax
    je .Lgui_document_load_copy
.Lgui_document_load_replace:
    addl %ecx, %esi
    movb $63, %al
    jmp .Lgui_document_load_one
.Lgui_document_load_bad_byte:
    incl %esi
    movb $63, %al
    jmp .Lgui_document_load_one
.Lgui_document_load_copy:
    leal (%edi,%ecx), %edx
    cmpl GUI_DOCUMENT_LOAD_LIMIT(%ebp), %edx
    ja .Lgui_document_load_done
    rep movsb
.Lgui_document_load_glyph:
    incl GUI_DOCUMENT_LOAD_COLUMNS(%ebp)
    jmp .Lgui_document_load_next
.Lgui_document_load_done:
    movb $0, (%edi)
    subl $GUI_DOCUMENT_BYTES, %edi
    movl %edi, GUI_DOCUMENT_LENGTH
    movl GUI_DOCUMENT_LOAD_COLUMNS(%ebp), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_edit_input_columns - multiboot_header)
    movl $0, GUI_DOCUMENT_CURSOR
    movl $0, GUI_DOCUMENT_GOAL
    movl $0, GUI_DOCUMENT_TOP
    movl $0, GUI_DOCUMENT_LEFT
    movl $0, GUI_DOCUMENT_ANCHOR
    movl $0, GUI_DOCUMENT_UNDO_COUNT
    movl $0, GUI_DOCUMENT_REDO_COUNT
    incl GUI_DOCUMENT_REVISION
    movl $1, %eax
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# At the start of a click only the ArcticC globals can retain earlier input.
# A tabbed click takes two snapshots. Its second call supplies the live first
# pointer in EAX so it cannot be chosen alongside the saved globals.
boot_gui_edit_submit:
    xorl %eax, %eax
boot_gui_edit_submit_reserved:
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_input - multiboot_header)), %edx
    # EDX may also supply a separate bounded tagged value (such as a picker path).
boot_gui_edit_snapshot:
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %edx
    pushl %eax
    cld
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_used - multiboot_header)), %edi
    movl $(boot_gui_edit_used_end - boot_gui_edit_used), %ecx
    xorl %eax, %eax
    rep stosb

    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_globals - multiboot_header)), %esi
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_globals_end - multiboot_header)), %ebx
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_snapshots - multiboot_header)), %edi
    movl $GUI_EDIT_SLOT_SIZE, %ecx
.Lgui_edit_submit_global:
    cmpl %ebx, %esi
    je .Lgui_edit_submit_find
    cmpl $BOOT_TEXT, 4(%esi)
    jne .Lgui_edit_submit_next
    movl (%esi), %eax
    subl %edi, %eax
    cmpl $(boot_gui_edit_snapshots_end - boot_gui_edit_snapshots), %eax
    jae .Lgui_edit_submit_next
    xorl %edx, %edx
    divl %ecx
    movb $1, BOOT_LOAD_ADDRESS + (boot_gui_edit_used - multiboot_header)(%eax)
.Lgui_edit_submit_next:
    addl $8, %esi
    jmp .Lgui_edit_submit_global
.Lgui_edit_submit_find:
    movl (%esp), %eax
    subl %edi, %eax
    cmpl $(boot_gui_edit_snapshots_end - boot_gui_edit_snapshots), %eax
    jae .Lgui_edit_submit_choose
    xorl %edx, %edx
    divl %ecx
    movb $1, BOOT_LOAD_ADDRESS + (boot_gui_edit_used - multiboot_header)(%eax)
.Lgui_edit_submit_choose:
    xorl %eax, %eax
.Lgui_edit_submit_slot:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_edit_used - multiboot_header)(%eax)
    je .Lgui_edit_submit_copy
    incl %eax
    jmp .Lgui_edit_submit_slot
.Lgui_edit_submit_copy:
    imull $GUI_EDIT_SLOT_SIZE, %eax, %eax
    addl %edi, %eax
    movl %eax, %edi
    movl 4(%esp), %esi
    movl (%esi), %ecx
    addl $4, %ecx
    rep movsb
    addl $8, %esp
    popl %edi
    popl %esi
    popl %ebx
    ret

# The handler receives a transient BOOT_TEXT value outside regular snapshots.
boot_gui_edit_submit_password:
    pushl %esi
    pushl %edi
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_password_argument - multiboot_header)), %eax
    movl %eax, %edi
    movl $GUI_DOCUMENT_LENGTH, %esi
    movl (%esi), %ecx
    addl $4, %ecx
    cld
    rep movsb
    popl %edi
    popl %esi
    ret

# EAX points to a BOOT_TEXT value (length followed by bytes, no terminator required).
# Keep a bounded, single-line copy so editing the input cannot alter the last result.
# Return 1 in EAX if the saved text changed.
boot_gui_edit_save:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl (%eax), %ecx
    leal 4(%eax), %esi
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_result - multiboot_header) + 4), %edi
    movl $GUI_EDIT_CHAR_LIMIT, %ebx
    xorl %edx, %edx
.Lgui_edit_save_character:
    testl %ecx, %ecx
    jz .Lgui_edit_save_done
    lodsb
    decl %ecx
    cmpb $32, %al
    jb .Lgui_edit_save_space
    cmpb $126, %al
    jbe .Lgui_edit_save_write
    testl %ecx, %ecx
    jz .Lgui_edit_save_unknown
    cmpb $0xc4, %al
    jne .Lgui_edit_save_c5
    cmpb $0x8c, (%esi)
    je .Lgui_edit_save_accent
    cmpb $0x8d, (%esi)
    je .Lgui_edit_save_accent
    jmp .Lgui_edit_save_unknown
.Lgui_edit_save_c5:
    cmpb $0xc5, %al
    jne .Lgui_edit_save_unknown
    cmpb $0xa0, (%esi)
    je .Lgui_edit_save_accent
    cmpb $0xa1, (%esi)
    je .Lgui_edit_save_accent
    cmpb $0xbd, (%esi)
    je .Lgui_edit_save_accent
    cmpb $0xbe, (%esi)
    jne .Lgui_edit_save_unknown
.Lgui_edit_save_accent:
    cmpb (%edi), %al
    setne %ah
    orb %ah, %dl
    stosb
    lodsb
    decl %ecx
    jmp .Lgui_edit_save_write
.Lgui_edit_save_unknown:
    movb $63, %al
    jmp .Lgui_edit_save_write
.Lgui_edit_save_space:
    movb $32, %al
.Lgui_edit_save_write:
    cmpb (%edi), %al
    setne %ah
    orb %ah, %dl
    stosb
    decl %ebx
    jnz .Lgui_edit_save_character
.Lgui_edit_save_done:
    movb $0, (%edi)
    subl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_result - multiboot_header) + 4), %edi
    cmpl %edi, BOOT_LOAD_ADDRESS + (boot_gui_edit_result - multiboot_header)
    setne %al
    orb %al, %dl
    movl %edi, BOOT_LOAD_ADDRESS + (boot_gui_edit_result - multiboot_header)
    movl $GUI_EDIT_CHAR_LIMIT, %eax
    subl %ebx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_edit_result_columns - multiboot_header)
    movzbl %dl, %eax
    popl %edi
    popl %esi
    popl %ebx
    ret

# cdecl draw(x, y, BOOT_TEXT pointer, rgb, scale, columns, spacing).
# Draw a suffix of the input or a prefix of the result, walking whole glyphs.
boot_gui_edit_draw:
    pushl %ebp
    movl %esp, %ebp
    pushl %esi
    pushl %edi
    subl $(GUI_EDIT_BYTE_LIMIT + 1), %esp

    movl 28(%ebp), %edx
    testl %edx, %edx
    jle .Lgui_edit_draw_done
    movl 16(%ebp), %esi
    movl (%esi), %ecx
    cmpl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_input - multiboot_header)), %esi
    jne .Lgui_edit_draw_result
    addl $4, %esi
    leal (%esi,%ecx), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_edit_input_columns - multiboot_header), %eax
    subl %edx, %eax
    jle .Lgui_edit_draw_copy
.Lgui_edit_draw_skip:
    cmpb $0x80, (%esi)
    jb .Lgui_edit_draw_skip_ascii
    incl %esi
.Lgui_edit_draw_skip_ascii:
    incl %esi
    decl %eax
    jnz .Lgui_edit_draw_skip
    jmp .Lgui_edit_draw_copy
.Lgui_edit_draw_result:
    addl $4, %esi
    leal (%esi,%ecx), %ecx
    movl %esi, %eax
.Lgui_edit_draw_prefix:
    cmpl %ecx, %eax
    je .Lgui_edit_draw_copy
    cmpb $0x80, (%eax)
    jb .Lgui_edit_draw_prefix_ascii
    incl %eax
.Lgui_edit_draw_prefix_ascii:
    incl %eax
    decl %edx
    jnz .Lgui_edit_draw_prefix
    movl %eax, %ecx
.Lgui_edit_draw_copy:
    subl %esi, %ecx
    movl %esp, %edi
    rep movsb
.Lgui_edit_draw_terminate:
    movb $0, (%edi)
    movl %esp, %eax
    pushl 32(%ebp)
    pushl 24(%ebp)
    pushl 20(%ebp)
    pushl %eax
    pushl 12(%ebp)
    pushl 8(%ebp)
    call boot_gui_text_spaced
.Lgui_edit_draw_done:
    leal -8(%ebp), %esp
    popl %edi
    popl %esi
    leave
    ret

# The same draw arguments as above. Render one asterisk per visible character
# without reading password bytes or copying them onto the drawing stack.
boot_gui_edit_draw_password:
    pushl %ebp
    movl %esp, %ebp
    pushl %esi
    pushl %edi
    subl $(GUI_EDIT_CHAR_LIMIT + 1), %esp
    movl 28(%ebp), %ecx
    testl %ecx, %ecx
    jle .Lgui_edit_draw_done
    movl BOOT_LOAD_ADDRESS + (boot_gui_edit_input_columns - multiboot_header), %eax
    cmpl %eax, %ecx
    cmova %eax, %ecx
    movl %esp, %edi
    movb $'*', %al
    cld
    rep stosb
    jmp .Lgui_edit_draw_terminate

.set GUI_DOCUMENT_DRAW_CURSOR_ROW, -16
.set GUI_DOCUMENT_DRAW_CURSOR_COL, -20
.set GUI_DOCUMENT_DRAW_Y, -24
.set GUI_DOCUMENT_DRAW_HEIGHT, -28
.set GUI_DOCUMENT_DRAW_ROWS, -32
.set GUI_DOCUMENT_DRAW_SELECTION_START, -36
.set GUI_DOCUMENT_DRAW_VISIBLE_END, -40
.set GUI_DOCUMENT_DRAW_BUFFER, GUI_DOCUMENT_DRAW_VISIBLE_END - (GUI_EDIT_BYTE_LIMIT + 1)

# cdecl draw_multiline(x, y, rgb, scale, columns, rows, spacing).
# Paint real lines from the active editor, scrolling enough to show its caret.
boot_gui_edit_draw_multiline:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(-12 - GUI_DOCUMENT_DRAW_BUFFER), %esp

    cmpl $0, 24(%ebp)
    jle .Lgui_document_draw_done
    cmpl $0, 28(%ebp)
    jle .Lgui_document_draw_done
    call .Lgui_document_draw_zoom
.ifdef ARCTICC_BOOT_NOTEPAD
    cmpl $0, GUI_DOCUMENT_PREVIEW
    jne .Lgui_document_draw_preview
.endif
    movl 28(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_ROWS(%ebp)
    movl 12(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_Y(%ebp)
    imull $GUI_CELL_HEIGHT, 20(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_HEIGHT(%ebp)

    # Find the caret in the visual rows. A soft wrap has the same byte boundary
    # at its right edge and at the start of the next row.
    movl GUI_DOCUMENT_CURSOR, %edi
    xorl %eax, %eax
    xorl %ebx, %ebx
.Lgui_document_draw_scan:
    movl %eax, %esi
    call .Lgui_document_draw_visual_row
    cmpl $-1, %edx
    je .Lgui_document_draw_position
    cmpl %edx, %edi
    jb .Lgui_document_draw_position
    movl %edx, %eax
    incl %ebx
    jmp .Lgui_document_draw_scan
.Lgui_document_draw_position:
    movl %esi, %eax
    movl %edi, %ecx
    call .Lgui_document_glyph_distance
    movl %eax, %esi
    movl %ebx, GUI_DOCUMENT_DRAW_CURSOR_ROW(%ebp)
    movl %esi, GUI_DOCUMENT_DRAW_CURSOR_COL(%ebp)

    movl %ebx, %eax
    subl GUI_DOCUMENT_TOP, %eax
    js .Lgui_document_draw_store_top
    cmpl 28(%ebp), %eax
    jl .Lgui_document_draw_left
    subl 28(%ebp), %ebx
    incl %ebx
.Lgui_document_draw_store_top:
    movl %ebx, GUI_DOCUMENT_TOP
.Lgui_document_draw_left:
    cmpl $0, GUI_DOCUMENT_WRAP
    je .Lgui_document_draw_unwrapped_left
    movl $0, GUI_DOCUMENT_LEFT
    jmp .Lgui_document_draw_skip_rows
.Lgui_document_draw_unwrapped_left:
    movl %esi, %eax
    subl GUI_DOCUMENT_LEFT, %eax
    js .Lgui_document_draw_store_left
    cmpl 24(%ebp), %eax
    jl .Lgui_document_draw_skip_rows
    subl 24(%ebp), %esi
    incl %esi
.Lgui_document_draw_store_left:
    movl %esi, GUI_DOCUMENT_LEFT

.Lgui_document_draw_skip_rows:
    movl GUI_DOCUMENT_TOP, %ebx
    xorl %eax, %eax
.Lgui_document_draw_skip_row:
    testl %ebx, %ebx
    jz .Lgui_document_draw_first_row
    call .Lgui_document_draw_visual_row
    movl %edx, %eax
    decl %ebx
    jmp .Lgui_document_draw_skip_row
.Lgui_document_draw_first_row:
    movl %eax, %esi
.Lgui_document_draw_row:
    movl %esi, %eax
    call .Lgui_document_draw_visual_row
    movl %eax, GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp)
    movl %edx, %ebx
    movl GUI_DOCUMENT_LEFT, %ecx
    movl %esi, %eax
    call .Lgui_document_advance
    movl %eax, %esi
    movl 24(%ebp), %ecx
    call .Lgui_document_advance
    cmpl GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp), %eax
    cmoval GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp)
    call .Lgui_document_draw_highlight
    movl GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp), %eax
    subl %esi, %eax
    jz .Lgui_document_draw_next_row
    movl %eax, %ecx
    addl $GUI_DOCUMENT_BYTES, %esi
    leal GUI_DOCUMENT_DRAW_BUFFER(%ebp), %edi
    cld
    rep movsb
    movb $0, (%edi)
    leal GUI_DOCUMENT_DRAW_BUFFER(%ebp), %eax
    pushl 32(%ebp)
    pushl 20(%ebp)
    pushl 16(%ebp)
    pushl %eax
    pushl GUI_DOCUMENT_DRAW_Y(%ebp)
    pushl 8(%ebp)
    call boot_gui_text_spaced
    addl $24, %esp
.Lgui_document_draw_next_row:
    cmpl $-1, %ebx
    je .Lgui_document_draw_caret
    decl GUI_DOCUMENT_DRAW_ROWS(%ebp)
    jz .Lgui_document_draw_caret
    movl %ebx, %esi
    movl GUI_DOCUMENT_DRAW_HEIGHT(%ebp), %eax
    addl %eax, GUI_DOCUMENT_DRAW_Y(%ebp)
    jmp .Lgui_document_draw_row

.Lgui_document_draw_caret:
    cmpl $0, GUI_DOCUMENT_FOCUS
    je .Lgui_document_draw_done
    movl GUI_DOCUMENT_DRAW_CURSOR_COL(%ebp), %eax
    subl GUI_DOCUMENT_LEFT, %eax
    imull $GUI_CELL_WIDTH, 20(%ebp), %edx
    addl 32(%ebp), %edx
    imull %edx, %eax
    addl 8(%ebp), %eax
    movl GUI_DOCUMENT_DRAW_CURSOR_ROW(%ebp), %edx
    subl GUI_DOCUMENT_TOP, %edx
    imull GUI_DOCUMENT_DRAW_HEIGHT(%ebp), %edx
    addl 12(%ebp), %edx
    pushl 16(%ebp)
    pushl GUI_DOCUMENT_DRAW_HEIGHT(%ebp)
    pushl $2
    pushl %edx
    pushl %eax
    call boot_gui_fill
    addl $20, %esp
.Lgui_document_draw_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

.ifdef ARCTICC_BOOT_NOTEPAD
.Lgui_document_draw_preview:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    jmp boot_gui_notepad_markdown_preview
.endif

# Adjust font scale and recompute the glyph budget from the authored viewport.
# Spacing stays in pixels and only the editor body zooms, not its chrome.
.Lgui_document_draw_zoom:
    movl GUI_DOCUMENT_ZOOM, %eax
    testl %eax, %eax
    jz .Lgui_document_draw_zoom_done
    movl 20(%ebp), %ebx
    addl %ebx, %eax
    movl $1, %edx
    cmpl %edx, %eax
    cmovll %edx, %eax
    movl $GUI_MAX_SCALE, %edx
    cmpl %edx, %eax
    cmovgl %edx, %eax
    movl %eax, %edi
    cmpl %ebx, %edi
    je .Lgui_document_draw_zoom_done
    imull $GUI_CELL_WIDTH, %edi, %esi
    addl 32(%ebp), %esi
    imull $GUI_CELL_WIDTH, %ebx, %eax
    addl 32(%ebp), %eax
    imull 24(%ebp), %eax
    xorl %edx, %edx
    divl %esi
    testl %eax, %eax
    jz .Lgui_document_draw_zoom_done
    movl %eax, %esi
    movl %ebx, %eax
    imull 28(%ebp), %eax
    xorl %edx, %edx
    divl %edi
    testl %eax, %eax
    jz .Lgui_document_draw_zoom_done
    movl %edi, 20(%ebp)
    movl %esi, 24(%ebp)
    movl %eax, 28(%ebp)
.Lgui_document_draw_zoom_done:
    ret

# EAX is the row start, then its visible text end. EDX is the following
# row's start or -1. The beginning of a wrapped row is always a glyph boundary.
.Lgui_document_draw_visual_row:
    cmpl $0, GUI_DOCUMENT_WRAP
    je .Lgui_document_draw_hard_row
    pushl %eax
    movl 24(%ebp), %ecx
    call .Lgui_document_advance
    popl %ecx
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_draw_row_end
    cmpb $10, GUI_DOCUMENT_BYTES(%eax)
    je .Lgui_document_draw_row_end

    # Prefer the last intervening space. Long words can still wrap at a
    # complete glyph boundary. A continuation byte cannot be an ASCII space.
    movl %eax, %edx
.Lgui_document_draw_break_search:
    cmpl %ecx, %edx
    jbe .Lgui_document_draw_row_end
    cmpb $32, GUI_DOCUMENT_BYTES - 1(%edx)
    je .Lgui_document_draw_soft_break
    decl %edx
    jmp .Lgui_document_draw_break_search
.Lgui_document_draw_soft_break:
    movl %edx, %eax
    jmp .Lgui_document_draw_row_end
.Lgui_document_draw_hard_row:
    call .Lgui_document_line_end
.Lgui_document_draw_row_end:
    movl $-1, %edx
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lgui_document_draw_row_return
    movl %eax, %edx
    cmpb $10, GUI_DOCUMENT_BYTES(%eax)
    jne .Lgui_document_draw_row_return
    incl %edx
.Lgui_document_draw_row_return:
    ret

# cdecl pointer(x, y, extend, scale, columns, rows, spacing). Coordinates
# are relative to the text inset. Resolve the insertion point in the same
# visual rows and glyph cells as the painter, then retain or reset the anchor.
# Return 1 when the selection or caret moved.
boot_gui_document_pointer:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    xorl %eax, %eax
    cmpl $0, GUI_DOCUMENT_PREVIEW
    jne .Lgui_document_pointer_done
    cmpl $0, 24(%ebp)
    jle .Lgui_document_pointer_done
    cmpl $0, 28(%ebp)
    jle .Lgui_document_pointer_done
    call .Lgui_document_draw_zoom

    movl 12(%ebp), %eax
    xorl %edx, %edx
    testl %eax, %eax
    cmovll %edx, %eax
    imull $GUI_CELL_HEIGHT, 20(%ebp), %ecx
    divl %ecx
    movl 28(%ebp), %ebx
    decl %ebx
    cmpl %ebx, %eax
    cmovbl %eax, %ebx
    addl GUI_DOCUMENT_TOP, %ebx

    xorl %eax, %eax
.Lgui_document_pointer_row:
    movl %eax, %esi
    call .Lgui_document_draw_visual_row
    testl %ebx, %ebx
    jz .Lgui_document_pointer_column
    cmpl $-1, %edx
    je .Lgui_document_pointer_end
    decl %ebx
    movl %edx, %eax
    jmp .Lgui_document_pointer_row

.Lgui_document_pointer_column:
    movl %eax, %edi                  # Exclusive text end of this visual row.
    movl 8(%ebp), %eax
    testl %eax, %eax
    js .Lgui_document_pointer_left
    imull $GUI_CELL_WIDTH, 20(%ebp), %ecx
    addl 32(%ebp), %ecx
    movl %ecx, %edx
    shrl $1, %edx                    # Nearest caret boundary, not the glyph cell.
    addl %edx, %eax
    xorl %edx, %edx
    divl %ecx
    cmpl 24(%ebp), %eax
    cmoval 24(%ebp), %eax
    jmp .Lgui_document_pointer_scroll
.Lgui_document_pointer_left:
    xorl %eax, %eax
.Lgui_document_pointer_scroll:
    cmpl $0, GUI_DOCUMENT_WRAP
    jne .Lgui_document_pointer_advance
    addl GUI_DOCUMENT_LEFT, %eax
.Lgui_document_pointer_advance:
    movl %eax, %ecx
    movl %esi, %eax
    call .Lgui_document_advance
    cmpl %edi, %eax
    cmoval %edi, %eax
    jmp .Lgui_document_pointer_select
.Lgui_document_pointer_end:
    movl GUI_DOCUMENT_LENGTH, %eax

.Lgui_document_pointer_select:
    cmpl $0, 16(%ebp)
    jne .Lgui_document_pointer_caret
    testb $GUI_KEY_SHIFT, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_document_pointer_caret
    cmpl GUI_DOCUMENT_ANCHOR, %eax
    movl %eax, GUI_DOCUMENT_ANCHOR
    jne .Lgui_document_pointer_changed
.Lgui_document_pointer_caret:
    cmpl GUI_DOCUMENT_CURSOR, %eax
    je .Lgui_document_pointer_unchanged
.Lgui_document_pointer_changed:
    movl %eax, GUI_DOCUMENT_CURSOR
    movl $0, GUI_DOCUMENT_GOAL
    movl $1, %eax
    jmp .Lgui_document_pointer_done
.Lgui_document_pointer_unchanged:
    xorl %eax, %eax
.Lgui_document_pointer_done:
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# EAX=start and ECX=end. Return the number of complete glyphs in the range.
.Lgui_document_glyph_distance:
    pushl %ebx
    xorl %ebx, %ebx
.Lgui_document_distance_glyph:
    cmpl %ecx, %eax
    jae .Lgui_document_distance_done
    incl %ebx
    call .Lgui_document_next
    jmp .Lgui_document_distance_glyph
.Lgui_document_distance_done:
    movl %ebx, %eax
    popl %ebx
    ret

# ESI is the visible first byte; clip the selected range to the painted row.
.Lgui_document_draw_highlight:
    call boot_gui_document_selection_range
    cmpl %esi, %eax
    cmovbl %esi, %eax
    cmpl GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp), %edx
    cmoval GUI_DOCUMENT_DRAW_VISIBLE_END(%ebp), %edx
    cmpl %edx, %eax
    jae .Lgui_document_highlight_done
    movl %eax, GUI_DOCUMENT_DRAW_SELECTION_START(%ebp)
    movl %edx, %ecx
    call .Lgui_document_glyph_distance
    imull $GUI_CELL_WIDTH, 20(%ebp), %edi
    addl 32(%ebp), %edi
    imull %edi, %eax
    pushl %eax                       # Width while computing the left edge.
    movl GUI_DOCUMENT_DRAW_SELECTION_START(%ebp), %ecx
    movl %esi, %eax
    call .Lgui_document_glyph_distance
    imull %edi, %eax
    addl 8(%ebp), %eax
    popl %edx
    pushl $0xB4D7EF
    pushl GUI_DOCUMENT_DRAW_HEIGHT(%ebp)
    pushl %edx
    pushl GUI_DOCUMENT_DRAW_Y(%ebp)
    pushl %eax
    call boot_gui_fill
    addl $20, %esp
.Lgui_document_highlight_done:
    ret

# EAX is the next view's state backup, or zero when no view can edit. Moving
# keyboard focus to a different context blurs both the old and new fields.
boot_gui_edit_select_context:
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header), %eax
    je .Lgui_edit_context_selected
    movl $0, GUI_DOCUMENT_FOCUS
    call boot_gui_edit_use_context
    movl $0, GUI_DOCUMENT_FOCUS
.Lgui_edit_context_selected:
    ret

boot_gui_edit_get_context:
    movl BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header), %eax
    ret

# EAX is a document path context. Return its NUL-terminated file name or zero.
boot_gui_edit_context_file_name:
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header), %eax
    jne .Lgui_edit_file_name_saved
    movl $GUI_DOCUMENT_LENGTH, %eax
    jmp .Lgui_edit_file_name_input
.Lgui_edit_file_name_saved:
    addl $(boot_gui_edit_input - boot_gui_edit_focused), %eax
.Lgui_edit_file_name_input:
    movl (%eax), %ecx
    addl $4, %eax
    leal (%eax,%ecx), %edx
.Lgui_edit_file_name_scan:
    cmpl %edx, %eax
    je .Lgui_edit_file_name_done
    decl %edx
    cmpb $'/', (%edx)
    jne .Lgui_edit_file_name_scan
    leal 1(%edx), %eax
.Lgui_edit_file_name_done:
    cmpb $0, (%eax)
    jne .Lgui_edit_file_name_return
    xorl %eax, %eax
.Lgui_edit_file_name_return:
    ret

# EAX points to a document slot being closed or reused. If it is the live
# context, clear the editor buffer too so a later swap cannot restore it.
boot_gui_edit_reset_context:
    pushl %edi
    movl %eax, %edi
    movl %eax, %edx
    movl $GUI_EDIT_STATE_SIZE, %ecx
    xorl %eax, %eax
    cld
    rep stosb
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header), %edx
    jne .Lgui_edit_reset_done
    movl $GUI_DOCUMENT_FOCUS, %edi
    movl $GUI_EDIT_STATE_SIZE, %ecx
    rep stosb
.Lgui_edit_reset_done:
    popl %edi
    ret

# Wipe the handler argument and both edit copies before the field is painted
# again or another edit context can become active.
boot_gui_edit_clear_password:
    pushl %eax
    pushl %edx
    pushl %edi
    cld
    xorl %eax, %eax
    movl BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header), %edi
    testl %edi, %edi
    jz .Lgui_edit_clear_active_password
    call .Lgui_edit_wipe_password_input
.Lgui_edit_clear_active_password:
    movl $GUI_DOCUMENT_FOCUS, %edi
    call .Lgui_edit_wipe_password_input
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_password_argument - multiboot_header)), %edi
    movl $GUI_EDIT_SLOT_SIZE, %ecx
    rep stosb
    popl %edi
    popl %edx
    popl %eax
    ret
.Lgui_edit_wipe_password_input:
    movl $0, (boot_gui_edit_input_columns - boot_gui_edit_focused)(%edi)
    addl $(boot_gui_edit_input - boot_gui_edit_focused), %edi
    movl $(4 + GUI_EDIT_BYTE_LIMIT + 1), %ecx
    rep stosb
    ret

# EAX is the temporary context for painting or submission; retain focus state.
# The active state keeps the same addresses for keyboard and all painters.
boot_gui_edit_use_context:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    movl BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header), %edi
    cmpl %edi, %ebx
    je .Lgui_edit_context_done

    testl %edi, %edi
    jz .Lgui_edit_context_load
    cld
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_focused - multiboot_header)), %esi
    movl $GUI_EDIT_STATE_SIZE, %ecx
    rep movsb

.Lgui_edit_context_load:
    movl %ebx, BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header)
    testl %ebx, %ebx
    jz .Lgui_edit_context_done
    cld
    movl %ebx, %esi
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_edit_focused - multiboot_header)), %edi
    movl $GUI_EDIT_STATE_SIZE, %ecx
    rep movsb
.Lgui_edit_context_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.balign 4
boot_gui_edit_focused:
    .long 0
boot_gui_edit_input_columns:
    .long 0
boot_gui_edit_result_columns:
    .long 0
boot_gui_edit_input:
    .long 0
    .zero GUI_EDIT_BYTE_LIMIT + 1
.balign 4
boot_gui_edit_result:
    .long 0
    .zero GUI_EDIT_BYTE_LIMIT + 1
.balign 4
boot_gui_document_cursor:
    .long 0
boot_gui_document_goal:
    .long 0
boot_gui_document_top:
    .long 0
boot_gui_document_left:
    .long 0
boot_gui_document_anchor:
    .long 0
boot_gui_document_revision:
    .long 0
boot_gui_document_wrap:
    .long 0
boot_gui_document_zoom:
    .long 0
boot_gui_document_preview:
    .long 0
boot_gui_document_undo_count:
    .long 0
boot_gui_document_redo_count:
    .long 0
boot_gui_document_undo:
    .zero GUI_DOCUMENT_HISTORY_LIMIT * GUI_DOCUMENT_HISTORY_ENTRY
boot_gui_document_redo:
    .zero GUI_DOCUMENT_HISTORY_LIMIT * GUI_DOCUMENT_HISTORY_ENTRY
.set GUI_EDIT_STATE_SIZE, . - boot_gui_edit_focused
boot_gui_edit_context:
    .long 0
boot_gui_edit_password_argument:
    .zero GUI_EDIT_SLOT_SIZE
boot_gui_document_clipboard_length:
    .long 0
boot_gui_document_clipboard:
    .zero GUI_EDIT_BYTE_LIMIT
boot_gui_document_pointer_capture:
    .long 0
