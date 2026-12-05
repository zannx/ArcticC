.section .text
.code32

.set JOB_COUNT, 8
.set TASK_COUNT, 8
.set JOB_NAME_BYTES, 32
.set JOB_NAME, 16
.set JOB_PATH, JOB_NAME + JOB_NAME_BYTES
.set JOB_CLASS, JOB_PATH + FS_PATH_MAX
.set JOB_RECORD_BYTES, JOB_CLASS + 4
.set JOB_ID, 0
.set JOB_STATE, 4
.set JOB_NAME_LENGTH, 8
.set JOB_PATH_LENGTH, 12
.set TASK_NAME_LENGTH, 0
.set TASK_PATH_LENGTH, 4
.set TASK_MINUTE, 8
.set TASK_FIRED, 12
.set TASK_CLASS, JOB_CLASS
.set JOB_CLASS_TASK, 0
.set JOB_CLASS_SERVICE, 1
.set JOB_QUEUED, 1
.set JOB_RUNNING, 2
.set JOB_COMPLETED, 3
.set JOB_STOPPED, 4
.set JOB_FAILED, 5
.set JOB_QUANTUM_TICKS, 5
.set JOB_CLOCK_TICKS, 25

.set JOBS, BOOT_LOAD_ADDRESS + (.Ljob_records - multiboot_header)
.set TASKS, BOOT_LOAD_ADDRESS + (.Ljob_tasks - multiboot_header)
.set JOB_ACTIVE, BOOT_LOAD_ADDRESS + (.Ljob_active - multiboot_header)
.set JOB_SERIAL, BOOT_LOAD_ADDRESS + (.Ljob_serial - multiboot_header)
.set JOB_WAKE, BOOT_LOAD_ADDRESS + (.Ljob_wake - multiboot_header)
.set JOB_CLOCK_WAKE, BOOT_LOAD_ADDRESS + (.Ljob_clock_wake - multiboot_header)
.set JOB_STEPS, BOOT_LOAD_ADDRESS + (.Ljob_steps - multiboot_header)
.set JOB_ECHO, BOOT_LOAD_ADDRESS + (.Ljob_echo - multiboot_header)
.set JOB_COMMAND, BOOT_LOAD_ADDRESS + (.Ljob_command - multiboot_header)
.set BATCH_JOB_ACTIVE, BOOT_LOAD_ADDRESS + (.Ljob_executing - multiboot_header)
.set BATCH_JOB_QUANTUM, BOOT_LOAD_ADDRESS + (.Ljob_quantum - multiboot_header)
.set BATCH_JOB_FAILED, BOOT_LOAD_ADDRESS + (.Ljob_failed - multiboot_header)
.set BATCH_JOB_INTERRUPTED, BOOT_LOAD_ADDRESS + (.Ljob_interrupted - multiboot_header)
.set BATCH_JOB_FRAMES, BOOT_LOAD_ADDRESS + (.Ljob_frames - multiboot_header)

# Only one job owns an execution context at a time. Suspend it after each
# source line and restore the interactive cwd, variables and directory stack.
.set JOB_CTX_CWD, 0
.set JOB_CTX_ENV, JOB_CTX_CWD + CMD_PATH_BYTES
.set JOB_CTX_SCOPE_COUNT, JOB_CTX_ENV + ENV_TABLE_SIZE
.set JOB_CTX_SCOPE_FLOOR, JOB_CTX_SCOPE_COUNT + 4
.set JOB_CTX_BATCH_FLOOR, JOB_CTX_SCOPE_FLOOR + 4
.set JOB_CTX_SCOPE_OWNERS, JOB_CTX_BATCH_FLOOR + 4
.set JOB_CTX_SCOPES, JOB_CTX_SCOPE_OWNERS + ENV_SCOPE_MAX * 4
.set JOB_CTX_PATH_DEPTH, JOB_CTX_SCOPES + ENV_SCOPE_MAX * ENV_TABLE_SIZE
.set JOB_CTX_PATHS, JOB_CTX_PATH_DEPTH + 4
.set JOB_CTX_BYTES, JOB_CTX_PATHS + SESSION_PATH_COUNT * CMD_PATH_BYTES
.set JOB_CONTEXT, BOOT_LOAD_ADDRESS + (.Ljob_context - multiboot_header)
.set JOB_SHELL_CONTEXT, BOOT_LOAD_ADDRESS + (.Ljob_shell_context - multiboot_header)

.set TASK_CREATE_OP, 1
.set TASK_RUN_OP, 2
.set TASK_QUERY_OP, 3
.set TASK_END_OP, 4
.set TASK_DELETE_OP, 5
.set JOB_OPTION_OP, -16
.set JOB_OPTION_NAME, -20
.set JOB_OPTION_NAME_LENGTH, -24
.set JOB_OPTION_PATH, -28
.set JOB_OPTION_PATH_LENGTH, -32
.set JOB_OPTION_FLAGS, -36
.set JOB_OPTION_MINUTE, -40
.set JOB_OPTION_BUFFER, JOB_OPTION_MINUTE - CMD_PATH_BYTES
.set JOB_OPTION_BYTES, -JOB_OPTION_BUFFER - 12

.globl boot_terminal_execute_jobs
.globl boot_terminal_jobs_poll
.globl boot_terminal_jobs_interrupt

.macro jobs_word name
    movl $(BOOT_LOAD_ADDRESS + (.Ljobs_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro jobs_text name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Ljobs_msg_\name - multiboot_header)), %esi
    movl $(.Ljobs_msg_\name\()_end - .Ljobs_msg_\name), %ecx
    call \routine
.endm

boot_terminal_execute_jobs:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $JOB_OPTION_BYTES, %esp
    jobs_word list
    jnz .Ljobs_list_command
    jobs_word kill
    jnz .Ljobs_kill_command
    jobs_word tasks
    jnz .Ljobs_tasks_command
    xorl %eax, %eax
    jmp .Ljobs_command_done

.Ljobs_list_command:
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Ljobs_usage
    jobs_text header
    movl $JOBS, %ebx
.Ljobs_list_record:
    cmpl $(JOBS + JOB_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_handled
    cmpl $0, JOB_STATE(%ebx)
    je .Ljobs_list_next
    call .Ljobs_print_record
.Ljobs_list_next:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_list_record

.Ljobs_kill_command:
    xorl %ebx, %ebx
    movl $0, JOB_OPTION_FLAGS(%ebp)
.Ljobs_kill_next:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Ljobs_kill_lookup
    js .Ljobs_usage
    jobs_word force
    jnz .Ljobs_kill_force
    jobs_word pid
    jz .Ljobs_usage
    testl %ebx, %ebx
    jnz .Ljobs_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ljobs_usage
    call .Ljobs_read_id
    testl %eax, %eax
    jz .Ljobs_usage
    movl %eax, %ebx
    jmp .Ljobs_kill_next
.Ljobs_kill_force:
    cmpl $0, JOB_OPTION_FLAGS(%ebp)
    jne .Ljobs_usage
    movl $1, JOB_OPTION_FLAGS(%ebp)
    jmp .Ljobs_kill_next
.Ljobs_kill_lookup:
    testl %ebx, %ebx
    jz .Ljobs_usage
    movl %ebx, %edx
    movl $JOBS, %ebx
.Ljobs_kill_record:
    cmpl $(JOBS + JOB_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_no_running
    cmpl JOB_ID(%ebx), %edx
    je .Ljobs_try_stop
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_kill_record

.Ljobs_tasks_command:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ljobs_usage
    movl $TASK_CREATE_OP, %ebx
    jobs_word create
    jnz .Ljobs_task_prepare
    incl %ebx
    jobs_word run
    jnz .Ljobs_task_prepare
    incl %ebx
    jobs_word query
    jnz .Ljobs_task_prepare
    incl %ebx
    jobs_word end
    jnz .Ljobs_task_prepare
    incl %ebx
    jobs_word delete
    jz .Ljobs_usage
.Ljobs_task_prepare:
    movl %ebx, JOB_OPTION_OP(%ebp)
    movl $0, JOB_OPTION_NAME_LENGTH(%ebp)
    movl $0, JOB_OPTION_PATH_LENGTH(%ebp)
    movl $0, JOB_OPTION_FLAGS(%ebp)
    movl $-1, JOB_OPTION_MINUTE(%ebp)
.Ljobs_task_option:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Ljobs_task_dispatch
    js .Ljobs_usage
    jobs_word tn
    jnz .Ljobs_task_name
    jobs_word tr
    jnz .Ljobs_task_path
    jobs_word sc
    jnz .Ljobs_task_schedule
    jobs_word st
    jnz .Ljobs_task_time
    jobs_word force
    jz .Ljobs_usage
    cmpl $TASK_CREATE_OP, %ebx
    jne .Ljobs_usage
    testl $1, JOB_OPTION_FLAGS(%ebp)
    jnz .Ljobs_usage
    orl $1, JOB_OPTION_FLAGS(%ebp)
    jmp .Ljobs_task_option
.Ljobs_task_name:
    cmpl $0, JOB_OPTION_NAME_LENGTH(%ebp)
    jne .Ljobs_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ljobs_usage
    testl %ecx, %ecx
    jz .Ljobs_usage
    cmpl $(JOB_NAME_BYTES - 1), %ecx
    ja .Ljobs_usage
    movl %esi, JOB_OPTION_NAME(%ebp)
    movl %ecx, JOB_OPTION_NAME_LENGTH(%ebp)
    jmp .Ljobs_task_option
.Ljobs_task_path:
    cmpl $TASK_CREATE_OP, %ebx
    jne .Ljobs_usage
    cmpl $0, JOB_OPTION_PATH_LENGTH(%ebp)
    jne .Ljobs_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ljobs_usage
    cmpl $4, %ecx
    jb .Ljobs_usage
    movl -4(%esi,%ecx), %eax
    orl $0x20202000, %eax
    cmpl $0x7461622e, %eax
    jne .Ljobs_usage
    movl %esi, JOB_OPTION_PATH(%ebp)
    movl %ecx, JOB_OPTION_PATH_LENGTH(%ebp)
    jmp .Ljobs_task_option
.Ljobs_task_schedule:
    cmpl $TASK_CREATE_OP, %ebx
    jne .Ljobs_usage
    testl $2, JOB_OPTION_FLAGS(%ebp)
    jnz .Ljobs_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ljobs_usage
    jobs_word once
    jz .Ljobs_usage
    orl $2, JOB_OPTION_FLAGS(%ebp)
    jmp .Ljobs_task_option
.Ljobs_task_time:
    cmpl $TASK_CREATE_OP, %ebx
    jne .Ljobs_usage
    cmpl $0, JOB_OPTION_MINUTE(%ebp)
    jge .Ljobs_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ljobs_usage
    call .Ljobs_read_time
    testl %eax, %eax
    js .Ljobs_usage
    movl %eax, JOB_OPTION_MINUTE(%ebp)
    jmp .Ljobs_task_option

.Ljobs_task_dispatch:
    cmpl $0, JOB_OPTION_NAME_LENGTH(%ebp)
    jne .Ljobs_lookup_named_task
    cmpl $TASK_QUERY_OP, %ebx
    jne .Ljobs_usage
    movl $TASKS, %ebx
.Ljobs_list_task:
    cmpl $(TASKS + TASK_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_handled
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    je .Ljobs_list_task_next
    call .Ljobs_print_task
.Ljobs_list_task_next:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_list_task
.Ljobs_lookup_named_task:
    movl JOB_OPTION_NAME(%ebp), %esi
    movl JOB_OPTION_NAME_LENGTH(%ebp), %ecx
    call .Ljobs_find_task
    cmpl $TASK_CREATE_OP, %ebx
    je .Ljobs_create_task
    testl %eax, %eax
    jz .Ljobs_missing_task
    movl %eax, %ebx
    cmpl $TASK_RUN_OP, JOB_OPTION_OP(%ebp)
    je .Ljobs_queue_named
    cmpl $TASK_QUERY_OP, JOB_OPTION_OP(%ebp)
    je .Ljobs_query_named
    cmpl $TASK_END_OP, JOB_OPTION_OP(%ebp)
    je .Ljobs_end_named
    movl $0, TASK_NAME_LENGTH(%ebx)
    jobs_text deleted
    jmp .Ljobs_handled
.Ljobs_query_named:
    call .Ljobs_print_task
    jmp .Ljobs_handled
.Ljobs_end_named:
    leal JOB_NAME(%ebx), %esi
    movl TASK_NAME_LENGTH(%ebx), %ecx
    movl $JOB_CLASS_TASK, %edx
    call .Ljobs_find_active_name
    testl %eax, %eax
    jz .Ljobs_no_running
    movl %eax, %ebx
.Ljobs_try_stop:
    cmpl $JOB_QUEUED, JOB_STATE(%ebx)
    je .Ljobs_stop_command
    cmpl $JOB_RUNNING, JOB_STATE(%ebx)
    jne .Ljobs_no_running
.Ljobs_stop_command:
    call .Ljobs_stop_record
    call .Ljobs_print_record
    jmp .Ljobs_handled
.Ljobs_queue_named:
    call .Ljobs_enqueue
    testl %eax, %eax
    jz .Ljobs_queue_error
    movl %eax, %ebx
    call .Ljobs_print_record
    jmp .Ljobs_handled

.Ljobs_create_task:
    cmpl $0, JOB_OPTION_PATH_LENGTH(%ebp)
    je .Ljobs_usage
    testl $2, JOB_OPTION_FLAGS(%ebp)
    jz .Ljobs_create_untimed
    cmpl $0, JOB_OPTION_MINUTE(%ebp)
    jl .Ljobs_usage
    jmp .Ljobs_create_slot
.Ljobs_create_untimed:
    cmpl $0, JOB_OPTION_MINUTE(%ebp)
    jge .Ljobs_usage
.Ljobs_create_slot:
    testl %eax, %eax
    jz .Ljobs_create_free
    testl $1, JOB_OPTION_FLAGS(%ebp)
    jz .Ljobs_duplicate_task
    jmp .Ljobs_create_path
.Ljobs_create_free:
    movl %edx, %eax
    testl %eax, %eax
    jz .Ljobs_full_tasks
.Ljobs_create_path:
    movl %eax, %ebx
    movl JOB_OPTION_PATH(%ebp), %esi
    movl JOB_OPTION_PATH_LENGTH(%ebp), %ecx
    leal JOB_OPTION_BUFFER(%ebp), %eax
    call boot_terminal_find_batch_path
    testl %eax, %eax
    jz .Ljobs_missing_script
    movl JOB_OPTION_MINUTE(%ebp), %eax
    movl %eax, TASK_MINUTE(%ebx)
    movl $0, TASK_FIRED(%ebx)
    movl $JOB_CLASS_TASK, TASK_CLASS(%ebx)
    movl JOB_OPTION_NAME(%ebp), %esi
    movl JOB_OPTION_NAME_LENGTH(%ebp), %ecx
    movl %ecx, TASK_NAME_LENGTH(%ebx)
    leal JOB_NAME(%ebx), %edi
    cld
.Ljobs_lower_name:
    lodsb
    cmpb $65, %al
    jb .Ljobs_write_name
    cmpb $90, %al
    ja .Ljobs_write_name
    orb $32, %al
.Ljobs_write_name:
    stosb
    decl %ecx
    jnz .Ljobs_lower_name
    movb $0, (%edi)
    leal JOB_OPTION_BUFFER + 4(%ebp), %esi
    movl JOB_OPTION_BUFFER(%ebp), %ecx
    movl %ecx, TASK_PATH_LENGTH(%ebx)
    leal JOB_PATH(%ebx), %edi
    rep movsb
    jobs_text created
    call .Ljobs_print_task
    jmp .Ljobs_handled

.Ljobs_usage:
    jobs_text usage, boot_terminal_pipeline_diagnostic
    jmp .Ljobs_handled
.Ljobs_missing_task:
    jobs_text missing_task, boot_terminal_pipeline_diagnostic
    jmp .Ljobs_handled
.Ljobs_missing_script:
    jobs_text missing_script, boot_terminal_pipeline_diagnostic
    jmp .Ljobs_handled
.Ljobs_duplicate_task:
    jobs_text duplicate_task, boot_terminal_pipeline_diagnostic
    jmp .Ljobs_handled
.Ljobs_full_tasks:
    jobs_text full_tasks, boot_terminal_pipeline_diagnostic
    jmp .Ljobs_handled
.Ljobs_no_running:
    jobs_text no_running, boot_terminal_pipeline_diagnostic
    jmp .Ljobs_handled
.Ljobs_queue_error:
    jobs_text queue_error, boot_terminal_pipeline_diagnostic
.Ljobs_handled:
    movl $1, %eax
.Ljobs_command_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Called by the serialized GUI idle loop. A zero return needs no redraw.
boot_terminal_jobs_poll:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    cmpl $0, BATCH_DEPTH
    jne .Ljobs_poll_idle
    call boot_get_ticks
    movl %eax, %ebp
    subl JOB_WAKE, %eax
    cmpl $0, %eax
    jl .Ljobs_poll_idle
    leal JOB_QUANTUM_TICKS(%ebp), %eax
    movl %eax, JOB_WAKE
    call .Ljobs_clock
    movl JOB_ACTIVE, %ebx
    testl %ebx, %ebx
    jnz .Ljobs_continue
    call .Ljobs_next_queued
    movl %eax, %ebx
    testl %ebx, %ebx
    jz .Ljobs_poll_idle
    movl %ebx, JOB_ACTIVE
    movl $JOB_RUNNING, JOB_STATE(%ebx)
    movl $0, BATCH_JOB_FAILED
    movl $0, BATCH_JOB_INTERRUPTED
    movl $JOB_CONTEXT, %eax
    call .Ljobs_save_context
    movl $1, JOB_CONTEXT + JOB_CTX_CWD
    movw $47, JOB_CONTEXT + JOB_CTX_CWD + 4
    movl $0, JOB_CONTEXT + JOB_CTX_SCOPE_COUNT
    movl $0, JOB_CONTEXT + JOB_CTX_SCOPE_FLOOR
    movl $0, JOB_CONTEXT + JOB_CTX_BATCH_FLOOR
    movl $0, JOB_CONTEXT + JOB_CTX_PATH_DEPTH
    movl $0, JOB_STEPS
    movl $1, JOB_ECHO
    movl $0, BATCH_JOB_QUANTUM
    jmp .Ljobs_run_quantum
.Ljobs_continue:
    movl $1, BATCH_JOB_QUANTUM
.Ljobs_run_quantum:
    movl $JOB_SHELL_CONTEXT, %eax
    call .Ljobs_save_context
    movl $JOB_CONTEXT, %eax
    call .Ljobs_restore_context
    pushl BATCH_STEPS
    pushl BATCH_ECHO
    pushl TERM_TRACE_REMAINING
    movl $TERM_TRACE_BYTES, TERM_TRACE_REMAINING
    movl JOB_STEPS, %eax
    movl %eax, BATCH_STEPS
    movl JOB_ECHO, %eax
    movl %eax, BATCH_ECHO
    movl $1, BATCH_JOB_ACTIVE
    cmpl $0, BATCH_JOB_QUANTUM
    je .Ljobs_start_batch
    movl $1, BATCH_DEPTH
    call boot_terminal_batch_resume_job
    jmp .Ljobs_after_batch
.Ljobs_start_batch:
    call .Ljobs_print_record
    movl JOB_PATH_LENGTH(%ebx), %ecx
    leal 2(%ecx), %eax
    movl %eax, JOB_COMMAND
    movb $34, JOB_COMMAND + 4
    leal JOB_PATH(%ebx), %esi
    movl $(JOB_COMMAND + 5), %edi
    cld
    rep movsb
    movb $34, (%edi)
    movl $JOB_COMMAND, %eax
    call boot_terminal_execute_pipeline
    cmpl $0, BATCH_DEPTH
    jne .Ljobs_after_batch
    movl $1, BATCH_JOB_FAILED       # No batch frame was opened.
.Ljobs_after_batch:
    movl BATCH_DEPTH, %ebp
    movl $0, BATCH_DEPTH
    movl $0, BATCH_JOB_ACTIVE
    movl BATCH_STEPS, %eax
    movl %eax, JOB_STEPS
    movl BATCH_ECHO, %eax
    movl %eax, JOB_ECHO
    movl $JOB_CONTEXT, %eax
    call .Ljobs_save_context
    movl $JOB_SHELL_CONTEXT, %eax
    call .Ljobs_restore_context
    cmpl $JOB_RUNNING, JOB_STATE(%ebx)
    jne .Ljobs_quantum_done        # A shell command stopped this job.
    testl %ebp, %ebp
    jnz .Ljobs_quantum_done
    movl $0, JOB_ACTIVE
    movl $JOB_COMPLETED, %eax
    cmpl $0, BATCH_JOB_FAILED
    je .Ljobs_exit_status
    movl $JOB_FAILED, %eax
.Ljobs_exit_status:
    cmpl $0, BATCH_JOB_INTERRUPTED
    je .Ljobs_finish_record
    movl $JOB_STOPPED, %eax
.Ljobs_finish_record:
    movl %eax, JOB_STATE(%ebx)
    call .Ljobs_print_record
.Ljobs_quantum_done:
    popl TERM_TRACE_REMAINING
    popl BATCH_ECHO
    popl BATCH_STEPS
    movl $1, %eax
    jmp .Ljobs_poll_return
.Ljobs_poll_idle:
    xorl %eax, %eax
.Ljobs_poll_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Idle Ctrl+C can cancel a suspended active frame immediately.
boot_terminal_jobs_interrupt:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl JOB_ACTIVE, %ebx
    testl %ebx, %ebx
    jz .Ljobs_interrupt_done
    call .Ljobs_stop_record
    call .Ljobs_print_record
    movl $1, %eax
.Ljobs_interrupt_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Ljobs_stop_record:
    movl $JOB_STOPPED, JOB_STATE(%ebx)
    cmpl JOB_ACTIVE, %ebx
    jne .Ljobs_stop_done
    movl $0, JOB_ACTIVE
.Ljobs_stop_done:
    ret

# When the terminal is visible, check timed tasks for the next local HH:mm
# match. ONCE entries fire only once per definition and booted guest session.
.Ljobs_clock:
    movl %ebp, %eax
    subl JOB_CLOCK_WAKE, %eax
    jl .Ljobs_clock_done
    leal JOB_CLOCK_TICKS(%ebp), %eax
    movl %eax, JOB_CLOCK_WAKE
    movl $TASKS, %ebx
.Ljobs_clock_probe:
    cmpl $(TASKS + TASK_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_clock_done
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    je .Ljobs_clock_probe_next
    cmpl $0, TASK_MINUTE(%ebx)
    jl .Ljobs_clock_probe_next
    cmpl $0, TASK_FIRED(%ebx)
    je .Ljobs_clock_read
.Ljobs_clock_probe_next:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_clock_probe
.Ljobs_clock_read:
    call boot_rtc_read_time
    cmpl $-1, %eax
    je .Ljobs_clock_done
    movl %eax, %edx
    shrl $16, %eax
    imull $60, %eax
    movzbl %dh, %edx
    addl %edx, %eax
    movl %eax, %edi
.Ljobs_clock_task:
    cmpl $(TASKS + TASK_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_clock_done
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    je .Ljobs_clock_next
    cmpl TASK_MINUTE(%ebx), %edi
    jne .Ljobs_clock_next
    cmpl $0, TASK_FIRED(%ebx)
    jne .Ljobs_clock_next
    movl %ebx, %eax
    call .Ljobs_enqueue
    testl %eax, %eax
    jz .Ljobs_clock_next
    movl $1, TASK_FIRED(%ebx)
.Ljobs_clock_next:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_clock_task
.Ljobs_clock_done:
    ret

# EAX points to a task or service definition. Retain finished jobs until the
# oldest one must be reused. Only one active job can own a name in each class.
.Ljobs_enqueue:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    leal JOB_NAME(%eax), %esi
    movl TASK_NAME_LENGTH(%eax), %ecx
    movl TASK_CLASS(%eax), %edx
    call .Ljobs_find_active_name
    testl %eax, %eax
    jnz .Ljobs_enqueue_none
    movl $JOBS, %edi
.Ljobs_enqueue_slot:
    cmpl $(JOBS + JOB_COUNT * JOB_RECORD_BYTES), %edi
    jae .Ljobs_enqueue_chosen
    cmpl $0, JOB_STATE(%edi)
    je .Ljobs_enqueue_empty
    cmpl $JOB_COMPLETED, JOB_STATE(%edi)
    jb .Ljobs_enqueue_next
    testl %eax, %eax
    jz .Ljobs_enqueue_oldest
    movl JOB_ID(%edi), %edx
    cmpl JOB_ID(%eax), %edx
    jge .Ljobs_enqueue_next
.Ljobs_enqueue_oldest:
    movl %edi, %eax
.Ljobs_enqueue_next:
    addl $JOB_RECORD_BYTES, %edi
    jmp .Ljobs_enqueue_slot
.Ljobs_enqueue_empty:
    movl %edi, %eax
.Ljobs_enqueue_chosen:
    testl %eax, %eax
    jz .Ljobs_enqueue_none
    incl JOB_SERIAL
    jns .Ljobs_enqueue_id
    movl $1, JOB_SERIAL
.Ljobs_enqueue_id:
    movl JOB_SERIAL, %edx
    movl %edx, JOB_ID(%eax)
    movl TASK_NAME_LENGTH(%ebx), %edx
    movl %edx, JOB_NAME_LENGTH(%eax)
    movl TASK_PATH_LENGTH(%ebx), %edx
    movl %edx, JOB_PATH_LENGTH(%eax)
    movl TASK_CLASS(%ebx), %edx
    movl %edx, JOB_CLASS(%eax)
    leal JOB_NAME(%ebx), %esi
    leal JOB_NAME(%eax), %edi
    movl $((JOB_NAME_BYTES + FS_PATH_MAX) / 4), %ecx
    cld
    rep movsl
    movl $JOB_QUEUED, JOB_STATE(%eax)
    jmp .Ljobs_enqueue_return
.Ljobs_enqueue_none:
    xorl %eax, %eax
.Ljobs_enqueue_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Ljobs_next_queued:
    movl $JOBS, %edx
    xorl %eax, %eax
.Ljobs_next_record:
    cmpl $(JOBS + JOB_COUNT * JOB_RECORD_BYTES), %edx
    jae .Ljobs_next_done
    cmpl $JOB_QUEUED, JOB_STATE(%edx)
    jne .Ljobs_next_record_step
    testl %eax, %eax
    jz .Ljobs_next_smallest
    movl JOB_ID(%edx), %ecx
    cmpl JOB_ID(%eax), %ecx
    jae .Ljobs_next_record_step
.Ljobs_next_smallest:
    movl %edx, %eax
.Ljobs_next_record_step:
    addl $JOB_RECORD_BYTES, %edx
    jmp .Ljobs_next_record
.Ljobs_next_done:
    ret

# ESI/ECX names a task. EAX returns the match and EDX the first free slot.
.Ljobs_find_task:
    pushl %ebx
    pushl %edi
    pushl $0
    movl $TASKS, %ebx
.Ljobs_find_task_record:
    cmpl $(TASKS + TASK_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_find_task_none
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    jne .Ljobs_find_task_match
    cmpl $0, (%esp)
    jne .Ljobs_find_task_step
    movl %ebx, (%esp)
    jmp .Ljobs_find_task_step
.Ljobs_find_task_match:
    cmpl TASK_NAME_LENGTH(%ebx), %ecx
    jne .Ljobs_find_task_step
    leal JOB_NAME(%ebx), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Ljobs_find_task_found
.Ljobs_find_task_step:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_find_task_record
.Ljobs_find_task_found:
    movl %ebx, %eax
    jmp .Ljobs_find_task_done
.Ljobs_find_task_none:
    xorl %eax, %eax
.Ljobs_find_task_done:
    popl %edx
    popl %edi
    popl %ebx
    ret

# ESI/ECX is the case-insensitive name, EDX the task or service class.
.Ljobs_find_active_name:
    pushl %ebx
    pushl %edi
    pushl %edx
    movl $JOBS, %ebx
.Ljobs_find_active_record:
    cmpl $(JOBS + JOB_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Ljobs_find_active_none
    movl JOB_STATE(%ebx), %eax
    decl %eax
    cmpl $1, %eax
    ja .Ljobs_find_active_step
    movl (%esp), %eax
    cmpl JOB_CLASS(%ebx), %eax
    jne .Ljobs_find_active_step
    cmpl JOB_NAME_LENGTH(%ebx), %ecx
    jne .Ljobs_find_active_step
    leal JOB_NAME(%ebx), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Ljobs_find_active_found
.Ljobs_find_active_step:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Ljobs_find_active_record
.Ljobs_find_active_found:
    movl %ebx, %eax
    jmp .Ljobs_find_active_done
.Ljobs_find_active_none:
    xorl %eax, %eax
.Ljobs_find_active_done:
    popl %edx
    popl %edi
    popl %ebx
    ret

.Ljobs_read_id:
    xorl %eax, %eax
    testl %ecx, %ecx
    jz .Ljobs_read_id_bad
.Ljobs_read_id_byte:
    movzbl (%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Ljobs_read_id_bad
    imull $10, %eax
    jo .Ljobs_read_id_bad
    addl %edx, %eax
    jo .Ljobs_read_id_bad
    incl %esi
    decl %ecx
    jnz .Ljobs_read_id_byte
    ret
.Ljobs_read_id_bad:
    xorl %eax, %eax
    ret

.Ljobs_read_time:
    cmpl $5, %ecx
    jne .Ljobs_bad_time
    cmpb $58, 2(%esi)
    jne .Ljobs_bad_time
    call .Ljobs_read_pair
    cmpl $23, %eax
    ja .Ljobs_bad_time
    movl %eax, %edi
    addl $3, %esi
    call .Ljobs_read_pair
    cmpl $59, %eax
    ja .Ljobs_bad_time
    imull $60, %edi
    addl %edi, %eax
    ret
.Ljobs_read_pair:
    movzbl (%esi), %eax
    subl $48, %eax
    cmpl $9, %eax
    ja .Ljobs_bad_time
    movzbl 1(%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Ljobs_bad_time
    imull $10, %eax
    addl %edx, %eax
    ret
.Ljobs_bad_time:
    movl $-1, %eax
    ret

.Ljobs_print_record:
    movl JOB_ID(%ebx), %eax
    call .Ljobs_print_number
    movl JOB_STATE(%ebx), %eax
    movl BOOT_LOAD_ADDRESS + (.Ljobs_states - multiboot_header)(,%eax,8), %esi
    addl $BOOT_LOAD_ADDRESS, %esi
    movl BOOT_LOAD_ADDRESS + (.Ljobs_states + 4 - multiboot_header)(,%eax,8), %ecx
    call boot_terminal_write
    cmpl $JOB_CLASS_SERVICE, JOB_CLASS(%ebx)
    jne .Ljobs_print_record_name
    jobs_text service_prefix
.Ljobs_print_record_name:
    leal JOB_NAME(%ebx), %esi
    movl JOB_NAME_LENGTH(%ebx), %ecx
    call boot_terminal_write
    jobs_text tab
    leal JOB_PATH(%ebx), %esi
    movl JOB_PATH_LENGTH(%ebx), %ecx
    call boot_terminal_write
    jmp boot_terminal_newline

.Ljobs_print_task:
    leal JOB_NAME(%ebx), %esi
    movl TASK_NAME_LENGTH(%ebx), %ecx
    call boot_terminal_write
    jobs_text tab
    leal JOB_PATH(%ebx), %esi
    movl TASK_PATH_LENGTH(%ebx), %ecx
    call boot_terminal_write
    movl TASK_MINUTE(%ebx), %eax
    testl %eax, %eax
    jns .Ljobs_print_timed
    jobs_text on_demand
    jmp boot_terminal_newline
.Ljobs_print_timed:
    jobs_text once_at
    movl TASK_MINUTE(%ebx), %eax
    xorl %edx, %edx
    movl $60, %ecx
    divl %ecx
    subl $5, %esp
    movl %esp, %edi
    pushl %edx
    call .Ljobs_two_digits
    popl %eax
    movb $58, (%edi)
    incl %edi
    call .Ljobs_two_digits
    movl %esp, %esi
    movl $5, %ecx
    call boot_terminal_write
    addl $5, %esp
    jmp boot_terminal_newline
.Ljobs_two_digits:
    xorl %edx, %edx
    movl $10, %ecx
    divl %ecx
    addb $48, %al
    addb $48, %dl
    movb %al, (%edi)
    movb %dl, 1(%edi)
    addl $2, %edi
    ret

.Ljobs_print_number:
    subl $12, %esp
    leal 12(%esp), %esi
    movl $10, %ecx
.Ljobs_num_digit:
    xorl %edx, %edx
    divl %ecx
    addb $48, %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Ljobs_num_digit
    leal 12(%esp), %ecx
    subl %esi, %ecx
    call boot_terminal_write
    addl $12, %esp
    ret

.Ljobs_save_context:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    leal JOB_CTX_CWD(%ebx), %edi
    movl $CMD_CWD, %esi
    movl $(CMD_PATH_BYTES / 4), %ecx
    cld
    rep movsl
    movl $ENV_TABLE, %esi
    movl $(ENV_TABLE_SIZE / 4), %ecx
    rep movsl
    movl ENV_SCOPE_COUNT, %eax
    movl %eax, JOB_CTX_SCOPE_COUNT(%ebx)
    movl INVOCATION_SCOPE_FLOOR, %edx
    movl %edx, JOB_CTX_SCOPE_FLOOR(%ebx)
    movl INVOCATION_BATCH_FLOOR, %edx
    movl %edx, JOB_CTX_BATCH_FLOOR(%ebx)
    leal JOB_CTX_SCOPE_OWNERS(%ebx), %edi
    movl $ENV_SCOPE_OWNER, %esi
    movl %eax, %ecx
    rep movsl
    leal JOB_CTX_SCOPES(%ebx), %edi
    movl $ENV_SCOPES, %esi
    imull $(ENV_TABLE_SIZE / 4), %eax, %ecx
    rep movsl
    movl SESSION_PATH_DEPTH, %eax
    movl %eax, JOB_CTX_PATH_DEPTH(%ebx)
    leal JOB_CTX_PATHS(%ebx), %edi
    movl $SESSION_PATH_STACK, %esi
    imull $(CMD_PATH_BYTES / 4), %eax, %ecx
    rep movsl
    popl %edi
    popl %esi
    popl %ebx
    ret

.Ljobs_restore_context:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    leal JOB_CTX_CWD(%ebx), %esi
    movl $CMD_CWD, %edi
    movl $(CMD_PATH_BYTES / 4), %ecx
    cld
    rep movsl
    movl $ENV_TABLE, %edi
    movl $(ENV_TABLE_SIZE / 4), %ecx
    rep movsl
    movl JOB_CTX_SCOPE_COUNT(%ebx), %eax
    movl %eax, ENV_SCOPE_COUNT
    movl JOB_CTX_SCOPE_FLOOR(%ebx), %edx
    movl %edx, INVOCATION_SCOPE_FLOOR
    movl JOB_CTX_BATCH_FLOOR(%ebx), %edx
    movl %edx, INVOCATION_BATCH_FLOOR
    leal JOB_CTX_SCOPE_OWNERS(%ebx), %esi
    movl $ENV_SCOPE_OWNER, %edi
    movl %eax, %ecx
    rep movsl
    leal JOB_CTX_SCOPES(%ebx), %esi
    movl $ENV_SCOPES, %edi
    imull $(ENV_TABLE_SIZE / 4), %eax, %ecx
    rep movsl
    movl JOB_CTX_PATH_DEPTH(%ebx), %eax
    movl %eax, SESSION_PATH_DEPTH
    leal JOB_CTX_PATHS(%ebx), %esi
    movl $SESSION_PATH_STACK, %edi
    imull $(CMD_PATH_BYTES / 4), %eax, %ecx
    rep movsl
    popl %edi
    popl %esi
    popl %ebx
    ret

.Ljobs_word_list: .asciz "tasklist"
.Ljobs_word_kill: .asciz "taskkill"
.Ljobs_word_tasks: .asciz "schtasks"
.Ljobs_word_create: .asciz "/create"
.Ljobs_word_run: .asciz "/run"
.Ljobs_word_query: .asciz "/query"
.Ljobs_word_end: .asciz "/end"
.Ljobs_word_delete: .asciz "/delete"
.Ljobs_word_tn: .asciz "/tn"
.Ljobs_word_tr: .asciz "/tr"
.Ljobs_word_sc: .asciz "/sc"
.Ljobs_word_st: .asciz "/st"
.Ljobs_word_once: .asciz "once"
.Ljobs_word_force: .asciz "/f"
.Ljobs_word_pid: .asciz "/pid"

.Ljobs_msg_usage: .ascii "Use TASKLIST, TASKKILL [/F] /PID id or SCHTASKS /CREATE|/QUERY|/RUN|/END|/DELETE. Type HELP for options.\n"
.Ljobs_msg_usage_end:
.Ljobs_msg_header: .ascii "ID  STATE  TASK  SCRIPT\n"
.Ljobs_msg_header_end:
.Ljobs_msg_created: .ascii "Task registered.\n"
.Ljobs_msg_created_end:
.Ljobs_msg_deleted: .ascii "Task deleted.\n"
.Ljobs_msg_deleted_end:
.Ljobs_msg_missing_task: .ascii "Task not found.\n"
.Ljobs_msg_missing_task_end:
.Ljobs_msg_missing_script: .ascii "Guest .bat script not found.\n"
.Ljobs_msg_missing_script_end:
.Ljobs_msg_duplicate_task: .ascii "Task name already exists. Use /F to replace it.\n"
.Ljobs_msg_duplicate_task_end:
.Ljobs_msg_full_tasks: .ascii "The guest task table is full.\n"
.Ljobs_msg_full_tasks_end:
.Ljobs_msg_no_running: .ascii "No matching queued or running job.\n"
.Ljobs_msg_no_running_end:
.Ljobs_msg_queue_error: .ascii "The job is already active or the guest queue is full.\n"
.Ljobs_msg_queue_error_end:
.Ljobs_msg_tab: .ascii "  "
.Ljobs_msg_tab_end:
.Ljobs_msg_service_prefix: .ascii "svc:"
.Ljobs_msg_service_prefix_end:
.Ljobs_msg_on_demand: .ascii "  on demand"
.Ljobs_msg_on_demand_end:
.Ljobs_msg_once_at: .ascii "  ONCE at "
.Ljobs_msg_once_at_end:

.Ljobs_state_queued: .ascii "  Queued  "
.Ljobs_state_queued_end:
.Ljobs_state_running: .ascii "  Running  "
.Ljobs_state_running_end:
.Ljobs_state_completed: .ascii "  Completed  "
.Ljobs_state_completed_end:
.Ljobs_state_stopped: .ascii "  Stopped  "
.Ljobs_state_stopped_end:
.Ljobs_state_failed: .ascii "  Failed  "
.Ljobs_state_failed_end:
.balign 4
.Ljobs_states:
    .long 0, 0
    .long .Ljobs_state_queued - multiboot_header, .Ljobs_state_queued_end - .Ljobs_state_queued
    .long .Ljobs_state_running - multiboot_header, .Ljobs_state_running_end - .Ljobs_state_running
    .long .Ljobs_state_completed - multiboot_header, .Ljobs_state_completed_end - .Ljobs_state_completed
    .long .Ljobs_state_stopped - multiboot_header, .Ljobs_state_stopped_end - .Ljobs_state_stopped
    .long .Ljobs_state_failed - multiboot_header, .Ljobs_state_failed_end - .Ljobs_state_failed

.Ljob_records: .zero JOB_COUNT * JOB_RECORD_BYTES
.Ljob_tasks: .zero TASK_COUNT * JOB_RECORD_BYTES
.Ljob_active: .long 0
.Ljob_serial: .long 0
.Ljob_wake: .long 0
.Ljob_clock_wake: .long 0
.Ljob_steps: .long 0
.Ljob_echo: .long 1
.Ljob_executing: .long 0
.Ljob_quantum: .long 0
.Ljob_failed: .long 0
.Ljob_interrupted: .long 0
.Ljob_command: .zero FS_PATH_MAX + 8
.Ljob_frames: .zero BATCH_FRAME_BYTES * BATCH_MAX_DEPTH
.Ljob_context: .zero JOB_CTX_BYTES
.Ljob_shell_context: .zero JOB_CTX_BYTES
