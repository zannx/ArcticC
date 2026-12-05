.section .text
.code32

.set ATTR_PATH, BOOT_LOAD_ADDRESS + (.Lattr_path - multiboot_header)
.set ATTR_DISPLAY, BOOT_LOAD_ADDRESS + (.Lattr_display - multiboot_header)
.set ATTR_NUMBER, BOOT_LOAD_ADDRESS + (.Lattr_number - multiboot_header)
.set ATTR_PREFIX_BYTES, 7

.macro attr_select name, handler
    movl $(BOOT_LOAD_ADDRESS + (.Lattr_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lattr_\handler
.endm

.macro attr_write name, writer=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lattr_msg_\name - multiboot_header)), %esi
    movl $(.Lattr_msg_\name\()_end - .Lattr_msg_\name), %ecx
    call \writer
.endm

.globl boot_terminal_execute_attributes

boot_terminal_execute_attributes:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    attr_select attrib, attrib
    attr_select fsutil, fsutil
    xorl %eax, %eax
    jmp .Lattr_return

# The argument parser retains only the selected bit mask, final values and
# one path. An argument-free query displays files in the current directory.
.Lattr_attrib:
    xorl %ebx, %ebx
    xorl %ebp, %ebp
    xorl %edi, %edi
.Lattr_attrib_next:
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lattr_invalid
    jz .Lattr_attrib_parsed
    cmpl $2, %ecx
    jne .Lattr_attrib_path
    movw (%esi), %ax
    cmpb $43, %al
    je .Lattr_attrib_switch
    cmpb $45, %al
    jne .Lattr_attrib_path
.Lattr_attrib_switch:
    orb $32, %ah
    movl $FS_ATTRIBUTE_READ_ONLY, %edx
    cmpb $114, %ah
    je .Lattr_attrib_bit
    movl $FS_ATTRIBUTE_ARCHIVE, %edx
    cmpb $97, %ah
    jne .Lattr_invalid
.Lattr_attrib_bit:
    orl %edx, %ebx
    cmpb $43, %al
    je .Lattr_attrib_set
    notl %edx
    andl %edx, %ebp
    jmp .Lattr_attrib_next
.Lattr_attrib_set:
    orl %edx, %ebp
    jmp .Lattr_attrib_next
.Lattr_attrib_path:
    testl %edi, %edi
    jnz .Lattr_invalid
    movl $ATTR_PATH, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lattr_invalid
    movl $1, %edi
    jmp .Lattr_attrib_next
.Lattr_attrib_parsed:
    testl %edi, %edi
    jnz .Lattr_attrib_open
    testl %ebx, %ebx
    jnz .Lattr_invalid
.Lattr_attrib_open:
    call .Lfs_open
    testl %eax, %eax
    jz .Lattr_unavailable
    testl %edi, %edi
    jz .Lattr_list
    call .Lattr_file
    testl %eax, %eax
    jz .Lattr_missing
    testl %ebx, %ebx
    jz .Lattr_attrib_display
    pushl %ebp
    pushl $BOOT_INT
    pushl %ebx
    pushl $BOOT_INT
    pushl $ATTR_PATH
    pushl $BOOT_TEXT
    call boot_fs_set_attributes
    addl $24, %esp
    testl %eax, %eax
    jz .Lattr_write_failed
    call .Lattr_file
    testl %eax, %eax
    jz .Lattr_missing
.Lattr_attrib_display:
    call .Lattr_write_record
    jmp .Lattr_handled

.Lattr_file:
    movl ATTR_PATH, %ecx
    movl $(ATTR_PATH + 4), %esi
    call .Lfs_find
    testl %eax, %eax
    jz .Lattr_file_done
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lattr_file_done
    xorl %eax, %eax
.Lattr_file_done:
    ret

.Lattr_list:
    movl CMD_CWD, %ecx
    movl $(CMD_CWD + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lattr_missing
    xorl %ebx, %ebx
.Lattr_list_next:
    movl %ebx, %eax
    movl CMD_CWD, %ecx
    movl $(CMD_CWD + 4), %esi
    call .Lfs_child
    testl %eax, %eax
    jz .Lattr_handled
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lattr_list_advance
    call .Lattr_write_record
.Lattr_list_advance:
    incl %ebx
    cmpl $ATA_PRIVATE_SLOTS, %ebx
    jb .Lattr_list_next
    jmp .Lattr_handled

# Display the current flags and the absolute guest path, without allocating
# text or interpreting the path as a name on the host filesystem.
.Lattr_write_record:
    movl $0x20202020, ATTR_DISPLAY
    movb $32, ATTR_DISPLAY + 4
    movw $0x3a43, ATTR_DISPLAY + 5
    testb $FS_ATTRIBUTE_ARCHIVE, FS_RECORD_ATTRIBUTES(%eax)
    jz .Lattr_display_readonly
    movb $65, ATTR_DISPLAY
.Lattr_display_readonly:
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%eax)
    jz .Lattr_display_path
    movb $82, ATTR_DISPLAY + 2
.Lattr_display_path:
    leal FS_RECORD_PATH(%eax), %esi
    movzbl FS_RECORD_PATH_LENGTH(%eax), %edx
    xorl %ecx, %ecx
.Lattr_display_character:
    movb (%esi,%ecx), %al
    cmpb $47, %al
    jne .Lattr_display_store
    movb $92, %al
.Lattr_display_store:
    movb %al, ATTR_DISPLAY + ATTR_PREFIX_BYTES(%ecx)
    incl %ecx
    cmpl %edx, %ecx
    jb .Lattr_display_character
    addl $ATTR_PREFIX_BYTES, %ecx
    movl $ATTR_DISPLAY, %esi
    call boot_terminal_write
    jmp boot_terminal_newline

# The only physical guest storage namespace is the validated ArcticFS
# volume. Report allocatable record payload, excluding headers/unused image
# bytes and excluding all slots occupied by either a file or a directory.
.Lattr_fsutil:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lattr_invalid
    attr_select volume, fsutil_diskfree
    attr_select fsinfo, fsutil_volumeinfo
    jmp .Lattr_invalid
.Lattr_fsutil_diskfree:
    xorl %ebx, %ebx
    movl $(BOOT_LOAD_ADDRESS + (.Lattr_word_diskfree - multiboot_header)), %ebp
    jmp .Lattr_fsutil_subcommand
.Lattr_fsutil_volumeinfo:
    movl $1, %ebx
    movl $(BOOT_LOAD_ADDRESS + (.Lattr_word_volumeinfo - multiboot_header)), %ebp
.Lattr_fsutil_subcommand:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lattr_invalid
    movl %ebp, %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lattr_invalid
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lattr_invalid
    movl $(BOOT_LOAD_ADDRESS + (.Lattr_word_drive - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lattr_invalid
    call .Lcmd_no_arguments
    jnz .Lattr_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lattr_unavailable
    testl %ebx, %ebx
    jnz .Lattr_volume_info

    xorl %ebp, %ebp
    movl $FS_CATALOG, %edi
.Lattr_count_entry:
    cmpb $0, FS_RECORD_TYPE(%edi)
    jne .Lattr_count_next
    incl %ebp
.Lattr_count_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lattr_count_entry
    attr_write total_entries
    movl $ATA_PRIVATE_SLOTS, %eax
    call .Lattr_write_number_line
    attr_write free_entries
    movl %ebp, %eax
    call .Lattr_write_number_line
    attr_write total_payload
    movl $(ATA_PRIVATE_SLOTS * FS_TEXT_MAX), %eax
    call .Lattr_write_number_line
    attr_write free_payload
    imull $FS_TEXT_MAX, %ebp, %eax
    call .Lattr_write_number_line
    jmp .Lattr_handled
.Lattr_volume_info:
    attr_write volume
    attr_write version
    movl ATA_CATALOG_VERSION, %eax
    call .Lattr_write_number_line
    attr_write sector_size
    movl $FS_SECTOR_BYTES, %eax
    call .Lattr_write_number_line
    attr_write max_file
    movl $FS_TEXT_MAX, %eax
    call .Lattr_write_number_line
    attr_write supported_attributes
    jmp .Lattr_handled

.Lattr_write_number_line:
    pushl %ebx
    pushl %edi
    movl $10, %ebx
    movl $(ATTR_NUMBER + 10), %edi
.Lattr_write_number_digit:
    xorl %edx, %edx
    divl %ebx
    addb $48, %dl
    decl %edi
    movb %dl, (%edi)
    testl %eax, %eax
    jnz .Lattr_write_number_digit
    movl $(ATTR_NUMBER + 10), %ecx
    subl %edi, %ecx
    movl %edi, %esi
    call boot_terminal_write
    popl %edi
    popl %ebx
    jmp boot_terminal_newline

.Lattr_invalid:
    attr_write invalid, boot_terminal_pipeline_diagnostic
    jmp .Lattr_handled
.Lattr_missing:
    attr_write missing, boot_terminal_pipeline_diagnostic
    jmp .Lattr_handled
.Lattr_unavailable:
    attr_write unavailable, boot_terminal_pipeline_diagnostic
    jmp .Lattr_handled
.Lattr_write_failed:
    attr_write write_failed, boot_terminal_pipeline_diagnostic
.Lattr_handled:
    movl $1, %eax
.Lattr_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lattr_word_attrib: .asciz "attrib"
.Lattr_word_fsutil: .asciz "fsutil"
.Lattr_word_volume: .asciz "volume"
.Lattr_word_fsinfo: .asciz "fsinfo"
.Lattr_word_diskfree: .asciz "diskfree"
.Lattr_word_volumeinfo: .asciz "volumeinfo"
.Lattr_word_drive: .asciz "c:"
.Lattr_msg_invalid: .ascii "Invalid ATTRIB or FSUTIL arguments. Type HELP for syntax.\n"
.Lattr_msg_invalid_end:
.Lattr_msg_missing: .ascii "The system cannot find the file or path specified.\n"
.Lattr_msg_missing_end:
.Lattr_msg_unavailable: .ascii "No valid ArcticFS guest volume was found.\n"
.Lattr_msg_unavailable_end:
.Lattr_msg_write_failed: .ascii "The guest drive could not update the file attributes.\n"
.Lattr_msg_write_failed_end:
.Lattr_msg_total_entries: .ascii "Total catalog entries: "
.Lattr_msg_total_entries_end:
.Lattr_msg_free_entries: .ascii "Free catalog entries: "
.Lattr_msg_free_entries_end:
.Lattr_msg_total_payload: .ascii "Total allocatable payload bytes: "
.Lattr_msg_total_payload_end:
.Lattr_msg_free_payload: .ascii "Free allocatable payload bytes: "
.Lattr_msg_free_payload_end:
.Lattr_msg_volume: .ascii "Volume: C: (ArcticFS guest volume)\n"
.Lattr_msg_volume_end:
.Lattr_msg_version: .ascii "ArcticFS format version: "
.Lattr_msg_version_end:
.Lattr_msg_sector_size: .ascii "Record bytes: "
.Lattr_msg_sector_size_end:
.Lattr_msg_max_file: .ascii "Maximum file payload bytes: "
.Lattr_msg_max_file_end:
.Lattr_msg_supported_attributes: .ascii "File attributes: read-only, archive\n"
.Lattr_msg_supported_attributes_end:

.balign 4
.Lattr_path: .zero FS_PATH_MAX + 8
.Lattr_display: .zero FS_PATH_MAX + ATTR_PREFIX_BYTES
.Lattr_number: .zero 12
