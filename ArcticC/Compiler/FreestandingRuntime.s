.section .text
.code32

.set BOOT_LOAD_ADDRESS, 0x00100000
.set BOOT_NULL, 0
.set BOOT_INT, 1
.set BOOT_BOOL, 2
.set BOOT_TEXT, 3
.set BOOT_CHAR, 4
.set BOOT_BUFFER, 5

.globl multiboot_header
.globl entry
.globl boot_print
.globl boot_read_char
.globl boot_equal
.globl boot_type_error
.globl boot_undefined_variable
.globl boot_division_error
.globl boot_stack_error
.globl boot_stack_bottom
.globl boot_stack_top

# Multiboot v1 a.out-kludge header. It must remain the first bytes of .text.
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
.set BOOT_HEADER_FLAGS, 0x00010007
.else
.set BOOT_HEADER_FLAGS, 0x00010000
.endif
multiboot_header:
    .long 0x1badb002
    .long BOOT_HEADER_FLAGS
    .long -(0x1badb002 + BOOT_HEADER_FLAGS)
    .long BOOT_LOAD_ADDRESS
    .long BOOT_LOAD_ADDRESS
    .long 0
    .long 0
    .long BOOT_LOAD_ADDRESS + (entry - multiboot_header)
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    # Request a graphical Multiboot handoff, even if the image has no layout.
    .long 0, 1024, 768, 32

    # Parallel Multiboot2 header for loaders that pass the actual ACPI RSDP.
    # The existing header stays at offset zero for Multiboot1 loaders.
    .balign 8
boot_multiboot2_header:
    .long 0xe85250d6, 0
    .long boot_multiboot2_header_end - boot_multiboot2_header
    .long -(0xe85250d6 + (boot_multiboot2_header_end - boot_multiboot2_header))
    .short 1, 1
    .long 24
    .long 6, 8, 14, 15
    .short 2, 0
    .long 24
    .long BOOT_LOAD_ADDRESS + (boot_multiboot2_header - multiboot_header)
    .long BOOT_LOAD_ADDRESS, 0, 0
    .short 3, 0
    .long 12
    .long BOOT_LOAD_ADDRESS + (entry - multiboot_header)
    .balign 8, 0
    .short 5, 0
    .long 20
    # Let the Multiboot2 loader select the preferred display mode. A boot
    # entry can still request a specific resolution for a manual fallback.
    .long 0, 0, 32
    .balign 8, 0
    .short 0, 0
    .long 8
boot_multiboot2_header_end:
.endif

entry:
    cli
    cld
    movl $(BOOT_LOAD_ADDRESS + (boot_stack_top - multiboot_header)), %esp
    andl $-16, %esp
    xorl %ebp, %ebp
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    cmpl $0x36d76289, %eax
    jne .Lentry_capture_framebuffer
    pushl %ebx
    call boot_multiboot2_normalize
    addl $4, %esp
    movl %eax, %ebx
    testl %eax, %eax
    jz .Lentry_capture_framebuffer
    movl $BOOT_MULTIBOOT_MAGIC, %eax
.Lentry_capture_framebuffer:
    call boot_capture_framebuffer
.endif
    call boot_memory_init
    call boot_driver_registry_initialize
    call boot_timer_install_idt
.ifdef ARCTICC_BOOT_BOOT_POLICY
    call boot_guest_policy_load
.endif
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
    # Apply display settings before drawing the splash in the selected mode.
    call boot_gui_init
    call boot_program
.endif
.ifdef ARCTICC_BOOT_SPLASH
    call boot_gui_show_boot_screen
.endif
.ifndef ARCTICC_BOOT_DISPLAY_LIBRARY
    call boot_program
.endif
.ifdef ARCTICC_BOOT_SPLASH
    call boot_gui_finish_boot_screen
.endif
.ifdef ARCTICC_BOOT_BOOT_POLICY
    call boot_guest_policy_wait
.endif
.ifdef ARCTICC_BOOT_GRAPHICS
    call boot_gui_run
.endif

boot_exit_success:
    cli
.ifndef ARCTICC_BOOT_HARDWARE_PREVIEW
    movl $0x10, %eax
    outl %eax, $0xf4
.endif
boot_success_halt:
    hlt
    jmp boot_success_halt

# No arguments. Returns one normalized ASCII character in EAX with BOOT_CHAR
# in EDX. A CR, LF, or CRLF input line ending is observed as one LF.
# If COM1 is absent there is no input device, so return null without blocking.
boot_read_char:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)
    je boot_read_char_unavailable
boot_read_char_poll:
    movw $0x3fd, %dx
    inb %dx, %al
    testb $0x01, %al
    jnz boot_read_char_ready
    # Once the PIT is running, its IRQ wakes us while the UART has no input.
    pushfl
    popl %eax
    testl $0x200, %eax
    jz boot_read_char_poll
    hlt
    jmp boot_read_char_poll
boot_read_char_ready:
    movw $0x3f8, %dx
    inb %dx, %al
    movzbl %al, %eax

    cmpb $0, BOOT_LOAD_ADDRESS + (boot_skip_lf - multiboot_header)
    je boot_read_char_normalize
    movb $0, BOOT_LOAD_ADDRESS + (boot_skip_lf - multiboot_header)
    cmpl $10, %eax
    je boot_read_char_poll

boot_read_char_normalize:
    cmpl $13, %eax
    jne boot_read_char_done
    movb $1, BOOT_LOAD_ADDRESS + (boot_skip_lf - multiboot_header)
    movl $10, %eax
boot_read_char_done:
    movl $BOOT_CHAR, %edx
    ret
boot_read_char_unavailable:
    xorl %eax, %eax
    movl $BOOT_NULL, %edx
    ret

# Initialize COM1 at 115200 8N1 and verify the UART in loopback mode.
boot_serial_init:
    pushl %eax
    pushl %edx
    movb $0, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)
    movb $0, BOOT_LOAD_ADDRESS + (boot_skip_lf - multiboot_header)

    movw $0x3f9, %dx
    xorb %al, %al
    outb %al, %dx
    movw $0x3fb, %dx
    movb $0x80, %al
    outb %al, %dx
    movw $0x3f8, %dx
    movb $0x01, %al
    outb %al, %dx
    movw $0x3f9, %dx
    xorb %al, %al
    outb %al, %dx
    movw $0x3fb, %dx
    movb $0x03, %al
    outb %al, %dx
    movw $0x3fa, %dx
    movb $0xc7, %al
    outb %al, %dx
    movw $0x3fc, %dx
    movb $0x1e, %al
    outb %al, %dx
    movw $0x3f8, %dx
    movb $0xae, %al
    outb %al, %dx
    inb %dx, %al
    cmpb $0xae, %al
    jne boot_serial_init_done

    movb $1, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)
    movw $0x3fc, %dx
    movb $0x0b, %al
    outb %al, %dx
boot_serial_init_done:
    popl %edx
    popl %eax
    ret

# Write AL verbatim to QEMU debugcon. If COM1 passed initialization, write it
# there too, translating LF to CRLF for a terminal-friendly serial stream.
boot_write_byte:
    pushl %eax
    pushl %ecx
    pushl %edx
.ifndef ARCTICC_BOOT_HARDWARE_PREVIEW
    outb %al, $0xe9
.endif
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)
    je boot_write_byte_done
    movb 8(%esp), %al
    cmpb $10, %al
    jne boot_write_byte_serial
    movb $13, %al
    call boot_driver_registry_write_serial
    movb $10, %al
boot_write_byte_serial:
    call boot_driver_registry_write_serial
boot_write_byte_done:
    popl %edx
    popl %ecx
    popl %eax
    ret

# ESI points to bytes and ECX is their exact byte count.
boot_write_bytes:
    pushl %eax
    pushl %ecx
    pushl %esi
    testl %ecx, %ecx
    jz boot_write_bytes_done
boot_write_bytes_loop:
    movb (%esi), %al
    incl %esi
    call boot_write_byte
    decl %ecx
    jnz boot_write_bytes_loop
boot_write_bytes_done:
    popl %esi
    popl %ecx
    popl %eax
    ret

boot_type_error:
    movl $(BOOT_LOAD_ADDRESS + (boot_type_error_text - multiboot_header)), %esi
    movl $(boot_type_error_text_end - boot_type_error_text), %ecx
    jmp boot_diagnostic
boot_undefined_variable:
    movl $(BOOT_LOAD_ADDRESS + (boot_undefined_variable_text - multiboot_header)), %esi
    movl $(boot_undefined_variable_text_end - boot_undefined_variable_text), %ecx
    jmp boot_diagnostic
boot_division_error:
    movl $(BOOT_LOAD_ADDRESS + (boot_division_error_text - multiboot_header)), %esi
    movl $(boot_division_error_text_end - boot_division_error_text), %ecx
    jmp boot_diagnostic
boot_stack_error:
    movl $(BOOT_LOAD_ADDRESS + (boot_stack_error_text - multiboot_header)), %esi
    movl $(boot_stack_error_text_end - boot_stack_error_text), %ecx

boot_diagnostic:
    cli
    call boot_write_bytes
.ifndef ARCTICC_BOOT_HARDWARE_PREVIEW
    movl $0x11, %eax
    outl %eax, $0xf4
.endif
boot_failure_halt:
    hlt
    jmp boot_failure_halt

boot_type_error_text:
    .ascii "ArcticC boot error: type error\n"
boot_type_error_text_end:
boot_undefined_variable_text:
    .ascii "ArcticC boot error: undefined variable\n"
boot_undefined_variable_text_end:
boot_division_error_text:
    .ascii "ArcticC boot error: division error\n"
boot_division_error_text_end:
boot_stack_error_text:
    .ascii "ArcticC boot error: stack overflow\n"
boot_stack_error_text_end:

.balign 4
boot_serial_available:
    .byte 0
boot_skip_lf:
    .byte 0

.balign 16
boot_stack_bottom:
    .fill 65536, 1, 0
boot_stack_top:
