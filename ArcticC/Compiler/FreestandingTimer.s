.section .text
.code32

.set TIMER_CODE_SELECTOR, 0x08
.set TIMER_DATA_SELECTOR, 0x10
.set TIMER_IDT_ENTRIES, 256
.set TIMER_GATE_FLAGS, 0x8e00
.set TIMER_IRQ_VECTOR, 0x20
.set TIMER_MASTER_COMMAND, 0x20
.set TIMER_MASTER_DATA, 0x21
.set TIMER_SLAVE_COMMAND, 0xa0
.set TIMER_SLAVE_DATA, 0xa1
.set TIMER_PIT_CONTROL, 0x43
.set TIMER_PIT_CHANNEL_0, 0x40
.set TIMER_PIT_DIVISOR, 11932

.globl boot_get_ticks

# No arguments. Lazily start the 100 Hz PIT and return a nonnegative BOOT_INT.
boot_get_ticks:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_timer_started - multiboot_header)
    jne boot_timer_read
    pushl %edi
.ifdef ARCTICC_BOOT_DRIVER_REGISTRY
    call boot_driver_registry_initialize_timer
.else
    call boot_timer_init
.endif
    popl %edi
    sti
boot_timer_read:
    movl BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header), %eax
    movl $BOOT_INT, %edx
    ret

boot_timer_init:
    cli
    cld

    # Fill the IDT with a fatal handler, then install the timer and spurious IRQ gates.
    movl $(BOOT_LOAD_ADDRESS + (boot_timer_fault - multiboot_header)), %eax
    call boot_timer_encode_gate
    movl $(BOOT_LOAD_ADDRESS + (boot_timer_idt - multiboot_header)), %edi
    movl $TIMER_IDT_ENTRIES, %ecx
boot_timer_fill_idt:
    movl %eax, 0(%edi)
    movl %edx, 4(%edi)
    addl $8, %edi
    decl %ecx
    jnz boot_timer_fill_idt

    movl $(BOOT_LOAD_ADDRESS + (boot_timer_idt - multiboot_header)), %edi
    movl $(BOOT_LOAD_ADDRESS + (boot_timer_irq - multiboot_header)), %eax
    call boot_timer_encode_gate
    movl %eax, TIMER_IRQ_VECTOR * 8(%edi)
    movl %edx, TIMER_IRQ_VECTOR * 8 + 4(%edi)

    movl $(BOOT_LOAD_ADDRESS + (boot_timer_spurious_master - multiboot_header)), %eax
    call boot_timer_encode_gate
    movl %eax, (TIMER_IRQ_VECTOR + 7) * 8(%edi)
    movl %edx, (TIMER_IRQ_VECTOR + 7) * 8 + 4(%edi)

    movl $(BOOT_LOAD_ADDRESS + (boot_timer_spurious_slave - multiboot_header)), %eax
    call boot_timer_encode_gate
    movl %eax, (TIMER_IRQ_VECTOR + 15) * 8(%edi)
    movl %edx, (TIMER_IRQ_VECTOR + 15) * 8 + 4(%edi)

    # A Multiboot loader supplies flat segments; the GDTR itself may be invalid.
    lgdt BOOT_LOAD_ADDRESS + (boot_timer_gdtr - multiboot_header)
    ljmp $TIMER_CODE_SELECTOR, $(BOOT_LOAD_ADDRESS + (boot_timer_set_segments - multiboot_header))
