.section .text
.code32

.set CMD_FILES_PATH_A, BOOT_LOAD_ADDRESS + (.Lfiles_path_a - multiboot_header)
.set CMD_FILES_PATH_B, BOOT_LOAD_ADDRESS + (.Lfiles_path_b - multiboot_header)
.set CMD_FILES_DISPLAY, BOOT_LOAD_ADDRESS + (.Lfiles_display - multiboot_header)
.set CMD_FILES_FLAGS, BOOT_LOAD_ADDRESS + (.Lfiles_flags - multiboot_header)
.set CMD_FILES_LINE, BOOT_LOAD_ADDRESS + (.Lfiles_line_index - multiboot_header)
.set CMD_FILES_NUMBER, BOOT_LOAD_ADDRESS + (.Lfiles_number - multiboot_header)
.set CMD_FILES_FC_A, BOOT_LOAD_ADDRESS + (.Lfiles_fc_a - multiboot_header)
.set CMD_FILES_FC_B, BOOT_LOAD_ADDRESS + (.Lfiles_fc_b - multiboot_header)
.set FC_POSITION, 0
.set FC_END, 4
.set FC_LINE, 8
.set FC_LENGTH, 12
.set FC_RANGE_BYTES, 16
.set TREE_DEPTH, -16
.set TREE_PARENT_LENGTH, -20
.set TREE_PARENT_PATH, -24
.set FINDSTR_IGNORE_CASE, 1
.set FINDSTR_INVERT, 2
.set FINDSTR_NUMBER, 4

.macro filecmd_select name, handler
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_name_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lfiles_\handler
.endm

.macro filecmd_message name, writer=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_message_\name - multiboot_header)), %esi
    movl $(.Lfiles_message_\name\()_end - .Lfiles_message_\name), %ecx
    call \writer
.endm

.globl boot_terminal_execute_files

# ESI/ECX is the parsed command word and the shell owns its argument cursor.
boot_terminal_execute_files:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    filecmd_select tree, tree
    filecmd_select fc, fc
    filecmd_select findstr, findstr
    xorl %eax, %eax
    jmp .Lfiles_return

# Read-only recursive directory listing. The validated catalog bounds total
# nodes to ATA_PRIVATE_SLOTS and the canonical path limit bounds the depth.
.Lfiles_tree:
    movl $0, CMD_FILES_FLAGS
    xorl %ebx, %ebx
.Lfiles_tree_arguments:
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lfiles_invalid
    jz .Lfiles_tree_arguments_done
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_option_f - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lfiles_tree_include_files
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_option_a - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lfiles_tree_arguments
    testl %ebx, %ebx
    jnz .Lfiles_invalid
    movl $CMD_FILES_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lfiles_invalid
    movl $1, %ebx
    jmp .Lfiles_tree_arguments
.Lfiles_tree_include_files:
    movl $1, CMD_FILES_FLAGS
    jmp .Lfiles_tree_arguments
.Lfiles_tree_arguments_done:
    testl %ebx, %ebx
    jnz .Lfiles_tree_open
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_current_directory - multiboot_header)), %esi
    movl $1, %ecx
    movl $CMD_FILES_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lfiles_invalid
.Lfiles_tree_open:
    call .Lfs_open
    testl %eax, %eax
    jz .Lfiles_unavailable
    movl CMD_FILES_PATH_A, %ecx
    movl $(CMD_FILES_PATH_A + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lfiles_missing
    call .Lfiles_write_tree_root
    movl CMD_FILES_PATH_A, %ecx
    movl $(CMD_FILES_PATH_A + 4), %esi
    xorl %eax, %eax
    call .Lfiles_tree_visit
    jmp .Lfiles_handled

.Lfiles_write_tree_root:
    movl CMD_FILES_PATH_A, %edx
    xorl %ecx, %ecx
    movw $0x3a43, CMD_FILES_DISPLAY
.Lfiles_tree_root_byte:
    movb CMD_FILES_PATH_A + 4(%ecx), %al
    cmpb $47, %al
    jne .Lfiles_tree_root_store
    movb $92, %al
.Lfiles_tree_root_store:
    movb %al, CMD_FILES_DISPLAY + 2(%ecx)
    incl %ecx
    cmpl %edx, %ecx
    jb .Lfiles_tree_root_byte
    addl $2, %ecx
    movl $CMD_FILES_DISPLAY, %esi
    call boot_terminal_write
    jmp boot_terminal_newline

# ESI/ECX are a validated directory path, EAX is the indentation depth.
.Lfiles_tree_visit:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $12, %esp
    movl %eax, TREE_DEPTH(%ebp)
    movl %ecx, TREE_PARENT_LENGTH(%ebp)
    movl %esi, TREE_PARENT_PATH(%ebp)
    xorl %ebx, %ebx
.Lfiles_tree_next:
    movl %ebx, %eax
    movl TREE_PARENT_LENGTH(%ebp), %ecx
    movl TREE_PARENT_PATH(%ebp), %esi
    call .Lfs_child
    testl %eax, %eax
    jz .Lfiles_tree_return
    movl %eax, %edi
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    je .Lfiles_tree_print
    cmpl $0, CMD_FILES_FLAGS
    je .Lfiles_tree_advance
.Lfiles_tree_print:
    movl TREE_DEPTH(%ebp), %ecx
    addl %ecx, %ecx
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_tree_indent - multiboot_header)), %esi
    call boot_terminal_write
    filecmd_message tree_branch
    movl TREE_PARENT_LENGTH(%ebp), %edx
    cmpl $1, %edx
    je .Lfiles_tree_basename
    incl %edx
.Lfiles_tree_basename:
    leal FS_RECORD_PATH(%edi,%edx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    subl %edx, %ecx
    call boot_terminal_write
    call boot_terminal_newline
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    jne .Lfiles_tree_advance
    leal FS_RECORD_PATH(%edi), %esi
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    movl TREE_DEPTH(%ebp), %eax
    incl %eax
    call .Lfiles_tree_visit
.Lfiles_tree_advance:
    incl %ebx
    cmpl $ATA_PRIVATE_SLOTS, %ebx
    jb .Lfiles_tree_next
.Lfiles_tree_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Text comparison, line for line. An insertion/deletion is displayed as
# differences at the affected line positions; it does not realign the files.
.Lfiles_fc:
    xorl %ebx, %ebx
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lfiles_invalid
    movl $(BOOT_LOAD_ADDRESS + (.Lfiles_option_c - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lfiles_fc_path_a
    movl $1, %ebx
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lfiles_invalid
.Lfiles_fc_path_a:
    movl $CMD_FILES_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lfiles_invalid
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lfiles_invalid
    movl $CMD_FILES_PATH_B, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lfiles_invalid
    call .Lcmd_no_arguments
    jnz .Lfiles_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lfiles_unavailable
    movl $CMD_FILES_PATH_A, %eax
    call .Lfiles_find_text
    testl %eax, %eax
    jz .Lfiles_missing
    movl $CMD_FILES_FC_A, %edi
    call .Lfiles_fc_range
    movl $CMD_FILES_PATH_B, %eax
    call .Lfiles_find_text
    testl %eax, %eax
    jz .Lfiles_missing
    movl $CMD_FILES_FC_B, %edi
    call .Lfiles_fc_range
    xorl %ebp, %ebp
.Lfiles_fc_next:
    movl $CMD_FILES_FC_A, %eax
    call .Lfiles_fc_next_line
    movl $CMD_FILES_FC_B, %eax
    call .Lfiles_fc_next_line
    movl CMD_FILES_FC_A + FC_LENGTH, %ecx
    cmpl CMD_FILES_FC_B + FC_LENGTH, %ecx
    jne .Lfiles_fc_difference
    cmpl $-1, %ecx
    je .Lfiles_fc_done
    movl CMD_FILES_FC_A + FC_LINE, %esi
    movl CMD_FILES_FC_B + FC_LINE, %edi
    call .Lfiles_equal_bytes
    testl %eax, %eax
    jnz .Lfiles_fc_next
.Lfiles_fc_difference:
    movl $1, %ebp
    cmpl $-1, CMD_FILES_FC_A + FC_LENGTH
    je .Lfiles_fc_right
    filecmd_message fc_left
    movl CMD_FILES_FC_A + FC_LINE, %esi
    movl CMD_FILES_FC_A + FC_LENGTH, %ecx
    call boot_terminal_write
    call boot_terminal_newline
.Lfiles_fc_right:
    cmpl $-1, CMD_FILES_FC_B + FC_LENGTH
    je .Lfiles_fc_next
    filecmd_message fc_right
    movl CMD_FILES_FC_B + FC_LINE, %esi
    movl CMD_FILES_FC_B + FC_LENGTH, %ecx
    call boot_terminal_write
    call boot_terminal_newline
    jmp .Lfiles_fc_next
.Lfiles_fc_done:
    testl %ebp, %ebp
    jnz .Lfiles_handled
    filecmd_message fc_identical
    jmp .Lfiles_handled

.Lfiles_fc_range:
    leal FS_RECORD_TEXT(%eax), %edx
    movl %edx, FC_POSITION(%edi)
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %eax
    addl %edx, %eax
    movl %eax, FC_END(%edi)
    ret

.Lfiles_fc_next_line:
    movl %eax, %edi
    movl FC_POSITION(%edi), %esi
    movl FC_END(%edi), %edx
    cmpl %edx, %esi
    jae .Lfiles_fc_eof
    call .Lfiles_read_line
    movl %eax, FC_POSITION(%edi)
    movl %esi, FC_LINE(%edi)
    movl %ecx, FC_LENGTH(%edi)
    ret
.Lfiles_fc_eof:
    movl $-1, FC_LENGTH(%edi)
    ret

# Compare equal-width text slices, optionally folding ASCII letters. ESI and
# EDI do not move, so the caller may still use each view to print differences.
.Lfiles_equal_bytes:
    xorl %edx, %edx
.Lfiles_equal_next:
    cmpl %ecx, %edx
    jae .Lfiles_equal
    movb (%esi,%edx), %al
    movb (%edi,%edx), %ah
    testl %ebx, %ebx
    jz .Lfiles_equal_pair
    cmpb $65, %al
    jb .Lfiles_equal_right
    cmpb $90, %al
    ja .Lfiles_equal_right
    orb $32, %al
.Lfiles_equal_right:
    cmpb $65, %ah
    jb .Lfiles_equal_pair
    cmpb $90, %ah
    ja .Lfiles_equal_pair
    orb $32, %ah
.Lfiles_equal_pair:
    cmpb %al, %ah
    jne .Lfiles_different
    incl %edx
    jmp .Lfiles_equal_next
.Lfiles_different:
    xorl %eax, %eax
    ret
.Lfiles_equal:
    movl $1, %eax
    ret

# FINDSTR literal subset. With a single file excluded, consume the whole
# preceding stage, including a known empty stream. No files are modified.
.Lfiles_findstr:
    movl $0, CMD_FILES_FLAGS
.Lfiles_findstr_arguments:
    call .Lcmd_skip_spaces
    cmpl %edx, %eax
    je .Lfiles_invalid
    cmpb $47, (%eax)
    jne .Lfiles_findstr_pattern
    movl %edx, %ecx
    subl %eax, %ecx
    cmpl $3, %ecx
    jb .Lfiles_findstr_option
    movb 1(%eax), %cl
    orb $32, %cl
    cmpb $99, %cl
    jne .Lfiles_findstr_option
    cmpb $58, 2(%eax)
    jne .Lfiles_findstr_option
    addl $3, %eax
    cmpl %edx, %eax
    jae .Lfiles_invalid
    cmpb $34, (%eax)
    jne .Lfiles_invalid
    movl %eax, CMD_ARGS
    jmp .Lfiles_findstr_pattern
.Lfiles_findstr_option:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lfiles_invalid
    filecmd_select option_i, findstr_ignore
    filecmd_select option_l, findstr_arguments
    filecmd_select option_v, findstr_invert
    filecmd_select option_n, findstr_number
    jmp .Lfiles_invalid
.Lfiles_findstr_ignore:
    orl $FINDSTR_IGNORE_CASE, CMD_FILES_FLAGS
    jmp .Lfiles_findstr_arguments
.Lfiles_findstr_invert:
    orl $FINDSTR_INVERT, CMD_FILES_FLAGS
    jmp .Lfiles_findstr_arguments
.Lfiles_findstr_number:
    orl $FINDSTR_NUMBER, CMD_FILES_FLAGS
    jmp .Lfiles_findstr_arguments
.Lfiles_findstr_pattern:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lfiles_invalid
    testl %ecx, %ecx
    jz .Lfiles_invalid
    movl %esi, CMD_FIND_WORD
    movl %ecx, CMD_FIND_LENGTH
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lfiles_invalid
    jz .Lfiles_findstr_pipe
    movl $CMD_FILES_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lfiles_invalid
    call .Lcmd_no_arguments
    jnz .Lfiles_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lfiles_unavailable
    movl $CMD_FILES_PATH_A, %eax
    call .Lfiles_find_text
    testl %eax, %eax
    jz .Lfiles_missing
    leal FS_RECORD_TEXT(%eax), %esi
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    jmp .Lfiles_findstr_text
.Lfiles_findstr_pipe:
    call boot_terminal_pipe_read
    testl %eax, %eax
    jz .Lfiles_invalid
.Lfiles_findstr_text:
    movl %esi, %edi
    leal (%esi,%ecx), %ebp
    movl CMD_FILES_FLAGS, %ebx
    andl $FINDSTR_IGNORE_CASE, %ebx
    movl $1, CMD_FILES_LINE
.Lfiles_findstr_line:
    cmpl %ebp, %edi
    jae .Lfiles_handled
    movl %edi, %esi
    movl %ebp, %edx
    call .Lfiles_read_line
    pushl %eax
    pushl %ecx
    call .Lcmd_find_match
    popl %ecx
    testl $FINDSTR_INVERT, CMD_FILES_FLAGS
    jz .Lfiles_findstr_emit
    xorl $1, %eax
.Lfiles_findstr_emit:
    testl %eax, %eax
    jz .Lfiles_findstr_advance
    testl $FINDSTR_NUMBER, CMD_FILES_FLAGS
    jz .Lfiles_findstr_print
    pushl %ecx
    call .Lfiles_line_number
    popl %ecx
.Lfiles_findstr_print:
    movl %edi, %esi
    call boot_terminal_write
    call boot_terminal_newline
.Lfiles_findstr_advance:
    popl %edi
    incl CMD_FILES_LINE
    jmp .Lfiles_findstr_line

.Lfiles_line_number:
    pushl %ebx
    pushl %edi
    movl CMD_FILES_LINE, %eax
    movl $10, %ebx
    movl $(CMD_FILES_NUMBER + 11), %edi
    movb $58, (%edi)
.Lfiles_line_number_digit:
    xorl %edx, %edx
    divl %ebx
    addb $48, %dl
    decl %edi
    movb %dl, (%edi)
    testl %eax, %eax
    jnz .Lfiles_line_number_digit
    movl $(CMD_FILES_NUMBER + 12), %ecx
    subl %edi, %ecx
    movl %edi, %esi
    call boot_terminal_write
    popl %edi
    popl %ebx
    ret

# ESI is a line start before EDX (the exclusive end). Count the line in ECX
# and return its successor in EAX. Strip CR only when it belongs to CRLF.
.Lfiles_read_line:
    movl %esi, %eax
.Lfiles_read_line_byte:
    cmpl %edx, %eax
    je .Lfiles_read_line_tail
    cmpb $10, (%eax)
    je .Lfiles_read_line_lf
    incl %eax
    jmp .Lfiles_read_line_byte
.Lfiles_read_line_lf:
    movl %eax, %ecx
    subl %esi, %ecx
    jz .Lfiles_read_line_next
    cmpb $13, -1(%eax)
    jne .Lfiles_read_line_next
    decl %ecx
.Lfiles_read_line_next:
    incl %eax
    ret
.Lfiles_read_line_tail:
    movl %eax, %ecx
    subl %esi, %ecx
    ret

# Look up a validated BOOT_TEXT path in the current ArcticFS catalog.
.Lfiles_find_text:
    movl (%eax), %ecx
    leal 4(%eax), %esi
    call .Lfs_find
    jmp .Lfs_resolve_file

.Lfiles_missing:
    filecmd_message missing, boot_terminal_pipeline_diagnostic
    jmp .Lfiles_handled
.Lfiles_unavailable:
    filecmd_message unavailable, boot_terminal_pipeline_diagnostic
    jmp .Lfiles_handled
.Lfiles_invalid:
    filecmd_message invalid, boot_terminal_pipeline_diagnostic
.Lfiles_handled:
    movl $1, %eax
.Lfiles_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lfiles_name_tree: .asciz "tree"
.Lfiles_name_fc: .asciz "fc"
.Lfiles_name_findstr: .asciz "findstr"
.Lfiles_option_f: .asciz "/f"
.Lfiles_option_a: .asciz "/a"
.Lfiles_option_c: .asciz "/c"
.Lfiles_name_option_i: .asciz "/i"
.Lfiles_name_option_l: .asciz "/l"
.Lfiles_name_option_v: .asciz "/v"
.Lfiles_name_option_n: .asciz "/n"
.Lfiles_current_directory: .ascii "."
.Lfiles_tree_indent: .fill FS_PATH_MAX, 1, 32
.Lfiles_message_tree_branch: .ascii "+-- "
.Lfiles_message_tree_branch_end:
.Lfiles_message_fc_left: .ascii "< "
.Lfiles_message_fc_left_end:
.Lfiles_message_fc_right: .ascii "> "
.Lfiles_message_fc_right_end:
.Lfiles_message_fc_identical: .ascii "FC: no differences encountered.\n"
.Lfiles_message_fc_identical_end:
.Lfiles_message_missing: .ascii "The system cannot find the file or path specified.\n"
.Lfiles_message_missing_end:
.Lfiles_message_unavailable: .ascii "The ArcticFS guest drive is unavailable.\n"
.Lfiles_message_unavailable_end:
.Lfiles_message_invalid: .ascii "Invalid file command arguments. Type HELP for syntax.\n"
.Lfiles_message_invalid_end:

.balign 4
.Lfiles_flags: .long 0
.Lfiles_line_index: .long 0
.Lfiles_path_a: .zero FS_PATH_MAX + 8
.Lfiles_path_b: .zero FS_PATH_MAX + 8
.Lfiles_display: .zero FS_PATH_MAX + 4
.Lfiles_number: .zero 12
.Lfiles_fc_a: .zero FC_RANGE_BYTES
.Lfiles_fc_b: .zero FC_RANGE_BYTES
