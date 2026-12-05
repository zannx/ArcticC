.section .text
.code32

.macro guest_policy_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lguest_policy_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro guest_policy_message name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lguest_policy_msg_\name - multiboot_header)), %esi
    movl $(.Lguest_policy_msg_\name\()_end - .Lguest_policy_msg_\name), %ecx
    call \routine
.endm

.globl boot_terminal_execute_guest_policy
boot_terminal_execute_guest_policy:
    pushl %ebx
    pushl %esi
    pushl %edi
    guest_policy_word convert
    jnz .Lguest_policy_convert
    guest_policy_word gpresult
    jnz .Lguest_policy_result
    xorl %eax, %eax
    jmp .Lguest_policy_return

.Lguest_policy_convert:
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lguest_policy_convert_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lguest_policy_convert_usage
    guest_policy_word drive
    jz .Lguest_policy_convert_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lguest_policy_convert_usage
    guest_policy_word arcticfs2
    jz .Lguest_policy_convert_usage
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lguest_policy_convert_usage
    call boot_terminal_reference_qemu
    testl %eax, %eax
    jz .Lguest_policy_platform_error

    # Validate the volume afresh before touching any sector, including the
    # complete catalogue and parent links. A failed conversion is retryable.
    call .Lfs_invalidate_catalog
    call .Lfs_open
    testl %eax, %eax
    jz .Lguest_policy_volume_error
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    je .Lguest_policy_already_v2
    pushl ATA_VERIFY_PRIVATE
    movl $1, ATA_VERIFY_PRIVATE
    movl $1, %ebx
.Lguest_policy_convert_slot:
    movl $ATA_RECORD_BUFFER, %edi
    movl %ebx, %eax
    call .Lata_read_raw_sector
    testl %eax, %eax
    jz .Lguest_policy_conversion_finish
    call .Lata_stamp_record
    movl %ebx, %eax
    movl $ATA_RECORD_BUFFER, %esi
    call .Lata_write_raw_sector
    testl %eax, %eax
    jz .Lguest_policy_conversion_finish
    incl %ebx
    cmpl $ATA_PRIVATE_SLOTS, %ebx
    jbe .Lguest_policy_convert_slot

    # Commit the version after all records have passed readback. An interrupted
    # pre-commit conversion leaves v1 intact; legacy readers ignore these bytes.
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lguest_policy_conversion_finish
    cmpl $ATA_PRIVATE_VERSION, ATA_CATALOG_VERSION
    jne .Lguest_policy_bad_version
    movl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_VOLUME_HEADER + 8
    movl $ATA_VOLUME_HEADER, %esi
    call .Lata_write_volume_header
    jmp .Lguest_policy_conversion_finish
.Lguest_policy_bad_version:
    xorl %eax, %eax
.Lguest_policy_conversion_finish:
    popl %edx
    movl %edx, ATA_VERIFY_PRIVATE
    movl %eax, %ebx
    call .Lfs_invalidate_catalog
    testl %ebx, %ebx
    jz .Lguest_policy_conversion_error
    call .Lfs_open
    testl %eax, %eax
    jz .Lguest_policy_conversion_error
    guest_policy_message converted
    jmp .Lguest_policy_handled
.Lguest_policy_already_v2:
    guest_policy_message already
    jmp .Lguest_policy_handled
.Lguest_policy_convert_usage:
    guest_policy_message convert_usage, boot_terminal_pipeline_diagnostic
    jmp .Lguest_policy_handled
.Lguest_policy_platform_error:
    guest_policy_message platform_error, boot_terminal_pipeline_diagnostic
    jmp .Lguest_policy_handled
.Lguest_policy_volume_error:
    guest_policy_message volume_error, boot_terminal_pipeline_diagnostic
    jmp .Lguest_policy_handled
.Lguest_policy_conversion_error:
    guest_policy_message conversion_error, boot_terminal_pipeline_diagnostic
    jmp .Lguest_policy_handled

.Lguest_policy_result:
    xorl %ebx, %ebx                  # Scope 0 defaults to both sections.
.Lguest_policy_result_switch:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lguest_policy_report
    js .Lguest_policy_result_usage
    guest_policy_word summary
    jnz .Lguest_policy_result_switch
    guest_policy_word scope
    jz .Lguest_policy_result_usage
    testl %ebx, %ebx
    jnz .Lguest_policy_result_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lguest_policy_result_usage
    guest_policy_word computer
    jnz .Lguest_policy_result_computer
    guest_policy_word user
    jz .Lguest_policy_result_usage
    movl $2, %ebx
    jmp .Lguest_policy_result_switch
.Lguest_policy_result_computer:
    movl $1, %ebx
    jmp .Lguest_policy_result_switch
.Lguest_policy_report:
    guest_policy_message report_title
    cmpl $2, %ebx
    je .Lguest_policy_report_user
    guest_policy_message effective_delay
    movl BOOT_POLICY_ACTIVE_DELAY, %eax
    call .Lsys_unsigned
    guest_policy_message seconds
    guest_policy_message pending_delay
    movl BOOT_POLICY_TIMEOUT, %eax
    call .Lsys_unsigned
    guest_policy_message seconds
    cmpl $3, BOOT_POLICY_RESULT
    je .Lguest_policy_report_skipped
    cmpl $1, BOOT_POLICY_RESULT
    je .Lguest_policy_report_valid
    cmpl $2, BOOT_POLICY_RESULT
    je .Lguest_policy_report_failed
    guest_policy_message report_absent
    jmp .Lguest_policy_report_computer_done
.Lguest_policy_report_skipped:
    guest_policy_message report_skipped
    jmp .Lguest_policy_report_computer_done
.Lguest_policy_report_valid:
    guest_policy_message report_valid
    jmp .Lguest_policy_report_computer_done
.Lguest_policy_report_failed:
    guest_policy_message report_failed
.Lguest_policy_report_computer_done:
    cmpl $1, %ebx
    je .Lguest_policy_handled
.Lguest_policy_report_user:
    guest_policy_message guest_principal
    call .Lfs_open
    testl %eax, %eax
    jz .Lguest_policy_no_acl_volume
    movl $FS_CATALOG, %edi
    xorl %ebx, %ebx
.Lguest_policy_count_acl:
    cmpb $FS_FILE, FS_RECORD_TYPE(%edi)
    jne .Lguest_policy_count_next
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%edi)
    jz .Lguest_policy_count_next
    incl %ebx
.Lguest_policy_count_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lguest_policy_count_acl
    guest_policy_message acl_count
    movl %ebx, %eax
    call .Lsys_unsigned
    call boot_terminal_newline
    jmp .Lguest_policy_handled
.Lguest_policy_no_acl_volume:
    guest_policy_message acl_unavailable
    jmp .Lguest_policy_handled
.Lguest_policy_result_usage:
    guest_policy_message gpresult_usage, boot_terminal_pipeline_diagnostic
.Lguest_policy_handled:
    movl $1, %eax
.Lguest_policy_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lguest_policy_word_convert: .asciz "convert"
.Lguest_policy_word_gpresult: .asciz "gpresult"
.Lguest_policy_word_drive: .asciz "c:"
.Lguest_policy_word_arcticfs2: .asciz "/fs:arcticfs2"
.Lguest_policy_word_summary: .asciz "/r"
.Lguest_policy_word_scope: .asciz "/scope"
.Lguest_policy_word_computer: .asciz "computer"
.Lguest_policy_word_user: .asciz "user"
.Lguest_policy_msg_converted: .ascii "Converted C: to ArcticFS v2. All 64 record checksums verified.\n"
.Lguest_policy_msg_converted_end:
.Lguest_policy_msg_already: .ascii "C: already uses checksummed ArcticFS v2.\n"
.Lguest_policy_msg_already_end:
.Lguest_policy_msg_convert_usage: .ascii "Use CONVERT C: /FS:ARCTICFS2 on the private guest volume.\n"
.Lguest_policy_msg_convert_usage_end:
.Lguest_policy_msg_platform_error: .ascii "Conversion requires the reference QEMU guest.\n"
.Lguest_policy_msg_platform_error_end:
.Lguest_policy_msg_volume_error: .ascii "The private ArcticFS volume could not be validated.\n"
.Lguest_policy_msg_volume_error_end:
.Lguest_policy_msg_conversion_error: .ascii "Conversion could not be verified. Inspect the guest volume before retrying.\n"
.Lguest_policy_msg_conversion_error_end:
.Lguest_policy_msg_report_title: .ascii "ArcticC local policy results\n"
.Lguest_policy_msg_report_title_end:
.Lguest_policy_msg_effective_delay: .ascii "Applied startup delay: "
.Lguest_policy_msg_effective_delay_end:
.Lguest_policy_msg_pending_delay: .ascii "Configured startup delay: "
.Lguest_policy_msg_pending_delay_end:
.Lguest_policy_msg_seconds: .ascii " s\n"
.Lguest_policy_msg_seconds_end:
.Lguest_policy_msg_report_valid: .ascii "Startup volume validation: passed\n"
.Lguest_policy_msg_report_valid_end:
.Lguest_policy_msg_report_skipped: .ascii "Startup volume validation: excluded\n"
.Lguest_policy_msg_report_skipped_end:
.Lguest_policy_msg_report_failed: .ascii "Startup volume validation: failed\n"
.Lguest_policy_msg_report_failed_end:
.Lguest_policy_msg_report_absent: .ascii "Startup volume validation: no private volume\n"
.Lguest_policy_msg_report_absent_end:
.Lguest_policy_msg_guest_principal: .ascii "Guest ACL principal: Everyone\n"
.Lguest_policy_msg_guest_principal_end:
.Lguest_policy_msg_acl_count: .ascii "Files denying mutation to Everyone: "
.Lguest_policy_msg_acl_count_end:
.Lguest_policy_msg_acl_unavailable: .ascii "File policy data: guest volume unavailable\n"
.Lguest_policy_msg_acl_unavailable_end:
.Lguest_policy_msg_gpresult_usage: .ascii "Use GPRESULT /R [/SCOPE COMPUTER|USER].\n"
.Lguest_policy_msg_gpresult_usage_end:
