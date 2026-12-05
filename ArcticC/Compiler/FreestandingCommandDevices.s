.section .text
.code32

.set DEVICE_DRIVER_DETAILS, BOOT_LOAD_ADDRESS + (.Ldevices_driver_details - multiboot_header)
.set DEVICE_FORMAT, BOOT_LOAD_ADDRESS + (.Ldevices_driver_format - multiboot_header)
.set DEVICE_FLAGS, BOOT_LOAD_ADDRESS + (.Ldevices_driver_flags - multiboot_header)
.set DEVICE_NUMBER, BOOT_LOAD_ADDRESS + (.Ldevices_number - multiboot_header)
.set DEVICE_VERBOSE, 1
.set DEVICE_NO_HEADER, 2
.set DEVICE_FORMAT_SET, 4
.set DEVICE_VBE, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
.set DEVICE_TICKS, BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header)

.set PRINT_MAX_JOBS, 8
.set PRINT_ID, 0
.set PRINT_TEXT_LENGTH, 4
.set PRINT_PATH_LENGTH, 8
.set PRINT_PATH, 12
.set PRINT_TEXT, PRINT_PATH + FS_PATH_MAX
.set PRINT_JOB_BYTES, PRINT_TEXT + FS_TEXT_MAX
.set PRINT_COUNT, BOOT_LOAD_ADDRESS + (.Ldevices_print_count - multiboot_header)
.set PRINT_NEXT, BOOT_LOAD_ADDRESS + (.Ldevices_print_next - multiboot_header)
.set PRINT_JOBS, BOOT_LOAD_ADDRESS + (.Ldevices_print_jobs - multiboot_header)

.globl boot_terminal_execute_devices

.macro device_text name, destination=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Ldevices_text_\name - multiboot_header)), %esi
    movl $(.Ldevices_text_\name\()_end - .Ldevices_text_\name), %ecx
    call \destination
.endm

