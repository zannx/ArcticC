.section .text
.code32

.set PROC_PROGRAMS, BOOT_LOAD_ADDRESS + (.Lproc_programs - multiboot_header)
.set PROC_PROGRAMS_END, BOOT_LOAD_ADDRESS + (.Lproc_programs_end - multiboot_header)
.set PROC_DESCRIPTOR_BYTES, 16
.set PROC_TEST_MARKER, 0x1a501a00
.set PROC_LAST_POLL_TICK, BOOT_LOAD_ADDRESS + (.Lproc_last_poll_tick - multiboot_header)

.macro proc_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lproc_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro proc_message name, writer=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lproc_message_\name - multiboot_header)), %esi
    movl $(.Lproc_message_\name\()_end - .Lproc_message_\name), %ecx
    call \writer
.endm

.macro proc_program name
    .long BOOT_LOAD_ADDRESS + (.Lproc_word_\name - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Luser_demo_\name - multiboot_header)
    .long .Luser_demo_\name\()_end - .Luser_demo_\name
    .long 0
.endm

.globl boot_terminal_execute_processes
.globl boot_terminal_poll_background_process
boot_terminal_execute_processes:
    pushl %ebx
    pushl %esi
    pushl %edi
    proc_word proc
    jz .Lproc_not_handled
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lproc_usage
    proc_word list
    jnz .Lproc_list
    proc_word ps
    jnz .Lproc_ps
    proc_word stop
    jnz .Lproc_stop
    proc_word install
    jnz .Lproc_install
    proc_word data
    jnz .Lproc_data
    proc_word commit
    jnz .Lproc_commit
    proc_word receive
    jnz .Lproc_receive
    proc_word cancel
    jnz .Lproc_cancel
    proc_word run
    jz .Lproc_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lproc_usage
    movl $PROC_PROGRAMS, %ebx
.Lproc_find:
    movl (%ebx), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lproc_launch
    addl $PROC_DESCRIPTOR_BYTES, %ebx
    cmpl $PROC_PROGRAMS_END, %ebx
    jb .Lproc_find
    call .Lproc_package_filename
    testl %eax, %eax
    jnz .Lproc_run_package
    proc_message missing, boot_terminal_pipeline_diagnostic
    jmp .Lproc_handled
.Lproc_run_package:
    call .Lproc_load_package
    testl %eax, %eax
    jz .Lproc_handled
    movl %eax, %ebx
    jmp .Lproc_launch
.Lproc_list:
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lproc_usage
    proc_message list
    movl $PROC_PROGRAMS, %ebx
.Lproc_list_next:
    movl (%ebx), %esi
    call .Lcmd_write_z
    addl $PROC_DESCRIPTOR_BYTES, %ebx
    cmpl $PROC_PROGRAMS_END, %ebx
    jae .Lproc_list_done
    proc_message gap
    jmp .Lproc_list_next
.Lproc_list_done:
    call boot_terminal_newline
    jmp .Lproc_handled

.Lproc_ps:
    call .Lcmd_no_arguments
    jnz .Lproc_usage
    proc_message ps_header
    xorl %ebx, %ebx
    xorl %edi, %edi
.Lproc_ps_slot:
    movl %ebx, %eax
    call boot_process_background_info
    testl %eax, %eax
    jz .Lproc_ps_advance
    pushl %ecx
    pushl %edx
    call .Lsys_unsigned
    proc_message gap
    popl %esi
    call .Lcmd_write_z
    proc_message gap
    popl %eax
    call .Lsys_unsigned
    call boot_terminal_newline
    incl %edi
.Lproc_ps_advance:
    incl %ebx
    cmpl $PROCESS_BACKGROUND_COUNT, %ebx
    jb .Lproc_ps_slot
    testl %edi, %edi
    jnz .Lproc_handled
    proc_message ps_empty
    jmp .Lproc_handled

.Lproc_stop:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lproc_usage
    call .Lproc_read_pid
    testl %eax, %eax
    jz .Lproc_usage
    movl %eax, %ebx
    call .Lcmd_no_arguments
    jnz .Lproc_usage
    movl %ebx, %eax
    call boot_process_stop_background
    testl %eax, %eax
    jz .Lproc_stop_missing
    movl %ebx, %eax
    call boot_process_forget_background_output
    proc_message process
    movl %ebx, %eax
    call .Lsys_unsigned
    proc_message stopped
    jmp .Lproc_handled
