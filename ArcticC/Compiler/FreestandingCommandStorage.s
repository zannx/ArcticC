.section .text
.code32

.set STORAGE_PATH_BYTES, FS_PATH_MAX + 8
.set STORAGE_PLAN_BYTES, 12 + STORAGE_PATH_BYTES
.set STORAGE_PLAN_KIND, 0
.set STORAGE_PLAN_SOURCE, 4
.set STORAGE_PLAN_EXISTING, 8
.set STORAGE_PLAN_PATH, 12
.set STORAGE_PATH_A, BOOT_LOAD_ADDRESS + (.Lstorage_path_a - multiboot_header)
.set STORAGE_PATH_B, BOOT_LOAD_ADDRESS + (.Lstorage_path_b - multiboot_header)
.set STORAGE_TARGET, BOOT_LOAD_ADDRESS + (.Lstorage_target - multiboot_header)
.set STORAGE_PAYLOAD, BOOT_LOAD_ADDRESS + (.Lstorage_payload - multiboot_header)
.set STORAGE_NUMBER, BOOT_LOAD_ADDRESS + (.Lstorage_number - multiboot_header)
.set STORAGE_PLAN, BOOT_LOAD_ADDRESS + (.Lstorage_plan - multiboot_header)
.set STORAGE_BACKUP, BOOT_LOAD_ADDRESS + (.Lstorage_backup - multiboot_header)
.set STORAGE_COUNT, BOOT_LOAD_ADDRESS + (.Lstorage_count - multiboot_header)
.set STORAGE_NEEDED, BOOT_LOAD_ADDRESS + (.Lstorage_needed - multiboot_header)
.set STORAGE_SKIPPED, BOOT_LOAD_ADDRESS + (.Lstorage_skipped - multiboot_header)
.set STORAGE_FLAGS, BOOT_LOAD_ADDRESS + (.Lstorage_flags - multiboot_header)
.set STORAGE_ERROR, BOOT_LOAD_ADDRESS + (.Lstorage_error - multiboot_header)
.set STORAGE_RECOVERY, BOOT_LOAD_ADDRESS + (.Lstorage_recovery - multiboot_header)
.set STORAGE_RECOVERY_BAD, BOOT_LOAD_ADDRESS + (.Lstorage_recovery_bad - multiboot_header)
.set STORAGE_RECURSIVE, 1
.set STORAGE_EMPTY, 2
.set STORAGE_ROBOCOPY, 4
.set STORAGE_LIST, 8
.set STORAGE_COLLISION, 1
.set STORAGE_LONG_PATH, 2
.set STORAGE_FULL, 3
.set STORAGE_READ_ONLY, 4
.set STORAGE_DENIED, 5
.set STORAGE_BINARY_UNSUPPORTED, 6

.macro storage_command name
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_name_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lstorage_\name
.endm

.macro storage_message name, writer=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_msg_\name - multiboot_header)), %esi
    movl $(.Lstorage_msg_\name\()_end - .Lstorage_msg_\name), %ecx
    call \writer
.endm

.globl boot_terminal_execute_storage

boot_terminal_execute_storage:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    storage_command comp
    storage_command replace
    storage_command xcopy
    storage_command robocopy
    storage_command chkdsk
    storage_command recover
    xorl %eax, %eax
    jmp .Lstorage_return

.Lstorage_comp:
    call .Lstorage_two_paths
    testl %eax, %eax
    jz .Lstorage_invalid
    call .Lcmd_no_arguments
    jnz .Lstorage_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lstorage_unavailable
    movl $STORAGE_PATH_A, %eax
    call .Lstorage_file
    testl %eax, %eax
    jz .Lstorage_missing
    movl %eax, %ebx
    movl $STORAGE_PATH_B, %eax
    call .Lstorage_file
    testl %eax, %eax
    jz .Lstorage_missing
    leal FS_RECORD_TEXT(%ebx), %esi
    leal FS_RECORD_TEXT(%eax), %edi
    movzwl FS_RECORD_TEXT_LENGTH(%ebx), %ebx
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %edx
    movl %ebx, %ecx
    cmpl %edx, %ecx
    cmoval %edx, %ecx
    movl %ecx, %ebp
    testl %ecx, %ecx
    jz .Lstorage_comp_lengths
    cld
    repe cmpsb
    jne .Lstorage_comp_difference
.Lstorage_comp_lengths:
    cmpl %ebx, %edx
    je .Lstorage_comp_equal
    incl %ebp
    xorl %ecx, %ecx
.Lstorage_comp_difference:
    subl %ecx, %ebp
    storage_message comp_different
    movl %ebp, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    jmp .Lstorage_handled
.Lstorage_comp_equal:
    storage_message comp_equal
    jmp .Lstorage_handled

# Only replace two explicit existing files after affirmative /Y. An existing
# directory never becomes an implicit choice of file to overwrite.
.Lstorage_replace:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lstorage_replace_consent
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_opt_y - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lstorage_replace_consent
    call .Lstorage_two_paths
    testl %eax, %eax
    jz .Lstorage_invalid
    call .Lcmd_no_arguments
    jnz .Lstorage_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lstorage_unavailable
    movl $STORAGE_PATH_A, %eax
    call .Lstorage_file
    testl %eax, %eax
    jz .Lstorage_missing
    movl %eax, %ebx
    movl $STORAGE_PATH_B, %eax
    call .Lstorage_file
    testl %eax, %eax
    jz .Lstorage_missing
    cmpl %eax, %ebx
    je .Lstorage_same_source
    movl %ebx, %eax
    movl $STORAGE_PATH_B, %edx
    call .Lstorage_copy_record
    testl %eax, %eax
    jz .Lstorage_write_failed
    storage_message replace_done
    jmp .Lstorage_handled
