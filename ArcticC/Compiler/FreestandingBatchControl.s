.section .text
.code32

.set CONTROL_MAX_DEPTH, 4
.set CONTROL_CURSOR, 0
.set CONTROL_END, 4
.set CONTROL_FLAGS, 8               # bit 0: NOT, bit 1: /I
.set CONTROL_TRUE, 12
.set CONTROL_FIRST, 16
.set CONTROL_FIRST_LENGTH, 20
.set CONTROL_BODY, 24
.set CONTROL_BODY_LENGTH, 28
.set CONTROL_LIST, 32
.set CONTROL_LIST_LENGTH, 36
.set CONTROL_VARIABLE, 40
.set CONTROL_NUMERIC, 44
.set CONTROL_CURRENT, 48
.set CONTROL_STEP, 52
.set CONTROL_LAST, 56
.set CONTROL_VALUE, 60
.set CONTROL_VALUE_LENGTH, 64
.set CONTROL_NUMBER_TEXT, 68       # 12 bytes for a signed decimal int
.set CONTROL_PATH, 80
.set CONTROL_COMMAND, CONTROL_PATH + FS_PATH_MAX + 8
.set CONTROL_FRAME_BYTES, CONTROL_COMMAND + 4 + FS_TEXT_MAX

.set BATCH_CONTROL_DEPTH, BOOT_LOAD_ADDRESS + (.Lcontrol_depth - multiboot_header)
.set CONTROL_FRAMES, BOOT_LOAD_ADDRESS + (.Lcontrol_frames - multiboot_header)

.globl boot_terminal_execute_control

.macro control_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lcontrol_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro control_message name
    movl $(BOOT_LOAD_ADDRESS + (.Lcontrol_msg_\name - multiboot_header)), %esi
    movl $(.Lcontrol_msg_\name\()_end - .Lcontrol_msg_\name), %ecx
    call boot_terminal_pipeline_diagnostic
.endm

# The single-command shell has consumed IF/FOR into ESI/ECX. Return 0 for
# unknown, 1 when handled, or 2 when the selected command closes the terminal.
boot_terminal_execute_control:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    xorl %ebx, %ebx
    control_word if
    jnz .Lcontrol_begin
    control_word for
    jz .Lcontrol_unknown
    incl %ebx
.Lcontrol_begin:
    movl BATCH_CONTROL_DEPTH, %eax
    cmpl $CONTROL_MAX_DEPTH, %eax
    jae .Lcontrol_depth_error
    testl %eax, %eax
    jnz .Lcontrol_frame
    cmpl $0, BATCH_DEPTH
    jne .Lcontrol_frame
    movl $BATCH_MAX_STEPS, BATCH_STEPS
.Lcontrol_frame:
    imull $CONTROL_FRAME_BYTES, %eax
    leal CONTROL_FRAMES(%eax), %ebp
    incl BATCH_CONTROL_DEPTH
    movl CMD_ARGS, %eax
    movl %eax, CONTROL_CURSOR(%ebp)
    movl CMD_END, %eax
    movl %eax, CONTROL_END(%ebp)
    movl $0, CONTROL_FLAGS(%ebp)
    testl %ebx, %ebx
    jnz .Lcontrol_for

.Lcontrol_if_option:
    movl CONTROL_CURSOR(%ebp), %ebx
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    testl %edx, %edx
    jnz .Lcontrol_if_compare
    control_word not
    jnz .Lcontrol_if_not
    control_word insensitive
    jnz .Lcontrol_if_insensitive
    control_word exist
    jnz .Lcontrol_if_exist
.ifdef ARCTICC_BOOT_ENVIRONMENT
    control_word defined
    jnz .Lcontrol_if_defined
.endif
    jmp .Lcontrol_if_compare
.Lcontrol_if_not:
    testl $1, CONTROL_FLAGS(%ebp)
    jnz .Lcontrol_invalid
    orl $1, CONTROL_FLAGS(%ebp)
    jmp .Lcontrol_if_option
.Lcontrol_if_insensitive:
    testl $2, CONTROL_FLAGS(%ebp)
    jnz .Lcontrol_invalid
    orl $2, CONTROL_FLAGS(%ebp)
    jmp .Lcontrol_if_option

