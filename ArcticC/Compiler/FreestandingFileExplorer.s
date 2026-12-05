.section .text
.code32

.set EXPLORER_ROWS_PER_PAGE, 10
.set EXPLORER_DOUBLE_PRESS_TICKS, 50
.set EXPLORER_DOUBLE_PRESS_RADIUS, 8
.set EXPLORER_TEXT_BYTES, FS_PATH_MAX + 8
.set EXPLORER_ENTRY_KIND, 0
.set EXPLORER_ENTRY_PARENT, 4
.set EXPLORER_ENTRY_CHILD, 8
.set EXPLORER_ENTRY_NEXT, 12
.set EXPLORER_ENTRY_EXPANDED, 16
.set EXPLORER_ENTRY_PATH, 20
.set EXPLORER_ENTRY_NAME, EXPLORER_ENTRY_PATH + EXPLORER_TEXT_BYTES
.set EXPLORER_ENTRY_BYTES, EXPLORER_ENTRY_NAME + EXPLORER_TEXT_BYTES
.set EXPLORER_ROOT, BOOT_LOAD_ADDRESS + (boot_file_explorer_entries - multiboot_header)
.set EXPLORER_ENTRIES_END, EXPLORER_ROOT + (ATA_PRIVATE_SLOTS + 1) * EXPLORER_ENTRY_BYTES
.set EXPLORER_TREE_ROWS, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_rows - multiboot_header)
.set EXPLORER_ITEM_ROWS, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_rows - multiboot_header)
.set EXPLORER_PATH, BOOT_LOAD_ADDRESS + (boot_file_explorer_path - multiboot_header)
.set EXPLORER_TREE_COUNT, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_count - multiboot_header)
.set EXPLORER_ITEM_COUNT, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_count - multiboot_header)
.set EXPLORER_TREE_OFFSET, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_offset - multiboot_header)
.set EXPLORER_ITEM_OFFSET, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_offset - multiboot_header)
.set EXPLORER_GENERATION, BOOT_LOAD_ADDRESS + (boot_file_explorer_generation - multiboot_header)
.set EXPLORER_MOUNTED, BOOT_LOAD_ADDRESS + (boot_file_explorer_mounted - multiboot_header)
.set EXPLORER_DIRECTORY, BOOT_LOAD_ADDRESS + (boot_file_explorer_directory - multiboot_header)
.set EXPLORER_SELECTED, BOOT_LOAD_ADDRESS + (boot_file_explorer_selected - multiboot_header)
.set EXPLORER_LAST_PRESSED, BOOT_LOAD_ADDRESS + (boot_file_explorer_last_pressed - multiboot_header)
.set EXPLORER_PRESS_SERIAL, BOOT_LOAD_ADDRESS + (boot_file_explorer_press_serial - multiboot_header)
.set EXPLORER_LAST_SERIAL, BOOT_LOAD_ADDRESS + (boot_file_explorer_last_serial - multiboot_header)
.set EXPLORER_PRESS_TICK, BOOT_LOAD_ADDRESS + (boot_file_explorer_press_tick - multiboot_header)
.set EXPLORER_PRESS_X, BOOT_LOAD_ADDRESS + (boot_file_explorer_press_x - multiboot_header)
.set EXPLORER_PRESS_Y, BOOT_LOAD_ADDRESS + (boot_file_explorer_press_y - multiboot_header)
.set EXPLORER_MOUSE_X, BOOT_LOAD_ADDRESS + (boot_gui_mouse_x - multiboot_header)
.set EXPLORER_MOUSE_Y, BOOT_LOAD_ADDRESS + (boot_gui_mouse_y - multiboot_header)

.globl boot_file_explorer_reset
.globl boot_file_explorer_refresh
.globl boot_file_explorer_cancel_click
.globl boot_file_explorer_tree_row
.globl boot_file_explorer_item_row
.globl boot_file_explorer_tree_press
.globl boot_file_explorer_item_press
.globl boot_file_explorer_parent
.globl boot_file_explorer_path
.globl boot_file_explorer_tree_count
.globl boot_file_explorer_item_count
.globl boot_file_explorer_tree_offset
.globl boot_file_explorer_item_offset
.globl boot_file_explorer_press_serial

boot_file_explorer_reset:
    movl $(EXPLORER_ROOT + EXPLORER_ENTRY_BYTES), %eax
.Lexplorer_reset_expansion:
    movl $0, EXPLORER_ENTRY_EXPANDED(%eax)
    addl $EXPLORER_ENTRY_BYTES, %eax
    cmpl $EXPLORER_ENTRIES_END, %eax
    jb .Lexplorer_reset_expansion
    movl $1, EXPLORER_ROOT + EXPLORER_ENTRY_EXPANDED
    movl $-1, EXPLORER_MOUNTED
    movl $0, EXPLORER_TREE_OFFSET
    movl $0, EXPLORER_ITEM_OFFSET
    call .Lexplorer_current_root
    jmp boot_file_explorer_refresh

boot_file_explorer_cancel_click:
    movl $0, EXPLORER_LAST_PRESSED
    ret

# Only a generation change or an explicit reset rebuilds the RAM snapshot.
# An absent image is cached until the next reset or catalog invalidation.
boot_file_explorer_refresh:
    movl EXPLORER_MOUNTED, %eax
    testl %eax, %eax
    js .Lexplorer_rebuild
    movl FS_CATALOG_GENERATION, %edx
    cmpl EXPLORER_GENERATION, %edx
    jne .Lexplorer_rebuild
    ret
.Lexplorer_rebuild:
    fs_frame
    call boot_file_explorer_cancel_click
    movl $0, EXPLORER_SELECTED
    movl $0, EXPLORER_TREE_COUNT
    movl $0, EXPLORER_ITEM_COUNT
    cmpl $1, FS_CACHED
    je .Lexplorer_snapshot
    call .Lfs_open
    testl %eax, %eax
    jnz .Lexplorer_snapshot
    call .Lexplorer_current_root
    movl $0, EXPLORER_TREE_OFFSET
    movl $0, EXPLORER_ITEM_OFFSET
    xorl %eax, %eax
    jmp .Lexplorer_commit
.Lexplorer_snapshot:
    call .Lexplorer_copy_catalog
    call .Lexplorer_find_current
    call .Lexplorer_build_tree
    call .Lexplorer_build_items
    movl $1, %eax
.Lexplorer_commit:
    movl %eax, EXPLORER_MOUNTED
    movl FS_CATALOG_GENERATION, %edx
    movl %edx, EXPLORER_GENERATION
    jmp .Lfs_return

# EAX is an absolute row. Return BOOT_TEXT name, depth, then state flags.
boot_file_explorer_tree_row:
    cmpl EXPLORER_TREE_COUNT, %eax
    jae .Lexplorer_zero_row
    movl EXPLORER_TREE_ROWS + 4(,%eax,8), %edx
    movl EXPLORER_TREE_ROWS(,%eax,8), %eax
    xorl %ecx, %ecx
    cmpl EXPLORER_DIRECTORY, %eax
    sete %cl
    pushl %edx
    movl EXPLORER_ENTRY_CHILD(%eax), %edx
    testl %edx, %edx
    jz .Lexplorer_tree_flags_done
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%edx)
    jne .Lexplorer_tree_flags_done
    orl $2, %ecx
    cmpl $0, EXPLORER_ENTRY_EXPANDED(%eax)
    je .Lexplorer_tree_flags_done
    orl $4, %ecx
.Lexplorer_tree_flags_done:
    popl %edx
    addl $EXPLORER_ENTRY_NAME, %eax
    ret

# EAX is an absolute row. Return BOOT_TEXT name, raw kind, then selection.
boot_file_explorer_item_row:
    cmpl EXPLORER_ITEM_COUNT, %eax
    jae .Lexplorer_zero_row
    movl EXPLORER_ITEM_ROWS(,%eax,4), %eax
    movl EXPLORER_ENTRY_KIND(%eax), %edx
    xorl %ecx, %ecx
    cmpl EXPLORER_SELECTED, %eax
    sete %cl
    addl $EXPLORER_ENTRY_NAME, %eax
    ret
.Lexplorer_zero_row:
    xorl %eax, %eax
    xorl %edx, %edx
    xorl %ecx, %ecx
    ret

# EDX 1 addresses the expansion arrow. A label selects and expands its folder.
boot_file_explorer_tree_press:
    fs_frame
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_redraw
    cmpl EXPLORER_TREE_COUNT, %eax
    jae .Lexplorer_press_ignored
    movl EXPLORER_TREE_ROWS(,%eax,8), %ebx
    movl EXPLORER_ENTRY_CHILD(%ebx), %eax
    testl %eax, %eax
    jz .Lexplorer_no_branch
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%eax)
    jne .Lexplorer_no_branch
    cmpl $1, %edx
    jne .Lexplorer_select_branch
    xorl $1, EXPLORER_ENTRY_EXPANDED(%ebx)
    call .Lexplorer_build_tree
    jmp .Lexplorer_press_redraw