boot_timer_set_segments:
    movw $TIMER_DATA_SELECTOR, %ax
    movw %ax, %ds
    movw %ax, %es
    movw %ax, %fs
    movw %ax, %gs
    movw %ax, %ss
    lidt BOOT_LOAD_ADDRESS + (boot_timer_idtr - multiboot_header)

    # Relocate the cascaded 8259 PIC vectors above the CPU exception range.
    movb $0x11, %al
    outb %al, $TIMER_MASTER_COMMAND
    outb %al, $TIMER_SLAVE_COMMAND
    movb $TIMER_IRQ_VECTOR, %al
    outb %al, $TIMER_MASTER_DATA
    movb $(TIMER_IRQ_VECTOR + 8), %al
    outb %al, $TIMER_SLAVE_DATA
    movb $0x04, %al
    outb %al, $TIMER_MASTER_DATA
    movb $0x02, %al
    outb %al, $TIMER_SLAVE_DATA
    movb $0x01, %al
    outb %al, $TIMER_MASTER_DATA
    outb %al, $TIMER_SLAVE_DATA

    movb $0xff, %al
    outb %al, $TIMER_MASTER_DATA
    outb %al, $TIMER_SLAVE_DATA

    # Channel 0, rate generator mode, low byte followed by high byte.
    movb $0x34, %al
    outb %al, $TIMER_PIT_CONTROL
    movb $(TIMER_PIT_DIVISOR & 0xff), %al
    outb %al, $TIMER_PIT_CHANNEL_0
    movb $(TIMER_PIT_DIVISOR >> 8), %al
    outb %al, $TIMER_PIT_CHANNEL_0

    movb $0xfe, %al
    outb %al, $TIMER_MASTER_DATA
    movb $1, BOOT_LOAD_ADDRESS + (boot_timer_started - multiboot_header)
    ret

# EAX holds a handler address. Return the corresponding 32-bit interrupt gate
# as low dword in EAX and high dword in EDX.
boot_timer_encode_gate:
    movl %eax, %edx
    andl $0x0000ffff, %eax
    orl $(TIMER_CODE_SELECTOR << 16), %eax
    andl $0xffff0000, %edx
    orl $TIMER_GATE_FLAGS, %edx
    ret

boot_timer_irq:
    pushl %eax
.ifdef ARCTICC_BOOT_PROCESSES
    push %ds
    movw $TIMER_DATA_SELECTOR, %ax
    movw %ax, %ds
.endif
    incl BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header)
    jns boot_timer_send_eoi
    movl $0, BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header)
boot_timer_send_eoi:
    movb $0x20, %al
    outb %al, $TIMER_MASTER_COMMAND
.ifdef ARCTICC_BOOT_PROCESSES
    movl 12(%esp), %eax
    andl $3, %eax
    cmpl $3, %eax
    je boot_process_timer_interrupt
boot_timer_restore_irq:
    pop %ds
.endif
    popl %eax
    iretl

boot_timer_spurious_master:
    iretl
boot_timer_spurious_slave:
    # For spurious IRQ15 only the master PIC needs an EOI for the cascade.
    pushl %eax
    movb $0x20, %al
    outb %al, $TIMER_MASTER_COMMAND
    popl %eax
    iretl

boot_timer_fault:
    cli
    cld
    movl $(BOOT_LOAD_ADDRESS + (boot_timer_fault_text - multiboot_header)), %esi
    movl $(boot_timer_fault_text_end - boot_timer_fault_text), %ecx
    jmp boot_diagnostic

.balign 8
boot_timer_gdt:
    .quad 0
    .quad 0x00cf9b000000ffff
    .quad 0x00cf93000000ffff
.ifdef ARCTICC_BOOT_PROCESSES
    .quad 0x00cffb000000ffff    # DPL 3 flat, readable executable code.
    .quad 0x00cff3000000ffff    # DPL 3 flat writable data.
boot_timer_process_tss:
    .quad 0                   # Available 32-bit TSS, filled before LTR.
.endif
boot_timer_gdt_end:
boot_timer_gdtr:
    .word boot_timer_gdt_end - boot_timer_gdt - 1
    .long BOOT_LOAD_ADDRESS + (boot_timer_gdt - multiboot_header)
boot_timer_idtr:
    .word TIMER_IDT_ENTRIES * 8 - 1
    .long BOOT_LOAD_ADDRESS + (boot_timer_idt - multiboot_header)

.balign 16
boot_timer_idt:
    .fill TIMER_IDT_ENTRIES, 8, 0
boot_timer_ticks:
    .long 0
boot_timer_started:
    .byte 0
boot_timer_fault_text:
    .ascii "ArcticC boot error: unexpected interrupt or CPU exception\n"
boot_timer_fault_text_end:
