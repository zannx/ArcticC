.section .text
.code32

.set PROC_PACKAGE_HEADER, 24
.set PROC_PACKAGE_MAX, PROC_PACKAGE_HEADER + PROCESS_PAGE_BYTES
.set PROC_PACKAGE_VERSION, 1
.set PROC_PACKAGE_METADATA_VERSION, 2
.set PROC_PACKAGE_METADATA_HEADER, 4
.set PROC_PACKAGE_NAME_MAX, 48
.set PROC_PACKAGE_VERSION_MAX, 24
.set PROC_PACKAGE_ICON_MAX, 15
.set PROC_PACKAGE_CHUNK, 180
.set PROC_PACKAGE_PATH, BOOT_LOAD_ADDRESS + (.Lpackage_path - multiboot_header)
.set PROC_PACKAGE_RUN, BOOT_LOAD_ADDRESS + (.Lpackage_run - multiboot_header)
.set PROC_PACKAGE_DESCRIPTOR, BOOT_LOAD_ADDRESS + (.Lpackage_descriptor - multiboot_header)
.set PROC_PACKAGE_INSTALL_PATH, BOOT_LOAD_ADDRESS + (.Lpackage_install_path - multiboot_header)
.set PROC_PACKAGE_EXPECTED, BOOT_LOAD_ADDRESS + (.Lpackage_expected - multiboot_header)
.set PROC_PACKAGE_RECEIVED, BOOT_LOAD_ADDRESS + (.Lpackage_received - multiboot_header)
.set PROC_PACKAGE_UPLOAD, BOOT_LOAD_ADDRESS + (.Lpackage_upload - multiboot_header)
.set PROC_PACKAGE_HEX, BOOT_LOAD_ADDRESS + (.Lpackage_hex - multiboot_header)

.macro package_message name, writer=boot_terminal_pipeline_diagnostic
    movl $(BOOT_LOAD_ADDRESS + (.Lpackage_message_\name - multiboot_header)), %esi
    movl $(.Lpackage_message_\name\()_end - .Lpackage_message_\name), %ecx
    call \writer
.endm

# Only explicit guest .acapp paths fall back from the registry. Preserve the
# entire original argument so the normal guest path resolver still owns it.
.Lproc_package_filename:
    cmpl $6, %ecx
    jb .Lpackage_false
    pushl %esi
    pushl %ecx
    pushl %edi
    leal -6(%esi,%ecx), %esi
    movl $6, %ecx
    movl $(BOOT_LOAD_ADDRESS + (.Lpackage_extension - multiboot_header)), %edi
    call boot_terminal_word_equals
    popl %edi
    popl %ecx
    popl %esi
    ret

# Return the ordinary shell descriptor only after exact bounds, magic,
# version, entry point and CRC have been checked. The kernel copies the
# trusted range to the process slot synchronously before this buffer is reused.
.Lproc_load_package:
    movl $PROC_PACKAGE_PATH, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lpackage_load_path
    movl $PROC_PACKAGE_PATH, %eax
    call boot_package_load
    testl %eax, %eax
    jnz .Lpackage_load_done
    cmpl $1, %edx
    je .Lpackage_load_missing
    jmp .Lpackage_load_invalid
.Lpackage_load_done:
    ret
.Lpackage_load_path:
    package_message path
    jmp .Lpackage_false
.Lpackage_load_missing:
    package_message unreadable
    jmp .Lpackage_false
.Lpackage_load_invalid:
    package_message invalid
    jmp .Lpackage_false

# EAX is an absolute canonical tagged path. Return the ordinary shell
# descriptor; on failure return zero with EDX 1 unreadable or 2 invalid.
# This internal entry point does not write diagnostics to the terminal.
.globl boot_package_load
boot_package_load:
    pushl %ebx
    pushl %esi
    pushl %edi
    testl %eax, %eax
    jz .Lpackage_read_failed
    movl %eax, %ebx
    movl $PROC_PACKAGE_RUN, %edi
    movl $PROC_PACKAGE_MAX, %ecx
    call boot_fs_read_binary
    testl %eax, %eax
    jz .Lpackage_read_failed
    movl %eax, %ecx
    movl $PROC_PACKAGE_RUN, %eax
    call boot_package_validate
    testl %eax, %eax
    jz .Lpackage_package_failed
    movl (%ebx), %ecx
    movl %ecx, PROC_PACKAGE_PATH
    leal 4(%ebx), %esi
    movl $(PROC_PACKAGE_PATH + 4), %edi
    cld
    rep movsb
    movb $0, (%edi)
    movl $(PROC_PACKAGE_PATH + 4), PROC_PACKAGE_DESCRIPTOR
    movl $(PROC_PACKAGE_RUN + PROC_PACKAGE_HEADER), PROC_PACKAGE_DESCRIPTOR + 4
    movl PROC_PACKAGE_RUN + 12, %eax
    movl %eax, PROC_PACKAGE_DESCRIPTOR + 8
    movl PROC_PACKAGE_RUN + 16, %eax
    movl %eax, PROC_PACKAGE_DESCRIPTOR + 12
    movl $PROC_PACKAGE_DESCRIPTOR, %eax
    xorl %edx, %edx
    jmp .Lpackage_read_done
.Lpackage_read_failed:
    movl $1, %edx
    jmp .Lpackage_read_error
.Lpackage_package_failed:
    movl $2, %edx
.Lpackage_read_error:
    xorl %eax, %eax
.Lpackage_read_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

# Native desktop launcher. Use the same path resolution, CRC and copy into
# the scheduler slot as the terminal's disk application launcher.
boot_system_launch_app:
    fs_frame
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Lpackage_desktop_result_false
    movl 12(%ebp), %eax
    testl %eax, %eax
    jz .Lpackage_desktop_result_false
    movl (%eax), %ecx
    leal 4(%eax), %esi
    call .Lproc_package_filename
    testl %eax, %eax
    jz .Lpackage_desktop_result_false
    call .Lproc_load_package
    testl %eax, %eax
    jz .Lpackage_desktop_result_false
    movl (%eax), %ecx
    addl $4, %eax
    call boot_process_start_background
    testl %eax, %eax
    setne %al
    movzbl %al, %eax
    jmp .Lpackage_desktop_result
.Lpackage_desktop_result_false:
    xorl %eax, %eax
.Lpackage_desktop_result:
    movl $BOOT_BOOL, %edx
    jmp .Lfs_return

.Lproc_install:
    cmpl $0, PROC_PACKAGE_EXPECTED
    jne .Lpackage_busy
    call .Lpackage_install_destination
    testl %eax, %eax
    jz .Lpackage_bad_path
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lpackage_bad_length
    call .Lproc_read_pid
    cmpl $(PROC_PACKAGE_HEADER + 1), %eax
    jb .Lpackage_bad_length
    cmpl $PROC_PACKAGE_MAX, %eax
    ja .Lpackage_bad_length
    movl %eax, %ebx
    call .Lcmd_no_arguments
    jnz .Lproc_usage
    movl %ebx, PROC_PACKAGE_EXPECTED
    movl $0, PROC_PACKAGE_RECEIVED
    package_message ready, boot_terminal_write
    jmp .Lproc_handled

.Lpackage_install_destination:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lpackage_false
    call .Lproc_package_filename
    testl %eax, %eax
    jz .Lpackage_false
    movl $PROC_PACKAGE_INSTALL_PATH, %eax
    jmp boot_terminal_resolve_path

.Lproc_receive:
    cmpl $0, PROC_PACKAGE_EXPECTED
    jne .Lpackage_busy
    call .Lpackage_install_destination
    testl %eax, %eax
    jz .Lpackage_bad_path
    call .Lcmd_no_arguments
    jnz .Lproc_usage
    package_message receive_wait
    movl $PROC_PACKAGE_UPLOAD, %edi
    movl $PROC_PACKAGE_MAX, %ecx
    call boot_process_receive_package
    testl %eax, %eax
    jz .Lpackage_receive_failed
    movl %eax, PROC_PACKAGE_EXPECTED
    movl %eax, PROC_PACKAGE_RECEIVED
    jmp .Lpackage_commit_ready
.Lpackage_receive_failed:
    package_message receive_failed
    jmp .Lproc_handled

.Lproc_data:
    cmpl $0, PROC_PACKAGE_EXPECTED
    je .Lpackage_no_transfer
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lpackage_bad_hex
    testl %ecx, %ecx
    jz .Lpackage_bad_hex
    testl $1, %ecx
    jnz .Lpackage_bad_hex
    cmpl $(2 * PROC_PACKAGE_CHUNK), %ecx
    ja .Lpackage_bad_hex
    pushl %esi
    pushl %ecx
    call .Lcmd_no_arguments
    popl %ecx
    popl %esi
    jnz .Lpackage_bad_hex
    shrl $1, %ecx
    movl %ecx, %ebx
    movl PROC_PACKAGE_RECEIVED, %eax
    addl %ecx, %eax
    cmpl PROC_PACKAGE_EXPECTED, %eax
    ja .Lpackage_excess
    call .Lpackage_decode_hex
    testl %eax, %eax
    jz .Lpackage_bad_hex

    # Invalid hex never changes the logical progress or the uploaded prefix.
    movl PROC_PACKAGE_RECEIVED, %edi
    addl $PROC_PACKAGE_UPLOAD, %edi
    movl $PROC_PACKAGE_HEX, %esi
    movl %ebx, %ecx
    cld
    rep movsb
    addl %ebx, PROC_PACKAGE_RECEIVED
    package_message received, boot_terminal_write
    jmp .Lproc_handled

.Lproc_commit:
    call .Lcmd_no_arguments
    jnz .Lproc_usage
.Lpackage_commit_ready:
    movl PROC_PACKAGE_EXPECTED, %ecx
    testl %ecx, %ecx
    jz .Lpackage_no_transfer
    cmpl PROC_PACKAGE_RECEIVED, %ecx
    jne .Lpackage_incomplete
    movl $PROC_PACKAGE_UPLOAD, %eax
    call .Lpackage_validate
    testl %eax, %eax
    jz .Lpackage_commit_invalid

    # Publish only a complete validated package. The filesystem owns the
    # checksummed private-disk transaction; a failed write may be retried.
    movl $PROC_PACKAGE_INSTALL_PATH, %eax
    movl $PROC_PACKAGE_UPLOAD, %esi
    movl PROC_PACKAGE_EXPECTED, %ecx
    call boot_fs_write_binary
    testl %eax, %eax
    jz .Lpackage_commit_failed
    call .Lpackage_reset_transfer
    package_message installed, boot_terminal_write
    jmp .Lproc_handled

.Lproc_cancel:
    call .Lcmd_no_arguments
    jnz .Lproc_usage
    cmpl $0, PROC_PACKAGE_EXPECTED
    je .Lpackage_no_transfer
    call .Lpackage_reset_transfer
    package_message cancelled, boot_terminal_write
    jmp .Lproc_handled
.Lpackage_reset_transfer:
    movl $0, PROC_PACKAGE_EXPECTED
    movl $0, PROC_PACKAGE_RECEIVED
    ret

.Lpackage_busy:
    package_message busy
    jmp .Lproc_handled
.Lpackage_bad_path:
    package_message path
    jmp .Lproc_handled
.Lpackage_bad_length:
    package_message length
    jmp .Lproc_handled
.Lpackage_no_transfer:
    package_message no_transfer
    jmp .Lproc_handled
.Lpackage_bad_hex:
    package_message bad_hex
    jmp .Lproc_handled
.Lpackage_excess:
    package_message excess
    jmp .Lproc_handled
.Lpackage_incomplete:
    package_message incomplete
    jmp .Lproc_handled
.Lpackage_commit_invalid:
    call .Lpackage_reset_transfer
    package_message invalid
    jmp .Lproc_handled
.Lpackage_commit_failed:
    package_message write_failed
    jmp .Lproc_handled

# ESI is two hex characters per ECX output bytes. Stage into a new scratch
# before appending, and accept only ASCII digits and either case of A-F.
.Lpackage_decode_hex:
    pushl %ebx
    movl $PROC_PACKAGE_HEX, %edi
    cld
.Lpackage_hex_next:
    movb (%esi), %al
    call .Lpackage_nibble
    testl %eax, %eax
    js .Lpackage_hex_reject
    shll $4, %eax
    movl %eax, %ebx
    movb 1(%esi), %al
    call .Lpackage_nibble
    testl %eax, %eax
    js .Lpackage_hex_reject
    orl %ebx, %eax
    stosb
    addl $2, %esi
    decl %ecx
    jnz .Lpackage_hex_next
    movl $1, %eax
    popl %ebx
    ret
.Lpackage_hex_reject:
    xorl %eax, %eax
    popl %ebx
    ret
.Lpackage_nibble:
    movzbl %al, %eax
    leal -48(%eax), %edx
    cmpl $9, %edx
    ja .Lpackage_hex_letter
    movl %edx, %eax
    ret
.Lpackage_hex_letter:
    orl $32, %eax
    subl $97, %eax
    cmpl $5, %eax
    ja .Lpackage_not_hex
    addl $10, %eax
    ret
.Lpackage_not_hex:
    movl $-1, %eax
    ret

# EAX is an available byte range of ECX bytes, returning a boolean. A v1 CRC
# covers code only; in v2 the CRC also covers the compact metadata trailer.
.globl boot_package_validate
boot_package_validate:
.Lpackage_validate:
    cmpl $(PROC_PACKAGE_HEADER + 1), %ecx
    jb .Lpackage_false
    cmpl $PROC_PACKAGE_MAX, %ecx
    ja .Lpackage_false
    cmpl $0x50414341, (%eax)       # ACAP
    jne .Lpackage_false
    cmpl $0x00000050, 4(%eax)      # P and three zero bytes
    jne .Lpackage_false
    movl 12(%eax), %edx
    testl %edx, %edx
    jz .Lpackage_false
    cmpl $PROCESS_PAGE_BYTES, %edx
    ja .Lpackage_false
    subl $PROC_PACKAGE_HEADER, %ecx
    cmpl %ecx, %edx
    ja .Lpackage_false
    cmpl %edx, 16(%eax)
    jae .Lpackage_false
    cmpl $PROC_PACKAGE_VERSION, 8(%eax)
    je .Lpackage_version_one
    cmpl $PROC_PACKAGE_METADATA_VERSION, 8(%eax)
    jne .Lpackage_false

    pushl %ebx
    pushl %esi
    movl %eax, %ebx
    pushl %ecx
    leal PROC_PACKAGE_HEADER(%eax,%edx), %esi
    subl %edx, %ecx
    call .Lpackage_validate_metadata
    popl %ecx
    testl %eax, %eax
    jz .Lpackage_checked
    jmp .Lpackage_check_crc
.Lpackage_version_one:
    cmpl %ecx, %edx
    jne .Lpackage_false
    pushl %ebx
    pushl %esi
    movl %eax, %ebx
.Lpackage_check_crc:
    leal PROC_PACKAGE_HEADER(%ebx), %esi
    call boot_ata_crc32
    cmpl 20(%ebx), %eax
    sete %al
    movzbl %al, %eax
.Lpackage_checked:
    popl %esi
    popl %ebx
    ret
.Lpackage_false:
    xorl %eax, %eax
    ret

# ESI/ECX exact trailer span. Names are well-formed UTF-8 and safe to show on
# one line. The semantic version's bytes use the common ASCII token alphabet.
.Lpackage_validate_metadata:
    cmpl $(PROC_PACKAGE_METADATA_HEADER + 2), %ecx
    jb .Lpackage_false
    movzbl (%esi), %eax
    decl %eax
    cmpl $(PROC_PACKAGE_NAME_MAX - 1), %eax
    ja .Lpackage_false
    incl %eax
    movzbl 1(%esi), %edx
    decl %edx
    cmpl $(PROC_PACKAGE_VERSION_MAX - 1), %edx
    ja .Lpackage_false
    incl %edx
    cmpb $PROC_PACKAGE_ICON_MAX, 2(%esi)
    ja .Lpackage_false
    cmpb $0, 3(%esi)
    jne .Lpackage_false
    subl $PROC_PACKAGE_METADATA_HEADER, %ecx
    subl %eax, %ecx
    cmpl %edx, %ecx
    jne .Lpackage_false
    addl $PROC_PACKAGE_METADATA_HEADER, %esi
    pushl %edx
    pushl %eax
    movl %eax, %ecx
    call .Lprocess_window_validate_text
    popl %ecx
    popl %edx
    testl %eax, %eax
    jz .Lpackage_false
    addl %ecx, %esi
.Lpackage_version_digit:
    movb (%esi), %al
    cmpb $48, %al
    jb .Lpackage_version_punctuation
    cmpb $57, %al
    jbe .Lpackage_version_next
    cmpb $95, %al
    je .Lpackage_version_next
    orb $32, %al
    cmpb $97, %al
    jb .Lpackage_false
    cmpb $122, %al
    ja .Lpackage_false
    jmp .Lpackage_version_next
.Lpackage_version_punctuation:
    cmpb $43, %al
    je .Lpackage_version_next
    cmpb $45, %al
    je .Lpackage_version_next
    cmpb $46, %al
    jne .Lpackage_false
.Lpackage_version_next:
    incl %esi
    decl %edx
    jnz .Lpackage_version_digit
    movl $1, %eax
    ret

.Lpackage_extension: .asciz ".acapp"
.Lpackage_message_ready: .ascii "Ready for package data.\n"
.Lpackage_message_ready_end:
.Lpackage_message_receive_wait: .ascii "Waiting for application package on COM1.\n"
.Lpackage_message_receive_wait_end:
.Lpackage_message_receive_failed: .ascii "Application package receive timed out or had an invalid length.\n"
.Lpackage_message_receive_failed_end:
.Lpackage_message_received: .ascii "Package data received.\n"
.Lpackage_message_received_end:
.Lpackage_message_installed: .ascii "Application package installed.\n"
.Lpackage_message_installed_end:
.Lpackage_message_cancelled: .ascii "Application transfer cancelled.\n"
.Lpackage_message_cancelled_end:
.Lpackage_message_invalid: .ascii "Invalid application package header, entry, length or CRC.\n"
.Lpackage_message_invalid_end:
.Lpackage_message_unreadable: .ascii "Application package could not be read from ArcticFS.\n"
.Lpackage_message_unreadable_end:
.Lpackage_message_path: .ascii "Use a valid guest .acapp file path.\n"
.Lpackage_message_path_end:
.Lpackage_message_length: .ascii "Package size must be a decimal byte count from 25 to 4120.\n"
.Lpackage_message_length_end:
.Lpackage_message_bad_hex: .ascii "Supply 1 to 180 bytes as an even-length hexadecimal string.\n"
.Lpackage_message_bad_hex_end:
.Lpackage_message_no_transfer: .ascii "No application transfer is active. Use PROC INSTALL.\n"
.Lpackage_message_no_transfer_end:
.Lpackage_message_busy: .ascii "An application transfer is already active. Use PROC CANCEL first.\n"
.Lpackage_message_busy_end:
.Lpackage_message_excess: .ascii "Package data exceeds the declared length.\n"
.Lpackage_message_excess_end:
.Lpackage_message_incomplete: .ascii "Package data is incomplete.\n"
.Lpackage_message_incomplete_end:
.Lpackage_message_write_failed: .ascii "Could not write the application package. Check ArcticFS v2, the destination folder, file permissions and free space.\n"
.Lpackage_message_write_failed_end:

.balign 4
.Lpackage_path: .zero FS_PATH_MAX + 8
.Lpackage_descriptor: .zero PROC_DESCRIPTOR_BYTES
.Lpackage_run: .zero PROC_PACKAGE_MAX
.Lpackage_install_path: .zero FS_PATH_MAX + 8
.Lpackage_expected: .long 0
.Lpackage_received: .long 0
.Lpackage_upload: .zero PROC_PACKAGE_MAX
.Lpackage_hex: .zero PROC_PACKAGE_CHUNK
