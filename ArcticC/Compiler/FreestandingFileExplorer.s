.section .text
.code32

.set EXPLORER_DOUBLE_PRESS_TICKS, 50
.set EXPLORER_DOUBLE_PRESS_RADIUS, 8
.set EXPLORER_TEXT_BYTES, FS_PATH_MAX + 8
.set EXPLORER_HISTORY_CAPACITY, 16
.set EXPLORER_MAX_TABS, 4
.set EXPLORER_TAB_DATA_BYTES, (EXPLORER_HISTORY_CAPACITY + 2) * EXPLORER_TEXT_BYTES + 16
.set EXPLORER_TAB_BYTES, EXPLORER_TAB_DATA_BYTES + EXPLORER_TEXT_BYTES
.set EXPLORER_ENTRY_KIND, 0
.set EXPLORER_ENTRY_PARENT, 4
.set EXPLORER_ENTRY_CHILD, 8
.set EXPLORER_ENTRY_NEXT, 12
.set EXPLORER_ENTRY_EXPANDED, 16
.set EXPLORER_ENTRY_PATH, 20
.set EXPLORER_ENTRY_NAME, EXPLORER_ENTRY_PATH + EXPLORER_TEXT_BYTES
.set EXPLORER_ENTRY_SIZE, EXPLORER_ENTRY_NAME + EXPLORER_TEXT_BYTES
.set EXPLORER_ENTRY_MODIFIED, EXPLORER_ENTRY_SIZE + 4
.set EXPLORER_ENTRY_BYTES, EXPLORER_ENTRY_MODIFIED + 4
.set EXPLORER_ROOT, BOOT_LOAD_ADDRESS + (boot_file_explorer_entries - multiboot_header)
.set EXPLORER_ENTRIES_END, EXPLORER_ROOT + (ATA_PRIVATE_SLOTS + 1) * EXPLORER_ENTRY_BYTES
.set EXPLORER_TREE_ROWS, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_rows - multiboot_header)
.set EXPLORER_ITEM_ROWS, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_rows - multiboot_header)
.set EXPLORER_PATH, BOOT_LOAD_ADDRESS + (boot_file_explorer_path - multiboot_header)
.set EXPLORER_SEARCH_QUERY, BOOT_LOAD_ADDRESS + (boot_file_explorer_search_query - multiboot_header)
.set EXPLORER_TABS, BOOT_LOAD_ADDRESS + (.Lexplorer_tabs - multiboot_header)
.set EXPLORER_TAB_COUNT, BOOT_LOAD_ADDRESS + (boot_file_explorer_tab_count - multiboot_header)
.set EXPLORER_ACTIVE_TAB, BOOT_LOAD_ADDRESS + (boot_file_explorer_active_tab - multiboot_header)
.set EXPLORER_HISTORY, BOOT_LOAD_ADDRESS + (.Lexplorer_history - multiboot_header)
.set EXPLORER_HISTORY_INDEX, BOOT_LOAD_ADDRESS + (boot_file_explorer_history_index - multiboot_header)
.set EXPLORER_HISTORY_LAST, BOOT_LOAD_ADDRESS + (boot_file_explorer_history_last - multiboot_header)
.set EXPLORER_TREE_COUNT, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_count - multiboot_header)
.set EXPLORER_ITEM_COUNT, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_count - multiboot_header)
.set EXPLORER_TOTAL_ITEM_COUNT, BOOT_LOAD_ADDRESS + (boot_file_explorer_total_item_count - multiboot_header)
.set EXPLORER_TREE_OFFSET, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_offset - multiboot_header)
.set EXPLORER_ITEM_OFFSET, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_offset - multiboot_header)
.set EXPLORER_TREE_ROWS_PER_PAGE, BOOT_LOAD_ADDRESS + (boot_file_explorer_tree_rows_per_page - multiboot_header)
.set EXPLORER_ITEM_ROWS_PER_PAGE, BOOT_LOAD_ADDRESS + (boot_file_explorer_item_rows_per_page - multiboot_header)
.set EXPLORER_SORTED_BY_NAME, BOOT_LOAD_ADDRESS + (boot_file_explorer_sorted_by_name - multiboot_header)
.set EXPLORER_SORT_COLUMN, BOOT_LOAD_ADDRESS + (boot_file_explorer_sort_column - multiboot_header)
.set EXPLORER_SORT_DESCENDING, BOOT_LOAD_ADDRESS + (boot_file_explorer_sort_descending - multiboot_header)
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
.set EXPLORER_ACTION_STATUS, BOOT_LOAD_ADDRESS + (boot_file_explorer_action_status - multiboot_header)
.set EXPLORER_CLIP_MODE, BOOT_LOAD_ADDRESS + (.Lexplorer_clip_mode - multiboot_header)
.set EXPLORER_CLIP_PATH, BOOT_LOAD_ADDRESS + (.Lexplorer_clip_path - multiboot_header)
.set EXPLORER_CLIP_NAME, BOOT_LOAD_ADDRESS + (.Lexplorer_clip_name - multiboot_header)
.set EXPLORER_DESTINATION, BOOT_LOAD_ADDRESS + (.Lexplorer_destination - multiboot_header)
.set EXPLORER_EMPTY_TEXT, BOOT_LOAD_ADDRESS + (.Lexplorer_empty_text - multiboot_header)
.set EXPLORER_COPY_PAYLOAD, BOOT_LOAD_ADDRESS + (.Lexplorer_copy_payload - multiboot_header)
.set EXPLORER_MODIFIED_TEXT, BOOT_LOAD_ADDRESS + (.Lexplorer_modified_text - multiboot_header)
.set EXPLORER_MODIFIED_UNKNOWN, BOOT_LOAD_ADDRESS + (.Lexplorer_modified_unknown - multiboot_header)
.set EXPLORER_OPEN, 1
.set EXPLORER_CUT, 2
.set EXPLORER_COPY, 3
.set EXPLORER_PASTE, 4
.set EXPLORER_TRASH, 5
.set EXPLORER_REFRESH, 6
.set EXPLORER_ACTION_FAILED, 7
.set EXPLORER_DESTINATION_USED, 8
.set EXPLORER_KIND_IMAGE, 16
.set EXPLORER_KIND_PACKAGE, 17

.set EXPLORER_THUMB_MAX, 64
.set EXPLORER_THUMB_CACHE, BOOT_LOAD_ADDRESS + (.Lexplorer_thumb_cache - multiboot_header)
.set EXPLORER_THUMB_PIXELS, BOOT_LOAD_ADDRESS + (.Lexplorer_thumb_pixels - multiboot_header)
.set THUMB_CACHE_LENGTH, 0
.set THUMB_CACHE_CRC, 4
.set THUMB_CACHE_RASTER, 8
.set THUMB_CACHE_WIDTH, 12
.set THUMB_CACHE_HEIGHT, 16
.set THUMB_CACHE_FILE, 20
.set THUMB_CACHE_BYTES, THUMB_CACHE_FILE + FS_BINARY_MAX
.set THUMB_WIDTH, -16
.set THUMB_HEIGHT, -20
.set THUMB_X_STEP, -24
.set THUMB_Y_STEP, -28
.set THUMB_SOURCE, -32
.set THUMB_SOURCE_STRIDE, -36
.set THUMB_Y, -40
.set THUMB_ROWS_LEFT, -44
.set THUMB_FILE_LENGTH, -48
.set THUMB_FILE_CRC, -52
.set THUMB_SCRATCH, -56
.set CODEC_THUMB_COUNT, 24
.set CODEC_THUMB_LENGTH, 0
.set CODEC_THUMB_CRC, 4
.set CODEC_THUMB_WIDTH, 8
.set CODEC_THUMB_HEIGHT, 12
.set CODEC_THUMB_PIXELS, 16
.set CODEC_THUMB_BYTES, CODEC_THUMB_PIXELS + EXPLORER_THUMB_MAX * EXPLORER_THUMB_MAX * 4
.set CODEC_THUMB_SCRATCH_BYTES, 6 * 1024 * 1024
.set EXPLORER_CODEC_CACHE, BOOT_LOAD_ADDRESS + (.Lexplorer_codec_cache - multiboot_header)
.set EXPLORER_CODEC_NEXT, BOOT_LOAD_ADDRESS + (.Lexplorer_codec_next - multiboot_header)
.set EXPLORER_CODEC_INPUT, BOOT_LOAD_ADDRESS + (.Lexplorer_codec_input - multiboot_header)

.globl boot_file_explorer_reset
.globl boot_file_explorer_refresh
.globl boot_file_explorer_cancel_click
.globl boot_file_explorer_tree_row
.globl boot_file_explorer_item_row
.globl boot_file_explorer_item_details
.globl boot_file_explorer_item_thumbnail
.globl boot_file_explorer_tree_press
.globl boot_file_explorer_item_press
.globl boot_file_explorer_select_row
.globl boot_file_explorer_select_tree_row
.globl boot_file_explorer_selected_name
.globl boot_file_explorer_properties
.globl boot_file_explorer_new_folder
.globl boot_file_explorer_make_file
.globl boot_file_explorer_rename
.globl boot_file_explorer_toggle_sort
.globl boot_file_explorer_sorted_by_name
.globl boot_file_explorer_sort_by_column
.globl boot_file_explorer_sort_column
.globl boot_file_explorer_sort_descending
.globl boot_file_explorer_parent
.globl boot_file_explorer_path
.globl boot_file_explorer_tree_count
.globl boot_file_explorer_item_count
.globl boot_file_explorer_total_item_count
.globl boot_file_explorer_tree_offset
.globl boot_file_explorer_item_offset
.globl boot_file_explorer_press_serial
.globl boot_file_explorer_tab_count
.globl boot_file_explorer_active_tab
.globl boot_file_explorer_add_tab
.globl boot_file_explorer_select_tab
.globl boot_file_explorer_close_tab
.globl boot_file_explorer_tab_name
.globl boot_file_explorer_header_identity
.globl boot_file_explorer_breadcrumb_name
.globl boot_file_explorer_breadcrumb_open
.globl boot_file_explorer_search_query
.globl boot_file_explorer_set_search
.globl boot_file_explorer_set_page_rows

# EAX and EDX are nonzero tree and list capacities derived from the same
# rectangles used by the painters and mouse handlers.
boot_file_explorer_set_page_rows:
    fs_frame
    cmpl EXPLORER_TREE_ROWS_PER_PAGE, %eax
    jne .Lexplorer_store_page_rows
    cmpl EXPLORER_ITEM_ROWS_PER_PAGE, %edx
    je .Lfs_return
.Lexplorer_store_page_rows:
    movl %eax, EXPLORER_TREE_ROWS_PER_PAGE
    movl %edx, EXPLORER_ITEM_ROWS_PER_PAGE
    movl EXPLORER_TREE_COUNT, %eax
    movl $EXPLORER_TREE_OFFSET, %ecx
    call .Lexplorer_clamp_offset
    movl EXPLORER_ITEM_COUNT, %eax
    movl $EXPLORER_ITEM_OFFSET, %ecx
    call .Lexplorer_clamp_offset
    jmp .Lfs_return

boot_file_explorer_reset:
    fs_frame
    movl $0, EXPLORER_ACTION_STATUS
    movl $1, EXPLORER_TAB_COUNT
    movl $0, EXPLORER_ACTIVE_TAB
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
    movl $0, EXPLORER_SELECTED
    call .Lexplorer_current_root
    call .Lexplorer_reset_history
    call boot_file_explorer_refresh
    jmp .Lfs_return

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
    fs_frame EXPLORER_TEXT_BYTES
    call boot_file_explorer_cancel_click
    leal -12-EXPLORER_TEXT_BYTES(%ebp), %edi
    call .Lexplorer_save_selection
    movl $0, EXPLORER_SELECTED
    movl $0, EXPLORER_TREE_COUNT
    movl $0, EXPLORER_ITEM_COUNT
    movl $0, EXPLORER_TOTAL_ITEM_COUNT
    cmpl $1, FS_CACHED
    je .Lexplorer_snapshot
    call .Lfs_open
    testl %eax, %eax
    jnz .Lexplorer_snapshot
    call .Lexplorer_current_root
    call .Lexplorer_reset_history
    movl $0, EXPLORER_TREE_OFFSET
    movl $0, EXPLORER_ITEM_OFFSET
    xorl %eax, %eax
    jmp .Lexplorer_commit
.Lexplorer_snapshot:
    call .Lexplorer_copy_catalog
    call .Lexplorer_find_current
    call .Lexplorer_build_tree
    call .Lexplorer_build_items
    leal -12-EXPLORER_TEXT_BYTES(%ebp), %eax
    call .Lexplorer_restore_selection
    movl $1, %eax
.Lexplorer_commit:
    movl %eax, EXPLORER_MOUNTED
    movl FS_CATALOG_GENERATION, %edx
    movl %edx, EXPLORER_GENERATION
    jmp .Lfs_return

boot_file_explorer_add_tab:
    fs_frame
    cmpl $EXPLORER_MAX_TABS, EXPLORER_TAB_COUNT
    jae .Lexplorer_press_ignored
    call .Lexplorer_save_active_tab
    call boot_file_explorer_refresh
    movl EXPLORER_TAB_COUNT, %eax
    movl %eax, EXPLORER_ACTIVE_TAB
    incl EXPLORER_TAB_COUNT
    call boot_file_explorer_cancel_click
    movl $0, EXPLORER_SELECTED
    movl $0, EXPLORER_ITEM_OFFSET
    movl $0, EXPLORER_SEARCH_QUERY
    movb $0, EXPLORER_SEARCH_QUERY + 4
    call .Lexplorer_reset_history
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_redraw
    call .Lexplorer_build_items
    jmp .Lexplorer_press_redraw

boot_file_explorer_select_tab:
    fs_frame
    cmpl EXPLORER_TAB_COUNT, %eax
    jae .Lexplorer_press_ignored
    cmpl EXPLORER_ACTIVE_TAB, %eax
    je .Lexplorer_press_ignored
    movl %eax, %ebx
    call .Lexplorer_save_active_tab
    call boot_file_explorer_refresh
    movl %ebx, EXPLORER_ACTIVE_TAB
    call .Lexplorer_load_active_tab
    jmp .Lexplorer_press_redraw

boot_file_explorer_close_tab:
    fs_frame
    cmpl $1, EXPLORER_TAB_COUNT
    jbe .Lexplorer_press_ignored
    cmpl EXPLORER_TAB_COUNT, %eax
    jae .Lexplorer_press_ignored
    movl %eax, %ebx
    call .Lexplorer_save_active_tab
    call boot_file_explorer_refresh
    decl EXPLORER_TAB_COUNT
    movl EXPLORER_ACTIVE_TAB, %eax
    cmpl %eax, %ebx
    jb .Lexplorer_close_shift_active
    cmpl EXPLORER_TAB_COUNT, %eax
    jb .Lexplorer_close_store_active
.Lexplorer_close_shift_active:
    decl %eax
.Lexplorer_close_store_active:
    movl %eax, EXPLORER_ACTIVE_TAB

    # Keep visual order and pick the right neighbor when closing the active
    # tab, or its left neighbor when closing the last one in the strip.
    imull $EXPLORER_TAB_BYTES, %ebx, %edi
    addl $EXPLORER_TABS, %edi
    leal EXPLORER_TAB_BYTES(%edi), %esi
    movl EXPLORER_TAB_COUNT, %ecx
    subl %ebx, %ecx
    imull $(EXPLORER_TAB_BYTES / 4), %ecx
    cld
    rep movsl
    call .Lexplorer_load_active_tab
    jmp .Lexplorer_press_redraw

# Only inactive tabs depend on saved snapshots. Resolve selection by path
# after rebuilding the shared rows so recycled catalog slots cannot select
# a different item.
.Lexplorer_save_active_tab:
    imull $EXPLORER_TAB_BYTES, EXPLORER_ACTIVE_TAB, %edi
    addl $EXPLORER_TABS, %edi
    movl $EXPLORER_PATH, %esi
    movl $(EXPLORER_TAB_DATA_BYTES / 4), %ecx
    cld
    rep movsl
.Lexplorer_save_selection:
    movl EXPLORER_SELECTED, %eax
    testl %eax, %eax
    jz .Lexplorer_save_no_selection
    movl EXPLORER_ENTRY_PATH(%eax), %ecx
    leal EXPLORER_ENTRY_PATH + 4(%eax), %esi
    jmp .Lexplorer_store_text
.Lexplorer_save_no_selection:
    movl $0, (%edi)
    ret

.Lexplorer_load_active_tab:
    call boot_file_explorer_cancel_click
    movl $0, EXPLORER_SELECTED
    imull $EXPLORER_TAB_BYTES, EXPLORER_ACTIVE_TAB, %esi
    addl $EXPLORER_TABS, %esi
    movl $EXPLORER_PATH, %edi
    movl $(EXPLORER_TAB_DATA_BYTES / 4), %ecx
    cld
    rep movsl
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_tab_no_media
    pushl %esi
    call .Lexplorer_find_current
    call .Lexplorer_apply_directory
    popl %eax
.Lexplorer_restore_selection:
    movl (%eax), %ecx
    testl %ecx, %ecx
    jz .Lexplorer_tab_selection_done
    leal 4(%eax), %esi
    call .Lexplorer_find_entry
    testl %eax, %eax
    jz .Lexplorer_tab_selection_done
    xorl %edx, %edx
.Lexplorer_tab_selection_row:
    cmpl EXPLORER_ITEM_COUNT, %edx
    jae .Lexplorer_select_destination_tree
    cmpl EXPLORER_ITEM_ROWS(,%edx,4), %eax
    je .Lexplorer_select_destination_tree_found
    incl %edx
    jmp .Lexplorer_tab_selection_row
.Lexplorer_tab_no_media:
    call .Lexplorer_current_root
    movl $0, EXPLORER_TREE_OFFSET
    movl $0, EXPLORER_ITEM_OFFSET
    jmp .Lexplorer_reset_history
.Lexplorer_tab_selection_done:
    ret

# Each tab title identifies its folder, independent of the selected item.
boot_file_explorer_tab_name:
    cmpl EXPLORER_TAB_COUNT, %eax
    jae .Lexplorer_zero_row
    fs_frame
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_tab_root_name
    cmpl EXPLORER_ACTIVE_TAB, %eax
    je .Lexplorer_tab_current_name
    imull $EXPLORER_TAB_BYTES, %eax
    movl EXPLORER_TABS(%eax), %ebx
    leal EXPLORER_TABS + 4(%eax), %esi
    call .Lexplorer_find_path_prefix
    jmp .Lexplorer_tab_folder_name
.Lexplorer_tab_current_name:
    movl EXPLORER_DIRECTORY, %eax
    jmp .Lexplorer_tab_folder_name
.Lexplorer_tab_root_name:
    movl $EXPLORER_ROOT, %eax
.Lexplorer_tab_folder_name:
    leal EXPLORER_ENTRY_NAME(%eax), %eax
    movl $FS_DIRECTORY, %edx
    jmp .Lfs_return

# Slot zero is always the drive root. Up to three recent path components
# follow it, ordered from the oldest visible parent to the current folder.
boot_file_explorer_breadcrumb_name:
    call .Lexplorer_breadcrumb_entry
    testl %eax, %eax
    jz .Lexplorer_zero_row
    addl $EXPLORER_ENTRY_NAME, %eax
    movl $FS_DIRECTORY, %edx
    ret

boot_file_explorer_breadcrumb_open:
    fs_frame
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_ignored
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_ignored
    call .Lexplorer_breadcrumb_entry
    testl %eax, %eax
    jz .Lexplorer_press_ignored
    call .Lexplorer_navigate
    jmp .Lexplorer_press_redraw

.Lexplorer_breadcrumb_entry:
    testl %eax, %eax
    jz .Lexplorer_find_root
    cmpl $3, %eax
    ja .Lexplorer_find_none
    movl %eax, %ecx
    movl EXPLORER_DIRECTORY, %eax
    xorl %edx, %edx
.Lexplorer_breadcrumb_collect:
    cmpl $EXPLORER_ROOT, %eax
    je .Lexplorer_breadcrumb_choose
    pushl %eax
    incl %edx
    movl EXPLORER_ENTRY_PARENT(%eax), %eax
    cmpl $3, %edx
    jb .Lexplorer_breadcrumb_collect
.Lexplorer_breadcrumb_choose:
    xorl %eax, %eax
    cmpl %edx, %ecx
    ja .Lexplorer_breadcrumb_chosen
    movl -4(%esp,%ecx,4), %eax
.Lexplorer_breadcrumb_chosen:
    leal (%esp,%edx,4), %esp
    ret

# EAX is a BOOT_TEXT query or zero to clear. Reject oversize and malformed
# UTF-8 atomically, leaving the previous view intact on rejected input.
boot_file_explorer_set_search:
    fs_frame
    movl %eax, %ebx
    call boot_file_explorer_refresh
    xorl %ecx, %ecx
    testl %ebx, %ebx
    jz .Lexplorer_search_store
    movl (%ebx), %ecx
    cmpl $FS_PATH_MAX, %ecx
    ja .Lexplorer_press_ignored
    leal 4(%ebx), %esi
    pushl %ecx
    call .Lfs_validate_utf8
    popl %ecx
    testl %eax, %eax
    jz .Lexplorer_press_ignored
.Lexplorer_search_store:
    movl $EXPLORER_SEARCH_QUERY, %edi
    call .Lexplorer_store_text
    call boot_file_explorer_cancel_click
    movl $0, EXPLORER_SELECTED
    movl $0, EXPLORER_ITEM_OFFSET
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_redraw
    call .Lexplorer_build_items
    jmp .Lexplorer_press_redraw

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
    cmpl EXPLORER_SELECTED, %eax
    jne .Lexplorer_tree_name
    orl $8, %ecx
.Lexplorer_tree_name:
    addl $EXPLORER_ENTRY_NAME, %eax
    ret

# EAX is an absolute row. Return BOOT_TEXT name, display kind, then selection.
boot_file_explorer_item_row:
    cmpl EXPLORER_ITEM_COUNT, %eax
    jae .Lexplorer_zero_row
    movl EXPLORER_ITEM_ROWS(,%eax,4), %eax
    call .Lexplorer_display_kind
    xorl %ecx, %ecx
    cmpl EXPLORER_SELECTED, %eax
    sete %cl
    addl $EXPLORER_ENTRY_NAME, %eax
    ret

# The heading shows file identity for a selected file and otherwise the path
# location. Use the same image and package classification as the item pane.
boot_file_explorer_header_identity:
    movl EXPLORER_SELECTED, %eax
    testl %eax, %eax
    jz .Lexplorer_header_folder
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%eax)
    jne .Lexplorer_header_kind
.Lexplorer_header_folder:
    movl EXPLORER_DIRECTORY, %eax
.Lexplorer_header_kind:
    call .Lexplorer_display_kind
    addl $EXPLORER_ENTRY_NAME, %eax
    ret

.Lexplorer_display_kind:
    movl EXPLORER_ENTRY_KIND(%eax), %edx
    cmpl $FS_BINARY, %edx
    jne .Lexplorer_display_kind_done
    movl EXPLORER_ENTRY_NAME(%eax), %ecx
    cmpl $4, %ecx
    jb .Lexplorer_display_kind_done
    movl EXPLORER_ENTRY_NAME(%eax,%ecx), %edx
    orl $0x20202020, %edx
    cmpl $0x6d70702e, %edx             # .ppm
    je .Lexplorer_item_image
    cmpl $0x676e702e, %edx             # .png
    je .Lexplorer_item_image
    cmpl $0x67706a2e, %edx             # .jpg
    je .Lexplorer_item_image
    cmpl $0x6765706a, %edx             # jpeg
    jne .Lexplorer_test_package
    cmpl $5, %ecx
    jb .Lexplorer_test_package
    cmpb $46, EXPLORER_ENTRY_NAME-1(%eax,%ecx)
    jne .Lexplorer_test_package
.Lexplorer_item_image:
    movl $EXPLORER_KIND_IMAGE, %edx
    ret
.Lexplorer_test_package:
    movl $FS_BINARY, %edx
    cmpl $6, %ecx
    jb .Lexplorer_display_kind_done
    movzwl EXPLORER_ENTRY_NAME+2(%eax,%ecx), %edx
    orl $0x2020, %edx
    cmpl $0x7070, %edx
    jne .Lexplorer_item_binary
    movl EXPLORER_ENTRY_NAME-2(%eax,%ecx), %edx
    orl $0x20202020, %edx
    cmpl $0x6163612e, %edx             # .aca followed by pp
    jne .Lexplorer_item_binary
    movl $EXPLORER_KIND_PACKAGE, %edx
    ret
.Lexplorer_item_binary:
    movl $FS_BINARY, %edx
.Lexplorer_display_kind_done:
    ret

# EAX is an absolute visible item row. Return packed BGRA in EAX and the
# aspect-fitted width and height in EDX/ECX, or all zero. Consume the output
# before the next call, as it may point into shared scratch or a cache slot.
boot_file_explorer_item_thumbnail:
    cmpl EXPLORER_ITEM_COUNT, %eax
    jae .Lexplorer_zero_row
    fs_frame 44
    movl EXPLORER_ITEM_ROWS(,%eax,4), %eax
    call .Lexplorer_display_kind
    cmpl $EXPLORER_KIND_IMAGE, %edx
    jne .Lexplorer_thumbnail_none
    movl %eax, %esi

    # Snapshot entries and the validated filesystem catalog use the same
    # slot numbering. Reuse an image after rename or unrelated disk writes.
    subl $(EXPLORER_ROOT + EXPLORER_ENTRY_BYTES), %eax
    xorl %edx, %edx
    movl $EXPLORER_ENTRY_BYTES, %ecx
    divl %ecx
    cmpl $ATA_PRIVATE_SLOTS, %eax
    jae .Lexplorer_thumbnail_none
    movl %eax, %edi
    shll $9, %eax
    leal FS_CATALOG(%eax), %ebx
    cmpb $FS_BINARY, FS_RECORD_TYPE(%ebx)
    jne .Lexplorer_thumbnail_none
    movzwl FS_RECORD_BINARY_LENGTH(%ebx), %ecx
    movl FS_RECORD_BINARY_CRC(%ebx), %edx
    movl EXPLORER_ENTRY_NAME(%esi), %eax
    movl EXPLORER_ENTRY_NAME(%esi,%eax), %ebx
    orl $0x20202020, %ebx
    cmpl $0x6d70702e, %ebx             # .ppm
    jne .Lexplorer_codec_thumbnail
    imull $THUMB_CACHE_BYTES, %edi
    addl $EXPLORER_THUMB_CACHE, %edi
    cmpl THUMB_CACHE_LENGTH(%edi), %ecx
    jne .Lexplorer_read_thumbnail
    cmpl THUMB_CACHE_CRC(%edi), %edx
    je .Lexplorer_thumbnail_ready
.Lexplorer_read_thumbnail:
    movl %ecx, THUMB_CACHE_LENGTH(%edi)
    movl %edx, THUMB_CACHE_CRC(%edi)
    movl $0, THUMB_CACHE_RASTER(%edi)
    leal EXPLORER_ENTRY_PATH(%esi), %eax
    pushl %edi
    addl $THUMB_CACHE_FILE, %edi
    movl $FS_BINARY_MAX, %ecx
    call boot_fs_read_binary
    popl %edi
    leal THUMB_CACHE_FILE(%edi), %esi
    movl %eax, %ecx
    call boot_ppm_decode_rgb8
    testl %eax, %eax
    jz .Lexplorer_thumbnail_none
    movl %esi, THUMB_CACHE_RASTER(%edi)
    movl %eax, THUMB_CACHE_WIDTH(%edi)
    movl %edx, THUMB_CACHE_HEIGHT(%edi)
.Lexplorer_thumbnail_ready:
    movl THUMB_CACHE_RASTER(%edi), %eax
    testl %eax, %eax
    jz .Lexplorer_thumbnail_none
    movl %eax, THUMB_SOURCE(%ebp)
    movl $EXPLORER_THUMB_MAX, THUMB_WIDTH(%ebp)
    movl $EXPLORER_THUMB_MAX, THUMB_HEIGHT(%ebp)
    movl THUMB_CACHE_WIDTH(%edi), %ecx
    movl THUMB_CACHE_HEIGHT(%edi), %eax
    cmpl %ecx, %eax
    ja .Lexplorer_thumbnail_fit_height
    call .Lexplorer_thumbnail_extent
    movl %eax, THUMB_HEIGHT(%ebp)
    jmp .Lexplorer_thumbnail_steps
.Lexplorer_thumbnail_fit_height:
    xchgl %ecx, %eax
    call .Lexplorer_thumbnail_extent
    movl %eax, THUMB_WIDTH(%ebp)
.Lexplorer_thumbnail_steps:
    # 16:16 fixed-point nearest-neighbor steps eliminate per-pixel division.
    movl THUMB_CACHE_WIDTH(%edi), %eax
    leal (%eax,%eax,2), %ecx
    movl %ecx, THUMB_SOURCE_STRIDE(%ebp)
    shll $16, %eax
    xorl %edx, %edx
    divl THUMB_WIDTH(%ebp)
    movl %eax, THUMB_X_STEP(%ebp)
    movl THUMB_CACHE_HEIGHT(%edi), %eax
    shll $16, %eax
    xorl %edx, %edx
    divl THUMB_HEIGHT(%ebp)
    movl %eax, THUMB_Y_STEP(%ebp)
    movl THUMB_HEIGHT(%ebp), %eax
    movl %eax, THUMB_ROWS_LEFT(%ebp)
    movl $0, THUMB_Y(%ebp)
    movl $EXPLORER_THUMB_PIXELS, %edi
.Lexplorer_thumbnail_row:
    movl THUMB_Y(%ebp), %eax
    shrl $16, %eax
    imull THUMB_SOURCE_STRIDE(%ebp), %eax
    movl THUMB_SOURCE(%ebp), %esi
    addl %eax, %esi
    movl THUMB_WIDTH(%ebp), %ecx
    xorl %edx, %edx
.Lexplorer_thumbnail_pixel:
    movl %edx, %eax
    shrl $16, %eax
    leal (%eax,%eax,2), %eax
    movzbl (%esi,%eax), %ebx
    shll $16, %ebx
    movb 1(%esi,%eax), %bh
    movb 2(%esi,%eax), %bl
    orl $0xff000000, %ebx
    movl %ebx, (%edi)
    addl $4, %edi
    addl THUMB_X_STEP(%ebp), %edx
    decl %ecx
    jnz .Lexplorer_thumbnail_pixel
    movl THUMB_Y_STEP(%ebp), %eax
    addl %eax, THUMB_Y(%ebp)
    decl THUMB_ROWS_LEFT(%ebp)
    jnz .Lexplorer_thumbnail_row
    movl $EXPLORER_THUMB_PIXELS, %eax
    movl THUMB_WIDTH(%ebp), %edx
    movl THUMB_HEIGHT(%ebp), %ecx
    jmp .Lfs_return

# Cache the decoded PNG/JPEG thumbnail (or a failed decode) by payload. A
# rename or gallery repaint can then reuse it without reading the disk.
.Lexplorer_codec_thumbnail:
    testl %ecx, %ecx
    jz .Lexplorer_thumbnail_none
    movl %ecx, THUMB_FILE_LENGTH(%ebp)
    movl %edx, THUMB_FILE_CRC(%ebp)
    movl $EXPLORER_CODEC_CACHE, %edi
    movl $CODEC_THUMB_COUNT, %ebx
.Lexplorer_codec_find:
    cmpl %ecx, CODEC_THUMB_LENGTH(%edi)
    jne .Lexplorer_codec_next_slot
    cmpl %edx, CODEC_THUMB_CRC(%edi)
    je .Lexplorer_codec_ready
.Lexplorer_codec_next_slot:
    addl $CODEC_THUMB_BYTES, %edi
    decl %ebx
    jnz .Lexplorer_codec_find

    leal EXPLORER_ENTRY_PATH(%esi), %eax
    movl $EXPLORER_CODEC_INPUT, %edi
    movl $FS_BINARY_MAX, %ecx
    call boot_fs_read_binary
    cmpl THUMB_FILE_LENGTH(%ebp), %eax
    jne .Lexplorer_thumbnail_none
    movl $CODEC_THUMB_SCRATCH_BYTES, %eax
    call boot_scratch_take
    testl %eax, %eax
    jz .Lexplorer_thumbnail_none
    movl %eax, THUMB_SCRATCH(%ebp)
    movl EXPLORER_CODEC_NEXT, %edi
    imull $CODEC_THUMB_BYTES, %edi
    addl $EXPLORER_CODEC_CACHE, %edi
    incl EXPLORER_CODEC_NEXT
    cmpl $CODEC_THUMB_COUNT, EXPLORER_CODEC_NEXT
    jb .Lexplorer_codec_slot_selected
    movl $0, EXPLORER_CODEC_NEXT
.Lexplorer_codec_slot_selected:
    movl THUMB_FILE_LENGTH(%ebp), %eax
    movl %eax, CODEC_THUMB_LENGTH(%edi)
    movl THUMB_FILE_CRC(%ebp), %edx
    movl %edx, CODEC_THUMB_CRC(%edi)
    movl $0, CODEC_THUMB_WIDTH(%edi)
    movl $0, CODEC_THUMB_HEIGHT(%edi)
    pushl $CODEC_THUMB_SCRATCH_BYTES
    pushl THUMB_SCRATCH(%ebp)
    leal CODEC_THUMB_HEIGHT(%edi), %edx
    pushl %edx
    leal CODEC_THUMB_WIDTH(%edi), %edx
    pushl %edx
    leal CODEC_THUMB_PIXELS(%edi), %edx
    pushl %edx
    pushl %eax
    pushl $EXPLORER_CODEC_INPUT
    call boot_decode_image_thumbnail
    addl $28, %esp
    movl %eax, %ebx
    movl THUMB_SCRATCH(%ebp), %eax
    call boot_scratch_release
    testl %ebx, %ebx
    jnz .Lexplorer_codec_ready
    movl $0, CODEC_THUMB_WIDTH(%edi)
.Lexplorer_codec_ready:
    movl CODEC_THUMB_WIDTH(%edi), %edx
    testl %edx, %edx
    jz .Lexplorer_thumbnail_none
    movl CODEC_THUMB_HEIGHT(%edi), %ecx
    leal CODEC_THUMB_PIXELS(%edi), %eax
    jmp .Lfs_return
.Lexplorer_thumbnail_none:
    xorl %eax, %eax
    xorl %edx, %edx
    xorl %ecx, %ecx
    jmp .Lfs_return

# EAX smaller and ECX larger dimension. Round to the nearest visible pixel.
.Lexplorer_thumbnail_extent:
    imull $EXPLORER_THUMB_MAX, %eax
    movl %ecx, %edx
    shrl $1, %edx
    addl %edx, %eax
    xorl %edx, %edx
    divl %ecx
    testl %eax, %eax
    jnz .Lexplorer_thumbnail_extent_done
    incl %eax
.Lexplorer_thumbnail_extent_done:
    ret
.Lexplorer_zero_row:
    xorl %eax, %eax
    xorl %edx, %edx
    xorl %ecx, %ecx
    ret

# EAX is an absolute right-pane row. Return the modification date as a NUL
# string in EAX and its logical size in EDX (-1 for directories and links).
# The formatted text is reused by each call; '-' is used when no date is known.
boot_file_explorer_item_details:
    cmpl EXPLORER_ITEM_COUNT, %eax
    jae .Lexplorer_no_details
    movl EXPLORER_ITEM_ROWS(,%eax,4), %eax
    movl EXPLORER_ENTRY_SIZE(%eax), %edx
    movl EXPLORER_ENTRY_MODIFIED(%eax), %ecx
    testl %ecx, %ecx
    jz .Lexplorer_unknown_modified
    fs_frame
    movl %edx, %esi
    movl %ecx, %ebx
    movl $EXPLORER_MODIFIED_TEXT, %edi

    movl %ebx, %eax
    shrl $16, %eax
    andl $31, %eax
    jz .Lexplorer_invalid_modified
    call .Lexplorer_modified_digits
    incl %edi

    movl %ebx, %eax
    shrl $21, %eax
    andl $15, %eax
    jz .Lexplorer_invalid_modified
    cmpl $12, %eax
    ja .Lexplorer_invalid_modified
    call .Lexplorer_modified_digits
    incl %edi

    movl %ebx, %eax
    shrl $25, %eax
    addl $1980, %eax
    xorl %edx, %edx
    movl $100, %ecx
    divl %ecx
    pushl %edx
    call .Lexplorer_modified_digits
    popl %eax
    call .Lexplorer_modified_digits
    incl %edi

    movl %ebx, %eax
    shrl $11, %eax
    andl $31, %eax
    cmpl $23, %eax
    ja .Lexplorer_invalid_modified
    call .Lexplorer_modified_digits
    incl %edi

    movl %ebx, %eax
    shrl $5, %eax
    andl $63, %eax
    cmpl $59, %eax
    ja .Lexplorer_invalid_modified
    call .Lexplorer_modified_digits
    movl $EXPLORER_MODIFIED_TEXT, %eax
    movl %esi, %edx
    jmp .Lfs_return
.Lexplorer_invalid_modified:
    movl $EXPLORER_MODIFIED_UNKNOWN, %eax
    movl %esi, %edx
    jmp .Lfs_return
.Lexplorer_no_details:
    movl $-1, %edx
.Lexplorer_unknown_modified:
    movl $EXPLORER_MODIFIED_UNKNOWN, %eax
    ret

# Format an integer 0..99 into the two positions at EDI.
.Lexplorer_modified_digits:
    xorl %edx, %edx
    movl $10, %ecx
    divl %ecx
    addb $'0', %al
    addb $'0', %dl
    movb %al, (%edi)
    movb %dl, 1(%edi)
    addl $2, %edi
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

    jmp .Lexplorer_open_selection

.Lexplorer_open_selection:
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

# EAX is an absolute item row. Select it without arming left double-click;
# a blank area, out-of-range row or stale snapshot leaves no selection.
boot_file_explorer_select_row:
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_select_none
    cmpl EXPLORER_ITEM_COUNT, %eax
    jae .Lexplorer_select_none
    movl EXPLORER_ITEM_ROWS(,%eax,4), %eax
    jmp .Lexplorer_store_selection

# Selecting a tree row does not navigate or expand it. Flag 8 in tree_row
# reports the selected menu target independently of the current directory.
boot_file_explorer_select_tree_row:
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_select_none
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_select_none
    cmpl EXPLORER_TREE_COUNT, %eax
    jae .Lexplorer_select_none
    movl EXPLORER_TREE_ROWS(,%eax,8), %eax
.Lexplorer_store_selection:
    movl %eax, EXPLORER_SELECTED
    movl $1, %eax
    ret
.Lexplorer_select_none:
    movl $0, EXPLORER_SELECTED
    xorl %eax, %eax
    ret

# Return the selected item's BOOT_TEXT basename in EAX, or zero.
boot_file_explorer_selected_name:
    call .Lexplorer_press_guard
    jc .Lexplorer_selected_name_none
    movl EXPLORER_SELECTED, %eax
    testl %eax, %eax
    jz .Lexplorer_selected_name_none
    addl $EXPLORER_ENTRY_NAME, %eax
    ret
.Lexplorer_selected_name_none:
    xorl %eax, %eax
    ret

# Return the selected item's absolute BOOT_TEXT path in EAX, its raw kind
# in EDX, and its payload size in ECX (-1 for kinds without a byte size).
boot_file_explorer_properties:
    call .Lexplorer_press_guard
    jc .Lexplorer_properties_none
    movl EXPLORER_SELECTED, %eax
    testl %eax, %eax
    jz .Lexplorer_properties_none
    movl EXPLORER_ENTRY_KIND(%eax), %edx
    movl EXPLORER_ENTRY_SIZE(%eax), %ecx
    addl $EXPLORER_ENTRY_PATH, %eax
    ret
.Lexplorer_properties_none:
    xorl %eax, %eax
    xorl %edx, %edx
    movl $-1, %ecx
    ret

# Name mutations take an EAX BOOT_TEXT basename and return one on success,
# zero for a stale selection or unavailable/denied write, -1 if the new path
# is occupied, -2 for an invalid component, and -3 for a non-empty rename.
boot_file_explorer_new_folder:
    movl $FS_DIRECTORY, %edx
    jmp .Lexplorer_create_named_entry

boot_file_explorer_make_file:
    movl $FS_FILE, %edx
.Lexplorer_create_named_entry:
    fs_frame
    movl %edx, %ebx
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_ignored
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_ignored
    movl $EXPLORER_PATH, %edx
    call .Lexplorer_build_child_path
    testl %eax, %eax
    jz .Lexplorer_bad_name
    call .Lexplorer_find_destination
    testl %eax, %eax
    jnz .Lexplorer_name_in_use
    cmpl $FS_DIRECTORY, %ebx
    je .Lexplorer_create_folder
    pushl $EXPLORER_EMPTY_TEXT
    pushl $BOOT_TEXT
    pushl $EXPLORER_DESTINATION
    pushl $BOOT_TEXT
    call boot_fs_write_text
    addl $16, %esp
    jmp .Lexplorer_complete_mutation
.Lexplorer_create_folder:
    pushl $EXPLORER_DESTINATION
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
    jmp .Lexplorer_complete_mutation

boot_file_explorer_rename:
    fs_frame
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_ignored
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_ignored
    movl EXPLORER_SELECTED, %ebx
    testl %ebx, %ebx
    jz .Lexplorer_press_ignored
    cmpl $EXPLORER_ROOT, %ebx
    je .Lexplorer_press_ignored
    movl EXPLORER_ENTRY_PARENT(%ebx), %edx
    testl %edx, %edx
    jz .Lexplorer_press_ignored
    addl $EXPLORER_ENTRY_PATH, %edx
    call .Lexplorer_build_child_path
    testl %eax, %eax
    jz .Lexplorer_bad_name
    movl EXPLORER_ENTRY_PATH(%ebx), %ecx
    leal EXPLORER_ENTRY_PATH + 4(%ebx), %esi
    call .Lfs_find
    testl %eax, %eax
    jz .Lexplorer_press_ignored
    movl %eax, %edi                  # Verified source catalog record.
    call .Lexplorer_find_destination
    cmpl %edi, %eax
    je .Lexplorer_press_redraw       # Typing the same name changes nothing.
    testl %eax, %eax
    jnz .Lexplorer_name_in_use
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    je .Lexplorer_rename_directory
    leal EXPLORER_ENTRY_PATH(%ebx), %eax
    pushl $EXPLORER_DESTINATION
    pushl $BOOT_TEXT
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_move
    addl $16, %esp
    jmp .Lexplorer_complete_mutation

.Lexplorer_rename_directory:
    # Only an empty directory has no dependent paths. Commit its rename to
    # the original sector; never create a second directory then delete it.
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%edi)
    jnz .Lexplorer_press_ignored
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%edi)
    jnz .Lexplorer_press_ignored
    leal FS_RECORD_PATH(%edi), %esi
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    xorl %eax, %eax
    call .Lfs_child
    testl %eax, %eax
    jnz .Lexplorer_nonempty_rename
    movl %edi, %ebx
    call .Lfs_clear_record
    movb $FS_DIRECTORY, FS_WRITE + FS_RECORD_TYPE
    movl EXPLORER_DESTINATION, %ecx
    movb %cl, FS_WRITE + FS_RECORD_PATH_LENGTH
    movl $(EXPLORER_DESTINATION + 4), %esi
    movl $(FS_WRITE + FS_RECORD_PATH), %edi
    cld
    rep movsb
    movl %ebx, %eax
    call .Lfs_store_record
    testl %eax, %eax
    jz .Lexplorer_press_ignored
    movl EXPLORER_SELECTED, %edx
    cmpl EXPLORER_DIRECTORY, %edx
    jne .Lexplorer_complete_mutation
    movl EXPLORER_DESTINATION, %ecx
    movl $(EXPLORER_DESTINATION + 4), %esi
    movl $EXPLORER_PATH, %edi
    call .Lexplorer_store_text
    imull $EXPLORER_TEXT_BYTES, EXPLORER_HISTORY_INDEX, %edi
    addl $EXPLORER_HISTORY, %edi
    movl EXPLORER_DESTINATION, %ecx
    movl $(EXPLORER_DESTINATION + 4), %esi
    call .Lexplorer_store_text

.Lexplorer_complete_mutation:
    testl %eax, %eax
    jz .Lexplorer_press_ignored
    call boot_file_explorer_refresh
    call .Lexplorer_select_destination
    jmp .Lexplorer_press_redraw
.Lexplorer_bad_name:
    movl $-2, %eax
    jmp .Lfs_return
.Lexplorer_name_in_use:
    movl $-1, %eax
    jmp .Lfs_return
.Lexplorer_nonempty_rename:
    movl $-3, %eax
    jmp .Lfs_return

# EAX is the basename, EDX the parent (both BOOT_TEXT). Use the filesystem's
# canonical join and keep the result stable across later calls and refresh.
.Lexplorer_build_child_path:
    testl %eax, %eax
    jz .Lexplorer_child_path_done
    pushl %eax
    pushl $BOOT_TEXT
    pushl %edx
    pushl $BOOT_TEXT
    call boot_fs_child_path
    addl $16, %esp
    testl %eax, %eax
    jz .Lexplorer_child_path_done
    movl (%eax), %ecx
    leal 4(%eax), %esi
    movl $EXPLORER_DESTINATION, %edi
    call .Lexplorer_store_text
.Lexplorer_child_path_done:
    ret

.Lexplorer_find_destination:
    movl $(EXPLORER_DESTINATION + 4), %esi
    movl EXPLORER_DESTINATION, %ecx
    jmp .Lfs_find

.Lexplorer_select_destination:
    call .Lexplorer_find_destination
    testl %eax, %eax
    jz .Lexplorer_select_destination_done
    call .Lexplorer_slot_to_entry
    xorl %edx, %edx
.Lexplorer_select_destination_row:
    cmpl EXPLORER_ITEM_COUNT, %edx
    jae .Lexplorer_select_destination_tree
    cmpl EXPLORER_ITEM_ROWS(,%edx,4), %eax
    je .Lexplorer_select_destination_found
    incl %edx
    jmp .Lexplorer_select_destination_row
.Lexplorer_select_destination_found:
    movl %eax, EXPLORER_SELECTED
    movl %edx, %eax
    subl EXPLORER_ITEM_OFFSET, %edx
    cmpl EXPLORER_ITEM_ROWS_PER_PAGE, %edx
    jb .Lexplorer_select_destination_done
    movl $EXPLORER_ITEM_OFFSET, %ecx
    jmp .Lexplorer_round_page
.Lexplorer_select_destination_tree:
    xorl %edx, %edx
.Lexplorer_select_destination_tree_row:
    cmpl EXPLORER_TREE_COUNT, %edx
    jae .Lexplorer_select_destination_done
    cmpl EXPLORER_TREE_ROWS(,%edx,8), %eax
    je .Lexplorer_select_destination_tree_found
    incl %edx
    jmp .Lexplorer_select_destination_tree_row
.Lexplorer_select_destination_tree_found:
    movl %eax, EXPLORER_SELECTED
.Lexplorer_select_destination_done:
    ret

boot_file_explorer_toggle_sort:
    xorl %eax, %eax
    cmpl $1, EXPLORER_SORT_COLUMN
    setne %al

# Columns: 0 catalog order; 1 name; 2 modification date; 3 type; 4 size.
# Repeating the current column reverses its direction. Keep the selection.
boot_file_explorer_sort_by_column:
    fs_frame
    cmpl $4, %eax
    ja .Lexplorer_press_ignored
    movl %eax, %ebx
    call boot_file_explorer_cancel_click
    call boot_file_explorer_refresh
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_ignored
    testl %ebx, %ebx
    jz .Lexplorer_sort_new_column
    cmpl EXPLORER_SORT_COLUMN, %ebx
    jne .Lexplorer_sort_new_column
    xorl $1, EXPLORER_SORT_DESCENDING
    jmp .Lexplorer_rebuild_sorted_items
.Lexplorer_sort_new_column:
    movl %ebx, EXPLORER_SORT_COLUMN
    movl $0, EXPLORER_SORT_DESCENDING
.Lexplorer_rebuild_sorted_items:
    xorl %eax, %eax
    cmpl $1, %ebx
    sete %al
    movl %eax, EXPLORER_SORTED_BY_NAME
    movl $0, EXPLORER_ITEM_OFFSET
    call .Lexplorer_build_items
    jmp .Lexplorer_press_redraw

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

# EAX is an explorer toolbar action. Retain the mounted/selection rules in
# one place so faded controls and pointer hit tests agree.
boot_file_explorer_action_enabled:
    cmpl $EXPLORER_REFRESH, %eax
    je .Lexplorer_action_enabled
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_action_disabled
    cmpl $EXPLORER_PASTE, %eax
    je .Lexplorer_action_can_paste
    movl EXPLORER_SELECTED, %edx
    testl %edx, %edx
    jz .Lexplorer_action_disabled
    cmpl $EXPLORER_OPEN, %eax
    je .Lexplorer_action_enabled
    cmpl $FS_FILE, EXPLORER_ENTRY_KIND(%edx)
    je .Lexplorer_action_enabled
    cmpl $FS_BINARY, EXPLORER_ENTRY_KIND(%edx)
    je .Lexplorer_action_enabled
.Lexplorer_action_disabled:
    xorl %eax, %eax
    ret
.Lexplorer_action_can_paste:
    cmpl $0, EXPLORER_CLIP_MODE
    je .Lexplorer_action_disabled
.Lexplorer_action_enabled:
    movl $1, %eax
    ret

# EAX is the toolbar action. Return the same redraw/open codes as item_press.
boot_file_explorer_action:
    fs_frame
    movl %eax, %ebx
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_redraw
    call boot_file_explorer_action_enabled
    testl %eax, %eax
    jz .Lexplorer_press_ignored
    cmpl $EXPLORER_OPEN, %ebx
    je .Lexplorer_toolbar_open
    cmpl $EXPLORER_PASTE, %ebx
    je .Lexplorer_toolbar_paste
    cmpl $EXPLORER_REFRESH, %ebx
    je .Lexplorer_toolbar_refresh
    movl EXPLORER_SELECTED, %eax
    cmpl $EXPLORER_TRASH, %ebx
    je .Lexplorer_toolbar_trash

    movl %eax, %edx
    movl EXPLORER_ENTRY_PATH(%edx), %ecx
    leal EXPLORER_ENTRY_PATH + 4(%edx), %esi
    movl $EXPLORER_CLIP_PATH, %edi
    call .Lexplorer_store_text
    movl EXPLORER_ENTRY_NAME(%edx), %ecx
    leal EXPLORER_ENTRY_NAME + 4(%edx), %esi
    movl $EXPLORER_CLIP_NAME, %edi
    call .Lexplorer_store_text
    movl %ebx, EXPLORER_CLIP_MODE
    jmp .Lexplorer_toolbar_done
.Lexplorer_toolbar_open:
    movl EXPLORER_SELECTED, %ebx
    jmp .Lexplorer_open_selection
.Lexplorer_toolbar_paste:
    movl $EXPLORER_ACTION_FAILED, EXPLORER_ACTION_STATUS
    call .Lexplorer_paste
    testl %eax, %eax
    jz .Lexplorer_press_redraw
    cmpl $EXPLORER_CUT, EXPLORER_CLIP_MODE
    jne .Lexplorer_toolbar_done
    movl $0, EXPLORER_CLIP_MODE
    jmp .Lexplorer_toolbar_done
.Lexplorer_toolbar_trash:
    leal EXPLORER_ENTRY_PATH(%eax), %eax
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_trash_file
    addl $8, %esp
    testl %eax, %eax
    jz .Lexplorer_toolbar_failed
    jmp .Lexplorer_toolbar_done
.Lexplorer_toolbar_refresh:
    movl $-1, EXPLORER_MOUNTED
    call boot_file_explorer_refresh
    testl %eax, %eax
    jz .Lexplorer_toolbar_failed
.Lexplorer_toolbar_done:
    movl %ebx, EXPLORER_ACTION_STATUS
    jmp .Lexplorer_press_redraw
.Lexplorer_toolbar_failed:
    movl $EXPLORER_ACTION_FAILED, EXPLORER_ACTION_STATUS
    jmp .Lexplorer_press_redraw

# Use canonical components from the verified catalog. Refuse an occupied
# target before invoking the filesystem APIs, which can overwrite data.
.Lexplorer_paste:
    pushl %ebx
    movl EXPLORER_PATH, %ecx
    movl EXPLORER_CLIP_NAME, %eax
    addl %ecx, %eax
    cmpl $1, %ecx
    je .Lexplorer_destination_length
    incl %eax
.Lexplorer_destination_length:
    cmpl $FS_PATH_MAX, %eax
    ja .Lexplorer_paste_failed
    movl %eax, EXPLORER_DESTINATION
    movl $(EXPLORER_PATH + 4), %esi
    movl $(EXPLORER_DESTINATION + 4), %edi
    cld
    rep movsb
    cmpl $(EXPLORER_DESTINATION + 5), %edi
    je .Lexplorer_append_clip_name
    movb $47, (%edi)
    incl %edi
.Lexplorer_append_clip_name:
    movl $(EXPLORER_CLIP_NAME + 4), %esi
    movl EXPLORER_CLIP_NAME, %ecx
    rep movsb
    movl $(EXPLORER_DESTINATION + 4), %esi
    movl EXPLORER_DESTINATION, %ecx
    call .Lfs_find
    testl %eax, %eax
    jnz .Lexplorer_destination_used
    cmpl $EXPLORER_CUT, EXPLORER_CLIP_MODE
    je .Lexplorer_paste_move

    movl $(EXPLORER_CLIP_PATH + 4), %esi
    movl EXPLORER_CLIP_PATH, %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lexplorer_paste_failed
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    je .Lexplorer_copy_binary
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lexplorer_paste_failed
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    movl %ecx, EXPLORER_COPY_PAYLOAD
    leal FS_RECORD_TEXT(%eax), %esi
    movl $(EXPLORER_COPY_PAYLOAD + 4), %edi
    rep movsb
    pushl $EXPLORER_COPY_PAYLOAD
    pushl $BOOT_TEXT
    pushl $EXPLORER_DESTINATION
    pushl $BOOT_TEXT
    call boot_fs_write_text
    addl $16, %esp
    jmp .Lexplorer_paste_return
.Lexplorer_copy_binary:
    movl $EXPLORER_CLIP_PATH, %eax
    movl $(EXPLORER_COPY_PAYLOAD + 4), %edi
    movl $FS_BINARY_MAX, %ecx
    call boot_fs_read_binary
    testl %eax, %eax
    jz .Lexplorer_paste_failed
    movl %eax, %ecx
    movl $EXPLORER_DESTINATION, %eax
    movl $(EXPLORER_COPY_PAYLOAD + 4), %esi
    call boot_fs_write_binary
    jmp .Lexplorer_paste_return
.Lexplorer_paste_move:
    pushl $EXPLORER_DESTINATION
    pushl $BOOT_TEXT
    pushl $EXPLORER_CLIP_PATH
    pushl $BOOT_TEXT
    call boot_fs_move
    addl $16, %esp
    jmp .Lexplorer_paste_return
.Lexplorer_destination_used:
    movl $EXPLORER_DESTINATION_USED, EXPLORER_ACTION_STATUS
.Lexplorer_paste_failed:
    xorl %eax, %eax
.Lexplorer_paste_return:
    popl %ebx
    ret

# EAX is -1 for Back or +1 for Forward. History holds paths because catalog
# slots can be recycled. Skip paths whose directories have been removed.
boot_file_explorer_history_move:
    fs_frame
    movl %eax, %edi
    call boot_file_explorer_cancel_click
    call .Lexplorer_press_guard
    jc .Lexplorer_press_redraw
    cmpl $1, EXPLORER_MOUNTED
    jne .Lexplorer_press_ignored
    movl EXPLORER_HISTORY_INDEX, %ebx
.Lexplorer_history_search:
    addl %edi, %ebx
    cmpl EXPLORER_HISTORY_LAST, %ebx
    ja .Lexplorer_press_ignored
    imull $EXPLORER_TEXT_BYTES, %ebx, %eax
    movl EXPLORER_HISTORY(%eax), %ecx
    leal EXPLORER_HISTORY + 4(%eax), %esi
    call .Lexplorer_find_directory
    testl %eax, %eax
    jz .Lexplorer_history_search
    cmpl EXPLORER_DIRECTORY, %eax
    je .Lexplorer_history_search
    movl %ebx, EXPLORER_HISTORY_INDEX
    call .Lexplorer_apply_directory
    jmp .Lexplorer_press_redraw

.Lexplorer_reset_history:
    movl $0, EXPLORER_HISTORY_INDEX
    movl $0, EXPLORER_HISTORY_LAST
    movl EXPLORER_PATH, %ecx
    movl $(EXPLORER_PATH + 4), %esi
    movl $EXPLORER_HISTORY, %edi
    jmp .Lexplorer_store_text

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
    movl $0, EXPLORER_SEARCH_QUERY
    movb $0, EXPLORER_SEARCH_QUERY + 4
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
    movl FS_RECORD_MODIFIED(%ebx), %ecx
    movl %ecx, EXPLORER_ENTRY_MODIFIED(%edi)
    movl $-1, %ecx
    cmpl $FS_FILE, %eax
    je .Lexplorer_store_size
    cmpl $FS_BINARY, %eax
    jne .Lexplorer_size_ready
.Lexplorer_store_size:
    # The catalog retains the logical length even for compressed text.
    movzwl FS_RECORD_TEXT_LENGTH(%ebx), %ecx
.Lexplorer_size_ready:
    movl %ecx, EXPLORER_ENTRY_SIZE(%edi)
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
    jmp .Lexplorer_slot_to_entry

.Lexplorer_find_entry:
    cmpl $1, %ecx
    je .Lexplorer_find_root
    call .Lfs_find
    testl %eax, %eax
    jz .Lexplorer_find_done
.Lexplorer_slot_to_entry:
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
    call .Lexplorer_find_path_prefix
.Lexplorer_current_found:
    movl %eax, EXPLORER_DIRECTORY
    cmpl EXPLORER_PATH, %ebx
    je .Lexplorer_current_unchanged
    movl %ebx, EXPLORER_PATH
    movb $0, EXPLORER_PATH + 4(%ebx)
    movl $0, EXPLORER_ITEM_OFFSET
    movl $0, EXPLORER_SEARCH_QUERY
    movb $0, EXPLORER_SEARCH_QUERY + 4
    # The current history card must describe the real fallback directory,
    # so going Back and Forward can return to it after a deletion.
    imull $EXPLORER_TEXT_BYTES, EXPLORER_HISTORY_INDEX, %edi
    addl $EXPLORER_HISTORY, %edi
    movl %ebx, %ecx
    movl $(EXPLORER_PATH + 4), %esi
    jmp .Lexplorer_store_text
.Lexplorer_current_unchanged:
    ret

.Lexplorer_find_path_prefix:
    movl %ebx, %ecx
    call .Lexplorer_find_directory
    testl %eax, %eax
    jnz .Lexplorer_current_unchanged
    movl %ebx, %ecx
    call .Lfs_parent_length
    movl %ecx, %ebx
    jmp .Lexplorer_find_path_prefix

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
    xorl %ecx, %ecx
.Lexplorer_next_item:
    testl %eax, %eax
    jz .Lexplorer_items_done
    incl %ecx
    cmpl $0, EXPLORER_SEARCH_QUERY
    je .Lexplorer_include_item
    call .Lexplorer_name_contains_search
    jnc .Lexplorer_advance_item
.Lexplorer_include_item:
    movl %eax, EXPLORER_ITEM_ROWS(,%edx,4)
    incl %edx
.Lexplorer_advance_item:
    movl EXPLORER_ENTRY_NEXT(%eax), %eax
    jmp .Lexplorer_next_item
.Lexplorer_items_done:
    movl %edx, EXPLORER_ITEM_COUNT
    movl %ecx, EXPLORER_TOTAL_ITEM_COUNT
    cmpl $0, EXPLORER_SORT_COLUMN
    je .Lexplorer_items_offset
    call .Lexplorer_sort_items
.Lexplorer_items_offset:
    movl %edx, %eax
    movl $EXPLORER_ITEM_OFFSET, %ecx
.Lexplorer_clamp_offset:
    cmpl %eax, (%ecx)
    jb .Lexplorer_keep_offset
    testl %eax, %eax
    jz .Lexplorer_store_offset
    decl %eax
    jmp .Lexplorer_round_page
.Lexplorer_keep_offset:
    movl (%ecx), %eax
.Lexplorer_round_page:
    xorl %edx, %edx
    movl EXPLORER_ITEM_ROWS_PER_PAGE, %edi
    cmpl $EXPLORER_TREE_OFFSET, %ecx
    jne .Lexplorer_divide_page
    movl EXPLORER_TREE_ROWS_PER_PAGE, %edi
.Lexplorer_divide_page:
    divl %edi
    imull %edi, %eax
.Lexplorer_store_offset:
    movl %eax, (%ecx)
.Lexplorer_offset_done:
    ret

# Fold a Slovenian continuation byte after a matching UTF-8 lead in AH.
.macro explorer_fold_slovenian byte
    cmpb $0xc4, %ah
    jne .Lexplorer_fold_c5\@
    cmpb $0x8c, \byte                # Č
    je .Lexplorer_fold_lower\@
    jmp .Lexplorer_fold_done\@
.Lexplorer_fold_c5\@:
    cmpb $0xc5, %ah
    jne .Lexplorer_fold_done\@
    cmpb $0xa0, \byte                # Š
    je .Lexplorer_fold_lower\@
    cmpb $0xbd, \byte                # Ž
    jne .Lexplorer_fold_done\@
.Lexplorer_fold_lower\@:
    incb \byte
.Lexplorer_fold_done\@:
.endm

# Carry means the validated nonempty query occurs within the basename.
# Scan bounded byte ranges, folding ASCII and Slovenian case.
.Lexplorer_name_contains_search:
    pushal
    movl EXPLORER_ENTRY_NAME(%eax), %ecx
    movl EXPLORER_SEARCH_QUERY, %ebx
    subl %ebx, %ecx
    jb .Lexplorer_search_miss
    leal EXPLORER_ENTRY_NAME + 4(%eax), %esi
    leal (%esi,%ecx), %ebp
    leal EXPLORER_SEARCH_QUERY + 4(%ebx), %ebx
.Lexplorer_search_candidate:
    movl %esi, %edi
    movl $(EXPLORER_SEARCH_QUERY + 4), %ecx
.Lexplorer_search_byte:
    movzbl (%edi), %eax
    movzbl (%ecx), %edx
    cmpb %dl, %al
    je .Lexplorer_search_matching_byte
    cmpl $(EXPLORER_SEARCH_QUERY + 4), %ecx
    je .Lexplorer_search_fold_ascii
    movb -1(%ecx), %ah
    explorer_fold_slovenian %al
    explorer_fold_slovenian %dl
