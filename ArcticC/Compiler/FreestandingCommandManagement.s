.section .text
.code32

.set WMIC_FIELD_BYTES, 12
.set WMIC_MAX_FIELDS, 6
.set WMIC_CLASS, BOOT_LOAD_ADDRESS + (.Lwmic_class - multiboot_header)
.set WMIC_FIELDS, BOOT_LOAD_ADDRESS + (.Lwmic_fields - multiboot_header)
.set WMIC_FIELD_END, BOOT_LOAD_ADDRESS + (.Lwmic_field_end - multiboot_header)
.set WMIC_SELECTED, BOOT_LOAD_ADDRESS + (.Lwmic_selected - multiboot_header)
.set WMIC_WIDTHS, BOOT_LOAD_ADDRESS + (.Lwmic_widths - multiboot_header)
.set WMIC_COUNT, BOOT_LOAD_ADDRESS + (.Lwmic_count - multiboot_header)
.set WMIC_VALUE_MODE, BOOT_LOAD_ADDRESS + (.Lwmic_value_mode - multiboot_header)
.set WMIC_NUMBER, BOOT_LOAD_ADDRESS + (.Lwmic_number - multiboot_header)
.set WMIC_RAM_KIB, BOOT_LOAD_ADDRESS + (.Lwmic_ram_kib - multiboot_header)
.set WMIC_HEAP_KIB, BOOT_LOAD_ADDRESS + (.Lwmic_heap_kib - multiboot_header)
.set WMIC_UPTIME, BOOT_LOAD_ADDRESS + (.Lwmic_uptime - multiboot_header)
.set WMIC_DISK_FREE, BOOT_LOAD_ADDRESS + (.Lwmic_disk_free - multiboot_header)
.ifdef ARCTICC_BOOT_VOLUMES
.set WMIC_DISK_LABEL_LENGTH, BOOT_LOAD_ADDRESS + (.Lwmic_disk_label_length - multiboot_header)
.set WMIC_DISK_LABEL, BOOT_LOAD_ADDRESS + (.Lwmic_disk_label - multiboot_header)
.set WMIC_PADDING_BYTES, ATA_VOLUME_TEXT_MAX + 32
.else
.set WMIC_PADDING_BYTES, 32
.endif
.set MANAGEMENT_BREAK, BOOT_LOAD_ADDRESS + (.Lmanagement_break_enabled - multiboot_header)
.set MANAGEMENT_BREAK_PENDING, BOOT_LOAD_ADDRESS + (.Lmanagement_break_pending - multiboot_header)

.globl boot_terminal_execute_management
.globl boot_terminal_poll_batch_break
.globl boot_terminal_note_batch_break
.globl boot_terminal_interrupt_idle
.globl boot_terminal_take_pending_break

.macro management_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lmanagement_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lmanagement_\name
.endm

.macro management_text name, destination=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lmanagement_text_\name - multiboot_header)), %esi
    movl $(.Lmanagement_text_\name\()_end - .Lmanagement_text_\name), %ecx
    call \destination
.endm

.macro wmic_property name
    .long BOOT_LOAD_ADDRESS + (.Lwmic_key_\name - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lwmic_label_\name - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lwmic_value_\name - multiboot_header)
.endm

.macro wmic_constant name
    movl $(BOOT_LOAD_ADDRESS + (.Lwmic_constant_\name - multiboot_header)), %esi
    movl $(.Lwmic_constant_\name\()_end - .Lwmic_constant_\name), %ecx
    ret
.endm

# ESI and ECX are the parsed command word. Return one when handled.
boot_terminal_execute_management:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    management_word wmic
    management_word break
    xorl %eax, %eax
    jmp .Lmanagement_return

.Lmanagement_break:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lmanagement_break_status
    js .Lmanagement_break_usage
    management_word on
    management_word off
    jmp .Lmanagement_break_usage
.Lmanagement_on:
    movl $1, %ebx
    jmp .Lmanagement_break_set
.Lmanagement_off:
    xorl %ebx, %ebx
