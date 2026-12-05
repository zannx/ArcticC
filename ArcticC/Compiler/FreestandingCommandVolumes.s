.section .text
.code32

.set VOLUME_ALIAS_COUNT, 23         # D: through Z:. C: remains the private drive.
.set VOLUME_ALIAS_SIZE, FS_PATH_MAX + 8
.set VOLUME_ALIASES, BOOT_LOAD_ADDRESS + (.Lvolume_aliases - multiboot_header)
.set VOLUME_SCRIPT_END, -16
.set VOLUME_SELECTION, -20

.macro volume_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lvolume_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro volume_write name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lvolume_msg_\name - multiboot_header)), %esi
    movl $(.Lvolume_msg_\name\()_end - .Lvolume_msg_\name), %ecx
    call \routine
.endm

.globl boot_terminal_execute_volumes
.globl boot_terminal_drive_alias
.globl boot_terminal_volume_label

boot_terminal_execute_volumes:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $8, %esp
    volume_word subst
    jnz .Lvolume_subst
    volume_word label
    jnz .Lvolume_label
    volume_word diskpart
    jnz .Lvolume_diskpart
    volume_word format
    jnz .Lvolume_format
    # A mapped drive name at the prompt changes to its canonical directory.
    cmpl $2, %ecx
    jne .Lvolume_unknown
    cmpb $58, 1(%esi)
    jne .Lvolume_unknown
    movzbl (%esi), %eax
    call boot_terminal_drive_alias
    testl %eax, %eax
    jz .Lvolume_unknown
    movl %eax, %ebx
    call .Lvolume_no_arguments
    jnz .Lvolume_usage
    call .Lfs_open
    testl %eax, %eax
    jz .Lvolume_no_media
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lvolume_no_directory
    movl (%ebx), %ecx
    movl %ecx, CMD_CWD
    leal 4(%ebx), %esi
    movl $(CMD_CWD + 4), %edi
    cld
    rep movsb
    jmp .Lvolume_handled
.Lvolume_unknown:
    xorl %eax, %eax
    jmp .Lvolume_return

.Lvolume_subst:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lvolume_list_aliases
    js .Lvolume_usage
    cmpl $2, %ecx
    jne .Lvolume_usage
    cmpb $58, 1(%esi)
    jne .Lvolume_usage
    movzbl (%esi), %eax
    call .Lvolume_alias_slot
    testl %eax, %eax
    jz .Lvolume_usage
    movl %eax, %ebx
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lvolume_usage
    volume_word delete
    jnz .Lvolume_remove_alias
    # Resolve into scratch so an invalid alias target leaves the mapping intact.
    movl $CMD_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lvolume_usage
    call .Lvolume_no_arguments
    jnz .Lvolume_usage
    call .Lfs_open
    testl %eax, %eax
    jz .Lvolume_no_media
    movl CMD_PATH_A, %ecx
    movl $(CMD_PATH_A + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lvolume_no_directory
    movl CMD_PATH_A, %ecx
    addl $4, %ecx
    movl $CMD_PATH_A, %esi
    movl %ebx, %edi
    cld
    rep movsb
    jmp .Lvolume_handled
.Lvolume_remove_alias:
    call .Lvolume_no_arguments
    jnz .Lvolume_usage
    movl $0, (%ebx)
    jmp .Lvolume_handled
.Lvolume_list_aliases:
    xorl %ebx, %ebx
.Lvolume_list_alias:
    imull $VOLUME_ALIAS_SIZE, %ebx, %eax
    addl $VOLUME_ALIASES, %eax
    cmpl $0, (%eax)
    je .Lvolume_list_next_alias
    pushl %eax
    movl $(BOOT_LOAD_ADDRESS + (.Lvolume_drive_display - multiboot_header)), %esi
    leal 68(%ebx), %eax
    movb %al, (%esi)
    movl $(.Lvolume_drive_display_end - .Lvolume_drive_display), %ecx
    call boot_terminal_write
    popl %eax
    movl (%eax), %ecx
    leal 4(%eax), %esi
    call .Lvolume_write_dos_path
.Lvolume_list_next_alias:
    incl %ebx
    cmpl $VOLUME_ALIAS_COUNT, %ebx
    jb .Lvolume_list_alias
    jmp .Lvolume_handled

.Lvolume_write_dos_path:
    subl $FS_PATH_MAX, %esp
    movl %esp, %edi
    pushl %ecx
    cld
.Lvolume_dos_path_byte:
    lodsb
    cmpb $47, %al
    jne .Lvolume_dos_path_store
    movb $92, %al
.Lvolume_dos_path_store:
    stosb
    loop .Lvolume_dos_path_byte
    popl %ecx
    movl %esp, %esi
    call boot_terminal_write
    addl $FS_PATH_MAX, %esp
    jmp boot_terminal_newline

.Lvolume_label:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lvolume_show_label
    js .Lvolume_usage
    volume_word primary
    jz .Lvolume_usage
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lvolume_show_label
    js .Lvolume_usage
    volume_word delete
    jz .Lvolume_label_validate
    xorl %ecx, %ecx
.Lvolume_label_validate:
    cmpl $ATA_VOLUME_TEXT_MAX, %ecx
    ja .Lvolume_usage
    pushl %esi
    pushl %ecx
    leal (%esi,%ecx), %edi
    call .Lfs_validate_utf8
    testl %eax, %eax
    jz .Lvolume_label_bad_value
    call .Lvolume_no_arguments
    jnz .Lvolume_label_bad_value
    popl %ecx
    popl %esi
    call boot_ata_write_volume_label
    testl %eax, %eax
    jz .Lvolume_label_write_error
    jmp .Lvolume_handled
.Lvolume_label_bad_value:
    addl $8, %esp
    jmp .Lvolume_usage
.Lvolume_label_write_error:
    volume_write label_write_error, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled
.Lvolume_show_label:
    call boot_terminal_volume_label
    testl %eax, %eax
    jz .Lvolume_no_media
    pushl %esi
    pushl %ecx
    volume_write label_prefix
    popl %ecx
    popl %esi
    call boot_terminal_write
    call boot_terminal_newline
    jmp .Lvolume_handled

.Lvolume_diskpart:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lvolume_usage
    volume_word script
    jz .Lvolume_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lvolume_usage
    movl $CMD_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lvolume_usage
    call .Lvolume_no_arguments
    jnz .Lvolume_usage
    call .Lfs_open
    testl %eax, %eax
    jz .Lvolume_no_media
    movl $(CMD_PATH_A + 4), %esi
    movl CMD_PATH_A, %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lvolume_no_file
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lvolume_no_file
    leal FS_RECORD_TEXT(%eax), %ebx
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    leal (%ebx,%ecx), %eax
    movl %eax, VOLUME_SCRIPT_END(%ebp)
    movl $0, VOLUME_SELECTION(%ebp)
    cmpl $3, %ecx
    jb .Lvolume_diskpart_next
    cmpw $0xbbef, (%ebx)
    jne .Lvolume_diskpart_next
    cmpb $0xbf, 2(%ebx)
    jne .Lvolume_diskpart_next
    addl $3, %ebx
.Lvolume_diskpart_next:
    cmpl VOLUME_SCRIPT_END(%ebp), %ebx
    je .Lvolume_handled
    movl %ebx, %esi
.Lvolume_diskpart_line:
    cmpl VOLUME_SCRIPT_END(%ebp), %ebx
    je .Lvolume_diskpart_trim_left
    cmpb $10, (%ebx)
    je .Lvolume_diskpart_trim_left
    incl %ebx
    jmp .Lvolume_diskpart_line
.Lvolume_diskpart_trim_left:
    movl %ebx, %edx
    cmpl VOLUME_SCRIPT_END(%ebp), %ebx
    je .Lvolume_diskpart_skip_space
    incl %ebx
.Lvolume_diskpart_skip_space:
    cmpl %edx, %esi
    je .Lvolume_diskpart_next
    cmpb $32, (%esi)
    je .Lvolume_diskpart_left_byte
    cmpb $9, (%esi)
    jne .Lvolume_diskpart_trim_right
.Lvolume_diskpart_left_byte:
    incl %esi
    jmp .Lvolume_diskpart_skip_space
.Lvolume_diskpart_trim_right:
    cmpl %edx, %esi
    je .Lvolume_diskpart_next
    cmpb $32, -1(%edx)
    je .Lvolume_diskpart_right_byte
    cmpb $9, -1(%edx)
    je .Lvolume_diskpart_right_byte
    cmpb $13, -1(%edx)
    jne .Lvolume_diskpart_evaluate
.Lvolume_diskpart_right_byte:
    decl %edx
    jmp .Lvolume_diskpart_trim_right
.Lvolume_diskpart_evaluate:
    movl %edx, %ecx
    subl %esi, %ecx
    volume_word list_disk
    jnz .Lvolume_diskpart_disk_info
    volume_word list_volume
    jnz .Lvolume_diskpart_volume_info
    volume_word list_partition
    jnz .Lvolume_diskpart_partitions
    volume_word select_disk
    jnz .Lvolume_diskpart_select_disk
    volume_word select_volume
    jnz .Lvolume_diskpart_select_volume
    volume_word detail_disk
    jnz .Lvolume_diskpart_detail_disk
    volume_word detail_volume
    jnz .Lvolume_diskpart_detail_volume
    volume_word exit
    jnz .Lvolume_handled
    cmpl $3, %ecx
    jb .Lvolume_diskpart_unsupported
    movl %ecx, %eax
    movl $3, %ecx
    pushl %eax
    volume_word rem
    popl %ecx
    jz .Lvolume_diskpart_unsupported
    cmpl $3, %ecx
    je .Lvolume_diskpart_next
    cmpb $32, 3(%esi)
    je .Lvolume_diskpart_next
    cmpb $9, 3(%esi)
    je .Lvolume_diskpart_next
.Lvolume_diskpart_unsupported:
    volume_write diskpart_unsupported, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled
.Lvolume_diskpart_select_disk:
    movl $1, VOLUME_SELECTION(%ebp)
    volume_write disk_selected
    jmp .Lvolume_diskpart_next
.Lvolume_diskpart_select_volume:
    movl $2, VOLUME_SELECTION(%ebp)
    volume_write volume_selected
    jmp .Lvolume_diskpart_next
.Lvolume_diskpart_detail_disk:
    cmpl $1, VOLUME_SELECTION(%ebp)
    jne .Lvolume_diskpart_no_selection
.Lvolume_diskpart_disk_info:
    volume_write disk_info
    jmp .Lvolume_diskpart_next
.Lvolume_diskpart_detail_volume:
    cmpl $2, VOLUME_SELECTION(%ebp)
    jne .Lvolume_diskpart_no_selection
.Lvolume_diskpart_volume_info:
    volume_write volume_info
    jmp .Lvolume_diskpart_next
.Lvolume_diskpart_partitions:
    cmpl $1, VOLUME_SELECTION(%ebp)
    jne .Lvolume_diskpart_no_selection
    volume_write partitions
    jmp .Lvolume_diskpart_next
.Lvolume_diskpart_no_selection:
    volume_write selection_required, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled

.Lvolume_format:
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lvolume_format_unsupported
    cmpl $0, BATCH_DEPTH
    jne .Lvolume_format_unsupported
    cmpl $0, INVOCATION_DEPTH
    jne .Lvolume_format_unsupported
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lvolume_usage
    volume_word primary
    jz .Lvolume_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lvolume_usage
    volume_word quick
    jz .Lvolume_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lvolume_usage
    volume_word yes
    jz .Lvolume_usage
    call .Lvolume_no_arguments
    jnz .Lvolume_usage
    call boot_terminal_reference_qemu
    testl %eax, %eax
    jz .Lvolume_format_unsupported
    call .Lfs_open
    testl %eax, %eax
    jz .Lvolume_no_media
    # The longest surviving path is always a leaf. Clearing leaves first
    # keeps parent links valid even if a later record write fails.
.Lvolume_format_pick_leaf:
    movl $FS_CATALOG, %edi
    xorl %ebx, %ebx
    xorl %ecx, %ecx
.Lvolume_format_scan:
    cmpb $0, FS_RECORD_TYPE(%edi)
    je .Lvolume_format_scan_next
    movzbl FS_RECORD_PATH_LENGTH(%edi), %eax
    cmpl %ecx, %eax
    jbe .Lvolume_format_scan_next
    movl %eax, %ecx
    movl %edi, %ebx
.Lvolume_format_scan_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lvolume_format_scan
    testl %ebx, %ebx
    jz .Lvolume_format_done
    call .Lfs_clear_record
    movl %ebx, %eax
    call .Lfs_store_record
    testl %eax, %eax
    jnz .Lvolume_format_pick_leaf
    volume_write format_failed, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled
.Lvolume_format_done:
    movl $1, CMD_CWD
    movb $47, CMD_CWD + 4
    movl $0, SESSION_PATH_DEPTH
    movl $VOLUME_ALIASES, %edi
    movl $(VOLUME_ALIAS_COUNT * VOLUME_ALIAS_SIZE / 4), %ecx
    xorl %eax, %eax
    cld
    rep stosl
    volume_write formatted
    jmp .Lvolume_handled
.Lvolume_format_unsupported:
    volume_write format_unsupported, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled

.Lvolume_no_arguments:
    call boot_terminal_next_argument
    testl %eax, %eax
    ret
.Lvolume_no_directory:
    volume_write no_directory, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled
.Lvolume_no_file:
    volume_write no_file, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled
.Lvolume_no_media:
    volume_write no_media, boot_terminal_pipeline_diagnostic
    jmp .Lvolume_handled
.Lvolume_usage:
    volume_write usage, boot_terminal_pipeline_diagnostic
.Lvolume_handled:
    movl $1, %eax
.Lvolume_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# EAX contains one ASCII drive letter. This leaf ABI preserves string and
# position registers so the common path resolver can splice in the root.
boot_terminal_drive_alias:
    call .Lvolume_alias_slot
    testl %eax, %eax
    jz .Lvolume_alias_done
    cmpl $0, (%eax)
    jne .Lvolume_alias_done
    xorl %eax, %eax
.Lvolume_alias_done:
    ret
.Lvolume_alias_slot:
    orb $32, %al
    subl $100, %eax
    cmpl $VOLUME_ALIAS_COUNT, %eax
    jae .Lvolume_no_alias
    imull $VOLUME_ALIAS_SIZE, %eax
    addl $VOLUME_ALIASES, %eax
    ret
.Lvolume_no_alias:
    xorl %eax, %eax
    ret

# Return the current guest volume label as ESI+ECX with EAX=1, or zero if
# no private image exists. Old unlabelled images receive the historical name.
boot_terminal_volume_label:
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lvolume_label_result
    cmpl $ATA_VOLUME_TAG, ATA_VOLUME_HEADER + ATA_VOLUME_TAG_OFFSET
    jne .Lvolume_label_default
    movl ATA_VOLUME_HEADER + ATA_VOLUME_LENGTH_OFFSET, %ecx
    cmpl $ATA_VOLUME_TEXT_MAX, %ecx
    ja .Lvolume_label_default
    testl %ecx, %ecx
    jz .Lvolume_label_empty
    movl $(ATA_VOLUME_HEADER + ATA_VOLUME_TEXT_OFFSET), %esi
    pushl %edi
    pushl %ecx
    pushl %esi
    leal (%esi,%ecx), %edi
    call .Lfs_validate_utf8
    popl %esi
    popl %ecx
    popl %edi
    testl %eax, %eax
    jz .Lvolume_label_default
    ret
.Lvolume_label_empty:
    movl $(BOOT_LOAD_ADDRESS + (.Lvolume_empty_label - multiboot_header)), %esi
    movl $(.Lvolume_empty_label_end - .Lvolume_empty_label), %ecx
    ret
.Lvolume_label_default:
    movl $(BOOT_LOAD_ADDRESS + (.Lvolume_default_label - multiboot_header)), %esi
    movl $(.Lvolume_default_label_end - .Lvolume_default_label), %ecx
    movl $1, %eax
.Lvolume_label_result:
    ret

.Lvolume_word_subst: .asciz "subst"
.Lvolume_word_label: .asciz "label"
.Lvolume_word_diskpart: .asciz "diskpart"
.Lvolume_word_format: .asciz "format"
.Lvolume_word_delete: .asciz "/d"
.Lvolume_word_primary: .asciz "c:"
.Lvolume_word_script: .asciz "/s"
.Lvolume_word_quick: .asciz "/q"
.Lvolume_word_yes: .asciz "/y"
.Lvolume_word_list_disk: .asciz "list disk"
.Lvolume_word_list_volume: .asciz "list volume"
.Lvolume_word_list_partition: .asciz "list partition"
.Lvolume_word_select_disk: .asciz "select disk 0"
.Lvolume_word_select_volume: .asciz "select volume 0"
.Lvolume_word_detail_disk: .asciz "detail disk"
.Lvolume_word_detail_volume: .asciz "detail volume"
.Lvolume_word_exit: .asciz "exit"
.Lvolume_word_rem: .asciz "rem"
.Lvolume_drive_display: .ascii "D: => C:"
.Lvolume_drive_display_end:
.Lvolume_default_label: .ascii "ArcticFS"
.Lvolume_default_label_end:
.Lvolume_empty_label: .ascii "<none>"
.Lvolume_empty_label_end:
.Lvolume_msg_label_prefix: .ascii "Volume in drive C is "
.Lvolume_msg_label_prefix_end:
.Lvolume_msg_label_write_error: .ascii "Cannot update the private volume label on this platform or image.\n"
.Lvolume_msg_label_write_error_end:
.Lvolume_msg_no_directory: .ascii "The guest directory could not be found.\n"
.Lvolume_msg_no_directory_end:
.Lvolume_msg_no_file: .ascii "The guest DiskPart script could not be found.\n"
.Lvolume_msg_no_file_end:
.Lvolume_msg_no_media: .ascii "The private ArcticFS guest volume is unavailable.\n"
.Lvolume_msg_no_media_end:
.Lvolume_msg_usage: .ascii "Use SUBST [X: path|X: /D], LABEL [C: [name|/D]], DISKPART /S file, or FORMAT C: /Q /Y.\n"
.Lvolume_msg_usage_end:
.Lvolume_msg_diskpart_unsupported: .ascii "Unsupported DiskPart statement. Use LIST, SELECT, DETAIL, REM or EXIT.\n"
.Lvolume_msg_diskpart_unsupported_end:
.Lvolume_msg_selection_required: .ascii "Select disk 0 or volume 0 before requesting its details.\n"
.Lvolume_msg_selection_required_end:
.Lvolume_msg_disk_selected: .ascii "Disk 0 is now selected.\n"
.Lvolume_msg_disk_selected_end:
.Lvolume_msg_volume_selected: .ascii "Volume 0 is now selected.\n"
.Lvolume_msg_volume_selected_end:
.Lvolume_msg_disk_info: .ascii "Disk 0: primary IDE, private ArcticFS guest image.\n"
.Lvolume_msg_disk_info_end:
.Lvolume_msg_volume_info: .ascii "Volume 0   C:   ArcticFS   64 record slots\n"
.Lvolume_msg_volume_info_end:
.Lvolume_msg_partitions: .ascii "ArcticFS uses an unpartitioned private image.\n"
.Lvolume_msg_partitions_end:
.Lvolume_msg_format_unsupported: .ascii "Quick format requires the interactive reference QEMU guest and its private C: disk.\n"
.Lvolume_msg_format_unsupported_end:
.Lvolume_msg_format_failed: .ascii "Quick format stopped after a write failure. Some guest records may already be gone.\n"
.Lvolume_msg_format_failed_end:
.Lvolume_msg_formatted: .ascii "Quick format completed on the private ArcticFS volume C:.\n"
.Lvolume_msg_formatted_end:

.balign 4
.Lvolume_aliases: .zero VOLUME_ALIAS_COUNT * VOLUME_ALIAS_SIZE
