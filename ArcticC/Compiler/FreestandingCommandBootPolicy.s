.section .text
.code32

# The boot policy follows the ACVL label extension in the private image
# header. Legacy images have zeros here and continue to boot normally.
.set BOOT_POLICY_TAG, 0x50424341   # ACBP
.set BOOT_POLICY_OFFSET, ATA_VOLUME_TEXT_OFFSET + ATA_VOLUME_TEXT_MAX
.set BOOT_POLICY_TIMEOUT_FIELD, BOOT_POLICY_OFFSET + 4
.set BOOT_POLICY_SKIP_FIELD, BOOT_POLICY_OFFSET + 8
.set BOOT_POLICY_MAX_TIMEOUT, 30
.set BOOT_POLICY_TIMEOUT, BOOT_LOAD_ADDRESS + (.Lbp_timeout - multiboot_header)
.set BOOT_POLICY_ACTIVE_DELAY, BOOT_LOAD_ADDRESS + (.Lbp_active_delay - multiboot_header)
.set BOOT_POLICY_SKIP, BOOT_LOAD_ADDRESS + (.Lbp_skip - multiboot_header)
.set BOOT_POLICY_RESULT, BOOT_LOAD_ADDRESS + (.Lbp_result - multiboot_header)

.macro policy_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lbp_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro policy_message name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lbp_msg_\name - multiboot_header)), %esi
    movl $(.Lbp_msg_\name\()_end - .Lbp_msg_\name), %ecx
    call \routine
.endm

.globl boot_guest_policy_load
.globl boot_guest_policy_wait
.globl boot_terminal_execute_boot_policy

boot_guest_policy_load:
    pushl %esi
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lbp_load_done
    cmpl $BOOT_POLICY_TAG, ATA_VOLUME_HEADER + BOOT_POLICY_OFFSET
    jne .Lbp_check_volume
    movl ATA_VOLUME_HEADER + BOOT_POLICY_TIMEOUT_FIELD, %eax
    cmpl $BOOT_POLICY_MAX_TIMEOUT, %eax
    ja .Lbp_check_volume
    movl ATA_VOLUME_HEADER + BOOT_POLICY_SKIP_FIELD, %edx
    cmpl $1, %edx
    ja .Lbp_check_volume
    movl %eax, BOOT_POLICY_TIMEOUT
    movl %eax, BOOT_POLICY_ACTIVE_DELAY
    movl %edx, BOOT_POLICY_SKIP
    testl %edx, %edx
    jnz .Lbp_skip_volume
.Lbp_check_volume:
    # Mount uses the same bounded catalog and parent/uniqueness checks as
    # later ArcticFS operations. It never writes or repairs the volume here.
    call boot_fs_available
    testl %eax, %eax
    jz .Lbp_failed_volume
    movl $1, BOOT_POLICY_RESULT
    policy_message boot_checked, boot_write_bytes
    jmp .Lbp_load_done
.Lbp_failed_volume:
    movl $2, BOOT_POLICY_RESULT
    policy_message boot_failed, boot_write_bytes
    jmp .Lbp_load_done
.Lbp_skip_volume:
    movl $3, BOOT_POLICY_RESULT
    policy_message boot_skipped, boot_write_bytes
.Lbp_load_done:
    popl %esi
    ret

# Apply the configured post-splash delay before handing over to the desktop.
# This is bounded and uses the same 100 Hz guest timer as the startup screen.
boot_guest_policy_wait:
    cmpl $0, BOOT_POLICY_TIMEOUT
    je .Lbp_wait_done
    pushl %ebx
    pushl %esi
    policy_message boot_delay, boot_write_bytes
    movl BOOT_POLICY_TIMEOUT, %eax
    call boot_write_int
    policy_message seconds, boot_write_bytes
    call boot_get_ticks
    movl %eax, %ebx
.Lbp_wait_tick:
    call boot_get_ticks
    subl %ebx, %eax
    andl $0x7fffffff, %eax
    imull $100, BOOT_POLICY_TIMEOUT, %edx
    cmpl %edx, %eax
    jae .Lbp_wait_elapsed
    hlt
    jmp .Lbp_wait_tick
.Lbp_wait_elapsed:
    popl %esi
    popl %ebx
.Lbp_wait_done:
    ret

boot_terminal_execute_boot_policy:
    pushl %ebx
    pushl %esi
    pushl %edi
    policy_word bcdedit
    jnz .Lbp_bcdedit
    policy_word chkntfs
    jnz .Lbp_chkntfs
    xorl %eax, %eax
    jmp .Lbp_return

.Lbp_bcdedit:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lbp_enum_print
    js .Lbp_usage
    policy_word enum
    jnz .Lbp_enum_extra
    policy_word timeout
    jz .Lbp_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbp_usage
    cmpl $2, %ecx
    ja .Lbp_usage
    testl %ecx, %ecx
    jz .Lbp_usage
    xorl %ebx, %ebx
.Lbp_parse_timeout:
    movzbl (%esi), %eax
    subl $48, %eax
    cmpl $9, %eax
    ja .Lbp_usage
    imull $10, %ebx, %ebx
    addl %eax, %ebx
    incl %esi
    decl %ecx
    jnz .Lbp_parse_timeout
    cmpl $BOOT_POLICY_MAX_TIMEOUT, %ebx
    ja .Lbp_usage
    call .Lbp_no_more
    jnz .Lbp_usage
    movl BOOT_POLICY_SKIP, %edx
    jmp .Lbp_command_store
.Lbp_enum_extra:
    call .Lbp_no_more
    jnz .Lbp_usage
.Lbp_enum_print:
    policy_message profile
    movl BOOT_POLICY_TIMEOUT, %eax
    call .Lsys_unsigned
    policy_message seconds
    jmp .Lbp_print_check_state

.Lbp_chkntfs:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbp_usage
    policy_word drive
    jnz .Lbp_chk_query
    xorl %ebx, %ebx
    policy_word default
    jnz .Lbp_chk_store
    policy_word include
    jnz .Lbp_chk_drive
    policy_word exclude
    jz .Lbp_usage
    movl $1, %ebx
.Lbp_chk_drive:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lbp_usage
    policy_word drive
    jz .Lbp_usage
.Lbp_chk_store:
    call .Lbp_no_more
    jnz .Lbp_usage
    movl %ebx, %edx
    movl BOOT_POLICY_TIMEOUT, %ebx
.Lbp_command_store:
    call .Lbp_store
    testl %eax, %eax
    jz .Lbp_unavailable
    policy_message saved
    jmp .Lbp_handled
.Lbp_chk_query:
    call .Lbp_no_more
    jnz .Lbp_usage
    policy_message volume
.Lbp_print_check_state:
    cmpl $0, BOOT_POLICY_SKIP
    jne .Lbp_print_excluded
    policy_message enabled
    jmp .Lbp_print_last
.Lbp_print_excluded:
    policy_message excluded
.Lbp_print_last:
    movl BOOT_POLICY_RESULT, %eax
    cmpl $1, %eax
    je .Lbp_print_valid
    cmpl $2, %eax
    je .Lbp_print_invalid
    cmpl $3, %eax
    je .Lbp_print_skipped
    jmp .Lbp_handled
.Lbp_print_valid:
    policy_message last_valid
    jmp .Lbp_handled
.Lbp_print_invalid:
    policy_message last_invalid
    jmp .Lbp_handled
.Lbp_print_skipped:
    policy_message last_skipped
    jmp .Lbp_handled
.Lbp_unavailable:
    policy_message store_error, boot_terminal_pipeline_diagnostic
    jmp .Lbp_handled
.Lbp_usage:
    policy_message usage, boot_terminal_pipeline_diagnostic
.Lbp_handled:
    movl $1, %eax
.Lbp_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lbp_no_more:
    call boot_terminal_next_argument
    testl %eax, %eax
    ret

# EBX is the normalized timeout and EDX the policy bit. Preserve the volume
# label and any unrecognized header data. Only the matching private image
# on the reference QEMU platform can receive a new profile.
.Lbp_store:
    pushl %edx
    pushl %edi
    call boot_terminal_reference_qemu
    testl %eax, %eax
    jz .Lbp_store_return
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lbp_store_return
    cmpl $BOOT_POLICY_TAG, ATA_VOLUME_HEADER + BOOT_POLICY_OFFSET
    je .Lbp_write_profile
    movl $(ATA_VOLUME_HEADER + BOOT_POLICY_OFFSET), %edi
    movl $12, %ecx
    xorl %eax, %eax
    cld
    repe scasb
    jne .Lbp_store_return
.Lbp_write_profile:
    movl 4(%esp), %edx
    movl $BOOT_POLICY_TAG, ATA_VOLUME_HEADER + BOOT_POLICY_OFFSET
    movl %ebx, ATA_VOLUME_HEADER + BOOT_POLICY_TIMEOUT_FIELD
    movl %edx, ATA_VOLUME_HEADER + BOOT_POLICY_SKIP_FIELD
    movl $ATA_VOLUME_HEADER, %esi
    pushl ATA_VERIFY_PRIVATE
    movl $1, ATA_VERIFY_PRIVATE
    call .Lata_write_volume_header
    popl %edx
    movl %edx, ATA_VERIFY_PRIVATE
    testl %eax, %eax
    jz .Lbp_store_return
    movl %ebx, BOOT_POLICY_TIMEOUT
    movl 4(%esp), %edx
    movl %edx, BOOT_POLICY_SKIP
.Lbp_store_return:
    popl %edi
    popl %edx
    ret

.Lbp_word_bcdedit: .asciz "bcdedit"
.Lbp_word_chkntfs: .asciz "chkntfs"
.Lbp_word_enum: .asciz "/enum"
.Lbp_word_timeout: .asciz "/timeout"
.Lbp_word_drive: .asciz "c:"
.Lbp_word_default: .asciz "/d"
.Lbp_word_include: .asciz "/c"
.Lbp_word_exclude: .asciz "/x"
.Lbp_msg_profile: .ascii "ArcticC boot profile\nStartup delay: "
.Lbp_msg_profile_end:
.Lbp_msg_seconds: .ascii " s\n"
.Lbp_msg_seconds_end:
.Lbp_msg_volume: .ascii "C: ArcticFS\n"
.Lbp_msg_volume_end:
.Lbp_msg_enabled: .ascii "Startup catalog check: enabled\n"
.Lbp_msg_enabled_end:
.Lbp_msg_excluded: .ascii "Startup catalog check: excluded\n"
.Lbp_msg_excluded_end:
.Lbp_msg_last_valid: .ascii "Last startup check: valid\n"
.Lbp_msg_last_valid_end:
.Lbp_msg_last_invalid: .ascii "Last startup check: failed\n"
.Lbp_msg_last_invalid_end:
.Lbp_msg_last_skipped: .ascii "Last startup check: skipped\n"
.Lbp_msg_last_skipped_end:
.Lbp_msg_saved: .ascii "Boot configuration saved.\n"
.Lbp_msg_saved_end:
.Lbp_msg_store_error: .ascii "Cannot write the guest boot profile on this platform or image.\n"
.Lbp_msg_store_error_end:
.Lbp_msg_usage: .ascii "Use BCDEDIT /ENUM or /TIMEOUT 0-30; CHKNTFS C:, /C C:, /X C:, or /D.\n"
.Lbp_msg_usage_end:
.Lbp_msg_boot_checked: .ascii "Boot storage check: ArcticFS catalog valid.\n"
.Lbp_msg_boot_checked_end:
.Lbp_msg_boot_failed: .ascii "Boot storage check: ArcticFS catalog failed validation.\n"
.Lbp_msg_boot_failed_end:
.Lbp_msg_boot_skipped: .ascii "Boot storage check: skipped by guest configuration.\n"
.Lbp_msg_boot_skipped_end:
.Lbp_msg_boot_delay: .ascii "Boot configuration delay: "
.Lbp_msg_boot_delay_end:
.balign 4
.Lbp_timeout: .long 0
.Lbp_active_delay: .long 0
.Lbp_skip: .long 0
.Lbp_result: .long 0
