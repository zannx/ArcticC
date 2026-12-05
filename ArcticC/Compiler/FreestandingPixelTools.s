.section .text
.code32

.set PIXEL_TOOL_COLUMNS, 40
.set PIXEL_TOOL_ROWS, 28
.set PIXEL_TOOL_COUNT, PIXEL_TOOL_COLUMNS * PIXEL_TOOL_ROWS
.set PIXEL_TOOL_IMAGE_BYTES, PIXEL_TOOL_COUNT * 4
.set PIXEL_TOOL_HISTORY_LIMIT, 4
.set PIXEL_TOOL_STROKE_READY, 1
.set PIXEL_TOOL_STROKE_CHANGED, 2
.set PIXEL_TOOL_ZOOM_LIMIT, 4
.set PIXEL_TOOL_VIEW_BACKGROUND, 0x183447
.set PIXEL_TOOL_PAINT, BOOT_LOAD_ADDRESS + (.Lpixel_tool_paint - multiboot_header)
.set PIXEL_TOOL_VIEW, BOOT_LOAD_ADDRESS + (.Lpixel_tool_view - multiboot_header)
.set PIXEL_TOOL_FRAME, BOOT_LOAD_ADDRESS + (.Lpixel_tool_frame - multiboot_header)
.set PIXEL_TOOL_VIEW_LOADED, BOOT_LOAD_ADDRESS + (.Lpixel_tool_view_loaded - multiboot_header)
.set PIXEL_TOOL_VIEW_ANGLE, BOOT_LOAD_ADDRESS + (.Lpixel_tool_view_angle - multiboot_header)
.set PIXEL_TOOL_VIEW_ZOOM, BOOT_LOAD_ADDRESS + (.Lpixel_tool_view_zoom - multiboot_header)
.set PIXEL_TOOL_COLOR, BOOT_LOAD_ADDRESS + (.Lpixel_tool_color - multiboot_header)
.set PIXEL_TOOL_DIRTY, BOOT_LOAD_ADDRESS + (.Lpixel_tool_dirty - multiboot_header)
.set PIXEL_TOOL_STROKE, BOOT_LOAD_ADDRESS + (.Lpixel_tool_stroke - multiboot_header)
.set PIXEL_TOOL_UNDO, BOOT_LOAD_ADDRESS + (.Lpixel_tool_undo - multiboot_header)
.set PIXEL_TOOL_REDO, BOOT_LOAD_ADDRESS + (.Lpixel_tool_redo - multiboot_header)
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
    movl $PIXEL_TOOL_FRAME, %eax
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

boot_pixel_tools_end_stroke:
    movl $0, PIXEL_TOOL_STROKE
    ret

boot_pixel_tools_begin_stroke:
    movl $PIXEL_TOOL_STROKE_READY, PIXEL_TOOL_STROKE
    ret

# Cdecl relative x/y and positive cell dimensions. On a changed pixel return
# EAX=1 and the grid-aligned x/y in ECX/EDX for a one-cell redraw.
boot_pixel_tools_mark:
    fs_frame
    cmpl $0, PIXEL_TOOL_STROKE
    je .Lpixel_tool_mark_unchanged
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
    cmpl $PIXEL_TOOL_STROKE_READY, PIXEL_TOOL_STROKE
    jne .Lpixel_tool_mark_write
    # Keep one snapshot for the entire drag, even if its first cell was unchanged.
    pushl %ecx
    pushl %edx
    call .Lpixel_tool_checkpoint
    popl %edx
    popl %ecx
    movl $PIXEL_TOOL_STROKE_CHANGED, PIXEL_TOOL_STROKE
.Lpixel_tool_mark_write:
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
    repe scasl
    je .Lpixel_tool_clear_done
    call .Lpixel_tool_checkpoint
    movl $PIXEL_TOOL_PAINT, %edi
    movl $PIXEL_TOOL_COUNT, %ecx
    movl $0xffffff, %eax
    rep stosl
    orl $1, PIXEL_TOOL_DIRTY
.Lpixel_tool_clear_done:
    popl %edi
.Lpixel_tool_true:
    movl $1, %eax
    movl $BOOT_BOOL, %edx
    ret
.Lpixel_tool_false:
    xorl %eax, %eax
    movl $BOOT_BOOL, %edx
    ret

# The first word of each stack holds its count. A full stack evicts its oldest
# snapshot. Contents are kept in guest RAM, while PPM files retain their format.
.Lpixel_tool_checkpoint:
    movl $0, PIXEL_TOOL_REDO
    movl $PIXEL_TOOL_UNDO, %eax
.Lpixel_tool_push_history:
    pushl %esi
    pushl %edi
    movl %eax, %edx
    cmpl $PIXEL_TOOL_HISTORY_LIMIT, (%edx)
    jb .Lpixel_tool_push_latest
    leal 4+PIXEL_TOOL_IMAGE_BYTES(%edx), %esi
    leal 4(%edx), %edi
    movl $((PIXEL_TOOL_HISTORY_LIMIT - 1) * PIXEL_TOOL_COUNT), %ecx
    cld
    rep movsl
    decl (%edx)
.Lpixel_tool_push_latest:
    movl (%edx), %edi
    imull $PIXEL_TOOL_IMAGE_BYTES, %edi
    leal 4(%edx,%edi), %edi
    movl $PIXEL_TOOL_PAINT, %esi
    movl $PIXEL_TOOL_COUNT, %ecx
    cld
    rep movsl
    incl (%edx)
    popl %edi
    popl %esi
    ret

boot_pixel_tools_undo:
    movl $PIXEL_TOOL_UNDO, %eax
    movl $PIXEL_TOOL_REDO, %edx
    jmp .Lpixel_tool_move_history
boot_pixel_tools_redo:
    movl $PIXEL_TOOL_REDO, %eax
    movl $PIXEL_TOOL_UNDO, %edx
.Lpixel_tool_move_history:
    cmpl $0, (%eax)
    je .Lpixel_tool_false
    fs_frame
    movl %eax, %ebx
    movl %edx, %eax
    call .Lpixel_tool_push_history
    decl (%ebx)
    movl (%ebx), %esi
    imull $PIXEL_TOOL_IMAGE_BYTES, %esi
    leal 4(%ebx,%esi), %esi
    movl $PIXEL_TOOL_PAINT, %edi
    movl $PIXEL_TOOL_COUNT, %ecx
    cld
    rep movsl
    orl $1, PIXEL_TOOL_DIRTY
    movl $1, %eax
    movl $BOOT_BOOL, %edx
    jmp .Lfs_return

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
    testl %ebx, %ebx
    jnz .Lpixel_tool_load_view
    call .Lpixel_tool_checkpoint
    movl $PIXEL_TOOL_PAINT, %edi
    jmp .Lpixel_tool_load_pixels
.Lpixel_tool_load_view:
    movl $PIXEL_TOOL_VIEW, %edi
.Lpixel_tool_load_pixels:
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
    testl %ebx, %ebx
    jz .Lpixel_tool_load_success
    movl $1, PIXEL_TOOL_VIEW_LOADED
    movl $0, PIXEL_TOOL_VIEW_ANGLE
    movl $1, PIXEL_TOOL_VIEW_ZOOM
    call .Lpixel_tool_rebuild_view
.Lpixel_tool_load_success:
    movl $1, %eax
    jmp .Lpixel_tool_file_result
.Lpixel_tool_file_failed:
    xorl %eax, %eax
.Lpixel_tool_file_result:
    movl $BOOT_BOOL, %edx
    jmp .Lfs_return

boot_pixel_tools_rotate_left:
    movl $-1, %eax
    jmp .Lpixel_tool_rotate
boot_pixel_tools_rotate_right:
    movl $1, %eax
.Lpixel_tool_rotate:
    cmpl $0, PIXEL_TOOL_VIEW_LOADED
    je .Lpixel_tool_false
    addl PIXEL_TOOL_VIEW_ANGLE, %eax
    andl $3, %eax
    movl %eax, PIXEL_TOOL_VIEW_ANGLE
    call .Lpixel_tool_rebuild_view
    jmp .Lpixel_tool_true

boot_pixel_tools_zoom_in:
    movl PIXEL_TOOL_VIEW_ZOOM, %eax
    cmpl $PIXEL_TOOL_ZOOM_LIMIT, %eax
    jae .Lpixel_tool_zoom
    shll $1, %eax
    jmp .Lpixel_tool_zoom
boot_pixel_tools_zoom_out:
    movl PIXEL_TOOL_VIEW_ZOOM, %eax
    cmpl $1, %eax
    jbe .Lpixel_tool_zoom
    shrl $1, %eax
    jmp .Lpixel_tool_zoom
boot_pixel_tools_fit:
    movl $1, %eax
.Lpixel_tool_zoom:
    cmpl $0, PIXEL_TOOL_VIEW_LOADED
    je .Lpixel_tool_zoom_empty
    cmpl PIXEL_TOOL_VIEW_ZOOM, %eax
    je .Lpixel_tool_zoom_result
    movl %eax, PIXEL_TOOL_VIEW_ZOOM
    call .Lpixel_tool_rebuild_view
.Lpixel_tool_zoom_result:
    imull $100, PIXEL_TOOL_VIEW_ZOOM, %eax
    movl $BOOT_INT, %edx
    ret
.Lpixel_tool_zoom_empty:
    xorl %eax, %eax
    movl $BOOT_INT, %edx
    ret

# Produce a centered display raster using nearest-neighbor sampling. At fit,
# a portrait rotation occupies a 20x28 area, leaving equal side margins.
# Zoom works from the source pixels, including after several rotations.
.set PIXEL_TOOL_ROTATED_COLUMNS, -16
.set PIXEL_TOOL_ROTATED_ROWS, -20
.set PIXEL_TOOL_DISPLAY_COLUMNS, -24
.set PIXEL_TOOL_DISPLAY_ROWS, -28
.set PIXEL_TOOL_DISPLAY_X, -32
.set PIXEL_TOOL_DISPLAY_Y, -36
.set PIXEL_TOOL_ROW, -40
.set PIXEL_TOOL_SOURCE_Y, -44
.Lpixel_tool_rebuild_view:
    fs_frame 32
    movl PIXEL_TOOL_VIEW_ANGLE, %ebx
    movl $PIXEL_TOOL_COLUMNS, %eax
    movl $PIXEL_TOOL_ROWS, %edx
    movl $PIXEL_TOOL_COLUMNS, %ecx
    testl $1, %ebx
    jz .Lpixel_tool_view_dimensions
    xchgl %eax, %edx
    movl $20, %ecx
.Lpixel_tool_view_dimensions:
    movl %eax, PIXEL_TOOL_ROTATED_COLUMNS(%ebp)
    movl %edx, PIXEL_TOOL_ROTATED_ROWS(%ebp)
    movl PIXEL_TOOL_VIEW_ZOOM, %eax
    imull %eax, %ecx
    movl %ecx, PIXEL_TOOL_DISPLAY_COLUMNS(%ebp)
    subl $PIXEL_TOOL_COLUMNS, %ecx
    sarl $1, %ecx
    movl %ecx, PIXEL_TOOL_DISPLAY_X(%ebp)
    imull $PIXEL_TOOL_ROWS, %eax
    movl %eax, PIXEL_TOOL_DISPLAY_ROWS(%ebp)
    subl $PIXEL_TOOL_ROWS, %eax
    shrl $1, %eax
    movl %eax, PIXEL_TOOL_DISPLAY_Y(%ebp)
    movl $0, PIXEL_TOOL_ROW(%ebp)
    movl $PIXEL_TOOL_FRAME, %edi
    cld
.Lpixel_tool_view_row:
    movl PIXEL_TOOL_ROW(%ebp), %eax
    addl PIXEL_TOOL_DISPLAY_Y(%ebp), %eax
    imull PIXEL_TOOL_ROTATED_ROWS(%ebp), %eax
    xorl %edx, %edx
    divl PIXEL_TOOL_DISPLAY_ROWS(%ebp)
    movl %eax, PIXEL_TOOL_SOURCE_Y(%ebp)
    xorl %esi, %esi
.Lpixel_tool_view_cell:
    movl %esi, %eax
    addl PIXEL_TOOL_DISPLAY_X(%ebp), %eax
    cmpl PIXEL_TOOL_DISPLAY_COLUMNS(%ebp), %eax
    jae .Lpixel_tool_view_margin
    imull PIXEL_TOOL_ROTATED_COLUMNS(%ebp), %eax
    xorl %edx, %edx
    divl PIXEL_TOOL_DISPLAY_COLUMNS(%ebp)
    movl PIXEL_TOOL_SOURCE_Y(%ebp), %edx
    cmpl $1, %ebx
    je .Lpixel_tool_view_90
    cmpl $2, %ebx
    je .Lpixel_tool_view_180
    cmpl $3, %ebx
    je .Lpixel_tool_view_270
    jmp .Lpixel_tool_view_pixel
.Lpixel_tool_view_90:
    movl %eax, %ecx
    movl %edx, %eax
    movl $(PIXEL_TOOL_ROWS - 1), %edx
    subl %ecx, %edx
    jmp .Lpixel_tool_view_pixel
.Lpixel_tool_view_180:
    negl %eax
    addl $(PIXEL_TOOL_COLUMNS - 1), %eax
    negl %edx
    addl $(PIXEL_TOOL_ROWS - 1), %edx
    jmp .Lpixel_tool_view_pixel
.Lpixel_tool_view_270:
    movl %eax, %ecx
    movl $(PIXEL_TOOL_COLUMNS - 1), %eax
    subl %edx, %eax
    movl %ecx, %edx
.Lpixel_tool_view_pixel:
    imull $PIXEL_TOOL_COLUMNS, %edx
    addl %edx, %eax
    movl PIXEL_TOOL_VIEW(,%eax,4), %eax
    jmp .Lpixel_tool_view_store
.Lpixel_tool_view_margin:
    movl $PIXEL_TOOL_VIEW_BACKGROUND, %eax
.Lpixel_tool_view_store:
    stosl
    incl %esi
    cmpl $PIXEL_TOOL_COLUMNS, %esi
    jb .Lpixel_tool_view_cell
    incl PIXEL_TOOL_ROW(%ebp)
    cmpl $PIXEL_TOOL_ROWS, PIXEL_TOOL_ROW(%ebp)
    jb .Lpixel_tool_view_row
    orl $2, PIXEL_TOOL_DIRTY
    jmp .Lfs_return

.Lpixel_tool_header: .ascii "P6\n40 28\n255\n"
.Lpixel_tool_header_end:
.balign 4
.Lpixel_tool_color: .long 0x233d57
.Lpixel_tool_dirty: .long 0
.Lpixel_tool_stroke: .long 0
.Lpixel_tool_view_loaded: .long 0
.Lpixel_tool_view_angle: .long 0
.Lpixel_tool_view_zoom: .long 1
.Lpixel_tool_file: .space PIXEL_TOOL_FILE_BYTES
.balign 4
.Lpixel_tool_paint: .fill PIXEL_TOOL_COUNT, 4, 0xffffff
.Lpixel_tool_view: .space PIXEL_TOOL_IMAGE_BYTES
.Lpixel_tool_frame: .fill PIXEL_TOOL_COUNT, 4, PIXEL_TOOL_VIEW_BACKGROUND
.Lpixel_tool_undo: .long 0
    .space PIXEL_TOOL_HISTORY_LIMIT * PIXEL_TOOL_IMAGE_BYTES
.Lpixel_tool_redo: .long 0
    .space PIXEL_TOOL_HISTORY_LIMIT * PIXEL_TOOL_IMAGE_BYTES
