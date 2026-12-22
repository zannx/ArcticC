# SPDX-License-Identifier: MIT
# Copyright (c) 2020 Žan Luka Artič
# See LICENSES/MIT.txt for the license text.

.section .text
.code32

boot_process_get_pid:
    movl $USER_CALL_GETPID, %eax
    int $PROCESS_SYSCALL_VECTOR
    movl $BOOT_INT, %edx
    ret

boot_process_get_ticks:
    movl $USER_CALL_TICKS, %eax
    int $PROCESS_SYSCALL_VECTOR
    movl $BOOT_INT, %edx
    ret

.ifdef ARCTICC_USER_UI
boot_user_window_open:
    pushl %ebx
    movl $(BOOT_LOAD_ADDRESS + (boot_user_window_layout - multiboot_header)), %ebx
    movl $(boot_user_window_layout_end - boot_user_window_layout), %ecx
    movl $USER_CALL_WINDOW_OPEN, %eax
    int $PROCESS_SYSCALL_VECTOR
    popl %ebx
    movl $BOOT_BOOL, %edx
    ret

boot_user_window_next_event:
    movl $USER_CALL_WINDOW_EVENT, %eax
    int $PROCESS_SYSCALL_VECTOR
    movl $BOOT_INT, %edx
    ret

boot_user_window_set_text:
    pushl %ebx
    movl 12(%esp), %ebx
    cmpl $BOOT_INT, 8(%esp)
    je .Luser_window_integer
    cmpl $BOOT_TEXT, 8(%esp)
    jne .Luser_window_invalid
    movl (%ebx), %ecx
    addl $4, %ebx
    movl $USER_CALL_WINDOW_TEXT, %eax
    jmp .Luser_window_set_value
.Luser_window_integer:
    movl $USER_CALL_WINDOW_INTEGER, %eax
.Luser_window_set_value:
    int $PROCESS_SYSCALL_VECTOR
    jmp .Luser_window_result
.Luser_window_invalid:
    xorl %eax, %eax
.Luser_window_result:
    popl %ebx
    movl $BOOT_BOOL, %edx
    ret

boot_user_window_unavailable:
    movl $(BOOT_LOAD_ADDRESS + (.Luser_window_diagnostic - multiboot_header)), %esi
    movl $(.Luser_window_diagnostic_end - .Luser_window_diagnostic), %ecx
    jmp .Luser_diagnostic
.Luser_window_diagnostic:
    .ascii "Window unavailable. Use proc run <app> --background from the desktop.\n"
.Luser_window_diagnostic_end:
.endif

boot_process_exit_value:
    cmpl $BOOT_INT, 4(%esp)
    jne boot_type_error
    movl 8(%esp), %ebx
    jmp .Luser_exit

boot_process_exit_zero:
    xorl %ebx, %ebx
.Luser_exit:
    movl $USER_CALL_EXIT, %eax
    int $PROCESS_SYSCALL_VECTOR
    ud2

# Match the shared byte-writing ABI. The kernel copies bound-checked bytes
# into the process output queue, so no user code accesses UART or video I/O.
boot_write_byte:
    pushl %eax
    pushl %ecx
    pushl %esi
    leal 8(%esp), %esi
    movl $1, %ecx
    call boot_write_bytes
    popl %esi
    popl %ecx
    popl %eax
    ret

boot_write_bytes:
    testl %ecx, %ecx
    jz .Luser_write_empty
    pushal
    movl %esi, %ebx
    movl %ecx, %edi
.Luser_write_chunk:
    movl $USER_CALL_MAX_WRITE, %ecx
    cmpl %ecx, %edi
    cmovbl %edi, %ecx
    movl $USER_CALL_WRITE, %eax
    int $PROCESS_SYSCALL_VECTOR
    cmpl %ecx, %eax
    jne .Luser_output_rejected
    addl %eax, %ebx
    subl %eax, %edi
    jnz .Luser_write_chunk
    popal
.Luser_write_empty:
    ret
.Luser_output_rejected:
    movl $2, %ebx
    jmp .Luser_exit

.macro user_error label, message
\label:
    movl $(BOOT_LOAD_ADDRESS + (.Luser_text_\label - multiboot_header)), %esi
    movl $(.Luser_text_\label\()_end - .Luser_text_\label), %ecx
    jmp .Luser_diagnostic
.Luser_text_\label:
    .ascii "ArcticC application error: \message\n"
.Luser_text_\label\()_end:
.endm

    user_error boot_type_error, "type error"
    user_error boot_undefined_variable, "undefined variable"
    user_error boot_division_error, "division error"
    user_error boot_stack_error, "stack overflow"

.Luser_diagnostic:
    call boot_write_bytes
    movl $1, %ebx
    jmp .Luser_exit
