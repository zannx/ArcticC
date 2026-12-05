.set BOOT_MULTIBOOT_MAGIC, 0x2badb002
.set BOOT_MBI_FLAGS, 0
.set BOOT_MBI_CMDLINE, 16
.set BOOT_MBI_MODS_COUNT, 20
.set BOOT_MBI_MAP_LENGTH, 44
.set BOOT_MBI_MAP_ADDR, 48
.set BOOT_MBI_LOADER_NAME, 64
.set BOOT_MBI_HAS_CMDLINE, (1 << 2)
.set BOOT_MBI_HAS_MODULES, (1 << 3)
.set BOOT_MBI_HAS_MAP, (1 << 6)
.set BOOT_MBI_HAS_LOADER_NAME, (1 << 9)
.set BOOT_MBI_BASE_FLAGS, (0x03 | BOOT_MBI_HAS_CMDLINE | BOOT_MBI_HAS_MODULES | BOOT_MBI_HAS_MAP | BOOT_MBI_HAS_LOADER_NAME)
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
.set BOOT_MBI_MAX_SIZE, 118
.set BOOT_MBI_HAS_FRAMEBUFFER, (1 << 12)
.set BOOT_MBI_FRAMEBUFFER_ADDRESS, 88
.set BOOT_MBI_FRAMEBUFFER_PITCH, 96
.set BOOT_MBI_FRAMEBUFFER_WIDTH, 100
.set BOOT_MBI_FRAMEBUFFER_HEIGHT, 104
.set BOOT_MBI_FRAMEBUFFER_FORMAT, 108
.set BOOT_MBI_FRAMEBUFFER_COLORS, 110
.set BOOT_MBI_FRAMEBUFFER_ALIGNED_COLORS, 112
.set BOOT_MBI_KNOWN_FLAGS, (BOOT_MBI_BASE_FLAGS | BOOT_MBI_HAS_FRAMEBUFFER)
.else
.set BOOT_MBI_MAX_SIZE, 116
.set BOOT_MBI_KNOWN_FLAGS, BOOT_MBI_BASE_FLAGS
.endif
.set BOOT_MAP_MAX_BYTES, 65536
.set BOOT_STRING_MAX_BYTES, 4096
.set BOOT_REGION_BASE_LOW, 4
.set BOOT_REGION_BASE_HIGH, 8
.set BOOT_REGION_LENGTH_LOW, 12
.set BOOT_REGION_LENGTH_HIGH, 16
.set BOOT_REGION_TYPE, 20
.set BOOT_REGION_AVAILABLE, 1
.set BOOT_RAM_LIMIT, 0x80000000
.set BOOT_HEAP_ALIGNMENT, 16
.set BOOT_BUFFER_SLOT_COUNT, 256
.set BOOT_BUFFER_SLOT_BITS, 8
.set BOOT_BUFFER_SLOT_MASK, (BOOT_BUFFER_SLOT_COUNT - 1)
.set BOOT_BUFFER_GENERATION_MAX, 0x00ffffff
.set BOOT_BUFFER_BLOCK_SIZE, 0
.set BOOT_BUFFER_BLOCK_LENGTH, 4
.set BOOT_BUFFER_BLOCK_NEXT, BOOT_BUFFER_BLOCK_LENGTH
.set BOOT_BUFFER_HEADER, 8
.set BOOT_BUFFER_OVERHEAD, BOOT_BUFFER_HEADER + BOOT_HEAP_ALIGNMENT - 1

.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
# Capture a direct BGRX mode while the original Multiboot registers are live.
boot_capture_framebuffer:
    pushal
    cmpl $BOOT_MULTIBOOT_MAGIC, %eax
    jne .Lboot_framebuffer_done
    testl %ebx, %ebx
    jz .Lboot_framebuffer_done
    cmpl $(BOOT_RAM_LIMIT - BOOT_MBI_MAX_SIZE), %ebx
    ja .Lboot_framebuffer_done
    testl $BOOT_MBI_HAS_FRAMEBUFFER, BOOT_MBI_FLAGS(%ebx)
    jz .Lboot_framebuffer_done
    cmpw $0x0120, BOOT_MBI_FRAMEBUFFER_FORMAT(%ebx)
    jne .Lboot_framebuffer_done
    cmpl $0x08080810, BOOT_MBI_FRAMEBUFFER_COLORS(%ebx)
    jne .Lboot_framebuffer_aligned_colors
    cmpw $0x0800, BOOT_MBI_FRAMEBUFFER_COLORS+4(%ebx)
    je .Lboot_framebuffer_color_ready

.Lboot_framebuffer_aligned_colors:
    # Limine and loaders that align the color union insert two zero bytes.
    cmpw $0, BOOT_MBI_FRAMEBUFFER_COLORS(%ebx)
    jne .Lboot_framebuffer_done
    cmpl $0x08080810, BOOT_MBI_FRAMEBUFFER_ALIGNED_COLORS(%ebx)
    jne .Lboot_framebuffer_done
    cmpw $0x0800, BOOT_MBI_FRAMEBUFFER_ALIGNED_COLORS+4(%ebx)
    jne .Lboot_framebuffer_done
.Lboot_framebuffer_color_ready:
    cmpl $0, BOOT_MBI_FRAMEBUFFER_ADDRESS+4(%ebx)
    jne .Lboot_framebuffer_done
    movl BOOT_MBI_FRAMEBUFFER_ADDRESS(%ebx), %esi
    testl $3, %esi
    jnz .Lboot_framebuffer_done
    cmpl $(BOOT_LOAD_ADDRESS + (boot_image_end - multiboot_header)), %esi
    jb .Lboot_framebuffer_done
    movl BOOT_MBI_FRAMEBUFFER_WIDTH(%ebx), %ecx
    testl %ecx, %ecx
    jz .Lboot_framebuffer_done
    cmpl $0x3fffffff, %ecx
    ja .Lboot_framebuffer_done
    shll $2, %ecx
    movl BOOT_MBI_FRAMEBUFFER_PITCH(%ebx), %eax
    testl $3, %eax
    jnz .Lboot_framebuffer_done
    cmpl %ecx, %eax
    jb .Lboot_framebuffer_done
    mull BOOT_MBI_FRAMEBUFFER_HEIGHT(%ebx)
    testl %edx, %edx
    jnz .Lboot_framebuffer_done
    testl %eax, %eax
    jz .Lboot_framebuffer_done
    addl %esi, %eax
    jc .Lboot_framebuffer_done
    movl %eax, %edi

    # Keep the loader's information block and retained memory map untouched.
    leal BOOT_MBI_MAX_SIZE(%ebx), %ecx
    cmpl %ecx, %esi
    jae .Lboot_framebuffer_check_map
    cmpl %ebx, %edi
    ja .Lboot_framebuffer_done
.Lboot_framebuffer_check_map:
    testl $BOOT_MBI_HAS_MAP, BOOT_MBI_FLAGS(%ebx)
    jz .Lboot_framebuffer_save
    movl BOOT_MBI_MAP_ADDR(%ebx), %ecx
    movl %ecx, %eax
    addl BOOT_MBI_MAP_LENGTH(%ebx), %eax
    jc .Lboot_framebuffer_done
    cmpl %eax, %esi
    jae .Lboot_framebuffer_save
    cmpl %ecx, %edi
    ja .Lboot_framebuffer_done
.Lboot_framebuffer_save:
    movl %esi, BOOT_LOAD_ADDRESS + (boot_framebuffer_address - multiboot_header)
    movl %edi, BOOT_LOAD_ADDRESS + (boot_framebuffer_end - multiboot_header)
    movl BOOT_MBI_FRAMEBUFFER_PITCH(%ebx), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_framebuffer_pitch - multiboot_header)
    movl BOOT_MBI_FRAMEBUFFER_WIDTH(%ebx), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_framebuffer_width - multiboot_header)
    movl BOOT_MBI_FRAMEBUFFER_HEIGHT(%ebx), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_framebuffer_height - multiboot_header)
.Lboot_framebuffer_done:
    popal
    ret
.endif

# EAX and EBX are the original Multiboot magic and information pointer. Keep
# the validated map even when no bank can safely serve allocations.
boot_memory_init:
    pushal
    cmpl $BOOT_MULTIBOOT_MAGIC, %eax
    jne boot_memory_init_done
    testl %ebx, %ebx
    jz boot_memory_init_done
    cmpl $(BOOT_RAM_LIMIT - BOOT_MBI_MAX_SIZE), %ebx
    ja boot_memory_init_done
    movl %ebx, %ebp
    testl $BOOT_MBI_HAS_MAP, BOOT_MBI_FLAGS(%ebp)
    jz boot_memory_init_done
    movl BOOT_MBI_MAP_ADDR(%ebp), %esi
    movl BOOT_MBI_MAP_LENGTH(%ebp), %eax
    testl %esi, %esi
    jz boot_memory_init_done
    cmpl $24, %eax
    jb boot_memory_init_done
    cmpl $BOOT_MAP_MAX_BYTES, %eax
    ja boot_memory_init_done
    movl %esi, %edi
    addl %eax, %edi
    jc boot_memory_init_done
    cmpl $BOOT_RAM_LIMIT, %edi
    ja boot_memory_init_done

boot_memory_validate_record:
    movl %edi, %ecx
    subl %esi, %ecx
    cmpl $24, %ecx
    jb boot_memory_init_done
    movl (%esi), %eax
    cmpl $20, %eax
    jb boot_memory_init_done
    subl $4, %ecx
    cmpl %ecx, %eax
    ja boot_memory_init_done
    # Ensure full-width end addresses are representable before printing them.
    movl BOOT_REGION_BASE_LOW(%esi), %ecx
    movl BOOT_REGION_BASE_HIGH(%esi), %edx
    addl BOOT_REGION_LENGTH_LOW(%esi), %ecx
    adcl BOOT_REGION_LENGTH_HIGH(%esi), %edx
    jc boot_memory_init_done
    leal 4(%esi,%eax), %esi
    cmpl %edi, %esi
    jne boot_memory_validate_record

    movl BOOT_MBI_MAP_ADDR(%ebp), %eax
    movl %eax, BOOT_LOAD_ADDRESS + (boot_map_begin - multiboot_header)
    movl %edi, BOOT_LOAD_ADDRESS + (boot_map_end - multiboot_header)
    movl BOOT_MBI_FLAGS(%ebp), %ebx
    # Other Multiboot flags may identify additional areas we cannot reserve.
    testl $(~BOOT_MBI_KNOWN_FLAGS), %ebx
    jnz boot_memory_init_done
    testl $BOOT_MBI_HAS_MODULES, %ebx
    jz boot_memory_find_floor
    cmpl $0, BOOT_MBI_MODS_COUNT(%ebp)
    jne boot_memory_init_done

boot_memory_find_floor:
    # Exclude the full kernel image (including stack), Multiboot information
    # block, firmware map and any strings the loader placed in guest RAM.
    movl $(BOOT_LOAD_ADDRESS + (boot_image_end - multiboot_header)), %edi
    leal BOOT_MBI_MAX_SIZE(%ebp), %eax
    call boot_memory_raise_floor
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    # Retain the original Multiboot2 tags as well as the normalized handoff.
    movl BOOT_LOAD_ADDRESS + (boot_multiboot2_info_end - multiboot_header), %eax
    call boot_memory_raise_floor
.endif
    movl BOOT_LOAD_ADDRESS + (boot_map_end - multiboot_header), %eax
    call boot_memory_raise_floor
    testl $BOOT_MBI_HAS_CMDLINE, %ebx
    jz boot_memory_check_loader_name
    movl BOOT_MBI_CMDLINE(%ebp), %eax
    call boot_memory_string_end
    testl %eax, %eax
    jz boot_memory_init_done
    call boot_memory_raise_floor
boot_memory_check_loader_name:
    testl $BOOT_MBI_HAS_LOADER_NAME, %ebx
    jz boot_memory_choose_bank
    movl BOOT_MBI_LOADER_NAME(%ebp), %eax
    call boot_memory_string_end
    testl %eax, %eax
    jz boot_memory_init_done
    call boot_memory_raise_floor

boot_memory_choose_bank:
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    testl $BOOT_MBI_HAS_FRAMEBUFFER, %ebx
    jz .Lboot_memory_framebuffer_reserved
    movl BOOT_LOAD_ADDRESS + (boot_framebuffer_address - multiboot_header), %eax
    testl %eax, %eax
    jz boot_memory_init_done
    cmpl $BOOT_RAM_LIMIT, %eax
    jae .Lboot_memory_framebuffer_reserved
    movl BOOT_LOAD_ADDRESS + (boot_framebuffer_end - multiboot_header), %eax
    call boot_memory_raise_floor
.Lboot_memory_framebuffer_reserved:
.endif
    cmpl $BOOT_RAM_LIMIT, %edi
    jae boot_memory_init_done
    movl %edi, %ebp
    movl BOOT_LOAD_ADDRESS + (boot_map_begin - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_map_end - multiboot_header), %edi
    xorl %edx, %edx
boot_memory_choose_record:
    cmpl $BOOT_REGION_AVAILABLE, BOOT_REGION_TYPE(%esi)
    jne boot_memory_choose_next
    cmpl $0, BOOT_REGION_BASE_HIGH(%esi)
    jne boot_memory_choose_next
    movl BOOT_REGION_BASE_LOW(%esi), %ebx
    cmpl $BOOT_RAM_LIMIT, %ebx
    jae boot_memory_choose_next
    cmpl %ebp, %ebx
    jae boot_memory_align_start
    movl %ebp, %ebx
boot_memory_align_start:
    addl $(BOOT_HEAP_ALIGNMENT - 1), %ebx
    andl $(-BOOT_HEAP_ALIGNMENT), %ebx
    call boot_memory_low_end
    cmpl %ebx, %ecx
    jbe boot_memory_choose_next
    movl %ecx, %eax
    subl %ebx, %eax
    cmpl %edx, %eax
    jbe boot_memory_choose_next
    movl %eax, %edx
    movl %ebx, BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header)
    movl %ecx, BOOT_LOAD_ADDRESS + (boot_heap_end - multiboot_header)
boot_memory_choose_next:
    movl (%esi), %eax
    leal 4(%esi,%eax), %esi
    cmpl %edi, %esi
    jne boot_memory_choose_record
    testl %edx, %edx
    jz boot_memory_init_done

    # Disable allocation if firmware marks part of the selected bank reserved
    # in any other record. The original map remains available for diagnostics.
    movl BOOT_LOAD_ADDRESS + (boot_map_begin - multiboot_header), %esi
    movl BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header), %ebx
    movl BOOT_LOAD_ADDRESS + (boot_heap_end - multiboot_header), %edx
boot_memory_check_record:
    cmpl $BOOT_REGION_AVAILABLE, BOOT_REGION_TYPE(%esi)
    je boot_memory_check_next
    cmpl $0, BOOT_REGION_BASE_HIGH(%esi)
    jne boot_memory_check_next
    cmpl %edx, BOOT_REGION_BASE_LOW(%esi)
    jae boot_memory_check_next
    movl BOOT_REGION_LENGTH_LOW(%esi), %eax
    orl BOOT_REGION_LENGTH_HIGH(%esi), %eax
    jz boot_memory_check_next
    call boot_memory_low_end
    cmpl %ebx, %ecx
    ja boot_memory_disable_heap
boot_memory_check_next:
    movl (%esi), %eax
    leal 4(%esi,%eax), %esi
    cmpl %edi, %esi
    jne boot_memory_check_record
    jmp boot_memory_init_done
boot_memory_disable_heap:
    movl $0, BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header)
    movl $0, BOOT_LOAD_ADDRESS + (boot_heap_end - multiboot_header)
boot_memory_init_done:
    popal
    ret

# EDI is the exclusive end of currently reserved low memory.
boot_memory_raise_floor:
    cmpl %edi, %eax
    jbe boot_memory_floor_done
    movl %eax, %edi
boot_memory_floor_done:
    ret

# ESI addresses a validated region with a 32-bit base. Return its end in ECX,
# clamped to the signed pointer range. Clobbers EAX.
boot_memory_low_end:
    movl BOOT_REGION_BASE_LOW(%esi), %ecx
    xorl %eax, %eax
    addl BOOT_REGION_LENGTH_LOW(%esi), %ecx
    adcl BOOT_REGION_LENGTH_HIGH(%esi), %eax
    jnz boot_memory_clamp_end
    cmpl $BOOT_RAM_LIMIT, %ecx
    jbe boot_memory_low_end_done
boot_memory_clamp_end:
    movl $BOOT_RAM_LIMIT, %ecx
boot_memory_low_end_done:
    ret

# EAX is a loader string pointer. Return its exclusive end, or zero when
# there is no NUL terminator within a bounded part of an available bank.
boot_memory_string_end:
    pushl %esi
    movl %eax, %edx
    testl %edx, %edx
    jz boot_memory_string_failure
    movl BOOT_LOAD_ADDRESS + (boot_map_begin - multiboot_header), %esi
boot_memory_string_record:
    cmpl $BOOT_REGION_AVAILABLE, BOOT_REGION_TYPE(%esi)
    jne boot_memory_string_next
    cmpl $0, BOOT_REGION_BASE_HIGH(%esi)
    jne boot_memory_string_next
    cmpl BOOT_REGION_BASE_LOW(%esi), %edx
    jb boot_memory_string_next
    call boot_memory_low_end
    cmpl %ecx, %edx
    jb boot_memory_string_scan
boot_memory_string_next:
    movl (%esi), %eax
    leal 4(%esi,%eax), %esi
    cmpl BOOT_LOAD_ADDRESS + (boot_map_end - multiboot_header), %esi
    jne boot_memory_string_record
    jmp boot_memory_string_failure
boot_memory_string_scan:
    movl %edx, %eax
    addl $BOOT_STRING_MAX_BYTES, %edx
    cmpl %edx, %ecx
    jbe boot_memory_string_byte
    movl %edx, %ecx
boot_memory_string_byte:
    cmpb $0, (%eax)
    leal 1(%eax), %eax
    je boot_memory_string_done
    cmpl %ecx, %eax
    jb boot_memory_string_byte
boot_memory_string_failure:
    xorl %eax, %eax
boot_memory_string_done:
    popl %esi
    ret

# EAX is a signed byte count and EDX its tag. Return an aligned address, or
# null for invalid counts and exhaustion. Only this routine advances the heap.
boot_allocate:
    cmpl $BOOT_INT, %edx
    jne boot_memory_null
    testl %eax, %eax
    jle boot_memory_null
    movl BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header), %ecx
    testl %ecx, %ecx
    jz boot_memory_null
    addl %ecx, %eax
    jc boot_memory_null
    addl $(BOOT_HEAP_ALIGNMENT - 1), %eax
    jc boot_memory_null
    andl $(-BOOT_HEAP_ALIGNMENT), %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_heap_end - multiboot_header), %eax
    ja boot_memory_null
    movl %eax, BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header)
    movl %ecx, %eax
    ret

boot_memory_null:
    xorl %eax, %eax
    movl $BOOT_NULL, %edx
    ret

# Report the largest allocation the current arena can accept. The cursor is
# already aligned, so only discard an incomplete alignment unit at the end.
boot_memory_available:
    movl BOOT_LOAD_ADDRESS + (boot_heap_end - multiboot_header), %eax
    subl BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header), %eax
    andl $(-BOOT_HEAP_ALIGNMENT), %eax
    movl $BOOT_INT, %edx
    ret

# Internal kernel callers can borrow uninitialized, aligned bytes without
# exposing a handle. EAX holds the requested size or the borrowed pointer.
boot_scratch_take:
    testl %eax, %eax
    jz boot_memory_null
    cmpl $(0x7fffffff - 2 * BOOT_HEAP_ALIGNMENT + 1), %eax
    ja boot_memory_null
    addl $(2 * BOOT_HEAP_ALIGNMENT - 1), %eax
    andl $(-BOOT_HEAP_ALIGNMENT), %eax
    call .Lbuffer_take_block
    testl %eax, %eax
    jz boot_memory_null
    addl $BOOT_HEAP_ALIGNMENT, %eax
    ret

boot_scratch_release:
    subl $BOOT_HEAP_ALIGNMENT, %eax
    jmp .Lbuffer_return_block

# A buffer handle encodes a slot index and generation. Active blocks track
# capacity and length separately so edits can reuse larger released spans.
boot_buffer_allocate:
    cmpl $BOOT_INT, 4(%esp)
    jne boot_memory_null
    movl 8(%esp), %eax
    cmpl $(0x7fffffff - BOOT_BUFFER_OVERHEAD), %eax
    ja boot_memory_null
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    call .Lbuffer_find_slot
    cmpl $-1, %eax
    je .Lbuffer_allocate_failed
    movl %eax, %esi
    leal BOOT_BUFFER_OVERHEAD(%ebx), %eax
    andl $(-BOOT_HEAP_ALIGNMENT), %eax
    call .Lbuffer_take_block
    testl %eax, %eax
    jz .Lbuffer_allocate_failed

    movl %eax, BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header)(,%esi,8)
    movl %ebx, BOOT_BUFFER_BLOCK_LENGTH(%eax)
    leal BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header) + 4(,%esi,8), %ecx
    incl (%ecx)
    movl (%ecx), %edx
    shll $BOOT_BUFFER_SLOT_BITS, %edx
    orl %esi, %edx
    movl %ebx, %ecx
    leal BOOT_BUFFER_HEADER(%eax), %edi
    xorl %eax, %eax
    cld
    rep stosb
    movl %edx, %eax
    movl $BOOT_BUFFER, %edx
.Lbuffer_allocate_done:
    popl %edi
    popl %esi
    popl %ebx
    ret
.Lbuffer_allocate_failed:
    xorl %eax, %eax
    movl $BOOT_NULL, %edx
    jmp .Lbuffer_allocate_done

boot_buffer_available:
    call .Lbuffer_find_slot
    cmpl $-1, %eax
    je .Lbuffer_available_none
    call boot_memory_available
    movl BOOT_LOAD_ADDRESS + (boot_buffer_free - multiboot_header), %ecx
.Lbuffer_available_scan:
    testl %ecx, %ecx
    jz .Lbuffer_available_capacity
    cmpl BOOT_BUFFER_BLOCK_SIZE(%ecx), %eax
    cmovbl BOOT_BUFFER_BLOCK_SIZE(%ecx), %eax
    movl BOOT_BUFFER_BLOCK_NEXT(%ecx), %ecx
    jmp .Lbuffer_available_scan
.Lbuffer_available_capacity:
    subl $BOOT_BUFFER_HEADER, %eax
    jnc .Lbuffer_available_done
.Lbuffer_available_none:
    xorl %eax, %eax
.Lbuffer_available_done:
    movl $BOOT_INT, %edx
    ret

boot_buffer_length:
    cmpl $BOOT_BUFFER, 4(%esp)
    jne boot_memory_null
    movl 8(%esp), %eax
    call .Lbuffer_resolve
    testl %eax, %eax
    jz boot_memory_null
    movl BOOT_BUFFER_BLOCK_LENGTH(%eax), %eax
    movl $BOOT_INT, %edx
    ret

boot_buffer_read_byte:
    cmpl $BOOT_BUFFER, 4(%esp)
    jne boot_memory_null
    cmpl $BOOT_INT, 12(%esp)
    jne boot_memory_null
    movl 8(%esp), %eax
    call .Lbuffer_resolve
    testl %eax, %eax
    jz boot_memory_null
    movl 16(%esp), %ecx
    cmpl BOOT_BUFFER_BLOCK_LENGTH(%eax), %ecx
    jae boot_memory_null
    movzbl BOOT_BUFFER_HEADER(%eax,%ecx), %eax
    movl $BOOT_INT, %edx
    ret

boot_buffer_write_byte:
    cmpl $BOOT_BUFFER, 4(%esp)
    jne .Lbuffer_false
    cmpl $BOOT_INT, 12(%esp)
    jne .Lbuffer_false
    cmpl $BOOT_INT, 20(%esp)
    jne .Lbuffer_false
    movl 8(%esp), %eax
    call .Lbuffer_resolve
    testl %eax, %eax
    jz .Lbuffer_false
    movl 16(%esp), %ecx
    movl 24(%esp), %edx
    cmpl BOOT_BUFFER_BLOCK_LENGTH(%eax), %ecx
    jae .Lbuffer_false
    cmpl $255, %edx
    ja .Lbuffer_false
    movb %dl, BOOT_BUFFER_HEADER(%eax,%ecx)
    jmp .Lbuffer_true

boot_buffer_release:
    cmpl $BOOT_BUFFER, 4(%esp)
    jne .Lbuffer_false
    movl 8(%esp), %eax
    call .Lbuffer_resolve
    testl %eax, %eax
    jz .Lbuffer_false
    movl $0, BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header)(,%ecx,8)
    call .Lbuffer_return_block
    jmp .Lbuffer_true

# Copy validates both ranges before writing any byte. Subtract the offset
# before comparing the count, since offset + count could wrap a 32-bit word.
boot_buffer_copy:
    pushl %ebp
    movl %esp, %ebp
    pushl %esi
    pushl %edi
    cmpl $BOOT_BUFFER, 8(%ebp)
    jne .Lbuffer_copy_failed
    cmpl $BOOT_INT, 16(%ebp)
    jne .Lbuffer_copy_failed
    cmpl $BOOT_BUFFER, 24(%ebp)
    jne .Lbuffer_copy_failed
    cmpl $BOOT_INT, 32(%ebp)
    jne .Lbuffer_copy_failed
    cmpl $BOOT_INT, 40(%ebp)
    jne .Lbuffer_copy_failed

    movl 12(%ebp), %eax
    call .Lbuffer_resolve
    testl %eax, %eax
    jz .Lbuffer_copy_failed
    movl %eax, %edi
    movl 28(%ebp), %eax
    call .Lbuffer_resolve
    testl %eax, %eax
    jz .Lbuffer_copy_failed
    movl %eax, %esi
    movl 44(%ebp), %ecx

    movl 20(%ebp), %eax
    movl BOOT_BUFFER_BLOCK_LENGTH(%edi), %edx
    subl %eax, %edx
    jc .Lbuffer_copy_failed
    cmpl %edx, %ecx
    ja .Lbuffer_copy_failed
    leal BOOT_BUFFER_HEADER(%edi,%eax), %edi

    movl 36(%ebp), %eax
    movl BOOT_BUFFER_BLOCK_LENGTH(%esi), %edx
    subl %eax, %edx
    jc .Lbuffer_copy_failed
    cmpl %edx, %ecx
    ja .Lbuffer_copy_failed
    leal BOOT_BUFFER_HEADER(%esi,%eax), %esi

    testl %ecx, %ecx
    jz .Lbuffer_copy_done
    cmpl %esi, %edi
    jbe .Lbuffer_copy_forward
    movl %edi, %eax
    subl %esi, %eax
    cmpl %ecx, %eax
    jae .Lbuffer_copy_forward
    # A destination inside the source must be copied from the end.
.Lbuffer_copy_backward:
    movb -1(%esi,%ecx), %al
    movb %al, -1(%edi,%ecx)
    decl %ecx
    jnz .Lbuffer_copy_backward
    jmp .Lbuffer_copy_done
.Lbuffer_copy_forward:
    cld
    rep movsb
.Lbuffer_copy_done:
    popl %edi
    popl %esi
    popl %ebp
.Lbuffer_true:
    movl $1, %eax
    movl $BOOT_BOOL, %edx
    ret
.Lbuffer_copy_failed:
    popl %edi
    popl %esi
    popl %ebp
.Lbuffer_false:
    xorl %eax, %eax
    movl $BOOT_BOOL, %edx
    ret

# A retired slot never wraps its generation and can never revive an old token.
.Lbuffer_find_slot:
    xorl %eax, %eax
.Lbuffer_find_next_slot:
    cmpl $0, BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header)(,%eax,8)
    jne .Lbuffer_skip_slot
    cmpl $BOOT_BUFFER_GENERATION_MAX, BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header) + 4(,%eax,8)
    jb .Lbuffer_slot_found
.Lbuffer_skip_slot:
    incl %eax
    cmpl $BOOT_BUFFER_SLOT_COUNT, %eax
    jb .Lbuffer_find_next_slot
    movl $-1, %eax
.Lbuffer_slot_found:
    ret

# Resolve an opaque token from EAX. Return its active block (or zero) in
# EAX and its slot index in ECX. A released slot has no active block.
.Lbuffer_resolve:
    movl %eax, %ecx
    andl $BOOT_BUFFER_SLOT_MASK, %ecx
    shrl $BOOT_BUFFER_SLOT_BITS, %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header) + 4(,%ecx,8), %eax
    jne .Lbuffer_stale
    movl BOOT_LOAD_ADDRESS + (boot_buffer_slots - multiboot_header)(,%ecx,8), %eax
    ret
.Lbuffer_stale:
    xorl %eax, %eax
    ret

# Take EAX aligned bytes. Split reusable extents at an alignment boundary
# before falling back to boot_allocate. Other kernel clients keep using only
# the bump allocator and their allocations are never part of these extents.
.Lbuffer_take_block:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ecx
    movl $(BOOT_LOAD_ADDRESS + (boot_buffer_free - multiboot_header)), %esi
.Lbuffer_find_block:
    movl (%esi), %edi
    testl %edi, %edi
    jz .Lbuffer_new_block
    movl BOOT_BUFFER_BLOCK_SIZE(%edi), %ebx
    cmpl %ecx, %ebx
    jb .Lbuffer_skip_block
    movl BOOT_BUFFER_BLOCK_NEXT(%edi), %edx
    subl %ecx, %ebx
    jz .Lbuffer_unlink_block
    leal (%edi,%ecx), %eax
    movl %ebx, BOOT_BUFFER_BLOCK_SIZE(%eax)
    movl %edx, BOOT_BUFFER_BLOCK_NEXT(%eax)
    movl %eax, %edx
.Lbuffer_unlink_block:
    movl %edx, (%esi)
    movl %ecx, BOOT_BUFFER_BLOCK_SIZE(%edi)
    movl %edi, %eax
    jmp .Lbuffer_taken_block
.Lbuffer_skip_block:
    leal BOOT_BUFFER_BLOCK_NEXT(%edi), %esi
    jmp .Lbuffer_find_block
.Lbuffer_new_block:
    movl %ecx, %ebx
    movl %ebx, %eax
    movl $BOOT_INT, %edx
    call boot_allocate
    testl %eax, %eax
    jz .Lbuffer_taken_block
    movl %ebx, BOOT_BUFFER_BLOCK_SIZE(%eax)
.Lbuffer_taken_block:
    popl %edi
    popl %esi
    popl %ebx
    ret

# Release the block in EAX. Keep the free list sorted and coalesce neighbors.
# An extent ending at the bump cursor returns only its own bytes to that
# allocator. It cannot cover any intervening raw allocation.
.Lbuffer_return_block:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    movl $(BOOT_LOAD_ADDRESS + (boot_buffer_free - multiboot_header)), %esi
    xorl %edi, %edi
.Lbuffer_find_insertion:
    movl (%esi), %ecx
    testl %ecx, %ecx
    jz .Lbuffer_insert_block
    cmpl %ebx, %ecx
    jae .Lbuffer_insert_block
    movl %esi, %ebp
    movl %ecx, %edi
    leal BOOT_BUFFER_BLOCK_NEXT(%ecx), %esi
    jmp .Lbuffer_find_insertion
.Lbuffer_insert_block:
    movl %ecx, BOOT_BUFFER_BLOCK_NEXT(%ebx)
    movl %ebx, (%esi)

    movl BOOT_BUFFER_BLOCK_SIZE(%ebx), %eax
    addl %ebx, %eax
    cmpl %ecx, %eax
    jne .Lbuffer_merge_previous
    movl BOOT_BUFFER_BLOCK_SIZE(%ecx), %eax
    addl %eax, BOOT_BUFFER_BLOCK_SIZE(%ebx)
    movl BOOT_BUFFER_BLOCK_NEXT(%ecx), %eax
    movl %eax, BOOT_BUFFER_BLOCK_NEXT(%ebx)
.Lbuffer_merge_previous:
    testl %edi, %edi
    jz .Lbuffer_trim_tail
    movl BOOT_BUFFER_BLOCK_SIZE(%edi), %eax
    addl %edi, %eax
    cmpl %ebx, %eax
    jne .Lbuffer_trim_tail
    movl BOOT_BUFFER_BLOCK_SIZE(%ebx), %eax
    addl %eax, BOOT_BUFFER_BLOCK_SIZE(%edi)
    movl BOOT_BUFFER_BLOCK_NEXT(%ebx), %eax
    movl %eax, BOOT_BUFFER_BLOCK_NEXT(%edi)
    movl %edi, %ebx
    movl %ebp, %esi
.Lbuffer_trim_tail:
    movl BOOT_BUFFER_BLOCK_SIZE(%ebx), %eax
    addl %ebx, %eax
    cmpl BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header), %eax
    jne .Lbuffer_returned_block
    movl BOOT_BUFFER_BLOCK_NEXT(%ebx), %eax
    movl %eax, (%esi)
    movl %ebx, BOOT_LOAD_ADDRESS + (boot_heap_next - multiboot_header)
.Lbuffer_returned_block:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

boot_print_memory_map:
    pushl %esi
    pushl %edi
    movl BOOT_LOAD_ADDRESS + (boot_map_begin - multiboot_header), %edi
    testl %edi, %edi
    jz boot_print_map_unavailable
    movl $(BOOT_LOAD_ADDRESS + (boot_map_header - multiboot_header)), %esi
    movl $(boot_map_header_end - boot_map_header), %ecx
    call boot_write_bytes
boot_print_map_record:
    cmpl $BOOT_REGION_AVAILABLE, BOOT_REGION_TYPE(%edi)
    jne boot_print_map_reserved
    movl $(BOOT_LOAD_ADDRESS + (boot_map_available - multiboot_header)), %esi
    movl $(boot_map_available_end - boot_map_available), %ecx
    jmp boot_print_map_range
boot_print_map_reserved:
    movl $(BOOT_LOAD_ADDRESS + (boot_map_reserved - multiboot_header)), %esi
    movl $(boot_map_reserved_end - boot_map_reserved), %ecx
boot_print_map_range:
    call boot_write_bytes
    movl BOOT_REGION_BASE_LOW(%edi), %eax
    movl BOOT_REGION_BASE_HIGH(%edi), %edx
    call boot_print_hex64
    movb $45, %al
    call boot_write_byte
    movl BOOT_REGION_BASE_LOW(%edi), %eax
    movl BOOT_REGION_BASE_HIGH(%edi), %edx
    addl BOOT_REGION_LENGTH_LOW(%edi), %eax
    adcl BOOT_REGION_LENGTH_HIGH(%edi), %edx
    call boot_print_hex64
    movb $10, %al
    call boot_write_byte
    movl (%edi), %eax
    leal 4(%edi,%eax), %edi
    cmpl BOOT_LOAD_ADDRESS + (boot_map_end - multiboot_header), %edi
    jne boot_print_map_record
    jmp boot_print_map_done
boot_print_map_unavailable:
    movl $(BOOT_LOAD_ADDRESS + (boot_map_unavailable - multiboot_header)), %esi
    movl $(boot_map_unavailable_end - boot_map_unavailable), %ecx
    call boot_write_bytes
boot_print_map_done:
    popl %edi
    popl %esi
    jmp boot_memory_null

# Print EDX:EAX as a fixed-width, lowercase hexadecimal address.
boot_print_hex64:
    pushl %eax
    movb $48, %al
    call boot_write_byte
    movb $120, %al
    call boot_write_byte
    movl %edx, %eax
    call boot_print_hex32
    popl %eax
boot_print_hex32:
    pushl %ebx
    movl %eax, %ebx
    movl $8, %ecx
boot_print_hex_digit:
    roll $4, %ebx
    movb %bl, %al
    andb $15, %al
    addb $48, %al
    cmpb $57, %al
    jbe boot_print_hex_write
    addb $39, %al
boot_print_hex_write:
    call boot_write_byte
    decl %ecx
    jnz boot_print_hex_digit
    popl %ebx
    ret

boot_map_header:
    .ascii "Memory map (end exclusive):\n"
boot_map_header_end:
boot_map_available:
    .ascii "available "
boot_map_available_end:
boot_map_reserved:
    .ascii "reserved "
boot_map_reserved_end:
boot_map_unavailable:
    .ascii "Memory map unavailable.\n"
boot_map_unavailable_end:

.balign 4
boot_framebuffer_address: .long 0
boot_framebuffer_end: .long 0
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
boot_framebuffer_pitch: .long 0
boot_framebuffer_width: .long 0
boot_framebuffer_height: .long 0
.endif
boot_map_begin:
    .long 0
boot_map_end:
    .long 0
boot_heap_next:
    .long 0
boot_heap_end:
    .long 0
boot_buffer_free:
    .long 0
boot_buffer_slots:
    # Each slot contains an active block address and its last generation.
    .zero (BOOT_BUFFER_SLOT_COUNT * 8)
