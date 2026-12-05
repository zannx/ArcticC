.section .text
.code32

.set NOTE_MODE, BOOT_LOAD_ADDRESS + (boot_gui_notepad_dialog_active - multiboot_header)
.set NOTE_FIELD, BOOT_LOAD_ADDRESS + (.Lnote_field - multiboot_header)
.set NOTE_ERROR, BOOT_LOAD_ADDRESS + (.Lnote_error - multiboot_header)
.set NOTE_CASE, BOOT_LOAD_ADDRESS + (.Lnote_case - multiboot_header)
.set NOTE_NO_WRAP, BOOT_LOAD_ADDRESS + (.Lnote_no_wrap - multiboot_header)
.set NOTE_QUERY_SIZE, BOOT_LOAD_ADDRESS + (.Lnote_query_size - multiboot_header)
.set NOTE_REPLACEMENT_SIZE, BOOT_LOAD_ADDRESS + (.Lnote_replacement_size - multiboot_header)
.set NOTE_QUERY, BOOT_LOAD_ADDRESS + (.Lnote_query - multiboot_header)
.set NOTE_REPLACEMENT, BOOT_LOAD_ADDRESS + (.Lnote_replacement - multiboot_header)
.set NOTE_RESULT, BOOT_LOAD_ADDRESS + (.Lnote_result - multiboot_header)
.set NOTE_LINE_SIZE, BOOT_LOAD_ADDRESS + (.Lnote_line_size - multiboot_header)
.set NOTE_LINE, BOOT_LOAD_ADDRESS + (.Lnote_line - multiboot_header)
.set NOTE_QUERY_LIMIT, 48
.set NOTE_INK, 0x20394c
.set NOTE_X, 280
.set NOTE_Y, 170
.set NOTE_WIDTH, 464
.set NOTE_ACTION_Y, NOTE_Y + 171
.set NOTE_ACTION_BOTTOM, NOTE_ACTION_Y + 26
.set NOTE_CENTER_X, BOOT_LOAD_ADDRESS + (boot_gui_center_x - multiboot_header)
.set NOTE_CENTER_Y, BOOT_LOAD_ADDRESS + (boot_gui_center_y - multiboot_header)
.set NOTE_ORIGIN_X, BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header)
.set NOTE_ORIGIN_Y, BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header)

.globl boot_gui_notepad_command
.globl boot_gui_notepad_dialog_draw
.globl boot_gui_notepad_dialog_key
.globl boot_gui_notepad_dialog_click
.globl boot_gui_notepad_dialog_active
.globl boot_gui_notepad_status

# The caller selects the managed document context and redraws after a command.
# EAX contains the command, and returns 1 only when document text changed.
boot_gui_notepad_command:
    cmpl $1, %eax
    jb .Lnote_no_change
    cmpl $6, %eax
    jbe boot_gui_document_edit_command
    cmpl $7, %eax
    je .Lnote_delete
    cmpl $10, %eax
    je .Lnote_open_dialog
    cmpl $11, %eax
    je .Lnote_open_dialog
    cmpl $12, %eax
    je .Lnote_next
    cmpl $13, %eax
    je .Lnote_open_dialog
    cmpl $14, %eax
    je .Lnote_toggle_wrap
    cmpl $15, %eax
    je .Lnote_zoom_in
    cmpl $16, %eax
    je .Lnote_zoom_out
    cmpl $17, %eax
    je .Lnote_zoom_reset
    cmpl $18, %eax
    je .Lnote_insert_datetime
    cmpl $19, %eax
    je .Lnote_toggle_preview
    cmpl $20, %eax
    je .Lnote_previous
    cmpl $23, %eax
    je .Lnote_check_spelling
    cmpl $24, %eax
    je boot_gui_notepad_spell_accept
    cmpl $31, %eax
    jb .Lnote_no_change
    cmpl $41, %eax
    ja .Lnote_no_change
    subl $30, %eax
    jmp boot_gui_notepad_markdown_command

.Lnote_check_spelling:
    call boot_gui_notepad_spell_command
    pushl %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_spelling_checked - multiboot_header)), %esi
    movl $(.Lnote_spelling_checked_end - .Lnote_spelling_checked), %ecx
    call boot_write_bytes
    popl %esi
    jmp .Lnote_no_change

.Lnote_delete:
    movl $(GUI_DOCUMENT_KEY_BASE | 0x53), %eax
    jmp boot_gui_edit_key_multiline

