.section .text
.code32

.set PIPE_MAX_STAGES, 8
.set PIPE_MAX_DEPTH, 3
.set PIPE_LIMIT, 4096
.set PIPE_BUFFER_BYTES, 8 + PIPE_LIMIT
.set PIPE_COMMAND, 2 * PIPE_BUFFER_BYTES
.set PIPE_FRAME_BYTES, PIPE_COMMAND + FS_TEXT_MAX + 8
.set PIPE_DEPTH, BOOT_LOAD_ADDRESS + (.Lpipe_depth - multiboot_header)
.set PIPE_INPUT, BOOT_LOAD_ADDRESS + (.Lpipe_input - multiboot_header)
.set PIPE_OUTPUT, BOOT_LOAD_ADDRESS + (.Lpipe_output - multiboot_header)
.set PIPE_FRAMES, BOOT_LOAD_ADDRESS + (.Lpipe_frames - multiboot_header)

# Locals follow the wrapper's saved EBX, ESI and EDI. Each stage is a view
# into the caller's immutable command text until copied into its own frame.
.set PIPE_SAVED_INPUT, -16
.set PIPE_SAVED_OUTPUT, -20
.set PIPE_STAGE_COUNT, -24
.set PIPE_STAGE_INDEX, -28
.set PIPE_SEGMENT, -32
.set PIPE_QUOTED, -36
.set PIPE_STAGES, PIPE_QUOTED - PIPE_MAX_STAGES * 8
.set PIPE_LOCALS, -PIPE_STAGES - 12

.macro pipe_message name
    movl $(BOOT_LOAD_ADDRESS + (.Lpipe_message_\name - multiboot_header)), %esi
    movl $(.Lpipe_message_\name\()_end - .Lpipe_message_\name), %ecx
.endm

.globl boot_terminal_execute_pipeline
.globl boot_terminal_pipe_active
.globl boot_terminal_pipe_read
.globl boot_terminal_pipeline_capture
.globl boot_terminal_pipeline_diagnostic

# The first scan validates all separators and records the complete pipeline
# before executing a stage. With no unquoted pipe, the command is delegated
# unchanged, including any echo text or whitespace the command owns.
boot_terminal_execute_pipeline:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $PIPE_LOCALS, %esp
    movl %eax, %ebx
    testl %ebx, %ebx
    jz .Lpipe_single
    movl (%ebx), %ecx
    cmpl $FS_TEXT_MAX, %ecx
    ja .Lpipe_single
    movl $0, PIPE_STAGE_COUNT(%ebp)
    movl $0, PIPE_QUOTED(%ebp)
    leal 4(%ebx), %esi
    leal (%esi,%ecx), %edi
    movl %esi, PIPE_SEGMENT(%ebp)
.Lpipe_scan:
    cmpl %edi, %esi
    je .Lpipe_scan_end
    cmpb $34, (%esi)
    jne .Lpipe_separator
    xorl $1, PIPE_QUOTED(%ebp)
.Lpipe_separator:
    cmpb $124, (%esi)
    jne .Lpipe_next_byte
    cmpl $0, PIPE_QUOTED(%ebp)
    jne .Lpipe_next_byte
    call .Lpipe_record_stage
    testl %eax, %eax
    jz .Lpipe_invalid
    cmpl $PIPE_MAX_STAGES, PIPE_STAGE_COUNT(%ebp)
    jae .Lpipe_too_many
    leal 1(%esi), %eax
    movl %eax, PIPE_SEGMENT(%ebp)
.Lpipe_next_byte:
    incl %esi
    jmp .Lpipe_scan
.Lpipe_scan_end:
    cmpl $0, PIPE_STAGE_COUNT(%ebp)
    je .Lpipe_single
    cmpl $0, PIPE_QUOTED(%ebp)
    jne .Lpipe_invalid
    call .Lpipe_record_stage
    testl %eax, %eax
    jz .Lpipe_invalid

    xorl %ebx, %ebx
.Lpipe_check_stages:
    movl PIPE_STAGES(%ebp,%ebx,8), %esi
    movl PIPE_STAGES + 4(%ebp,%ebx,8), %ecx
    call .Lpipe_check_command
    cmpl $1, %eax
    je .Lpipe_invalid
    cmpl $2, %eax
    je .Lpipe_control
    incl %ebx
    cmpl PIPE_STAGE_COUNT(%ebp), %ebx
    jb .Lpipe_check_stages

    movl PIPE_DEPTH, %eax
    cmpl $PIPE_MAX_DEPTH, %eax
    jae .Lpipe_too_deep
    imull $PIPE_FRAME_BYTES, %eax, %ebx
    addl $PIPE_FRAMES, %ebx
    movl PIPE_INPUT, %eax
    movl %eax, PIPE_SAVED_INPUT(%ebp)
    movl PIPE_OUTPUT, %eax
    movl %eax, PIPE_SAVED_OUTPUT(%ebp)
    incl PIPE_DEPTH
    movl $0, PIPE_STAGE_INDEX(%ebp)

# Intermediate results alternate buffers to keep each stage's stdin intact.
# A nested pipeline inherits stdin for its first stage and sends its final
# output to the parent capture. Cleanup restores the caller's stream pointers.
.Lpipe_stage:
    movl PIPE_STAGE_INDEX(%ebp), %eax
    leal 1(%eax), %ecx
    cmpl PIPE_STAGE_COUNT(%ebp), %ecx
    je .Lpipe_final_stage
    andl $1, %eax
    imull $PIPE_BUFFER_BYTES, %eax
    addl %ebx, %eax
    movl $0, (%eax)
    movl $0, 4(%eax)
    jmp .Lpipe_stage_output
.Lpipe_final_stage:
    movl PIPE_SAVED_OUTPUT(%ebp), %eax
.Lpipe_stage_output:
    movl %eax, PIPE_OUTPUT
    movl PIPE_STAGE_INDEX(%ebp), %eax
    movl PIPE_STAGES(%ebp,%eax,8), %esi
    movl PIPE_STAGES + 4(%ebp,%eax,8), %ecx
    movl %ecx, PIPE_COMMAND(%ebx)
    leal PIPE_COMMAND + 4(%ebx), %edi
    cld
    rep movsb
    movb $0, (%edi)
    leal PIPE_COMMAND(%ebx), %eax
    call boot_terminal_execute_single
    testl %eax, %eax
    jnz .Lpipe_exit_requested
    incl PIPE_STAGE_INDEX(%ebp)
    movl PIPE_STAGE_INDEX(%ebp), %eax
    cmpl PIPE_STAGE_COUNT(%ebp), %eax
    je .Lpipe_finished
    movl PIPE_OUTPUT, %eax
    cmpl $0, 4(%eax)
    jne .Lpipe_overflow
    movl %eax, PIPE_INPUT
    jmp .Lpipe_stage
.Lpipe_finished:
    call .Lpipe_restore
    jmp .Lpipe_continues
.Lpipe_exit_requested:
    call .Lpipe_restore
    pipe_message control
    jmp .Lpipe_write_error
.Lpipe_overflow:
    call .Lpipe_restore
    pipe_message overflow
    jmp .Lpipe_write_error
.Lpipe_invalid:
    pipe_message invalid
    jmp .Lpipe_write_error
.Lpipe_control:
    pipe_message control
    jmp .Lpipe_write_error
.Lpipe_too_many:
    pipe_message stages
    jmp .Lpipe_write_error
.Lpipe_too_deep:
    pipe_message depth
.Lpipe_write_error:
    call boot_terminal_pipeline_diagnostic
.Lpipe_continues:
    xorl %eax, %eax
    jmp .Lpipe_return
.Lpipe_single:
    movl %ebx, %eax
    call boot_terminal_execute_single
.Lpipe_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lpipe_restore:
    movl PIPE_SAVED_INPUT(%ebp), %eax
    movl %eax, PIPE_INPUT
    movl PIPE_SAVED_OUTPUT(%ebp), %eax
    movl %eax, PIPE_OUTPUT
    decl PIPE_DEPTH
    ret

.Lpipe_record_stage:
    movl PIPE_SEGMENT(%ebp), %eax
.Lpipe_trim_left:
    cmpl %esi, %eax
    jae .Lpipe_no_stage
    cmpb $32, (%eax)
    je .Lpipe_trim_left_byte
    cmpb $9, (%eax)
    jne .Lpipe_trim_begin_right
.Lpipe_trim_left_byte:
    incl %eax
    jmp .Lpipe_trim_left
.Lpipe_trim_begin_right:
    movl %esi, %edx
.Lpipe_trim_right:
    cmpb $32, -1(%edx)
    je .Lpipe_trim_right_byte
    cmpb $9, -1(%edx)
    jne .Lpipe_save_stage
.Lpipe_trim_right_byte:
    decl %edx
    jmp .Lpipe_trim_right
.Lpipe_save_stage:
    subl %eax, %edx
    movl PIPE_STAGE_COUNT(%ebp), %ecx
    movl %eax, PIPE_STAGES(%ebp,%ecx,8)
    movl %edx, PIPE_STAGES + 4(%ebp,%ecx,8)
    incl PIPE_STAGE_COUNT(%ebp)
    movl $1, %eax
    ret
.Lpipe_no_stage:
    xorl %eax, %eax
    ret

# Reject an empty command name or terminal controls before running any stage.
# Quoting a command name does not bypass this check.
.Lpipe_check_command:
    leal (%esi,%ecx), %eax
    movl %esi, %edx
    cmpb $34, (%esi)
    je .Lpipe_command_quoted
.Lpipe_command_word:
    cmpl %eax, %edx
    je .Lpipe_command_length
    cmpb $32, (%edx)
    je .Lpipe_command_length
    cmpb $9, (%edx)
    je .Lpipe_command_length
    cmpb $34, (%edx)
    je .Lpipe_empty_command
    incl %edx
    jmp .Lpipe_command_word
.Lpipe_command_quoted:
    incl %esi
    movl %esi, %edx
.Lpipe_quoted_word:
    cmpl %eax, %edx
    je .Lpipe_empty_command
    cmpb $34, (%edx)
    je .Lpipe_quoted_word_end
    incl %edx
    jmp .Lpipe_quoted_word
.Lpipe_quoted_word_end:
    leal 1(%edx), %ecx
    cmpl %eax, %ecx
    je .Lpipe_command_length
    cmpb $32, (%ecx)
    je .Lpipe_command_length
    cmpb $9, (%ecx)
    jne .Lpipe_empty_command
.Lpipe_command_length:
    movl %edx, %ecx
    subl %esi, %ecx
    jz .Lpipe_empty_command
    movl $(BOOT_LOAD_ADDRESS + (.Lpipe_name_exit - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lpipe_control_command
    movl $(BOOT_LOAD_ADDRESS + (.Lpipe_name_cls - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lpipe_control_command
    ret
.Lpipe_empty_command:
    movl $1, %eax
    ret
.Lpipe_control_command:
    movl $2, %eax
    ret

boot_terminal_pipe_active:
    movl PIPE_DEPTH, %eax
    ret

# ESI and ECX describe stdin without consuming or copying it. A known empty
# producer still supplies stdin, distinct from a standalone command.
boot_terminal_pipe_read:
    movl PIPE_INPUT, %eax
    testl %eax, %eax
    jz .Lpipe_read_none
    movl (%eax), %ecx
    leal 8(%eax), %esi
    movl $1, %eax
    ret
.Lpipe_read_none:
    xorl %ecx, %ecx
    xorl %esi, %esi
    ret

# ESI/ECX is a renderer write. Return one when its destination is a pipe,
# skipping renderer and serial output. Preserve the renderer's input view.
boot_terminal_pipeline_capture:
    movl PIPE_OUTPUT, %eax
    testl %eax, %eax
    jz .Lpipe_capture_return
    pushl %esi
    pushl %ecx
    pushl %edi
    movl (%eax), %edx
    movl $PIPE_LIMIT, %edi
    subl %edx, %edi
    cmpl %edi, %ecx
    jbe .Lpipe_capture_copy
    movl %edi, %ecx
    movl $1, 4(%eax)
.Lpipe_capture_copy:
    addl %ecx, (%eax)
    leal 8(%eax,%edx), %edi
    cld
    rep movsb
    popl %edi
    popl %ecx
    popl %esi
    movl $1, %eax
.Lpipe_capture_return:
    ret

# stderr follows the normal terminal writer while leaving stdout routing and
# stdin intact, even when a nested pipeline reports its own failure.
boot_terminal_pipeline_diagnostic:
    pushl PIPE_OUTPUT
    movl $0, PIPE_OUTPUT
    call boot_terminal_write
    popl PIPE_OUTPUT
    ret

.Lpipe_name_exit: .asciz "exit"
.Lpipe_name_cls: .asciz "cls"
.Lpipe_message_invalid: .ascii "Invalid pipeline. Each | needs a command on both sides, with balanced quotes.\n"
.Lpipe_message_invalid_end:
.Lpipe_message_control: .ascii "CLS and EXIT cannot be pipeline stages.\n"
.Lpipe_message_control_end:
.Lpipe_message_stages: .ascii "A pipeline supports up to 8 stages.\n"
.Lpipe_message_stages_end:
.Lpipe_message_depth: .ascii "The pipeline nesting limit was reached.\n"
.Lpipe_message_depth_end:
.Lpipe_message_overflow: .ascii "Pipeline output exceeded 4096 bytes. Remaining stages were skipped.\n"
.Lpipe_message_overflow_end:

.balign 4
.Lpipe_depth: .long 0
.Lpipe_input: .long 0
.Lpipe_output: .long 0
.Lpipe_frames: .zero PIPE_MAX_DEPTH * PIPE_FRAME_BYTES
