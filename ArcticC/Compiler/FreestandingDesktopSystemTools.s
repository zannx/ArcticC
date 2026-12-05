.section .text
.code32

.set TOOLS_TEXT, BOOT_LOAD_ADDRESS + (.Ltools_text - multiboot_header)
.set TOOLS_IDENTIFY, BOOT_LOAD_ADDRESS + (.Ltools_identify - multiboot_header)
.set TOOLS_ATA_IDENTIFY_DEVICE, 0xec
.set TOOLS_ATA_MASTER_DEVICE, 0xa0

.macro tools_append name
    movl $(BOOT_LOAD_ADDRESS + (.Ltools_message_\name - multiboot_header)), %esi
    movl $(.Ltools_message_\name\()_end - .Ltools_message_\name), %ecx
    rep movsb
.endm

.macro tools_static name, literal
.Ltools_static_\name:
    .long .Ltools_static_\name\()_end - .Ltools_static_\name - 4
    .ascii "\literal"
.Ltools_static_\name\()_end:
.endm

.macro tools_text_result name
    movl $(BOOT_LOAD_ADDRESS + (.Ltools_static_\name - multiboot_header)), %eax
    movl $BOOT_TEXT, %edx
    jmp .Lfs_return
.endm

.globl boot_system_background_tasks
.globl boot_system_task_info
.globl boot_system_stop_task
.globl boot_system_disk_info
.globl boot_system_disk_label
.globl boot_system_disk_check

boot_system_background_tasks:
    fs_frame 4
    cld
    movl $TOOLS_TEXT, %edi
    tools_append task_list
    movl $0, -16(%ebp)
    xorl %ebx, %ebx
.Ltools_task_list_next:
    movl %ebx, %eax
    call boot_process_background_info
    testl %eax, %eax
    jz .Ltools_task_list_advance
    cmpl $0, -16(%ebp)
    je .Ltools_task_list_first
    tools_append separator
.Ltools_task_list_first:
    call .Ltools_append_unsigned
    incl -16(%ebp)
.Ltools_task_list_advance:
    incl %ebx
    cmpl $PROCESS_BACKGROUND_COUNT, %ebx
    jb .Ltools_task_list_next
    cmpl $0, -16(%ebp)
    jne .Ltools_finish_text
    tools_text_result no_tasks

boot_system_task_info:
    fs_frame 8
    call .Ltools_parse_pid
    testl %eax, %eax
    jz .Ltools_invalid_pid
    movl %eax, %ebx
    xorl %edi, %edi
.Ltools_task_info_next:
    movl %edi, %eax
    call boot_process_background_info
    cmpl %ebx, %eax
    je .Ltools_task_info_found
    incl %edi
    cmpl $PROCESS_BACKGROUND_COUNT, %edi
    jb .Ltools_task_info_next
    tools_text_result missing_pid
.Ltools_task_info_found:
    movl %edx, -16(%ebp)
    movl %ecx, -20(%ebp)
    cld
    movl $TOOLS_TEXT, %edi
    tools_append task_pid
    movl %ebx, %eax
    call .Ltools_append_unsigned
    tools_append divider
    movl -16(%ebp), %esi
    xorl %ecx, %ecx
.Ltools_task_name_count:
    cmpl $(PROCESS_BG_NAME_BYTES - 1), %ecx
    jae .Ltools_task_name_copy
    cmpb $0, (%esi,%ecx)
    je .Ltools_task_name_copy
    incl %ecx
    jmp .Ltools_task_name_count
.Ltools_task_name_copy:
    rep movsb
    tools_append slices
    movl -20(%ebp), %eax
    call .Ltools_append_unsigned
    jmp .Ltools_finish_text
.Ltools_invalid_pid:
    tools_text_result invalid_pid

boot_system_stop_task:
    fs_frame
    call .Ltools_parse_pid
    testl %eax, %eax
    jz .Lfs_return_false
    call boot_process_stop_background
    jmp .Lfs_return_bool

# Accept a positive signed PID or its decimal TextBox representation.
# Foreground PIDs 1 and 2 have no entry in the background task manager.
.Ltools_parse_pid:
    movl 12(%ebp), %eax
    cmpl $BOOT_INT, 8(%ebp)
    je .Ltools_pid_minimum
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Ltools_pid_invalid
    testl %eax, %eax
    jz .Ltools_pid_invalid
    movl (%eax), %ecx
    testl %ecx, %ecx
    jz .Ltools_pid_invalid
    cmpl $10, %ecx
    ja .Ltools_pid_invalid
    leal 4(%eax), %esi
    xorl %eax, %eax
.Ltools_pid_digit:
    movzbl (%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Ltools_pid_invalid
    cmpl $214748364, %eax
    ja .Ltools_pid_invalid
    jb .Ltools_pid_accumulate
    cmpl $7, %edx
    ja .Ltools_pid_invalid
.Ltools_pid_accumulate:
    leal (%eax,%eax,4), %eax
    leal (%edx,%eax,2), %eax
    incl %esi
    decl %ecx
    jnz .Ltools_pid_digit
.Ltools_pid_minimum:
    cmpl $3, %eax
    jl .Ltools_pid_invalid
    ret
.Ltools_pid_invalid:
    xorl %eax, %eax
    ret

boot_system_disk_info:
    fs_frame 8
    call .Lfs_open
    testl %eax, %eax
    jz .Ltools_disk_unavailable
    movl ATA_CATALOG_VERSION, %ebx
    call .Ltools_free_slots
    movl %eax, -16(%ebp)
    call .Ltools_disk_capacity_kib
    movl %eax, -20(%ebp)
    cld
    movl $TOOLS_TEXT, %edi
    tools_append disk_version
    movl %ebx, %eax
    call .Ltools_append_unsigned
    tools_append divider
    movl -20(%ebp), %eax
    testl %eax, %eax
    jz .Ltools_capacity_unknown
    call .Ltools_append_unsigned
    tools_append kib
    jmp .Ltools_disk_add_slots
.Ltools_capacity_unknown:
    tools_append unknown_capacity
.Ltools_disk_add_slots:
    tools_append free_slots
    movl -16(%ebp), %eax
    call .Ltools_append_slot_total
    jmp .Ltools_finish_text

boot_system_disk_label:
    fs_frame
    call boot_terminal_volume_label
    testl %eax, %eax
    jz .Ltools_disk_unavailable
    pushl %esi
    pushl %ecx
    cld
    movl $TOOLS_TEXT, %edi
    tools_append disk_label
    popl %ecx
    popl %esi
    rep movsb
    jmp .Ltools_finish_text

# Reopen the catalog from the device, checking record CRCs, canonical keys,
# unique paths, and parent directories through the filesystem's mount logic.
boot_system_disk_check:
    fs_frame
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Ltools_disk_unavailable
    call .Lfs_invalidate_catalog
    call .Lfs_open
    testl %eax, %eax
    jz .Ltools_disk_invalid
    cld
    movl $TOOLS_TEXT, %edi
    tools_append check_valid
    call .Ltools_free_slots
    negl %eax
    addl $ATA_PRIVATE_SLOTS, %eax
    call .Ltools_append_slot_total
    jmp .Ltools_finish_text
.Ltools_disk_unavailable:
    tools_text_result disk_unavailable
.Ltools_disk_invalid:
    tools_text_result disk_invalid

.Ltools_free_slots:
    movl $FS_CATALOG, %edx
    xorl %eax, %eax
.Ltools_free_next:
    cmpb $0, FS_RECORD_TYPE(%edx)
    jne .Ltools_free_advance
    incl %eax
.Ltools_free_advance:
    addl $FS_SECTOR_BYTES, %edx
    cmpl $FS_CATALOG_END, %edx
    jb .Ltools_free_next
    ret

.Ltools_append_slot_total:
    call .Ltools_append_unsigned
    movb $47, %al
    stosb
    movl $ATA_PRIVATE_SLOTS, %eax
    jmp .Ltools_append_unsigned

# Only called after mounting the private guest volume. IDENTIFY DEVICE reads
# fixed device metadata and reuses the bounded ATA wait path. Never write sectors.
.Ltools_disk_capacity_kib:
    pushl %ebx
    pushl %edi
    movw $ATA_ALT_STATUS_CONTROL, %dx
    movb $ATA_NO_INTERRUPT, %al
    outb %al, %dx
    movw $ATA_DEVICE, %dx
    movb $TOOLS_ATA_MASTER_DEVICE, %al
    outb %al, %dx
    call .Lata_delay
    movl $ATA_READY, %ebx
    call .Lata_wait
    testl %eax, %eax
    jz .Ltools_identify_failed
    xorb %al, %al
    movw $ATA_SECTOR_COUNT, %dx
    outb %al, %dx
    movw $ATA_LBA_LOW, %dx
    outb %al, %dx
    movw $ATA_LBA_MID, %dx
    outb %al, %dx
    movw $ATA_LBA_HIGH, %dx
    outb %al, %dx
    movw $ATA_STATUS_COMMAND, %dx
    movb $TOOLS_ATA_IDENTIFY_DEVICE, %al
    outb %al, %dx
    call .Lata_delay
    movl $(ATA_FAIL_ON_ERROR | ATA_READY | ATA_DATA_REQUEST), %ebx
    call .Lata_wait
    testl %eax, %eax
    jz .Ltools_identify_failed
    movw $ATA_DATA, %dx
    movl $ATA_SECTOR_WORDS, %ecx
    movl $TOOLS_IDENTIFY, %edi
    cld
    rep insw
    movl $(ATA_FAIL_ON_ERROR | ATA_READY), %ebx
    call .Lata_wait
    testl %eax, %eax
    jz .Ltools_identify_failed

    movw TOOLS_IDENTIFY + 106 * 2, %ax
    andw $0xd000, %ax
    cmpw $0x5000, %ax                     # Valid report of a larger logical sector.
    je .Ltools_identify_failed
    movw TOOLS_IDENTIFY + 83 * 2, %ax
    andw $0xc400, %ax
    cmpw $0x4400, %ax
    jne .Ltools_identify_lba28
    movl TOOLS_IDENTIFY + 100 * 2, %eax
    movl TOOLS_IDENTIFY + 102 * 2, %edx
    movl %eax, %ecx
    orl %edx, %ecx
    jnz .Ltools_identify_size
.Ltools_identify_lba28:
    testw $0x0200, TOOLS_IDENTIFY + 49 * 2
    jz .Ltools_identify_failed
    movl TOOLS_IDENTIFY + 60 * 2, %eax
    xorl %edx, %edx
.Ltools_identify_size:
    shrdl $1, %edx, %eax                  # 512-byte logical sectors to KiB.
    shrl $1, %edx
    jz .Ltools_identify_done
.Ltools_identify_failed:
    xorl %eax, %eax
.Ltools_identify_done:
    popl %edi
    popl %ebx
    ret

# Append an unsigned EAX to the bounded result buffer at EDI.
.Ltools_append_unsigned:
    pushl %ebx
    pushl %esi
    subl $12, %esp
    leal 12(%esp), %esi
    movl $10, %ebx
.Ltools_number_digit:
    xorl %edx, %edx
    divl %ebx
    addb $48, %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Ltools_number_digit
    leal 12(%esp), %ecx
    subl %esi, %ecx
    rep movsb
    addl $12, %esp
    popl %esi
    popl %ebx
    ret

.Ltools_finish_text:
    movl $TOOLS_TEXT, %esi
    movl %edi, %ecx
    subl %esi, %ecx
    jmp .Lfs_return_text

.Ltools_message_task_list: .ascii "Aktivni PID-i: "
.Ltools_message_task_list_end:
.Ltools_message_separator: .ascii ", "
.Ltools_message_separator_end:
.Ltools_message_task_pid: .ascii "PID "
.Ltools_message_task_pid_end:
.Ltools_message_divider: .ascii " | "
.Ltools_message_divider_end:
.Ltools_message_slices: .ascii " | Odseki: "
.Ltools_message_slices_end:
.Ltools_message_disk_version: .ascii "C: ArcticFS v"
.Ltools_message_disk_version_end:
.Ltools_message_kib: .ascii " KiB"
.Ltools_message_kib_end:
.Ltools_message_unknown_capacity: .ascii "Velikost ni znana"
.Ltools_message_unknown_capacity_end:
.Ltools_message_free_slots: .ascii " | Prosto "
.Ltools_message_free_slots_end:
.Ltools_message_disk_label: .ascii "Oznaka nosilca C: "
.Ltools_message_disk_label_end:
.Ltools_message_check_valid: .ascii "Imenik je veljaven. Zasedena mesta: "
.Ltools_message_check_valid_end:

.balign 4
tools_static no_tasks, "Ni aktivnih procesov v ozadju."
tools_static missing_pid, "Tega PID-a ni med aktivnimi opravili."
tools_static invalid_pid, "Vpiši veljaven PID procesa v ozadju."
tools_static disk_unavailable, "Nosilec ArcticFS ni na voljo."
tools_static disk_invalid, "Preverjanje imenika ni uspelo."

.balign 4
.Ltools_text: .zero 128
.Ltools_identify: .zero ATA_SECTOR_WORDS * 2