.Lnote_toggle_wrap:
    xorl $1, GUI_DOCUMENT_WRAP
    movl $0, GUI_DOCUMENT_TOP
    movl $0, GUI_DOCUMENT_LEFT
    jmp .Lnote_no_change
.Lnote_zoom_in:
    cmpl $2, GUI_DOCUMENT_ZOOM
    jge .Lnote_no_change
    incl GUI_DOCUMENT_ZOOM
    jmp .Lnote_no_change
.Lnote_zoom_out:
    cmpl $-1, GUI_DOCUMENT_ZOOM
    jle .Lnote_no_change
    decl GUI_DOCUMENT_ZOOM
    jmp .Lnote_no_change
.Lnote_zoom_reset:
    movl $0, GUI_DOCUMENT_ZOOM
    jmp .Lnote_no_change
.Lnote_toggle_preview:
    xorl $1, GUI_DOCUMENT_PREVIEW
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_edit_result - multiboot_header)
    pushl %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_preview_on - multiboot_header)), %esi
    movl $(.Lnote_preview_on_end - .Lnote_preview_on), %ecx
    cmpl $0, GUI_DOCUMENT_PREVIEW
    jne .Lnote_preview_log
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_preview_off - multiboot_header)), %esi
    movl $(.Lnote_preview_off_end - .Lnote_preview_off), %ecx
.Lnote_preview_log:
    call boot_write_bytes
    popl %esi
    jmp .Lnote_no_change

.Lnote_open_dialog:
    movl %eax, NOTE_MODE
    movl $0, NOTE_FIELD
    movl $0, NOTE_ERROR
    cmpl $13, %eax
    jne .Lnote_no_change
    movl $0, NOTE_LINE_SIZE
    movb $0, NOTE_LINE
    jmp .Lnote_no_change

.Lnote_next:
    call boot_gui_document_selection_range
    movl %edx, %eax
    xorl %edx, %edx
    jmp .Lnote_find_command
.Lnote_previous:
    call boot_gui_document_selection_range
    decl %eax
    movl $1, %edx
.Lnote_find_command:
    call .Lnote_find
    cmpl $-1, %eax
    je .Lnote_no_change
    call .Lnote_select_match
    jmp .Lnote_no_change

# Compare the query with the bytes at a known valid offset. EAX returns 0/1.
.Lnote_match:
    pushl %esi
    pushl %edi
    pushl %ecx
    leal GUI_DOCUMENT_BYTES(%eax), %esi
    movl $NOTE_QUERY, %edi
    movl NOTE_QUERY_SIZE, %ecx
    cmpl $0, NOTE_CASE
    je .Lnote_match_folded
    cld
    repe cmpsb
    sete %al
    movzbl %al, %eax
    jmp .Lnote_match_exit
.Lnote_match_folded:
    pushl %edx
    pushl %ebx
.Lnote_match_folded_byte:
    movzbl (%esi), %eax
    movzbl (%edi), %edx
    cmpb $'A', %al
    jb .Lnote_match_fold_query
    cmpb $'Z', %al
    ja .Lnote_match_fold_query
    orb $32, %al
.Lnote_match_fold_query:
    cmpb $'A', %dl
    jb .Lnote_match_check_pair
    cmpb $'Z', %dl
    ja .Lnote_match_check_pair
    orb $32, %dl
.Lnote_match_check_pair:
    cmpb %al, %dl
    jne .Lnote_match_fold_failed
    cmpl $2, %ecx
    jb .Lnote_match_fold_next
    cmpb $0xc4, %al
    je .Lnote_match_fold_accent
    cmpb $0xc5, %al
    jne .Lnote_match_fold_next
.Lnote_match_fold_accent:
    movb 1(%esi), %bl
    movb 1(%edi), %bh
    cmpb %bl, %bh
    je .Lnote_match_fold_next
    cmpb $0xc4, %al
    jne .Lnote_match_fold_c5
    andb $0xfe, %bl
    andb $0xfe, %bh
    cmpw $0x8c8c, %bx
    jmp .Lnote_match_fold_pair_result
.Lnote_match_fold_c5:
    cmpb $0xa0, %bl
    jb .Lnote_match_fold_strict_pair
    cmpb $0xa1, %bl
    ja .Lnote_match_fold_strict_pair
    andb $0xfe, %bh
    cmpb $0xa0, %bh
    jmp .Lnote_match_fold_pair_result
.Lnote_match_fold_strict_pair:
    cmpw $0xbdbe, %bx
    je .Lnote_match_fold_pair_result
    cmpw $0xbebd, %bx
.Lnote_match_fold_pair_result:
    jne .Lnote_match_fold_failed
    incl %esi
    incl %edi
    decl %ecx
.Lnote_match_fold_next:
    incl %esi
    incl %edi
    decl %ecx
    jnz .Lnote_match_folded_byte
    movl $1, %eax
    jmp .Lnote_match_fold_done
.Lnote_match_fold_failed:
    xorl %eax, %eax
.Lnote_match_fold_done:
    popl %ebx
    popl %edx
.Lnote_match_exit:
    popl %ecx
    popl %edi
    popl %esi
    ret

# EAX start offset, EDX reverse flag. Visit each candidate exactly once.
.Lnote_find:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl NOTE_QUERY_SIZE, %ebx
    testl %ebx, %ebx
    jz .Lnote_find_miss
    movl GUI_DOCUMENT_LENGTH, %edi
    subl %ebx, %edi
    js .Lnote_find_miss
    leal 1(%edi), %esi
    movl $1, %ebx
    testl %edx, %edx
    jz .Lnote_find_start
    movl $-1, %ebx
.Lnote_find_start:
    cmpl %edi, %eax
    ja .Lnote_find_wrap
    jmp .Lnote_find_try
.Lnote_find_wrap:
    cmpl $0, NOTE_NO_WRAP
    jne .Lnote_find_miss
    xorl %eax, %eax
    cmpl $0, %ebx
    cmovll %edi, %eax
.Lnote_find_try:
    movl %eax, %edx
    call .Lnote_match
    testl %eax, %eax
    jnz .Lnote_find_found
    decl %esi
    jz .Lnote_find_miss
    leal (%edx,%ebx), %eax
    jmp .Lnote_find_start
.Lnote_find_found:
    movl %edx, %eax
    jmp .Lnote_find_exit
.Lnote_find_miss:
    movl $-1, %eax
.Lnote_find_exit:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lnote_select_match:
    movl NOTE_QUERY_SIZE, %edx
    addl %eax, %edx
    jmp boot_gui_document_set_selection

.Lnote_submit_dialog:
    cmpl $13, NOTE_MODE
    je .Lnote_goto_line
    call boot_gui_document_selection_range
    cmpl $11, NOTE_MODE
    je .Lnote_submit_find
    movl %edx, %eax
.Lnote_submit_find:
    xorl %edx, %edx
    call .Lnote_find
    cmpl $-1, %eax
    je .Lnote_miss
    cmpl $11, NOTE_MODE
    je .Lnote_replace_one
    call .Lnote_select_match
    jmp .Lnote_close_dialog
.Lnote_replace_one:
    movl NOTE_QUERY_SIZE, %edx
    addl %eax, %edx
    pushl NOTE_REPLACEMENT_SIZE
    pushl $NOTE_REPLACEMENT
    pushl %edx
    pushl %eax
    call boot_gui_document_replace_range
    addl $16, %esp
    testl %eax, %eax
    jz .Lnote_failure
    movl $0, NOTE_MODE
    ret

# Build Replace All's result first so the document and undo history are atomic.
.Lnote_replace_all:
    pushl %ebx
    pushl %esi
    pushl %edi
    xorl %esi, %esi
    xorl %ebx, %ebx
    movl $NOTE_RESULT, %edi
    cmpl $0, NOTE_QUERY_SIZE
    je .Lnote_replace_all_miss
.Lnote_replace_all_loop:
    cmpl GUI_DOCUMENT_LENGTH, %esi
    jae .Lnote_replace_all_finish
    movl GUI_DOCUMENT_LENGTH, %eax
    subl %esi, %eax
    cmpl NOTE_QUERY_SIZE, %eax
    jb .Lnote_replace_all_copy
    movl %esi, %eax
    call .Lnote_match
    testl %eax, %eax
    jz .Lnote_replace_all_copy
    movl NOTE_REPLACEMENT_SIZE, %ecx
    leal (%edi,%ecx), %eax
    cmpl $(NOTE_RESULT + GUI_EDIT_BYTE_LIMIT), %eax
    ja .Lnote_replace_all_large
    addl NOTE_QUERY_SIZE, %esi
    pushl %esi
    movl $NOTE_REPLACEMENT, %esi
    cld
    rep movsb
    popl %esi
    incl %ebx
    jmp .Lnote_replace_all_loop
.Lnote_replace_all_copy:
    cmpl $(NOTE_RESULT + GUI_EDIT_BYTE_LIMIT), %edi
    jae .Lnote_replace_all_large
    movb GUI_DOCUMENT_BYTES(%esi), %al
    movb %al, (%edi)
    incl %esi
    incl %edi
    jmp .Lnote_replace_all_loop
.Lnote_replace_all_finish:
    testl %ebx, %ebx
    jz .Lnote_replace_all_miss
    subl $NOTE_RESULT, %edi
    pushl %edi
    pushl $NOTE_RESULT
    pushl GUI_DOCUMENT_LENGTH
    pushl $0
    call boot_gui_document_replace_range
    addl $16, %esp
    testl %eax, %eax
    jz .Lnote_replace_all_large
    movl $0, NOTE_MODE
    jmp .Lnote_replace_all_end
.Lnote_replace_all_miss:
    movl $1, NOTE_ERROR
    xorl %eax, %eax
    jmp .Lnote_replace_all_end
.Lnote_replace_all_large:
    movl $2, NOTE_ERROR
    xorl %eax, %eax
.Lnote_replace_all_end:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lnote_goto_line:
    xorl %eax, %eax
    xorl %ecx, %ecx
.Lnote_goto_parse:
    cmpl NOTE_LINE_SIZE, %ecx
    jae .Lnote_goto_parsed
    movzbl NOTE_LINE(%ecx), %edx
    subl $'0', %edx
    cmpl $9, %edx
    ja .Lnote_miss
    imull $10, %eax
    addl %edx, %eax
    incl %ecx
    jmp .Lnote_goto_parse
.Lnote_goto_parsed:
    testl %eax, %eax
    jz .Lnote_miss
    movl %eax, %ecx
    xorl %eax, %eax
.Lnote_goto_scan:
    cmpl $1, %ecx
    je .Lnote_goto_found
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lnote_miss
    cmpb $10, GUI_DOCUMENT_BYTES(%eax)
    leal 1(%eax), %eax
    jne .Lnote_goto_scan
    decl %ecx
    jmp .Lnote_goto_scan
.Lnote_goto_found:
    movl %eax, %edx
    call boot_gui_document_set_selection
    jmp .Lnote_close_dialog

.Lnote_miss:
    movl $1, NOTE_ERROR
    jmp .Lnote_no_change
.Lnote_failure:
    movl $2, NOTE_ERROR
    jmp .Lnote_no_change
.Lnote_close_dialog:
    movl $0, NOTE_MODE
.Lnote_no_change:
    xorl %eax, %eax
    ret

# Active field uses a length and a NUL-terminated UTF-8 byte buffer.
boot_gui_notepad_dialog_key:
    cmpl $27, %eax
    je .Lnote_close_dialog
    cmpl $9, %eax
    je .Lnote_dialog_tab
    cmpl $13, %eax
    je .Lnote_dialog_enter
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $NOTE_QUERY_SIZE, %esi
    movl $NOTE_QUERY, %edi
    movl $NOTE_QUERY_LIMIT, %ebx
    cmpl $13, NOTE_MODE
    je .Lnote_dialog_line_field
    cmpl $0, NOTE_FIELD
    je .Lnote_dialog_edit
    movl $NOTE_REPLACEMENT_SIZE, %esi
    movl $NOTE_REPLACEMENT, %edi
    jmp .Lnote_dialog_edit
.Lnote_dialog_line_field:
    movl $NOTE_LINE_SIZE, %esi
    movl $NOTE_LINE, %edi
    movl $4, %ebx
    cmpl $8, %eax
    je .Lnote_dialog_edit
    cmpl $'0', %eax
    jb .Lnote_dialog_key_exit
    cmpl $'9', %eax
    ja .Lnote_dialog_key_exit
.Lnote_dialog_edit:
    movl (%esi), %edx
    cmpl $8, %eax
    je .Lnote_dialog_backspace
    cmpl $32, %eax
    jb .Lnote_dialog_key_exit
    cmpl $126, %eax
    ja .Lnote_dialog_two_bytes
    cmpl %ebx, %edx
    jae .Lnote_dialog_key_exit
    movb %al, (%edi,%edx)
    incl %edx
    jmp .Lnote_dialog_set_length
.Lnote_dialog_two_bytes:
    # Keyboard input supplies Slovenian letters in addition to ASCII.
    cmpl $0x010c, %eax
    jb .Lnote_dialog_key_exit
    cmpl $0x017e, %eax
    ja .Lnote_dialog_key_exit
    leal 2(%edx), %ecx
    cmpl %ebx, %ecx
    ja .Lnote_dialog_key_exit
    movl %eax, %ecx
    shrl $6, %ecx
    orb $0xc0, %cl
    andb $0x3f, %al
    orb $0x80, %al
    movb %cl, (%edi,%edx)
    movb %al, 1(%edi,%edx)
    addl $2, %edx
    jmp .Lnote_dialog_set_length
.Lnote_dialog_backspace:
    testl %edx, %edx
    jz .Lnote_dialog_key_exit
    decl %edx
    movb (%edi,%edx), %al
    andb $0xc0, %al
    cmpb $0x80, %al
    jne .Lnote_dialog_set_length
    decl %edx
.Lnote_dialog_set_length:
    movl %edx, (%esi)
    movb $0, (%edi,%edx)
    movl $0, NOTE_ERROR
.Lnote_dialog_key_exit:
    popl %edi
    popl %esi
    popl %ebx
    jmp .Lnote_no_change
.Lnote_dialog_tab:
    cmpl $11, NOTE_MODE
    jne .Lnote_no_change
    xorl $1, NOTE_FIELD
    jmp .Lnote_no_change
.Lnote_dialog_enter:
    cmpl $11, NOTE_MODE
    jne .Lnote_submit_dialog
    cmpl $0, NOTE_FIELD
    jne .Lnote_submit_dialog
    movl $1, NOTE_FIELD
    jmp .Lnote_no_change

# EAX screen X, EDX screen Y. Match the fixed dialog against its centered origin.
boot_gui_notepad_dialog_click:
    subl NOTE_CENTER_X, %eax
    subl NOTE_CENTER_Y, %edx
    cmpl $(NOTE_X + 16), %eax
    jb .Lnote_no_change
    cmpl $(NOTE_X + NOTE_WIDTH - 16), %eax
    jae .Lnote_no_change
    cmpl $(NOTE_Y + 58), %edx
    jb .Lnote_no_change
    cmpl $(NOTE_Y + 84), %edx
    jb .Lnote_dialog_first
    cmpl $(NOTE_Y + 111), %edx
    jb .Lnote_no_change
    cmpl $(NOTE_Y + 137), %edx
    jb .Lnote_dialog_second
    cmpl $(NOTE_Y + 141), %edx
    jb .Lnote_no_change
    cmpl $(NOTE_Y + 164), %edx
    jb .Lnote_dialog_option
    cmpl $NOTE_ACTION_Y, %edx
    jb .Lnote_no_change
    cmpl $NOTE_ACTION_BOTTOM, %edx
    jae .Lnote_no_change
    cmpl $(NOTE_X + 350), %eax
    jae .Lnote_close_dialog
    cmpl $(NOTE_X + 140), %eax
    jb .Lnote_submit_dialog
    cmpl $(NOTE_X + 296), %eax
    jae .Lnote_no_change
    cmpl $11, NOTE_MODE
    je .Lnote_replace_all
    jmp .Lnote_no_change
.Lnote_dialog_first:
    movl $0, NOTE_FIELD
    jmp .Lnote_no_change
.Lnote_dialog_second:
    cmpl $11, NOTE_MODE
    jne .Lnote_no_change
    movl $1, NOTE_FIELD
    jmp .Lnote_no_change
.Lnote_dialog_option:
    cmpl $13, NOTE_MODE
    je .Lnote_no_change
    cmpl $(NOTE_X + 180), %eax
    jae .Lnote_dialog_toggle_wrap
    xorl $1, NOTE_CASE
    jmp .Lnote_no_change
.Lnote_dialog_toggle_wrap:
    xorl $1, NOTE_NO_WRAP
    jmp .Lnote_no_change

.macro note_rect x, y, width, height, color
    pushl $\color
    pushl $\height
    pushl $\width
    pushl $\y
    pushl $\x
    call boot_gui_fill
    addl $20, %esp
.endm

.macro note_text pointer, x, y, color=NOTE_INK
    pushl $1
    pushl $\color
    pushl $\pointer
    pushl $\y
    pushl $\x
    call boot_gui_text
    addl $20, %esp
.endm

boot_gui_notepad_dialog_draw:
    cmpl $0, NOTE_MODE
    je .Lnote_dialog_draw_done
    pushl NOTE_ORIGIN_X
    pushl NOTE_ORIGIN_Y
    movl NOTE_CENTER_X, %eax
    movl %eax, NOTE_ORIGIN_X
    movl NOTE_CENTER_Y, %eax
    movl %eax, NOTE_ORIGIN_Y
    note_rect NOTE_X, NOTE_Y, NOTE_WIDTH, 212, 0x304d63
    note_rect NOTE_X+2, NOTE_Y+2, NOTE_WIDTH-4, 208, 0xeaf1f5
    note_rect NOTE_X+2, NOTE_Y+2, NOTE_WIDTH-4, 31, 0x20394c
    note_rect NOTE_X+16, NOTE_Y+58, NOTE_WIDTH-32, 26, 0xffffff
    cmpl $13, NOTE_MODE
    je .Lnote_draw_goto
    cmpl $11, NOTE_MODE
    je .Lnote_draw_replace
    note_text BOOT_LOAD_ADDRESS+(.Lnote_find_title-multiboot_header), NOTE_X+16, NOTE_Y+9, 0xffffff
    jmp .Lnote_draw_search
.Lnote_draw_replace:
    note_text BOOT_LOAD_ADDRESS+(.Lnote_replace_title-multiboot_header), NOTE_X+16, NOTE_Y+9, 0xffffff
.Lnote_draw_search:
    note_text BOOT_LOAD_ADDRESS+(.Lnote_find_title-multiboot_header), NOTE_X+16, NOTE_Y+41
    note_text NOTE_QUERY, NOTE_X+22, NOTE_Y+63
    cmpl $11, NOTE_MODE
    jne .Lnote_draw_primary
    note_rect NOTE_X+16, NOTE_Y+111, NOTE_WIDTH-32, 26, 0xffffff
    note_text BOOT_LOAD_ADDRESS+(.Lnote_replace_with-multiboot_header), NOTE_X+16, NOTE_Y+94
    note_text NOTE_REPLACEMENT, NOTE_X+22, NOTE_Y+116
    note_rect NOTE_X+149, NOTE_ACTION_Y, 147, 26, 0xd3e0e9
    note_text BOOT_LOAD_ADDRESS+(.Lnote_replace_all_label-multiboot_header), NOTE_X+157, NOTE_ACTION_Y+5
    jmp .Lnote_draw_primary
.Lnote_draw_goto:
    note_text BOOT_LOAD_ADDRESS+(.Lnote_goto_title-multiboot_header), NOTE_X+16, NOTE_Y+9, 0xffffff
    note_text BOOT_LOAD_ADDRESS+(.Lnote_line_label-multiboot_header), NOTE_X+16, NOTE_Y+41
    note_text NOTE_LINE, NOTE_X+22, NOTE_Y+63
.Lnote_draw_primary:
    note_rect NOTE_X+16, NOTE_ACTION_Y, 124, 26, 0x216753
    note_text BOOT_LOAD_ADDRESS+(.Lnote_confirm_label-multiboot_header), NOTE_X+28, NOTE_ACTION_Y+5, 0xffffff
    note_rect NOTE_X+350, NOTE_ACTION_Y, 98, 26, 0xd3e0e9
    note_text BOOT_LOAD_ADDRESS+(.Lnote_close_label-multiboot_header), NOTE_X+361, NOTE_ACTION_Y+5
    cmpl $0, NOTE_FIELD
    jne .Lnote_draw_second_highlight
    note_rect NOTE_X+16, NOTE_Y+83, NOTE_WIDTH-32, 2, 0x216753
    jmp .Lnote_draw_error
.Lnote_draw_second_highlight:
    note_rect NOTE_X+16, NOTE_Y+136, NOTE_WIDTH-32, 2, 0x216753
.Lnote_draw_error:
    cmpl $13, NOTE_MODE
    je .Lnote_draw_error_message
    note_rect NOTE_X+16, NOTE_Y+141, 160, 23, 0xd3e0e9
    note_rect NOTE_X+180, NOTE_Y+141, 122, 23, 0xd3e0e9
    note_text BOOT_LOAD_ADDRESS+(.Lnote_case_label-multiboot_header), NOTE_X+34, NOTE_Y+147
    note_text BOOT_LOAD_ADDRESS+(.Lnote_wrap_label-multiboot_header), NOTE_X+198, NOTE_Y+147
    cmpl $0, NOTE_CASE
    je .Lnote_draw_wrap_option
    note_rect NOTE_X+21, NOTE_Y+148, 8, 8, 0x216753
.Lnote_draw_wrap_option:
    cmpl $0, NOTE_NO_WRAP
    jne .Lnote_draw_error_message
    note_rect NOTE_X+185, NOTE_Y+148, 8, 8, 0x216753
.Lnote_draw_error_message:
    cmpl $1, NOTE_ERROR
    je .Lnote_draw_missing
    cmpl $2, NOTE_ERROR
    jne .Lnote_dialog_restore_origin
    note_text BOOT_LOAD_ADDRESS+(.Lnote_limit_label-multiboot_header), NOTE_X+245, NOTE_Y+9, 0xfbe0d9
    jmp .Lnote_dialog_restore_origin
.Lnote_draw_missing:
    note_text BOOT_LOAD_ADDRESS+(.Lnote_missing_label-multiboot_header), NOTE_X+316, NOTE_Y+147, 0x873c45
.Lnote_dialog_restore_origin:
    popl NOTE_ORIGIN_Y
    popl NOTE_ORIGIN_X
.Lnote_dialog_draw_done:
    ret

.Lnote_insert_datetime:
.ifdef ARCTICC_BOOT_NOTEPAD_RTC
    pushl %ebx
    pushl %esi
    pushl %edi
    call boot_rtc_read_datetime
    cmpl $-1, %eax
    je .Lnote_datetime_unavailable
    cmpl $-1, %edx
    je .Lnote_datetime_unavailable
    movl %eax, %ebx
    movl %edx, %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_datetime - multiboot_header)), %edi
    shrl $16, %eax
    call .Lnote_two_digits
    movb $':', (%edi)
    incl %edi
    movzbl %bh, %eax
    call .Lnote_two_digits
    movb $' ', (%edi)
    incl %edi
    movl %esi, %eax
    andl $255, %eax
    call .Lnote_two_digits
    movb $'.', (%edi)
    incl %edi
    movl %esi, %eax
    shrl $8, %eax
    andl $255, %eax
    call .Lnote_two_digits
    movb $'.', (%edi)
    incl %edi
    movl %esi, %eax
    shrl $24, %eax
    call .Lnote_two_digits
    movl %esi, %eax
    shrl $16, %eax
    andl $255, %eax
    call .Lnote_two_digits
    call boot_gui_document_selection_range
    pushl $16
    pushl $(BOOT_LOAD_ADDRESS + (.Lnote_datetime - multiboot_header))
    pushl %edx
    pushl %eax
    call boot_gui_document_replace_range
    addl $16, %esp
    jmp .Lnote_datetime_done
.Lnote_datetime_unavailable:
    xorl %eax, %eax
.Lnote_datetime_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lnote_two_digits:
    xorl %edx, %edx
    movl $10, %ecx
    divl %ecx
    addb $'0', %al
    addb $'0', %dl
    movb %al, (%edi)
    movb %dl, 1(%edi)
    addl $2, %edi
    ret
.else
    jmp .Lnote_no_change
.endif

# EAX is the available glyph count. Return an ASCII string in EAX.
boot_gui_notepad_status:
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %eax
    call boot_gui_notepad_spell_status
    testl %eax, %eax
    jnz .Lnote_status_spell
    movl $1, %ebx
    movl $1, %esi
    xorl %ecx, %ecx
    xorl %edi, %edi
.Lnote_status_scan:
    cmpl GUI_DOCUMENT_LENGTH, %ecx
    jae .Lnote_status_scanned
    movb GUI_DOCUMENT_BYTES(%ecx), %al
    andb $0xc0, %al
    cmpb $0x80, %al
    je .Lnote_status_next
    incl %edi
    cmpl GUI_DOCUMENT_CURSOR, %ecx
    jae .Lnote_status_next
    cmpb $10, GUI_DOCUMENT_BYTES(%ecx)
    je .Lnote_status_newline
    incl %esi
    jmp .Lnote_status_next
.Lnote_status_newline:
    incl %ebx
    movl $1, %esi
.Lnote_status_next:
    incl %ecx
    jmp .Lnote_status_scan
.Lnote_status_scanned:
    pushl %edi
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_status - multiboot_header)), %edi
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_status_row - multiboot_header)), %edx
    call .Lnote_status_append
    movl %ebx, %eax
    call .Lnote_decimal
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_status_column - multiboot_header)), %edx
    call .Lnote_status_append
    movl %esi, %eax
    call .Lnote_decimal
    movb $' ', (%edi)
    incl %edi
    popl %eax
    call .Lnote_decimal
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_status_encoding - multiboot_header)), %edx
    call .Lnote_status_append
    movl GUI_DOCUMENT_ZOOM, %eax
    imull $50, %eax
    addl $100, %eax
    call .Lnote_decimal
    movb $'%', (%edi)
    incl %edi
    cmpl $0, GUI_DOCUMENT_PREVIEW
    je .Lnote_status_end
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_status_preview - multiboot_header)), %edx
    call .Lnote_status_append
