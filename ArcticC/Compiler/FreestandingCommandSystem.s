.section .text
.code32

.set SYS_PATH_PREFIX, 9
.set SYS_LOOKUP_DEST, -16
.set SYS_LOOKUP_LENGTH, -20
.set SYS_LOOKUP_NEXT, -24
.set SYS_LOOKUP_END, -28
.set SYS_LOOKUP_LOCALS, 16
.set SYS_LOOKUP_BUFFER, BOOT_LOAD_ADDRESS + (.Lsys_candidate - multiboot_header)

.macro system_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lsys_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro system_write name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lsys_msg_\name - multiboot_header)), %esi
    movl $(.Lsys_msg_\name\()_end - .Lsys_msg_\name), %ecx
    call \routine
.endm

.globl boot_terminal_execute_system
.globl boot_terminal_find_batch_path
.globl boot_terminal_reference_qemu
.globl boot_terminal_native_hardware

boot_terminal_execute_system:
    pushl %ebx
    pushl %esi
    pushl %edi
    system_word systeminfo
    jnz .Lsys_info
    system_word verify
    jnz .Lsys_verify
    system_word path
    jnz .Lsys_path
    system_word shutdown
    jnz .Lsys_shutdown
    xorl %eax, %eax
    jmp .Lsys_return

.Lsys_info:
    call .Lsys_no_arguments
    jnz .Lsys_arguments
    system_write info_header
    call boot_memory_available
    call .Lsys_unsigned
    system_write info_display
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %eax
    call .Lsys_unsigned
    system_write dimensions_separator
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %eax
    call .Lsys_unsigned
    system_write info_uptime
    call boot_get_ticks
    call .Lsys_unsigned
    system_write info_disk
    call boot_fs_available
    testl %eax, %eax
    jz .Lsys_info_no_disk
    system_write disk_ready
    jmp .Lsys_handled
.Lsys_info_no_disk:
    system_write disk_missing
    jmp .Lsys_handled

.Lsys_verify:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lsys_verify_report
    js .Lsys_arguments
    system_word on
    jnz .Lsys_verify_enable
    system_word off
    jz .Lsys_arguments
    xorl %ebx, %ebx
    jmp .Lsys_verify_set
.Lsys_verify_enable:
    movl $1, %ebx
.Lsys_verify_set:
    call .Lsys_no_arguments
    jnz .Lsys_arguments
    movl %ebx, ATA_VERIFY_PRIVATE
    jmp .Lsys_handled
.Lsys_verify_report:
    cmpl $0, ATA_VERIFY_PRIVATE
    je .Lsys_verify_off
    system_write verify_on
    jmp .Lsys_handled
.Lsys_verify_off:
    system_write verify_off
    jmp .Lsys_handled

.Lsys_path:
    call .Lcmd_skip_spaces
    movl %edx, %ecx
    subl %eax, %ecx
    jz .Lsys_path_report
    movl %eax, %esi
.Lsys_path_trim:
    cmpb $32, -1(%esi,%ecx)
    je .Lsys_path_trim_byte
    cmpb $9, -1(%esi,%ecx)
    jne .Lsys_path_check_clear
.Lsys_path_trim_byte:
    decl %ecx
    jnz .Lsys_path_trim
    jmp .Lsys_path_report
.Lsys_path_check_clear:
    cmpl $1, %ecx
    jne .Lsys_path_set
    cmpb $59, (%esi)
    jne .Lsys_path_set
    xorl %ecx, %ecx
.Lsys_path_set:
    cmpl $ENV_VALUE_MAX, %ecx
    ja .Lsys_arguments
    # Delegate assignment to SET so PATH follows ordinary environment scopes.
    subl $(4 + SYS_PATH_PREFIX + ENV_VALUE_MAX), %esp
    leal SYS_PATH_PREFIX(%ecx), %eax
    movl %eax, (%esp)
    leal 4(%esp), %edi
    pushl %esi
    pushl %ecx
    movl $(BOOT_LOAD_ADDRESS + (.Lsys_path_assignment - multiboot_header)), %esi
    movl $SYS_PATH_PREFIX, %ecx
    cld
    rep movsb
    popl %ecx
    popl %esi
    rep movsb
    movl %esp, %eax
    call boot_terminal_execute_pipeline
    addl $(4 + SYS_PATH_PREFIX + ENV_VALUE_MAX), %esp
    jmp .Lsys_handled
