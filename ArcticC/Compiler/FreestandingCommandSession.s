.section .text
.code32

.set SESSION_PATH_COUNT, 8
.set SESSION_PATH_DEPTH, BOOT_LOAD_ADDRESS + (.Lsession_path_depth - multiboot_header)
.set SESSION_PATH_STACK, BOOT_LOAD_ADDRESS + (.Lsession_path_stack - multiboot_header)
.set SESSION_SORT_REVERSE, BOOT_LOAD_ADDRESS + (.Lsession_sort_reverse - multiboot_header)
.set SESSION_SORT_LINES, BOOT_LOAD_ADDRESS + (.Lsession_sort_lines - multiboot_header)
.set SESSION_SORT_TARGET, BOOT_LOAD_ADDRESS + (.Lsession_sort_target - multiboot_header)

.set SORT_COUNT, -16
.set SORT_WIDTH, -20
.set SORT_SOURCE, -24
.set SORT_TARGET, -28
.set SORT_START, -32
.set SORT_LEFT, -36
.set SORT_MIDDLE, -40
.set SORT_RIGHT, -44
.set SORT_END, -48
.set SORT_OUT, -52

.globl boot_terminal_execute_session

.macro session_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lsession_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lsession_\name
.endm

.macro session_output name, destination=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lsession_text_\name - multiboot_header)), %esi
    movl $(.Lsession_text_\name\()_end - .Lsession_text_\name), %ecx
    call \destination
.endm

# ESI and ECX describe the verb. The shell's argument cursor owns its tail.
# Return one for handled commands or zero so the shell may try other verbs.
boot_terminal_execute_session:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    session_word pushd
    session_word popd
    session_word hostname
    session_word sort
    xorl %eax, %eax
    jmp .Lsession_return

.Lsession_pushd:
    call .Lcmd_one_path
    testl %eax, %eax
    jz .Lsession_bad_arguments
    cmpl $SESSION_PATH_COUNT, SESSION_PATH_DEPTH
    jae .Lsession_stack_full
    call .Lfs_open
    testl %eax, %eax
    jz .Lsession_no_storage
    movl CMD_PATH_A, %ecx
    movl $(CMD_PATH_A + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lsession_path_missing
    movl SESSION_PATH_DEPTH, %edi
    imull $CMD_PATH_BYTES, %edi
    addl $SESSION_PATH_STACK, %edi
    movl $CMD_CWD, %esi
    call .Lsession_copy_path
    incl SESSION_PATH_DEPTH
    movl $CMD_PATH_A, %esi
    movl $CMD_CWD, %edi
    call .Lsession_copy_path
    jmp .Lsession_handled

.Lsession_popd:
    call .Lcmd_no_arguments
    jnz .Lsession_bad_arguments
    cmpl $0, SESSION_PATH_DEPTH
    je .Lsession_stack_empty
    call .Lfs_open
    testl %eax, %eax
    jz .Lsession_no_storage
    decl SESSION_PATH_DEPTH
    movl SESSION_PATH_DEPTH, %ebx
    imull $CMD_PATH_BYTES, %ebx
    addl $SESSION_PATH_STACK, %ebx
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lsession_saved_missing
    movl %ebx, %esi
    movl $CMD_CWD, %edi
    call .Lsession_copy_path
    jmp .Lsession_handled

.Lsession_copy_path:
    movl (%esi), %ecx
    addl $4, %ecx
    cld
    rep movsb
    movb $0, (%edi)
    ret

.Lsession_hostname:
    call .Lcmd_no_arguments
    jnz .Lsession_bad_arguments
    session_output hostname
    jmp .Lsession_handled

# SORT [/R] [file]. Without a path, read the preceding stage's full input.
.Lsession_sort:
    movl $0, SESSION_SORT_REVERSE
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lsession_bad_arguments
    jz .Lsession_sort_from_pipe
    movl $(BOOT_LOAD_ADDRESS + (.Lsession_switch_reverse - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lsession_sort_from_file
    movl $1, SESSION_SORT_REVERSE
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lsession_bad_arguments
    jz .Lsession_sort_from_pipe
.Lsession_sort_from_file:
    call .Lcmd_resolve_one_path
    testl %eax, %eax
    jz .Lsession_bad_arguments
    call .Lcmd_open_and_find_a
    testl %eax, %eax
    jnz .Lsession_sort_check_file
    testl %edx, %edx
    jnz .Lsession_no_storage
    jmp .Lsession_file_missing
.Lsession_sort_check_file:
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lsession_file_missing
    leal FS_RECORD_TEXT(%eax), %esi
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    jmp .Lsession_sort_input
.Lsession_sort_from_pipe:
    call boot_terminal_pipe_read
    testl %eax, %eax
    jz .Lsession_sort_source_missing
.Lsession_sort_input:
    cmpl $PIPE_LIMIT, %ecx
    ja .Lsession_bad_arguments
    call .Lsession_collect_lines
    testl %eax, %eax
    jz .Lsession_handled
    movl %eax, %ebp
    call .Lsession_merge_sort
    movl %eax, %ebx
.Lsession_sort_emit:
    movl (%ebx), %esi
    movl 4(%ebx), %ecx
    call boot_terminal_write
    call boot_terminal_newline
    addl $8, %ebx
    decl %ebp
    jnz .Lsession_sort_emit
    jmp .Lsession_handled

# ESI/ECX is a bounded byte view. Return a count of line views in EAX.
# Treat CRLF as a single delimiter and preserve empty lines.
.Lsession_collect_lines:
    leal (%esi,%ecx), %ebx
    movl $SESSION_SORT_LINES, %edi
    xorl %eax, %eax
.Lsession_collect_line:
    cmpl %ebx, %esi
    jae .Lsession_collect_done
    movl %esi, %edx
.Lsession_scan_line:
    cmpl %ebx, %edx
    jae .Lsession_record_line
    cmpb $10, (%edx)
    je .Lsession_record_line
    incl %edx
    jmp .Lsession_scan_line
.Lsession_record_line:
    movl %edx, %ecx
    subl %esi, %ecx
    jz .Lsession_record_view
    cmpb $13, -1(%edx)
    jne .Lsession_record_view
    decl %ecx
.Lsession_record_view:
    movl %esi, (%edi)
    movl %ecx, 4(%edi)
    addl $8, %edi
    incl %eax
    leal 1(%edx), %esi
    jmp .Lsession_collect_line
.Lsession_collect_done:
    ret

# Iterative stable merge sort of eight-byte line views. Input EAX is the
# count, returned EAX points to whichever buffer contains the sorted views.
.Lsession_merge_sort:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $40, %esp
    movl %eax, SORT_COUNT(%ebp)
    movl $1, SORT_WIDTH(%ebp)
    movl $SESSION_SORT_LINES, SORT_SOURCE(%ebp)
    movl $SESSION_SORT_TARGET, SORT_TARGET(%ebp)
.Lsession_sort_pass:
    movl SORT_WIDTH(%ebp), %eax
    cmpl SORT_COUNT(%ebp), %eax
    jae .Lsession_sort_complete
    movl $0, SORT_START(%ebp)
.Lsession_sort_run:
    movl SORT_START(%ebp), %eax
    movl SORT_WIDTH(%ebp), %edx
    movl SORT_COUNT(%ebp), %ecx
    movl %eax, SORT_LEFT(%ebp)
    movl %eax, SORT_OUT(%ebp)
    leal (%eax,%edx), %ebx
    cmpl %ecx, %ebx
    cmoval %ecx, %ebx
    movl %ebx, SORT_MIDDLE(%ebp)
    movl %ebx, SORT_RIGHT(%ebp)
    leal (%eax,%edx,2), %ebx
    cmpl %ecx, %ebx
    cmoval %ecx, %ebx
    movl %ebx, SORT_END(%ebp)
.Lsession_sort_pick:
    movl SORT_LEFT(%ebp), %eax
    movl SORT_RIGHT(%ebp), %edx
    cmpl SORT_MIDDLE(%ebp), %eax
    jae .Lsession_sort_pick_right
    cmpl SORT_END(%ebp), %edx
    jae .Lsession_sort_pick_left
    movl SORT_SOURCE(%ebp), %ecx
    leal (%ecx,%eax,8), %eax
    leal (%ecx,%edx,8), %edx
    call .Lsession_compare_lines
    cmpl $0, SESSION_SORT_REVERSE
    je .Lsession_sort_choose
    negl %eax
.Lsession_sort_choose:
    testl %eax, %eax
    jle .Lsession_sort_pick_left
.Lsession_sort_pick_right:
    movl SORT_RIGHT(%ebp), %eax
    incl SORT_RIGHT(%ebp)
    jmp .Lsession_sort_copy_view
.Lsession_sort_pick_left:
    movl SORT_LEFT(%ebp), %eax
    incl SORT_LEFT(%ebp)
.Lsession_sort_copy_view:
    movl SORT_SOURCE(%ebp), %esi
    movl SORT_TARGET(%ebp), %edi
    movl SORT_OUT(%ebp), %edx
    movl (%esi,%eax,8), %ecx
    movl %ecx, (%edi,%edx,8)
    movl 4(%esi,%eax,8), %ecx
    movl %ecx, 4(%edi,%edx,8)
    incl %edx
    movl %edx, SORT_OUT(%ebp)
    cmpl SORT_END(%ebp), %edx
    jb .Lsession_sort_pick
    movl %edx, SORT_START(%ebp)
    cmpl SORT_COUNT(%ebp), %edx
    jb .Lsession_sort_run
    movl SORT_SOURCE(%ebp), %eax
    movl SORT_TARGET(%ebp), %edx
    movl %eax, SORT_TARGET(%ebp)
    movl %edx, SORT_SOURCE(%ebp)
    shll $1, SORT_WIDTH(%ebp)
    jmp .Lsession_sort_pass
.Lsession_sort_complete:
    movl SORT_SOURCE(%ebp), %eax
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Compare line views EAX and EDX. ASCII letters fold to lowercase; other
# bytes retain their unsigned order. Equal lines keep their input order.
.Lsession_compare_lines:
    pushl %esi
    pushl %edi
    movl (%eax), %esi
    movl (%edx), %edi
    movl 4(%eax), %ecx
    movl 4(%edx), %edx
    movl %ecx, %eax
    subl %edx, %eax
    pushl %eax
    cmpl %edx, %ecx
    cmova %edx, %ecx
    testl %ecx, %ecx
    jz .Lsession_compare_prefix
.Lsession_compare_byte:
    movzbl (%esi), %eax
    cmpb $65, %al
    jb .Lsession_compare_right
    cmpb $90, %al
    ja .Lsession_compare_right
    orb $32, %al
.Lsession_compare_right:
    movzbl (%edi), %edx
    cmpb $65, %dl
    jb .Lsession_compare_order
    cmpb $90, %dl
    ja .Lsession_compare_order
    orb $32, %dl
.Lsession_compare_order:
    subl %edx, %eax
    jnz .Lsession_compare_done
    incl %esi
    incl %edi
    decl %ecx
    jnz .Lsession_compare_byte
.Lsession_compare_prefix:
    movl (%esp), %eax
.Lsession_compare_done:
    addl $4, %esp
    popl %edi
    popl %esi
    ret

.Lsession_bad_arguments:
    session_output invalid, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_no_storage:
    session_output storage, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_stack_full:
    session_output full, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_stack_empty:
    session_output empty, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_path_missing:
    session_output path_missing, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_saved_missing:
    session_output saved_missing, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_file_missing:
    session_output file_missing, boot_terminal_pipeline_diagnostic
    jmp .Lsession_handled
.Lsession_sort_source_missing:
    session_output sort_source, boot_terminal_pipeline_diagnostic
.Lsession_handled:
    movl $1, %eax
.Lsession_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lsession_word_pushd: .asciz "pushd"
.Lsession_word_popd: .asciz "popd"
.Lsession_word_hostname: .asciz "hostname"
.Lsession_word_sort: .asciz "sort"
.Lsession_switch_reverse: .asciz "/r"
.Lsession_text_hostname: .ascii "ARCTICC-OS\n"
.Lsession_text_hostname_end:
.Lsession_text_invalid: .ascii "Invalid parameter.\n"
.Lsession_text_invalid_end:
.Lsession_text_storage: .ascii "The guest drive is unavailable.\n"
.Lsession_text_storage_end:
.Lsession_text_full: .ascii "The directory stack is full.\n"
.Lsession_text_full_end:
.Lsession_text_empty: .ascii "The directory stack is empty.\n"
.Lsession_text_empty_end:
.Lsession_text_path_missing: .ascii "The guest directory was not found.\n"
.Lsession_text_path_missing_end:
.Lsession_text_saved_missing: .ascii "The saved guest directory no longer exists.\n"
.Lsession_text_saved_missing_end:
.Lsession_text_file_missing: .ascii "The guest file was not found.\n"
.Lsession_text_file_missing_end:
.Lsession_text_sort_source: .ascii "SORT needs a guest text file or pipeline input.\n"
.Lsession_text_sort_source_end:

.balign 4
.Lsession_path_depth: .long 0
.Lsession_path_stack: .zero SESSION_PATH_COUNT * CMD_PATH_BYTES
.Lsession_sort_reverse: .long 0
.Lsession_sort_lines: .zero PIPE_LIMIT * 8
.Lsession_sort_target: .zero PIPE_LIMIT * 8
