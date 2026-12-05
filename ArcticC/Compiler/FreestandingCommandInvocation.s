.section .text
.code32

.set INVOCATION_MAX_DEPTH, 4
.set INVOCATION_CWD, 0
.set INVOCATION_ENV, INVOCATION_CWD + CMD_PATH_BYTES
.set INVOCATION_SCOPES, INVOCATION_ENV + ENV_TABLE_SIZE
.set INVOCATION_PRIOR_FLOOR, INVOCATION_SCOPES + 4
.set INVOCATION_PRIOR_BATCH_FLOOR, INVOCATION_PRIOR_FLOOR + 4
.set INVOCATION_PATH_COUNT, INVOCATION_PRIOR_BATCH_FLOOR + 4
.set INVOCATION_PATHS, INVOCATION_PATH_COUNT + 4
.ifdef ARCTICC_BOOT_SESSION
.set INVOCATION_PATH_BYTES, SESSION_PATH_COUNT * CMD_PATH_BYTES
.else
.set INVOCATION_PATH_BYTES, 0
.endif
.set INVOCATION_LINE, INVOCATION_PATHS + INVOCATION_PATH_BYTES
.set INVOCATION_LOOKUP, INVOCATION_LINE + 4 + FS_TEXT_MAX
.set INVOCATION_FRAME_BYTES, INVOCATION_LOOKUP + CMD_PATH_BYTES

.set INVOCATION_DEPTH, BOOT_LOAD_ADDRESS + (.Linvocation_depth - multiboot_header)
.set INVOCATION_EVALUATING, BOOT_LOAD_ADDRESS + (.Linvocation_evaluating - multiboot_header)
.set INVOCATION_SCOPE_FLOOR, BOOT_LOAD_ADDRESS + (.Linvocation_scope_floor - multiboot_header)
.set INVOCATION_BATCH_FLOOR, BOOT_LOAD_ADDRESS + (.Linvocation_batch_floor - multiboot_header)
.set INVOCATION_FRAMES, BOOT_LOAD_ADDRESS + (.Linvocation_frames - multiboot_header)

.globl boot_terminal_execute_invocation
.globl boot_terminal_invocation_complete

.macro invocation_word name
    movl $(BOOT_LOAD_ADDRESS + (.Linvocation_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro invocation_error name
    movl $(BOOT_LOAD_ADDRESS + (.Linvocation_msg_\name - multiboot_header)), %esi
    movl $(.Linvocation_msg_\name\()_end - .Linvocation_msg_\name), %ecx
    call boot_terminal_pipeline_diagnostic
.endm

# CMD creates a child interpreter in the same terminal. /C executes one
# command synchronously; /K leaves the child active for later interactive input.
boot_terminal_execute_invocation:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    invocation_word cmd
    jz .Linvocation_unknown
    movl $1, %ebx                  # Interactive child when no switch is given.
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Linvocation_mode
    js .Linvocation_usage
    invocation_word keep
    jnz .Linvocation_mode
    invocation_word close
    jz .Linvocation_usage
    xorl %ebx, %ebx
.Linvocation_mode:
    cmpl $INVOCATION_MAX_DEPTH, INVOCATION_DEPTH
    jae .Linvocation_too_deep
    testl %ebx, %ebx
    jz .Linvocation_prepare
    cmpl $0, BATCH_DEPTH
    jne .Linvocation_not_interactive
.ifdef ARCTICC_BOOT_BATCH_CONTROL
    cmpl $0, BATCH_CONTROL_DEPTH
    jne .Linvocation_not_interactive
.endif
    cmpl $0, INVOCATION_EVALUATING
    jne .Linvocation_not_interactive
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Linvocation_not_interactive
.Linvocation_prepare:
    movl INVOCATION_DEPTH, %eax
    imull $INVOCATION_FRAME_BYTES, %eax
    leal INVOCATION_FRAMES(%eax), %ebp
    call .Linvocation_command
    cmpl $0, INVOCATION_LINE(%ebp)
    jne .Linvocation_open
    testl %ebx, %ebx
    jz .Linvocation_usage
.Linvocation_open:
    call .Linvocation_save
    incl INVOCATION_DEPTH
    cmpl $0, INVOCATION_LINE(%ebp)
    je .Linvocation_handled

    incl INVOCATION_EVALUATING
    leal INVOCATION_LINE(%ebp), %eax
    call boot_terminal_execute_pipeline
    decl INVOCATION_EVALUATING
    # EXIT requested by the child's command closes only that child.
    testl %eax, %eax
    jnz .Linvocation_close
    testl %ebx, %ebx
    jnz .Linvocation_handled
.Linvocation_close:
    call .Linvocation_restore
    jmp .Linvocation_handled
.Linvocation_usage:
    invocation_error usage
    jmp .Linvocation_handled
.Linvocation_too_deep:
    invocation_error depth
    jmp .Linvocation_handled
.Linvocation_not_interactive:
    invocation_error interactive
.Linvocation_handled:
    movl $1, %eax
    jmp .Linvocation_return
.Linvocation_unknown:
    xorl %eax, %eax
.Linvocation_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# The interactive shell calls this on its final return, once any script or
# selected command has propagated EXIT. The outermost terminal still closes.
boot_terminal_invocation_complete:
    testl %eax, %eax
    jz .Linvocation_complete_done
    cmpl $0, INVOCATION_DEPTH
    je .Linvocation_complete_done
    pushl %ebp
    pushl %esi
    pushl %edi
    movl INVOCATION_DEPTH, %eax
    decl %eax
    imull $INVOCATION_FRAME_BYTES, %eax
    leal INVOCATION_FRAMES(%eax), %ebp
    call .Linvocation_restore
    popl %edi
    popl %esi
    popl %ebp
    xorl %eax, %eax
.Linvocation_complete_done:
    ret

.Linvocation_save:
    movl ENV_SCOPE_COUNT, %eax
    movl %eax, INVOCATION_SCOPES(%ebp)
    xchgl %eax, INVOCATION_SCOPE_FLOOR
    movl %eax, INVOCATION_PRIOR_FLOOR(%ebp)
    movl BATCH_DEPTH, %eax
    xchgl %eax, INVOCATION_BATCH_FLOOR
    movl %eax, INVOCATION_PRIOR_BATCH_FLOOR(%ebp)
    leal INVOCATION_CWD(%ebp), %edi
    movl $CMD_CWD, %esi
    movl $(CMD_PATH_BYTES / 4), %ecx
    cld
    rep movsl
    movl $ENV_TABLE, %esi
    movl $(ENV_TABLE_SIZE / 4), %ecx
    rep movsl
.ifdef ARCTICC_BOOT_SESSION
    movl SESSION_PATH_DEPTH, %eax
    movl %eax, INVOCATION_PATH_COUNT(%ebp)
    leal INVOCATION_PATHS(%ebp), %edi
    movl $SESSION_PATH_STACK, %esi
    movl $(INVOCATION_PATH_BYTES / 4), %ecx
    rep movsl
.endif
    ret

.Linvocation_restore:
    decl INVOCATION_DEPTH
    movl INVOCATION_SCOPES(%ebp), %eax
    movl %eax, ENV_SCOPE_COUNT
    movl INVOCATION_PRIOR_FLOOR(%ebp), %eax
    movl %eax, INVOCATION_SCOPE_FLOOR
    movl INVOCATION_PRIOR_BATCH_FLOOR(%ebp), %eax
    movl %eax, INVOCATION_BATCH_FLOOR
    leal INVOCATION_CWD(%ebp), %esi
    movl $CMD_CWD, %edi
    movl $(CMD_PATH_BYTES / 4), %ecx
    cld
    rep movsl
    movl $ENV_TABLE, %edi
    movl $(ENV_TABLE_SIZE / 4), %ecx
    rep movsl
.ifdef ARCTICC_BOOT_SESSION
    movl INVOCATION_PATH_COUNT(%ebp), %eax
    movl %eax, SESSION_PATH_DEPTH
    leal INVOCATION_PATHS(%ebp), %esi
    movl $SESSION_PATH_STACK, %edi
    movl $(INVOCATION_PATH_BYTES / 4), %ecx
    rep movsl
.endif
    ret

# Copy the unparsed tail, with optional enclosing quotes for a command or
# pipeline. A quoted .bat token retains its quotes when it names a script.
.Linvocation_command:
    movl CMD_ARGS, %esi
    movl CMD_END, %edx
.Linvocation_skip_space:
    cmpl %edx, %esi
    jae .Linvocation_copy_command
    cmpb $32, (%esi)
    je .Linvocation_advance_space
    cmpb $9, (%esi)
    jne .Linvocation_trim_tail
.Linvocation_advance_space:
    incl %esi
    jmp .Linvocation_skip_space
.Linvocation_trim_tail:
    cmpl %esi, %edx
    jbe .Linvocation_copy_command
    cmpb $32, -1(%edx)
    je .Linvocation_trim_one
    cmpb $9, -1(%edx)
    jne .Linvocation_outer_quotes
.Linvocation_trim_one:
    decl %edx
    jmp .Linvocation_trim_tail
.Linvocation_outer_quotes:
    cmpb $34, (%esi)
    jne .Linvocation_copy_command
    leal 1(%esi), %eax
    cmpl %edx, %eax
    jae .Linvocation_copy_command
    cmpb $34, -1(%edx)
    jne .Linvocation_copy_command
    movl %eax, %edi
.Linvocation_first_quote:
    cmpb $34, (%edi)
    je .Linvocation_check_script_quote
    incl %edi
    jmp .Linvocation_first_quote
.Linvocation_check_script_quote:
    movl %edi, %ecx
    subl %eax, %ecx
    cmpl $4, %ecx
    jb .Linvocation_strip_quotes
    movl -4(%edi), %eax
    orl $0x20202000, %eax
    cmpl $0x7461622e, %eax
    jne .Linvocation_strip_quotes
    leal 1(%edi), %eax
    cmpl %edx, %eax
    jb .Linvocation_copy_command   # A separately quoted path and arguments.
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
    pushl %esi
    pushl %edx
    incl %esi
    leal INVOCATION_LOOKUP(%ebp), %eax
    call boot_terminal_find_batch_path
    popl %edx
    popl %esi
    testl %eax, %eax
    jnz .Linvocation_copy_command
.else
    jmp .Linvocation_copy_command
.endif
.Linvocation_strip_quotes:
    incl %esi
    decl %edx
.Linvocation_copy_command:
    movl %edx, %ecx
    subl %esi, %ecx
    movl %ecx, INVOCATION_LINE(%ebp)
    leal INVOCATION_LINE + 4(%ebp), %edi
    cld
    rep movsb
    ret

.Linvocation_word_cmd: .asciz "cmd"
.Linvocation_word_close: .asciz "/c"
.Linvocation_word_keep: .asciz "/k"
.Linvocation_msg_usage: .ascii "Use CMD /C command or CMD /K [command].\n"
.Linvocation_msg_usage_end:
.Linvocation_msg_depth: .ascii "Child shell nesting limit reached.\n"
.Linvocation_msg_depth_end:
.Linvocation_msg_interactive: .ascii "CMD /K requires an interactive command line.\n"
.Linvocation_msg_interactive_end:

.balign 4
.Linvocation_depth: .long 0
.Linvocation_evaluating: .long 0
.Linvocation_scope_floor: .long 0
.Linvocation_batch_floor: .long 0
.Linvocation_frames: .zero INVOCATION_FRAME_BYTES * INVOCATION_MAX_DEPTH