.Lcontrol_if_exist:
    testl $2, CONTROL_FLAGS(%ebp)
    jnz .Lcontrol_invalid
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    leal CONTROL_PATH(%ebp), %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lcontrol_invalid
    leal CONTROL_PATH(%ebp), %eax
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_exists
    addl $8, %esp
    jmp .Lcontrol_if_condition

.ifdef ARCTICC_BOOT_ENVIRONMENT
.Lcontrol_if_defined:
    testl $2, CONTROL_FLAGS(%ebp)
    jnz .Lcontrol_invalid
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    testl %ecx, %ecx
    jz .Lcontrol_invalid
    call boot_terminal_environment_read
    jmp .Lcontrol_if_condition
.endif

.Lcontrol_if_compare:
    movl %ebx, CONTROL_CURSOR(%ebp)
    call .Lcontrol_trim
    movl CONTROL_END(%ebp), %edx
    cmpl %edx, %esi
    jae .Lcontrol_invalid
    cmpb $34, (%esi)
    je .Lcontrol_if_left_quote
    movl %esi, %eax
.Lcontrol_if_left_scan:
    cmpl %edx, %eax
    jae .Lcontrol_invalid
    movb (%eax), %cl
    cmpb $61, %cl
    je .Lcontrol_if_left_end
    cmpb $32, %cl
    je .Lcontrol_if_left_end
    cmpb $9, %cl
    je .Lcontrol_if_left_end
    cmpb $34, %cl
    je .Lcontrol_invalid
    incl %eax
    jmp .Lcontrol_if_left_scan
.Lcontrol_if_left_end:
    movl %eax, CONTROL_CURSOR(%ebp)
    movl %eax, %ecx
    subl %esi, %ecx
    jz .Lcontrol_invalid
    jmp .Lcontrol_if_left_saved
.Lcontrol_if_left_quote:
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
.Lcontrol_if_left_saved:
    movl %esi, CONTROL_FIRST(%ebp)
    movl %ecx, CONTROL_FIRST_LENGTH(%ebp)
    call .Lcontrol_trim
    movl CONTROL_END(%ebp), %eax
    subl %esi, %eax
    cmpl $2, %eax
    jb .Lcontrol_invalid
    cmpw $0x3d3d, (%esi)
    jne .Lcontrol_invalid
    addl $2, %esi
    movl %esi, CONTROL_CURSOR(%ebp)
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    xorl %eax, %eax
    cmpl CONTROL_FIRST_LENGTH(%ebp), %ecx
    jne .Lcontrol_if_condition
    movl CONTROL_FIRST(%ebp), %edi
    call .Lcontrol_compare
.Lcontrol_if_condition:
    movl CONTROL_FLAGS(%ebp), %ecx
    andl $1, %ecx
    xorl %ecx, %eax
    movl %eax, CONTROL_TRUE(%ebp)
    call .Lcontrol_trim
    cmpl CONTROL_END(%ebp), %esi
    jae .Lcontrol_invalid
    cmpb $40, (%esi)
    je .Lcontrol_if_group
    cmpl $0, CONTROL_TRUE(%ebp)
    je .Lcontrol_finish
    movl CONTROL_END(%ebp), %ecx
    subl %esi, %ecx
    jmp .Lcontrol_if_run
.Lcontrol_if_group:
    call .Lcontrol_group
    testl %eax, %eax
    jz .Lcontrol_invalid
    movl %esi, CONTROL_BODY(%ebp)
    movl %ecx, CONTROL_BODY_LENGTH(%ebp)
    call .Lcontrol_argument
    testl %eax, %eax
    jz .Lcontrol_if_first
    js .Lcontrol_invalid
    control_word else
    jz .Lcontrol_invalid
    call .Lcontrol_group
    testl %eax, %eax
    jz .Lcontrol_invalid
    movl %esi, %ebx
    pushl %ecx
    call .Lcontrol_trim
    cmpl CONTROL_END(%ebp), %esi
    popl %ecx
    jne .Lcontrol_invalid
    cmpl $0, CONTROL_TRUE(%ebp)
    jne .Lcontrol_if_first
    movl %ebx, %esi
    jmp .Lcontrol_if_run
