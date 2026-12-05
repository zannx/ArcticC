.section .text
.code32

.set BATCH_MAX_DEPTH, 4
.set BATCH_MAX_STEPS, 512
.set BATCH_ARG_STAR, 10
.set BATCH_ARG_COUNT, 11
.set BATCH_PATH, 0
.set BATCH_INVOCATION, BATCH_PATH + FS_PATH_MAX + 8
.set BATCH_ARGUMENTS, BATCH_INVOCATION + 4 + FS_TEXT_MAX
.set BATCH_SCRIPT, BATCH_ARGUMENTS + BATCH_ARG_COUNT * 8
.set BATCH_LINE, BATCH_SCRIPT + 4 + FS_TEXT_MAX
.set BATCH_CURSOR, BATCH_LINE + 4 + FS_TEXT_MAX
.set BATCH_END, BATCH_CURSOR + 4
.set BATCH_SILENT, BATCH_END + 4
.set BATCH_TARGET, BATCH_SILENT + 4
.set BATCH_TARGET_LENGTH, BATCH_TARGET + 4
.set BATCH_SHIFT_CURSOR, BATCH_TARGET_LENGTH + 4
.set BATCH_LOOKUP_TOKEN, BATCH_SHIFT_CURSOR + 4
.set BATCH_LOOKUP_LENGTH, BATCH_LOOKUP_TOKEN + 4
.set BATCH_FRAME_BYTES, BATCH_LOOKUP_LENGTH + 4

.set BATCH_DEPTH, BOOT_LOAD_ADDRESS + (.Lbatch_depth - multiboot_header)
.set BATCH_STEPS, BOOT_LOAD_ADDRESS + (.Lbatch_steps - multiboot_header)
.set BATCH_ECHO, BOOT_LOAD_ADDRESS + (.Lbatch_echo - multiboot_header)
.set BATCH_FRAMES, BOOT_LOAD_ADDRESS + (.Lbatch_frames - multiboot_header)

.globl boot_terminal_execute_batch

.macro batch_word word
    movl $(BOOT_LOAD_ADDRESS + (.Lbatch_word_\word - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro batch_message message
    movl $(BOOT_LOAD_ADDRESS + (.Lbatch_\message - multiboot_header)), %esi
    movl $(.Lbatch_\message\()_end - .Lbatch_\message), %ecx
    call boot_terminal_pipeline_diagnostic
.endm

.macro batch_select_frame
    imull $BATCH_FRAME_BYTES, %eax
    leal BATCH_FRAMES(%eax), %ebp
.ifdef ARCTICC_BOOT_JOBS
    cmpl $0, BATCH_JOB_ACTIVE
    je 1f
    leal BATCH_JOB_FRAMES(%eax), %ebp
1:
.endif
.endm

.ifdef ARCTICC_BOOT_JOBS
.globl boot_terminal_batch_resume_job
boot_terminal_batch_resume_job:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $BATCH_JOB_FRAMES, %ebp
    jmp .Lbatch_next
.endif

# EAX full invocation text; ESI/ECX first lexed word. Return 0 for an unknown
# command, 1 for a handled batch invocation, or 2 for a shell EXIT.
boot_terminal_execute_batch:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    batch_word shift
    jnz .Lbatch_shift
    batch_word call
    jz .Lbatch_check_extension
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbatch_bad_invocation
    call .Lbatch_has_extension
    jnz .Lbatch_bad_invocation
    jmp .Lbatch_prepare
.Lbatch_check_extension:
    call .Lbatch_has_extension
    jnz .Lbatch_unknown
.Lbatch_prepare:
    movl BATCH_DEPTH, %eax
    cmpl $BATCH_MAX_DEPTH, %eax
    jae .Lbatch_abort_depth
    batch_select_frame
    movl $0, BATCH_SHIFT_CURSOR(%ebp)
    pushl %esi
    pushl %ecx
    leal BATCH_ARGUMENTS(%ebp), %edi
    movl $(BATCH_ARG_COUNT * 2), %ecx
    xorl %eax, %eax
    cld
    rep stosl
    movl %ebx, %esi
    movl (%esi), %ecx
    addl $4, %ecx
    leal BATCH_INVOCATION(%ebp), %edi
    rep movsb
    popl %ecx
    popl %esi

    pushl %esi
    pushl %ecx
    call .Lbatch_capture_argument
    movl %eax, BATCH_ARGUMENTS(%ebp)
    movl %ecx, BATCH_ARGUMENTS + 4(%ebp)
    popl %ecx
    popl %esi
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
    movl %esi, BATCH_LOOKUP_TOKEN(%ebp)
    movl %ecx, BATCH_LOOKUP_LENGTH(%ebp)
.else
    leal BATCH_PATH(%ebp), %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lbatch_bad_invocation
.endif

    movl $1, %edi
.Lbatch_argument_next:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lbatch_snapshot
    js .Lbatch_bad_invocation
    call .Lbatch_capture_argument
    cmpl $BATCH_ARG_STAR, %edi
    jne .Lbatch_argument_index
    movl %eax, BATCH_SHIFT_CURSOR(%ebp)
.Lbatch_argument_index:
    cmpl $BATCH_ARG_STAR, %edi
    jae .Lbatch_argument_star_length
    movl %eax, BATCH_ARGUMENTS(%ebp,%edi,8)
    movl %ecx, BATCH_ARGUMENTS + 4(%ebp,%edi,8)
    cmpl $1, %edi
    jne .Lbatch_argument_star_length
    movl %eax, BATCH_ARGUMENTS + BATCH_ARG_STAR * 8(%ebp)
.Lbatch_argument_star_length:
    addl %ecx, %eax
    subl BATCH_ARGUMENTS + BATCH_ARG_STAR * 8(%ebp), %eax
    movl %eax, BATCH_ARGUMENTS + BATCH_ARG_STAR * 8 + 4(%ebp)
    incl %edi
    jmp .Lbatch_argument_next

.Lbatch_shift:
    movl BATCH_DEPTH, %eax
.ifdef ARCTICC_BOOT_INVOCATION
    cmpl INVOCATION_BATCH_FLOOR, %eax
    jbe .Lbatch_shift_no_script
.else
    testl %eax, %eax
    jz .Lbatch_shift_no_script
.endif
    decl %eax
    batch_select_frame
    xorl %ebx, %ebx
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lbatch_shift_slots
    js .Lbatch_shift_bad_option
    cmpl $2, %ecx
    jne .Lbatch_shift_bad_option
    cmpb $47, (%esi)
    jne .Lbatch_shift_bad_option
    movzbl 1(%esi), %ebx
    subl $48, %ebx
    cmpl $8, %ebx
    ja .Lbatch_shift_bad_option
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lbatch_shift_bad_option
.Lbatch_shift_slots:
    # Move the numbered views only. The original invocation still backs %*.
    leal BATCH_ARGUMENTS(%ebp,%ebx,8), %edi
    leal 8(%edi), %esi
    movl $9, %ecx
    subl %ebx, %ecx
    addl %ecx, %ecx
    cld
    rep movsl
    movl $0, (%edi)
    movl $0, 4(%edi)
    movl BATCH_SHIFT_CURSOR(%ebp), %eax
    testl %eax, %eax
    jz .Lbatch_handled

    movl %eax, CMD_ARGS
    movl BATCH_ARGUMENTS + BATCH_ARG_STAR * 8(%ebp), %eax
    addl BATCH_ARGUMENTS + BATCH_ARG_STAR * 8 + 4(%ebp), %eax
    movl %eax, CMD_END
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbatch_shift_exhausted
    movl CMD_ARGS, %eax
    movl %eax, BATCH_SHIFT_CURSOR(%ebp)
    leal BATCH_INVOCATION(%ebp), %ebx
    call .Lbatch_capture_argument
    movl %eax, (%edi)
    movl %ecx, 4(%edi)
    jmp .Lbatch_handled
.Lbatch_shift_exhausted:
    movl $0, BATCH_SHIFT_CURSOR(%ebp)
    jmp .Lbatch_handled
.Lbatch_shift_no_script:
    batch_message shift_outside
    jmp .Lbatch_handled
.Lbatch_shift_bad_option:
    batch_message shift_invalid
    jmp .Lbatch_handled

.Lbatch_snapshot:
    # Copy the validated catalog text without allocating a guest heap string.
    # Commands may modify this file or any other catalog record mid-script.
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
    movl BATCH_LOOKUP_TOKEN(%ebp), %esi
    movl BATCH_LOOKUP_LENGTH(%ebp), %ecx
    leal BATCH_PATH(%ebp), %eax
    call boot_terminal_find_batch_path
.else
    call .Lfs_open
    testl %eax, %eax
    jz .Lbatch_unavailable
    leal BATCH_PATH + 4(%ebp), %esi
    movl BATCH_PATH(%ebp), %ecx
    call .Lfs_find
.endif
    testl %eax, %eax
    jz .Lbatch_unavailable
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lbatch_unavailable
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    movl %ecx, BATCH_SCRIPT(%ebp)
    leal FS_RECORD_TEXT(%eax), %esi
    leal BATCH_SCRIPT + 4(%ebp), %edi
    cld
    rep movsb
    movl %edi, BATCH_END(%ebp)
    call .Lbatch_start_of_script
    movl %esi, BATCH_CURSOR(%ebp)
    cmpl $0, BATCH_DEPTH
    jne .Lbatch_begin
    movl $1, BATCH_ECHO
.ifdef ARCTICC_BOOT_BATCH_CONTROL
    cmpl $0, BATCH_CONTROL_DEPTH
    jne .Lbatch_begin
.endif
    movl $BATCH_MAX_STEPS, BATCH_STEPS
.Lbatch_begin:
    incl BATCH_DEPTH

.Lbatch_next:
.ifdef ARCTICC_BOOT_MANAGEMENT
    call boot_terminal_take_pending_break
    testl %eax, %eax
    jnz .Lbatch_abort_interrupted
.endif
.ifdef ARCTICC_BOOT_JOBS
    cmpl $0, BATCH_JOB_ACTIVE
    je .Lbatch_job_ready
    cmpl $1, BATCH_DEPTH
    jne .Lbatch_job_ready
    cmpl $0, BATCH_JOB_QUANTUM
    je .Lbatch_handled             # Leave the frame alive for the next poll.
    decl BATCH_JOB_QUANTUM
.Lbatch_job_ready:
.endif
    movl BATCH_CURSOR(%ebp), %esi
    movl BATCH_END(%ebp), %edx
    cmpl %edx, %esi
    jae .Lbatch_finish
    cmpl $0, BATCH_STEPS
    jl .Lbatch_finish
    je .Lbatch_abort_steps
.ifdef ARCTICC_BOOT_MANAGEMENT
    call boot_terminal_poll_batch_break
    testl %eax, %eax
    jnz .Lbatch_abort_interrupted
    movl BATCH_CURSOR(%ebp), %esi
    movl BATCH_END(%ebp), %edx
.endif
    decl BATCH_STEPS
    call .Lbatch_read_line
    movl %eax, BATCH_CURSOR(%ebp)
    call .Lbatch_trim_start
    testl %ecx, %ecx
    jz .Lbatch_next
    movl $0, BATCH_SILENT(%ebp)
    cmpb $64, (%esi)                 # @ suppresses the current line's echo.
    jne .Lbatch_ignore_label
    movl $1, BATCH_SILENT(%ebp)
    incl %esi
    decl %ecx
    call .Lbatch_trim_start
    testl %ecx, %ecx
    jz .Lbatch_next
.Lbatch_ignore_label:
    cmpb $58, (%esi)
    je .Lbatch_next

    call .Lbatch_expand
    testl %eax, %eax
    jz .Lbatch_expansion_error
    leal BATCH_LINE + 4(%ebp), %eax
    movl %eax, CMD_ARGS
    addl BATCH_LINE(%ebp), %eax
    movl %eax, CMD_END
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lbatch_next
    js .Lbatch_run_line
    batch_word rem
    jnz .Lbatch_next
    batch_word echo
    jnz .Lbatch_check_echo_toggle
    batch_word goto
    jnz .Lbatch_goto
    batch_word exit
    jnz .Lbatch_check_exit_local

.Lbatch_run_line:
    call .Lbatch_echo_line
    leal BATCH_LINE(%ebp), %eax
.ifdef ARCTICC_BOOT_ENVIRONMENT
    call boot_terminal_execute_pipeline
.else
    call boot_terminal_execute
.endif
    testl %eax, %eax
    jz .Lbatch_next
    movl $2, %eax
    jmp .Lbatch_leave

.Lbatch_check_echo_toggle:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbatch_run_line
    xorl %ebx, %ebx
    batch_word off
    jnz .Lbatch_echo_toggle_end
    batch_word on
    jz .Lbatch_run_line
    incl %ebx
.Lbatch_echo_toggle_end:
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lbatch_run_line
    call .Lbatch_echo_line
    movl %ebx, BATCH_ECHO
    jmp .Lbatch_next

.Lbatch_check_exit_local:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbatch_run_line
    batch_word local
    jz .Lbatch_run_line
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lbatch_exit_local
    js .Lbatch_statement_error
    call .Lbatch_signed_decimal
    testl %eax, %eax
    jz .Lbatch_statement_error
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lbatch_statement_error
.Lbatch_exit_local:
    call .Lbatch_echo_line
    jmp .Lbatch_finish

.Lbatch_goto:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbatch_statement_error
    testl %ecx, %ecx
    jz .Lbatch_statement_error
    xorl %ebx, %ebx
    cmpb $58, (%esi)
    jne .Lbatch_goto_target
    incl %ebx
    incl %esi
    decl %ecx
    jz .Lbatch_statement_error
.Lbatch_goto_target:
    movl %esi, BATCH_TARGET(%ebp)
    movl %ecx, BATCH_TARGET_LENGTH(%ebp)
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lbatch_statement_error
    call .Lbatch_echo_line
    testl %ebx, %ebx
    jz .Lbatch_goto_search
    movl BATCH_TARGET(%ebp), %esi
    movl BATCH_TARGET_LENGTH(%ebp), %ecx
    batch_word eof
    jnz .Lbatch_finish
.Lbatch_goto_search:
    call .Lbatch_start_of_script
    movl %esi, %ebx
.Lbatch_label_next:
    movl %ebx, %esi
    movl BATCH_END(%ebp), %edx
    cmpl %edx, %esi
    jae .Lbatch_label_missing
    call .Lbatch_read_line
    movl %eax, %ebx
    call .Lbatch_trim_start
    testl %ecx, %ecx
    jz .Lbatch_label_next
    cmpb $58, (%esi)
    jne .Lbatch_label_next
    incl %esi
    decl %ecx
    testl %ecx, %ecx
    jz .Lbatch_label_next
    leal (%esi,%ecx), %eax
    movl %esi, CMD_ARGS
    movl %eax, CMD_END
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbatch_label_next
    cmpl BATCH_TARGET_LENGTH(%ebp), %ecx
    jne .Lbatch_label_next
    movl BATCH_TARGET(%ebp), %edi
    call .Lbatch_same_label
    jnz .Lbatch_label_next
    movl %ebx, BATCH_CURSOR(%ebp)
    jmp .Lbatch_next

.Lbatch_echo_line:
    cmpl $0, BATCH_ECHO
    je .Lbatch_echo_done
    cmpl $0, BATCH_SILENT(%ebp)
    jne .Lbatch_echo_done
    leal BATCH_LINE + 4(%ebp), %esi
    movl BATCH_LINE(%ebp), %ecx
    call boot_terminal_write
    call boot_terminal_newline
.Lbatch_echo_done:
    ret

.Lbatch_label_missing:
    batch_message label_error
    jmp .Lbatch_abort
.Lbatch_expansion_error:
    batch_message line_error
    jmp .Lbatch_abort
.Lbatch_statement_error:
    batch_message args_error
    jmp .Lbatch_abort
.Lbatch_abort_steps:
    movl $-1, BATCH_STEPS
    batch_message step_error
.Lbatch_abort:
.ifdef ARCTICC_BOOT_JOBS
    cmpl $0, BATCH_JOB_ACTIVE
    je .Lbatch_finish
    movl $1, BATCH_JOB_FAILED
.endif
.Lbatch_finish:
    movl $1, %eax
.Lbatch_leave:
.ifdef ARCTICC_BOOT_ENVIRONMENT
    pushl %eax
    call boot_terminal_environment_unwind
    popl %eax
.endif
    decl BATCH_DEPTH
    jmp .Lbatch_return
.ifdef ARCTICC_BOOT_MANAGEMENT
.Lbatch_abort_interrupted:
    movl $-1, BATCH_STEPS
.ifdef ARCTICC_BOOT_JOBS
    cmpl $0, BATCH_JOB_ACTIVE
    je .Lbatch_interrupt_report
    movl $1, BATCH_JOB_INTERRUPTED
.Lbatch_interrupt_report:
.endif
    batch_message interrupted
    jmp .Lbatch_finish
.endif
.Lbatch_bad_invocation:
    batch_message invocation_error
    jmp .Lbatch_handled
.Lbatch_unavailable:
    batch_message file_error
    jmp .Lbatch_handled
.Lbatch_abort_depth:
    batch_message depth_error
.Lbatch_handled:
    movl $1, %eax
    jmp .Lbatch_return
.Lbatch_unknown:
    xorl %eax, %eax
.Lbatch_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Return ZF set for an explicit, ASCII case-insensitive .bat suffix.
.Lbatch_has_extension:
    cmpl $4, %ecx
    jb .Lbatch_extension_missing
    movl -4(%esi,%ecx), %eax
    orl $0x20202000, %eax
    cmpl $0x7461622e, %eax
    ret
.Lbatch_extension_missing:
    cmpl $4, %ecx
    ret

# Turn an argument view into a pointer into this invocation copy. Preserve
# the surrounding quotes so substitutions remain a single shell argument.
.Lbatch_capture_argument:
    movl %esi, %eax
    leal 4(%ebx), %edx
    cmpl %edx, %eax
    jbe .Lbatch_capture_offset
    cmpb $34, -1(%eax)
    jne .Lbatch_capture_offset
    decl %eax
    addl $2, %ecx
.Lbatch_capture_offset:
    subl %ebx, %eax
    leal BATCH_INVOCATION(%ebp,%eax), %eax
    ret

.Lbatch_start_of_script:
    leal BATCH_SCRIPT + 4(%ebp), %esi
    cmpl $3, BATCH_SCRIPT(%ebp)
    jb .Lbatch_script_start_done
    cmpw $0xbbef, (%esi)
    jne .Lbatch_script_start_done
    cmpb $0xbf, 2(%esi)
    jne .Lbatch_script_start_done
    addl $3, %esi
.Lbatch_script_start_done:
    ret

# Read ESI..EDX, returning ECX line bytes and EAX next start. Preserve ESI.
.Lbatch_read_line:
    movl %esi, %eax
.Lbatch_scan_line:
    cmpl %edx, %eax
    jae .Lbatch_line_end
    cmpb $10, (%eax)
    je .Lbatch_line_end
    incl %eax
    jmp .Lbatch_scan_line
.Lbatch_line_end:
    movl %eax, %ecx
    subl %esi, %ecx
    jz .Lbatch_line_next
    cmpb $13, -1(%eax)
    jne .Lbatch_line_next
    decl %ecx
.Lbatch_line_next:
    cmpl %edx, %eax
    jae .Lbatch_line_return
    incl %eax
.Lbatch_line_return:
    ret

.Lbatch_trim_start:
    testl %ecx, %ecx
    jz .Lbatch_trim_done
    cmpb $32, (%esi)
    je .Lbatch_trim_advance
    cmpb $9, (%esi)
    jne .Lbatch_trim_done
.Lbatch_trim_advance:
    incl %esi
    decl %ecx
    jmp .Lbatch_trim_start
.Lbatch_trim_done:
    ret

# Expand %0..%9, %* and %% into this frame's one bounded BOOT_TEXT line.
.Lbatch_expand:
    cld
    leal (%esi,%ecx), %ebx
    leal BATCH_LINE + 4(%ebp), %edi
.Lbatch_expand_next:
    cmpl %ebx, %esi
    jae .Lbatch_expand_done
    movzbl (%esi), %eax
    incl %esi
    cmpb $37, %al
    jne .Lbatch_expand_byte
    cmpl %ebx, %esi
    jae .Lbatch_expand_byte
    movzbl (%esi), %edx
    cmpb $37, %dl
    je .Lbatch_expand_percent
    cmpb $42, %dl
    je .Lbatch_expand_star
    subl $48, %edx
    cmpl $9, %edx
    jbe .Lbatch_expand_argument
.ifdef ARCTICC_BOOT_ENVIRONMENT
    movl %ebx, %edx
    call boot_terminal_environment_scan
    testl %eax, %eax
    jz .Lbatch_expand_literal_percent
    movl %eax, %edx
    leal (%edi,%ecx), %eax
    subl %ebp, %eax
    cmpl $(BATCH_LINE + 4 + FS_TEXT_MAX), %eax
    ja .Lbatch_expand_overflow
    rep movsb
    movl %edx, %esi
    jmp .Lbatch_expand_next
.Lbatch_expand_literal_percent:
    movl $37, %eax
.endif
    jmp .Lbatch_expand_byte
.Lbatch_expand_percent:
    incl %esi
    jmp .Lbatch_expand_byte
.Lbatch_expand_star:
    movl $BATCH_ARG_STAR, %edx
.Lbatch_expand_argument:
    incl %esi
    movl BATCH_ARGUMENTS + 4(%ebp,%edx,8), %ecx
    testl %ecx, %ecx
    jz .Lbatch_expand_next
    leal (%edi,%ecx), %eax
    subl %ebp, %eax
    cmpl $(BATCH_LINE + 4 + FS_TEXT_MAX), %eax
    ja .Lbatch_expand_overflow
    pushl %esi
    movl BATCH_ARGUMENTS(%ebp,%edx,8), %esi
    rep movsb
    popl %esi
    jmp .Lbatch_expand_next
.Lbatch_expand_byte:
    leal BATCH_LINE + 4 + FS_TEXT_MAX(%ebp), %edx
    cmpl %edx, %edi
    jae .Lbatch_expand_overflow
    stosb
    jmp .Lbatch_expand_next
.Lbatch_expand_done:
    leal BATCH_LINE + 4(%ebp), %eax
    subl %eax, %edi
    movl %edi, BATCH_LINE(%ebp)
    movl $1, %eax
    ret
.Lbatch_expand_overflow:
    xorl %eax, %eax
    ret

# EXIT /B can carry a signed decimal result, but the terminal has no status variable.
.Lbatch_signed_decimal:
    testl %ecx, %ecx
    jz .Lbatch_decimal_bad
    cmpb $45, (%esi)
    je .Lbatch_decimal_sign
    cmpb $43, (%esi)
    jne .Lbatch_decimal_digit
.Lbatch_decimal_sign:
    incl %esi
    decl %ecx
    jz .Lbatch_decimal_bad
.Lbatch_decimal_digit:
    movzbl (%esi), %eax
    subl $48, %eax
    cmpl $9, %eax
    ja .Lbatch_decimal_bad
    incl %esi
    decl %ecx
    jnz .Lbatch_decimal_digit
    movl $1, %eax
    ret
.Lbatch_decimal_bad:
    xorl %eax, %eax
    ret

# Compare one label with an equally long target, folding ASCII letters only.
.Lbatch_same_label:
    movb (%esi), %al
    cmpb $65, %al
    jb .Lbatch_label_target_byte
    cmpb $90, %al
    ja .Lbatch_label_target_byte
    orb $32, %al
.Lbatch_label_target_byte:
    movb (%edi), %dl
    cmpb $65, %dl
    jb .Lbatch_label_compare
    cmpb $90, %dl
    ja .Lbatch_label_compare
    orb $32, %dl
.Lbatch_label_compare:
    cmpb %al, %dl
    jne .Lbatch_label_compare_done
    incl %esi
    incl %edi
    decl %ecx
    jnz .Lbatch_same_label
.Lbatch_label_compare_done:
    ret

.Lbatch_word_call: .asciz "call"
.Lbatch_word_shift: .asciz "shift"
.Lbatch_word_echo: .asciz "echo"
.Lbatch_word_rem: .asciz "rem"
.Lbatch_word_off: .asciz "off"
.Lbatch_word_on: .asciz "on"
.Lbatch_word_goto: .asciz "goto"
.Lbatch_word_eof: .asciz "eof"
.Lbatch_word_exit: .asciz "exit"
.Lbatch_word_local: .asciz "/b"
.Lbatch_args_error: .ascii "Invalid batch statement.\n"
.Lbatch_args_error_end:
.Lbatch_invocation_error: .ascii "Specify a guest .bat path and valid arguments.\n"
.Lbatch_invocation_error_end:
.Lbatch_file_error: .ascii "Batch file not found or unavailable.\n"
.Lbatch_file_error_end:
.Lbatch_depth_error: .ascii "Batch nesting limit reached.\n"
.Lbatch_depth_error_end:
.Lbatch_step_error: .ascii "Batch execution step limit reached.\n"
.Lbatch_step_error_end:
.Lbatch_line_error: .ascii "Expanded batch line is too long.\n"
.Lbatch_line_error_end:
.Lbatch_label_error: .ascii "Batch label not found.\n"
.Lbatch_label_error_end:
.Lbatch_shift_outside: .ascii "SHIFT requires a running batch script.\n"
.Lbatch_shift_outside_end:
.Lbatch_shift_invalid: .ascii "Use SHIFT or SHIFT /n with n from 0 to 8.\n"
.Lbatch_shift_invalid_end:
.ifdef ARCTICC_BOOT_MANAGEMENT
.Lbatch_interrupted: .ascii "Batch interrupted by Ctrl+C.\n"
.Lbatch_interrupted_end:
.endif

.balign 4
.Lbatch_depth: .long 0
.Lbatch_steps: .long 0
.Lbatch_echo: .long 1
.Lbatch_frames: .zero BATCH_FRAME_BYTES * BATCH_MAX_DEPTH
