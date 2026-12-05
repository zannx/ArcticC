.section .text
.code32

.set PACKAGE_RX_STATUS, 0x3fd
.set PACKAGE_RX_DATA, 0x3f8
.set PACKAGE_RX_DEADLINE, 1000       # PIT runs at 100 Hz.
.set PACKAGE_RX_TICKS, BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header)
.set PACKAGE_RX_READY, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)

# EDI is a kernel buffer and ECX its capacity. COM1 sends a four-byte
# little-endian length and that many raw bytes. The GUI command must opt in
# to consume input and must still check the package before writing the disk.
.globl boot_process_receive_package
boot_process_receive_package:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    cmpl $0, %ecx
    je .Lpackage_serial_failed
    cmpb $0, PACKAGE_RX_READY
    je .Lpackage_serial_failed
    movl %ecx, %ebp
    call boot_get_ticks
    movl %eax, %ebx

    pushl $0
    movl %esp, %esi
    movl $4, %ecx
.Lpackage_serial_length:
    call .Lpackage_serial_byte
    jc .Lpackage_serial_incomplete_length
    movb %al, (%esi)
    incl %esi
    decl %ecx
    jnz .Lpackage_serial_length
    popl %esi
    testl %esi, %esi
    jz .Lpackage_serial_failed
    cmpl %ebp, %esi
    ja .Lpackage_serial_failed
    movl %esi, %ecx
.Lpackage_serial_payload:
    call .Lpackage_serial_byte
    jc .Lpackage_serial_failed
    movb %al, (%edi)
    incl %edi
    decl %ecx
    jnz .Lpackage_serial_payload
    movl %esi, %eax
    jmp .Lpackage_serial_return
.Lpackage_serial_incomplete_length:
    addl $4, %esp
.Lpackage_serial_failed:
    xorl %eax, %eax
.Lpackage_serial_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lpackage_serial_byte:
    movw $PACKAGE_RX_STATUS, %dx
    inb %dx, %al
    testb $0x01, %al
    jnz .Lpackage_serial_read
    movl PACKAGE_RX_TICKS, %eax
    subl %ebx, %eax
    andl $0x7fffffff, %eax
    cmpl $PACKAGE_RX_DEADLINE, %eax
    jae .Lpackage_serial_timeout
    pause
    jmp .Lpackage_serial_byte
.Lpackage_serial_read:
    movw $PACKAGE_RX_DATA, %dx
    inb %dx, %al
    clc
    ret
.Lpackage_serial_timeout:
    stc
    ret
