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

.globl boot_gui_edit_focused
.globl boot_gui_edit_input
.globl boot_gui_edit_result
.globl boot_gui_edit_key
.globl boot_gui_edit_submit
.globl boot_gui_edit_submit_reserved
.globl boot_gui_edit_snapshot
.globl boot_gui_edit_save
.globl boot_gui_edit_draw
.globl boot_gui_edit_select_context
.globl boot_gui_edit_get_context
.globl boot_gui_edit_use_context
.globl boot_gui_edit_reset_context
.globl boot_gui_edit_key_multiline
.globl boot_gui_edit_draw_multiline
.globl boot_gui_edit_load_document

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
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl GUI_DOCUMENT_CURSOR, %ebp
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
    movl GUI_DOCUMENT_LENGTH, %eax
    leal (%eax,%edx), %edi
    cmpl $GUI_EDIT_BYTE_LIMIT, %edi
    ja .Lgui_document_no_change
    movl %edi, GUI_DOCUMENT_LENGTH
    movl %eax, %ecx
    subl %ebp, %ecx
    incl %ecx                         # Copy the terminator along with the tail.
    leal GUI_DOCUMENT_BYTES(%eax), %esi
    addl $GUI_DOCUMENT_BYTES, %edi
    std
    rep movsb
    cld
    movb %bl, GUI_DOCUMENT_BYTES(%ebp)
    cmpl $1, %edx
    je .Lgui_document_insert_cursor
    movb %bh, GUI_DOCUMENT_BYTES + 1(%ebp)
.Lgui_document_insert_cursor:
    leal (%ebp,%edx), %eax
    jmp .Lgui_document_move_cursor

.Lgui_document_backspace:
    testl %ebp, %ebp
    jz .Lgui_document_no_change
    movl %ebp, %eax
    call .Lgui_document_previous
    movl %eax, %edi
    jmp .Lgui_document_remove
.Lgui_document_delete:
    cmpl GUI_DOCUMENT_LENGTH, %ebp
    jae .Lgui_document_no_change
    movl %ebp, %edi
    movl %ebp, %eax
    call .Lgui_document_next
    movl %eax, %ebp
.Lgui_document_remove:
    movl %ebp, %edx
    subl %edi, %edx
    movl %edi, GUI_DOCUMENT_CURSOR
    movl GUI_DOCUMENT_LENGTH, %ecx
    subl %edx, GUI_DOCUMENT_LENGTH
    subl %ebp, %ecx
    incl %ecx                         # Move the terminator too.
    leal GUI_DOCUMENT_BYTES(%ebp), %esi
    addl $GUI_DOCUMENT_BYTES, %edi
    cld
    rep movsb
    jmp .Lgui_document_changed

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
    movl %ebp, %eax
    call .Lgui_document_line_start
    jmp .Lgui_document_move_cursor
.Lgui_document_end:
    movl %ebp, %eax
    call .Lgui_document_line_end
    jmp .Lgui_document_move_cursor
.Lgui_document_left_key:
    testl %ebp, %ebp
    jz .Lgui_document_no_change
    movl %ebp, %eax
    call .Lgui_document_previous
    jmp .Lgui_document_move_cursor
.Lgui_document_right_key:
    cmpl GUI_DOCUMENT_LENGTH, %ebp
    jae .Lgui_document_no_change
    movl %ebp, %eax
    call .Lgui_document_next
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
    movl %eax, GUI_DOCUMENT_CURSOR
    jmp .Lgui_document_redraw
.Lgui_document_move_cursor:
    cmpl GUI_DOCUMENT_CURSOR, %eax
    je .Lgui_document_no_change
    movl %eax, GUI_DOCUMENT_CURSOR
.Lgui_document_changed:
    movl $0, GUI_DOCUMENT_GOAL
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

.set GUI_DOCUMENT_DRAW_CURSOR_ROW, -16
.set GUI_DOCUMENT_DRAW_CURSOR_COL, -20
.set GUI_DOCUMENT_DRAW_Y, -24
.set GUI_DOCUMENT_DRAW_HEIGHT, -28
.set GUI_DOCUMENT_DRAW_ROWS, -32
.set GUI_DOCUMENT_DRAW_BUFFER, GUI_DOCUMENT_DRAW_ROWS - (GUI_EDIT_BYTE_LIMIT + 1)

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
    movl 28(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_ROWS(%ebp)
    movl 12(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_Y(%ebp)
    imull $GUI_CELL_HEIGHT, 20(%ebp), %eax
    movl %eax, GUI_DOCUMENT_DRAW_HEIGHT(%ebp)

    # Count the caret's line and glyph column, treating each UTF-8 glyph once.
    movl GUI_DOCUMENT_CURSOR, %edi
    xorl %eax, %eax
    xorl %ebx, %ebx
    xorl %esi, %esi
.Lgui_document_draw_scan:
    cmpl %edi, %eax
    jae .Lgui_document_draw_position
    movzbl GUI_DOCUMENT_BYTES(%eax), %edx
    incl %eax
    cmpb $10, %dl
    je .Lgui_document_draw_newline
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lgui_document_draw_scan
    incl %esi
    jmp .Lgui_document_draw_scan
.Lgui_document_draw_newline:
    incl %ebx
    xorl %esi, %esi
    jmp .Lgui_document_draw_scan
.Lgui_document_draw_position:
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
    movl GUI_DOCUMENT_TOP, %ecx
    xorl %eax, %eax
.Lgui_document_draw_skip_row:
    testl %ecx, %ecx
    jz .Lgui_document_draw_first_row
    call .Lgui_document_line_end
    incl %eax
    decl %ecx
    jmp .Lgui_document_draw_skip_row
.Lgui_document_draw_first_row:
    movl %eax, %esi
.Lgui_document_draw_row:
    movl %esi, %eax
    call .Lgui_document_line_end
    movl %eax, %ebx
    movl GUI_DOCUMENT_LEFT, %ecx
    movl %esi, %eax
    call .Lgui_document_advance
    movl %eax, %esi
    movl 24(%ebp), %ecx
    call .Lgui_document_advance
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
    cmpl GUI_DOCUMENT_LENGTH, %ebx
    jae .Lgui_document_draw_caret
    decl GUI_DOCUMENT_DRAW_ROWS(%ebp)
    jz .Lgui_document_draw_caret
    leal 1(%ebx), %esi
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
.set GUI_EDIT_STATE_SIZE, . - boot_gui_edit_focused
boot_gui_edit_context:
    .long 0