.Lproc_stop_missing:
    proc_message stop_missing, boot_terminal_pipeline_diagnostic
    jmp .Lproc_handled

.Lproc_read_pid:
    xorl %eax, %eax
    testl %ecx, %ecx
    jz .Lproc_bad_pid
.Lproc_read_pid_digit:
    movzbl (%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Lproc_bad_pid
    imull $10, %eax
    jo .Lproc_bad_pid
    addl %edx, %eax
    jo .Lproc_bad_pid
    incl %esi
    decl %ecx
    jnz .Lproc_read_pid_digit
    ret
.Lproc_bad_pid:
    xorl %eax, %eax
    ret

.Lproc_launch:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lproc_launch_foreground
    js .Lproc_usage
    proc_word background
    jz .Lproc_usage
    call .Lcmd_no_arguments
    jnz .Lproc_usage
    cmpl $PROC_PROGRAMS, %ebx
    je .Lproc_background_diagnostic
    cmpl $(BOOT_LOAD_ADDRESS + (.Lproc_isolation - multiboot_header)), %ebx
    je .Lproc_background_diagnostic
    movl (%ebx), %ecx
    leal 4(%ebx), %eax
    call boot_process_start_background
    testl %eax, %eax
    jz .Lproc_background_unavailable
    movl %eax, %ebx
    proc_message process
    movl %ebx, %eax
    call .Lsys_unsigned
    proc_message background_started
    jmp .Lproc_handled
.Lproc_background_diagnostic:
    proc_message background_diagnostic, boot_terminal_pipeline_diagnostic
    jmp .Lproc_handled
.Lproc_background_unavailable:
    proc_message background_unavailable, boot_terminal_pipeline_diagnostic
    jmp .Lproc_handled
.Lproc_launch_foreground:
    leal 4(%ebx), %edi
    xorl %edx, %edx
    call .Lproc_launch_slot
    cmpl $(BOOT_LOAD_ADDRESS + (.Lproc_isolation - multiboot_header)), %ebx
    jne .Lproc_handled
    testl %eax, %eax
    jnz .Lproc_handled
    movl $1, %edx
    call .Lproc_launch_slot
    testl %eax, %eax
    jnz .Lproc_handled
    xorl %eax, %eax
    call boot_process_stack_word
    cmpl $(PROC_TEST_MARKER + 1), %eax
    jne .Lproc_isolation_failed
    movl $1, %eax
    call boot_process_stack_word
    cmpl $(PROC_TEST_MARKER + 2), %eax
    jne .Lproc_isolation_failed
    proc_message isolated
    jmp .Lproc_handled
.Lproc_isolation_failed:
    proc_message isolation_failed, boot_terminal_pipeline_diagnostic
    jmp .Lproc_handled
.Lproc_usage:
    proc_message usage, boot_terminal_pipeline_diagnostic
.Lproc_handled:
    movl $1, %eax
    jmp .Lproc_return
.Lproc_not_handled:
    xorl %eax, %eax
.Lproc_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

# EDI is a kernel descriptor, EDX the process slot. EAX returns zero only
# for a successful exit. Keep all other results visible in the terminal.
.Lproc_launch_slot:
    movl %edi, %eax
    call boot_process_run
    testl %eax, %eax
    jz .Lproc_unavailable
    call boot_process_flush_syscall_output
.Lproc_report_outcome:
    pushl %edx
    pushl %ecx
    pushl %eax
    proc_message process
    popl %eax
    call .Lsys_unsigned
    popl %ecx
    popl %edx
    testl %edx, %edx
    jz .Lproc_status_exit
    cmpl $1, %edx
    je .Lproc_status_fault
    proc_message timeout
    jmp .Lproc_failed_slot
.Lproc_status_exit:
    pushl %ecx
    proc_message exited
    movl (%esp), %eax
    call .Lsys_unsigned
    proc_message period
    popl %eax
    ret
.Lproc_status_fault:
    pushl %ecx
    proc_message fault
    popl %eax
    call .Lsys_unsigned
    proc_message period
    jmp .Lproc_failed_slot
.Lproc_unavailable:
    proc_message unavailable, boot_terminal_pipeline_diagnostic
.Lproc_failed_slot:
    movl $1, %eax
    ret

# The desktop calls this after handling input. A zero return needs no redraw;
# a preempted slice only changes the transcript if it completed an output line.
boot_terminal_poll_background_process:
    pushl %esi
    # Leave a hardware tick between slices so the desktop can drain input.
    movl PROCESS_TIMER_TICKS, %eax
    cmpl PROC_LAST_POLL_TICK, %eax
    je .Lproc_poll_wait
    call boot_process_poll_background
    movl PROCESS_TIMER_TICKS, %esi
    movl %esi, PROC_LAST_POLL_TICK
    testl %eax, %eax
    jz .Lproc_poll_return
    pushl %eax
    pushl %edx
    pushl %ecx
    call boot_process_flush_background_output
    cmpl $PROCESS_BACKGROUND_PREEMPTED, 4(%esp)
    je .Lproc_poll_preempted
    popl %ecx
    popl %edx
    popl %eax
    movl $1, TERM_BACKGROUND_REPORT
    call .Lproc_report_outcome
    movl $0, TERM_BACKGROUND_REPORT
    movl $1, %eax
    jmp .Lproc_poll_return
.Lproc_poll_preempted:
    addl $12, %esp
    jmp .Lproc_poll_return
.Lproc_poll_wait:
    xorl %eax, %eax
.Lproc_poll_return:
    popl %esi
    ret

.Lproc_word_proc: .asciz "proc"
.Lproc_word_list: .asciz "list"
.Lproc_word_run: .asciz "run"
.Lproc_word_ps: .asciz "ps"
.Lproc_word_stop: .asciz "stop"
.Lproc_word_background: .asciz "--background"
.Lproc_word_install: .asciz "install"
.Lproc_word_data: .asciz "data"
.Lproc_word_commit: .asciz "commit"
.Lproc_word_receive: .asciz "receive"
.Lproc_word_cancel: .asciz "cancel"
.Lproc_word_hello: .asciz "hello"
.Lproc_word_isolation: .asciz "isolation"
.Lproc_word_fault: .asciz "fault"
.Lproc_word_readonly: .asciz "readonly"
.Lproc_word_io: .asciz "io"
.Lproc_word_timeout: .asciz "timeout"
.Lproc_message_list: .ascii "Ring-3 programs: "
.Lproc_message_list_end:
.Lproc_message_gap: .ascii "  "
.Lproc_message_gap_end:
.Lproc_message_usage: .ascii "Use PROC LIST, RUN, PS, STOP, INSTALL, DATA, COMMIT, RECEIVE or CANCEL. See HELP.\n"
.Lproc_message_usage_end:
.Lproc_message_missing: .ascii "Process program not found. Use PROC LIST.\n"
.Lproc_message_missing_end:
.Lproc_message_unavailable: .ascii "The process could not start on this guest.\n"
.Lproc_message_unavailable_end:
.Lproc_message_process: .ascii "Process "
.Lproc_message_process_end:
.Lproc_message_exited: .ascii " exited with status "
.Lproc_message_exited_end:
.Lproc_message_fault: .ascii " stopped on exception "
.Lproc_message_fault_end:
.Lproc_message_timeout: .ascii " exceeded its time limit.\n"
.Lproc_message_timeout_end:
.Lproc_message_period: .ascii ".\n"
.Lproc_message_period_end:
.Lproc_message_isolated: .ascii "Private stack verified in both address spaces.\n"
.Lproc_message_isolated_end:
.Lproc_message_isolation_failed: .ascii "Private stack verification failed.\n"
.Lproc_message_isolation_failed_end:
.Lproc_message_ps_header: .ascii "PID  PROGRAM  SLICES\n"
.Lproc_message_ps_header_end:
.Lproc_message_ps_empty: .ascii "No background processes.\n"
.Lproc_message_ps_empty_end:
.Lproc_message_stopped: .ascii " stopped.\n"
.Lproc_message_stopped_end:
.Lproc_message_stop_missing: .ascii "Background process not found. Use PROC PS.\n"
.Lproc_message_stop_missing_end:
.Lproc_message_background_started: .ascii " started in background.\n"
.Lproc_message_background_started_end:
.Lproc_message_background_unavailable: .ascii "Could not start the background process. Check the program and available slots.\n"
.Lproc_message_background_unavailable_end:
.Lproc_message_background_diagnostic: .ascii "This diagnostic runs only in the foreground.\n"
.Lproc_message_background_diagnostic_end:

.balign 4
.Lproc_programs:
    proc_program hello
.Lproc_isolation:
    proc_program isolation
    proc_program fault
    proc_program readonly
    proc_program io
    proc_program timeout
    proc_project_entries
.Lproc_programs_end:
.Lproc_last_poll_tick:
    .long -1

# These small programs are copied into a user code page. Internal branches
# are relative. Data addresses use offsets into that page.
.macro user_demo_exit status
    movl $\status, %ebx
    movl $USER_CALL_EXIT, %eax
    int $0x80
    ud2
.endm

.Luser_demo_hello:
    movl $USER_CALL_GETPID, %eax
    int $0x80
    cmpl $1, %eax
    jne .Luser_demo_hello_failed
    movl $USER_CALL_WRITE, %eax
    movl $(PROCESS_USER_CODE + .Luser_demo_greeting - .Luser_demo_hello), %ebx
    movl $(.Luser_demo_greeting_end - .Luser_demo_greeting), %ecx
    int $0x80
    cmpl $(.Luser_demo_greeting_end - .Luser_demo_greeting), %eax
    jne .Luser_demo_hello_failed
    movl $USER_CALL_WRITE, %eax
    movl $BOOT_LOAD_ADDRESS, %ebx
    movl $4, %ecx
    int $0x80
    cmpl $USER_CALL_EFAULT, %eax
    jne .Luser_demo_hello_failed
    movl $USER_CALL_WRITE, %eax
    movl $(PROCESS_USER_CODE + PROCESS_PAGE_BYTES - 1), %ebx
    movl $2, %ecx
    int $0x80
    cmpl $USER_CALL_EFAULT, %eax
    jne .Luser_demo_hello_failed
    movl $USER_CALL_WRITE, %eax
    movl $USER_CALL_MAX_WRITE + 1, %ecx
    int $0x80
    cmpl $USER_CALL_EMSGSIZE, %eax
    jne .Luser_demo_hello_failed
    movl $0x7fff, %eax
    int $0x80
    cmpl $USER_CALL_ENOSYS, %eax
    jne .Luser_demo_hello_failed
    movl $USER_CALL_TICKS, %eax
    int $0x80
    testl %eax, %eax
    js .Luser_demo_hello_failed
    subl $(.Luser_demo_verified_end - .Luser_demo_verified), %esp
    movl %esp, %edi
    movl $(PROCESS_USER_CODE + .Luser_demo_verified - .Luser_demo_hello), %esi
    movl $(.Luser_demo_verified_end - .Luser_demo_verified), %ecx
    cld
    rep movsb
    movl $USER_CALL_WRITE, %eax
    movl %esp, %ebx
    movl $(.Luser_demo_verified_end - .Luser_demo_verified), %ecx
    int $0x80
    cmpl $(.Luser_demo_verified_end - .Luser_demo_verified), %eax
    jne .Luser_demo_hello_failed
    user_demo_exit 0
.Luser_demo_hello_failed:
    user_demo_exit 1
.Luser_demo_greeting: .ascii "Hello from ring 3.\n"
.Luser_demo_greeting_end:
.Luser_demo_verified: .ascii "System calls verified.\n"
.Luser_demo_verified_end:
.Luser_demo_hello_end:

.Luser_demo_isolation:
    cmpl $0, PROCESS_USER_STACK
    jne .Luser_demo_isolation_dirty
    movl $USER_CALL_GETPID, %eax
    int $0x80
    addl $PROC_TEST_MARKER, %eax
    movl %eax, PROCESS_USER_STACK
    user_demo_exit 0
.Luser_demo_isolation_dirty:
    user_demo_exit 2
.Luser_demo_isolation_end:

.Luser_demo_fault:
    movl BOOT_LOAD_ADDRESS, %eax
    user_demo_exit 3
.Luser_demo_fault_end:

.Luser_demo_readonly:
    movb $0, PROCESS_USER_CODE
    user_demo_exit 5
.Luser_demo_readonly_end:

.Luser_demo_io:
    inb $0x80, %al
    user_demo_exit 4
.Luser_demo_io_end:

.Luser_demo_timeout:
    jmp .Luser_demo_timeout
.Luser_demo_timeout_end:
