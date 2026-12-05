.section .text
.code32

.set PROCESS_WINDOW_COUNT, PROCESS_BACKGROUND_COUNT
.set PROCESS_WINDOW_PID, 0
.set PROCESS_WINDOW_EVENTS, 4
.set PROCESS_WINDOW_LAYOUT, 8
.set PROCESS_WINDOW_RECORD_BYTES, PROCESS_WINDOW_LAYOUT + PROCESS_WINDOW_STORAGE_BYTES
.set PROCESS_WINDOW_EVENT_LIMIT, 8
.set PROCESS_WINDOWS, BOOT_LOAD_ADDRESS + (.Lprocess_windows - multiboot_header)
.set PROCESS_WINDOWS_END, PROCESS_WINDOWS + PROCESS_WINDOW_COUNT * PROCESS_WINDOW_RECORD_BYTES
.set PROCESS_WINDOW_GENERATION, BOOT_LOAD_ADDRESS + (.Lprocess_window_generation - multiboot_header)

.globl boot_process_window_at
.globl boot_process_window_click
.globl boot_process_window_generation
.globl boot_process_window_close

# These are compositor-only calls at ring-0 safe points. Each process may
# own one window, so the PID identifies it for both click and close.
boot_process_window_at:
    cmpl $PROCESS_WINDOW_COUNT, %eax
    jae .Lprocess_window_absent
    imull $PROCESS_WINDOW_RECORD_BYTES, %eax
    leal PROCESS_WINDOWS(%eax), %edx
    movl PROCESS_WINDOW_PID(%edx), %eax
    testl %eax, %eax
    jz .Lprocess_window_absent
    addl $PROCESS_WINDOW_LAYOUT, %edx
    xorl %ecx, %ecx
    ret
.Lprocess_window_absent:
    xorl %eax, %eax
    xorl %ecx, %ecx
    xorl %edx, %edx
    ret

boot_process_window_click:
    cmpl $3, %eax
    jb .Lprocess_window_false
    call .Lprocess_window_find
    testl %edx, %edx
    jz .Lprocess_window_false
    cmpl $PROCESS_WINDOW_EVENT_LIMIT, PROCESS_WINDOW_EVENTS(%edx)
    jae .Lprocess_window_false
    incl PROCESS_WINDOW_EVENTS(%edx)
    jmp .Lprocess_window_true

boot_process_window_generation:
    movl PROCESS_WINDOW_GENERATION, %eax
    ret

boot_process_window_close:
    cmpl $3, %eax
    jb .Lprocess_window_false
    call .Lprocess_window_find
    testl %edx, %edx
    jz .Lprocess_window_false
    movl $0, PROCESS_WINDOW_PID(%edx)
    movl $0, PROCESS_WINDOW_EVENTS(%edx)
    incl PROCESS_WINDOW_GENERATION
    jmp .Lprocess_window_true

# EAX PID (zero to search for a free record), EDX matching address or zero.
.Lprocess_window_find:
    movl $PROCESS_WINDOWS, %edx
.Lprocess_window_find_next:
    cmpl PROCESS_WINDOW_PID(%edx), %eax
    je .Lprocess_window_find_done
    addl $PROCESS_WINDOW_RECORD_BYTES, %edx
    cmpl $PROCESS_WINDOWS_END, %edx
    jb .Lprocess_window_find_next
    xorl %edx, %edx
.Lprocess_window_find_done:
    ret

# User syscall open: EBX layout address, ECX exact size. A successful open
# copies the descriptor once. Repeat requests by the same owner are idempotent.
boot_process_window_open:
.ifdef ARCTICC_BOOT_PROCESS_WINDOW_VIEW
    pushl %ebp
    pushl %esi
    pushl %edi
    pushl %ecx
    cmpl $PROCESS_WINDOW_LAYOUT_BYTES, %ecx
    jb .Lprocess_window_open_failed
    je .Lprocess_window_open_size_valid
    cmpl $PROCESS_WINDOW_ICON_PIXELS, %ecx
    jb .Lprocess_window_open_failed
    cmpl $PROCESS_WINDOW_DESCRIPTOR_MAX, %ecx
    ja .Lprocess_window_open_failed
.Lprocess_window_open_size_valid:
    call boot_process_current_pid
    cmpl $3, %eax
    jb .Lprocess_window_open_failed
    movl %eax, %ebp
    movl %ebx, %esi
    call boot_process_validate_read
    testl %eax, %eax
    jz .Lprocess_window_open_failed
    call .Lprocess_window_validate_layout
    testl %eax, %eax
    jz .Lprocess_window_open_failed
    movl %ebx, %esi
    movl (%esp), %ecx
    call .Lprocess_window_validate_extension
    testl %eax, %eax
    jz .Lprocess_window_open_failed
    movl %ebp, %eax
    call .Lprocess_window_find
    testl %edx, %edx
    jnz .Lprocess_window_open_done
    xorl %eax, %eax
    call .Lprocess_window_find
    testl %edx, %edx
    jz .Lprocess_window_open_failed

    movl %ebx, %esi
    leal PROCESS_WINDOW_LAYOUT(%edx), %edi
    movl $(PROCESS_WINDOW_LAYOUT_BYTES / 4), %ecx
    cld
    rep movsl
    movl $((PROCESS_WINDOW_ICON_PIXELS - PROCESS_WINDOW_LAYOUT_BYTES) / 4), %ecx
    cmpl $PROCESS_WINDOW_LAYOUT_BYTES, (%esp)
    jne .Lprocess_window_open_image
    xorl %eax, %eax
    rep stosl
    jmp .Lprocess_window_publish
.Lprocess_window_open_image:
    rep movsl
    call .Lprocess_window_decode_image
.Lprocess_window_publish:
    movl $0, PROCESS_WINDOW_EVENTS(%edx)
    movl %ebp, PROCESS_WINDOW_PID(%edx)
    incl PROCESS_WINDOW_GENERATION
.Lprocess_window_open_done:
    movl $1, %eax
    jmp .Lprocess_window_open_return
.Lprocess_window_open_failed:
    xorl %eax, %eax
.Lprocess_window_open_return:
    addl $4, %esp
    popl %edi
    popl %esi
    popl %ebp
    ret
.else
    jmp .Lprocess_window_false
.endif

# Only the active process, as identified by its supervisor record, can
# receive events and change its label. There is no user-supplied PID.
boot_process_window_event:
    call .Lprocess_window_owner
    testl %edx, %edx
    jz .Lprocess_window_false
    cmpl $0, PROCESS_WINDOW_EVENTS(%edx)
    je .Lprocess_window_false
    decl PROCESS_WINDOW_EVENTS(%edx)
.Lprocess_window_true:
    movl $1, %eax
    ret
.Lprocess_window_false:
    xorl %eax, %eax
    ret

.Lprocess_window_owner:
    call boot_process_current_pid
    cmpl $3, %eax
    jae .Lprocess_window_find
    xorl %edx, %edx
    ret

# EBX user bytes, ECX length. An empty string clears the label.
boot_process_window_set_text:
    cmpl $PROCESS_WINDOW_LABEL_MAX, %ecx
    ja .Lprocess_window_false
    pushl %esi
    movl %ebx, %esi
    call boot_process_validate_read
    testl %eax, %eax
    jz .Lprocess_window_text_failed
    pushl %ecx
    call .Lprocess_window_validate_text
    popl %ecx
    testl %eax, %eax
    jz .Lprocess_window_text_failed
    call .Lprocess_window_replace_label
    popl %esi
    ret
.Lprocess_window_text_failed:
    popl %esi
    jmp .Lprocess_window_false

# EBX is a signed 32-bit guest integer. Build decimal from right to left,
# using an unsigned magnitude so INT_MIN needs no special handling.
boot_process_window_set_integer:
    pushl %esi
    pushl %edi
    subl $12, %esp
    leal 12(%esp), %esi
    movl %ebx, %eax
    testl %eax, %eax
    jns .Lprocess_window_magnitude
    negl %eax
.Lprocess_window_magnitude:
    movl $10, %edi
.Lprocess_window_digit:
    xorl %edx, %edx
    divl %edi
    addb $48, %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Lprocess_window_digit
    testl %ebx, %ebx
    jns .Lprocess_window_digits_done
    decl %esi
    movb $45, (%esi)
.Lprocess_window_digits_done:
    leal 12(%esp), %ecx
    subl %esi, %ecx
    call .Lprocess_window_replace_label
    addl $12, %esp
    popl %edi
    popl %esi
    ret

# ESI/ECX verified bytes. A repeated label value does not force a repaint.
.Lprocess_window_replace_label:
    call .Lprocess_window_owner
    testl %edx, %edx
    jz .Lprocess_window_false
    pushl %edi
    leal PROCESS_WINDOW_LAYOUT + PROCESS_WINDOW_LABEL(%edx), %edi
    cmpl PROCESS_WINDOW_LAYOUT + PROCESS_WINDOW_LABEL_LENGTH(%edx), %ecx
    jne .Lprocess_window_update_label
    cld
    pushl %edi
    pushl %esi
    pushl %ecx
    repe cmpsb
    popl %ecx
    popl %esi
    popl %edi
    je .Lprocess_window_label_done
.Lprocess_window_update_label:
    cld
    movl %ecx, PROCESS_WINDOW_LAYOUT + PROCESS_WINDOW_LABEL_LENGTH(%edx)
    rep movsb
    movl $PROCESS_WINDOW_LABEL_MAX, %ecx
    subl PROCESS_WINDOW_LAYOUT + PROCESS_WINDOW_LABEL_LENGTH(%edx), %ecx
    xorl %eax, %eax
    rep stosb
    incl PROCESS_WINDOW_GENERATION
.Lprocess_window_label_done:
    popl %edi
    jmp .Lprocess_window_true

.macro process_window_check_text field, limit
    movl PROCESS_WINDOW_\field\()_LENGTH(%edi), %ecx
    cmpl $\limit, %ecx
    ja .Lprocess_window_false
    leal PROCESS_WINDOW_\field(%edi), %esi
    call .Lprocess_window_validate_text
    testl %eax, %eax
    jz .Lprocess_window_false
.endm

# ESI validated span of PROCESS_WINDOW_LAYOUT_BYTES bytes.
.Lprocess_window_validate_layout:
    movl %esi, %edi
    movl PROCESS_WINDOW_WIDTH(%edi), %eax
    cmpl $256, %eax
    jb .Lprocess_window_false
    cmpl $420, %eax
    ja .Lprocess_window_false
    subl $32, %eax
    movl PROCESS_WINDOW_BUTTON_WIDTH(%edi), %ecx
    cmpl $80, %ecx
    jb .Lprocess_window_false
    cmpl %eax, %ecx
    ja .Lprocess_window_false
    movl PROCESS_WINDOW_HEIGHT(%edi), %eax
    cmpl $156, %eax
    jb .Lprocess_window_false
    cmpl $280, %eax
    ja .Lprocess_window_false
    movl PROCESS_WINDOW_BUTTON_HEIGHT(%edi), %eax
    cmpl $28, %eax
    jb .Lprocess_window_false
    cmpl $64, %eax
    ja .Lprocess_window_false
    movl PROCESS_WINDOW_BACKGROUND(%edi), %eax
    orl PROCESS_WINDOW_FOREGROUND(%edi), %eax
    orl PROCESS_WINDOW_BUTTON_BACKGROUND(%edi), %eax
    orl PROCESS_WINDOW_BUTTON_FOREGROUND(%edi), %eax
    testl $0xff000000, %eax
    jnz .Lprocess_window_false
    process_window_check_text TITLE, PROCESS_WINDOW_TITLE_MAX
    process_window_check_text LABEL, PROCESS_WINDOW_LABEL_MAX
    process_window_check_text BUTTON, PROCESS_WINDOW_BUTTON_MAX
    jmp .Lprocess_window_true

.macro process_window_check_spacing field
    movsbl PROCESS_WINDOW_\field\()_SPACING(%esi), %eax
    cmpl $PROCESS_WINDOW_SPACING_MIN, %eax
    jl .Lprocess_window_false
    cmpl $PROCESS_WINDOW_SPACING_MAX, %eax
    jg .Lprocess_window_false
.endm

# ESI/ECX is the complete, previously bounded user span. Check exact payload
# length, dimensions and every palette index before decoding any pixels.
.Lprocess_window_validate_extension:
    cmpl $PROCESS_WINDOW_LAYOUT_BYTES, %ecx
    je .Lprocess_window_true
    cmpl $PROCESS_WINDOW_EXT_MAGIC, PROCESS_WINDOW_EXT_TAG(%esi)
    jne .Lprocess_window_false
    cmpw $0, PROCESS_WINDOW_EXT_RESERVED(%esi)
    jne .Lprocess_window_false
    process_window_check_spacing TITLE
    process_window_check_spacing LABEL
    process_window_check_spacing BUTTON
    movzbl PROCESS_WINDOW_ICON_COLORS(%esi), %edx
    testl %edx, %edx
    jnz .Lprocess_window_has_icon
    cmpw $0, PROCESS_WINDOW_ICON_WIDTH(%esi)
    jne .Lprocess_window_false
    cmpl $PROCESS_WINDOW_ICON_PIXELS, %ecx
    jne .Lprocess_window_false
    jmp .Lprocess_window_true
.Lprocess_window_has_icon:
    cmpl $PROCESS_WINDOW_PALETTE_MAX, %edx
    ja .Lprocess_window_false
    movzbl PROCESS_WINDOW_ICON_WIDTH(%esi), %eax
    movzbl PROCESS_WINDOW_ICON_HEIGHT(%esi), %edi
    testl %eax, %eax
    jz .Lprocess_window_false
    testl %edi, %edi
    jz .Lprocess_window_false
    cmpl $PROCESS_WINDOW_ICON_SIDE, %eax
    ja .Lprocess_window_false
    cmpl $PROCESS_WINDOW_ICON_SIDE, %edi
    ja .Lprocess_window_false
    imull %eax, %edi
    leal PROCESS_WINDOW_ICON_PIXELS(,%edx,4), %eax
    subl %eax, %ecx
    leal 1(%edi), %eax
    shrl $1, %eax
    cmpl %eax, %ecx
    jne .Lprocess_window_false
    leal PROCESS_WINDOW_ICON_PIXELS(%esi,%edx,4), %esi
.Lprocess_window_check_index:
    movzbl (%esi), %ecx
    movl %ecx, %eax
    andl $15, %eax
    cmpl %edx, %eax
    jae .Lprocess_window_false
    decl %edi
    jz .Lprocess_window_check_tail
    shrl $4, %ecx
    cmpl %edx, %ecx
    jae .Lprocess_window_false
    incl %esi
    decl %edi
    jnz .Lprocess_window_check_index
    jmp .Lprocess_window_true
.Lprocess_window_check_tail:
    testb $0xf0, %cl
    jnz .Lprocess_window_false
    jmp .Lprocess_window_true

# ESI points to the verified palette, EDI to the owned BGRA pixel array.
.Lprocess_window_decode_image:
    movzbl PROCESS_WINDOW_ICON_WIDTH - PROCESS_WINDOW_ICON_PIXELS(%edi), %ecx
    movzbl PROCESS_WINDOW_ICON_HEIGHT - PROCESS_WINDOW_ICON_PIXELS(%edi), %eax
    imull %eax, %ecx
    testl %ecx, %ecx
    jz .Lprocess_window_decode_empty
    pushl %ebx
    pushl %edx
    movzbl PROCESS_WINDOW_ICON_COLORS - PROCESS_WINDOW_ICON_PIXELS(%edi), %eax
    leal (%esi,%eax,4), %edx
.Lprocess_window_decode_index:
    movzbl (%edx), %ebx
    movl %ebx, %eax
    andl $15, %eax
    movl (%esi,%eax,4), %eax
    stosl
    decl %ecx
    jz .Lprocess_window_decode_done
    shrl $4, %ebx
    movl (%esi,%ebx,4), %eax
    stosl
    incl %edx
    decl %ecx
    jnz .Lprocess_window_decode_index
.Lprocess_window_decode_done:
    popl %edx
    popl %ebx
.Lprocess_window_decode_empty:
    ret

# Single-line UTF-8. Reject control bytes and embedded NUL so the byte-counted
# strings have the same appearance when drawn with the framebuffer font.
.Lprocess_window_validate_text:
    leal (%esi,%ecx), %edx
    movl %esi, %eax
.Lprocess_window_text_next:
    cmpl %edx, %eax
    jae .Lfs_validate_utf8
    cmpb $32, (%eax)
    jb .Lprocess_window_false
    cmpb $127, (%eax)
    je .Lprocess_window_false
    incl %eax
    jmp .Lprocess_window_text_next

.balign 4
.Lprocess_window_generation: .long 0
.Lprocess_windows: .zero PROCESS_WINDOW_COUNT * PROCESS_WINDOW_RECORD_BYTES