.Lnote_status_end:
    popl %ecx
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_status - multiboot_header)), %eax
    addl %eax, %ecx
    cmpl %ecx, %edi
    cmoval %ecx, %edi
    movb $0, (%edi)
    jmp .Lnote_status_return

# The spell status can contain UTF-8. Stop at a glyph boundary and reserve
# space for up to four bytes per glyph, independent of the canvas width.
.Lnote_status_spell:
    movl %eax, %esi
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_spell_status - multiboot_header)), %edi
    popl %ecx
    movl $63, %edx
    cmpl %edx, %ecx
    cmoval %edx, %ecx
.Lnote_status_spell_glyph:
    testl %ecx, %ecx
    jz .Lnote_status_spell_done
    movb (%esi), %al
    testb %al, %al
    jz .Lnote_status_spell_done
    decl %ecx
.Lnote_status_spell_copy:
    movb %al, (%edi)
    incl %esi
    incl %edi
    movb (%esi), %al
    movb %al, %dl
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lnote_status_spell_copy
    jmp .Lnote_status_spell_glyph
.Lnote_status_spell_done:
    movb $0, (%edi)
    movl $(BOOT_LOAD_ADDRESS + (.Lnote_spell_status - multiboot_header)), %eax
.Lnote_status_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lnote_status_append:
    movb (%edx), %al
    testb %al, %al
    jz .Lnote_status_append_end
    movb %al, (%edi)
    incl %edx
    incl %edi
    jmp .Lnote_status_append
.Lnote_status_append_end:
    ret

.Lnote_decimal:
    movl $10, %ecx
    xorl %edx, %edx
    divl %ecx
    pushl %edx
    testl %eax, %eax
    jz .Lnote_digit
    call .Lnote_decimal
.Lnote_digit:
    popl %edx
    addb $'0', %dl
    movb %dl, (%edi)
    incl %edi
    ret

.Lnote_find_title:        .asciz "Najdi"
.Lnote_replace_title:     .asciz "Najdi in zamenjaj"
.Lnote_replace_with:      .asciz "Zamenjaj z"
.Lnote_replace_all_label: .asciz "Zamenjaj vse"
.Lnote_goto_title:        .asciz "Pojdi na vrstico"
.Lnote_line_label:        .asciz "Stevilka vrstice"
.Lnote_confirm_label:     .asciz "Potrdi"
.Lnote_close_label:       .asciz "Zapri"
.Lnote_missing_label:     .asciz "Ni zadetka."
.Lnote_limit_label:       .asciz "Dokument bi bil predolg."
.Lnote_case_label:        .asciz "Velike/male"
.Lnote_wrap_label:        .asciz "Od zacetka"
.Lnote_status_row:        .asciz "Vr. "
.Lnote_status_column:     .asciz "  St. "
.Lnote_status_encoding:   .asciz " znakov | UTF-8 "
.Lnote_status_preview:    .asciz "  MD"
.Lnote_preview_on:        .ascii "GUI editor preview: markdown\n"
.Lnote_preview_on_end:
.Lnote_preview_off:       .ascii "GUI editor preview: source\n"
.Lnote_preview_off_end:
.Lnote_spelling_checked:  .ascii "GUI editor spelling checked\n"
.Lnote_spelling_checked_end:

.balign 4
boot_gui_notepad_dialog_active: .long 0
.Lnote_field:            .long 0
.Lnote_error:            .long 0
.Lnote_case:             .long 0
.Lnote_no_wrap:          .long 0
.Lnote_query_size:       .long 0
.Lnote_replacement_size: .long 0
.Lnote_line_size:        .long 0
.Lnote_query:            .zero NOTE_QUERY_LIMIT + 1
.Lnote_replacement:      .zero NOTE_QUERY_LIMIT + 1
.Lnote_line:             .zero 5
.Lnote_result:           .zero GUI_EDIT_BYTE_LIMIT
.Lnote_datetime:         .zero 16
.Lnote_status:           .zero 64
.Lnote_spell_status:     .zero 253
