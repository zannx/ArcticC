.section .text
.code32

.set SERVICE_COUNT, 8
.set SERVICE_DELETE_PENDING, 8
.set SERVICE_CREATE_OP, 1
.set SERVICE_START_OP, 2
.set SERVICE_QUERY_OP, 3
.set SERVICE_STOP_OP, 4
.set SERVICE_DELETE_OP, 5
.set SERVICE_DEFINITIONS, BOOT_LOAD_ADDRESS + (.Lsvc_definitions - multiboot_header)

.set SVC_OP, -16
.set SVC_NAME, -20
.set SVC_NAME_LENGTH, -24
.set SVC_SLOT, -28
.set SVC_FREE_SLOT, -32
.set SVC_PATH, -36
.set SVC_PATH_LENGTH, -40
.set SVC_BUFFER, SVC_PATH_LENGTH - CMD_PATH_BYTES
.set SVC_LOCALS, -SVC_BUFFER - 12

.globl boot_terminal_execute_services

.macro service_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lsvc_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro service_text name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lsvc_msg_\name - multiboot_header)), %esi
    movl $(.Lsvc_msg_\name\()_end - .Lsvc_msg_\name), %ecx
    call \routine
.endm

# Services are session-scoped definitions in their own namespace. Their .bat
# jobs share the cooperative queue with tasks, but have a distinct job class.
boot_terminal_execute_services:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $SVC_LOCALS, %esp
    service_word sc
    jz .Lsvc_unknown
    call .Lsvc_reap_deleted
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lsvc_usage
    movl $SERVICE_CREATE_OP, %ebx
    service_word create
    jnz .Lsvc_read_name
    incl %ebx
    service_word start
    jnz .Lsvc_read_name
    incl %ebx
    service_word query
    jnz .Lsvc_read_name
    incl %ebx
    service_word stop
    jnz .Lsvc_read_name
    incl %ebx
    service_word delete
    jz .Lsvc_usage
.Lsvc_read_name:
    movl %ebx, SVC_OP(%ebp)
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lsvc_unnamed
    js .Lsvc_usage
    testl %ecx, %ecx
    jz .Lsvc_usage
    cmpl $(JOB_NAME_BYTES - 1), %ecx
    ja .Lsvc_usage
    movl %esi, %eax
    leal (%esi,%ecx), %edx
.Lsvc_name_byte:
    cmpl %edx, %eax
    jae .Lsvc_name_save
    movb (%eax), %cl
    cmpb $32, %cl
    jb .Lsvc_usage
    cmpb $127, %cl
    je .Lsvc_usage
    cmpb $47, %cl
    je .Lsvc_usage
    cmpb $92, %cl
    je .Lsvc_usage
    incl %eax
    jmp .Lsvc_name_byte
.Lsvc_name_save:
    movl %edx, %ecx
    subl %esi, %ecx
    movl %esi, SVC_NAME(%ebp)
    movl %ecx, SVC_NAME_LENGTH(%ebp)
    call .Lsvc_find
    movl %eax, SVC_SLOT(%ebp)
    movl %edx, SVC_FREE_SLOT(%ebp)
    cmpl $SERVICE_CREATE_OP, SVC_OP(%ebp)
    je .Lsvc_create
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lsvc_usage
    movl SVC_SLOT(%ebp), %ebx
    testl %ebx, %ebx
    jz .Lsvc_missing
    cmpl $SERVICE_QUERY_OP, SVC_OP(%ebp)
    je .Lsvc_query_one
    cmpl $SERVICE_START_OP, SVC_OP(%ebp)
    je .Lsvc_start
    cmpl $SERVICE_STOP_OP, SVC_OP(%ebp)
    je .Lsvc_stop
    jmp .Lsvc_delete

.Lsvc_unnamed:
    cmpl $SERVICE_QUERY_OP, SVC_OP(%ebp)
    jne .Lsvc_usage
    movl $SERVICE_DEFINITIONS, %ebx
    xorl %edi, %edi
.Lsvc_list:
    cmpl $(SERVICE_DEFINITIONS + SERVICE_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Lsvc_list_finish
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    je .Lsvc_list_next
    incl %edi
    call .Lsvc_print
.Lsvc_list_next:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Lsvc_list
.Lsvc_list_finish:
    testl %edi, %edi
    jnz .Lsvc_handled
    service_text empty
    jmp .Lsvc_handled
.Lsvc_query_one:
    call .Lsvc_print
    jmp .Lsvc_handled

.Lsvc_create:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lsvc_usage
    service_word binpath
    jz .Lsvc_joined_path
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lsvc_usage
    jmp .Lsvc_parse_path
.Lsvc_joined_path:
    cmpl $8, %ecx              # Also accept BINPATH=script.bat.
    jbe .Lsvc_usage
    pushl %ecx
    movl $8, %ecx
    service_word binpath
    popl %ecx
    jz .Lsvc_usage
    addl $8, %esi
    subl $8, %ecx
.Lsvc_parse_path:
    cmpl $4, %ecx
    jb .Lsvc_usage
    movl -4(%esi,%ecx), %eax
    orl $0x20202000, %eax
    cmpl $0x7461622e, %eax
    jne .Lsvc_usage
    movl %esi, SVC_PATH(%ebp)
    movl %ecx, SVC_PATH_LENGTH(%ebp)
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lsvc_usage
    cmpl $0, SVC_SLOT(%ebp)
    jne .Lsvc_exists
    movl SVC_FREE_SLOT(%ebp), %ebx
    testl %ebx, %ebx
    jz .Lsvc_full
    movl SVC_PATH(%ebp), %esi
    movl SVC_PATH_LENGTH(%ebp), %ecx
    leal SVC_BUFFER(%ebp), %eax
    call boot_terminal_find_batch_path
    testl %eax, %eax
    jz .Lsvc_missing_script
    movl $0, SERVICE_DELETE_PENDING(%ebx)
    movl $JOB_CLASS_SERVICE, TASK_CLASS(%ebx)
    movl SVC_BUFFER(%ebp), %ecx
    movl %ecx, TASK_PATH_LENGTH(%ebx)
    leal SVC_BUFFER + 4(%ebp), %esi
    leal JOB_PATH(%ebx), %edi
    cld
    rep movsb
    movl SVC_NAME(%ebp), %esi
    movl SVC_NAME_LENGTH(%ebp), %ecx
    movl %ecx, TASK_NAME_LENGTH(%ebx)
    leal JOB_NAME(%ebx), %edi
.Lsvc_copy_name:
    lodsb
    cmpb $65, %al
    jb .Lsvc_store_name_byte
    cmpb $90, %al
    ja .Lsvc_store_name_byte
    orb $32, %al
.Lsvc_store_name_byte:
    stosb
    decl %ecx
    jnz .Lsvc_copy_name
    movb $0, (%edi)
    service_text created
    jmp .Lsvc_query_one

.Lsvc_start:
    cmpl $0, SERVICE_DELETE_PENDING(%ebx)
    jne .Lsvc_pending
    call .Lsvc_active
    testl %eax, %eax
    jnz .Lsvc_already_active
    movl %ebx, %eax
    call .Ljobs_enqueue
    testl %eax, %eax
    jz .Lsvc_queue_full
    jmp .Lsvc_query_one
.Lsvc_stop:
    call .Lsvc_active
    testl %eax, %eax
    jz .Lsvc_not_active
    pushl %ebx
    movl %eax, %ebx
    call .Ljobs_stop_record
    popl %ebx
    call .Lsvc_print
    cmpl $0, SERVICE_DELETE_PENDING(%ebx)
    je .Lsvc_handled
    jmp .Lsvc_remove
.Lsvc_delete:
    call .Lsvc_active
    testl %eax, %eax
    jz .Lsvc_remove
    movl $1, SERVICE_DELETE_PENDING(%ebx)
    service_text marked
    jmp .Lsvc_query_one
.Lsvc_remove:
    movl $0, TASK_NAME_LENGTH(%ebx)
    service_text deleted
    jmp .Lsvc_handled

.Lsvc_usage:
    service_text usage, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_missing:
    service_text missing, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_missing_script:
    service_text missing_script, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_exists:
    service_text exists, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_full:
    service_text full, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_pending:
    service_text pending_error, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_already_active:
    service_text already_active, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_query_one
.Lsvc_not_active:
    service_text not_active, boot_terminal_pipeline_diagnostic
    jmp .Lsvc_handled
.Lsvc_queue_full:
    service_text queue_full, boot_terminal_pipeline_diagnostic
.Lsvc_handled:
    movl $1, %eax
    jmp .Lsvc_return
.Lsvc_unknown:
    xorl %eax, %eax
.Lsvc_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# ESI/ECX names a service. EAX returns the definition and EDX a free slot.
.Lsvc_find:
    pushl %ebx
    pushl %edi
    pushl $0
    movl $SERVICE_DEFINITIONS, %ebx
.Lsvc_find_record:
    cmpl $(SERVICE_DEFINITIONS + SERVICE_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Lsvc_find_missing
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    jne .Lsvc_find_check
    cmpl $0, (%esp)
    jne .Lsvc_find_next
    movl %ebx, (%esp)
    jmp .Lsvc_find_next
.Lsvc_find_check:
    cmpl TASK_NAME_LENGTH(%ebx), %ecx
    jne .Lsvc_find_next
    leal JOB_NAME(%ebx), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lsvc_find_match
.Lsvc_find_next:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Lsvc_find_record
.Lsvc_find_match:
    movl %ebx, %eax
    jmp .Lsvc_find_done
.Lsvc_find_missing:
    xorl %eax, %eax
.Lsvc_find_done:
    popl %edx
    popl %edi
    popl %ebx
    ret

.Lsvc_active:
    leal JOB_NAME(%ebx), %esi
    movl TASK_NAME_LENGTH(%ebx), %ecx
    movl $JOB_CLASS_SERVICE, %edx
    jmp .Ljobs_find_active_name

.Lsvc_reap_deleted:
    pushl %ebx
    movl $SERVICE_DEFINITIONS, %ebx
.Lsvc_reap_next:
    cmpl $(SERVICE_DEFINITIONS + SERVICE_COUNT * JOB_RECORD_BYTES), %ebx
    jae .Lsvc_reap_done
    cmpl $0, TASK_NAME_LENGTH(%ebx)
    je .Lsvc_reap_step
    cmpl $0, SERVICE_DELETE_PENDING(%ebx)
    je .Lsvc_reap_step
    call .Lsvc_active
    testl %eax, %eax
    jnz .Lsvc_reap_step
    movl $0, TASK_NAME_LENGTH(%ebx)
.Lsvc_reap_step:
    addl $JOB_RECORD_BYTES, %ebx
    jmp .Lsvc_reap_next
.Lsvc_reap_done:
    popl %ebx
    ret

.Lsvc_print:
    pushl %edi
    call .Lsvc_active
    movl %eax, %edi
    service_text service
    leal JOB_NAME(%ebx), %esi
    movl TASK_NAME_LENGTH(%ebx), %ecx
    call boot_terminal_write
    testl %edi, %edi
    jz .Lsvc_print_stopped
    cmpl $JOB_RUNNING, JOB_STATE(%edi)
    je .Lsvc_print_running
    service_text start_pending
    jmp .Lsvc_print_path
.Lsvc_print_running:
    service_text running
    jmp .Lsvc_print_path
.Lsvc_print_stopped:
    service_text stopped
.Lsvc_print_path:
    leal JOB_PATH(%ebx), %esi
    movl TASK_PATH_LENGTH(%ebx), %ecx
    call boot_terminal_write
    testl %edi, %edi
    jz .Lsvc_print_pending
    service_text id
    movl JOB_ID(%edi), %eax
    call .Ljobs_print_number
.Lsvc_print_pending:
    cmpl $0, SERVICE_DELETE_PENDING(%ebx)
    je .Lsvc_print_finish
    service_text delete_pending
.Lsvc_print_finish:
    call boot_terminal_newline
    popl %edi
    ret

.Lsvc_word_sc: .asciz "sc"
.Lsvc_word_create: .asciz "create"
.Lsvc_word_start: .asciz "start"
.Lsvc_word_query: .asciz "query"
.Lsvc_word_stop: .asciz "stop"
.Lsvc_word_delete: .asciz "delete"
.Lsvc_word_binpath: .asciz "binpath="

.Lsvc_msg_usage: .ascii "Use SC CREATE name BINPATH= script.bat, SC QUERY [name], or SC START|STOP|DELETE name.\n"
.Lsvc_msg_usage_end:
.Lsvc_msg_created: .ascii "Service registered.\n"
.Lsvc_msg_created_end:
.Lsvc_msg_marked: .ascii "Service marked for deletion when its job stops.\n"
.Lsvc_msg_marked_end:
.Lsvc_msg_deleted: .ascii "Service deleted.\n"
.Lsvc_msg_deleted_end:
.Lsvc_msg_empty: .ascii "No guest services are registered.\n"
.Lsvc_msg_empty_end:
.Lsvc_msg_missing: .ascii "Service not found.\n"
.Lsvc_msg_missing_end:
.Lsvc_msg_missing_script: .ascii "Guest .bat service script not found.\n"
.Lsvc_msg_missing_script_end:
.Lsvc_msg_exists: .ascii "Service name already exists.\n"
.Lsvc_msg_exists_end:
.Lsvc_msg_full: .ascii "The guest service table is full.\n"
.Lsvc_msg_full_end:
.Lsvc_msg_pending_error: .ascii "Service is pending deletion.\n"
.Lsvc_msg_pending_error_end:
.Lsvc_msg_already_active: .ascii "Service is already queued or running.\n"
.Lsvc_msg_already_active_end:
.Lsvc_msg_not_active: .ascii "Service is stopped.\n"
.Lsvc_msg_not_active_end:
.Lsvc_msg_queue_full: .ascii "The guest job queue is full.\n"
.Lsvc_msg_queue_full_end:
.Lsvc_msg_service: .ascii "Service "
.Lsvc_msg_service_end:
.Lsvc_msg_start_pending: .ascii "  START_PENDING  "
.Lsvc_msg_start_pending_end:
.Lsvc_msg_running: .ascii "  RUNNING  "
.Lsvc_msg_running_end:
.Lsvc_msg_stopped: .ascii "  STOPPED  "
.Lsvc_msg_stopped_end:
.Lsvc_msg_id: .ascii "  ID="
.Lsvc_msg_id_end:
.Lsvc_msg_delete_pending: .ascii "  DELETE_PENDING"
.Lsvc_msg_delete_pending_end:

.balign 4
.Lsvc_definitions: .zero SERVICE_COUNT * JOB_RECORD_BYTES