.Lexplorer_search_fold_ascii:
    call .Lexplorer_compare_folded_bytes
    jne .Lexplorer_search_next_candidate
.Lexplorer_search_matching_byte:
    incl %edi
    incl %ecx
    cmpl %ebx, %ecx
    jb .Lexplorer_search_byte
    popal
    stc
    ret
.Lexplorer_search_next_candidate:
    incl %esi
    cmpl %ebp, %esi
    jbe .Lexplorer_search_candidate
.Lexplorer_search_miss:
    popal
    clc
    ret

.Lexplorer_compare_folded_bytes:
    cmpb $65, %al
    jb .Lexplorer_fold_right_byte
    cmpb $90, %al
    ja .Lexplorer_fold_right_byte
    orb $32, %al
.Lexplorer_fold_right_byte:
    cmpb $65, %dl
    jb .Lexplorer_folded_compare
    cmpb $90, %dl
    ja .Lexplorer_folded_compare
    orb $32, %dl
.Lexplorer_folded_compare:
    cmpb %dl, %al
    ret

# Catalog rows already group folders before other items. Stable insertion
# sort the bounded right-pane index only, preserving the groups and tree.
.Lexplorer_sort_items:
    pushal
    movl $1, %ebp
.Lexplorer_sort_next:
    cmpl EXPLORER_ITEM_COUNT, %ebp
    jae .Lexplorer_sort_done
    movl %ebp, %ebx
    pushl EXPLORER_ITEM_ROWS(,%ebp,4)
.Lexplorer_sort_previous:
    testl %ebx, %ebx
    jz .Lexplorer_sort_insert
    movl EXPLORER_ITEM_ROWS - 4(,%ebx,4), %esi
    movl (%esp), %edi
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%esi)
    jne .Lexplorer_sort_key
    cmpl $FS_DIRECTORY, EXPLORER_ENTRY_KIND(%edi)
    jne .Lexplorer_sort_insert
.Lexplorer_sort_key:
    movl EXPLORER_SORT_COLUMN, %eax
    cmpl $2, %eax
    je .Lexplorer_sort_modified
    cmpl $3, %eax
    je .Lexplorer_sort_type
    cmpl $4, %eax
    jne .Lexplorer_sort_names
    movl EXPLORER_ENTRY_SIZE(%esi), %eax
    movl EXPLORER_ENTRY_SIZE(%edi), %edx
    cmpl $-1, %eax
    je .Lexplorer_sort_unknown_size
    cmpl $-1, %edx
    je .Lexplorer_sort_insert
    jmp .Lexplorer_sort_compare_key
.Lexplorer_sort_unknown_size:
    cmpl $-1, %edx
    jne .Lexplorer_sort_shift
    jmp .Lexplorer_sort_names
.Lexplorer_sort_modified:
    movl EXPLORER_ENTRY_MODIFIED(%esi), %eax
    movl EXPLORER_ENTRY_MODIFIED(%edi), %edx
    testl %eax, %eax
    jz .Lexplorer_sort_unknown_modified
    testl %edx, %edx
    jz .Lexplorer_sort_insert
    jmp .Lexplorer_sort_compare_key
.Lexplorer_sort_unknown_modified:
    testl %edx, %edx
    jnz .Lexplorer_sort_shift
    jmp .Lexplorer_sort_names
.Lexplorer_sort_type:
    movl %esi, %eax
    call .Lexplorer_display_kind
    pushl %edx
    movl %edi, %eax
    call .Lexplorer_display_kind
    popl %eax
.Lexplorer_sort_compare_key:
    cmpl %edx, %eax
    jne .Lexplorer_sort_order
.Lexplorer_sort_names:
    addl $(EXPLORER_ENTRY_NAME + 4), %esi
    addl $(EXPLORER_ENTRY_NAME + 4), %edi
.Lexplorer_sort_byte:
    movzbl (%esi), %eax
    movzbl (%edi), %edx
    incl %esi
    incl %edi
    call .Lexplorer_compare_folded_bytes
    jne .Lexplorer_sort_order
    testb %al, %al
    jnz .Lexplorer_sort_byte
    jmp .Lexplorer_sort_insert
.Lexplorer_sort_order:
    seta %al
    xorb EXPLORER_SORT_DESCENDING, %al
    jz .Lexplorer_sort_insert
.Lexplorer_sort_shift:
    movl EXPLORER_ITEM_ROWS - 4(,%ebx,4), %eax
    movl %eax, EXPLORER_ITEM_ROWS(,%ebx,4)
    decl %ebx
    jmp .Lexplorer_sort_previous
.Lexplorer_sort_insert:
    popl %eax
    movl %eax, EXPLORER_ITEM_ROWS(,%ebx,4)
    incl %ebp
    jmp .Lexplorer_sort_next
.Lexplorer_sort_done:
    popal
    ret

.Lexplorer_navigate:
    cmpl EXPLORER_DIRECTORY, %eax
    je .Lexplorer_apply_directory
    # A new visit after Back replaces the abandoned forward history.
    movl EXPLORER_HISTORY_INDEX, %edx
    cmpl $(EXPLORER_HISTORY_CAPACITY - 1), %edx
    jb .Lexplorer_history_append
    movl $(EXPLORER_HISTORY + EXPLORER_TEXT_BYTES), %esi
    movl $EXPLORER_HISTORY, %edi
    movl $((EXPLORER_HISTORY_CAPACITY - 1) * EXPLORER_TEXT_BYTES), %ecx
    cld
    rep movsb
    decl %edx
.Lexplorer_history_append:
    incl %edx
    movl %edx, EXPLORER_HISTORY_INDEX
    movl %edx, EXPLORER_HISTORY_LAST
    imull $EXPLORER_TEXT_BYTES, %edx
    leal EXPLORER_HISTORY(%edx), %edi
    movl EXPLORER_ENTRY_PATH(%eax), %ecx
    leal EXPLORER_ENTRY_PATH + 4(%eax), %esi
    call .Lexplorer_store_text

.Lexplorer_apply_directory:
    movl %eax, %ebx
    cmpl EXPLORER_DIRECTORY, %ebx
    je .Lexplorer_expand_ancestors
    movl %ebx, EXPLORER_DIRECTORY
    movl $0, EXPLORER_SELECTED
    movl $0, EXPLORER_ITEM_OFFSET
    movl $0, EXPLORER_SEARCH_QUERY
    movb $0, EXPLORER_SEARCH_QUERY + 4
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
    cmpl EXPLORER_TREE_ROWS_PER_PAGE, %edx
    jae .Lexplorer_round_page
    ret

.Lexplorer_modified_text:
    .asciz "00.00.0000 00:00"
.Lexplorer_modified_unknown:
    .asciz "-"
.balign 4
boot_file_explorer_path:
    .long 1
    .asciz "/"
    .zero EXPLORER_TEXT_BYTES - 6
# Keep all per-tab fields contiguous from EXPLORER_PATH.
boot_file_explorer_search_query:
    .zero EXPLORER_TEXT_BYTES
boot_file_explorer_history_index:
    .long 0
boot_file_explorer_history_last:
    .long 0
boot_file_explorer_tree_offset:
    .long 0
boot_file_explorer_item_offset:
    .long 0
.Lexplorer_history:
    .long 1
    .asciz "/"
    .zero EXPLORER_HISTORY_CAPACITY * EXPLORER_TEXT_BYTES - 6
boot_file_explorer_tab_count:
    .long 1
boot_file_explorer_active_tab:
    .long 0
.Lexplorer_tabs:
    .zero EXPLORER_MAX_TABS * EXPLORER_TAB_BYTES
boot_file_explorer_action_status:
    .long 0
.Lexplorer_clip_mode:
    .long 0
.Lexplorer_clip_path:
    .zero EXPLORER_TEXT_BYTES
.Lexplorer_clip_name:
    .zero EXPLORER_TEXT_BYTES
.Lexplorer_destination:
    .zero EXPLORER_TEXT_BYTES
.Lexplorer_empty_text:
    .long 0
.Lexplorer_copy_payload:
    .zero 4 + FS_BINARY_MAX
boot_file_explorer_tree_count:
    .long 0
boot_file_explorer_item_count:
    .long 0
boot_file_explorer_total_item_count:
    .long 0
boot_file_explorer_sorted_by_name:
    .long 0
boot_file_explorer_sort_column:
    .long 0
boot_file_explorer_sort_descending:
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
    .long -1, 0
    .zero ATA_PRIVATE_SLOTS * EXPLORER_ENTRY_BYTES
.Lexplorer_thumb_cache:
    .zero ATA_PRIVATE_SLOTS * THUMB_CACHE_BYTES
.Lexplorer_thumb_pixels:
    .zero EXPLORER_THUMB_MAX * EXPLORER_THUMB_MAX * 4
.balign 16
.Lexplorer_codec_cache:
    .zero CODEC_THUMB_COUNT * CODEC_THUMB_BYTES
.Lexplorer_codec_next:
    .long 0
.Lexplorer_codec_input:
    .zero FS_BINARY_MAX