.macro device_word name
    movl $(BOOT_LOAD_ADDRESS + (.Ldevices_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Ldevices_\name
.endm

# ESI/ECX is the already parsed verb. Return one for handled commands.
boot_terminal_execute_devices:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    device_word driverquery
    device_word print
    xorl %eax, %eax
    jmp .Ldevices_return

.Ldevices_driverquery:
    movl $0, DEVICE_FORMAT
    movl $0, DEVICE_FLAGS
.Ldevices_driver_argument:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Ldevices_driver_report
    js .Ldevices_driver_usage
    device_word verbose
    device_word no_header
    device_word format
    jmp .Ldevices_driver_usage
.Ldevices_verbose:
    orl $DEVICE_VERBOSE, DEVICE_FLAGS
    jmp .Ldevices_driver_argument
.Ldevices_no_header:
    orl $DEVICE_NO_HEADER, DEVICE_FLAGS
    jmp .Ldevices_driver_argument
.Ldevices_format:
    testl $DEVICE_FORMAT_SET, DEVICE_FLAGS
    jnz .Ldevices_driver_usage
    orl $DEVICE_FORMAT_SET, DEVICE_FLAGS
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ldevices_driver_usage
    device_word table
    device_word list
    device_word csv
    jmp .Ldevices_driver_usage
.Ldevices_table:
    movl $0, DEVICE_FORMAT
    jmp .Ldevices_driver_argument
.Ldevices_list:
    movl $1, DEVICE_FORMAT
    jmp .Ldevices_driver_argument
.Ldevices_csv:
    movl $2, DEVICE_FORMAT
    jmp .Ldevices_driver_argument

.Ldevices_driver_report:
    testl $DEVICE_NO_HEADER, DEVICE_FLAGS
    jz .Ldevices_driver_header
    cmpl $1, DEVICE_FORMAT
    je .Ldevices_driver_usage
    jmp .Ldevices_driver_start
.Ldevices_driver_header:
    cmpl $1, DEVICE_FORMAT
    je .Ldevices_driver_start
    cmpl $2, DEVICE_FORMAT
    je .Ldevices_csv_header
    device_text table_header
    testl $DEVICE_VERBOSE, DEVICE_FLAGS
    jz .Ldevices_header_end
    device_text table_details
    jmp .Ldevices_header_end
.Ldevices_csv_header:
    device_text csv_header
    testl $DEVICE_VERBOSE, DEVICE_FLAGS
    jz .Ldevices_header_end
    device_text csv_details
.Ldevices_header_end:
    call boot_terminal_newline
.Ldevices_driver_start:
    xorl %edi, %edi
.Ldevices_driver_next:
    movl %edi, %eax
    call boot_driver_registry_get
    testl %eax, %eax
    jz .Ldevices_handled
    movl %eax, %ebx
    call boot_driver_registry_status
    movl %eax, %ebp
    cmpl $1, DEVICE_FORMAT
    je .Ldevices_driver_list
    cmpl $2, DEVICE_FORMAT
    je .Ldevices_driver_csv
    call .Ldevices_driver_table_row
    jmp .Ldevices_driver_advance
.Ldevices_driver_list:
    call .Ldevices_driver_list_row
    jmp .Ldevices_driver_advance
.Ldevices_driver_csv:
    call .Ldevices_driver_csv_row
.Ldevices_driver_advance:
    call boot_terminal_newline
    incl %edi
    jmp .Ldevices_driver_next

.Ldevices_driver_table_row:
    movl DRIVER_MODULE(%ebx), %esi
    movl $14, %edx
    call .Ldevices_table_field
    movl DRIVER_NAME(%ebx), %esi
    movl $29, %edx
    call .Ldevices_table_field
    movl DRIVER_KIND(%ebx), %esi
    movl $12, %edx
    call .Ldevices_table_field
    movl %ebp, %esi
    testl $DEVICE_VERBOSE, DEVICE_FLAGS
    jnz .Ldevices_driver_table_details
    jmp .Lcmd_write_z
.Ldevices_driver_table_details:
    movl $19, %edx
    call .Ldevices_table_field
    jmp .Ldevices_write_details

# Pad a NUL-terminated table column with spaces up to its requested width.
.Ldevices_table_field:
    call .Lcmd_text_length
    subl %ecx, %edx
    pushl %edx
    call boot_terminal_write
    popl %ecx
    testl %ecx, %ecx
    jle .Ldevices_table_field_done
    movl $(BOOT_LOAD_ADDRESS + (.Ldevices_spaces - multiboot_header)), %esi
    jmp boot_terminal_write
.Ldevices_table_field_done:
    ret

.Ldevices_driver_list_row:
    device_text list_module
    movl DRIVER_MODULE(%ebx), %esi
    call .Lcmd_write_z
    call boot_terminal_newline
    device_text list_name
    movl DRIVER_NAME(%ebx), %esi
    call .Lcmd_write_z
    call boot_terminal_newline
    device_text list_type
    movl DRIVER_KIND(%ebx), %esi
    call .Lcmd_write_z
    call boot_terminal_newline
    device_text list_state
    movl %ebp, %esi
    call .Lcmd_write_z
    call boot_terminal_newline
    testl $DEVICE_VERBOSE, DEVICE_FLAGS
    jz .Ldevices_list_done
    device_text list_details
    call .Ldevices_write_details
    call boot_terminal_newline
.Ldevices_list_done:
    ret

.Ldevices_driver_csv_row:
    device_text quote
    movl DRIVER_MODULE(%ebx), %esi
    call .Lcmd_write_z
    device_text csv_separator
    movl DRIVER_NAME(%ebx), %esi
    call .Lcmd_write_z
    device_text csv_separator
    movl DRIVER_KIND(%ebx), %esi
    call .Lcmd_write_z
    device_text csv_separator
    movl %ebp, %esi
    call .Lcmd_write_z
    testl $DEVICE_VERBOSE, DEVICE_FLAGS
    jz .Ldevices_csv_done
    device_text csv_separator
    call .Ldevices_write_details
.Ldevices_csv_done:
    device_text quote
    ret

.Ldevices_write_details:
    movl DRIVER_ID(%ebx), %eax
    jmp *DEVICE_DRIVER_DETAILS(,%eax,4)

.Ldevices_details_vbe:
    device_text details_vbe
    cmpl $0, DEVICE_VBE
    je .Ldevices_details_done
    device_text details_mode
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %eax
    call .Ldevices_terminal_number
    device_text times
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %eax
    jmp .Ldevices_terminal_number
.Ldevices_details_ps2:
    device_text details_ps2
    ret
.Ldevices_details_ata:
    device_text details_ata
    ret
.Ldevices_details_fs:
    device_text details_fs
    movl $ATA_PRIVATE_SLOTS, %eax
    jmp .Ldevices_terminal_number
.Ldevices_details_pit:
    device_text details_pit
    movl DEVICE_TICKS, %eax
    jmp .Ldevices_terminal_number
.Ldevices_details_rtc:
    device_text details_rtc
    ret
.Ldevices_details_com1:
    device_text details_com1
    movl PRINT_COUNT, %eax
    jmp .Ldevices_terminal_number
.Ldevices_details_done:
    ret

.Ldevices_driver_usage:
    device_text driver_usage, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled

.Ldevices_print:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Ldevices_print_queue
    js .Ldevices_print_usage
    device_word printer
    device_word cancel
    device_word flush
    jmp .Ldevices_print_submit
.Ldevices_printer:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ldevices_print_usage
.Ldevices_print_submit:
    call .Lcmd_resolve_one_path
    testl %eax, %eax
    jz .Ldevices_print_usage
    cmpl $PRINT_MAX_JOBS, PRINT_COUNT
    jae .Ldevices_print_full
    call .Lcmd_open_and_find_a
    testl %eax, %eax
    jnz .Ldevices_print_check_file
    testl %edx, %edx
    jnz .Ldevices_print_no_storage
    jmp .Ldevices_print_missing
.Ldevices_print_check_file:
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Ldevices_print_missing
    movl %eax, %ebp
    movl PRINT_COUNT, %ebx
    imull $PRINT_JOB_BYTES, %ebx
    addl $PRINT_JOBS, %ebx
    call .Ldevices_allocate_job_id
    movl %eax, PRINT_ID(%ebx)

    # Copy both the name and payload. The queued job remains independent of
    # subsequent edits to the guest file or replacement of its catalog entry.
    movl CMD_PATH_A, %ecx
    movl %ecx, PRINT_PATH_LENGTH(%ebx)
    movl $(CMD_PATH_A + 4), %esi
    leal PRINT_PATH(%ebx), %edi
    cld
    rep movsb
    movzwl FS_RECORD_TEXT_LENGTH(%ebp), %ecx
    movl %ecx, PRINT_TEXT_LENGTH(%ebx)
    leal FS_RECORD_TEXT(%ebp), %esi
    leal PRINT_TEXT(%ebx), %edi
    rep movsb
    incl PRINT_COUNT
    device_text queued
    movl PRINT_ID(%ebx), %eax
    call .Ldevices_terminal_number
    call boot_terminal_newline
    jmp .Ldevices_handled

# Allocate a nonzero signed job ID even when the counter wraps after a very
# long-running guest. There are at most eight live entries to check.
.Ldevices_allocate_job_id:
    movl PRINT_NEXT, %edx
.Ldevices_id_candidate:
    movl PRINT_COUNT, %ecx
    movl $PRINT_JOBS, %esi
    testl %ecx, %ecx
    jz .Ldevices_id_chosen
.Ldevices_id_compare:
    cmpl PRINT_ID(%esi), %edx
    je .Ldevices_id_retry
    addl $PRINT_JOB_BYTES, %esi
    decl %ecx
    jnz .Ldevices_id_compare
.Ldevices_id_chosen:
    movl %edx, %eax
    call .Ldevices_id_advance
    movl %edx, PRINT_NEXT
    ret
.Ldevices_id_retry:
    call .Ldevices_id_advance
    jmp .Ldevices_id_candidate
.Ldevices_id_advance:
    incl %edx
    jns .Ldevices_id_done
    movl $1, %edx
.Ldevices_id_done:
    ret

.Ldevices_print_queue:
    device_text queue
    movl PRINT_COUNT, %eax
    call .Ldevices_terminal_number
    device_text pending
    movl PRINT_COUNT, %ebp
    testl %ebp, %ebp
    jz .Ldevices_handled
    movl $PRINT_JOBS, %ebx
.Ldevices_print_queue_job:
    device_text number_sign
    movl PRINT_ID(%ebx), %eax
    call .Ldevices_terminal_number
    device_text queue_separator
    leal PRINT_PATH(%ebx), %esi
    movl PRINT_PATH_LENGTH(%ebx), %ecx
    call boot_terminal_write
    device_text size_start
    movl PRINT_TEXT_LENGTH(%ebx), %eax
    call .Ldevices_terminal_number
    device_text size_end
    addl $PRINT_JOB_BYTES, %ebx
    decl %ebp
    jnz .Ldevices_print_queue_job
    jmp .Ldevices_handled

.Ldevices_cancel:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Ldevices_print_usage
    call .Ldevices_read_positive_number
    testl %eax, %eax
    jz .Ldevices_print_usage
    movl %eax, %ebp
    call .Lcmd_no_arguments
    jnz .Ldevices_print_usage
    movl PRINT_COUNT, %ecx
    movl $PRINT_JOBS, %ebx
    testl %ecx, %ecx
    jz .Ldevices_print_job_missing
.Ldevices_cancel_search:
    cmpl PRINT_ID(%ebx), %ebp
    je .Ldevices_cancel_remove
    addl $PRINT_JOB_BYTES, %ebx
    decl %ecx
    jnz .Ldevices_cancel_search
    jmp .Ldevices_print_job_missing
.Ldevices_cancel_remove:
    call .Ldevices_remove_job
    device_text cancelled
    movl %ebp, %eax
    call .Ldevices_terminal_number
    call boot_terminal_newline
    jmp .Ldevices_handled

.Ldevices_flush:
    call .Lcmd_no_arguments
    jnz .Ldevices_print_usage
    cmpl $0, PRINT_COUNT
    je .Ldevices_flush_empty
    movl $DRIVER_SERIAL, %eax
    call boot_driver_registry_status
    testl %edx, %edx
    je .Ldevices_print_no_serial
    movl $PRINT_JOBS, %ebx
    xorl %ebp, %ebp
.Ldevices_flush_next:
    call .Ldevices_flush_job
    testl %eax, %eax
    jz .Ldevices_print_serial_timeout
    call .Ldevices_remove_job
    incl %ebp
    cmpl $0, PRINT_COUNT
    jne .Ldevices_flush_next
    device_text flushed
    movl %ebp, %eax
    call .Ldevices_terminal_number
    device_text flushed_suffix
    jmp .Ldevices_handled
.Ldevices_flush_empty:
    device_text no_jobs
    jmp .Ldevices_handled

# Remove EBX and compact the remaining FIFO with a forward, overlapping copy.
.Ldevices_remove_job:
    decl PRINT_COUNT
    movl PRINT_COUNT, %ecx
    imull $PRINT_JOB_BYTES, %ecx
    addl $PRINT_JOBS, %ecx
    subl %ebx, %ecx
    movl %ebx, %edi
    leal PRINT_JOB_BYTES(%ebx), %esi
    cld
    rep movsb
    ret

# Write a framed job to the verified COM1 transmitter. Do not remove the
# pending job until every segment, including the final marker, was sent.
.Ldevices_flush_job:
    device_text serial_begin, .Ldevices_serial_write
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    movl PRINT_ID(%ebx), %eax
    call .Ldevices_serial_number
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    call .Ldevices_serial_newline
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    leal PRINT_TEXT(%ebx), %esi
    movl PRINT_TEXT_LENGTH(%ebx), %ecx
    call .Ldevices_serial_text
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    call .Ldevices_serial_newline
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    device_text serial_end, .Ldevices_serial_write
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    movl PRINT_ID(%ebx), %eax
    call .Ldevices_serial_number
    testl %eax, %eax
    jz .Ldevices_flush_job_done
    jmp .Ldevices_serial_newline
.Ldevices_flush_job_done:
    ret

# Keep binary control bytes out of the serial protocol's other consumers.
# UTF-8 bytes and horizontal tabs pass through, line feeds become CRLF, and
# other controls are represented as printable \xHH escapes.
.Ldevices_serial_text:
    pushl %ebp
    pushl %ebx
    pushl %esi
    movl %ecx, %ebx
    testl %ebx, %ebx
    jz .Ldevices_serial_text_complete
.Ldevices_serial_text_next:
    movzbl (%esi), %eax
    incl %esi
    cmpb $10, %al
    je .Ldevices_serial_text_newline
    cmpb $9, %al
    je .Ldevices_serial_text_byte
    cmpb $13, %al
    jne .Ldevices_serial_text_check
    cmpl $1, %ebx
    jbe .Ldevices_serial_text_escape
    cmpb $10, (%esi)
    je .Ldevices_serial_text_advance
    jmp .Ldevices_serial_text_escape
.Ldevices_serial_text_check:
    cmpb $32, %al
    jb .Ldevices_serial_text_escape
    cmpb $127, %al
    je .Ldevices_serial_text_escape
.Ldevices_serial_text_byte:
    call boot_driver_registry_write_serial
    jmp .Ldevices_serial_text_status
.Ldevices_serial_text_newline:
    call .Ldevices_serial_newline
    jmp .Ldevices_serial_text_status
.Ldevices_serial_text_escape:
    movl %eax, %ebp
    movb $92, %al
    call boot_driver_registry_write_serial
    testl %eax, %eax
    jz .Ldevices_serial_text_done
    movb $'x', %al
    call boot_driver_registry_write_serial
    testl %eax, %eax
    jz .Ldevices_serial_text_done
    movl %ebp, %eax
    shrl $4, %eax
    call .Ldevices_serial_hex
    testl %eax, %eax
    jz .Ldevices_serial_text_done
    movl %ebp, %eax
    andl $15, %eax
    call .Ldevices_serial_hex
.Ldevices_serial_text_status:
    testl %eax, %eax
    jz .Ldevices_serial_text_done
.Ldevices_serial_text_advance:
    decl %ebx
    jnz .Ldevices_serial_text_next
.Ldevices_serial_text_complete:
    movl $1, %eax
.Ldevices_serial_text_done:
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Ldevices_serial_hex:
    movb BOOT_LOAD_ADDRESS + (.Ldevices_hex - multiboot_header)(%eax), %al
    jmp boot_driver_registry_write_serial
.Ldevices_serial_newline:
    movb $13, %al
    call boot_driver_registry_write_serial
    testl %eax, %eax
    jz .Ldevices_serial_newline_done
    movb $10, %al
    jmp boot_driver_registry_write_serial
.Ldevices_serial_newline_done:
    ret

.Ldevices_serial_write:
    pushl %esi
    testl %ecx, %ecx
    jz .Ldevices_serial_passed
.Ldevices_serial_write_byte:
    movb (%esi), %al
    call boot_driver_registry_write_serial
    testl %eax, %eax
    jz .Ldevices_serial_write_done
    incl %esi
    decl %ecx
    jnz .Ldevices_serial_write_byte
.Ldevices_serial_passed:
    movl $1, %eax
.Ldevices_serial_write_done:
    popl %esi
    ret

.Ldevices_terminal_number:
    call .Ldevices_decimal
    jmp boot_terminal_write
.Ldevices_serial_number:
    call .Ldevices_decimal
    jmp .Ldevices_serial_write

# Convert a bounded unsigned value to the shared decimal output scratch.
.Ldevices_decimal:
    movl $(DEVICE_NUMBER + 12), %esi
    movl $10, %ecx
.Ldevices_decimal_digit:
    xorl %edx, %edx
    divl %ecx
    addb $'0', %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Ldevices_decimal_digit
    movl $(DEVICE_NUMBER + 12), %ecx
    subl %esi, %ecx
    ret

# Parse a positive signed decimal job ID. Invalid or overflowing IDs return 0.
.Ldevices_read_positive_number:
    xorl %eax, %eax
    testl %ecx, %ecx
    jz .Ldevices_read_number_done
.Ldevices_read_number_digit:
    movzbl (%esi), %edx
    subl $'0', %edx
    cmpl $9, %edx
    ja .Ldevices_read_number_invalid
    imull $10, %eax
    jo .Ldevices_read_number_invalid
    addl %edx, %eax
    jo .Ldevices_read_number_invalid
    incl %esi
    decl %ecx
    jnz .Ldevices_read_number_digit
.Ldevices_read_number_done:
    ret
.Ldevices_read_number_invalid:
    xorl %eax, %eax
    ret

.Ldevices_print_usage:
    device_text print_usage, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled
.Ldevices_print_full:
    device_text full, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled
.Ldevices_print_no_storage:
    device_text no_storage, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled
.Ldevices_print_missing:
    device_text missing, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled
.Ldevices_print_job_missing:
    device_text job_missing, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled
.Ldevices_print_no_serial:
    device_text no_serial, boot_terminal_pipeline_diagnostic
    jmp .Ldevices_handled
.Ldevices_print_serial_timeout:
    device_text serial_timeout, boot_terminal_pipeline_diagnostic
.Ldevices_handled:
    movl $1, %eax
.Ldevices_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Ldevices_word_driverquery: .asciz "driverquery"
.Ldevices_word_print: .asciz "print"
.Ldevices_word_verbose: .asciz "/v"
.Ldevices_word_no_header: .asciz "/nh"
.Ldevices_word_format: .asciz "/fo"
.Ldevices_word_table: .asciz "table"
.Ldevices_word_list: .asciz "list"
.Ldevices_word_csv: .asciz "csv"
.Ldevices_word_printer: .asciz "/d:com1"
.Ldevices_word_cancel: .asciz "/c"
.Ldevices_word_flush: .asciz "/flush"

.Ldevices_text_table_header: .ascii "Module Name   Display Name                 Driver Type State"
.Ldevices_text_table_header_end:
.Ldevices_text_table_details: .ascii "              Details"
.Ldevices_text_table_details_end:
.Ldevices_text_csv_header: .ascii "\"Module Name\",\"Display Name\",\"Driver Type\",\"State\""
.Ldevices_text_csv_header_end:
.Ldevices_text_csv_details: .ascii ",\"Details\""
.Ldevices_text_csv_details_end:
.Ldevices_text_quote: .ascii "\""
.Ldevices_text_quote_end:
.Ldevices_text_csv_separator: .ascii "\",\""
.Ldevices_text_csv_separator_end:
.Ldevices_text_list_module: .ascii "Module Name:  "
.Ldevices_text_list_module_end:
.Ldevices_text_list_name: .ascii "Display Name: "
.Ldevices_text_list_name_end:
.Ldevices_text_list_type: .ascii "Driver Type:  "
.Ldevices_text_list_type_end:
.Ldevices_text_list_state: .ascii "State:        "
.Ldevices_text_list_state_end:
.Ldevices_text_list_details: .ascii "Details:      "
.Ldevices_text_list_details_end:
.Ldevices_text_details_vbe: .ascii "PCI 1234:1111 32-bit linear framebuffer"
.Ldevices_text_details_vbe_end:
.Ldevices_text_details_mode: .ascii " mode "
.Ldevices_text_details_mode_end:
.Ldevices_text_times: .ascii "x"
.Ldevices_text_times_end:
.Ldevices_text_details_ps2: .ascii "i8042 polled keyboard and three-byte mouse packets"
.Ldevices_text_details_ps2_end:
.Ldevices_text_details_ata: .ascii "Primary IDE master LBA28 512-byte sectors"
.Ldevices_text_details_ata_end:
.Ldevices_text_details_fs: .ascii "Private ArcticFS catalog slots: "
.Ldevices_text_details_fs_end:
.Ldevices_text_details_pit: .ascii "100 Hz timer ticks: "
.Ldevices_text_details_pit_end:
.Ldevices_text_details_rtc: .ascii "CMOS clock stable-read check"
.Ldevices_text_details_rtc_end:
.Ldevices_text_details_com1: .ascii "115200 8N1, pending print jobs: "
.Ldevices_text_details_com1_end:

.Ldevices_text_driver_usage: .ascii "Use DRIVERQUERY [/V] [/FO TABLE|LIST|CSV] [/NH].\n"
.Ldevices_text_driver_usage_end:
.Ldevices_text_print_usage: .ascii "Use PRINT [file], PRINT /D:COM1 file, PRINT /C job-id or PRINT /FLUSH.\n"
.Ldevices_text_print_usage_end:
.Ldevices_text_full: .ascii "The COM1 print queue is full.\n"
.Ldevices_text_full_end:
.Ldevices_text_no_storage: .ascii "The guest drive is unavailable.\n"
.Ldevices_text_no_storage_end:
.Ldevices_text_missing: .ascii "The guest text file was not found.\n"
.Ldevices_text_missing_end:
.Ldevices_text_job_missing: .ascii "No print job has that ID.\n"
.Ldevices_text_job_missing_end:
.Ldevices_text_no_serial: .ascii "COM1 is unavailable. Pending print jobs were kept.\n"
.Ldevices_text_no_serial_end:
.Ldevices_text_serial_timeout: .ascii "COM1 timed out. The incomplete print job was kept for retry.\n"
.Ldevices_text_serial_timeout_end:
.Ldevices_text_queued: .ascii "Queued COM1 print job #"
.Ldevices_text_queued_end:
.Ldevices_text_queue: .ascii "COM1 print queue: "
.Ldevices_text_queue_end:
.Ldevices_text_pending: .ascii " pending\n"
.Ldevices_text_pending_end:
.Ldevices_text_number_sign: .ascii "#"
.Ldevices_text_number_sign_end:
.Ldevices_text_queue_separator: .ascii "  "
.Ldevices_text_queue_separator_end:
.Ldevices_text_size_start: .ascii " ("
.Ldevices_text_size_start_end:
.Ldevices_text_size_end: .ascii " bytes)\n"
.Ldevices_text_size_end_end:
.Ldevices_text_cancelled: .ascii "Cancelled print job #"
.Ldevices_text_cancelled_end:
.Ldevices_text_flushed: .ascii "Sent "
.Ldevices_text_flushed_end:
.Ldevices_text_flushed_suffix: .ascii " print jobs to COM1.\n"
.Ldevices_text_flushed_suffix_end:
.Ldevices_text_no_jobs: .ascii "No print jobs are queued.\n"
.Ldevices_text_no_jobs_end:
.Ldevices_text_serial_begin: .ascii "ARCTICC PRINT BEGIN #"
.Ldevices_text_serial_begin_end:
.Ldevices_text_serial_end: .ascii "ARCTICC PRINT END #"
.Ldevices_text_serial_end_end:
.Ldevices_hex: .ascii "0123456789ABCDEF"
.Ldevices_spaces: .fill 32, 1, 32

.balign 4
.Ldevices_driver_details:
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_vbe - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_ps2 - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_ata - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_fs - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_pit - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_rtc - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldevices_details_com1 - multiboot_header)
.Ldevices_driver_flags: .long 0
.Ldevices_driver_format: .long 0
.Ldevices_number: .zero 12
.Ldevices_print_count: .long 0
.Ldevices_print_next: .long 1
.Ldevices_print_jobs: .zero PRINT_MAX_JOBS * PRINT_JOB_BYTES
