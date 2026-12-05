.section .text
.code32

.set USER_CALL_OUTPUT_LENGTH, BOOT_LOAD_ADDRESS + (.Luser_call_output_length - multiboot_header)
.set USER_CALL_OUTPUT_BUFFER, BOOT_LOAD_ADDRESS + (.Luser_call_output_buffer - multiboot_header)
.set USER_BACKGROUND_PID, 0
.set USER_BACKGROUND_LENGTH, 4
.set USER_BACKGROUND_BYTES, 8
.set USER_BACKGROUND_RECORD, USER_BACKGROUND_BYTES + 2 * USER_CALL_MAX_OUTPUT
.set USER_BACKGROUND_RECORDS, BOOT_LOAD_ADDRESS + (.Luser_background_records - multiboot_header)
.set USER_BACKGROUND_END, BOOT_LOAD_ADDRESS + (.Luser_background_end - multiboot_header)

# Called by the ring-0 trap with the saved user registers as arguments.
# EAX is the result. EDX is 1 only when the trap must end the process,
# and ECX is then its exit status.
.globl boot_process_syscall
boot_process_syscall:
    pushl %esi
    cmpl $USER_CALL_WRITE, %eax
    je .Luser_call_write
    cmpl $USER_CALL_GETPID, %eax
    je .Luser_call_getpid
    cmpl $USER_CALL_EXIT, %eax
    je .Luser_call_exit
    cmpl $USER_CALL_TICKS, %eax
    je .Luser_call_ticks
    cmpl $USER_CALL_WINDOW_OPEN, %eax
    je .Luser_call_window_open
    cmpl $USER_CALL_WINDOW_EVENT, %eax
    je .Luser_call_window_event
    cmpl $USER_CALL_WINDOW_TEXT, %eax
    je .Luser_call_window_text
    cmpl $USER_CALL_WINDOW_INTEGER, %eax
    je .Luser_call_window_integer
    movl $USER_CALL_ENOSYS, %eax
    jmp .Luser_call_resume
.Luser_call_write:
    xorl %eax, %eax
    testl %ecx, %ecx
    jz .Luser_call_resume
    cmpl $USER_CALL_MAX_WRITE, %ecx
    ja .Luser_call_too_long
    movl USER_CALL_OUTPUT_LENGTH, %eax
    addl %ecx, %eax
    cmpl $USER_CALL_MAX_OUTPUT, %eax
    ja .Luser_call_too_long
    movl %ebx, %esi
    call boot_process_validate_read
    testl %eax, %eax
    jz .Luser_call_bad_pointer
    pushl %edi
    movl %ecx, %eax
    movl USER_CALL_OUTPUT_LENGTH, %edi
    addl %ecx, USER_CALL_OUTPUT_LENGTH
    addl $USER_CALL_OUTPUT_BUFFER, %edi
    rep movsb
    popl %edi
    jmp .Luser_call_resume
.Luser_call_bad_pointer:
    movl $USER_CALL_EFAULT, %eax
    jmp .Luser_call_resume
.Luser_call_too_long:
    movl $USER_CALL_EMSGSIZE, %eax
    jmp .Luser_call_resume
.Luser_call_getpid:
    call boot_process_current_pid
    jmp .Luser_call_resume
.Luser_call_ticks:
    call boot_driver_registry_read_ticks
    jmp .Luser_call_resume
.Luser_call_window_open:
    call boot_process_window_open
    jmp .Luser_call_resume
.Luser_call_window_event:
    call boot_process_window_event
    jmp .Luser_call_resume
.Luser_call_window_text:
    call boot_process_window_set_text
    jmp .Luser_call_resume
.Luser_call_window_integer:
    call boot_process_window_set_integer
    jmp .Luser_call_resume
.Luser_call_exit:
    xorl %eax, %eax
    movl %ebx, %ecx
    movl $1, %edx
    popl %esi
    ret
.Luser_call_resume:
    xorl %edx, %edx
    popl %esi
    ret

.globl boot_process_reset_syscall_output
boot_process_reset_syscall_output:
    movl $0, USER_CALL_OUTPUT_LENGTH
    ret

# Flush only after returning to the desktop address space. Preserve the
# outcome registers so the shell can report the process result afterwards.
.globl boot_process_flush_syscall_output
boot_process_flush_syscall_output:
    pushl %eax
    pushl %ecx
    pushl %edx
    pushl %esi
    movl USER_CALL_OUTPUT_LENGTH, %ecx
    movl $USER_CALL_OUTPUT_BUFFER, %esi
    call boot_terminal_write
    call boot_process_reset_syscall_output
    popl %esi
    popl %edx
    popl %ecx
    popl %eax
    ret

