.section .text
.code32

# Immutable descriptors for drivers included in this boot image. Optional
# subsystems are registered only in images that actually link their code.
.set DRIVER_MODULE, 0
.set DRIVER_NAME, 4
.set DRIVER_KIND, 8
.set DRIVER_STATE_UP, 12
.set DRIVER_STATE_DOWN, 16
.set DRIVER_INIT, 20
.set DRIVER_PROBE, 24
.set DRIVER_OPERATION, 28
.set DRIVER_ID, 32
.set DRIVER_FLAGS, 36
.set DRIVER_BYTES, 40
.set DRIVER_EARLY_INIT, 1
.set DRIVER_ID_VBE, 0
.set DRIVER_ID_PS2, 1
.set DRIVER_ID_ATA, 2
.set DRIVER_ID_FS, 3
.set DRIVER_ID_PIT, 4
.set DRIVER_ID_RTC, 5
.set DRIVER_ID_COM1, 6

.set DRIVER_TABLE, BOOT_LOAD_ADDRESS + (.Ldriver_table - multiboot_header)
.set DRIVER_TABLE_END, BOOT_LOAD_ADDRESS + (.Ldriver_table_end - multiboot_header)
.set DRIVER_TIMER, BOOT_LOAD_ADDRESS + (.Ldriver_timer - multiboot_header)
.set DRIVER_SERIAL, BOOT_LOAD_ADDRESS + (.Ldriver_serial - multiboot_header)
.set DRIVER_SERIAL_READY, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)
.set DRIVER_TIMER_STARTED, BOOT_LOAD_ADDRESS + (boot_timer_started - multiboot_header)
.set DRIVER_COM1_DATA, 0x3f8
.set DRIVER_COM1_LINE, 0x3fd
.set DRIVER_COM1_POLLS, 65536

.macro driver_callback target
    .ifc \target,0
    .long 0
    .else
    .long BOOT_LOAD_ADDRESS + (\target - multiboot_header)
    .endif
.endm

.macro driver_register name, kind, up, down, init, probe, operation, id, flags=0
    .long BOOT_LOAD_ADDRESS + (.Ldriver_module_\name - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldriver_name_\name - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldriver_kind_\kind - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldriver_state_\up - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Ldriver_state_\down - multiboot_header)
    driver_callback \init
    driver_callback \probe
    driver_callback \operation
    .long \id
    .long \flags
.endm

.globl boot_driver_registry_initialize
.globl boot_driver_registry_initialize_timer
.globl boot_driver_registry_read_ticks
.globl boot_driver_registry_write_serial
.globl boot_driver_registry_get
.globl boot_driver_registry_status

# Run eager initializers once from boot. The PIT still starts on first use,
# and display/PS2 initialization still happens at the existing graphics entry.
boot_driver_registry_initialize:
    pushl %ebx
    movl $DRIVER_TABLE, %ebx
.Ldriver_initialize_next:
    testl $DRIVER_EARLY_INIT, DRIVER_FLAGS(%ebx)
    jz .Ldriver_initialize_advance
    call *DRIVER_INIT(%ebx)
.Ldriver_initialize_advance:
    addl $DRIVER_BYTES, %ebx
    cmpl $DRIVER_TABLE_END, %ebx
    jb .Ldriver_initialize_next
    popl %ebx
    ret

# The timer's lazy path calls this for the original PIT/PIC setup. Time reads
# return the native BOOT_INT ABI and can still start that path when needed.
boot_driver_registry_initialize_timer:
    jmp *DRIVER_TIMER + DRIVER_INIT
boot_driver_registry_read_ticks:
    jmp *DRIVER_TIMER + DRIVER_OPERATION

# AL contains one raw UART byte. Newline translation remains with the
# console writer, and PRINT/syscalls may intentionally send raw bytes.
# Return one only if the byte was accepted by the available transmitter.
boot_driver_registry_write_serial:
    cmpb $0, DRIVER_SERIAL_READY
    je .Ldriver_zero
    jmp *DRIVER_SERIAL + DRIVER_OPERATION

# Read-only enumeration: EAX is an unsigned index and returns the immutable
# descriptor, or zero past the end. Enumeration performs no hardware I/O.
boot_driver_registry_get:
    cmpl $DRIVER_COUNT, %eax
    jae .Ldriver_zero
    imull $DRIVER_BYTES, %eax
    addl $DRIVER_TABLE, %eax
    ret
.Ldriver_zero:
    xorl %eax, %eax
    ret

# EAX is a descriptor obtained from the registry. Return a NUL-terminated
# display state in EAX and a boolean availability result in EDX.
boot_driver_registry_status:
    pushl %ebx
    movl %eax, %ebx
    call *DRIVER_PROBE(%ebx)
    testl %eax, %eax
    movl DRIVER_STATE_DOWN(%ebx), %eax
    movl DRIVER_STATE_UP(%ebx), %ecx
    cmovnel %ecx, %eax
    setne %dl
    movzbl %dl, %edx
    popl %ebx
    ret

.ifdef ARCTICC_BOOT_GRAPHICS
.Ldriver_probe_graphics:
    xorl %eax, %eax
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    setne %al
    ret
.Ldriver_probe_input:
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_input_available - multiboot_header), %eax
    ret
.endif
.ifdef ARCTICC_BOOT_DRIVER_CLOCK
.Ldriver_probe_clock:
    call boot_rtc_read_time
    cmpl $-1, %eax
    setne %al
    movzbl %al, %eax
    ret
.endif
.Ldriver_probe_timer:
    movzbl DRIVER_TIMER_STARTED, %eax
    ret
.Ldriver_probe_serial:
    movzbl DRIVER_SERIAL_READY, %eax
    ret

.Ldriver_uart_byte:
    pushl %ecx
    pushl %edx
    movb %al, %ah
    movl $DRIVER_COM1_POLLS, %ecx
    movw $DRIVER_COM1_LINE, %dx
.Ldriver_uart_poll:
    inb %dx, %al
    cmpb $0xff, %al
    je .Ldriver_uart_failed
    testb $0x20, %al
    jnz .Ldriver_uart_send
    pause
    decl %ecx
    jnz .Ldriver_uart_poll
.Ldriver_uart_failed:
    xorl %eax, %eax
    jmp .Ldriver_uart_done
.Ldriver_uart_send:
    movb %ah, %al
    movw $DRIVER_COM1_DATA, %dx
    outb %al, %dx
    movl $1, %eax
.Ldriver_uart_done:
    popl %edx
    popl %ecx
    ret

.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
.Ldriver_module_vbe: .asciz "mbfb32"
.else
.Ldriver_module_vbe: .asciz "vbe32"
.endif
.Ldriver_module_ps2: .asciz "i8042"
.Ldriver_module_ata: .asciz "ata-pio"
.Ldriver_module_fs: .asciz "arcticfs"
.Ldriver_module_pit: .asciz "pit8254"
.Ldriver_module_rtc: .asciz "cmos-rtc"
.Ldriver_module_com1: .asciz "serial"
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
.Ldriver_name_vbe: .asciz "Multiboot framebuffer"
.else
.Ldriver_name_vbe: .asciz "Bochs VBE framebuffer"
.endif
.Ldriver_name_ps2: .asciz "PS/2 keyboard and pointer"
.Ldriver_name_ata: .asciz "Primary ATA PIO"
.Ldriver_name_fs: .asciz "ArcticFS guest filesystem"
.Ldriver_name_pit: .asciz "8254 PIT and 8259 PIC"
.Ldriver_name_rtc: .asciz "CMOS real-time clock"
.Ldriver_name_com1: .asciz "COM1 UART"
.Ldriver_kind_graphics: .asciz "Graphics"
.Ldriver_kind_input: .asciz "Input"
.Ldriver_kind_storage: .asciz "Storage"
.Ldriver_kind_fs: .asciz "Filesystem"
.Ldriver_kind_timer: .asciz "Timer"
.Ldriver_kind_clock: .asciz "Clock"
.Ldriver_kind_character: .asciz "Character"
.Ldriver_state_active: .asciz "Active"
.Ldriver_state_inactive: .asciz "Inactive"
.Ldriver_state_configured: .asciz "Configured"
.Ldriver_state_image: .asciz "Private image"
.Ldriver_state_no_image: .asciz "No private image"
.Ldriver_state_mounted: .asciz "Mounted"
.Ldriver_state_unavailable: .asciz "Unavailable"
.Ldriver_state_stopped: .asciz "Not started"
.Ldriver_state_readable: .asciz "Readable"
.Ldriver_state_ready: .asciz "Ready"

.balign 4
.Ldriver_table:
.ifdef ARCTICC_BOOT_GRAPHICS
    driver_register vbe, graphics, active, inactive, boot_gui_init, .Ldriver_probe_graphics, 0, DRIVER_ID_VBE
    driver_register ps2, input, configured, inactive, 0, .Ldriver_probe_input, boot_gui_poll, DRIVER_ID_PS2
.endif
.ifdef ARCTICC_BOOT_DRIVER_STORAGE
    driver_register ata, storage, image, no_image, 0, boot_ata_validate_private_image, 0, DRIVER_ID_ATA
    driver_register fs, fs, mounted, unavailable, 0, boot_fs_available, 0, DRIVER_ID_FS
.endif
.Ldriver_timer:
    driver_register pit, timer, active, stopped, boot_timer_init, .Ldriver_probe_timer, boot_get_ticks, DRIVER_ID_PIT
.ifdef ARCTICC_BOOT_DRIVER_CLOCK
    driver_register rtc, clock, readable, unavailable, 0, .Ldriver_probe_clock, boot_rtc_read_time, DRIVER_ID_RTC
.endif
.Ldriver_serial:
    driver_register com1, character, ready, unavailable, boot_serial_init, .Ldriver_probe_serial, .Ldriver_uart_byte, DRIVER_ID_COM1, DRIVER_EARLY_INIT
.Ldriver_table_end:
.set DRIVER_COUNT, (.Ldriver_table_end - .Ldriver_table) / DRIVER_BYTES