.Lsys_path_report:
    system_write path_heading
    movl $(BOOT_LOAD_ADDRESS + (.Lsys_word_path - multiboot_header)), %esi
    movl $4, %ecx
    call boot_terminal_environment_read
    testl %eax, %eax
    jz .Lsys_path_line_end
    call boot_terminal_write
.Lsys_path_line_end:
    call boot_terminal_newline
    jmp .Lsys_handled

.Lsys_shutdown:
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lsys_power_unsupported
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lsys_arguments
    xorl %ebx, %ebx
    system_word restart
    jz .Lsys_power_off_switch
    incl %ebx
    jmp .Lsys_power_timeout_switch
.Lsys_power_off_switch:
    system_word stop
    jz .Lsys_arguments
.Lsys_power_timeout_switch:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lsys_arguments
    system_word timeout
    jz .Lsys_arguments
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lsys_arguments
    system_word zero
    jz .Lsys_arguments
    call .Lsys_no_arguments
    jnz .Lsys_arguments
    # The reference QEMU PC has the PIIX4 ACPI function at 00:01.3. Access
    # power/reset registers only after checking the emulator and this device.
    call boot_terminal_reference_qemu
    testl %eax, %eax
    jz .Lsys_power_unsupported
    movl $0x80000b00, %eax
    call .Lsys_pci_read
    cmpl $0x71138086, %eax
    jne .Lsys_power_unsupported
    testl %ebx, %ebx
    jnz .Lsys_power_restart
    movl $0x80000b80, %eax
    call .Lsys_pci_read
    testb $1, %al
    jz .Lsys_power_unsupported
    movl $0x80000b40, %eax
    call .Lsys_pci_read
    andl $0xffc0, %eax
    cmpl $0x100, %eax
    jb .Lsys_power_unsupported
    leal 4(%eax), %ebx             # PM1_CNT within the enabled I/O region.
    system_write power_stop
    movl %ebx, %edx
    inw %dx, %ax
    andw $0xc3ff, %ax              # QEMU PIIX4 uses SLP_TYP=0 for S5.
    orw $0x2000, %ax
    outw %ax, %dx
    jmp .Lsys_power_timeout
.Lsys_power_restart:
    system_write power_restart
    movw $0xcf9, %dx
    movb $6, %al
    outb %al, %dx
    jmp .Lsys_power_timeout
.Lsys_power_unsupported:
    system_write power_unsupported, boot_terminal_pipeline_diagnostic
    jmp .Lsys_handled
.Lsys_power_timeout:
    system_write power_timeout, boot_terminal_pipeline_diagnostic
    jmp .Lsys_handled

.Lsys_pci_read:
    movw $0xcf8, %dx
    outl %eax, %dx
    movw $0xcfc, %dx
    inl %dx, %eax
    ret

boot_terminal_reference_qemu:
    pushl %ebx
    movl $0x40000000, %eax
    cpuid
    cmpl $0x54474354, %ebx          # TCGT
    jne .Lsys_not_qemu
    cmpl $0x43544743, %ecx          # CGTC
    jne .Lsys_not_qemu
    cmpl $0x47435447, %edx          # GTCG
    jne .Lsys_not_qemu
    movl $1, %eax
    popl %ebx
    ret
.Lsys_not_qemu:
    xorl %eax, %eax
    popl %ebx
    ret

boot_terminal_native_hardware:
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    movl $1, %eax
.else
    xorl %eax, %eax
.endif
    ret

.Lsys_no_arguments:
    call boot_terminal_next_argument
    testl %eax, %eax
    ret
.Lsys_arguments:
    system_write arguments, boot_terminal_pipeline_diagnostic
.Lsys_handled:
    movl $1, %eax
.Lsys_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

# Convert one nonnegative value to the terminal's decimal output stream.
.Lsys_unsigned:
    subl $12, %esp
    leal 12(%esp), %esi
    movl $10, %ecx