.Lcontrol_if_first:
    cmpl $0, CONTROL_TRUE(%ebp)
    je .Lcontrol_finish
    movl CONTROL_BODY(%ebp), %esi
    movl CONTROL_BODY_LENGTH(%ebp), %ecx
.Lcontrol_if_run:
    movl %ecx, CONTROL_COMMAND(%ebp)
    leal CONTROL_COMMAND + 4(%ebp), %edi
    cld
    rep movsb
    call .Lcontrol_dispatch
    jmp .Lcontrol_dispatch_result

.Lcontrol_for:
    movl $0, CONTROL_NUMERIC(%ebp)
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    control_word numeric
    jz .Lcontrol_for_variable
    movl $1, CONTROL_NUMERIC(%ebp)
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
.Lcontrol_for_variable:
    cmpl $3, %ecx
    jne .Lcontrol_for_variable_single
    cmpb $37, (%esi)
    jne .Lcontrol_invalid
    incl %esi
    decl %ecx
.Lcontrol_for_variable_single:
    cmpl $2, %ecx
    jne .Lcontrol_invalid
    cmpb $37, (%esi)
    jne .Lcontrol_invalid
    movzbl 1(%esi), %eax
    movl %eax, CONTROL_VARIABLE(%ebp)
    orl $32, %eax
    subl $97, %eax
    cmpl $25, %eax
    ja .Lcontrol_invalid
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    control_word in
    jz .Lcontrol_invalid
    call .Lcontrol_group
    testl %eax, %eax
    jz .Lcontrol_invalid
    movl %esi, CONTROL_LIST(%ebp)
    movl %ecx, CONTROL_LIST_LENGTH(%ebp)
    call .Lcontrol_argument
    cmpl $1, %eax
    jne .Lcontrol_invalid
    control_word do
    jz .Lcontrol_invalid
    call .Lcontrol_trim
    movl CONTROL_END(%ebp), %ecx
    subl %esi, %ecx
    jz .Lcontrol_invalid
    cmpb $40, (%esi)
    jne .Lcontrol_for_save_body
    call .Lcontrol_group
    testl %eax, %eax
    jz .Lcontrol_invalid
    movl %esi, %ebx
    pushl %ecx
    call .Lcontrol_trim
    cmpl CONTROL_END(%ebp), %esi
    popl %ecx
    jne .Lcontrol_invalid
    movl %ebx, %esi
.Lcontrol_for_save_body:
    movl %esi, CONTROL_BODY(%ebp)
    movl %ecx, CONTROL_BODY_LENGTH(%ebp)
    movl CONTROL_LIST(%ebp), %eax
    movl %eax, CONTROL_CURSOR(%ebp)
    addl CONTROL_LIST_LENGTH(%ebp), %eax
    movl %eax, CONTROL_END(%ebp)
    cmpl $0, CONTROL_NUMERIC(%ebp)
    jne .Lcontrol_for_range

.Lcontrol_for_item:
    call .Lcontrol_argument
    testl %eax, %eax
    jz .Lcontrol_finish
    js .Lcontrol_invalid
    testl %edx, %edx
    jz .Lcontrol_for_value
    decl %esi
    addl $2, %ecx
.Lcontrol_for_value:
    movl %esi, CONTROL_VALUE(%ebp)
    movl %ecx, CONTROL_VALUE_LENGTH(%ebp)
    call .Lcontrol_expand_for
    testl %eax, %eax
    jz .Lcontrol_expansion_error
    call .Lcontrol_dispatch
    testl %eax, %eax
    jnz .Lcontrol_dispatch_result
    cmpl $0, CONTROL_NUMERIC(%ebp)
    je .Lcontrol_for_item
    movl CONTROL_STEP(%ebp), %eax
    addl %eax, CONTROL_CURRENT(%ebp)
    jno .Lcontrol_for_number
    jmp .Lcontrol_finish

.Lcontrol_for_range:
    call .Lcontrol_integer
    jc .Lcontrol_invalid
    movl %eax, CONTROL_CURRENT(%ebp)
    call .Lcontrol_comma
    testl %eax, %eax
    jz .Lcontrol_invalid
    call .Lcontrol_integer
    jc .Lcontrol_invalid
    testl %eax, %eax
    jz .Lcontrol_invalid
    movl %eax, CONTROL_STEP(%ebp)
    call .Lcontrol_comma
    testl %eax, %eax
    jz .Lcontrol_invalid
    call .Lcontrol_integer
    jc .Lcontrol_invalid
    movl %eax, CONTROL_LAST(%ebp)
    call .Lcontrol_trim
    cmpl CONTROL_END(%ebp), %esi
    jne .Lcontrol_invalid
.Lcontrol_for_number:
    movl CONTROL_CURRENT(%ebp), %eax
    cmpl $0, CONTROL_STEP(%ebp)
    jl .Lcontrol_for_descending
    cmpl CONTROL_LAST(%ebp), %eax
    jg .Lcontrol_finish
    jmp .Lcontrol_for_format
.Lcontrol_for_descending:
    cmpl CONTROL_LAST(%ebp), %eax
    jl .Lcontrol_finish
.Lcontrol_for_format:
    call .Lcontrol_decimal
    jmp .Lcontrol_for_value

.Lcontrol_dispatch_result:
    cmpl $1, %eax
    jne .Lcontrol_finish
    decl BATCH_CONTROL_DEPTH
    movl $2, %eax
    jmp .Lcontrol_return
.Lcontrol_invalid:
    control_message invalid
    jmp .Lcontrol_finish
.Lcontrol_expansion_error:
    control_message oversized
.Lcontrol_finish:
    decl BATCH_CONTROL_DEPTH
    jmp .Lcontrol_handled
.Lcontrol_depth_error:
    control_message nesting
.Lcontrol_handled:
    movl $1, %eax
    jmp .Lcontrol_return
.Lcontrol_unknown:
    xorl %eax, %eax
.Lcontrol_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# One shared budget covers batch lines and dispatched IF/FOR commands.
.Lcontrol_dispatch:
    cmpl $0, BATCH_STEPS
    jl .Lcontrol_dispatch_stopped
    je .Lcontrol_dispatch_limit
    decl BATCH_STEPS
    leal CONTROL_COMMAND(%ebp), %eax
    jmp boot_terminal_execute_pipeline
.Lcontrol_dispatch_limit:
    movl $-1, BATCH_STEPS
    control_message steps
.Lcontrol_dispatch_stopped:
    movl $-1, %eax
    ret

.Lcontrol_trim:
    movl CONTROL_CURSOR(%ebp), %esi
.Lcontrol_trim_next:
    cmpl CONTROL_END(%ebp), %esi
    jae .Lcontrol_trim_done
    cmpb $32, (%esi)
    je .Lcontrol_trim_advance
    cmpb $9, (%esi)
    jne .Lcontrol_trim_done
.Lcontrol_trim_advance:
    incl %esi
    jmp .Lcontrol_trim_next
.Lcontrol_trim_done:
    movl %esi, CONTROL_CURSOR(%ebp)
    ret

# ESI/ECX are a token without quotes. EDX is one when it was quoted.
# Unlike the command lexer, closing quotes can immediately precede ==.
.Lcontrol_argument:
    call .Lcontrol_trim
    movl CONTROL_END(%ebp), %edi
    cmpl %edi, %esi
    jae .Lcontrol_no_argument
    xorl %edx, %edx
    cmpb $34, (%esi)
    je .Lcontrol_argument_quote
    movl %esi, %eax
.Lcontrol_argument_scan:
    cmpl %edi, %eax
    jae .Lcontrol_argument_end
    movb (%eax), %cl
    cmpb $32, %cl
    je .Lcontrol_argument_end
    cmpb $9, %cl
    je .Lcontrol_argument_end
    cmpb $40, %cl
    je .Lcontrol_argument_end
    cmpb $41, %cl
    je .Lcontrol_argument_end
    cmpb $34, %cl
    je .Lcontrol_bad_argument
    incl %eax
    jmp .Lcontrol_argument_scan
.Lcontrol_argument_end:
    cmpl %esi, %eax
    je .Lcontrol_bad_argument
    jmp .Lcontrol_argument_size
.Lcontrol_argument_quote:
    incl %esi
    movl $1, %edx
    movl %esi, %eax
.Lcontrol_argument_quote_scan:
    cmpl %edi, %eax
    jae .Lcontrol_bad_argument
    cmpb $34, (%eax)
    je .Lcontrol_argument_size
    incl %eax
    jmp .Lcontrol_argument_quote_scan
.Lcontrol_argument_size:
    movl %eax, %ecx
    subl %esi, %ecx
    addl %edx, %eax
    movl %eax, CONTROL_CURSOR(%ebp)
    movl $1, %eax
    ret
.Lcontrol_no_argument:
    xorl %eax, %eax
    ret
.Lcontrol_bad_argument:
    movl $-1, %eax
    ret

# Find one balanced parenthesized span without treating quoted text as syntax.
.Lcontrol_group:
    call .Lcontrol_trim
    movl CONTROL_END(%ebp), %edx
    cmpl %edx, %esi
    jae .Lcontrol_no_argument
    cmpb $40, (%esi)
    jne .Lcontrol_no_argument
    incl %esi
    movl %esi, %eax
    movl $1, %edi
    xorl %ecx, %ecx
.Lcontrol_group_next:
    cmpl %edx, %eax
    jae .Lcontrol_no_argument
    cmpb $34, (%eax)
    jne .Lcontrol_group_paren
    xorl $1, %ecx
    jmp .Lcontrol_group_advance
.Lcontrol_group_paren:
    testl %ecx, %ecx
    jnz .Lcontrol_group_advance
    cmpb $40, (%eax)
    jne .Lcontrol_group_close
    incl %edi
    jmp .Lcontrol_group_advance
.Lcontrol_group_close:
    cmpb $41, (%eax)
    jne .Lcontrol_group_advance
    decl %edi
    jz .Lcontrol_group_done
.Lcontrol_group_advance:
    incl %eax
    jmp .Lcontrol_group_next
.Lcontrol_group_done:
    movl %eax, %ecx
    subl %esi, %ecx
    incl %eax
    movl %eax, CONTROL_CURSOR(%ebp)
    movl $1, %eax
    ret

# Equal-length text spans, folded only for ASCII letters when /I is set.
.Lcontrol_compare:
    testl %ecx, %ecx
    jz .Lcontrol_equal
.Lcontrol_compare_byte:
    movzbl (%esi), %eax
    movzbl (%edi), %edx
    testl $2, CONTROL_FLAGS(%ebp)
    jz .Lcontrol_compare_test
    cmpb $65, %al
    jb .Lcontrol_compare_right
    cmpb $90, %al
    ja .Lcontrol_compare_right
    orb $32, %al
.Lcontrol_compare_right:
    cmpb $65, %dl
    jb .Lcontrol_compare_test
    cmpb $90, %dl
    ja .Lcontrol_compare_test
    orb $32, %dl
.Lcontrol_compare_test:
    cmpb %al, %dl
    jne .Lcontrol_not_equal
    incl %esi
    incl %edi
    decl %ecx
    jnz .Lcontrol_compare_byte
.Lcontrol_equal:
    movl $1, %eax
    ret
.Lcontrol_not_equal:
    xorl %eax, %eax
    ret

# Signed decimal numbers are accumulated negatively so INT_MIN is valid.
.Lcontrol_integer:
    call .Lcontrol_trim
    xorl %eax, %eax
    xorl %edi, %edi
    cmpl CONTROL_END(%ebp), %esi
    jae .Lcontrol_integer_error
    cmpb $45, (%esi)
    jne .Lcontrol_integer_plus
    incl %edi
    jmp .Lcontrol_integer_sign
.Lcontrol_integer_plus:
    cmpb $43, (%esi)
    jne .Lcontrol_integer_first
.Lcontrol_integer_sign:
    incl %esi
.Lcontrol_integer_first:
    movl %esi, %ecx
.Lcontrol_integer_loop:
    cmpl CONTROL_END(%ebp), %esi
    jae .Lcontrol_integer_done
    movzbl (%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Lcontrol_integer_done
    imull $10, %eax
    jo .Lcontrol_integer_error
    subl %edx, %eax
    jo .Lcontrol_integer_error
    incl %esi
    jmp .Lcontrol_integer_loop
.Lcontrol_integer_done:
    cmpl %esi, %ecx
    je .Lcontrol_integer_error
    testl %edi, %edi
    jnz .Lcontrol_integer_store
    negl %eax
    jo .Lcontrol_integer_error
.Lcontrol_integer_store:
    movl %esi, CONTROL_CURSOR(%ebp)
    clc
    ret
.Lcontrol_integer_error:
    stc
    ret

.Lcontrol_comma:
    call .Lcontrol_trim
    cmpl CONTROL_END(%ebp), %esi
    jae .Lcontrol_no_argument
    cmpb $44, (%esi)
    jne .Lcontrol_no_argument
    incl CONTROL_CURSOR(%ebp)
    movl $1, %eax
    ret

.Lcontrol_decimal:
    leal CONTROL_NUMBER_TEXT + 12(%ebp), %edi
    movl %edi, %esi
    movl %eax, %ebx
    testl %eax, %eax
    jns .Lcontrol_decimal_digit
    negl %eax
.Lcontrol_decimal_digit:
    xorl %edx, %edx
    movl $10, %ecx
    divl %ecx
    addb $48, %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Lcontrol_decimal_digit
    testl %ebx, %ebx
    jns .Lcontrol_decimal_size
    decl %esi
    movb $45, (%esi)
.Lcontrol_decimal_size:
    movl %edi, %ecx
    subl %esi, %ecx
    ret

# Replace this FOR variable once per body copy. The chosen value is not
# recursively substituted. Batch %% has already been reduced by its lexer.
.Lcontrol_expand_for:
    movl CONTROL_BODY(%ebp), %esi
    movl CONTROL_BODY_LENGTH(%ebp), %ebx
    addl %esi, %ebx
    leal CONTROL_COMMAND + 4(%ebp), %edi
    cld
.Lcontrol_expand_next:
    cmpl %ebx, %esi
    jae .Lcontrol_expand_done
    movzbl (%esi), %eax
    incl %esi
    cmpb $37, %al
    jne .Lcontrol_expand_byte
    cmpl %ebx, %esi
    jae .Lcontrol_expand_byte
    movzbl (%esi), %edx
    cmpl CONTROL_VARIABLE(%ebp), %edx
    jne .Lcontrol_expand_byte
    incl %esi
    movl CONTROL_VALUE_LENGTH(%ebp), %ecx
    leal (%edi,%ecx), %eax
    subl %ebp, %eax
    cmpl $(CONTROL_COMMAND + 4 + FS_TEXT_MAX), %eax
    ja .Lcontrol_no_argument
    pushl %esi
    movl CONTROL_VALUE(%ebp), %esi
    rep movsb
    popl %esi
    jmp .Lcontrol_expand_next
.Lcontrol_expand_byte:
    leal CONTROL_COMMAND + 4 + FS_TEXT_MAX(%ebp), %edx
    cmpl %edx, %edi
    jae .Lcontrol_no_argument
    stosb
    jmp .Lcontrol_expand_next
.Lcontrol_expand_done:
    leal CONTROL_COMMAND + 4(%ebp), %eax
    subl %eax, %edi
    movl %edi, CONTROL_COMMAND(%ebp)
    movl $1, %eax
    ret

.Lcontrol_word_if: .asciz "if"
.Lcontrol_word_for: .asciz "for"
.Lcontrol_word_not: .asciz "not"
.Lcontrol_word_insensitive: .asciz "/i"
.Lcontrol_word_exist: .asciz "exist"
.Lcontrol_word_defined: .asciz "defined"
.Lcontrol_word_else: .asciz "else"
.Lcontrol_word_numeric: .asciz "/l"
.Lcontrol_word_in: .asciz "in"
.Lcontrol_word_do: .asciz "do"
.Lcontrol_msg_invalid: .ascii "Invalid IF or FOR statement.\n"
.Lcontrol_msg_invalid_end:
.Lcontrol_msg_oversized: .ascii "Expanded FOR command is too long.\n"
.Lcontrol_msg_oversized_end:
.Lcontrol_msg_nesting: .ascii "IF/FOR nesting limit reached.\n"
.Lcontrol_msg_nesting_end:
.Lcontrol_msg_steps: .ascii "Command execution step limit reached.\n"
.Lcontrol_msg_steps_end:

.balign 4
.Lcontrol_depth: .long 0
.Lcontrol_frames: .zero CONTROL_FRAME_BYTES * CONTROL_MAX_DEPTH
