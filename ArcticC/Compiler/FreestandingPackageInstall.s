.section .text
.code32

.set INSTALL_UART, 0x2f8
.set INSTALL_AVAILABLE, BOOT_LOAD_ADDRESS + (.Linstall_available - multiboot_header)
.set INSTALL_PATH, BOOT_LOAD_ADDRESS + (.Linstall_path - multiboot_header)
.set INSTALL_FOLDER, BOOT_LOAD_ADDRESS + (.Linstall_folder - multiboot_header)
.set INSTALL_EXTENSION, BOOT_LOAD_ADDRESS + (.Linstall_extension - multiboot_header)
.set INSTALL_TICKS, BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header)
.set INSTALL_BYTES, BOOT_LOAD_ADDRESS + (.Linstall_bytes - multiboot_header)
.set INSTALL_TIMEOUT, 500

# Only the explicitly enabled IDE preview initializes COM2. The normal
# COM1 terminal and exported kernels have no automatic install receiver.
boot_package_install_init:
    movw $(INSTALL_UART + 1), %dx
    xorl %eax, %eax
    outb %al, %dx
    movw $(INSTALL_UART + 3), %dx
    movb $0x80, %al
    outb %al, %dx
    movw $INSTALL_UART, %dx
    movb $1, %al
    outb %al, %dx
    incw %dx
    xorb %al, %al
    outb %al, %dx
    movw $(INSTALL_UART + 3), %dx
    movb $3, %al
    outb %al, %dx
    movw $(INSTALL_UART + 2), %dx
    movb $0xc7, %al
    outb %al, %dx
    movw $(INSTALL_UART + 7), %dx
    movb $0xa6, %al
    outb %al, %dx
    inb %dx, %al
    cmpb $0xa6, %al
    sete INSTALL_AVAILABLE
    movzbl INSTALL_AVAILABLE, %eax
    ret

# Poll without blocking until a frame starts. Header: ACIN, one-byte ID
# length, little-endian package length, then the ID and exact package bytes.
# EAX=1 means the guest published a package and can refresh its list.
boot_package_install_poll:
    fs_frame 8
    cmpb $0, INSTALL_AVAILABLE
    je .Linstall_idle
    movw $(INSTALL_UART + 5), %dx
    inb %dx, %al
    testb $1, %al
    jz .Linstall_idle
    movw $INSTALL_UART, %dx
    inb %dx, %al
    cmpb $'A', %al
    jne .Linstall_idle
    movl INSTALL_TICKS, %ebx
    call .Linstall_read
    jc .Linstall_invalid_request
    cmpb $'C', %al
    jne .Linstall_invalid_request
    call .Linstall_read
    jc .Linstall_invalid_request
    cmpb $'I', %al
    jne .Linstall_invalid_request
    call .Linstall_read
    jc .Linstall_invalid_request
    cmpb $'N', %al
    jne .Linstall_invalid_request
    call .Linstall_read
    jc .Linstall_invalid_request
    movzbl %al, %eax
    cmpl $1, %eax
    jb .Linstall_invalid_request
    cmpl $32, %eax
    ja .Linstall_invalid_request
    movl %eax, -16(%ebp)
    leal -20(%ebp), %edi
    movl $4, %ecx
    call .Linstall_read_buffer
    jc .Linstall_invalid_request
    movl -20(%ebp), %eax
    cmpl $(PROC_PACKAGE_HEADER + 1), %eax
    jb .Linstall_invalid_request
    cmpl $PROC_PACKAGE_MAX, %eax
    ja .Linstall_invalid_request
    movl $(INSTALL_PATH + 10), %edi
    movl -16(%ebp), %ecx
    call .Linstall_read_buffer
    jc .Linstall_invalid_request
    movl $INSTALL_BYTES, %edi
    movl -20(%ebp), %ecx
    call .Linstall_read_buffer
    jc .Linstall_invalid_request

    # Validate a single path component before publishing anything to disk.
    movl $(INSTALL_PATH + 10), %esi
    movl -16(%ebp), %ecx
    call .Linstall_id_character
    jnc .Linstall_invalid_request
.Linstall_id_next:
    call .Linstall_id_character
    jc .Linstall_id_valid
    cmpb $'-', (%esi)
    je .Linstall_id_valid
    cmpb $'_', (%esi)
    jne .Linstall_invalid_request
.Linstall_id_valid:
    incl %esi
    decl %ecx
    jnz .Linstall_id_next
    movl %esi, %edi
    movl $INSTALL_EXTENSION, %esi
    movl $7, %ecx
    cld
    rep movsb
    movl -16(%ebp), %eax
    addl $12, %eax
    movl %eax, INSTALL_PATH

    movl $INSTALL_BYTES, %eax
    movl -20(%ebp), %ecx
    call boot_package_validate
    testl %eax, %eax
    jz .Linstall_invalid_package
    call .Lfs_open
    testl %eax, %eax
    jz .Linstall_storage_unavailable
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Linstall_storage_unavailable

    # Only replace an actual package, never a link or an unrelated file.
    movl $(INSTALL_PATH + 4), %esi
    movl INSTALL_PATH, %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Linstall_parent
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Linstall_write_failed
    movl $INSTALL_PATH, %eax
    movl $PROC_PACKAGE_RUN, %edi
    movl $PROC_PACKAGE_MAX, %ecx
    call boot_fs_read_binary
    movl %eax, %ecx
    movl $PROC_PACKAGE_RUN, %eax
    call boot_package_validate
    testl %eax, %eax
    jz .Linstall_write_failed
.Linstall_parent:
    pushl $INSTALL_FOLDER
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
    testl %eax, %eax
    jz .Linstall_write_failed
    movl $INSTALL_PATH, %eax
    movl $INSTALL_BYTES, %esi
    movl -20(%ebp), %ecx
    call boot_fs_write_binary
    testl %eax, %eax
    jz .Linstall_write_failed
    xorl %esi, %esi
    jmp .Linstall_reply
.Linstall_invalid_request:
    movl $1, %esi
    jmp .Linstall_reply
.Linstall_invalid_package:
    movl $2, %esi
    jmp .Linstall_reply
.Linstall_storage_unavailable:
    movl $3, %esi
    jmp .Linstall_reply
.Linstall_write_failed:
    movl $4, %esi
.Linstall_reply:
    movl INSTALL_TICKS, %ebx
.Linstall_tx_wait:
    movw $(INSTALL_UART + 5), %dx
    inb %dx, %al
    testb $0x20, %al
    jnz .Linstall_tx_send
    call .Linstall_deadline
    jb .Linstall_tx_wait
    jmp .Linstall_report
.Linstall_tx_send:
    movl %esi, %eax
    movw $INSTALL_UART, %dx
    outb %al, %dx
.Linstall_report:
    xorl %eax, %eax
    testl %esi, %esi
    sete %al
    jmp .Lfs_return
.Linstall_idle:
    xorl %eax, %eax
    jmp .Lfs_return

.Linstall_read_buffer:
    call .Linstall_read
    jc .Linstall_read_done
    movb %al, (%edi)
    incl %edi
    decl %ecx
    jnz .Linstall_read_buffer
    clc
.Linstall_read_done:
    ret
.Linstall_read:
    movw $(INSTALL_UART + 5), %dx
    inb %dx, %al
    testb $1, %al
    jnz .Linstall_rx_ready
    call .Linstall_deadline
    jb .Linstall_read
    stc
    ret
.Linstall_rx_ready:
    movw $INSTALL_UART, %dx
    inb %dx, %al
    clc
    ret
.Linstall_deadline:
    movl INSTALL_TICKS, %eax
    subl %ebx, %eax
    cmpl $INSTALL_TIMEOUT, %eax
    ret
.Linstall_id_character:
    movzbl (%esi), %eax
    subl $'a', %eax
    cmpl $26, %eax
    jb .Linstall_id_result
    movzbl (%esi), %eax
    subl $'0', %eax
    cmpl $10, %eax
.Linstall_id_result:
    ret

.balign 4
.Linstall_folder: .long 5
    .asciz "/apps"
.Linstall_extension: .asciz ".acapp"
.Linstall_available: .byte 0
.balign 4
.Linstall_path: .long 0
    .ascii "/apps/"
    .zero 39
.balign 4
.Linstall_bytes: .zero PROC_PACKAGE_MAX