# PID in EAX, slice outcome in EDX. Keep unfinished lines across slices so
# another process cannot split them. Returns one when bytes reached the terminal.
.globl boot_process_flush_background_output
boot_process_flush_background_output:
    pushal
    cld
    movl %edx, %ebp
    call .Luser_find_background_output
    movl $0, 28(%esp)
    movl USER_CALL_OUTPUT_LENGTH, %ecx
    testl %ebx, %ebx
    jnz .Luser_background_append
    testl %ecx, %ecx
    jz .Luser_background_done
    testl %edi, %edi
    jz .Luser_background_done
    movl %edi, %ebx
    movl %eax, USER_BACKGROUND_PID(%ebx)
.Luser_background_append:
    movl USER_BACKGROUND_LENGTH(%ebx), %edx
    leal USER_BACKGROUND_BYTES(%ebx,%edx), %edi
    addl %ecx, %edx
    movl $USER_CALL_OUTPUT_BUFFER, %esi
    rep movsb
    movl %edx, USER_BACKGROUND_LENGTH(%ebx)
    testl %edx, %edx
    jz .Luser_background_clear
    leal USER_BACKGROUND_BYTES(%ebx), %esi
    movl %edx, %ecx
    cmpl $PROCESS_BACKGROUND_PREEMPTED, %ebp
    jne .Luser_background_deliver
    cmpl $USER_CALL_MAX_OUTPUT, %edx
    ja .Luser_background_deliver
.Luser_background_find_newline:
    cmpb $10, -1(%esi,%ecx)
    je .Luser_background_deliver
    decl %ecx
    jnz .Luser_background_find_newline
    jmp .Luser_background_done
.Luser_background_deliver:
    movl %ecx, %edi
    pushl %edx
    call boot_terminal_write_background
    cmpb $10, -1(%esi,%edi)
    je .Luser_background_keep_tail
    pushl %esi
    movl $(BOOT_LOAD_ADDRESS + (.Luser_background_lf - multiboot_header)), %esi
    movl $1, %ecx
    call boot_terminal_write_background
    popl %esi
.Luser_background_keep_tail:
    movl $1, 32(%esp)
    popl %edx
    subl %edi, %edx
    jz .Luser_background_clear
    movl %edx, USER_BACKGROUND_LENGTH(%ebx)
    addl %edi, %esi
    leal USER_BACKGROUND_BYTES(%ebx), %edi
    movl %edx, %ecx
    rep movsb
    jmp .Luser_background_done
.Luser_background_clear:
    movl $0, USER_BACKGROUND_PID(%ebx)
    movl $0, USER_BACKGROUND_LENGTH(%ebx)
.Luser_background_done:
    call boot_process_reset_syscall_output
    popal
    ret

# Discard any unfinished line when the shell stops its process.
.globl boot_process_forget_background_output
boot_process_forget_background_output:
    pushl %ebx
    pushl %edi
    call .Luser_find_background_output
    testl %ebx, %ebx
    jz .Luser_background_forgotten
    movl $0, USER_BACKGROUND_PID(%ebx)
    movl $0, USER_BACKGROUND_LENGTH(%ebx)
.Luser_background_forgotten:
    popl %edi
    popl %ebx
    ret

# EAX is the PID. Return a match in EBX and the last empty record in EDI.
.Luser_find_background_output:
    movl $USER_BACKGROUND_RECORDS, %ebx
    xorl %edi, %edi
.Luser_background_lookup:
    cmpl %eax, USER_BACKGROUND_PID(%ebx)
    je .Luser_background_found
    cmpl $0, USER_BACKGROUND_PID(%ebx)
    cmovel %ebx, %edi
    addl $USER_BACKGROUND_RECORD, %ebx
    cmpl $USER_BACKGROUND_END, %ebx
    jb .Luser_background_lookup
    xorl %ebx, %ebx
.Luser_background_found:
    ret

.Luser_background_lf: .byte 10
.balign 4
.Luser_call_output_length: .long 0
.Luser_call_output_buffer: .space USER_CALL_MAX_OUTPUT
.Luser_background_records: .space PROCESS_BACKGROUND_COUNT * USER_BACKGROUND_RECORD
.Luser_background_end:
