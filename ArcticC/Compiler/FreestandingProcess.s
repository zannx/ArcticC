.section .text
.code32

.set PROCESS_DIRECTORY, 0
.set PROCESS_TABLE, PROCESS_PAGE_BYTES
.set PROCESS_CODE_PAGE, 2 * PROCESS_PAGE_BYTES
.set PROCESS_STACK_PAGE, 3 * PROCESS_PAGE_BYTES
.set PROCESS_SLOT_BYTES, 4 * PROCESS_PAGE_BYTES
.set PROCESS_FOREGROUND_COUNT, 2
.set PROCESS_BACKGROUND_COUNT, 2
.set PROCESS_SLOT_COUNT, PROCESS_FOREGROUND_COUNT + PROCESS_BACKGROUND_COUNT
.set PROCESS_USER_DIRECTORY_INDEX, PROCESS_USER_CODE >> 22
.set PROCESS_USER_STACK_INDEX, (PROCESS_USER_STACK - PROCESS_USER_CODE) >> 12
.set PROCESS_USER_CS, 0x1b
.set PROCESS_USER_SS, 0x23
.set PROCESS_TSS_SELECTOR, 0x28
.set PROCESS_TSS_BYTES, 104
.set PROCESS_TRAP_STACK_BYTES, 16384
.set PROCESS_MAX_TICKS, 100
.set PROCESS_SLICE_TICKS, 2
.set PROCESS_BACKGROUND_PREEMPTED, 4

# Frame format shared by syscall and PIT entry: segment saves, pushal, iret.
.set PROCESS_FRAME_GS, 0
.set PROCESS_FRAME_FS, 4
.set PROCESS_FRAME_ES, 8
.set PROCESS_FRAME_DS, 12
.set PROCESS_FRAME_EBX, 32
.set PROCESS_FRAME_EDX, 36
.set PROCESS_FRAME_ECX, 40
.set PROCESS_FRAME_EAX, 44
.set PROCESS_FRAME_EIP, 48
.set PROCESS_FRAME_CS, 52
.set PROCESS_FRAME_FLAGS, 56
.set PROCESS_FRAME_ESP, 60
.set PROCESS_FRAME_SS, 64
.set PROCESS_FRAME_BYTES, 68

.set PROCESS_BG_PID, 0
.set PROCESS_BG_SLICES, 4
.set PROCESS_BG_IMAGE_BYTES, 8
.set PROCESS_BG_FRAME, 12
.set PROCESS_BG_NAME, PROCESS_BG_FRAME + PROCESS_FRAME_BYTES
.set PROCESS_BG_NAME_BYTES, 65
.set PROCESS_BG_BYTES, (PROCESS_BG_NAME + PROCESS_BG_NAME_BYTES + 3) & ~3

.set PROCESS_HOST_ESP, BOOT_LOAD_ADDRESS + (.Lprocess_host_esp - multiboot_header)
.set PROCESS_HOST_CR0, BOOT_LOAD_ADDRESS + (.Lprocess_host_cr0 - multiboot_header)
.set PROCESS_HOST_CR3, BOOT_LOAD_ADDRESS + (.Lprocess_host_cr3 - multiboot_header)
.set PROCESS_HOST_CR4, BOOT_LOAD_ADDRESS + (.Lprocess_host_cr4 - multiboot_header)
.set PROCESS_READY, BOOT_LOAD_ADDRESS + (.Lprocess_ready - multiboot_header)
.set PROCESS_PID, BOOT_LOAD_ADDRESS + (.Lprocess_pid - multiboot_header)
.set PROCESS_START_TICK, BOOT_LOAD_ADDRESS + (.Lprocess_start_tick - multiboot_header)
.set PROCESS_IMAGE_BYTES, BOOT_LOAD_ADDRESS + (.Lprocess_image_bytes - multiboot_header)
.set PROCESS_TSS, BOOT_LOAD_ADDRESS + (.Lprocess_tss - multiboot_header)
.set PROCESS_TRAP_TOP, BOOT_LOAD_ADDRESS + (.Lprocess_trap_top - multiboot_header)
.set PROCESS_SLOTS, BOOT_LOAD_ADDRESS + (.Lprocess_slots - multiboot_header)
.set PROCESS_TIMER_TICKS, BOOT_LOAD_ADDRESS + (boot_timer_ticks - multiboot_header)
.set PROCESS_ACTIVE_BACKGROUND, BOOT_LOAD_ADDRESS + (.Lprocess_active_background - multiboot_header)
.set PROCESS_BACKGROUND_CURSOR, BOOT_LOAD_ADDRESS + (.Lprocess_background_cursor - multiboot_header)
.set PROCESS_NEXT_PID, BOOT_LOAD_ADDRESS + (.Lprocess_next_pid - multiboot_header)
.set PROCESS_BACKGROUNDS, BOOT_LOAD_ADDRESS + (.Lprocess_backgrounds - multiboot_header)
.set PROCESS_FOREGROUND_FRAME, BOOT_LOAD_ADDRESS + (.Lprocess_foreground_frame - multiboot_header)

.globl boot_process_initialize
.globl boot_process_run
.globl boot_process_current_pid
.globl boot_process_validate_read
.globl boot_process_validate_write
.globl boot_process_stack_word
.globl boot_process_start_background
.globl boot_process_background_info
.globl boot_process_stop_background
.globl boot_process_poll_background

.macro process_kernel_segments
    movw $TIMER_DATA_SELECTOR, %ax
    movw %ax, %ds
    movw %ax, %es
    movw %ax, %fs
    movw %ax, %gs
.endm

.macro process_save_user_frame
    pushal
    push %ds
    push %es
    push %fs
    push %gs
    cld
    process_kernel_segments
.endm

# Initialize once. The existing timer owns the GDT, PIC, PIT and IDT; this
# adds user selectors, a hardware kernel-stack switch, and user trap gates.
boot_process_initialize:
    cmpl $0, PROCESS_READY
    jne .Lprocess_initialize_ready
    pushl %ebx
    pushl %esi
    pushl %edi
    pushfl
    cli

    # Do not assume CPUID or 4 MiB pages on pre-Pentium-compatible targets.
    pushfl
    popl %eax
    movl %eax, %ecx
    xorl $0x00200000, %eax
    pushl %eax
    popfl
    pushfl
    popl %eax
    pushl %ecx
    popfl
    xorl %ecx, %eax
    testl $0x00200000, %eax
    jz .Lprocess_initialize_unsupported
    xorl %eax, %eax
    cpuid
    cmpl $1, %eax
    jb .Lprocess_initialize_unsupported
    movl $1, %eax
    cpuid
    testl $0x08, %edx
    jz .Lprocess_initialize_unsupported

    popfl
    call boot_get_ticks
    pushfl
    cli
    cld

    movl $PROCESS_TRAP_TOP, PROCESS_TSS + 4
    movw $TIMER_DATA_SELECTOR, PROCESS_TSS + 8
    # With the bitmap beyond the TSS limit and IOPL zero, CPL 3 cannot do I/O.
    movw $PROCESS_TSS_BYTES, PROCESS_TSS + 102
    movl $PROCESS_TSS, %ecx
    movl %ecx, %eax
    shll $16, %eax
    orl $(PROCESS_TSS_BYTES - 1), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_timer_process_tss - multiboot_header)
    movl %ecx, %eax
    shrl $16, %eax
    andl $255, %eax
    orl $0x8900, %eax
    andl $0xff000000, %ecx
    orl %ecx, %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_timer_process_tss + 4 - multiboot_header)
    movw $PROCESS_TSS_SELECTOR, %ax
    ltr %ax

    movl $(BOOT_LOAD_ADDRESS + (.Lprocess_exception_entries - multiboot_header)), %esi
    movl $(BOOT_LOAD_ADDRESS + (boot_timer_idt - multiboot_header)), %edi
    movl $32, %ecx
.Lprocess_install_fault_gate:
    lodsl
    addl $BOOT_LOAD_ADDRESS, %eax
    call boot_timer_encode_gate
    movl %eax, (%edi)
    movl %edx, 4(%edi)
    addl $8, %edi
    decl %ecx
    jnz .Lprocess_install_fault_gate
    movl $(BOOT_LOAD_ADDRESS + (.Lprocess_syscall_entry - multiboot_header)), %eax
    call boot_timer_encode_gate
    orl $0x6000, %edx                # Only vector 0x80 is callable from CPL 3.
    movl %eax, BOOT_LOAD_ADDRESS + (boot_timer_idt + PROCESS_SYSCALL_VECTOR * 8 - multiboot_header)
    movl %edx, BOOT_LOAD_ADDRESS + (boot_timer_idt + PROCESS_SYSCALL_VECTOR * 8 + 4 - multiboot_header)

    movl $PROCESS_SLOTS, %edi
.Lprocess_initialize_slot:
    call .Lprocess_make_slot
    leal PROCESS_SLOT_BYTES(%esi), %edi
    cmpl $(PROCESS_SLOTS + PROCESS_SLOT_COUNT * PROCESS_SLOT_BYTES), %edi
    jb .Lprocess_initialize_slot
    movl $1, PROCESS_READY
    movl $1, %eax
    jmp .Lprocess_initialize_done
.Lprocess_initialize_unsupported:
    xorl %eax, %eax
.Lprocess_initialize_done:
    popfl
    popl %edi
    popl %esi
    popl %ebx
    ret
.Lprocess_initialize_ready:
    movl $1, %eax
    ret

# Preserve the kernel's physical addresses, including its high framebuffer,
# with supervisor-only 4 MiB identity mappings. Only the user's two 4 KiB
# pages are accessible from CPL 3; the rest of that PDE is unmapped.
.Lprocess_make_slot:
    movl %edi, %esi
    movl $0x83, %eax
    movl $1024, %ecx
.Lprocess_identity_page:
    stosl
    addl $0x00400000, %eax
    decl %ecx
    jnz .Lprocess_identity_page
    leal PROCESS_TABLE(%esi), %edi
    xorl %eax, %eax
    movl $(PROCESS_PAGE_BYTES / 4), %ecx
    rep stosl
    leal PROCESS_TABLE(%esi), %eax
    orl $7, %eax
    movl %eax, PROCESS_DIRECTORY + PROCESS_USER_DIRECTORY_INDEX * 4(%esi)
    leal PROCESS_CODE_PAGE(%esi), %eax
    orl $5, %eax                    # User, present, read-only.
    movl %eax, PROCESS_TABLE(%esi)
    leal PROCESS_STACK_PAGE(%esi), %eax
    orl $7, %eax                    # User, present, writable.
    movl %eax, PROCESS_TABLE + PROCESS_USER_STACK_INDEX * 4(%esi)
    ret

# EAX names three kernel-owned dwords: image pointer, byte count, entry
# offset. EDX chooses slot 0 or 1. Return EAX PID (zero if rejected), EDX
# outcome 0 exited / 1 fault / 2 timeout / 3 rejected, ECX status or vector.
boot_process_run:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    movl %edx, %esi
    call boot_process_initialize
    pushfl
    cli
    testl %eax, %eax
    jz .Lprocess_rejected
    cmpl $0, PROCESS_PID
    jne .Lprocess_rejected
    cmpl $PROCESS_FOREGROUND_COUNT, %esi
    jae .Lprocess_rejected
    movl %cr0, %eax
    testl $0x80000000, %eax
    jnz .Lprocess_rejected
    imull $PROCESS_SLOT_BYTES, %esi, %ebp
    addl $PROCESS_SLOTS, %ebp
    movl %ebx, %eax
    call .Lprocess_load_image
    testl %eax, %eax
    jz .Lprocess_rejected
    movl %ecx, PROCESS_IMAGE_BYTES
    leal 1(%esi), %ebx
    movl %ebx, PROCESS_PID
    movl $PROCESS_FOREGROUND_FRAME, %edi
    call .Lprocess_initial_frame
    movl %edi, %esi
    jmp .Lprocess_enter

# EAX descriptor, ECX NUL-terminated kernel name; EAX new PID or 0.
boot_process_start_background:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    movl %ecx, %esi
    call boot_process_initialize
    pushfl
    cli
    testl %eax, %eax
    jz .Lprocess_start_failed
    testl %esi, %esi
    jz .Lprocess_start_failed
    cmpl $0, PROCESS_PID
    jne .Lprocess_start_failed
    cmpl $0, PROCESS_NEXT_PID
    je .Lprocess_start_failed
    movl %cr0, %eax
    testl $0x80000000, %eax
    jnz .Lprocess_start_failed
    movl $PROCESS_BACKGROUNDS, %edi
    movl $(PROCESS_SLOTS + PROCESS_FOREGROUND_COUNT * PROCESS_SLOT_BYTES), %ebp
.Lprocess_find_free:
    cmpl $0, PROCESS_BG_PID(%edi)
    je .Lprocess_create_background
    addl $PROCESS_SLOT_BYTES, %ebp
    addl $PROCESS_BG_BYTES, %edi
    cmpl $(PROCESS_BACKGROUNDS + PROCESS_BACKGROUND_COUNT * PROCESS_BG_BYTES), %edi
    jb .Lprocess_find_free
.Lprocess_start_failed:
    xorl %eax, %eax
    jmp .Lprocess_return
.Lprocess_create_background:
    movl %ebx, %eax
    call .Lprocess_load_image
    testl %eax, %eax
    jz .Lprocess_start_failed
    movl %ecx, PROCESS_BG_IMAGE_BYTES(%edi)
    movl $0, PROCESS_BG_SLICES(%edi)
    addl $PROCESS_BG_FRAME, %edi
    call .Lprocess_initial_frame
    subl $PROCESS_BG_FRAME, %edi
    pushl %edi
    addl $PROCESS_BG_NAME, %edi
    movl $(PROCESS_BG_NAME_BYTES - 1), %ecx
.Lprocess_copy_name:
    lodsb
    stosb
    testb %al, %al
    jz .Lprocess_name_ready
    decl %ecx
    jnz .Lprocess_copy_name
    movb $0, (%edi)
.Lprocess_name_ready:
    popl %edi
    movl PROCESS_NEXT_PID, %eax
    movl %eax, PROCESS_BG_PID(%edi)
    incl PROCESS_NEXT_PID
    jns .Lprocess_return
    movl $0, PROCESS_NEXT_PID         # Exhausted signed PIDs never wrap or get recycled.
    jmp .Lprocess_return

# EAX slot index (0..PROCESS_BACKGROUND_COUNT-1). Returns EAX PID (zero if
# empty), EDX stable name pointer, ECX count of started time slices.
boot_process_background_info:
    cmpl $PROCESS_BACKGROUND_COUNT, %eax
    jae .Lprocess_no_background
    imull $PROCESS_BG_BYTES, %eax
    leal PROCESS_BACKGROUNDS(%eax), %edx
    movl PROCESS_BG_PID(%edx), %eax
    testl %eax, %eax
    jz .Lprocess_no_background
    movl PROCESS_BG_SLICES(%edx), %ecx
    leal PROCESS_BG_NAME(%edx), %edx
    ret
.Lprocess_no_background:
    xorl %eax, %eax
    xorl %edx, %edx
    xorl %ecx, %ecx
    ret

# EAX PID. A background process in ring 3 cannot be stopped through this
# API until the scheduler is back in ring 0 at the desktop safe point.
boot_process_stop_background:
    cmpl $3, %eax
    jb .Lprocess_stop_missing
    cmpl $0, PROCESS_PID
    jne .Lprocess_stop_missing
    movl $PROCESS_BACKGROUNDS, %edx
.Lprocess_stop_next:
    cmpl PROCESS_BG_PID(%edx), %eax
    je .Lprocess_stop_found
    addl $PROCESS_BG_BYTES, %edx
    cmpl $(PROCESS_BACKGROUNDS + PROCESS_BACKGROUND_COUNT * PROCESS_BG_BYTES), %edx
    jb .Lprocess_stop_next
.Lprocess_stop_missing:
    xorl %eax, %eax
    ret
.Lprocess_stop_found:
    movl $0, PROCESS_BG_PID(%edx)
    pushl %eax
    call boot_process_forget_background_output
    popl %eax
    call boot_process_window_close
    movl $1, %eax
    ret

# Run one round-robin slice. Registers have the same status convention as
# boot_process_run, plus EDX 4 for PIT preemption and ECX time slices started.
# No scheduled record yields all-zero results without touching syscall output.
boot_process_poll_background:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    pushfl
    cli
    cmpl $0, PROCESS_PID
    jne .Lprocess_poll_empty
    movl PROCESS_BACKGROUND_CURSOR, %ebx
    movl $PROCESS_BACKGROUND_COUNT, %ecx
.Lprocess_poll_next:
    imull $PROCESS_BG_BYTES, %ebx, %eax
    leal PROCESS_BACKGROUNDS(%eax), %edi
    movl PROCESS_BG_PID(%edi), %eax
    testl %eax, %eax
    jnz .Lprocess_poll_selected
    incl %ebx
    cmpl $PROCESS_BACKGROUND_COUNT, %ebx
    jb .Lprocess_poll_countdown
    xorl %ebx, %ebx
.Lprocess_poll_countdown:
    decl %ecx
    jnz .Lprocess_poll_next
.Lprocess_poll_empty:
    call .Lprocess_no_background
    jmp .Lprocess_return
.Lprocess_poll_selected:
    movl %cr0, %edx
    testl $0x80000000, %edx
    jnz .Lprocess_poll_empty
    movl %eax, PROCESS_PID
    movl %edi, PROCESS_ACTIVE_BACKGROUND
    movl PROCESS_BG_IMAGE_BYTES(%edi), %edx
    movl %edx, PROCESS_IMAGE_BYTES
    cmpl $0x7fffffff, PROCESS_BG_SLICES(%edi)
    je .Lprocess_poll_saturated
    incl PROCESS_BG_SLICES(%edi)
.Lprocess_poll_saturated:
    leal PROCESS_BG_FRAME(%edi), %esi
    leal PROCESS_FOREGROUND_COUNT(%ebx), %ebp
    imull $PROCESS_SLOT_BYTES, %ebp
    addl $PROCESS_SLOTS, %ebp
    incl %ebx
    cmpl $PROCESS_BACKGROUND_COUNT, %ebx
    jb .Lprocess_poll_cursor_ready
    xorl %ebx, %ebx
.Lprocess_poll_cursor_ready:
    movl %ebx, PROCESS_BACKGROUND_CURSOR

# EBP is the page directory, ESI the saved frame. The new mapping keeps
# source, destination, and the rest of the kernel stack supervisor-only.
.Lprocess_enter:
    call boot_process_reset_syscall_output
    movl PROCESS_TIMER_TICKS, %eax
    movl %eax, PROCESS_START_TICK
    movl %esp, PROCESS_HOST_ESP

    movl %cr4, %eax
    movl %eax, PROCESS_HOST_CR4
    andl $~0x002000a0, %eax         # Legacy PDEs, no global TLB or SMAP.
    orl $0x10, %eax                 # CR4.PSE
    movl %eax, %cr4
    movl %cr3, %eax
    movl %eax, PROCESS_HOST_CR3
    movl %ebp, %cr3
    movl %cr0, %eax
    movl %eax, PROCESS_HOST_CR0
    orl $0x80010008, %eax           # PG, WP and TS. No shared user FPU/SSE state.
    movl %eax, %cr0

    subl $PROCESS_FRAME_BYTES, %esp
    movl %esp, %edi
    movl $(PROCESS_FRAME_BYTES / 4), %ecx
    cld
    rep movsl
    jmp .Lprocess_resume_frame

# Validate and load a trusted image descriptor (EAX) into the selected
# slot (EBP), clearing stale code and stack first. EAX entry (0 on error),
# ECX length. Other callee-saved registers are preserved.
.Lprocess_load_image:
    testl %eax, %eax
    jz .Lprocess_invalid_image
    movl 4(%eax), %ecx
    testl %ecx, %ecx
    jz .Lprocess_invalid_image
    cmpl $PROCESS_PAGE_BYTES, %ecx
    ja .Lprocess_invalid_image
    movl 8(%eax), %edx
    cmpl %ecx, %edx
    jae .Lprocess_invalid_image
    movl (%eax), %eax
    testl %eax, %eax
    jz .Lprocess_invalid_image

    pushl %esi
    pushl %edi
    pushl %ecx
    movl %eax, %esi
    leal PROCESS_CODE_PAGE(%ebp), %edi
    movl $(2 * PROCESS_PAGE_BYTES / 4), %ecx
    xorl %eax, %eax
    cld
    rep stosl
    popl %ecx
    pushl %ecx
    leal PROCESS_CODE_PAGE(%ebp), %edi
    rep movsb
    leal PROCESS_USER_CODE(%edx), %eax
    popl %ecx
    popl %edi
    popl %esi
    ret
.Lprocess_invalid_image:
    xorl %eax, %eax
    ret

# EAX user entry and EDI frame. All initial GPRs are zero.
.Lprocess_initial_frame:
    movl %eax, %edx
    xorl %eax, %eax
    movl $(PROCESS_FRAME_BYTES / 4), %ecx
    pushl %edi
    rep stosl
    popl %edi
    movl $PROCESS_USER_SS, PROCESS_FRAME_GS(%edi)
    movl $PROCESS_USER_SS, PROCESS_FRAME_FS(%edi)
    movl $PROCESS_USER_SS, PROCESS_FRAME_ES(%edi)
    movl $PROCESS_USER_SS, PROCESS_FRAME_DS(%edi)
    movl %edx, PROCESS_FRAME_EIP(%edi)
    movl $PROCESS_USER_CS, PROCESS_FRAME_CS(%edi)
    movl $0x202, PROCESS_FRAME_FLAGS(%edi)     # IF on; IOPL, TF, DF and NT clear.
    movl $PROCESS_USER_STACK_END, PROCESS_FRAME_ESP(%edi)
    movl $PROCESS_USER_SS, PROCESS_FRAME_SS(%edi)
    ret

# EDX and ECX carry the outcome and status. Discard the trap frame, restore
# the former CPU mapping, and return on the suspended kernel call stack.
.Lprocess_finish:
    cli
    cld
    process_kernel_segments
    cmpl $PROCESS_BACKGROUND_PREEMPTED, %edx
    je .Lprocess_keep_background
    movl PROCESS_ACTIVE_BACKGROUND, %eax
    testl %eax, %eax
    jz .Lprocess_keep_background
    movl $0, PROCESS_BG_PID(%eax)
    pushl %ecx
    pushl %edx
    movl PROCESS_PID, %eax
    call boot_process_window_close
    popl %edx
    popl %ecx
.Lprocess_keep_background:
    movl $0, PROCESS_ACTIVE_BACKGROUND
    call .Lprocess_restore_mapping
    movl PROCESS_PID, %eax
    movl $0, PROCESS_PID
    movl PROCESS_HOST_ESP, %esp
    jmp .Lprocess_return
.Lprocess_rejected:
    xorl %eax, %eax
    movl $3, %edx
    xorl %ecx, %ecx
.Lprocess_return:
    popfl
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lprocess_restore_mapping:
    movl PROCESS_HOST_CR0, %eax
    movl %eax, %cr0
    movl PROCESS_HOST_CR3, %eax
    movl %eax, %cr3
    movl PROCESS_HOST_CR4, %eax
    movl %eax, %cr4
    ret

# Timer has acknowledged the IRQ and saved EAX and DS. Only a user frame
# reaches this continuation, so kernel work cannot be interrupted halfway.
boot_process_timer_interrupt:
    cmpl $0, PROCESS_PID
    je .Lprocess_kernel_fault
    movl PROCESS_TIMER_TICKS, %eax
    subl PROCESS_START_TICK, %eax
    andl $0x7fffffff, %eax           # The timer wraps at 2^31.
    cmpl $0, PROCESS_ACTIVE_BACKGROUND
    jne .Lprocess_check_background_slice
    cmpl $PROCESS_MAX_TICKS, %eax
    jb boot_timer_restore_irq
    movl $2, %edx
    xorl %ecx, %ecx
    jmp .Lprocess_finish
.Lprocess_check_background_slice:
    cmpl $PROCESS_SLICE_TICKS, %eax
    jb boot_timer_restore_irq
    # Undo the timer's scratch saves, then preserve the complete original
    # context in supervisor memory. DS can be null until replaced below.
    pop %ds
    popl %eax
    process_save_user_frame
    movl PROCESS_ACTIVE_BACKGROUND, %edx
    movl %esp, %esi
    leal PROCESS_BG_FRAME(%edx), %edi
    movl $(PROCESS_FRAME_BYTES / 4), %ecx
    rep movsl
    movl PROCESS_BG_SLICES(%edx), %ecx
    movl $PROCESS_BACKGROUND_PREEMPTED, %edx
    jmp .Lprocess_finish

# By the time the callback runs, the original segment selectors and every
# user GPR are saved. It can change EAX on resume, or report a normal exit.
.Lprocess_syscall_entry:
    process_save_user_frame
    cmpl $0, PROCESS_PID
    je .Lprocess_kernel_fault
    movl PROCESS_FRAME_CS(%esp), %eax
    andl $3, %eax
    cmpl $3, %eax
    jne .Lprocess_kernel_fault
    movl PROCESS_FRAME_EAX(%esp), %eax
    movl PROCESS_FRAME_EBX(%esp), %ebx
    movl PROCESS_FRAME_ECX(%esp), %ecx
    movl PROCESS_FRAME_EDX(%esp), %edx
    call boot_process_syscall
    testl %edx, %edx
    jne .Lprocess_syscall_exit
    movl %eax, PROCESS_FRAME_EAX(%esp)
.Lprocess_resume_frame:
    pop %gs
    pop %fs
    pop %es
    pop %ds
    popal
    iretl
.Lprocess_syscall_exit:
    xorl %edx, %edx
    jmp .Lprocess_finish

# Normalize exceptions to [vector, error, EIP, CS, ...]. User faults end the
# active process; a kernel fault still takes the existing fatal handler.
.macro process_exception vector, error_code=0
.Lprocess_exception_\vector:
.if !\error_code
    pushl $0
.endif
    pushl $\vector
    jmp .Lprocess_exception_entry
.endm

.irp vector, 0,1,2,3,4,5,6,7,9,15,16,18,19,20,22,23,24,25,26,27,28,31
    process_exception \vector
.endr
.irp vector, 8,10,11,12,13,14,17,21,29,30
    process_exception \vector, 1
.endr

.Lprocess_exception_entry:
    cld
    process_kernel_segments
    cmpl $0, PROCESS_PID
    je .Lprocess_kernel_fault
    movl 12(%esp), %eax
    andl $3, %eax
    cmpl $3, %eax
    jne .Lprocess_kernel_fault
    movl (%esp), %ecx
    movl $1, %edx
    jmp .Lprocess_finish
.Lprocess_kernel_fault:
    cli
    cld
    process_kernel_segments
    cmpl $0, PROCESS_PID
    je boot_timer_fault
    call .Lprocess_restore_mapping
    movl $0, PROCESS_PID
    jmp boot_timer_fault

# ESI and ECX are an active user's address and byte count. Accept zero-length
# spans without dereferencing any pointer. A nonempty span must stay wholly
# within the loaded image (read) or one stack page (read/write).
boot_process_validate_read:
    pushl %edx
    cmpl $0, PROCESS_PID
    je .Lprocess_invalid_span
    testl %ecx, %ecx
    jz .Lprocess_valid_span
    cmpl $PROCESS_USER_CODE, %esi
    jb .Lprocess_invalid_span
    movl PROCESS_IMAGE_BYTES, %edx
    addl $PROCESS_USER_CODE, %edx
    cmpl %edx, %esi
    jae .Lprocess_check_stack
    jmp .Lprocess_check_span

boot_process_validate_write:
    pushl %edx
    cmpl $0, PROCESS_PID
    je .Lprocess_invalid_span
    testl %ecx, %ecx
    jz .Lprocess_valid_span
.Lprocess_check_stack:
    cmpl $PROCESS_USER_STACK, %esi
    jb .Lprocess_invalid_span
    cmpl $PROCESS_USER_STACK_END, %esi
    jae .Lprocess_invalid_span
    movl $PROCESS_USER_STACK_END, %edx
.Lprocess_check_span:
    subl %esi, %edx
    cmpl %edx, %ecx
    ja .Lprocess_invalid_span
.Lprocess_valid_span:
    movl $1, %eax
    popl %edx
    ret
.Lprocess_invalid_span:
    xorl %eax, %eax
    popl %edx
    ret

boot_process_current_pid:
    movl PROCESS_PID, %eax
    ret

# Kernel diagnostic: read the first word of the physical stack page actually
# named by the selected PTE. No information is exposed by a user syscall.
boot_process_stack_word:
    cmpl $PROCESS_FOREGROUND_COUNT, %eax
    jae .Lprocess_stack_unavailable
    cmpl $0, PROCESS_READY
    je .Lprocess_stack_unavailable
    imull $PROCESS_SLOT_BYTES, %eax
    movl PROCESS_SLOTS + PROCESS_TABLE + PROCESS_USER_STACK_INDEX * 4(%eax), %eax
    andl $0xfffff000, %eax
    movl (%eax), %eax
    ret
.Lprocess_stack_unavailable:
    xorl %eax, %eax
    ret

.balign 4
.Lprocess_exception_entries:
.irp vector, 0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31
    .long .Lprocess_exception_\vector - multiboot_header
.endr
.Lprocess_host_esp: .long 0
.Lprocess_host_cr0: .long 0
.Lprocess_host_cr3: .long 0
.Lprocess_host_cr4: .long 0
.Lprocess_ready: .long 0
.Lprocess_pid: .long 0
.Lprocess_start_tick: .long 0
.Lprocess_image_bytes: .long 0
.Lprocess_active_background: .long 0
.Lprocess_background_cursor: .long 0
.Lprocess_next_pid: .long 3
.Lprocess_backgrounds: .zero PROCESS_BACKGROUND_COUNT * PROCESS_BG_BYTES
.Lprocess_foreground_frame: .zero PROCESS_FRAME_BYTES

.balign 16
.Lprocess_tss: .zero PROCESS_TSS_BYTES
.balign 16
.Lprocess_trap_stack: .zero PROCESS_TRAP_STACK_BYTES
.Lprocess_trap_top:

.balign PROCESS_PAGE_BYTES
.Lprocess_slots: .zero PROCESS_SLOT_COUNT * PROCESS_SLOT_BYTES