.Lexplorer_select_branch:
    cmpl $0, EXPLORER_ENTRY_EXPANDED(%ebx)
    je .Lexplorer_select_directory
.Lexplorer_no_branch:
    cmpl $1, %edx
    je .Lexplorer_press_ignored
    cmpl EXPLORER_DIRECTORY, %ebx
    je .Lexplorer_press_ignored
.Lexplorer_select_directory:
    movl %ebx, %eax
    call .Lexplorer_navigate
    jmp .Lexplorer_press_redraw

# First press selects. A second press on the same row within 500 ms and
# eight pixels navigates or returns the clicked file path to the compositor.
boot_file_explorer_item_press:
    fs_frame
    call .Lexplorer_press_guard
    jc .Lexplorer_press_redraw
    cmpl EXPLORER_ITEM_COUNT, %eax
    jae .Lexplorer_invalid_item_press
    movl EXPLORER_ITEM_ROWS(,%eax,4), %ebx
    call boot_get_ticks
    cmpl EXPLORER_LAST_PRESSED, %ebx
    jne .Lexplorer_arm_press
    movl EXPLORER_PRESS_SERIAL, %edx
    decl %edx
    cmpl EXPLORER_LAST_SERIAL, %edx
    jne .Lexplorer_arm_press
    movl %eax, %edx
    subl EXPLORER_PRESS_TICK, %edx
    cmpl $EXPLORER_DOUBLE_PRESS_TICKS, %edx
    ja .Lexplorer_arm_press
    movl EXPLORER_MOUSE_X, %edx
    subl EXPLORER_PRESS_X, %edx
    addl $EXPLORER_DOUBLE_PRESS_RADIUS, %edx
    cmpl $(2 * EXPLORER_DOUBLE_PRESS_RADIUS), %edx
    ja .Lexplorer_arm_press
    movl EXPLORER_MOUSE_Y, %edx
    subl EXPLORER_PRESS_Y, %edx
    addl $EXPLORER_DOUBLE_PRESS_RADIUS, %edx
    cmpl $(2 * EXPLORER_DOUBLE_PRESS_RADIUS), %edx
    ja .Lexplorer_arm_press

    call boot_file_explorer_cancel_click
    movl EXPLORER_ENTRY_KIND(%ebx), %ecx
    cmpl $FS_DIRECTORY, %ecx
    je .Lexplorer_select_directory
    cmpl $FS_LINK, %ecx
    jne .Lexplorer_open_item
    movl EXPLORER_ENTRY_PATH(%ebx), %ecx
    leal EXPLORER_ENTRY_PATH + 4(%ebx), %esi
    call .Lfs_find
    call .Lfs_resolve_regular
    movl $FS_LINK, %ecx
    testl %eax, %eax
    jz .Lexplorer_open_item
    movzbl FS_RECORD_TYPE(%eax), %ecx
.Lexplorer_open_item:
    leal EXPLORER_ENTRY_PATH(%ebx), %edx
    movl $2, %eax
    jmp .Lfs_return
.Lexplorer_arm_press:
    movl %ebx, EXPLORER_SELECTED
    movl %ebx, EXPLORER_LAST_PRESSED
    movl %eax, EXPLORER_PRESS_TICK
    movl EXPLORER_PRESS_SERIAL, %eax
    movl %eax, EXPLORER_LAST_SERIAL
    movl EXPLORER_MOUSE_X, %eax
    movl %eax, EXPLORER_PRESS_X
    movl EXPLORER_MOUSE_Y, %eax
    movl %eax, EXPLORER_PRESS_Y
    jmp .Lexplorer_press_redraw
.Lexplorer_invalid_item_press:
    call boot_file_explorer_cancel_click
    jmp .Lexplorer_press_ignored

boot_file_explorer_parent:
    fs_frame
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_redraw
    movl EXPLORER_DIRECTORY, %eax
    movl EXPLORER_ENTRY_PARENT(%eax), %eax
    testl %eax, %eax
    jz .Lexplorer_press_ignored
    call .Lexplorer_navigate
.Lexplorer_press_redraw:
    movl $1, %eax
    jmp .Lfs_return
.Lexplorer_press_ignored:
    xorl %eax, %eax
    jmp .Lfs_return

# Do not apply a click intended for rows visible before a catalog mutation.
# On stale state refresh, return carry and let the caller request a repaint.
.Lexplorer_press_guard:
    cmpl $-1, EXPLORER_MOUNTED
    je .Lexplorer_press_stale
    pushl %eax
    movl FS_CATALOG_GENERATION, %eax
    cmpl EXPLORER_GENERATION, %eax
    popl %eax
    jne .Lexplorer_press_stale
    clc
    ret
.Lexplorer_press_stale:
    call boot_file_explorer_refresh
    stc
    ret

.Lexplorer_current_root:
    movl $EXPLORER_ROOT, EXPLORER_DIRECTORY
    movl $1, EXPLORER_PATH
    movw $47, EXPLORER_PATH + 4
    ret

# A validated mount has unique paths and real directory parents. Snapshot
# them by slot, retaining expansion only when the old path still matches.
.Lexplorer_copy_catalog:
    movl $0, EXPLORER_ROOT + EXPLORER_ENTRY_CHILD
    movl $FS_CATALOG, %ebx
    movl $(EXPLORER_ROOT + EXPLORER_ENTRY_BYTES), %edi
.Lexplorer_copy_slot:
    movl $0, EXPLORER_ENTRY_CHILD(%edi)
    movzbl FS_RECORD_TYPE(%ebx), %eax
    testl %eax, %eax
    jz .Lexplorer_clear_slot
    cmpl $FS_DIRECTORY, %eax
    jne .Lexplorer_reset_slot_expansion
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%edi)
    jne .Lexplorer_reset_slot_expansion
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    cmpl %ecx, EXPLORER_ENTRY_PATH(%edi)
    jne .Lexplorer_reset_slot_expansion
    pushl %edi
    leal FS_RECORD_PATH(%ebx), %esi
    leal EXPLORER_ENTRY_PATH + 4(%edi), %edi
    cld
    repe cmpsb
    popl %edi
    je .Lexplorer_store_slot
.Lexplorer_reset_slot_expansion:
    movl $0, EXPLORER_ENTRY_EXPANDED(%edi)
.Lexplorer_store_slot:
    movl %eax, EXPLORER_ENTRY_KIND(%edi)
    pushl %edi
    leal EXPLORER_ENTRY_PATH(%edi), %edi
    leal FS_RECORD_PATH(%ebx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    call .Lexplorer_store_text
    popl %edi

    leal FS_RECORD_PATH(%ebx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    call .Lfs_parent_length
    pushl %ecx
    call .Lexplorer_find_directory
    popl %ecx
    movl %eax, EXPLORER_ENTRY_PARENT(%edi)

    # The root slash already separates its children; all other slashes are
    # immediately after the prefix returned by .Lfs_parent_length.
    cmpl $1, %ecx
    je .Lexplorer_basename_ready
    incl %ecx
.Lexplorer_basename_ready:
    leal FS_RECORD_PATH(%ebx,%ecx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %eax
    subl %ecx, %eax
    movl %eax, %ecx
    pushl %edi
    leal EXPLORER_ENTRY_NAME(%edi), %edi
    call .Lexplorer_store_text
    popl %edi
    jmp .Lexplorer_next_slot
.Lexplorer_clear_slot:
    movl $0, EXPLORER_ENTRY_KIND(%edi)
    movl $0, EXPLORER_ENTRY_EXPANDED(%edi)
.Lexplorer_next_slot:
    addl $FS_SECTOR_BYTES, %ebx
    addl $EXPLORER_ENTRY_BYTES, %edi
    cmpl $FS_CATALOG_END, %ebx
    jb .Lexplorer_copy_slot

    # Prepend records in reverse slot order. Process files first so each
    # parent's forward list is folders followed by files, stable by slot.
    xorl %ebx, %ebx
.Lexplorer_link_pass:
    leal EXPLORER_ENTRIES_END - EXPLORER_ENTRY_BYTES, %edi
.Lexplorer_link_slot:
    movl EXPLORER_ENTRY_KIND(%edi), %eax
    testl %eax, %eax
    jz .Lexplorer_link_next
    cmpl $FS_DIRECTORY, %eax
    sete %al
    cmpb %bl, %al
    jne .Lexplorer_link_next
    movl EXPLORER_ENTRY_PARENT(%edi), %edx
    testl %edx, %edx
    jz .Lexplorer_link_next
    movl EXPLORER_ENTRY_CHILD(%edx), %eax
    movl %eax, EXPLORER_ENTRY_NEXT(%edi)
    movl %edi, EXPLORER_ENTRY_CHILD(%edx)
.Lexplorer_link_next:
    subl $EXPLORER_ENTRY_BYTES, %edi
    cmpl $EXPLORER_ROOT, %edi
    ja .Lexplorer_link_slot
    incl %ebx
    cmpl $2, %ebx
    jb .Lexplorer_link_pass
    ret

.Lexplorer_store_text:
    movl %ecx, (%edi)
    addl $4, %edi
    cld
    rep movsb
    movb $0, (%edi)
    ret

# Return a snapshot slot from a canonical ESI/ECX directory key (or zero).
.Lexplorer_find_directory:
    cmpl $1, %ecx
    je .Lexplorer_find_root
    call .Lfs_find
    testl %eax, %eax
    jz .Lexplorer_find_done
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    jne .Lexplorer_find_none
    subl $FS_CATALOG, %eax
    shrl $9, %eax
    imull $EXPLORER_ENTRY_BYTES, %eax
    addl $(EXPLORER_ROOT + EXPLORER_ENTRY_BYTES), %eax
.Lexplorer_find_done:
    ret
.Lexplorer_find_none:
    xorl %eax, %eax
    ret
.Lexplorer_find_root:
    movl $EXPLORER_ROOT, %eax
    ret

# On external deletion or rename, return to the closest surviving ancestor.
.Lexplorer_find_current:
    movl EXPLORER_PATH, %ebx
    movl $(EXPLORER_PATH + 4), %esi
.Lexplorer_find_current_prefix:
    movl %ebx, %ecx
    call .Lexplorer_find_directory
    testl %eax, %eax
    jnz .Lexplorer_current_found
    movl %ebx, %ecx
    call .Lfs_parent_length
    movl %ecx, %ebx
    jmp .Lexplorer_find_current_prefix
.Lexplorer_current_found:
    movl %eax, EXPLORER_DIRECTORY
    cmpl EXPLORER_PATH, %ebx
    je .Lexplorer_current_unchanged
    movl %ebx, EXPLORER_PATH
    movb $0, EXPLORER_PATH + 4(%ebx)
    movl $0, EXPLORER_ITEM_OFFSET
.Lexplorer_current_unchanged:
    ret

# Iterative depth-first traversal over expanded directories. Parent paths
# strictly shorten toward root, so no recursion or per-depth stacks are needed.
.Lexplorer_build_tree:
    movl $EXPLORER_ROOT, %esi
    xorl %ebx, %ebx
    xorl %edx, %edx
.Lexplorer_tree_visit:
    movl %esi, EXPLORER_TREE_ROWS(,%edx,8)
    movl %ebx, EXPLORER_TREE_ROWS + 4(,%edx,8)
    incl %edx
    cmpl $0, EXPLORER_ENTRY_EXPANDED(%esi)
    je .Lexplorer_tree_sibling
    movl EXPLORER_ENTRY_CHILD(%esi), %eax
    testl %eax, %eax
    jz .Lexplorer_tree_sibling
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%eax)
    jne .Lexplorer_tree_sibling
    incl %ebx
    jmp .Lexplorer_tree_advance
.Lexplorer_tree_sibling:
    cmpl $EXPLORER_ROOT, %esi
    je .Lexplorer_tree_done
    movl EXPLORER_ENTRY_NEXT(%esi), %eax
    testl %eax, %eax
    jz .Lexplorer_tree_ascend
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%eax)
    je .Lexplorer_tree_advance
.Lexplorer_tree_ascend:
    movl EXPLORER_ENTRY_PARENT(%esi), %esi
    decl %ebx
    jmp .Lexplorer_tree_sibling
.Lexplorer_tree_advance:
    movl %eax, %esi
    jmp .Lexplorer_tree_visit
.Lexplorer_tree_done:
    movl %edx, EXPLORER_TREE_COUNT
    movl %edx, %eax
    movl $EXPLORER_TREE_OFFSET, %ecx
    jmp .Lexplorer_clamp_offset

.Lexplorer_build_items:
    movl EXPLORER_DIRECTORY, %eax
    movl EXPLORER_ENTRY_CHILD(%eax), %eax
    xorl %edx, %edx
.Lexplorer_next_item:
    testl %eax, %eax
    jz .Lexplorer_items_done
    movl %eax, EXPLORER_ITEM_ROWS(,%edx,4)
    incl %edx
    movl EXPLORER_ENTRY_NEXT(%eax), %eax
    jmp .Lexplorer_next_item
.Lexplorer_items_done:
    movl %edx, EXPLORER_ITEM_COUNT
    movl %edx, %eax
    movl $EXPLORER_ITEM_OFFSET, %ecx
.Lexplorer_clamp_offset:
    cmpl %eax, (%ecx)
    jb .Lexplorer_offset_done
    testl %eax, %eax
    jz .Lexplorer_store_offset
    decl %eax
.Lexplorer_round_page:
    xorl %edx, %edx
    movl $EXPLORER_ROWS_PER_PAGE, %edi
    divl %edi
    imull $EXPLORER_ROWS_PER_PAGE, %eax
.Lexplorer_store_offset:
    movl %eax, (%ecx)
.Lexplorer_offset_done:
    ret

.Lexplorer_navigate:
    movl %eax, %ebx
    cmpl EXPLORER_DIRECTORY, %ebx
    je .Lexplorer_expand_ancestors
    movl %ebx, EXPLORER_DIRECTORY
    movl $0, EXPLORER_SELECTED
    movl $0, EXPLORER_ITEM_OFFSET
    movl EXPLORER_ENTRY_PATH(%ebx), %ecx
    leal EXPLORER_ENTRY_PATH + 4(%ebx), %esi
    movl $EXPLORER_PATH, %edi
    call .Lexplorer_store_text
.Lexplorer_expand_ancestors:
    movl %ebx, %eax
.Lexplorer_expand_dir:
    movl $1, EXPLORER_ENTRY_EXPANDED(%eax)
    movl EXPLORER_ENTRY_PARENT(%eax), %eax
    testl %eax, %eax
    jnz .Lexplorer_expand_dir
    call .Lexplorer_build_tree
    call .Lexplorer_build_items

    movl EXPLORER_DIRECTORY, %edx
    xorl %eax, %eax
.Lexplorer_find_selected_row:
    cmpl EXPLORER_TREE_COUNT, %eax
    jae .Lexplorer_offset_done
    cmpl EXPLORER_TREE_ROWS(,%eax,8), %edx
    je .Lexplorer_scroll_selected
    incl %eax
    jmp .Lexplorer_find_selected_row
.Lexplorer_scroll_selected:
    movl $EXPLORER_TREE_OFFSET, %ecx
    movl %eax, %edx
    subl (%ecx), %edx
    cmpl $EXPLORER_ROWS_PER_PAGE, %edx
    jae .Lexplorer_round_page
    ret

.balign 4
boot_file_explorer_path:
    .long 1
    .asciz "/"
    .zero EXPLORER_TEXT_BYTES - 6
boot_file_explorer_tree_count:
    .long 0
boot_file_explorer_item_count:
    .long 0
boot_file_explorer_tree_offset:
    .long 0
boot_file_explorer_item_offset:
    .long 0
boot_file_explorer_generation:
    .long 0
boot_file_explorer_mounted:
    .long -1
boot_file_explorer_directory:
    .long EXPLORER_ROOT
boot_file_explorer_selected:
    .long 0
boot_file_explorer_last_pressed:
    .long 0
boot_file_explorer_press_serial:
    .long 0
boot_file_explorer_last_serial:
    .long 0
boot_file_explorer_press_tick:
    .long 0
boot_file_explorer_press_x:
    .long 0
boot_file_explorer_press_y:
    .long 0
boot_file_explorer_tree_rows:
    .zero (ATA_PRIVATE_SLOTS + 1) * 8
boot_file_explorer_item_rows:
    .zero ATA_PRIVATE_SLOTS * 4
boot_file_explorer_entries:
    .long FS_DIRECTORY, 0, 0, 0, 1
    .long 1
    .asciz "/"
    .zero EXPLORER_TEXT_BYTES - 6
    .long 3
    .asciz "C:\\"
    .zero EXPLORER_TEXT_BYTES - 8
    .zero ATA_PRIVATE_SLOTS * EXPLORER_ENTRY_BYTES
