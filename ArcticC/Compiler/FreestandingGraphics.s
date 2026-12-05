.section .text
.code32

.ifndef GUI_WIDTH
.set GUI_WIDTH, 1024
.endif
.ifndef GUI_HEIGHT
.set GUI_HEIGHT, 768
.endif
.set GUI_MAX_WIDTH, 2560
.set GUI_MAX_HEIGHT, 1600
.ifdef ARCTICC_BOOT_ZOOM
.set GUI_LOGICAL_MAX_WIDTH, (GUI_MAX_WIDTH * 100 + 74) / 75
.set GUI_LOGICAL_MAX_HEIGHT, (GUI_MAX_HEIGHT * 100 + 74) / 75
.else
.set GUI_LOGICAL_MAX_WIDTH, GUI_MAX_WIDTH
.set GUI_LOGICAL_MAX_HEIGHT, GUI_MAX_HEIGHT
.endif
.set GUI_CURSOR_RADIUS, 6
.set GUI_CURSOR_SIZE, GUI_CURSOR_RADIUS * 2 + 1
.set GUI_PCI_ADDRESS, 0xcf8
.set GUI_PCI_DATA, 0xcfc
.set GUI_DISPI_INDEX, 0x1ce
.set GUI_DISPI_DATA, 0x1cf
.set GUI_DISPI_ID, 0
.set GUI_DISPI_WIDTH, 1
.set GUI_DISPI_HEIGHT, 2
.set GUI_DISPI_DEPTH, 3
.set GUI_DISPI_ENABLE, 4
.set GUI_DISPI_VIRTUAL_WIDTH, 6
.set GUI_DISPI_VIDEO_MEMORY_64K, 10
.set GUI_DISPI_ENABLED_LFB, 0x41
.set GUI_I8042_COMMAND, 0x64
.set GUI_I8042_DATA, 0x60
.set GUI_I8042_OUTPUT_READY, 0x01
.set GUI_I8042_INPUT_BUSY, 0x02
.set GUI_I8042_AUX_DATA, 0x20
.set GUI_I8042_AUX_READY, GUI_I8042_OUTPUT_READY | GUI_I8042_AUX_DATA
.set GUI_I8042_DATA_ERROR, 0xc0
.set GUI_I8042_TRIES, 100000
.set GUI_MOUSE_PACKET_TIMEOUT_TICKS, 50
.set GUI_WIFI_INPUT_BATCH, 8
.set GUI_KEY_SHIFT_LEFT, 0x01
.set GUI_KEY_SHIFT_RIGHT, 0x02
.set GUI_KEY_SHIFT, GUI_KEY_SHIFT_LEFT | GUI_KEY_SHIFT_RIGHT
.set GUI_KEY_CAPS_LOCK, 0x04
.set GUI_KEY_CAPS_HELD, 0x08
.set GUI_KEY_ALT_GR, 0x10
.set GUI_KEY_CTRL_LEFT, 0x20
.set GUI_KEY_CTRL_RIGHT, 0x40
.set GUI_KEY_CTRL, GUI_KEY_CTRL_LEFT | GUI_KEY_CTRL_RIGHT
.set GUI_REAL_FRAMEBUFFER, BOOT_LOAD_ADDRESS + (boot_gui_real_framebuffer - multiboot_header)
.set GUI_REAL_WIDTH, BOOT_LOAD_ADDRESS + (boot_gui_real_width - multiboot_header)
.set GUI_REAL_HEIGHT, BOOT_LOAD_ADDRESS + (boot_gui_real_height - multiboot_header)
.set GUI_REAL_PITCH, BOOT_LOAD_ADDRESS + (boot_gui_real_pitch - multiboot_header)
.set GUI_REAL_MOUSE_X, BOOT_LOAD_ADDRESS + (boot_gui_real_mouse_x - multiboot_header)
.set GUI_REAL_MOUSE_Y, BOOT_LOAD_ADDRESS + (boot_gui_real_mouse_y - multiboot_header)
.set GUI_ZOOM_PERCENT, BOOT_LOAD_ADDRESS + (boot_gui_zoom_percent - multiboot_header)
.set GUI_ZOOM_SURFACE, BOOT_LOAD_ADDRESS + (boot_gui_zoom_surface - multiboot_header)
.set GUI_ZOOM_CAPACITY, BOOT_LOAD_ADDRESS + (boot_gui_zoom_capacity - multiboot_header)
.set GUI_ZOOM_NEEDS_SCENE, BOOT_LOAD_ADDRESS + (boot_gui_zoom_needs_scene - multiboot_header)

.globl boot_gui_init
.globl boot_gui_poll
.globl boot_gui_poll_batch_keyboard
.globl boot_gui_wifi_service
.globl boot_gui_fill
.globl boot_gui_draw_grayscale
.globl boot_gui_draw_pixels
.globl boot_gui_draw_alpha_pixels
.globl boot_gui_update_init
.globl boot_gui_update_begin
.globl boot_gui_update_end
.globl boot_gui_cursor_save
.globl boot_gui_cursor_restore
.globl boot_gui_cursor_moved
.globl boot_gui_text
.globl boot_gui_text_spaced
.globl boot_gui_number_spaced
.globl boot_gui_mouse_x
.globl boot_gui_mouse_y
.globl boot_gui_width
.globl boot_gui_height
.globl boot_gui_pitch
.globl boot_gui_extra_x
.globl boot_gui_extra_y
.globl boot_gui_center_x
.globl boot_gui_center_y
.globl boot_gui_origin_x
.globl boot_gui_origin_y
.globl boot_gui_display_repaint
.globl boot_gui_zoom_percent
.globl boot_gui_zoom_apply
.globl boot_gui_present
.globl boot_gui_zoom_draw_cursor
.ifdef ARCTICC_BOOT_LIVE_DISPLAY
.globl boot_gui_poll_display_mode
.ifdef ARCTICC_BOOT_COM3_DISPLAY
.set GUI_DISPLAY_UART, 0x3e8
.else
.set GUI_DISPLAY_UART, 0x3f8
.endif
.endif
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
.globl boot_display_width
.globl boot_display_height
.globl boot_display_available
.globl boot_display_is_automatic
.globl boot_display_set_automatic
.globl boot_display_set_mode
.globl boot_display_set_limits
.globl boot_display_zoom
.globl boot_display_set_zoom
.endif

# Locate the QEMU Standard VGA PCI function on bus zero. Its BAR0 holds the
# framebuffer address assigned by the firmware. A hardware image uses the
# captured Multiboot mode instead and never programs DISPI.
boot_gui_init:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_init_probe
    movl $1, %eax
    ret
.Lgui_init_probe:
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
    movb $1, BOOT_LOAD_ADDRESS + (boot_gui_display_probed - multiboot_header)
.endif
    pushl %ebx
    pushl %esi
    pushl %edi
    pushfl
    cli

.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    movl BOOT_LOAD_ADDRESS + (boot_framebuffer_address - multiboot_header), %eax
    testl %eax, %eax
    jz .Lgui_init_failed
    movl BOOT_LOAD_ADDRESS + (boot_framebuffer_width - multiboot_header), %esi
    cmpl $GUI_WIDTH, %esi
    jb .Lgui_init_failed
    cmpl $GUI_MAX_WIDTH, %esi
    ja .Lgui_init_failed
    movl BOOT_LOAD_ADDRESS + (boot_framebuffer_height - multiboot_header), %edi
    cmpl $GUI_HEIGHT, %edi
    jb .Lgui_init_failed
    cmpl $GUI_MAX_HEIGHT, %edi
    ja .Lgui_init_failed
    movl %eax, GUI_REAL_FRAMEBUFFER
.else
    movl $0x80000000, %ebx
.Lgui_pci_probe:
    movw $GUI_PCI_ADDRESS, %dx
    movl %ebx, %eax
    outl %eax, %dx
    movw $GUI_PCI_DATA, %dx
    inl %dx, %eax
    cmpl $0x11111234, %eax
    je .Lgui_pci_found
    addl $0x800, %ebx
    cmpl $0x80010000, %ebx
    jb .Lgui_pci_probe
    jmp .Lgui_init_failed

.Lgui_pci_found:
    movw $GUI_PCI_ADDRESS, %dx
    leal 0x10(%ebx), %eax
    outl %eax, %dx
    movw $GUI_PCI_DATA, %dx
    inl %dx, %eax
    testl $7, %eax
    jnz .Lgui_init_failed
    andl $-16, %eax
    cmpl $0x1000000, %eax
    jb .Lgui_init_failed
    movl %eax, GUI_REAL_FRAMEBUFFER

    movw $GUI_PCI_ADDRESS, %dx
    leal 4(%ebx), %eax
    outl %eax, %dx
    movw $GUI_PCI_DATA, %dx
    inw %dx, %ax
    orw $2, %ax
    outw %ax, %dx

    movl $GUI_DISPI_ID, %ecx
    call .Lgui_dispi_read
    cmpw $0xb0c0, %ax
    jb .Lgui_init_failed
    cmpw $0xb0c5, %ax
    ja .Lgui_init_failed

    movl $GUI_WIDTH, %esi
    movl $GUI_HEIGHT, %edi
    call .Lgui_preferred_mode
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
    movl %esi, BOOT_LOAD_ADDRESS + (boot_gui_display_host_width - multiboot_header)
    movl %edi, BOOT_LOAD_ADDRESS + (boot_gui_display_host_height - multiboot_header)
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_display_auto - multiboot_header)
    jne .Lgui_init_choose_auto
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_fixed_width - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_fixed_height - multiboot_header), %edi
    call .Lgui_mode_supported
    testl %eax, %eax
    jnz .Lgui_init_program
    movl $GUI_WIDTH, %esi
    movl $GUI_HEIGHT, %edi
    jmp .Lgui_init_program
.Lgui_init_choose_auto:
    call .Lgui_fit_auto_mode
.Lgui_init_program:
.endif
    call .Lgui_program_mode
    testl %eax, %eax
    jnz .Lgui_init_geometry
    cmpl $GUI_WIDTH, %esi
    jne .Lgui_init_retry
    cmpl $GUI_HEIGHT, %edi
    je .Lgui_init_failed
.Lgui_init_retry:
    movl $GUI_WIDTH, %esi
    movl $GUI_HEIGHT, %edi
    call .Lgui_program_mode
    testl %eax, %eax
    jz .Lgui_init_failed
.endif

.Lgui_init_geometry:
    movl %esi, %eax
    shrl $1, %eax
    movl %eax, GUI_REAL_MOUSE_X
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)
    movl %edi, %eax
    shrl $1, %eax
    movl %eax, GUI_REAL_MOUSE_Y
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)
    call .Lgui_store_geometry
.ifdef ARCTICC_BOOT_COM3_DISPLAY
    call .Lgui_display_uart_init
.endif
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    inb $GUI_I8042_COMMAND, %al
    cmpb $0xff, %al
    je .Lgui_init_hardware_ready
.endif
    call .Lgui_input_init
    movb %al, BOOT_LOAD_ADDRESS + (boot_gui_input_available - multiboot_header)
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
.Lgui_init_hardware_ready:
    # A missing legacy input controller must not discard the framebuffer.
    movl $1, %eax
    jmp .Lgui_init_done
.else
    testl %eax, %eax
    jnz .Lgui_init_done
.endif
.Lgui_init_failed:
    movl $0, GUI_REAL_FRAMEBUFFER
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    xorl %eax, %eax
.Lgui_init_done:
    popfl
    popl %edi
    popl %esi
    popl %ebx
    ret

# Publish a verified mode and discard any cursor saved against the old pitch.
.Lgui_store_geometry:
    movl %esi, GUI_REAL_WIDTH
    movl %edi, GUI_REAL_HEIGHT
    movl GUI_REAL_FRAMEBUFFER, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    movl BOOT_LOAD_ADDRESS + (boot_framebuffer_pitch - multiboot_header), %eax
.else
    leal (,%esi,4), %eax
.endif
    movl %eax, GUI_REAL_PITCH
.Lgui_store_logical:
    movl %esi, BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header)
    movl %edi, BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header)
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header)
    leal -GUI_WIDTH(%esi), %eax
    leal -GUI_HEIGHT(%edi), %edx
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_extra_x - multiboot_header)
    movl %edx, BOOT_LOAD_ADDRESS + (boot_gui_extra_y - multiboot_header)
    shrl $1, %eax
    shrl $1, %edx
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_center_x - multiboot_header)
    movl %edx, BOOT_LOAD_ADDRESS + (boot_gui_center_y - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)
    jmp .Lgui_update_reset

# Read the preferred timing from the EDID at the start of Standard VGA BAR2.
# Leave ESI/EDI at the reference dimensions if the display cannot describe a usable mode.
.Lgui_preferred_mode:
    movw $GUI_PCI_ADDRESS, %dx
    leal 0x18(%ebx), %eax
    outl %eax, %dx
    movw $GUI_PCI_DATA, %dx
    inl %dx, %eax
    testl $7, %eax
    jnz .Lgui_preferred_done
    andl $-16, %eax
    cmpl $0x1000000, %eax
    jb .Lgui_preferred_done
    cmpl $0xffffff80, %eax
    ja .Lgui_preferred_done
    movl %eax, %ecx
    cmpl $0xffffff00, (%ecx)
    jne .Lgui_preferred_done
    cmpl $0x00ffffff, 4(%ecx)
    jne .Lgui_preferred_done
    xorl %eax, %eax
    xorl %edx, %edx
.Lgui_edid_checksum:
    addb (%ecx,%edx), %al
    incl %edx
    cmpl $128, %edx
    jne .Lgui_edid_checksum
    testb %al, %al
    jnz .Lgui_preferred_done
    cmpw $0, 54(%ecx)
    je .Lgui_preferred_done

    movzbl 58(%ecx), %eax
    andl $0xf0, %eax
    shll $4, %eax
    orb 56(%ecx), %al
    movzbl 61(%ecx), %edx
    andl $0xf0, %edx
    shll $4, %edx
    orb 59(%ecx), %dl

    pushl %esi
    pushl %edi
    movl %eax, %esi
    movl %edx, %edi
    call .Lgui_mode_supported
    testl %eax, %eax
    jz .Lgui_preferred_restore
    addl $8, %esp
    ret
.Lgui_preferred_restore:
    popl %edi
    popl %esi
.Lgui_preferred_done:
    ret

# ESI and EDI are candidate dimensions. Check Bochs VGA size and alignment.
.Lgui_mode_dimensions:
    cmpl $GUI_WIDTH, %esi
    jb .Lgui_mode_failed
    cmpl $GUI_MAX_WIDTH, %esi
    ja .Lgui_mode_failed
    testl $7, %esi
    jnz .Lgui_mode_failed
    cmpl $GUI_HEIGHT, %edi
    jb .Lgui_mode_failed
    cmpl $GUI_MAX_HEIGHT, %edi
    ja .Lgui_mode_failed
    movl $1, %eax
    ret

.Lgui_mode_supported:
    call .Lgui_mode_dimensions
    testl %eax, %eax
    jz .Lgui_mode_failed
    movl %esi, %eax
    imull %edi, %eax
    shll $2, %eax
    pushl %eax
    movl $GUI_DISPI_VIDEO_MEMORY_64K, %ecx
    call .Lgui_dispi_read
    movzwl %ax, %eax
    shll $16, %eax
    popl %ecx
    cmpl %ecx, %eax
    jb .Lgui_mode_failed
    movl $1, %eax
    ret

# Program a tightly packed 32-bit framebuffer and verify that the mode stuck.
.Lgui_program_mode:
    movl %esi, %eax
    imull %edi, %eax
    shll $2, %eax
    negl %eax
    cmpl %eax, GUI_REAL_FRAMEBUFFER
    ja .Lgui_mode_failed
    movl $GUI_DISPI_ENABLE, %ecx
    xorl %eax, %eax
    call .Lgui_dispi_write
    movl $GUI_DISPI_WIDTH, %ecx
    movl %esi, %eax
    call .Lgui_dispi_write
    movl $GUI_DISPI_HEIGHT, %ecx
    movl %edi, %eax
    call .Lgui_dispi_write
    movl $GUI_DISPI_DEPTH, %ecx
    movl $32, %eax
    call .Lgui_dispi_write
    movl $GUI_DISPI_ENABLE, %ecx
    movl $GUI_DISPI_ENABLED_LFB, %eax
    call .Lgui_dispi_write

    movl $GUI_DISPI_WIDTH, %ecx
    call .Lgui_dispi_read
    cmpw %si, %ax
    jne .Lgui_mode_failed
    movl $GUI_DISPI_HEIGHT, %ecx
    call .Lgui_dispi_read
    cmpw %di, %ax
    jne .Lgui_mode_failed
    movl $GUI_DISPI_DEPTH, %ecx
    call .Lgui_dispi_read
    cmpw $32, %ax
    jne .Lgui_mode_failed
    movl $GUI_DISPI_VIRTUAL_WIDTH, %ecx
    call .Lgui_dispi_read
    cmpw %si, %ax
    jne .Lgui_mode_failed
    movl $1, %eax
    ret
.Lgui_mode_failed:
    xorl %eax, %eax
    ret

.ifdef ARCTICC_BOOT_LIVE_DISPLAY
.ifdef ARCTICC_BOOT_COM3_DISPLAY
# The IDE uses COM3 for display requests when COM1 and COM2 can carry packages.
# Probe the 16550 scratch register without sending bytes to the named pipe.
.Lgui_display_uart_init:
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_display_uart_available - multiboot_header)
    movw $(GUI_DISPLAY_UART + 7), %dx
    movb $0xa6, %al
    outb %al, %dx
    inb %dx, %al
    cmpb $0xa6, %al
    jne .Lgui_display_uart_done

    movw $(GUI_DISPLAY_UART + 3), %dx
    movb $0x03, %al
    outb %al, %dx
    movw $(GUI_DISPLAY_UART + 1), %dx
    xorb %al, %al
    outb %al, %dx
    movw $(GUI_DISPLAY_UART + 3), %dx
    movb $0x83, %al
    outb %al, %dx
    movw $GUI_DISPLAY_UART, %dx
    movb $1, %al
    outb %al, %dx
    incw %dx
    xorb %al, %al
    outb %al, %dx
    movw $(GUI_DISPLAY_UART + 3), %dx
    movb $0x03, %al
    outb %al, %dx
    movw $(GUI_DISPLAY_UART + 2), %dx
    movb $0xc7, %al
    outb %al, %dx
    movw $(GUI_DISPLAY_UART + 4), %dx
    movb $0x03, %al
    outb %al, %dx
    movb $1, BOOT_LOAD_ADDRESS + (boot_gui_display_uart_available - multiboot_header)
.Lgui_display_uart_done:
    ret
.endif

# A display request is 0x1e, V, then four uppercase hex digits per dimension.
# Consume one byte per GUI poll, so a partial request cannot block mouse input.
boot_gui_poll_display_mode:
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    jmp .Lgui_display_no_change
.endif
.ifdef ARCTICC_BOOT_COM3_DISPLAY
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_display_uart_available - multiboot_header)
.else
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_serial_available - multiboot_header)
.endif
    je .Lgui_display_no_change
    movw $(GUI_DISPLAY_UART + 5), %dx
    inb %dx, %al
    testb $1, %al
    jz .Lgui_display_no_change
    movb %al, %ah
    movw $GUI_DISPLAY_UART, %dx
    inb %dx, %al
    testb $0x1e, %ah
    jnz .Lgui_display_reset
    cmpb $0x1e, %al
    je .Lgui_display_prefix
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_display_stage - multiboot_header), %ecx
    testl %ecx, %ecx
    jz .Lgui_display_no_change
    cmpl $1, %ecx
    je .Lgui_display_header

    movzbl %al, %edx
    subl $0x30, %edx
    cmpl $9, %edx
    jbe .Lgui_display_digit
    subl $(0x41 - 0x30), %edx
    cmpl $5, %edx
    ja .Lgui_display_reset
    addl $10, %edx
.Lgui_display_digit:
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_digits - multiboot_header), %eax
    shll $4, %eax
    orl %edx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_display_digits - multiboot_header)
    incl %ecx
    cmpl $10, %ecx
    jb .Lgui_display_store_stage
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_display_stage - multiboot_header)
    jmp .Lgui_display_apply

.Lgui_display_header:
    cmpb $0x56, %al
    jne .Lgui_display_reset
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_display_digits - multiboot_header)
    incl %ecx
    jmp .Lgui_display_store_stage
.Lgui_display_prefix:
    movl $1, %ecx
    jmp .Lgui_display_store_stage
.Lgui_display_reset:
    xorl %ecx, %ecx
.Lgui_display_store_stage:
    movb %cl, BOOT_LOAD_ADDRESS + (boot_gui_display_stage - multiboot_header)
.Lgui_display_no_change:
    xorl %eax, %eax
    ret

.Lgui_display_apply:
    pushl %esi
    pushl %edi
    movzwl %ax, %edi
    shrl $16, %eax
    movl %eax, %esi
    call .Lgui_mode_supported
    testl %eax, %eax
    jz .Lgui_display_done
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
    movl %esi, BOOT_LOAD_ADDRESS + (boot_gui_display_host_width - multiboot_header)
    movl %edi, BOOT_LOAD_ADDRESS + (boot_gui_display_host_height - multiboot_header)
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_display_auto - multiboot_header)
    je .Lgui_display_apply_done
    call .Lgui_fit_auto_mode
.endif
    call .Lgui_change_mode
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_repaint - multiboot_header), %eax
    jmp .Lgui_display_done
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
.Lgui_display_apply_done:
    xorl %eax, %eax
.endif
.Lgui_display_done:
    popl %edi
    popl %esi
    ret
.endif

# ESI/EDI hold a supported requested mode. Return whether it was applied.
# If reprogramming cleared the old display, arrange to repaint after restoration.
.Lgui_change_mode:
    cmpl $0, GUI_REAL_FRAMEBUFFER
    je .Lgui_mode_failed
    cmpl GUI_REAL_WIDTH, %esi
    jne .Lgui_display_candidate
    cmpl GUI_REAL_HEIGHT, %edi
    je .Lgui_display_unchanged
.Lgui_display_candidate:
    call .Lgui_program_mode
    testl %eax, %eax
    jnz .Lgui_display_applied

    # Programming an unsupported mode may clear VRAM. Restore the last mode
    # and request a full repaint even if its dimensions did not change.
    movl GUI_REAL_WIDTH, %esi
    movl GUI_REAL_HEIGHT, %edi
    call .Lgui_program_mode
    testl %eax, %eax
    jnz .Lgui_display_restored
    movl $GUI_WIDTH, %esi
    movl $GUI_HEIGHT, %edi
    call .Lgui_program_mode
    testl %eax, %eax
    jnz .Lgui_display_restored
    movl $0, GUI_REAL_FRAMEBUFFER
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_display_repaint - multiboot_header)
.ifdef ARCTICC_BOOT_ZOOM
    movl $100, GUI_ZOOM_PERCENT
    call .Lgui_zoom_release
.endif
    ret

.Lgui_display_restored:
    call .Lgui_display_commit
    xorl %eax, %eax
    ret
.Lgui_display_applied:
    call .Lgui_display_commit
.Lgui_display_unchanged:
    movl $1, %eax
    ret
.Lgui_display_commit:
    # Keep the pointer at the same relative position in the physical mode.
    movl GUI_REAL_MOUSE_X, %eax
    mull %esi
    divl GUI_REAL_WIDTH
    movl %eax, GUI_REAL_MOUSE_X
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)
    movl GUI_REAL_MOUSE_Y, %eax
    mull %edi
    divl GUI_REAL_HEIGHT
    movl %eax, GUI_REAL_MOUSE_Y
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)
.ifdef ARCTICC_BOOT_ZOOM
    pushl %ebx
    movl GUI_ZOOM_PERCENT, %ebx
    movl $100, GUI_ZOOM_PERCENT
    # The hardware mode has already changed. Discard its old surface;
    # never try to restore the previous cursor into the new VRAM geometry.
    call .Lgui_zoom_release
.endif
    call .Lgui_store_geometry
.ifdef ARCTICC_BOOT_ZOOM
    movl %ebx, %eax
    call boot_gui_zoom_apply
    popl %ebx
.endif
    movl $1, BOOT_LOAD_ADDRESS + (boot_gui_display_repaint - multiboot_header)
    ret

# EAX is an untagged percentage. Return 1 only when the requested size is
# active. On allocation failure retain the complete previous viewport.
boot_gui_zoom_apply:
    cmpl $0, GUI_REAL_FRAMEBUFFER
    je .Lgui_zoom_invalid
    cmpl GUI_ZOOM_PERCENT, %eax
    je .Lgui_zoom_satisfied
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, %eax
    je .Lgui_zoom_select
    cmpl $85, %eax
    je .Lgui_zoom_select
    cmpl $75, %eax
    jne .Lgui_zoom_invalid
.Lgui_zoom_select:
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ebp
    movl %eax, %ebx
    cmpl $100, %ebx
    je .Lgui_zoom_reset

    # Give the logical scene enough pixels to cover the real framebuffer.
    movl GUI_REAL_WIDTH, %eax
    imull $100, %eax
    leal -1(%eax,%ebx), %eax
    xorl %edx, %edx
    divl %ebx
    movl %eax, %esi
    movl GUI_REAL_HEIGHT, %eax
    imull $100, %eax
    leal -1(%eax,%ebx), %eax
    xorl %edx, %edx
    divl %ebx
    movl %eax, %edi
    imull %esi, %eax
    leal (,%eax,4), %ebp
    cmpl GUI_ZOOM_CAPACITY, %ebp
    jbe .Lgui_zoom_reuse
    movl %ebp, %eax
    call boot_scratch_take
    testl %eax, %eax
    jz .Lgui_zoom_failed
    pushl %eax
    call boot_gui_cursor_restore
    call .Lgui_zoom_release
    popl %eax
    movl %eax, GUI_ZOOM_SURFACE
    movl %ebp, GUI_ZOOM_CAPACITY
    jmp .Lgui_zoom_commit
.Lgui_zoom_reuse:
    call boot_gui_cursor_restore
.Lgui_zoom_commit:
    movl GUI_ZOOM_SURFACE, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    leal (,%esi,4), %eax
    call .Lgui_store_logical
    pushl GUI_REAL_PITCH
    pushl GUI_REAL_HEIGHT
    pushl GUI_REAL_WIDTH
    pushl GUI_REAL_FRAMEBUFFER
    pushl %edi
    pushl %esi
    pushl GUI_ZOOM_SURFACE
    call boot_zoom_configure
    addl $28, %esp
    movl $1, GUI_ZOOM_NEEDS_SCENE
    jmp .Lgui_zoom_remap
.Lgui_zoom_reset:
    call boot_gui_cursor_restore
    call .Lgui_zoom_release
    movl $0, GUI_ZOOM_NEEDS_SCENE
    movl GUI_REAL_WIDTH, %esi
    movl GUI_REAL_HEIGHT, %edi
    call .Lgui_store_geometry
.Lgui_zoom_remap:
    movl %ebx, GUI_ZOOM_PERCENT
    # Map the same physical mouse position onto the new logical scene.
    movl GUI_REAL_MOUSE_X, %eax
    mull %esi
    movl %esi, %ecx
    shrl $1, %ecx
    addl %ecx, %eax
    divl GUI_REAL_WIDTH
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)
    movl GUI_REAL_MOUSE_Y, %eax
    mull %edi
    movl %edi, %ecx
    shrl $1, %ecx
    addl %ecx, %eax
    divl GUI_REAL_HEIGHT
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)
    movl $1, BOOT_LOAD_ADDRESS + (boot_gui_display_repaint - multiboot_header)
    movl $1, %eax
    jmp .Lgui_zoom_result
.Lgui_zoom_failed:
    xorl %eax, %eax
.Lgui_zoom_result:
    popl %ebp
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lgui_zoom_release:
    movl GUI_ZOOM_SURFACE, %eax
    testl %eax, %eax
    jz .Lgui_zoom_release_done
    movl $0, GUI_ZOOM_SURFACE
    movl $0, GUI_ZOOM_CAPACITY
    jmp boot_scratch_release
.Lgui_zoom_release_done:
    ret
.endif
.Lgui_zoom_invalid:
    xorl %eax, %eax
    ret
.Lgui_zoom_satisfied:
    movl $1, %eax
    ret

boot_gui_present:
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    je .Lgui_present_done
    movl $0, GUI_ZOOM_NEEDS_SCENE
    pushl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header)
    pushl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header)
    pushl $0
    pushl $0
    call boot_zoom_present
    addl $16, %esp
.Lgui_present_done:
.endif
    ret

boot_gui_zoom_draw_cursor:
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    je .Lgui_zoom_draw_standard
    # A full scene must be painted before we present pixels from a new buffer.
    cmpl $0, GUI_ZOOM_NEEDS_SCENE
    jne .Lgui_zoom_draw_pending
    pushl GUI_REAL_MOUSE_Y
    pushl GUI_REAL_MOUSE_X
    call boot_zoom_cursor_draw
    addl $8, %esp
.Lgui_zoom_draw_pending:
    movl $1, %eax
    ret
.Lgui_zoom_draw_standard:
.endif
    xorl %eax, %eax
    ret

.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
boot_display_width:
    movl GUI_REAL_WIDTH, %eax
    jmp .Lgui_display_dimension
boot_display_height:
    movl GUI_REAL_HEIGHT, %eax
.Lgui_display_dimension:
    xorl %ecx, %ecx
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    cmovel %ecx, %eax
    movl $BOOT_INT, %edx
    ret

boot_display_zoom:
    movl GUI_ZOOM_PERCENT, %eax
    jmp .Lgui_display_dimension

boot_display_set_zoom:
    cmpl $BOOT_INT, 4(%esp)
    jne .Lgui_display_false
    movl 8(%esp), %eax
    call boot_gui_zoom_apply
    testl %eax, %eax
    jz .Lgui_display_false
.ifdef ARCTICC_BOOT_ZOOM
    call boot_gui_zoom_save_preference
.endif
    jmp .Lgui_display_true

boot_display_available:
    xorl %eax, %eax
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    setne %al
    jmp .Lgui_display_bool

boot_display_is_automatic:
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    xorl %eax, %eax
.else
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_auto - multiboot_header), %eax
.endif
    jmp .Lgui_display_bool

boot_display_set_automatic:
    cmpl $BOOT_BOOL, 4(%esp)
    jne .Lgui_display_false
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    cmpl $0, 8(%esp)
    je .Lgui_display_true
    jmp .Lgui_display_false
.endif
    movl 8(%esp), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_display_auto - multiboot_header)
    testl %eax, %eax
    jz .Lgui_display_true
    jmp .Lgui_refresh_auto_mode

boot_display_set_mode:
    cmpl $BOOT_INT, 4(%esp)
    jne .Lgui_display_false
    cmpl $BOOT_INT, 12(%esp)
    jne .Lgui_display_false
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_display_false
    movl GUI_REAL_WIDTH, %eax
    cmpl 8(%esp), %eax
    jne .Lgui_display_false
    movl GUI_REAL_HEIGHT, %eax
    cmpl 16(%esp), %eax
    je .Lgui_display_true
    jmp .Lgui_display_false
.endif
    pushl %esi
    pushl %edi
    movl 16(%esp), %esi
    movl 24(%esp), %edi
.ifdef ARCTICC_BOOT_INPUT_ACK
    cmpl $GUI_WIDTH, %esi
    jne .Lgui_set_mode_failed
    cmpl $GUI_HEIGHT, %edi
    jne .Lgui_set_mode_failed
.endif
    call .Lgui_mode_dimensions
    testl %eax, %eax
    jz .Lgui_set_mode_done
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    jne .Lgui_set_mode_live
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_display_probed - multiboot_header)
    jne .Lgui_set_mode_failed
    jmp .Lgui_set_mode_save
.Lgui_set_mode_live:
    call .Lgui_mode_supported
    testl %eax, %eax
    jz .Lgui_set_mode_done
    call .Lgui_change_mode
    testl %eax, %eax
    jz .Lgui_set_mode_done
.Lgui_set_mode_save:
    movl %esi, BOOT_LOAD_ADDRESS + (boot_gui_display_fixed_width - multiboot_header)
    movl %edi, BOOT_LOAD_ADDRESS + (boot_gui_display_fixed_height - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_display_auto - multiboot_header)
    jmp .Lgui_set_mode_done
.Lgui_set_mode_failed:
    xorl %eax, %eax
.Lgui_set_mode_done:
    popl %edi
    popl %esi
    jmp .Lgui_display_bool

boot_display_set_limits:
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    jmp .Lgui_display_false
.endif
    cmpl $BOOT_INT, 4(%esp)
    jne .Lgui_display_false
    cmpl $BOOT_INT, 12(%esp)
    jne .Lgui_display_false
    movl 8(%esp), %eax
    movl 16(%esp), %ecx
    cmpl $GUI_WIDTH, %eax
    jb .Lgui_display_false
    cmpl $GUI_MAX_WIDTH, %eax
    ja .Lgui_display_false
    cmpl $GUI_HEIGHT, %ecx
    jb .Lgui_display_false
    cmpl $GUI_MAX_HEIGHT, %ecx
    ja .Lgui_display_false
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_display_max_width - multiboot_header)
    movl %ecx, BOOT_LOAD_ADDRESS + (boot_gui_display_max_height - multiboot_header)
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_display_auto - multiboot_header)
    je .Lgui_display_true

.Lgui_refresh_auto_mode:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_display_true
    pushl %esi
    pushl %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_host_width - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_host_height - multiboot_header), %edi
    call .Lgui_fit_auto_mode
    call .Lgui_change_mode
    popl %edi
    popl %esi
.Lgui_display_true:
    movl $1, %eax
    jmp .Lgui_display_bool
.Lgui_display_false:
    xorl %eax, %eax
.Lgui_display_bool:
    movl $BOOT_BOOL, %edx
    ret

# Fit ESI/EDI into the configured automatic size without stretching the image.
# If its aspect cannot fit the minimum viewport, use the reference mode.
.Lgui_fit_auto_mode:
.ifdef ARCTICC_BOOT_INPUT_ACK
    movl $GUI_WIDTH, %esi
    movl $GUI_HEIGHT, %edi
.else
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_max_width - multiboot_header), %ecx
    cmpl %ecx, %esi
    ja .Lgui_fit_needed
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_display_max_height - multiboot_header), %edi
    jbe .Lgui_fit_done
.Lgui_fit_needed:
    movl %edi, %eax
    imull %ecx, %eax
    movl %esi, %edx
    imull BOOT_LOAD_ADDRESS + (boot_gui_display_max_height - multiboot_header), %edx
    cmpl %edx, %eax
    ja .Lgui_fit_height
    xorl %edx, %edx
    divl %esi
    movl %eax, %edi
    movl %ecx, %esi
    jmp .Lgui_fit_align
.Lgui_fit_height:
    movl %edx, %eax
    xorl %edx, %edx
    divl %edi
    movl %eax, %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_display_max_height - multiboot_header), %edi
.Lgui_fit_align:
    andl $-8, %esi
    cmpl $GUI_WIDTH, %esi
    jb .Lgui_fit_reference
    cmpl $GUI_HEIGHT, %edi
    jae .Lgui_fit_done
.Lgui_fit_reference:
    movl $GUI_WIDTH, %esi
    movl $GUI_HEIGHT, %edi
.Lgui_fit_done:
.endif
    ret
.endif

.Lgui_dispi_read:
    movw $GUI_DISPI_INDEX, %dx
    movw %cx, %ax
    outw %ax, %dx
    movw $GUI_DISPI_DATA, %dx
    inw %dx, %ax
    ret

.Lgui_dispi_write:
    movw $GUI_DISPI_INDEX, %dx
    xchgw %ax, %cx
    outw %ax, %dx
    xchgw %ax, %cx
    movw $GUI_DISPI_DATA, %dx
    outw %ax, %dx
    ret

# Configure the controller for polling and translate keyboard set 2 into set 1.
# Inhibit both ports while draining the controller and updating its command byte.
.Lgui_input_init:
    movb $0xad, %al
    call .Lgui_i8042_command
    jc .Lgui_input_init_failed
    movb $0xa7, %al
    call .Lgui_i8042_command
    jc .Lgui_input_init_failed

    movl $GUI_I8042_TRIES, %ecx
.Lgui_input_flush:
    inb $GUI_I8042_COMMAND, %al
    testb $GUI_I8042_OUTPUT_READY, %al
    jz .Lgui_input_config
    inb $GUI_I8042_DATA, %al
    decl %ecx
    jnz .Lgui_input_flush
    jmp .Lgui_input_init_failed

.Lgui_input_config:
    movb $0x20, %al
    call .Lgui_i8042_command
    jc .Lgui_input_init_failed
    movb $GUI_I8042_OUTPUT_READY, %dl
    call .Lgui_i8042_read
    jc .Lgui_input_init_failed
    andb $0xfc, %al
    orb $0x40, %al
    movb %al, %bl
    movb $0x60, %al
    call .Lgui_i8042_command
    jc .Lgui_input_init_failed
    call .Lgui_i8042_write_ready
    jc .Lgui_input_init_failed
    movb %bl, %al
    outb %al, $GUI_I8042_DATA

    movb $0xae, %al
    call .Lgui_i8042_command
    jc .Lgui_input_init_failed
    movb $0xf5, %al
    call .Lgui_keyboard_command
    jc .Lgui_input_init_failed
    movb $0xf0, %al
    call .Lgui_keyboard_command
    jc .Lgui_input_init_failed
    movb $2, %al
    call .Lgui_keyboard_command
    jc .Lgui_input_init_failed

    # Reset the mouse into its three-byte packet mode before enabling reporting.
    movb $0xa8, %al
    call .Lgui_i8042_command
    jc .Lgui_input_init_failed
    movb $0xff, %al
    call .Lgui_mouse_command
    jc .Lgui_input_init_failed
    call .Lgui_mouse_read
    jc .Lgui_input_init_failed
    cmpb $0xaa, %al
    jne .Lgui_input_init_failed
    call .Lgui_mouse_read
    jc .Lgui_input_init_failed
    testb %al, %al
    jnz .Lgui_input_init_failed

    movb $0xf4, %al
    call .Lgui_mouse_command
    jc .Lgui_input_init_failed
    movb $0xf4, %al
    call .Lgui_keyboard_command
    jc .Lgui_input_init_failed
    movl $1, %eax
    ret
.Lgui_input_init_failed:
    xorl %eax, %eax
    ret

# Host commands and reply reads return carry set on a timeout or a missing ACK.
.Lgui_keyboard_command:
    movb $GUI_I8042_OUTPUT_READY, %dl
    jmp .Lgui_device_command
.Lgui_mouse_command:
    pushl %eax
    movb $0xd4, %al
    call .Lgui_i8042_command
    popl %eax
    jc .Lgui_device_command_failed
    movb $GUI_I8042_AUX_READY, %dl
.Lgui_device_command:
    call .Lgui_i8042_write_ready
    jc .Lgui_device_command_failed
    outb %al, $GUI_I8042_DATA
    call .Lgui_i8042_read
    jc .Lgui_device_command_failed
    cmpb $0xfa, %al
    jne .Lgui_device_command_failed
    clc
    ret
.Lgui_device_command_failed:
    stc
    ret

.Lgui_i8042_command:
    call .Lgui_i8042_write_ready
    jc .Lgui_i8042_command_done
    outb %al, $GUI_I8042_COMMAND
.Lgui_i8042_command_done:
    ret

.Lgui_i8042_write_ready:
    pushl %eax
    movl $GUI_I8042_TRIES, %ecx
.Lgui_i8042_wait_input:
    inb $GUI_I8042_COMMAND, %al
    testb $GUI_I8042_INPUT_BUSY, %al
    jz .Lgui_i8042_can_write
    pause
    decl %ecx
    jnz .Lgui_i8042_wait_input
    popl %eax
    stc
    ret
.Lgui_i8042_can_write:
    popl %eax
    clc
    ret

.Lgui_mouse_read:
    movb $GUI_I8042_AUX_READY, %dl
.Lgui_i8042_read:
    movl $GUI_I8042_TRIES, %ecx
.Lgui_i8042_wait_output:
    inb $GUI_I8042_COMMAND, %al
    testb $GUI_I8042_OUTPUT_READY, %al
    jz .Lgui_i8042_no_output
    andb $GUI_I8042_AUX_READY, %al
    cmpb %dl, %al
    inb $GUI_I8042_DATA, %al
    je .Lgui_i8042_received
.Lgui_i8042_no_output:
    pause
    decl %ecx
    jnz .Lgui_i8042_wait_output
    stc
    ret
.Lgui_i8042_received:
    clc
    ret

# Consume one controller byte. EAX is 0 for no event, 1 for pointer movement,
# 2 for a left press or 3 for a keystroke returned in EDX. Navigation uses
# private key codes above Unicode so it stays distinct from ordinary text.
# 5 is a right press. Browser previews also return 4 and 6 for left and
# right release respectively, with motion in EDX.
boot_gui_poll:
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_pending_right_button - multiboot_header), %eax
    testl %eax, %eax
    jz .Lgui_poll_deferred
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_pending_right_button - multiboot_header)
    xorl %edx, %edx
    ret
.Lgui_poll_deferred:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_deferred_key - multiboot_header)
    je .Lgui_poll_controller
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_deferred_key - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_deferred_value - multiboot_header), %edx
    movl $3, %eax
    ret
.Lgui_poll_controller:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_input_available - multiboot_header)
    je .Lgui_poll_none
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_packet_index - multiboot_header)
    je .Lgui_poll_read_status
    # The 100 Hz timer wraps to zero after 0x7fffffff.
    movl BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header), %ecx
    subl BOOT_LOAD_ADDRESS + (boot_gui_packet_last_tick - multiboot_header), %ecx
    andl $0x7fffffff, %ecx
    cmpl $GUI_MOUSE_PACKET_TIMEOUT_TICKS, %ecx
    jb .Lgui_poll_read_status
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_packet_index - multiboot_header)
.Lgui_poll_read_status:
    inb $GUI_I8042_COMMAND, %al
    testb $GUI_I8042_OUTPUT_READY, %al
    jz .Lgui_poll_none
    movb %al, %ah
    inb $GUI_I8042_DATA, %al
    testb $GUI_I8042_DATA_ERROR, %ah
    jnz .Lgui_poll_bad_byte
    testb $GUI_I8042_AUX_DATA, %ah
    jz .Lgui_poll_keyboard

    movzbl BOOT_LOAD_ADDRESS + (boot_gui_packet_index - multiboot_header), %ecx
    testl %ecx, %ecx
    jnz .Lgui_poll_record_byte
    testb $8, %al
    jz .Lgui_poll_none
.Lgui_poll_record_byte:
    movb %al, BOOT_LOAD_ADDRESS + (boot_gui_packet - multiboot_header)(%ecx)
    incl %ecx
    cmpb $3, %cl
    je .Lgui_poll_packet
    movb %cl, BOOT_LOAD_ADDRESS + (boot_gui_packet_index - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header), %ecx
    movl %ecx, BOOT_LOAD_ADDRESS + (boot_gui_packet_last_tick - multiboot_header)
.Lgui_poll_none:
    xorl %eax, %eax
    ret

.Lgui_poll_bad_byte:
    testb $GUI_I8042_AUX_DATA, %ah
    jz .Lgui_poll_bad_keyboard
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_packet_index - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_poll_bad_keyboard:
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_key_skip - multiboot_header)
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_key_e0 - multiboot_header)
    # A corrupted release could otherwise leave a modifier held.
    andb $GUI_KEY_CAPS_LOCK, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jmp .Lgui_poll_none

.Lgui_poll_packet:
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_packet_index - multiboot_header)
    pushl %ebx
    pushl %esi
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_packet - multiboot_header), %ecx
    xorl %ebx, %ebx

    testb $0x40, %cl
    jnz .Lgui_poll_y
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_packet + 1 - multiboot_header), %eax
    testb $0x10, %cl
    jz .Lgui_poll_x_add
    subl $256, %eax
.Lgui_poll_x_add:
    movl GUI_REAL_MOUSE_X, %edx
    addl %edx, %eax
    xorl %esi, %esi
    testl %eax, %eax
    cmovll %esi, %eax
    movl GUI_REAL_WIDTH, %esi
    decl %esi
    cmpl %esi, %eax
    cmovgl %esi, %eax
    cmpl %edx, %eax
    setne %bl
    movl %eax, GUI_REAL_MOUSE_X
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    je .Lgui_poll_x_mapped
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %esi
    mull %esi
    shrl $1, %esi
    addl %esi, %eax
    divl GUI_REAL_WIDTH
.Lgui_poll_x_mapped:
.endif
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)

.Lgui_poll_y:
    testb $0x80, %cl
    jnz .Lgui_poll_buttons
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_packet + 2 - multiboot_header), %eax
    testb $0x20, %cl
    jz .Lgui_poll_y_subtract
    subl $256, %eax
.Lgui_poll_y_subtract:
    movl GUI_REAL_MOUSE_Y, %edx
    subl %eax, %edx
    xorl %esi, %esi
    testl %edx, %edx
    cmovll %esi, %edx
    movl GUI_REAL_HEIGHT, %esi
    decl %esi
    cmpl %esi, %edx
    cmovgl %esi, %edx
    cmpl GUI_REAL_MOUSE_Y, %edx
    setne %al
    orb %al, %bl
    movl %edx, GUI_REAL_MOUSE_Y
    movl %edx, %eax
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    je .Lgui_poll_y_mapped
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %esi
    mull %esi
    shrl $1, %esi
    addl %esi, %eax
    divl GUI_REAL_HEIGHT
.Lgui_poll_y_mapped:
.endif
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)

.Lgui_poll_buttons:
    andb $3, %cl
    movb BOOT_LOAD_ADDRESS + (boot_gui_buttons_down - multiboot_header), %al
    movb %cl, BOOT_LOAD_ADDRESS + (boot_gui_buttons_down - multiboot_header)
    xorb %cl, %al
    movzbl %bl, %edx

    # One PS/2 report can carry both edges. Queue the right event when a
    # left event also needs to be delivered from the same packet.
    testb $2, %al
    jz .Lgui_poll_left_button
    testb $2, %cl
    jz .Lgui_poll_right_release
    movb $5, %bh
    jmp .Lgui_poll_left_button
.Lgui_poll_right_release:
.ifdef ARCTICC_BOOT_INPUT_ACK
    movb $6, %bh
.endif
.Lgui_poll_left_button:
    testb $1, %al
    jz .Lgui_poll_right_button
    testb $1, %cl
    jz .Lgui_poll_left_release
    movb $2, %bl
    jmp .Lgui_poll_queue_right
.Lgui_poll_left_release:
.ifdef ARCTICC_BOOT_INPUT_ACK
    movb $4, %bl
.else
    jmp .Lgui_poll_right_button
.endif
.Lgui_poll_queue_right:
    movb %bh, BOOT_LOAD_ADDRESS + (boot_gui_pending_right_button - multiboot_header)
    jmp .Lgui_poll_event
.Lgui_poll_right_button:
    testb %bh, %bh
    jz .Lgui_poll_event
    movb %bh, %bl
.Lgui_poll_event:
    movzbl %bl, %eax
    popl %esi
    popl %ebx
    ret

.Lgui_poll_keyboard:
    # Ignore the tail of Pause, and treat other extended codes separately.
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_key_skip - multiboot_header)
    je .Lgui_key_check_extended
    decb BOOT_LOAD_ADDRESS + (boot_gui_key_skip - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_key_check_extended:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_key_e0 - multiboot_header)
    jne .Lgui_key_read_extended
.Lgui_key_prefix:
    cmpb $0xe0, %al
    je .Lgui_key_extended
    cmpb $0xe1, %al
    je .Lgui_key_pause

    movzbl %al, %ecx
    andl $0x7f, %ecx
    cmpl $0x2a, %ecx
    je .Lgui_key_shift_left
    cmpl $0x36, %ecx
    je .Lgui_key_shift_right
    cmpl $0x1d, %ecx
    je .Lgui_key_ctrl_left
    cmpl $0x3a, %ecx
    je .Lgui_key_caps
    testb $0x80, %al
    jnz .Lgui_poll_none
.ifdef ARCTICC_BOOT_EXPLORER
    cmpl $0x3c, %ecx                 # F2
    je .Lgui_key_editor_function
    cmpl $0x44, %ecx                 # F10
    je .Lgui_key_editor_function
.endif
.ifdef ARCTICC_BOOT_GUI_CONTROL_KEYS
    cmpl $0x3d, %ecx                 # F3
    je .Lgui_key_editor_function
    cmpl $0x3f, %ecx                 # F5
    je .Lgui_key_editor_function
.endif
.ifdef ARCTICC_BOOT_NOTEPAD
    cmpl $0x3e, %ecx                 # F4
    je .Lgui_key_editor_function
    cmpl $0x41, %ecx                 # F7
    je .Lgui_key_editor_function
.endif
.ifdef ARCTICC_BOOT_KEYBOARD_SL
    cmpl $0x56, %ecx
.else
    cmpl $0x39, %ecx
.endif
    ja .Lgui_poll_none

    movzbl BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header), %eax
    testb $GUI_KEY_CTRL, %al
    jz .Lgui_key_non_control
    testb $GUI_KEY_ALT_GR, %al
    jnz .Lgui_key_non_control
    cmpl $0x2e, %ecx
    jne .Lgui_key_other_control
    movl $3, %edx                    # Ctrl+C; no printable editor input.
    jmp .Lgui_key_publish
.Lgui_key_other_control:
.ifdef ARCTICC_BOOT_TERMINAL
    cmpl $0x26, %ecx
    jne .Lgui_key_not_clear_terminal
    movl $12, %edx                    # Ctrl+L; clear the terminal transcript.
    jmp .Lgui_key_publish
.Lgui_key_not_clear_terminal:
.endif
.ifdef ARCTICC_BOOT_GUI_CONTROL_KEYS
    cmpl $0x0e, %ecx                 # Preserve Ctrl+Backspace for document editing.
    jne .Lgui_key_control_printable
    movl $0x120008, %edx
    jmp .Lgui_key_publish
.Lgui_key_control_printable:
.ifdef ARCTICC_BOOT_KEYBOARD_SL
    movzwl BOOT_LOAD_ADDRESS + (boot_gui_key_plain - multiboot_header)(,%ecx,2), %edx
.else
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_key_plain - multiboot_header)(%ecx), %edx
.endif
.ifdef ARCTICC_BOOT_EXPLORER
    cmpl $9, %edx                   # Ctrl+Tab and Ctrl+Shift+Tab.
    je .Lgui_key_tag_control
.endif
    cmpl $32, %edx
    jb .Lgui_poll_none
    cmpl $126, %edx
    ja .Lgui_poll_none
.Lgui_key_tag_control:
    orl $0x120000, %edx
    testb $GUI_KEY_SHIFT, %al
    jz .Lgui_key_publish
    orl $0x100, %edx
    jmp .Lgui_key_publish
.else
    jmp .Lgui_poll_none
.endif
.ifdef ARCTICC_BOOT_GUI_CONTROL_KEYS
.Lgui_key_editor_function:
    leal 0x130000(%ecx), %edx
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header), %eax
    testb $GUI_KEY_CTRL, %al
    jz .Lgui_key_editor_function_shift
    orl $0x200, %edx
.Lgui_key_editor_function_shift:
    testb $GUI_KEY_SHIFT, %al
    jz .Lgui_key_publish
    orl $0x100, %edx
    jmp .Lgui_key_publish
.endif
.Lgui_key_non_control:
.ifdef ARCTICC_BOOT_KEYBOARD_SL
    testb $GUI_KEY_ALT_GR, %al
    jnz .Lgui_key_sl_alt_gr
.endif
    testb $GUI_KEY_SHIFT, %al
    jnz .Lgui_key_shifted
.ifdef ARCTICC_BOOT_KEYBOARD_SL
    movzwl BOOT_LOAD_ADDRESS + (boot_gui_key_plain - multiboot_header)(,%ecx,2), %edx
.else
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_key_plain - multiboot_header)(%ecx), %edx
.endif
    jmp .Lgui_key_case
.Lgui_key_shifted:
.ifdef ARCTICC_BOOT_KEYBOARD_SL
    movzwl BOOT_LOAD_ADDRESS + (boot_gui_key_upper - multiboot_header)(,%ecx,2), %edx
.else
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_key_upper - multiboot_header)(%ecx), %edx
.endif
.Lgui_key_case:
    testl %edx, %edx
    jz .Lgui_poll_none
    testb $GUI_KEY_CAPS_LOCK, %al
    jz .Lgui_key_event
    movl %edx, %ecx
    orl $0x20, %ecx
    subl $97, %ecx
    cmpl $25, %ecx
.ifdef ARCTICC_BOOT_KEYBOARD_SL
    ja .Lgui_key_sl_caps
.else
    ja .Lgui_key_event
.endif
    xorb $0x20, %dl
.Lgui_key_event:
.ifndef ARCTICC_BOOT_KEYBOARD_SL
    testb $GUI_KEY_ALT_GR, %al
    jz .Lgui_key_publish
    # AltGr with C, S or Z selects the Slovenian letters. Keep Shift/Caps case.
    movl %edx, %ecx
    andl $0x20, %ecx
    orl $0x20, %edx
    cmpl $0x63, %edx
    je .Lgui_key_caron_c
    cmpl $0x73, %edx
    je .Lgui_key_caron_s
    cmpl $0x7a, %edx
    jne .Lgui_poll_none
    movl $0x017d, %edx
    jmp .Lgui_key_caron_case
.Lgui_key_caron_c:
    movl $0x010c, %edx
    jmp .Lgui_key_caron_case
.Lgui_key_caron_s:
    movl $0x0160, %edx
.Lgui_key_caron_case:
    shrl $5, %ecx
    addl %ecx, %edx
.endif
.Lgui_key_publish:
    movl $3, %eax
    ret

.ifdef ARCTICC_BOOT_KEYBOARD_SL
.Lgui_key_sl_caps:
    # Č, Š and Ž are the only non-ASCII table entries. Their lowercase
    # code points immediately follow the uppercase code points.
    cmpl $126, %edx
    jbe .Lgui_key_publish
    testb $GUI_KEY_SHIFT, %al
    jnz .Lgui_key_sl_lowercase
    decl %edx
    jmp .Lgui_key_publish
.Lgui_key_sl_lowercase:
    incl %edx
    jmp .Lgui_key_publish
.Lgui_key_sl_alt_gr:
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_key_alt_gr - multiboot_header)(%ecx), %edx
    testl %edx, %edx
    jz .Lgui_poll_none
    jmp .Lgui_key_publish
.endif

.Lgui_key_extended:
    movb $1, BOOT_LOAD_ADDRESS + (boot_gui_key_e0 - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_key_read_extended:
    movb $0, BOOT_LOAD_ADDRESS + (boot_gui_key_e0 - multiboot_header)
    movzbl %al, %ecx
    andl $0x7f, %ecx
    cmpl $0x1d, %ecx
    je .Lgui_key_ctrl_right
    cmpl $0x38, %ecx
    jne .Lgui_key_extended_make
    movb $GUI_KEY_ALT_GR, %dl
    jmp .Lgui_key_modifier_update
.Lgui_key_extended_make:
    testb $0x80, %al
    jnz .Lgui_poll_none
    cmpl $0x1c, %ecx
    je .Lgui_key_extended_enter
    cmpl $0x47, %ecx
    je .Lgui_key_navigation
    cmpl $0x48, %ecx
    je .Lgui_key_navigation
    cmpl $0x49, %ecx
    je .Lgui_key_navigation
    cmpl $0x4b, %ecx
    je .Lgui_key_navigation
    cmpl $0x4d, %ecx
    je .Lgui_key_navigation
    cmpl $0x4f, %ecx
    je .Lgui_key_navigation
    cmpl $0x50, %ecx
    je .Lgui_key_navigation
    cmpl $0x51, %ecx
    je .Lgui_key_navigation
    cmpl $0x53, %ecx
    jne .Lgui_poll_none
.Lgui_key_navigation:
    leal 0x110000(%ecx), %edx
    jmp .Lgui_key_publish
.Lgui_key_extended_enter:
    movl $10, %edx
    jmp .Lgui_key_publish
.Lgui_key_pause:
    movb $5, BOOT_LOAD_ADDRESS + (boot_gui_key_skip - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_key_shift_left:
    movb $GUI_KEY_SHIFT_LEFT, %dl
    jmp .Lgui_key_modifier_update
.Lgui_key_shift_right:
    movb $GUI_KEY_SHIFT_RIGHT, %dl
    jmp .Lgui_key_modifier_update
.Lgui_key_ctrl_left:
    movb $GUI_KEY_CTRL_LEFT, %dl
    jmp .Lgui_key_modifier_update
.Lgui_key_ctrl_right:
    movb $GUI_KEY_CTRL_RIGHT, %dl
.Lgui_key_modifier_update:
    testb $0x80, %al
    jnz .Lgui_key_modifier_release
    orb %dl, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_key_modifier_release:
    notb %dl
    andb %dl, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_key_caps:
    testb $0x80, %al
    jnz .Lgui_key_caps_release
    testb $GUI_KEY_CAPS_HELD, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jnz .Lgui_poll_none
    orb $GUI_KEY_CAPS_HELD, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    xorb $GUI_KEY_CAPS_LOCK, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jmp .Lgui_poll_none
.Lgui_key_caps_release:
    andb $~GUI_KEY_CAPS_HELD, BOOT_LOAD_ADDRESS + (boot_gui_key_modifiers - multiboot_header)
    jmp .Lgui_poll_none

# Between batch statements, look only at queued keyboard controller bytes.
# Leave pointer packets for the normal event loop and defer the first ordinary
# key event so input and hosted acknowledgments remain in order.
boot_gui_poll_batch_keyboard:
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_input_available - multiboot_header)
    je .Lgui_batch_key_none
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_deferred_key - multiboot_header)
    jne .Lgui_batch_key_none
    pushl %ebx
    movl $8, %ebx
.Lgui_batch_key_scan:
    inb $GUI_I8042_COMMAND, %al
    andb $(GUI_I8042_OUTPUT_READY | GUI_I8042_AUX_DATA), %al
    cmpb $GUI_I8042_OUTPUT_READY, %al
    jne .Lgui_batch_key_stop
    call .Lgui_poll_controller
    cmpl $3, %eax
    je .Lgui_batch_key_event
    decl %ebx
    jnz .Lgui_batch_key_scan
.Lgui_batch_key_stop:
    popl %ebx
.Lgui_batch_key_none:
    xorl %eax, %eax
    ret
.Lgui_batch_key_event:
    cmpl $3, %edx
    je .Lgui_batch_key_break
    movl %edx, BOOT_LOAD_ADDRESS + (boot_gui_deferred_value - multiboot_header)
    movb $1, BOOT_LOAD_ADDRESS + (boot_gui_deferred_key - multiboot_header)
    jmp .Lgui_batch_key_stop
.Lgui_batch_key_break:
    movl $1, %eax
    popl %ebx
    ret

# C ABI. During a synchronous Wi-Fi operation only, keep physical input
# decoding and cursor drawing alive without delivering new keystrokes or clicks.
boot_gui_wifi_service:
    cld
    cmpb $0, BOOT_LOAD_ADDRESS + (boot_gui_input_available - multiboot_header)
    je .Lgui_wifi_service_done
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_wifi_service_done
    pushl %ebx
    pushl BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)
    pushl BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)
    movzbl BOOT_LOAD_ADDRESS + (boot_gui_pending_right_button - multiboot_header), %eax
    pushl %eax
    movl $GUI_WIFI_INPUT_BATCH, %ebx
.Lgui_wifi_service_poll:
    inb $GUI_I8042_COMMAND, %al
    testb $GUI_I8042_OUTPUT_READY, %al
    jz .Lgui_wifi_service_draw
    call .Lgui_poll_controller
    decl %ebx
    jnz .Lgui_wifi_service_poll
.Lgui_wifi_service_draw:
    popl %eax
    movb %al, BOOT_LOAD_ADDRESS + (boot_gui_pending_right_button - multiboot_header)
    popl %edx
    popl %eax
    popl %ebx
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header), %eax
    jne boot_view_move_cursor
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header), %edx
    jne boot_view_move_cursor
.Lgui_wifi_service_done:
    ret

# Clip an axis to the active drawing bounds and report source pixels skipped.
.macro gui_clip_axis start, count, skip, near, far, outside
    cmpl BOOT_LOAD_ADDRESS + (\far - multiboot_header), \start
    jge \outside
    movl BOOT_LOAD_ADDRESS + (\near - multiboot_header), \skip
    subl \start, \skip
    jle 1f
    subl \skip, \count
    addl \skip, \start
    jmp 2f
1:
    xorl \skip, \skip
2:
    testl \count, \count
    jle \outside
    addl \start, \count
    cmpl BOOT_LOAD_ADDRESS + (\far - multiboot_header), \count
    cmovgl BOOT_LOAD_ADDRESS + (\far - multiboot_header), \count
    subl \start, \count
    jle \outside
.endm

# cdecl update_init(bytes). A guest without an available heap can draw directly.
boot_gui_update_init:
    movl 4(%esp), %eax
    movl $BOOT_INT, %edx
    call boot_allocate
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_update_buffer - multiboot_header)
    ret

# cdecl update_begin(x, y, width, height). The caller supplies in-screen bounds.
boot_gui_update_begin:
    movl 4(%esp), %eax
    movl 8(%esp), %edx
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header)
    movl %edx, BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header)
    movl 12(%esp), %ecx
    addl %eax, %ecx
    movl %ecx, BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header)
    movl 16(%esp), %ecx
    addl %edx, %ecx
    movl %ecx, BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header)

.ifdef ARCTICC_BOOT_ZOOM
    # The logical surface already buffers drawing; don't use the fixed-size
    # packed patch buffer for a larger coordinate space.
    cmpl $100, GUI_ZOOM_PERCENT
    jne .Lgui_update_zoom_begin
.endif
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_update_buffer - multiboot_header)
    je .Lgui_update_uncover_cursor
    # Keep drawing coordinates absolute by biasing the packed buffer's base.
    movl 12(%esp), %ecx
    shll $2, %ecx
    movl %ecx, BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header)
    imull %ecx, %edx
    shll $2, %eax
    addl %eax, %edx
    movl BOOT_LOAD_ADDRESS + (boot_gui_update_buffer - multiboot_header), %eax
    subl %edx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header)
    ret

.ifdef ARCTICC_BOOT_ZOOM
.Lgui_update_zoom_begin:
    # Unlike a packed patch, the logical surface has no guard pixels outside
    # its actual dimensions. Keep negative or off-screen damage clipped.
    xorl %ecx, %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header), %eax
    testl %eax, %eax
    cmovll %ecx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header), %eax
    testl %eax, %eax
    cmovll %ecx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header), %eax
    cmpl %ecx, %eax
    cmovgl %ecx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header), %eax
    cmpl %ecx, %eax
    cmovgl %ecx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header)
    ret
.endif

boot_gui_update_end:
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    je .Lgui_update_standard_end
    cmpl $0, GUI_ZOOM_NEEDS_SCENE
    jne .Lgui_update_reset
    pushl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header)
    pushl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header)
    pushl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header)
    pushl BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header)
    call boot_zoom_present
    addl $16, %esp
    jmp .Lgui_update_reset
.Lgui_update_standard_end:
.endif
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_update_buffer - multiboot_header)
    je .Lgui_update_reset
    call .Lgui_update_uncover_cursor
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ebp
    movl BOOT_LOAD_ADDRESS + (boot_gui_update_buffer - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header), %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header), %ecx
    leal (%edi,%ecx,4), %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header), %ebx
    subl %ecx, %ebx
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header), %ebp
    subl %ecx, %ebp
    imull BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %ecx
    addl %ecx, %edi
    leal (,%ebx,4), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %eax
    subl %ecx, %eax
    xorl %edx, %edx
    call .Lgui_copy_rows
    popl %ebp
    popl %edi
    popl %esi
    popl %ebx
.Lgui_update_reset:
    movl BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header)
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header)
    ret

# Remove a saved cursor only if this patch covers part of it. The caller
# redraws it after the update, using the new pixels for its saved background.
.Lgui_update_uncover_cursor:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)
    je .Lgui_update_cursor_clear
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_x - multiboot_header), %eax
    leal GUI_CURSOR_RADIUS(%eax), %edx
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header), %edx
    jl .Lgui_update_cursor_clear
    subl $GUI_CURSOR_RADIUS, %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header), %eax
    jge .Lgui_update_cursor_clear
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_y - multiboot_header), %eax
    leal GUI_CURSOR_RADIUS(%eax), %edx
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header), %edx
    jl .Lgui_update_cursor_clear
    subl $GUI_CURSOR_RADIUS, %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header), %eax
    jl boot_gui_cursor_restore
.Lgui_update_cursor_clear:
    ret

# cdecl fill(x, y, width, height, rgb). Draw to the active clipped target.
boot_gui_fill:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi

    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_fill_done
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header), %edi
    movl 8(%ebp), %eax
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header), %eax
    movl 12(%ebp), %edx
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header), %edx
    movl 16(%ebp), %ebx
    movl 20(%ebp), %esi

    gui_clip_axis %eax, %ebx, %ecx, boot_gui_clip_left, boot_gui_clip_right, .Lgui_fill_done
    gui_clip_axis %edx, %esi, %ecx, boot_gui_clip_top, boot_gui_clip_bottom, .Lgui_fill_done

    imull BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %edx
    addl %edx, %edi
    leal (%edi,%eax,4), %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %edx
    leal (,%ebx,4), %ecx
    subl %ecx, %edx
    movl 24(%ebp), %eax
    andl $0xffffff, %eax
    cld
.Lgui_fill_row:
    movl %ebx, %ecx
    rep stosl
    addl %edx, %edi
    decl %esi
    jnz .Lgui_fill_row
.Lgui_fill_done:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# cdecl draw_grayscale(pixels). The source is a top-down, tightly packed
# reference-size image. Position it at the render origin and clip the copy.
boot_gui_draw_grayscale:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_gray_done
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ebp

    movl 20(%esp), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header), %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header), %eax
    movl $GUI_WIDTH, %ebx
    gui_clip_axis %eax, %ebx, %ecx, boot_gui_clip_left, boot_gui_clip_right, .Lgui_gray_pop
    addl %ecx, %esi
    leal (%edi,%eax,4), %edi

    movl BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header), %eax
    movl $GUI_HEIGHT, %ebp
    gui_clip_axis %eax, %ebp, %ecx, boot_gui_clip_top, boot_gui_clip_bottom, .Lgui_gray_pop
    imull $GUI_WIDTH, %ecx
    addl %ecx, %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %edx
    imull %edx, %eax
    addl %eax, %edi
    leal (,%ebx,4), %ecx
    subl %ecx, %edx

    cld
.Lgui_gray_row:
    movl %ebx, %ecx
.Lgui_gray_pixel:
    movzbl (%esi), %eax
    incl %esi
    imull $0x010101, %eax, %eax
    stosl
    decl %ecx
    jnz .Lgui_gray_pixel
    addl $GUI_WIDTH, %esi
    subl %ebx, %esi
    addl %edx, %edi
    decl %ebp
    jnz .Lgui_gray_row

.Lgui_gray_pop:
    popl %ebp
    popl %edi
    popl %esi
    popl %ebx
.Lgui_gray_done:
    ret

# cdecl draw_pixels(x, y, width, height, pixels). The source is packed BGRX.
# Both the source and the destination advance past clipped pixels on each row.
boot_gui_draw_pixels:
    xorl %ecx, %ecx
    jmp .Lgui_pixels_clip

# cdecl draw_alpha_pixels(x, y, width, height, pixels). The source is packed BGRA.
boot_gui_draw_alpha_pixels:
    movl $1, %ecx
.Lgui_pixels_clip:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_pixels_done
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ebp
    pushl %ecx

    movl 40(%esp), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header), %edi
    movl 24(%esp), %eax
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header), %eax
    movl 32(%esp), %ebx
    gui_clip_axis %eax, %ebx, %ecx, boot_gui_clip_left, boot_gui_clip_right, .Lgui_pixels_pop
    leal (%esi,%ecx,4), %esi
    leal (%edi,%eax,4), %edi

    movl 28(%esp), %eax
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header), %eax
    movl 36(%esp), %ebp
    gui_clip_axis %eax, %ebp, %ecx, boot_gui_clip_top, boot_gui_clip_bottom, .Lgui_pixels_pop
    imull 32(%esp), %ecx
    leal (%esi,%ecx,4), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %edx
    imull %edx, %eax
    addl %eax, %edi

    leal (,%ebx,4), %ecx
    movl %edx, %eax
    subl %ecx, %eax
    movl 32(%esp), %edx
    shll $2, %edx
    subl %ecx, %edx
    cmpl $0, (%esp)
    jne .Lgui_pixels_blend
    call .Lgui_copy_rows
    jmp .Lgui_pixels_pop
.Lgui_pixels_blend:
    call .Lgui_blend_rows
.Lgui_pixels_pop:
    addl $4, %esp
    popl %ebp
    popl %edi
    popl %esi
    popl %ebx
.Lgui_pixels_done:
    ret

.ifdef ARCTICC_BOOT_DESKTOP_WALLPAPER
# cdecl draw_wallpaper(width, height, rgb565_pixels, stretch). The current clip
# uses the same absolute coordinates as a full repaint.
.set GUI_WALL_STEP_X, -16
.set GUI_WALL_FIRST_X, -20
.set GUI_WALL_Y, -24
.set GUI_WALL_ROW_GAP, -28
.set GUI_WALL_COLUMNS, -32
.set GUI_WALL_ROWS, -36
.set GUI_WALL_STEP_Y, -40
boot_gui_draw_wallpaper:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_wallpaper_done
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $28, %esp

    # Compute independent 16.16 sample steps. Legacy wallpaper uses the smaller
    # step on both axes for centered cover.
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %ecx
    movl 8(%ebp), %eax
    shll $16, %eax
    xorl %edx, %edx
    divl %ecx
    movl %eax, %ebx
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %ecx
    movl 12(%ebp), %eax
    shll $16, %eax
    xorl %edx, %edx
    divl %ecx
    cmpl $0, 20(%ebp)
    jne .Lgui_wallpaper_steps
    cmpl %eax, %ebx
    cmoval %eax, %ebx
    movl %ebx, %eax
.Lgui_wallpaper_steps:
    movl %ebx, GUI_WALL_STEP_X(%ebp)
    movl %eax, GUI_WALL_STEP_Y(%ebp)

    # The clip is already within the screen. Include half a sample for pixel centers.
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_left - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header), %ecx
    subl %esi, %ecx
    jle .Lgui_wallpaper_restore
    movl %ecx, GUI_WALL_COLUMNS(%ebp)
    shll $2, %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %eax
    subl %ecx, %eax
    movl %eax, GUI_WALL_ROW_GAP(%ebp)

    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header), %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header), %ecx
    subl %edi, %ecx
    jle .Lgui_wallpaper_restore
    movl %ecx, GUI_WALL_ROWS(%ebp)

    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %edx
    imull %ebx, %edx
    movl 8(%ebp), %eax
    shll $16, %eax
    subl %edx, %eax
    addl %ebx, %eax
    shrl $1, %eax
    movl %esi, %edx
    imull %ebx, %edx
    addl %edx, %eax
    movl %eax, GUI_WALL_FIRST_X(%ebp)

    movl GUI_WALL_STEP_Y(%ebp), %ebx
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %edx
    imull %ebx, %edx
    movl 12(%ebp), %eax
    shll $16, %eax
    subl %edx, %eax
    addl %ebx, %eax
    shrl $1, %eax
    movl %edi, %edx
    imull %ebx, %edx
    addl %edx, %eax
    movl %eax, GUI_WALL_Y(%ebp)

    imull BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %edi
    leal (%edi,%esi,4), %edi
    addl BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header), %edi
.Lgui_wallpaper_row:
    movl GUI_WALL_Y(%ebp), %esi
    shrl $16, %esi
    imull 8(%ebp), %esi
    movl 16(%ebp), %eax
    leal (%eax,%esi,2), %esi
    movl GUI_WALL_FIRST_X(%ebp), %ebx
    movl GUI_WALL_COLUMNS(%ebp), %ecx
.Lgui_wallpaper_pixel:
    movl %ebx, %edx
    shrl $16, %edx
    movzbl (%esi,%edx,2), %eax
    movzbl 1(%esi,%edx,2), %edx
    movl BOOT_LOAD_ADDRESS + (.Lgui_wallpaper_low - multiboot_header)(,%eax,4), %eax
    orl BOOT_LOAD_ADDRESS + (.Lgui_wallpaper_high - multiboot_header)(,%edx,4), %eax
    movl %eax, (%edi)
    addl $4, %edi
    addl GUI_WALL_STEP_X(%ebp), %ebx
    decl %ecx
    jnz .Lgui_wallpaper_pixel
    addl GUI_WALL_ROW_GAP(%ebp), %edi
    movl GUI_WALL_STEP_Y(%ebp), %eax
    addl %eax, GUI_WALL_Y(%ebp)
    decl GUI_WALL_ROWS(%ebp)
    jnz .Lgui_wallpaper_row
.Lgui_wallpaper_restore:
    addl $28, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
.Lgui_wallpaper_done:
    ret

# The low and high source bytes expand into disjoint BGRX bits, including
# replication of the high color bits into the low bits of each channel.
.balign 4
.Lgui_wallpaper_low:
.set .Lgui_wall_value, 0
.rept 256
    .long ((.Lgui_wall_value & 31) << 3) | ((.Lgui_wall_value & 31) >> 2) | ((.Lgui_wall_value & 224) << 5)
    .set .Lgui_wall_value, .Lgui_wall_value + 1
.endr
.Lgui_wallpaper_high:
.set .Lgui_wall_value, 0
.rept 256
    .long ((.Lgui_wall_value & 248) << 16) | ((.Lgui_wall_value & 224) << 11) | ((.Lgui_wall_value & 7) << 13) | ((.Lgui_wall_value & 6) << 7)
    .set .Lgui_wall_value, .Lgui_wall_value + 1
.endr
.endif

.Lgui_blend_rows:
    pushl %eax                         # Destination row gap
    pushl %edx                         # Source row gap
    pushl %ebp                         # Rows remaining
    pushl %ebx                         # Pixels per row
    pushl $0                           # Pixels remaining in this row
.Lgui_blend_row:
    movl 4(%esp), %eax
    movl %eax, (%esp)
.Lgui_blend_pixel:
    movzbl 3(%esi), %edx
    testl %edx, %edx
    jz .Lgui_blend_next_pixel
    movl (%esi), %ebx
    cmpl $255, %edx
    je .Lgui_blend_opaque_pixel
    movl $255, %ecx
    subl %edx, %ecx

    # Blend red and blue in parallel, rounding each weighted sum divided by 255.
    movl (%edi), %eax
    andl $0x00ff00ff, %eax
    imull %ecx, %eax
    movl %ebx, %ebp
    andl $0x00ff00ff, %ebp
    imull %edx, %ebp
    leal 0x00800080(%eax,%ebp), %eax
    movl %eax, %ebp
    shrl $8, %ebp
    andl $0x00ff00ff, %ebp
    addl %ebp, %eax
    shrl $8, %eax
    andl $0x00ff00ff, %eax

    movzbl 1(%edi), %ebp
    shrl $8, %ebx
    andl $255, %ebx
    imull %edx, %ebx
    imull %ecx, %ebp
    leal 128(%ebp,%ebx), %ebx
    movl %ebx, %ebp
    shrl $8, %ebp
    addl %ebp, %ebx
    andl $0x0000ff00, %ebx
    orl %ebx, %eax
    jmp .Lgui_blend_store_pixel
.Lgui_blend_opaque_pixel:
    movl %ebx, %eax
    andl $0x00ffffff, %eax
.Lgui_blend_store_pixel:
    movl %eax, (%edi)
.Lgui_blend_next_pixel:
    addl $4, %esi
    addl $4, %edi
    decl (%esp)
    jnz .Lgui_blend_pixel
    addl 12(%esp), %esi
    addl 16(%esp), %edi
    decl 8(%esp)
    jnz .Lgui_blend_row
    addl $20, %esp
    ret

# Save the clipped rectangle beneath the cursor as tightly packed pixel rows.
# The saved framebuffer address is zero when no background is available.
boot_gui_cursor_save:
    movl BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header), %eax
    testl %eax, %eax
    jz .Lgui_cursor_discard

    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ebp
    movl %eax, %esi
    xorl %edx, %edx

    movl BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_cursor_x - multiboot_header)
    leal -GUI_CURSOR_RADIUS(%eax), %ecx
    cmpl %edx, %ecx
    cmovll %edx, %ecx
    leal (%esi,%ecx,4), %esi
    addl $(GUI_CURSOR_RADIUS + 1), %eax
    movl BOOT_LOAD_ADDRESS + (boot_gui_width - multiboot_header), %edi
    cmpl %edi, %eax
    cmovgl %edi, %eax
    subl %ecx, %eax
    movl %eax, %ebx
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_cursor_width - multiboot_header)

    movl BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_cursor_y - multiboot_header)
    leal -GUI_CURSOR_RADIUS(%eax), %ecx
    cmpl %edx, %ecx
    cmovll %edx, %ecx
    addl $(GUI_CURSOR_RADIUS + 1), %eax
    movl BOOT_LOAD_ADDRESS + (boot_gui_height - multiboot_header), %edi
    cmpl %edi, %eax
    cmovgl %edi, %eax
    subl %ecx, %eax
    movl %eax, %ebp
    movl %eax, BOOT_LOAD_ADDRESS + (boot_gui_cursor_height - multiboot_header)
    imull BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %ecx
    addl %ecx, %esi
    movl %esi, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)

    movl $(BOOT_LOAD_ADDRESS + (boot_gui_cursor_pixels - multiboot_header)), %edi
    leal (,%ebx,4), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %edx
    subl %ecx, %edx
    xorl %eax, %eax
    jmp .Lgui_cursor_copy_rows

.Lgui_cursor_discard:
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)
    ret

boot_gui_cursor_restore:
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    jne boot_zoom_cursor_restore
.endif
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header), %eax
    testl %eax, %eax
    jz .Lgui_cursor_restore_done

    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ebp
    movl %eax, %edi
    movl $0, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)
    movl $(BOOT_LOAD_ADDRESS + (boot_gui_cursor_pixels - multiboot_header)), %esi
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_width - multiboot_header), %ebx
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_height - multiboot_header), %ebp
    leal (,%ebx,4), %ecx
    movl BOOT_LOAD_ADDRESS + (boot_gui_pitch - multiboot_header), %eax
    subl %ecx, %eax
    xorl %edx, %edx

.Lgui_cursor_copy_rows:
    call .Lgui_copy_rows
    popl %ebp
    popl %edi
    popl %esi
    popl %ebx
.Lgui_cursor_restore_done:
    ret

.Lgui_copy_rows:
    # EDX and EAX skip any gap after each source and destination row.
    cld
.Lgui_copy_row:
    movl %ebx, %ecx
    rep movsl
    addl %edx, %esi
    addl %eax, %edi
    decl %ebp
    jnz .Lgui_copy_row
    ret

boot_gui_cursor_moved:
.ifdef ARCTICC_BOOT_ZOOM
    cmpl $100, GUI_ZOOM_PERCENT
    je .Lgui_cursor_check_standard
    pushl GUI_REAL_MOUSE_Y
    pushl GUI_REAL_MOUSE_X
    call boot_zoom_cursor_changed
    addl $8, %esp
    ret
.Lgui_cursor_check_standard:
.endif
    movl $1, %eax
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_cursor_screen - multiboot_header)
    je .Lgui_cursor_moved_done
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_x - multiboot_header), %edx
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header), %edx
    jne .Lgui_cursor_moved_done
    movl BOOT_LOAD_ADDRESS + (boot_gui_cursor_y - multiboot_header), %edx
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header), %edx
    setne %al
.Lgui_cursor_moved_done:
    ret

.set GUI_CELL_WIDTH, 6
.set GUI_CELL_HEIGHT, 8
.set GUI_MAX_SCALE, 16
.set GUI_ATLAS_MAX_SCALE, 4
.set GUI_ATLAS_WIDTH, GUI_CELL_WIDTH * GUI_ATLAS_MAX_SCALE
.set GUI_ATLAS_HEIGHT, GUI_CELL_HEIGHT * GUI_ATLAS_MAX_SCALE
.set GUI_TEXT_WIDTH, -16
.set GUI_TEXT_HEIGHT, -20
.set GUI_TEXT_FONT, -24
.set GUI_TEXT_GLYPH_BYTES, -28
.set GUI_TEXT_DRAW_Y, -32
.set GUI_TEXT_ADVANCE, -36
.set GUI_TEXT_RIGHT, -40
.set GUI_TEXT_X_AXIS, GUI_TEXT_RIGHT - GUI_CELL_WIDTH * GUI_MAX_SCALE * 4
.set GUI_TEXT_Y_AXIS, GUI_TEXT_X_AXIS - GUI_CELL_HEIGHT * GUI_MAX_SCALE * 4

# cdecl text(x, y, utf8, rgb, scale) uses untracked cells.
# text_spaced adds signed framebuffer pixels between cell origins.
# text_columns also limits the number of cells before the next control.
boot_gui_text:
    xorl %eax, %eax
    movl $-1, %edx
    jmp .Lgui_text_enter
boot_gui_text_spaced:
    movl 24(%esp), %eax
    movl $-1, %edx
    jmp .Lgui_text_enter
boot_gui_text_columns:
    movl 24(%esp), %eax
    movl 28(%esp), %edx
.Lgui_text_enter:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $28, %esp
    movl %eax, GUI_TEXT_ADVANCE(%ebp)

    cmpl $0, BOOT_LOAD_ADDRESS + (boot_gui_framebuffer - multiboot_header)
    je .Lgui_text_done
    movl 24(%ebp), %eax
    cmpl $1, %eax
    jl .Lgui_text_done
    cmpl $GUI_MAX_SCALE, %eax
    jg .Lgui_text_done
    imull $GUI_CELL_WIDTH, %eax, %ecx
    movl %ecx, GUI_TEXT_WIDTH(%ebp)
    addl %ecx, GUI_TEXT_ADVANCE(%ebp)
    movl BOOT_LOAD_ADDRESS + (boot_gui_clip_right - multiboot_header), %ecx
    testl %edx, %edx
    js .Lgui_text_store_right
    imull GUI_TEXT_ADVANCE(%ebp), %edx
    addl 8(%ebp), %edx
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header), %edx
    cmpl %ecx, %edx
    cmovll %edx, %ecx
.Lgui_text_store_right:
    movl %ecx, GUI_TEXT_RIGHT(%ebp)
    imull $GUI_CELL_HEIGHT, %eax, %ecx
    movl 12(%ebp), %edx
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header), %edx
    movl %edx, GUI_TEXT_DRAW_Y(%ebp)
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header), %edx
    jge .Lgui_text_done
    addl %ecx, %edx
    cmpl BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header), %edx
    jle .Lgui_text_done
    movl %ecx, GUI_TEXT_HEIGHT(%ebp)
    movl $GUI_ATLAS_MAX_SCALE, %ebx
    cmpl %ebx, %eax
    cmovlel %eax, %ebx
    imull $GUI_CELL_WIDTH * GUI_CELL_HEIGHT, %ebx, %edx
    imull %ebx, %edx
    movl %edx, GUI_TEXT_GLYPH_BYTES(%ebp)
    movl BOOT_LOAD_ADDRESS + (boot_gui_font_addresses - multiboot_header) - 4(,%ebx,4), %edx
    movl %edx, GUI_TEXT_FONT(%ebp)

    # Common sizes are already rasterized at native resolution. Larger sizes
    # reuse the largest mask with sample coordinates calculated once per string.
    cmpl $GUI_ATLAS_MAX_SCALE, %eax
    jle .Lgui_text_start
    subl $(GUI_CELL_WIDTH + GUI_CELL_HEIGHT) * GUI_MAX_SCALE * 4, %esp
    movl $(GUI_ATLAS_MAX_SCALE << 16), %eax
    xorl %edx, %edx
    divl 24(%ebp)
    movl %eax, %ebx
    leal GUI_TEXT_X_AXIS(%ebp), %eax
    pushl %ebx
    pushl $GUI_ATLAS_WIDTH
    pushl GUI_TEXT_WIDTH(%ebp)
    pushl %eax
    call .Lgui_font_axis
    addl $16, %esp
    leal GUI_TEXT_Y_AXIS(%ebp), %eax
    pushl %ebx
    pushl $GUI_ATLAS_HEIGHT
    pushl GUI_TEXT_HEIGHT(%ebp)
    pushl %eax
    call .Lgui_font_axis
    addl $16, %esp

.Lgui_text_start:
    movl 8(%ebp), %edi
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header), %edi
    movl 16(%ebp), %esi
.Lgui_text_character:
    cmpl GUI_TEXT_RIGHT(%ebp), %edi
    jge .Lgui_text_done
    movzbl (%esi), %eax
    testl %eax, %eax
    jz .Lgui_text_done
    incl %esi
    cmpl $32, %eax
    jb .Lgui_text_unknown
    je .Lgui_text_advance
    cmpl $126, %eax
    jbe .Lgui_text_ascii
    cmpl $0xc4, %eax
    je .Lgui_text_decode_c4
    cmpl $0xc5, %eax
    je .Lgui_text_decode_c5
    jmp .Lgui_text_unknown_utf8
.Lgui_text_decode_c4:
    # UTF-8 C4 8C/8D: the two C-with-caron masks follow ASCII.
    movzbl (%esi), %eax
    subl $0x8c, %eax
    cmpl $1, %eax
    ja .Lgui_text_unknown_utf8
    addl $95, %eax
    jmp .Lgui_text_consume_continuation
.Lgui_text_decode_c5:
    # UTF-8 C5 A0/A1 and C5 BD/BE: S and Z with caron, upper and lower.
    movzbl (%esi), %eax
    subl $0xa0, %eax
    cmpl $1, %eax
    jbe .Lgui_text_s_caron
    subl $(0xbd - 0xa0), %eax
    cmpl $1, %eax
    ja .Lgui_text_unknown_utf8
    addl $99, %eax
    jmp .Lgui_text_consume_continuation
.Lgui_text_s_caron:
    addl $97, %eax
.Lgui_text_consume_continuation:
    incl %esi
    jmp .Lgui_text_lookup
.Lgui_text_unknown_utf8:
    # Draw one fallback cell for unavailable UTF-8 glyphs without crossing NUL.
    movl $3, %ecx
.Lgui_text_skip_continuation:
    movzbl (%esi), %eax
    andl $0xc0, %eax
    cmpl $0x80, %eax
    jne .Lgui_text_unknown
    incl %esi
    decl %ecx
    jnz .Lgui_text_skip_continuation
.Lgui_text_unknown:
    movl $63, %eax
.Lgui_text_ascii:
    subl $32, %eax
.Lgui_text_lookup:
    imull GUI_TEXT_GLYPH_BYTES(%ebp), %eax
    addl GUI_TEXT_FONT(%ebp), %eax
    xorl %ecx, %ecx
    xorl %edx, %edx
    cmpl $GUI_ATLAS_MAX_SCALE, 24(%ebp)
    jle .Lgui_text_draw
    leal GUI_TEXT_X_AXIS(%ebp), %ecx
    leal GUI_TEXT_Y_AXIS(%ebp), %edx
.Lgui_text_draw:
    pushl %edx
    pushl %ecx
    pushl GUI_TEXT_HEIGHT(%ebp)
    pushl GUI_TEXT_WIDTH(%ebp)
    pushl 20(%ebp)
    pushl %eax
    pushl GUI_TEXT_DRAW_Y(%ebp)
    pushl %edi
    call .Lgui_draw_glyph
    addl $32, %esp
.Lgui_text_advance:
    addl GUI_TEXT_ADVANCE(%ebp), %edi
    jmp .Lgui_text_character
.Lgui_text_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# cdecl axis(table, pixels, mask_size, step_16_16). Sample at pixel centers.
# Each entry packs the source index and a 0..256 weight for its next neighbor.
.Lgui_font_axis:
    pushl %esi
    pushl %edi
    movl 12(%esp), %edi
    movl 16(%esp), %ecx
    movl 20(%esp), %edx
    decl %edx
    shll $16, %edx
    movl 24(%esp), %esi
    movl %esi, %eax
    shrl $1, %eax
    subl $32768, %eax
.Lgui_font_axis_pixel:
    pushl %eax
    testl %eax, %eax
    jle .Lgui_font_axis_first
    cmpl %edx, %eax
    jge .Lgui_font_axis_last
    movl %eax, %esi
    shrl $16, %eax
    shll $9, %eax
    shrl $8, %esi
    andl $255, %esi
    orl %esi, %eax
    jmp .Lgui_font_axis_store
.Lgui_font_axis_first:
    xorl %eax, %eax
    jmp .Lgui_font_axis_store
.Lgui_font_axis_last:
    movl %edx, %eax
    shrl $16, %eax
    decl %eax
    shll $9, %eax
    addl $256, %eax
.Lgui_font_axis_store:
    movl %eax, (%edi)
    addl $4, %edi
    popl %eax
    addl 24(%esp), %eax
    decl %ecx
    jnz .Lgui_font_axis_pixel
    popl %edi
    popl %esi
    ret

.set GUI_GLYPH_ROWS, -16
.set GUI_GLYPH_COLS, -20
.set GUI_GLYPH_LEFT, -24
.set GUI_GLYPH_ROW, -28
.set GUI_GLYPH_COL, -32
.set GUI_GLYPH_TARGET_ROW, -36
.set GUI_GLYPH_ALPHA_ROW, -40
.set GUI_GLYPH_Y_WEIGHT, -44
.set GUI_GLYPH_ALPHA_TOP, -48
.set GUI_GLYPH_RGB, -52
.set GUI_GLYPH_RGB_RB, -56
.set GUI_GLYPH_RGB_G, -60

# cdecl draw_glyph(x, y, mask, rgb, width, height, x_axis, y_axis).
.Lgui_draw_glyph:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $48, %esp

    # Clip each axis before calculating offsets into the mask or drawing target.
    movl 8(%ebp), %eax
    movl 24(%ebp), %edx
    gui_clip_axis %eax, %edx, %ecx, boot_gui_clip_left, boot_gui_clip_right, .Lgui_glyph_done
    movl %ecx, GUI_GLYPH_LEFT(%ebp)
    movl %edx, GUI_GLYPH_COLS(%ebp)
    movl BOOT_LOAD_ADDRESS + (boot_gui_target_base - multiboot_header), %edi
    leal (%edi,%eax,4), %edi

    movl 12(%ebp), %eax
    movl 28(%ebp), %edx
    gui_clip_axis %eax, %edx, %ecx, boot_gui_clip_top, boot_gui_clip_bottom, .Lgui_glyph_done
    movl %ecx, GUI_GLYPH_ROW(%ebp)
    movl %edx, GUI_GLYPH_ROWS(%ebp)
    imull BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %eax
    addl %eax, %edi
    movl %edi, GUI_GLYPH_TARGET_ROW(%ebp)

    movl 20(%ebp), %eax
    andl $0xffffff, %eax
    movl %eax, GUI_GLYPH_RGB(%ebp)
    movl %eax, %ecx
    andl $0x00ff00ff, %eax
    movl %eax, GUI_GLYPH_RGB_RB(%ebp)
    shrl $8, %ecx
    andl $255, %ecx
    movl %ecx, GUI_GLYPH_RGB_G(%ebp)

.Lgui_glyph_row:
    movl GUI_GLYPH_ROW(%ebp), %eax
    movl 36(%ebp), %edx
    testl %edx, %edx
    jz .Lgui_glyph_native_row
    movl (%edx,%eax,4), %eax
    movl %eax, %edx
    andl $511, %edx
    movl %edx, GUI_GLYPH_Y_WEIGHT(%ebp)
    shrl $9, %eax
    imull $GUI_ATLAS_WIDTH, %eax, %eax
    jmp .Lgui_glyph_alpha_row
.Lgui_glyph_native_row:
    imull 24(%ebp), %eax
.Lgui_glyph_alpha_row:
    addl 16(%ebp), %eax
    movl %eax, GUI_GLYPH_ALPHA_ROW(%ebp)
    movl GUI_GLYPH_LEFT(%ebp), %eax
    movl %eax, GUI_GLYPH_COL(%ebp)
    movl GUI_GLYPH_TARGET_ROW(%ebp), %edi

.Lgui_glyph_pixel:
    movl GUI_GLYPH_ALPHA_ROW(%ebp), %esi
    movl GUI_GLYPH_COL(%ebp), %eax
    movl 32(%ebp), %edx
    testl %edx, %edx
    jnz .Lgui_glyph_sample_large
    movzbl (%esi,%eax), %eax
    jmp .Lgui_glyph_blend

.Lgui_glyph_sample_large:
    movl (%edx,%eax,4), %edx
    movl %edx, %ecx
    shrl $9, %ecx
    andl $511, %edx
    # Interpolate this pair of mask rows horizontally, then vertically.
    movzbl (%esi,%ecx), %eax
    movzbl 1(%esi,%ecx), %ebx
    subl %eax, %ebx
    imull %edx, %ebx
    shll $8, %eax
    addl %ebx, %eax
    movl %eax, GUI_GLYPH_ALPHA_TOP(%ebp)
    movzbl GUI_ATLAS_WIDTH(%esi,%ecx), %eax
    movzbl GUI_ATLAS_WIDTH+1(%esi,%ecx), %ecx
    subl %eax, %ecx
    imull %edx, %ecx
    shll $8, %eax
    addl %ecx, %eax
    subl GUI_GLYPH_ALPHA_TOP(%ebp), %eax
    imull GUI_GLYPH_Y_WEIGHT(%ebp), %eax
    movl GUI_GLYPH_ALPHA_TOP(%ebp), %edx
    shll $8, %edx
    leal 32768(%eax,%edx), %eax
    shrl $16, %eax

.Lgui_glyph_blend:
    testl %eax, %eax
    jz .Lgui_glyph_next_pixel
    cmpl $255, %eax
    je .Lgui_glyph_solid
    movl %eax, %edx
    movl $255, %ecx
    subl %edx, %ecx

    # Blend red and blue in parallel as two 16-bit lanes. For each channel,
    # rounded division by 255 is (n + 128 + ((n + 128) >> 8)) >> 8.
    movl (%edi), %eax
    movl %eax, %ebx
    movl GUI_GLYPH_RGB_RB(%ebp), %esi
    andl $0x00ff00ff, %eax
    imull %edx, %esi
    imull %ecx, %eax
    leal 0x00800080(%eax,%esi), %eax
    movl %eax, %esi
    shrl $8, %esi
    andl $0x00ff00ff, %esi
    addl %esi, %eax
    shrl $8, %eax
    andl $0x00ff00ff, %eax

    movl GUI_GLYPH_RGB_G(%ebp), %esi
    shrl $8, %ebx
    andl $255, %ebx
    imull %edx, %esi
    imull %ecx, %ebx
    leal 128(%ebx,%esi), %ebx
    movl %ebx, %esi
    shrl $8, %esi
    addl %esi, %ebx
    andl $0x0000ff00, %ebx
    orl %ebx, %eax
    jmp .Lgui_glyph_store
.Lgui_glyph_solid:
    movl GUI_GLYPH_RGB(%ebp), %eax
.Lgui_glyph_store:
    movl %eax, (%edi)
.Lgui_glyph_next_pixel:
    addl $4, %edi
    incl GUI_GLYPH_COL(%ebp)
    movl GUI_GLYPH_COL(%ebp), %eax
    subl GUI_GLYPH_LEFT(%ebp), %eax
    cmpl GUI_GLYPH_COLS(%ebp), %eax
    jb .Lgui_glyph_pixel

    movl BOOT_LOAD_ADDRESS + (boot_gui_target_pitch - multiboot_header), %eax
    addl %eax, GUI_GLYPH_TARGET_ROW(%ebp)
    incl GUI_GLYPH_ROW(%ebp)
    decl GUI_GLYPH_ROWS(%ebp)
    jnz .Lgui_glyph_row
.Lgui_glyph_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.balign 4
boot_gui_font_addresses:
    .long BOOT_LOAD_ADDRESS + (boot_gui_font_1 - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (boot_gui_font_2 - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (boot_gui_font_3 - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (boot_gui_font_4 - multiboot_header)

# cdecl number_spaced(x, y, signed_value, rgb, scale, letter_spacing). Divide the unsigned magnitude
# so -2147483648 can use the same path as the other signed integers.
boot_gui_number_spaced:
    pushl %ebp
    movl %esp, %ebp
    subl $16, %esp
    leal -1(%ebp), %ecx
    movb $0, (%ecx)

    movl 16(%ebp), %eax
    testl %eax, %eax
    jns .Lgui_number_digit
    negl %eax
.Lgui_number_digit:
    xorl %edx, %edx
    divl BOOT_LOAD_ADDRESS + (boot_gui_decimal_base - multiboot_header)
    decl %ecx
    addb $48, %dl
    movb %dl, (%ecx)
    testl %eax, %eax
    jnz .Lgui_number_digit
    cmpl $0, 16(%ebp)
    jge .Lgui_number_print
    decl %ecx
    movb $45, (%ecx)
.Lgui_number_print:
    pushl 28(%ebp)
    pushl 24(%ebp)
    pushl 20(%ebp)
    pushl %ecx
    pushl 12(%ebp)
    pushl 8(%ebp)
    call boot_gui_text_spaced
    leave
    ret

.balign 4
boot_gui_mouse_x:
    .long (GUI_WIDTH / 2)
boot_gui_mouse_y:
    .long (GUI_HEIGHT / 2)
boot_gui_framebuffer:
    .long 0
boot_gui_real_framebuffer:
    .long 0
boot_gui_real_width:
    .long GUI_WIDTH
boot_gui_real_height:
    .long GUI_HEIGHT
boot_gui_real_pitch:
    .long GUI_WIDTH * 4
boot_gui_real_mouse_x:
    .long (GUI_WIDTH / 2)
boot_gui_real_mouse_y:
    .long (GUI_HEIGHT / 2)
boot_gui_zoom_percent:
    .long 100
boot_gui_zoom_surface:
    .long 0
boot_gui_zoom_capacity:
    .long 0
boot_gui_zoom_needs_scene:
    .long 0
boot_gui_input_available:
    .long 0
boot_gui_width:
    .long GUI_WIDTH
boot_gui_height:
    .long GUI_HEIGHT
boot_gui_pitch:
    .long GUI_WIDTH * 4
boot_gui_extra_x:
    .long 0
boot_gui_extra_y:
    .long 0
boot_gui_center_x:
    .long 0
boot_gui_center_y:
    .long 0
boot_gui_origin_x:
    .long 0
boot_gui_origin_y:
    .long 0
boot_gui_target_base:
    .long 0
boot_gui_target_pitch:
    .long GUI_WIDTH * 4
boot_gui_clip_left:
    .long 0
boot_gui_clip_top:
    .long 0
boot_gui_clip_right:
    .long GUI_WIDTH
boot_gui_clip_bottom:
    .long GUI_HEIGHT
boot_gui_update_buffer:
    .long 0
boot_gui_cursor_screen:
    .long 0
boot_gui_cursor_x:
    .long 0
boot_gui_cursor_y:
    .long 0
boot_gui_cursor_width:
    .long 0
boot_gui_cursor_height:
    .long 0
boot_gui_cursor_pixels:
    .zero GUI_CURSOR_SIZE * GUI_CURSOR_SIZE * 4
boot_gui_decimal_base:
    .long 10
boot_gui_packet_index:
    .byte 0
boot_gui_buttons_down:
    .byte 0
boot_gui_pending_right_button:
    .byte 0
boot_gui_packet:
    .zero 3
boot_gui_key_skip:
    .byte 0
boot_gui_key_e0:
    .byte 0
boot_gui_key_modifiers:
    .byte 0
boot_gui_deferred_key:
    .byte 0
.balign 4
boot_gui_deferred_value:
    .long 0
boot_gui_packet_last_tick:
    .long 0
boot_gui_display_repaint:
    .long 0
.ifdef ARCTICC_BOOT_DISPLAY_LIBRARY
boot_gui_display_host_width:
    .long GUI_WIDTH
boot_gui_display_host_height:
    .long GUI_HEIGHT
boot_gui_display_auto:
    .long 1
boot_gui_display_fixed_width:
    .long GUI_WIDTH
boot_gui_display_fixed_height:
    .long GUI_HEIGHT
boot_gui_display_max_width:
    .long GUI_MAX_WIDTH
boot_gui_display_max_height:
    .long GUI_MAX_HEIGHT
boot_gui_display_probed:
    .byte 0
.endif
.ifdef ARCTICC_BOOT_LIVE_DISPLAY
.balign 4
boot_gui_display_digits:
    .long 0
boot_gui_display_stage:
    .byte 0
.ifdef ARCTICC_BOOT_COM3_DISPLAY
boot_gui_display_uart_available:
    .byte 0
.endif
.endif

# Set 1 make codes. Zero entries have no text event.
.ifdef ARCTICC_BOOT_KEYBOARD_SL
.balign 2
boot_gui_key_plain:
    .word 0, 27
    # 1 2 3 4 5 6 7 8 9 0 ' +
    .word 49, 50, 51, 52, 53, 54, 55, 56, 57, 48, 39, 43
    .word 8, 9
    # q w e r t z u i o p š đ
    .word 113, 119, 101, 114, 116, 122, 117, 105, 111, 112, 0x0161, 0
    .word 13, 0
    # a s d f g h j k l č ć, accent key, Shift, ž
    .word 97, 115, 100, 102, 103, 104, 106, 107, 108, 0x010d, 0, 0, 0, 0x017e
    # y x c v b n m , . -
    .word 121, 120, 99, 118, 98, 110, 109, 44, 46, 45
    .word 0, 42, 0, 32
    .zero (0x56 - 0x3a) * 2
    .word 60                    # ISO < key
boot_gui_key_upper:
    .word 0, 27
    # ! " # $ % & / ( ) = ? *
    .word 33, 34, 35, 36, 37, 38, 47, 40, 41, 61, 63, 42
    .word 8, 9
    # Q W E R T Z U I O P Š Đ
    .word 81, 87, 69, 82, 84, 90, 85, 73, 79, 80, 0x0160, 0
    .word 13, 0
    # A S D F G H J K L Č Ć, accent key, Shift, Ž
    .word 65, 83, 68, 70, 71, 72, 74, 75, 76, 0x010c, 0, 0, 0, 0x017d
    # Y X C V B N M ; : _
    .word 89, 88, 67, 86, 66, 78, 77, 59, 58, 95
    .word 0, 42, 0, 32
    .zero (0x56 - 0x3a) * 2
    .word 62                    # ISO > key

# Printable ASCII symbols on the Slovenian AltGr layer. The layout has extra
# dead keys and letters outside the text renderer's current repertoire.
boot_gui_key_alt_gr:
    .zero 0x02
    .byte 126                   # 1 → ~
    .zero 0x08 - (. - boot_gui_key_alt_gr)
    .byte 96                    # 7 → `
    .zero 0x10 - (. - boot_gui_key_alt_gr)
    .byte 92, 124               # Q → backslash, W → |
    .zero 0x21 - (. - boot_gui_key_alt_gr)
    .byte 91, 93                # F → [, G → ]
    .zero 0x2f - (. - boot_gui_key_alt_gr)
    .byte 64, 123, 125          # V → @, B → {, N → }
    .zero 0x33 - (. - boot_gui_key_alt_gr)
    .byte 60, 62                # comma → <, period → >
    .zero 0x57 - (. - boot_gui_key_alt_gr)
.else
boot_gui_key_plain:
    .byte 0, 27
    .ascii "1234567890-="
    .byte 8, 9
    .ascii "qwertyuiop[]"
    .byte 13, 0
    .ascii "asdfghjkl"
    .byte 59, 39, 96, 0, 92
    .ascii "zxcvbnm,./"
    .byte 0, 0, 0, 32
boot_gui_key_upper:
    .byte 0, 27
    .ascii "!@#$%^&*()_+"
    .byte 8, 9
    .ascii "QWERTYUIOP{}"
    .byte 13, 0
    .ascii "ASDFGHJKL"
    .byte 58, 34, 126, 0, 124
    .ascii "ZXCVBNM<>?"
    .byte 0, 0, 0, 32
.endif
