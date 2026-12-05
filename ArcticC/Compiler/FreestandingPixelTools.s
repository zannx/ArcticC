.section .text
.code32

.set PIXEL_TOOL_COLUMNS, 40
.set PIXEL_TOOL_ROWS, 28
.set PIXEL_TOOL_COUNT, PIXEL_TOOL_COLUMNS * PIXEL_TOOL_ROWS
.set PIXEL_TOOL_PAINT, BOOT_LOAD_ADDRESS + (.Lpixel_tool_paint - multiboot_header)
.set PIXEL_TOOL_VIEW, BOOT_LOAD_ADDRESS + (.Lpixel_tool_view - multiboot_header)
.set PIXEL_TOOL_COLOR, BOOT_LOAD_ADDRESS + (.Lpixel_tool_color - multiboot_header)
.set PIXEL_TOOL_DIRTY, BOOT_LOAD_ADDRESS + (.Lpixel_tool_dirty - multiboot_header)
.set PIXEL_TOOL_FILE, BOOT_LOAD_ADDRESS + (.Lpixel_tool_file - multiboot_header)
.set PIXEL_TOOL_HEADER_BYTES, .Lpixel_tool_header_end - .Lpixel_tool_header
.set PIXEL_TOOL_FILE_BYTES, PIXEL_TOOL_HEADER_BYTES + 3 * PIXEL_TOOL_COUNT

# Cdecl x, y, cell width, cell height, read-only mode.
boot_pixel_tools_draw:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl 12(%ebp)
    pushl 8(%ebp)
    movl $PIXEL_TOOL_PAINT, %esi
    movl $PIXEL_TOOL_VIEW, %eax
    cmpl $0, 24(%ebp)
    cmovnel %eax, %esi
    movl $PIXEL_TOOL_ROWS, %edi
.Lpixel_tool_draw_row:
    movl 8(%ebp), %eax
    movl %eax, -20(%ebp)
    movl $PIXEL_TOOL_COLUMNS, %ebx
.Lpixel_tool_draw_cell:
    pushl (%esi)
    pushl 20(%ebp)
    pushl 16(%ebp)
    pushl -16(%ebp)
    pushl -20(%ebp)
    call boot_gui_fill
    addl $20, %esp
    movl 16(%ebp), %eax
    addl %eax, -20(%ebp)
    addl $4, %esi
    decl %ebx
    jnz .Lpixel_tool_draw_cell
    movl 20(%ebp), %eax
    addl %eax, -16(%ebp)
    decl %edi
    jnz .Lpixel_tool_draw_row
    jmp .Lfs_return

# Cdecl relative x/y and positive cell dimensions. On a changed pixel return
# EAX=1 and the grid-aligned x/y in ECX/EDX for a one-cell redraw.
boot_pixel_tools_mark:
    fs_frame
    movl 8(%ebp), %eax
    testl %eax, %eax
    js .Lpixel_tool_mark_unchanged
    xorl %edx, %edx
    divl 16(%ebp)
    cmpl $PIXEL_TOOL_COLUMNS, %eax
    jae .Lpixel_tool_mark_unchanged
    movl %eax, %ebx
    imull 16(%ebp), %eax
    movl %eax, %ecx
    movl 12(%ebp), %eax
    testl %eax, %eax
    js .Lpixel_tool_mark_unchanged
    xorl %edx, %edx
    divl 20(%ebp)
    cmpl $PIXEL_TOOL_ROWS, %eax
    jae .Lpixel_tool_mark_unchanged
    movl %eax, %edx
    imull 20(%ebp), %edx
    imull $PIXEL_TOOL_COLUMNS, %eax
    addl %eax, %ebx
    movl PIXEL_TOOL_COLOR, %esi
    cmpl %esi, PIXEL_TOOL_PAINT(,%ebx,4)
    je .Lpixel_tool_mark_unchanged
    movl %esi, PIXEL_TOOL_PAINT(,%ebx,4)
    movl $1, %eax
    jmp .Lfs_return
.Lpixel_tool_mark_unchanged:
    xorl %eax, %eax
    jmp .Lfs_return

boot_pixel_tools_take_dirty:
    btrl %eax, PIXEL_TOOL_DIRTY
    setc %al
    movzbl %al, %eax
    ret

boot_pixel_tools_color:
    cmpl $BOOT_INT, 4(%esp)
    jne .Lpixel_tool_false
    movl 8(%esp), %eax
    cmpl $0xffffff, %eax
    ja .Lpixel_tool_false
    movl %eax, PIXEL_TOOL_COLOR
    jmp .Lpixel_tool_true

boot_pixel_tools_clear:
    pushl %edi
    movl $PIXEL_TOOL_PAINT, %edi
    movl $PIXEL_TOOL_COUNT, %ecx
    movl $0xffffff, %eax
    cld
    rep stosl
    popl %edi
    orl $1, PIXEL_TOOL_DIRTY
.Lpixel_tool_true:
    movl $1, %eax
    movl $BOOT_BOOL, %edx
    ret
.Lpixel_tool_false:
    xorl %eax, %eax
    movl $BOOT_BOOL, %edx
    ret

boot_pixel_tools_save:
    fs_frame
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Lpixel_tool_file_failed
    movl $PIXEL_TOOL_FILE, %edi
    movl $(BOOT_LOAD_ADDRESS + (.Lpixel_tool_header - multiboot_header)), %esi
    movl $PIXEL_TOOL_HEADER_BYTES, %ecx
    cld
    rep movsb
    movl $PIXEL_TOOL_PAINT, %esi
    movl $PIXEL_TOOL_COUNT, %ecx
.Lpixel_tool_encode:
    lodsl
    movb %al, 2(%edi)
    shrl $8, %eax
    movb %al, 1(%edi)
    shrl $8, %eax
    movb %al, (%edi)
    addl $3, %edi
    decl %ecx
    jnz .Lpixel_tool_encode
    movl 12(%ebp), %eax
    movl $PIXEL_TOOL_FILE, %esi
    movl $PIXEL_TOOL_FILE_BYTES, %ecx
    call boot_fs_write_binary
    jmp .Lpixel_tool_file_result

boot_pixel_tools_load:
    xorl %eax, %eax
    jmp .Lpixel_tool_load
boot_pixel_tools_view:
    movl $1, %eax
.Lpixel_tool_load:
    fs_frame
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Lpixel_tool_file_failed
    movl %eax, %ebx
    movl 12(%ebp), %eax
    movl $PIXEL_TOOL_FILE, %edi
    movl $PIXEL_TOOL_FILE_BYTES, %ecx
    call boot_fs_read_binary
    cmpl $PIXEL_TOOL_FILE_BYTES, %eax
    jne .Lpixel_tool_file_failed
    movl $(BOOT_LOAD_ADDRESS + (.Lpixel_tool_header - multiboot_header)), %edi
    movl $PIXEL_TOOL_FILE, %esi
    movl $PIXEL_TOOL_HEADER_BYTES, %ecx
    cld
    repe cmpsb
    jne .Lpixel_tool_file_failed
    movl $PIXEL_TOOL_PAINT, %edi
    movl $PIXEL_TOOL_VIEW, %eax
    testl %ebx, %ebx
    cmovnel %eax, %edi
    movl $PIXEL_TOOL_COUNT, %ecx
.Lpixel_tool_decode:
    movzbl (%esi), %eax
    shll $16, %eax
    movb 1(%esi), %ah
    movb 2(%esi), %al
    stosl
    addl $3, %esi
    decl %ecx
    jnz .Lpixel_tool_decode
    btsl %ebx, PIXEL_TOOL_DIRTY
    movl $1, %eax
    jmp .Lpixel_tool_file_result
.Lpixel_tool_file_failed:
    xorl %eax, %eax
.Lpixel_tool_file_result:
    movl $BOOT_BOOL, %edx
    jmp .Lfs_return

.Lpixel_tool_header: .ascii "P6\n40 28\n255\n"
.Lpixel_tool_header_end:
.balign 4
.Lpixel_tool_color: .long 0x233d57
.Lpixel_tool_dirty: .long 0
.Lpixel_tool_file: .space PIXEL_TOOL_FILE_BYTES
.balign 4
.Lpixel_tool_paint: .fill PIXEL_TOOL_COUNT, 4, 0xffffff
.Lpixel_tool_view: .fill PIXEL_TOOL_COUNT, 4, 0x183447