.Lsys_decimal_digit:
    xorl %edx, %edx
    divl %ecx
    addb $48, %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Lsys_decimal_digit
    leal 12(%esp), %ecx
    subl %esi, %ecx
    call boot_terminal_write
    addl $12, %esp
    ret

# Resolve explicit filenames in the current folder before consulting PATH.
# ESI/ECX is the batch token, EAX is the caller's canonical path buffer.
# Return a checked ArcticFS catalog entry or zero. PATH never sees a filename
# that already carries its own directory or drive prefix.
boot_terminal_find_batch_path:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $SYS_LOOKUP_LOCALS, %esp
    movl %esi, %ebx
    movl %eax, SYS_LOOKUP_DEST(%ebp)
    movl %ecx, SYS_LOOKUP_LENGTH(%ebp)
    call .Lfs_open
    testl %eax, %eax
    jz .Lsys_lookup_done
    movl %ebx, %esi
    movl SYS_LOOKUP_LENGTH(%ebp), %ecx
    call .Lsys_find_file
    testl %eax, %eax
    jnz .Lsys_lookup_done
    xorl %ecx, %ecx
.Lsys_lookup_basename:
    cmpl SYS_LOOKUP_LENGTH(%ebp), %ecx
    je .Lsys_lookup_environment
    movb (%ebx,%ecx), %dl
    cmpb $47, %dl
    je .Lsys_lookup_missing
    cmpb $92, %dl
    je .Lsys_lookup_missing
    cmpb $58, %dl
    je .Lsys_lookup_missing
    incl %ecx
    jmp .Lsys_lookup_basename
.Lsys_lookup_environment:
    movl $(BOOT_LOAD_ADDRESS + (.Lsys_word_path - multiboot_header)), %esi
    movl $4, %ecx
    call boot_terminal_environment_read
    testl %eax, %eax
    jz .Lsys_lookup_done
    leal (%esi,%ecx), %edi
    movl %edi, SYS_LOOKUP_END(%ebp)
    movl %esi, SYS_LOOKUP_NEXT(%ebp)
.Lsys_lookup_directory:
    movl SYS_LOOKUP_NEXT(%ebp), %esi
    movl SYS_LOOKUP_END(%ebp), %edi
    cmpl %edi, %esi
    jae .Lsys_lookup_missing
    xorl %edx, %edx
    movl %esi, %ecx
.Lsys_lookup_separator:
    cmpl %edi, %ecx
    je .Lsys_lookup_last_directory
    cmpb $34, (%ecx)
    jne .Lsys_lookup_maybe_separator
    xorl $1, %edx
.Lsys_lookup_maybe_separator:
    cmpb $59, (%ecx)
    jne .Lsys_lookup_next_byte
    testl %edx, %edx
    jz .Lsys_lookup_save_directory
.Lsys_lookup_next_byte:
    incl %ecx
    jmp .Lsys_lookup_separator
.Lsys_lookup_save_directory:
    leal 1(%ecx), %eax
    jmp .Lsys_lookup_trim
.Lsys_lookup_last_directory:
    movl %edi, %eax
.Lsys_lookup_trim:
    movl %eax, SYS_LOOKUP_NEXT(%ebp)
    testl %edx, %edx
    jnz .Lsys_lookup_missing
.Lsys_lookup_trim_first:
    cmpl %ecx, %esi
    jae .Lsys_lookup_directory
    cmpb $32, (%esi)
    je .Lsys_lookup_skip_first
    cmpb $9, (%esi)
    jne .Lsys_lookup_trim_last
.Lsys_lookup_skip_first:
    incl %esi
    jmp .Lsys_lookup_trim_first
.Lsys_lookup_trim_last:
    cmpb $32, -1(%ecx)
    je .Lsys_lookup_skip_last
    cmpb $9, -1(%ecx)
    jne .Lsys_lookup_quotes
.Lsys_lookup_skip_last:
    decl %ecx
    jmp .Lsys_lookup_trim_last
.Lsys_lookup_quotes:
    cmpb $34, (%esi)
    jne .Lsys_lookup_build
    cmpb $34, -1(%ecx)
    jne .Lsys_lookup_directory
    incl %esi
    decl %ecx
.Lsys_lookup_build:
    subl %esi, %ecx
    jle .Lsys_lookup_directory
    movl SYS_LOOKUP_LENGTH(%ebp), %eax
    leal 1(%ecx,%eax), %edx
    cmpl $(FS_PATH_MAX + 3), %edx
    ja .Lsys_lookup_directory
    movl $SYS_LOOKUP_BUFFER, %edi
    cld
    rep movsb
    cmpb $92, -1(%edi)
    je .Lsys_lookup_append
    cmpb $47, -1(%edi)
    je .Lsys_lookup_append
    movb $92, (%edi)
    incl %edi
.Lsys_lookup_append:
    movl %ebx, %esi
    movl SYS_LOOKUP_LENGTH(%ebp), %ecx
    rep movsb
    movl $SYS_LOOKUP_BUFFER, %esi
    movl %edi, %ecx
    subl %esi, %ecx
    call .Lsys_find_file
    testl %eax, %eax
    jz .Lsys_lookup_directory
    jmp .Lsys_lookup_done
.Lsys_lookup_missing:
    xorl %eax, %eax
.Lsys_lookup_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lsys_find_file:
    movl SYS_LOOKUP_DEST(%ebp), %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lsys_find_return
    movl SYS_LOOKUP_DEST(%ebp), %eax
    movl (%eax), %ecx
    leal 4(%eax), %esi
    call .Lfs_find
    testl %eax, %eax
    jz .Lsys_find_return
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lsys_find_return
    xorl %eax, %eax
.Lsys_find_return:
    ret

.Lsys_word_systeminfo: .asciz "systeminfo"
.Lsys_word_verify: .asciz "verify"
.Lsys_word_path: .asciz "path"
.Lsys_word_shutdown: .asciz "shutdown"
.Lsys_word_on: .asciz "on"
.Lsys_word_off: .asciz "off"
.Lsys_word_restart: .asciz "/r"
.Lsys_word_stop: .asciz "/s"
.Lsys_word_timeout: .asciz "/t"
.Lsys_word_zero: .asciz "0"
.Lsys_path_assignment: .ascii "set PATH="
.Lsys_msg_path_heading: .ascii "PATH="
.Lsys_msg_path_heading_end:
.Lsys_msg_info_header:
    .ascii "OS Name: ArcticC OS\nSystem Type: x86 (32-bit)\n"
    .ascii "Free allocator bytes: "
.Lsys_msg_info_header_end:
.Lsys_msg_info_display: .ascii "\nScreen resolution: "
.Lsys_msg_info_display_end:
.Lsys_msg_dimensions_separator: .ascii "x"
.Lsys_msg_dimensions_separator_end:
.Lsys_msg_info_uptime: .ascii "\nUptime ticks (100 Hz): "
.Lsys_msg_info_uptime_end:
.Lsys_msg_info_disk: .ascii "\nGuest volume C: "
.Lsys_msg_info_disk_end:
.Lsys_msg_disk_ready: .ascii "ArcticFS\n"
.Lsys_msg_disk_ready_end:
.Lsys_msg_disk_missing: .ascii "unavailable\n"
.Lsys_msg_disk_missing_end:
.Lsys_msg_verify_on: .ascii "VERIFY is on.\n"
.Lsys_msg_verify_on_end:
.Lsys_msg_verify_off: .ascii "VERIFY is off.\n"
.Lsys_msg_verify_off_end:
.Lsys_msg_arguments: .ascii "Use SYSTEMINFO, PATH [directories], VERIFY [ON|OFF], or SHUTDOWN /S|/R /T 0.\n"
.Lsys_msg_arguments_end:
.Lsys_msg_power_unsupported: .ascii "Power control requires the local reference QEMU PC.\n"
.Lsys_msg_power_unsupported_end:
.Lsys_msg_power_stop: .ascii "Shutting down the ArcticC guest.\n"
.Lsys_msg_power_stop_end:
.Lsys_msg_power_restart: .ascii "Restarting the ArcticC guest.\n"
.Lsys_msg_power_restart_end:
.Lsys_msg_power_timeout: .ascii "The platform did not complete the power request.\n"
.Lsys_msg_power_timeout_end:
.Lsys_candidate: .zero FS_PATH_MAX + 3