.Lstorage_replace_consent:
    storage_message replace_consent, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled

# Force a fresh read of the actual guest image, even if an earlier command
# populated the in-memory catalog. Do not repair or write any record.
.Lstorage_chkdsk:
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lstorage_invalid
    jz .Lstorage_chkdsk_open
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_opt_drive - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lstorage_invalid
    call .Lcmd_no_arguments
    jnz .Lstorage_invalid
.Lstorage_chkdsk_open:
    call .Lfs_invalidate_catalog
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lstorage_unavailable
    call .Lfs_open
    testl %eax, %eax
    jz .Lstorage_chkdsk_invalid
    movl $FS_CATALOG, %edi
    xorl %ebx, %ebx
    xorl %ebp, %ebp
    xorl %ecx, %ecx
.Lstorage_chkdsk_count:
    cmpb $FS_FILE, FS_RECORD_TYPE(%edi)
    je .Lstorage_chkdsk_file
    cmpb $FS_BINARY, FS_RECORD_TYPE(%edi)
    jne .Lstorage_chkdsk_directory
.Lstorage_chkdsk_file:
    incl %ebp
    jmp .Lstorage_chkdsk_next
.Lstorage_chkdsk_directory:
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    jne .Lstorage_chkdsk_link
    incl %ebx
    jmp .Lstorage_chkdsk_next
.Lstorage_chkdsk_link:
    cmpb $FS_LINK, FS_RECORD_TYPE(%edi)
    jne .Lstorage_chkdsk_next
    incl %ecx
.Lstorage_chkdsk_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lstorage_chkdsk_count
    movl %ecx, %edi
    storage_message chkdsk_valid
    storage_message chkdsk_files
    movl %ebp, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    storage_message chkdsk_directories
    movl %ebx, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    storage_message chkdsk_links
    movl %edi, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    storage_message chkdsk_free
    movl $ATA_PRIVATE_SLOTS, %eax
    subl %ebx, %eax
    subl %ebp, %eax
    subl %edi, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    jmp .Lstorage_handled
.Lstorage_chkdsk_invalid:
    storage_message chkdsk_invalid, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled

# Read each record straight from the private guest volume after checking its
# marker. Unlike mounting, this does not require the other records or the
# requested file's parent to be intact. Only one independently valid match
# may be returned. Preserve the bytes of a readable file without disk writes.
.Lstorage_recover:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lstorage_invalid
    movl $STORAGE_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lstorage_invalid
    call .Lcmd_no_arguments
    jnz .Lstorage_invalid
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lstorage_unavailable
    movl $0, STORAGE_RECOVERY_BAD
    xorl %ebp, %ebp
    movl $1, %ebx
.Lstorage_recover_read:
    movl %ebx, %eax
    movl $STORAGE_RECOVERY, %edi
    call boot_ata_read_private_sector
    testl %eax, %eax
    jz .Lstorage_recover_bad
    call .Lfs_check_record
    testl %eax, %eax
    jz .Lstorage_recover_bad
    cmpb $FS_FILE, FS_RECORD_TYPE(%edi)
    jne .Lstorage_recover_advance
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    cmpl STORAGE_PATH_A, %ecx
    jne .Lstorage_recover_advance
    leal FS_RECORD_PATH(%edi), %esi
    movl $(STORAGE_PATH_A + 4), %edi
    cld
    repe cmpsb
    jne .Lstorage_recover_advance
    testl %ebp, %ebp
    jnz .Lstorage_recover_ambiguous
    movl $1, %ebp
    movzwl STORAGE_RECOVERY + FS_RECORD_TEXT_LENGTH, %ecx
    movl %ecx, STORAGE_PAYLOAD
    movl $(STORAGE_RECOVERY + FS_RECORD_TEXT), %esi
    movl $(STORAGE_PAYLOAD + 4), %edi
    rep movsb
    jmp .Lstorage_recover_advance
.Lstorage_recover_bad:
    incl STORAGE_RECOVERY_BAD
.Lstorage_recover_advance:
    incl %ebx
    cmpl $ATA_PRIVATE_SLOTS, %ebx
    jbe .Lstorage_recover_read
    testl %ebp, %ebp
    jz .Lstorage_recover_missing
    cmpl $0, STORAGE_RECOVERY_BAD
    je .Lstorage_recover_emit
    storage_message recover_skipped, boot_terminal_pipeline_diagnostic
.Lstorage_recover_emit:
    movl $(STORAGE_PAYLOAD + 4), %esi
    movl STORAGE_PAYLOAD, %ecx
    call boot_terminal_write
    jmp .Lstorage_handled
.Lstorage_recover_ambiguous:
    storage_message recover_ambiguous, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_recover_missing:
    storage_message recover_missing, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled

# Collect every new target before writing. Parent-first catalog traversal
# keeps planned child paths valid during creation and reverse rollback.
.Lstorage_xcopy:
    movl $0, STORAGE_FLAGS
    jmp .Lstorage_copy_initialize
.Lstorage_robocopy:
    movl $STORAGE_ROBOCOPY, STORAGE_FLAGS
.Lstorage_copy_initialize:
    movl $0, STORAGE_COUNT
    movl $0, STORAGE_NEEDED
    movl $0, STORAGE_SKIPPED
    movl $0, STORAGE_ERROR
    xorl %ebx, %ebx
.Lstorage_xcopy_argument:
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lstorage_invalid
    jz .Lstorage_xcopy_arguments_done
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_opt_s - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lstorage_xcopy_subdirectories
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_opt_e - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lstorage_xcopy_empty_directories
    movl $(BOOT_LOAD_ADDRESS + (.Lstorage_opt_l - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lstorage_copy_list_option
    cmpl $2, %ebx
    jae .Lstorage_invalid
    movl $STORAGE_PATH_A, %eax
    testl %ebx, %ebx
    jz .Lstorage_xcopy_argument_path
    movl $STORAGE_PATH_B, %eax
.Lstorage_xcopy_argument_path:
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lstorage_invalid
    incl %ebx
    jmp .Lstorage_xcopy_argument
.Lstorage_xcopy_subdirectories:
    orl $STORAGE_RECURSIVE, STORAGE_FLAGS
    jmp .Lstorage_xcopy_argument
.Lstorage_xcopy_empty_directories:
    orl $(STORAGE_RECURSIVE | STORAGE_EMPTY), STORAGE_FLAGS
    jmp .Lstorage_xcopy_argument
.Lstorage_copy_list_option:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jz .Lstorage_invalid
    orl $STORAGE_LIST, STORAGE_FLAGS
    jmp .Lstorage_xcopy_argument
.Lstorage_xcopy_arguments_done:
    cmpl $2, %ebx
    jne .Lstorage_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lstorage_unavailable
    cmpl $1, STORAGE_PATH_A
    je .Lstorage_xcopy_directory
    movl $STORAGE_PATH_A, %eax
    call .Lstorage_named_entry
    testl %eax, %eax
    jz .Lstorage_missing
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    je .Lstorage_xcopy_directory
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_source_file

    # A single file may name a new file or be copied into an existing folder.
    movl %eax, %ebp
    movl STORAGE_PATH_B, %ecx
    movl $(STORAGE_PATH_B + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lstorage_xcopy_file_explicit
    leal FS_RECORD_PATH(%ebp), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebp), %ecx
    call .Lfs_parent_length
    cmpl $1, %ecx
    je .Lstorage_xcopy_file_basename
    incl %ecx
.Lstorage_xcopy_file_basename:
    addl %ecx, %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebp), %eax
    subl %ecx, %eax
    movl %eax, %ecx
    jmp .Lstorage_xcopy_file_target
.Lstorage_xcopy_file_explicit:
    xorl %ecx, %ecx
.Lstorage_xcopy_file_target:
    call .Lstorage_join_target
    testl %eax, %eax
    jz .Lstorage_plan_error
    call .Lstorage_target_parent
    testl %eax, %eax
    jz .Lstorage_missing_parent
    movl %ebp, %eax
    call .Lfs_resolve_regular
    testl %eax, %eax
    jz .Lstorage_missing
    movzbl FS_RECORD_TYPE(%eax), %edx
    call .Lstorage_plan_entry
    testl %eax, %eax
    jz .Lstorage_plan_error
    jmp .Lstorage_check_space

.Lstorage_xcopy_directory:
    movl STORAGE_PATH_A, %edx
    movl STORAGE_PATH_B, %ecx
    movl $(STORAGE_PATH_A + 4), %edi
    movl $(STORAGE_PATH_B + 4), %esi
    cmpl %edx, %ecx
    jne .Lstorage_xcopy_cycle
    cld
    repe cmpsb
    je .Lstorage_same_source
    jmp .Lstorage_xcopy_root
.Lstorage_xcopy_cycle:
    call .Lstorage_descendant
    testl %eax, %eax
    jnz .Lstorage_nested_target
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jz .Lstorage_xcopy_root
    movl STORAGE_PATH_B, %edx
    movl STORAGE_PATH_A, %ecx
    movl $(STORAGE_PATH_B + 4), %edi
    movl $(STORAGE_PATH_A + 4), %esi
    call .Lstorage_descendant
    testl %eax, %eax
    jnz .Lstorage_robo_overlapping
.Lstorage_xcopy_root:
    xorl %ecx, %ecx
    call .Lstorage_join_target
    testl %eax, %eax
    jz .Lstorage_plan_error
    call .Lstorage_target_parent
    testl %eax, %eax
    jz .Lstorage_missing_parent
    xorl %eax, %eax
    movl $FS_DIRECTORY, %edx
    call .Lstorage_plan_entry
    testl %eax, %eax
    jz .Lstorage_plan_error
    movl STORAGE_PATH_A, %ecx
    movl $(STORAGE_PATH_A + 4), %esi
    call .Lstorage_plan_directory
    testl %eax, %eax
    jz .Lstorage_plan_error

.Lstorage_check_space:
    testl $STORAGE_LIST, STORAGE_FLAGS
    jnz .Lstorage_list_plan
    movl $FS_CATALOG, %edi
    xorl %ecx, %ecx
.Lstorage_count_free:
    cmpb $0, FS_RECORD_TYPE(%edi)
    jne .Lstorage_count_next
    incl %ecx
.Lstorage_count_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lstorage_count_free
    cmpl %ecx, STORAGE_NEEDED
    ja .Lstorage_disk_full

    movl $STORAGE_PLAN, %ebx
    xorl %ebp, %ebp
.Lstorage_execute_plan:
    cmpl STORAGE_COUNT, %ebp
    jae .Lstorage_xcopy_done
    leal STORAGE_PLAN_PATH(%ebx), %edx
    cmpl $FS_DIRECTORY, STORAGE_PLAN_KIND(%ebx)
    je .Lstorage_execute_directory
    movl STORAGE_PLAN_SOURCE(%ebx), %eax
    call .Lstorage_copy_record
    jmp .Lstorage_execute_check
.Lstorage_execute_directory:
    pushl %edx
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
.Lstorage_execute_check:
    testl %eax, %eax
    jz .Lstorage_rollback_probe
    incl %ebp
    addl $STORAGE_PLAN_BYTES, %ebx
    jmp .Lstorage_execute_plan
.Lstorage_xcopy_done:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_summary
    storage_message xcopy_done
    movl STORAGE_COUNT, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    jmp .Lstorage_handled

.Lstorage_list_plan:
    movl $STORAGE_PLAN, %ebx
    xorl %ebp, %ebp
.Lstorage_list_next:
    cmpl STORAGE_COUNT, %ebp
    jae .Lstorage_robo_summary
    cmpl $0, STORAGE_PLAN_EXISTING(%ebx)
    jne .Lstorage_list_update
    cmpl $FS_DIRECTORY, STORAGE_PLAN_KIND(%ebx)
    jne .Lstorage_list_new_file
    storage_message list_directory
    jmp .Lstorage_list_path
.Lstorage_list_new_file:
    storage_message list_file
    jmp .Lstorage_list_path
.Lstorage_list_update:
    storage_message list_update
.Lstorage_list_path:
    leal STORAGE_PLAN_PATH(%ebx), %eax
    movl (%eax), %ecx
    leal 4(%eax), %esi
    call boot_terminal_write
    call boot_terminal_newline
    addl $STORAGE_PLAN_BYTES, %ebx
    incl %ebp
    jmp .Lstorage_list_next
.Lstorage_robo_summary:
    testl $STORAGE_LIST, STORAGE_FLAGS
    jz .Lstorage_robo_totals
    storage_message list_done
.Lstorage_robo_totals:
    storage_message robo_new
    movl STORAGE_NEEDED, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    storage_message robo_updated
    movl STORAGE_COUNT, %eax
    subl STORAGE_NEEDED, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    storage_message robo_skipped
    movl STORAGE_SKIPPED, %eax
    call .Lstorage_decimal
    call boot_terminal_newline
    jmp .Lstorage_handled

    # A failed device write can still have reached the image. Reopen it
    # before rollback and include the attempted path if it now exists.
.Lstorage_rollback_probe:
    call .Lfs_open
    testl %eax, %eax
    jz .Lstorage_rollback_failed
    cmpl $0, STORAGE_PLAN_EXISTING(%ebx)
    jne .Lstorage_rollback_include
    leal STORAGE_PLAN_PATH(%ebx), %eax
    call .Lstorage_named_entry
    testl %eax, %eax
    jz .Lstorage_rollback
.Lstorage_rollback_include:
    incl %ebp
    addl $STORAGE_PLAN_BYTES, %ebx
.Lstorage_rollback:
    testl %ebp, %ebp
    jz .Lstorage_rollback_done
    decl %ebp
    subl $STORAGE_PLAN_BYTES, %ebx
    cmpl $0, STORAGE_PLAN_EXISTING(%ebx)
    jne .Lstorage_rollback_existing
    leal STORAGE_PLAN_PATH(%ebx), %eax
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_delete
    addl $8, %esp
    jmp .Lstorage_rollback_check
.Lstorage_rollback_existing:
    # This pointer was captured in the original validated catalog; no new
    # record could use a slot that belonged to an existing destination.
    imull $FS_SECTOR_BYTES, %ebp, %esi
    addl $STORAGE_BACKUP, %esi
    movl $FS_WRITE, %edi
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep movsl
    movl STORAGE_PLAN_EXISTING(%ebx), %eax
    call .Lfs_store_record_with_timestamp
.Lstorage_rollback_check:
    testl %eax, %eax
    jz .Lstorage_rollback_failed
    jmp .Lstorage_rollback
.Lstorage_rollback_done:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_rolled_back
    storage_message rollback_done, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_rolled_back:
    storage_message robo_rollback_done, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_rollback_failed:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_rollback_failed
    storage_message rollback_failed, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_rollback_failed:
    storage_message robo_rollback_failed, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled

# ESI/ECX is the source directory whose direct children are being planned.
# No disk writes occur during this walk, so all source record pointers stay
# live and the same catalog safely supplies both source and collision checks.
.Lstorage_plan_directory:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ecx
    xorl %ebx, %ebx
.Lstorage_plan_child:
    movl %ebx, %eax
    movl -8(%ebp), %esi
    movl -16(%ebp), %ecx
    call .Lfs_child
    testl %eax, %eax
    jz .Lstorage_directory_planned
    movl %eax, %edi
    # A tree copy keeps its traversal inside the explicit source subtree.
    cmpb $FS_LINK, FS_RECORD_TYPE(%edi)
    je .Lstorage_plan_child_next
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    jne .Lstorage_plan_child_entry
    testl $STORAGE_RECURSIVE, STORAGE_FLAGS
    jz .Lstorage_plan_child_next
    testl $STORAGE_EMPTY, STORAGE_FLAGS
    jnz .Lstorage_plan_child_entry
    call .Lstorage_directory_has_file
    testl %eax, %eax
    jz .Lstorage_plan_child_next
.Lstorage_plan_child_entry:
    movl %edi, %eax
    call .Lstorage_plan_member
    testl %eax, %eax
    jz .Lstorage_directory_return
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    jne .Lstorage_plan_child_next
    leal FS_RECORD_PATH(%edi), %esi
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    call .Lstorage_plan_directory
    testl %eax, %eax
    jz .Lstorage_directory_return
.Lstorage_plan_child_next:
    incl %ebx
    cmpl $ATA_PRIVATE_SLOTS, %ebx
    jb .Lstorage_plan_child
.Lstorage_directory_planned:
    movl $1, %eax
.Lstorage_directory_return:
    addl $4, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lstorage_directory_has_file:
    pushl %ebp
    pushl %ebx
    pushl %edi
    movl %eax, %ebx
    movl $FS_CATALOG, %ebp
.Lstorage_has_file_slot:
    cmpb $FS_FILE, FS_RECORD_TYPE(%ebp)
    je .Lstorage_has_file_path
    cmpb $FS_BINARY, FS_RECORD_TYPE(%ebp)
    jne .Lstorage_has_file_next
.Lstorage_has_file_path:
    leal FS_RECORD_PATH(%ebp), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebp), %ecx
    leal FS_RECORD_PATH(%ebx), %edi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %edx
    call .Lstorage_descendant
    testl %eax, %eax
    jnz .Lstorage_has_file_return
.Lstorage_has_file_next:
    addl $FS_SECTOR_BYTES, %ebp
    cmpl $FS_CATALOG_END, %ebp
    jb .Lstorage_has_file_slot
    xorl %eax, %eax
.Lstorage_has_file_return:
    popl %edi
    popl %ebx
    popl %ebp
    ret

# Return the suffix offset if ESI/ECX names a strict child of EDI/EDX.
.Lstorage_descendant:
    cmpl %edx, %ecx
    jbe .Lstorage_false
    cmpl $1, %edx
    je .Lstorage_descendant_root
    cmpb $47, (%esi,%edx)
    jne .Lstorage_false
    pushl %esi
    pushl %edi
    pushl %ecx
    movl %edx, %ecx
    cld
    repe cmpsb
    popl %ecx
    popl %edi
    popl %esi
    jne .Lstorage_false
    leal 1(%edx), %eax
    ret
.Lstorage_descendant_root:
    movl $1, %eax
    ret

.Lstorage_plan_member:
    pushl %ebx
    movl %eax, %ebx
    movl STORAGE_PATH_A, %edx
    cmpl $1, %edx
    je .Lstorage_plan_member_suffix
    incl %edx
.Lstorage_plan_member_suffix:
    leal FS_RECORD_PATH(%ebx,%edx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    subl %edx, %ecx
    call .Lstorage_join_target
    testl %eax, %eax
    jz .Lstorage_plan_member_return
    movl %ebx, %eax
    movzbl FS_RECORD_TYPE(%ebx), %edx
    call .Lstorage_plan_entry
.Lstorage_plan_member_return:
    popl %ebx
    ret

# Join the destination root and an optional suffix ESI/ECX without changing
# either. Both together must fit the normal ArcticFS path limit.
.Lstorage_join_target:
    pushl %ebx
    pushl %edi
    movl %esi, %ebx
    movl %ecx, %edx
    movl STORAGE_PATH_B, %ecx
    leal (%ecx,%edx), %eax
    testl %edx, %edx
    jz .Lstorage_join_length
    cmpl $1, %ecx
    je .Lstorage_join_length
    incl %eax
.Lstorage_join_length:
    cmpl $FS_PATH_MAX, %eax
    ja .Lstorage_join_long
    movl %eax, STORAGE_TARGET
    movl $(STORAGE_PATH_B + 4), %esi
    movl $(STORAGE_TARGET + 4), %edi
    cld
    rep movsb
    testl %edx, %edx
    jz .Lstorage_join_terminate
    cmpl $1, STORAGE_PATH_B
    je .Lstorage_join_suffix
    movb $47, (%edi)
    incl %edi
.Lstorage_join_suffix:
    movl %ebx, %esi
    movl %edx, %ecx
    rep movsb
.Lstorage_join_terminate:
    movb $0, (%edi)
    movl $1, %eax
    jmp .Lstorage_join_return
.Lstorage_join_long:
    movl $STORAGE_LONG_PATH, STORAGE_ERROR
    xorl %eax, %eax
.Lstorage_join_return:
    popl %edi
    popl %ebx
    ret

.Lstorage_target_parent:
    movl STORAGE_TARGET, %ecx
    cmpl $1, %ecx
    je .Lstorage_true
    movl $(STORAGE_TARGET + 4), %esi
    call .Lfs_parent_length
    jmp .Lfs_directory_exists

# EAX is the source catalog record (or zero for a synthesized root folder).
# EDX is the target kind. Both commands reuse compatible directories. In
# incremental mode an identical file needs no write; a changed file needs a
# writable existing target and a saved copy of its entire original record.
.Lstorage_plan_entry:
    pushl %ebp
    pushl %ebx
    pushl %edi
    movl %eax, %ebp
    movl %edx, %ebx
    cmpl $FS_BINARY, %ebx
    je .Lstorage_plan_binary
    cmpl $1, STORAGE_TARGET
    jne .Lstorage_plan_lookup
    cmpl $FS_DIRECTORY, %ebx
    je .Lstorage_plan_saved
    jmp .Lstorage_plan_collision
.Lstorage_plan_lookup:
    movl $STORAGE_TARGET, %eax
    call .Lstorage_named_entry
    testl %eax, %eax
    jz .Lstorage_plan_new
    cmpl $FS_DIRECTORY, %ebx
    jne .Lstorage_plan_existing_file
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    je .Lstorage_plan_saved
    jmp .Lstorage_plan_collision
.Lstorage_plan_existing_file:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jz .Lstorage_plan_collision
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lstorage_plan_collision
    movl %eax, %edx
    movl %ebp, %eax
    call .Lstorage_equal_file_payloads
    testl %eax, %eax
    jnz .Lstorage_plan_identical
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%edx)
    jnz .Lstorage_plan_read_only
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%edx)
    jnz .Lstorage_plan_denied
    jmp .Lstorage_plan_add
.Lstorage_plan_identical:
    incl STORAGE_SKIPPED
    jmp .Lstorage_plan_saved
.Lstorage_plan_new:
    xorl %edx, %edx
    incl STORAGE_NEEDED
.Lstorage_plan_add:
    movl STORAGE_COUNT, %eax
    cmpl $ATA_PRIVATE_SLOTS, %eax
    jae .Lstorage_plan_full
    imull $STORAGE_PLAN_BYTES, %eax, %edi
    addl $STORAGE_PLAN, %edi
    movl %ebx, STORAGE_PLAN_KIND(%edi)
    movl %ebp, STORAGE_PLAN_SOURCE(%edi)
    movl %edx, STORAGE_PLAN_EXISTING(%edi)
    testl %edx, %edx
    jz .Lstorage_plan_copy_target
    pushl %edi
    imull $FS_SECTOR_BYTES, %eax, %edi
    addl $STORAGE_BACKUP, %edi
    movl %edx, %esi
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep movsl
    popl %edi
.Lstorage_plan_copy_target:
    addl $STORAGE_PLAN_PATH, %edi
    movl $STORAGE_TARGET, %esi
    movl STORAGE_TARGET, %ecx
    addl $5, %ecx
    cld
    rep movsb
    incl STORAGE_COUNT
.Lstorage_plan_saved:
    movl $1, %eax
    jmp .Lstorage_plan_return
.Lstorage_plan_collision:
    movl $STORAGE_COLLISION, STORAGE_ERROR
    jmp .Lstorage_plan_failed
.Lstorage_plan_read_only:
    movl $STORAGE_READ_ONLY, STORAGE_ERROR
    jmp .Lstorage_plan_failed
.Lstorage_plan_denied:
    movl $STORAGE_DENIED, STORAGE_ERROR
    jmp .Lstorage_plan_failed
.Lstorage_plan_binary:
    movl $STORAGE_BINARY_UNSUPPORTED, STORAGE_ERROR
    jmp .Lstorage_plan_failed
.Lstorage_plan_full:
    movl $STORAGE_FULL, STORAGE_ERROR
.Lstorage_plan_failed:
    xorl %eax, %eax
.Lstorage_plan_return:
    popl %edi
    popl %ebx
    popl %ebp
    ret

# Compare payloads in two validated file records; preserve EDX for the caller
# so the existing destination slot remains available on either outcome.
.Lstorage_equal_file_payloads:
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    cmpw %cx, FS_RECORD_TEXT_LENGTH(%edx)
    jne .Lstorage_false
    pushl %esi
    pushl %edi
    leal FS_RECORD_TEXT(%eax), %esi
    leal FS_RECORD_TEXT(%edx), %edi
    cld
    repe cmpsb
    sete %al
    movzbl %al, %eax
    popl %edi
    popl %esi
    ret

.Lstorage_two_paths:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lstorage_false
    movl $STORAGE_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lstorage_false
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lstorage_false
    movl $STORAGE_PATH_B, %eax
    jmp boot_terminal_resolve_path

.Lstorage_file:
    call .Lstorage_named_entry
    jmp .Lfs_resolve_file

.Lstorage_named_entry:
    movl (%eax), %ecx
    leal 4(%eax), %esi
    jmp .Lfs_find

# EAX is a validated source file record and EDX points to the target BOOT_TEXT.
# Copy the full text before the filesystem writer reopens the private image.
.Lstorage_copy_record:
    pushl %edi
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    movl %ecx, STORAGE_PAYLOAD
    leal FS_RECORD_TEXT(%eax), %esi
    movl $(STORAGE_PAYLOAD + 4), %edi
    cld
    rep movsb
    pushl $STORAGE_PAYLOAD
    pushl $BOOT_TEXT
    pushl %edx
    pushl $BOOT_TEXT
    call boot_fs_write_text
    addl $16, %esp
    popl %edi
    ret