.Lmanagement_break_set:
    call .Lcmd_no_arguments
    jnz .Lmanagement_break_usage
    movl %ebx, MANAGEMENT_BREAK
    movl $0, MANAGEMENT_BREAK_PENDING
.Lmanagement_break_status:
    cmpl $0, MANAGEMENT_BREAK
    je .Lmanagement_break_disabled
    management_text break_on
    jmp .Lmanagement_handled
.Lmanagement_break_disabled:
    management_text break_off
    jmp .Lmanagement_handled
.Lmanagement_break_usage:
    management_text break_usage, boot_terminal_pipeline_diagnostic
    jmp .Lmanagement_handled

# PAUSE already consumed and acknowledged its key. Record only the batch
# interruption so the normal statement boundary can unwind its frames.
boot_terminal_note_batch_break:
    cmpl $0, MANAGEMENT_BREAK
    je .Lmanagement_no_break
    cmpl $0, BATCH_DEPTH
    je .Lmanagement_no_break
    movl $1, MANAGEMENT_BREAK_PENDING
    ret

boot_terminal_interrupt_idle:
    cmpl $0, MANAGEMENT_BREAK
    je .Lmanagement_no_break
.ifdef ARCTICC_BOOT_JOBS
    jmp boot_terminal_jobs_interrupt
.endif
.Lmanagement_no_break:
    xorl %eax, %eax
    ret

boot_terminal_take_pending_break:
    cmpl $0, MANAGEMENT_BREAK_PENDING
    jne .Lmanagement_consume_break
    jmp .Lmanagement_no_break

# Called by the batch runner at a statement boundary. A foreground submitted
# command acknowledges Enter early so the browser can deliver an interrupt.
boot_terminal_poll_batch_break:
    cmpl $0, MANAGEMENT_BREAK
    je .Lmanagement_no_break
    cmpl $0, MANAGEMENT_BREAK_PENDING
    jne .Lmanagement_consume_break
.ifdef ARCTICC_BOOT_INPUT_ACK
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_terminal_submitting - multiboot_header)
    je .Lmanagement_poll_break_key
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_terminal_early_key_ack - multiboot_header)
    jne .Lmanagement_poll_break_key
    movl $1, BOOT_LOAD_ADDRESS + (boot_terminal_early_key_ack - multiboot_header)
    movb $'K', %al
    call boot_view_input_ack
.endif
.Lmanagement_poll_break_key:
    call boot_gui_poll_batch_keyboard
    testl %eax, %eax
    jz .Lmanagement_no_break
.ifdef ARCTICC_BOOT_INPUT_ACK
    movb $'K', %al
    call boot_view_input_ack
.endif
.Lmanagement_consume_break:
    movl $0, MANAGEMENT_BREAK_PENDING
    movl $1, %eax
    ret

.Lmanagement_wmic:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lmanagement_wmic_usage
    management_word os
    management_word logicaldisk
    jmp .Lmanagement_wmic_usage
.Lmanagement_os:
    movl $0, WMIC_CLASS
    movl $(BOOT_LOAD_ADDRESS + (.Lwmic_os_fields - multiboot_header)), WMIC_FIELDS
    movl $(BOOT_LOAD_ADDRESS + (.Lwmic_os_end - multiboot_header)), WMIC_FIELD_END
    jmp .Lwmic_get_arguments
.Lmanagement_logicaldisk:
    movl $1, WMIC_CLASS
    movl $(BOOT_LOAD_ADDRESS + (.Lwmic_disk_fields - multiboot_header)), WMIC_FIELDS
    movl $(BOOT_LOAD_ADDRESS + (.Lwmic_disk_end - multiboot_header)), WMIC_FIELD_END
.Lwmic_get_arguments:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lmanagement_wmic_usage
    movl $(BOOT_LOAD_ADDRESS + (.Lmanagement_word_get - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lmanagement_wmic_usage
    call .Lwmic_parse_fields
    cmpl $-1, %eax
    je .Lmanagement_wmic_property
    testl %eax, %eax
    jz .Lmanagement_wmic_usage
    cmpl $0, WMIC_CLASS
    jne .Lwmic_measure_disk
    call .Lwmic_measure_os
    jmp .Lwmic_report
.Lwmic_measure_disk:
    call .Lfs_open
    testl %eax, %eax
    jz .Lwmic_no_disk
    xorl %eax, %eax
    movl $FS_CATALOG, %edi
.Lwmic_count_free:
    cmpb $0, FS_RECORD_TYPE(%edi)
    jne .Lwmic_next_slot
    addl $FS_TEXT_MAX, %eax
.Lwmic_next_slot:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lwmic_count_free
    movl %eax, WMIC_DISK_FREE
.ifdef ARCTICC_BOOT_VOLUMES
    call boot_terminal_volume_label
    testl %eax, %eax
    jz .Lwmic_no_disk
    movl %ecx, WMIC_DISK_LABEL_LENGTH
    movl $WMIC_DISK_LABEL, %edi
    cld
    rep movsb
.endif
    jmp .Lwmic_report
.Lwmic_no_disk:
    management_text no_disk
    jmp .Lmanagement_handled

# Parse the class's comma-separated property names, followed by optional
# /VALUE. An omitted or wildcard list selects all supported properties.
.Lwmic_parse_fields:
    movl $0, WMIC_COUNT
    movl $0, WMIC_VALUE_MODE
    call .Lcmd_skip_spaces
    movl %eax, %ebx
    movl %edx, %ebp
    cmpl %ebp, %ebx
    jae .Lwmic_select_all
    cmpb $47, (%ebx)
    je .Lwmic_select_all
    cmpb $42, (%ebx)
    jne .Lwmic_field_start
    incl %ebx
    call .Lwmic_space
.Lwmic_select_all:
    movl WMIC_FIELDS, %eax
    xorl %ecx, %ecx
.Lwmic_default_field:
    movl %eax, WMIC_SELECTED(,%ecx,4)
    incl %ecx
    addl $WMIC_FIELD_BYTES, %eax
    cmpl WMIC_FIELD_END, %eax
    jb .Lwmic_default_field
    movl %ecx, WMIC_COUNT
    jmp .Lwmic_options
.Lwmic_field_start:
    movl %ebx, %esi
.Lwmic_field_scan:
    cmpl %ebp, %ebx
    jae .Lwmic_field_scan_done
    cmpb $44, (%ebx)
    je .Lwmic_field_scan_done
    cmpb $32, (%ebx)
    je .Lwmic_field_scan_done
    cmpb $9, (%ebx)
    je .Lwmic_field_scan_done
    incl %ebx
    jmp .Lwmic_field_scan
.Lwmic_field_scan_done:
    movl %ebx, %ecx
    subl %esi, %ecx
    jz .Lwmic_invalid
    call .Lwmic_find_field
    testl %eax, %eax
    jz .Lwmic_unknown_field
    movl WMIC_COUNT, %edx
    cmpl $WMIC_MAX_FIELDS, %edx
    jae .Lwmic_invalid
    movl %eax, WMIC_SELECTED(,%edx,4)
    incl WMIC_COUNT
    call .Lwmic_space
    cmpl %ebp, %ebx
    jae .Lwmic_valid
    cmpb $44, (%ebx)
    jne .Lwmic_options
    incl %ebx
    call .Lwmic_space
    jmp .Lwmic_field_start
.Lwmic_options:
    cmpl %ebp, %ebx
    jae .Lwmic_valid
    movl %ebx, CMD_ARGS
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lwmic_invalid
    movl $(BOOT_LOAD_ADDRESS + (.Lmanagement_word_value - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lwmic_invalid
    call .Lcmd_no_arguments
    jnz .Lwmic_invalid
    movl $1, WMIC_VALUE_MODE
.Lwmic_valid:
    movl $1, %eax
    ret
.Lwmic_unknown_field:
    movl $-1, %eax
    ret
.Lwmic_invalid:
    xorl %eax, %eax
    ret
.Lwmic_space:
    cmpl %ebp, %ebx
    jae .Lwmic_space_done
    cmpb $32, (%ebx)
    je .Lwmic_space_next
    cmpb $9, (%ebx)
    jne .Lwmic_space_done
.Lwmic_space_next:
    incl %ebx
    jmp .Lwmic_space
.Lwmic_space_done:
    ret
.Lwmic_find_field:
    pushl %ebx
    movl WMIC_FIELDS, %ebx
.Lwmic_find_next:
    movl (%ebx), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lwmic_find_hit
    addl $WMIC_FIELD_BYTES, %ebx
    cmpl WMIC_FIELD_END, %ebx
    jb .Lwmic_find_next
    xorl %ebx, %ebx
.Lwmic_find_hit:
    movl %ebx, %eax
    popl %ebx
    ret

.Lwmic_measure_os:
    movl BOOT_LOAD_ADDRESS + (boot_map_begin - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_map_end - multiboot_header), %edi
    movl $-1, WMIC_RAM_KIB
    cmpl %edi, %esi
    jae .Lwmic_measure_heap
    xorl %ebx, %ebx
    xorl %ebp, %ebp
.Lwmic_ram_region:
    cmpl $BOOT_REGION_AVAILABLE, BOOT_REGION_TYPE(%esi)
    jne .Lwmic_ram_next
    cmpl $0, BOOT_REGION_BASE_HIGH(%esi)
    jne .Lwmic_ram_next
    cmpl $BOOT_RAM_LIMIT, BOOT_REGION_BASE_LOW(%esi)
    jae .Lwmic_ram_next
    call boot_memory_low_end
    subl BOOT_REGION_BASE_LOW(%esi), %ecx
    addl %ecx, %ebx
    adcl $0, %ebp
.Lwmic_ram_next:
    movl (%esi), %eax
    leal 4(%esi,%eax), %esi
    cmpl %edi, %esi
    jb .Lwmic_ram_region
    shrdl $10, %ebp, %ebx
    shrl $10, %ebp
    jnz .Lwmic_measure_heap
    movl %ebx, WMIC_RAM_KIB
.Lwmic_measure_heap:
    call boot_memory_available
    shrl $10, %eax
    movl %eax, WMIC_HEAP_KIB
    call boot_get_ticks
    xorl %edx, %edx
    movl $100, %ecx
    divl %ecx
    movl %eax, WMIC_UPTIME
    ret

.Lwmic_report:
    cmpl $0, WMIC_VALUE_MODE
    jne .Lwmic_report_values
    xorl %ebx, %ebx
.Lwmic_measure_width:
    movl WMIC_SELECTED(,%ebx,4), %ebp
    movl 4(%ebp), %esi
    call .Lcmd_text_length
    movl %ecx, WMIC_WIDTHS(,%ebx,4)
    call *8(%ebp)
    cmpl WMIC_WIDTHS(,%ebx,4), %ecx
    jbe .Lwmic_next_width
    movl %ecx, WMIC_WIDTHS(,%ebx,4)
.Lwmic_next_width:
    incl %ebx
    cmpl WMIC_COUNT, %ebx
    jb .Lwmic_measure_width
    xorl %ebx, %ebx
.Lwmic_table_header:
    movl WMIC_SELECTED(,%ebx,4), %ebp
    movl 4(%ebp), %esi
    call .Lcmd_text_length
    call .Lwmic_write_field
    incl %ebx
    cmpl WMIC_COUNT, %ebx
    jb .Lwmic_table_header
    call boot_terminal_newline
    xorl %ebx, %ebx
.Lwmic_table_row:
    movl WMIC_SELECTED(,%ebx,4), %ebp
    call *8(%ebp)
    call .Lwmic_write_field
    incl %ebx
    cmpl WMIC_COUNT, %ebx
    jb .Lwmic_table_row
    call boot_terminal_newline
    jmp .Lmanagement_handled
.Lwmic_report_values:
    xorl %ebx, %ebx
.Lwmic_value_next:
    movl WMIC_SELECTED(,%ebx,4), %ebp
    movl 4(%ebp), %esi
    call .Lcmd_write_z
    management_text equals
    call *8(%ebp)
    call boot_terminal_write
    call boot_terminal_newline
    incl %ebx
    cmpl WMIC_COUNT, %ebx
    jb .Lwmic_value_next
    jmp .Lmanagement_handled
.Lwmic_write_field:
    leal 1(%ebx), %eax
    cmpl WMIC_COUNT, %eax
    je .Lwmic_write_last
    movl WMIC_WIDTHS(,%ebx,4), %edx
    subl %ecx, %edx
    addl $2, %edx
    pushl %edx
    call boot_terminal_write
    popl %ecx
    movl $(BOOT_LOAD_ADDRESS + (.Lwmic_spaces - multiboot_header)), %esi
.Lwmic_write_last:
    jmp boot_terminal_write

.Lwmic_value_caption:
    wmic_constant caption
.Lwmic_value_arch:
    wmic_constant arch
.Lwmic_value_csname:
    movl $(BOOT_LOAD_ADDRESS + (.Lsession_text_hostname - multiboot_header)), %esi
    movl $(.Lsession_text_hostname_end - .Lsession_text_hostname - 1), %ecx
    ret
.Lwmic_value_ram:
    movl WMIC_RAM_KIB, %eax
    cmpl $-1, %eax
    jne .Lwmic_decimal
    wmic_constant unavailable
.Lwmic_value_heap:
    movl WMIC_HEAP_KIB, %eax
    jmp .Lwmic_decimal
.Lwmic_value_uptime:
    movl WMIC_UPTIME, %eax
    jmp .Lwmic_decimal
.Lwmic_value_device:
    wmic_constant device
.Lwmic_value_filesystem:
    wmic_constant arcticfs
.Lwmic_value_size:
    movl $(ATA_PRIVATE_SLOTS * FS_TEXT_MAX), %eax
    jmp .Lwmic_decimal
.Lwmic_value_space:
    movl WMIC_DISK_FREE, %eax
    jmp .Lwmic_decimal
.Lwmic_value_label:
.ifdef ARCTICC_BOOT_VOLUMES
    movl $WMIC_DISK_LABEL, %esi
    movl WMIC_DISK_LABEL_LENGTH, %ecx
    ret
.else
    wmic_constant arcticfs
.endif
.Lwmic_value_type:
    movl $3, %eax
.Lwmic_decimal:
    movl $(WMIC_NUMBER + 12), %esi
    movl $10, %ecx
.Lwmic_digit:
    xorl %edx, %edx
    divl %ecx
    addb $'0', %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Lwmic_digit
    movl $(WMIC_NUMBER + 12), %ecx
    subl %esi, %ecx
    ret

.Lmanagement_wmic_usage:
    management_text wmic_usage, boot_terminal_pipeline_diagnostic
    jmp .Lmanagement_handled
.Lmanagement_wmic_property:
    management_text wmic_property, boot_terminal_pipeline_diagnostic
.Lmanagement_handled:
    movl $1, %eax
.Lmanagement_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lmanagement_word_break: .asciz "break"
.Lmanagement_word_on: .asciz "on"
.Lmanagement_word_off: .asciz "off"
.Lmanagement_word_wmic: .asciz "wmic"
.Lmanagement_word_os: .asciz "os"
.Lmanagement_word_logicaldisk: .asciz "logicaldisk"
.Lmanagement_word_get: .asciz "get"
.Lmanagement_word_value: .asciz "/value"
.Lmanagement_text_break_on: .ascii "BREAK is ON.\n"
.Lmanagement_text_break_on_end:
.Lmanagement_text_break_off: .ascii "BREAK is OFF.\n"
.Lmanagement_text_break_off_end:
.Lmanagement_text_break_usage: .ascii "Use BREAK [ON|OFF].\n"
.Lmanagement_text_break_usage_end:
.Lmanagement_text_wmic_usage: .ascii "Use WMIC OS GET or WMIC LOGICALDISK GET with optional property names and /VALUE.\n"
.Lmanagement_text_wmic_usage_end:
.Lmanagement_text_wmic_property: .ascii "Unknown WMIC property for this guest class. Use GET without a property list to see available fields.\n"
.Lmanagement_text_wmic_property_end:
.Lmanagement_text_no_disk: .ascii "No guest logical disks are available.\n"
.Lmanagement_text_no_disk_end:
.Lmanagement_text_equals: .ascii "="
.Lmanagement_text_equals_end:
.Lwmic_spaces: .fill WMIC_PADDING_BYTES, 1, 32

.Lwmic_key_caption: .asciz "caption"
.Lwmic_key_arch: .asciz "osarchitecture"
.Lwmic_key_csname: .asciz "csname"
.Lwmic_key_ram: .asciz "totalvisiblememorysize"
.Lwmic_key_heap: .asciz "heapavailablekib"
.Lwmic_key_uptime: .asciz "uptimeseconds"
.Lwmic_key_device: .asciz "deviceid"
.Lwmic_key_filesystem: .asciz "filesystem"
.Lwmic_key_size: .asciz "size"
.Lwmic_key_space: .asciz "freespace"
.Lwmic_key_label: .asciz "volumename"
.Lwmic_key_type: .asciz "drivetype"
.Lwmic_label_caption: .asciz "Caption"
.Lwmic_label_arch: .asciz "OSArchitecture"
.Lwmic_label_csname: .asciz "CSName"
.Lwmic_label_ram: .asciz "TotalVisibleMemorySize"
.Lwmic_label_heap: .asciz "HeapAvailableKiB"
.Lwmic_label_uptime: .asciz "UptimeSeconds"
.Lwmic_label_device: .asciz "DeviceID"
.Lwmic_label_filesystem: .asciz "FileSystem"
.Lwmic_label_size: .asciz "Size"
.Lwmic_label_space: .asciz "FreeSpace"
.Lwmic_label_label: .asciz "VolumeName"
.Lwmic_label_type: .asciz "DriveType"
.Lwmic_constant_caption: .ascii "ArcticC OS"
.Lwmic_constant_caption_end:
.Lwmic_constant_arch: .ascii "32-bit"
.Lwmic_constant_arch_end:
.Lwmic_constant_unavailable: .ascii "Unavailable"
.Lwmic_constant_unavailable_end:
.Lwmic_constant_device: .ascii "C:"
.Lwmic_constant_device_end:
.Lwmic_constant_arcticfs: .ascii "ArcticFS"
.Lwmic_constant_arcticfs_end:

.balign 4
.Lwmic_os_fields:
    wmic_property caption
    wmic_property arch
    wmic_property csname
    wmic_property ram
    wmic_property heap
    wmic_property uptime
.Lwmic_os_end:
.Lwmic_disk_fields:
    wmic_property device
    wmic_property filesystem
    wmic_property size
    wmic_property space
    wmic_property label
    wmic_property type
.Lwmic_disk_end:
.Lwmic_class: .long 0
.Lwmic_fields: .long 0
.Lwmic_field_end: .long 0
.Lwmic_count: .long 0
.Lwmic_value_mode: .long 0
.Lwmic_ram_kib: .long 0
.Lwmic_heap_kib: .long 0
.Lwmic_uptime: .long 0
.Lwmic_disk_free: .long 0
.ifdef ARCTICC_BOOT_VOLUMES
.Lwmic_disk_label_length: .long 0
.Lwmic_disk_label: .zero ATA_VOLUME_TEXT_MAX
.balign 4
.endif
.Lwmic_selected: .zero WMIC_MAX_FIELDS * 4
.Lwmic_widths: .zero WMIC_MAX_FIELDS * 4
.Lwmic_number: .zero 12
.Lmanagement_break_enabled: .long 1
.Lmanagement_break_pending: .long 0