.Lstorage_decimal:
    pushl %ebx
    pushl %edi
    movl $10, %ebx
    movl $(STORAGE_NUMBER + 10), %edi
.Lstorage_decimal_digit:
    xorl %edx, %edx
    divl %ebx
    addb $48, %dl
    decl %edi
    movb %dl, (%edi)
    testl %eax, %eax
    jnz .Lstorage_decimal_digit
    movl $(STORAGE_NUMBER + 10), %ecx
    subl %edi, %ecx
    movl %edi, %esi
    call boot_terminal_write
    popl %edi
    popl %ebx
    ret

.Lstorage_nested_target:
    storage_message nested_target, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_overlapping:
    storage_message robo_overlapping, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_source_file:
    storage_message robo_source_file, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_same_source:
    storage_message same_source, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_missing_parent:
    storage_message target_parent, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_plan_error:
    cmpl $STORAGE_FULL, STORAGE_ERROR
    je .Lstorage_disk_full
    cmpl $STORAGE_LONG_PATH, STORAGE_ERROR
    je .Lstorage_path_long
    cmpl $STORAGE_READ_ONLY, STORAGE_ERROR
    je .Lstorage_read_only
    cmpl $STORAGE_DENIED, STORAGE_ERROR
    je .Lstorage_access_denied
    cmpl $STORAGE_BINARY_UNSUPPORTED, STORAGE_ERROR
    je .Lstorage_binary_unsupported
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_collision
    storage_message collision, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_collision:
    storage_message robo_collision, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_binary_unsupported:
    storage_message binary_unsupported, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_disk_full:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_disk_full
    storage_message disk_full, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_disk_full:
    storage_message robo_disk_full, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_path_long:
    testl $STORAGE_ROBOCOPY, STORAGE_FLAGS
    jnz .Lstorage_robo_path_long
    storage_message path_long, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_robo_path_long:
    storage_message robo_path_long, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_read_only:
    storage_message robo_read_only, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_access_denied:
    storage_message robo_access_denied, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_write_failed:
    storage_message write_failed, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_missing:
    storage_message missing, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_unavailable:
    storage_message unavailable, boot_terminal_pipeline_diagnostic
    jmp .Lstorage_handled
.Lstorage_invalid:
    storage_message invalid, boot_terminal_pipeline_diagnostic
.Lstorage_handled:
    movl $1, %eax
.Lstorage_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret
.Lstorage_false:
    xorl %eax, %eax
    ret
.Lstorage_true:
    movl $1, %eax
    ret

.Lstorage_name_comp: .asciz "comp"
.Lstorage_name_replace: .asciz "replace"
.Lstorage_name_xcopy: .asciz "xcopy"
.Lstorage_name_robocopy: .asciz "robocopy"
.Lstorage_name_chkdsk: .asciz "chkdsk"
.Lstorage_name_recover: .asciz "recover"
.Lstorage_opt_y: .asciz "/y"
.Lstorage_opt_s: .asciz "/s"
.Lstorage_opt_e: .asciz "/e"
.Lstorage_opt_l: .asciz "/l"
.Lstorage_opt_drive: .asciz "c:"
.Lstorage_msg_comp_equal: .ascii "Files compare OK.\n"
.Lstorage_msg_comp_equal_end:
.Lstorage_msg_comp_different: .ascii "Files differ at byte "
.Lstorage_msg_comp_different_end:
.Lstorage_msg_replace_done: .ascii "1 file replaced.\n"
.Lstorage_msg_replace_done_end:
.Lstorage_msg_replace_consent: .ascii "Use REPLACE /Y source destination to confirm replacement.\n"
.Lstorage_msg_replace_consent_end:
.Lstorage_msg_chkdsk_valid: .ascii "ArcticFS check complete. Volume and catalog are valid.\n"
.Lstorage_msg_chkdsk_valid_end:
.Lstorage_msg_chkdsk_invalid: .ascii "ArcticFS check failed: unreadable or invalid directory/file records.\n"
.Lstorage_msg_chkdsk_invalid_end:
.Lstorage_msg_chkdsk_files: .ascii "Files: "
.Lstorage_msg_chkdsk_files_end:
.Lstorage_msg_chkdsk_directories: .ascii "Directories: "
.Lstorage_msg_chkdsk_directories_end:
.Lstorage_msg_chkdsk_links: .ascii "Symbolic links: "
.Lstorage_msg_chkdsk_links_end:
.Lstorage_msg_chkdsk_free: .ascii "Free catalog entries: "
.Lstorage_msg_chkdsk_free_end:
.Lstorage_msg_xcopy_done: .ascii "XCOPY created entries: "
.Lstorage_msg_xcopy_done_end:
.Lstorage_msg_robo_new: .ascii "ROBOCOPY new entries: "
.Lstorage_msg_robo_new_end:
.Lstorage_msg_robo_updated: .ascii "ROBOCOPY files updated: "
.Lstorage_msg_robo_updated_end:
.Lstorage_msg_robo_skipped: .ascii "ROBOCOPY identical files skipped: "
.Lstorage_msg_robo_skipped_end:
.Lstorage_msg_robo_rollback_done: .ascii "ROBOCOPY failed. Destination changes were rolled back.\n"
.Lstorage_msg_robo_rollback_done_end:
.Lstorage_msg_robo_rollback_failed: .ascii "ROBOCOPY failed. Check the destination: partial changes may remain.\n"
.Lstorage_msg_robo_rollback_failed_end:
.Lstorage_msg_robo_overlapping: .ascii "ROBOCOPY requires disjoint source and destination trees.\n"
.Lstorage_msg_robo_overlapping_end:
.Lstorage_msg_robo_source_file: .ascii "ROBOCOPY requires a source directory.\n"
.Lstorage_msg_robo_source_file_end:
.Lstorage_msg_robo_collision: .ascii "ROBOCOPY found an incompatible destination entry. Nothing was copied.\n"
.Lstorage_msg_robo_collision_end:
.Lstorage_msg_robo_read_only: .ascii "ROBOCOPY found a changed read-only destination file. Nothing was copied.\n"
.Lstorage_msg_robo_read_only_end:
.Lstorage_msg_robo_access_denied: .ascii "ROBOCOPY cannot update a file whose ACL denies writes. Nothing was copied.\n"
.Lstorage_msg_robo_access_denied_end:
.Lstorage_msg_robo_disk_full: .ascii "ROBOCOPY needs more free ArcticFS catalog entries. Nothing was copied.\n"
.Lstorage_msg_robo_disk_full_end:
.Lstorage_msg_robo_path_long: .ascii "ROBOCOPY would exceed the ArcticFS path limit. Nothing was copied.\n"
.Lstorage_msg_robo_path_long_end:
.Lstorage_msg_list_directory: .ascii "New directory: "
.Lstorage_msg_list_directory_end:
.Lstorage_msg_list_file: .ascii "New file: "
.Lstorage_msg_list_file_end:
.Lstorage_msg_list_update: .ascii "Update file: "
.Lstorage_msg_list_update_end:
.Lstorage_msg_list_done: .ascii "ROBOCOPY /L completed without writing. Planned totals:\n"
.Lstorage_msg_list_done_end:
.Lstorage_msg_recover_skipped: .ascii "RECOVER skipped unreadable or invalid guest records.\n"
.Lstorage_msg_recover_skipped_end:
.Lstorage_msg_recover_ambiguous: .ascii "RECOVER found multiple readable records for that path.\n"
.Lstorage_msg_recover_ambiguous_end:
.Lstorage_msg_recover_missing: .ascii "RECOVER found no readable file record for that path.\n"
.Lstorage_msg_recover_missing_end:
.Lstorage_msg_rollback_done: .ascii "XCOPY failed. New entries were rolled back.\n"
.Lstorage_msg_rollback_done_end:
.Lstorage_msg_rollback_failed: .ascii "XCOPY failed. Check the destination: partial output may remain.\n"
.Lstorage_msg_rollback_failed_end:
.Lstorage_msg_target_parent: .ascii "The destination's parent directory must exist.\n"
.Lstorage_msg_target_parent_end:
.Lstorage_msg_nested_target: .ascii "The destination cannot be inside the source directory.\n"
.Lstorage_msg_nested_target_end:
.Lstorage_msg_same_source: .ascii "Source and destination are the same path.\n"
.Lstorage_msg_same_source_end:
.Lstorage_msg_collision: .ascii "XCOPY found an existing destination entry. Nothing was copied.\n"
.Lstorage_msg_collision_end:
.Lstorage_msg_binary_unsupported: .ascii "XCOPY and ROBOCOPY currently copy text files only. Nothing was copied.\n"
.Lstorage_msg_binary_unsupported_end:
.Lstorage_msg_path_long: .ascii "XCOPY would exceed the ArcticFS path limit. Nothing was copied.\n"
.Lstorage_msg_path_long_end:
.Lstorage_msg_disk_full: .ascii "XCOPY needs more free ArcticFS catalog entries. Nothing was copied.\n"
.Lstorage_msg_disk_full_end:
.Lstorage_msg_write_failed: .ascii "The guest drive could not complete the write.\n"
.Lstorage_msg_write_failed_end:
.Lstorage_msg_missing: .ascii "The system cannot find the file or path specified.\n"
.Lstorage_msg_missing_end:
.Lstorage_msg_unavailable: .ascii "No valid ArcticFS guest volume was found.\n"
.Lstorage_msg_unavailable_end:
.Lstorage_msg_invalid: .ascii "Invalid storage command arguments. Type HELP for syntax.\n"
.Lstorage_msg_invalid_end:

.balign 4
.Lstorage_path_a: .zero STORAGE_PATH_BYTES
.Lstorage_path_b: .zero STORAGE_PATH_BYTES
.Lstorage_target: .zero STORAGE_PATH_BYTES
.Lstorage_payload: .zero FS_TEXT_MAX + 4
.Lstorage_number: .zero 12
.Lstorage_count: .long 0
.Lstorage_needed: .long 0
.Lstorage_skipped: .long 0
.Lstorage_flags: .long 0
.Lstorage_error: .long 0
.Lstorage_recovery_bad: .long 0
.Lstorage_recovery: .zero FS_SECTOR_BYTES
.Lstorage_plan: .zero ATA_PRIVATE_SLOTS * STORAGE_PLAN_BYTES
.Lstorage_backup: .zero ATA_PRIVATE_SLOTS * FS_SECTOR_BYTES
