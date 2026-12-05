.section .text
.code32

# These are GUI-owned copies of validated ArcticFS records. In particular,
# drawing the picker does not allocate strings or keep pointers into the
# filesystem's scratch record or mutable catalog.
.set FILE_PICKER_ROWS, 6
.set PICKER_TEXT_SIZE, FS_PATH_MAX + 8
.set PICKER_ROW_SIZE, 4 + PICKER_TEXT_SIZE
.set PICKER_OPEN, 1
.set PICKER_SAVE, 2
.set PICKER_INVALID, 1
.set PICKER_UNAVAILABLE, 2
.set PICKER_IS_DIRECTORY, 3
.set PICKER_NAME_TAKEN, 7
.set PICKER_CREATE_FAILED, 8
.set PICKER_KEY_BASE, 0x110000
.set PICKER_MODE, BOOT_LOAD_ADDRESS + (boot_file_picker_mode - multiboot_header)
.set PICKER_DIRECTORY, BOOT_LOAD_ADDRESS + (boot_file_picker_directory - multiboot_header)
.set PICKER_FILENAME, BOOT_LOAD_ADDRESS + (boot_file_picker_filename - multiboot_header)
.set PICKER_CURSOR, BOOT_LOAD_ADDRESS + (boot_file_picker_filename_cursor - multiboot_header)
.set PICKER_NAME_SELECTED, BOOT_LOAD_ADDRESS + (boot_file_picker_filename_selected - multiboot_header)
.set PICKER_SELECTED, BOOT_LOAD_ADDRESS + (boot_file_picker_selected - multiboot_header)
.set PICKER_PAGE, BOOT_LOAD_ADDRESS + (boot_file_picker_page_index - multiboot_header)
.set PICKER_NEXT, BOOT_LOAD_ADDRESS + (boot_file_picker_has_next - multiboot_header)
.set PICKER_ERROR, BOOT_LOAD_ADDRESS + (boot_file_picker_error - multiboot_header)
.set PICKER_CREATING_FOLDER, BOOT_LOAD_ADDRESS + (boot_file_picker_creating_folder - multiboot_header)
.set PICKER_PENDING_FILE, BOOT_LOAD_ADDRESS + (boot_file_picker_pending_file - multiboot_header)
.set PICKER_CHOICE, BOOT_LOAD_ADDRESS + (boot_file_picker_path - multiboot_header)
.set PICKER_ROWS, BOOT_LOAD_ADDRESS + (boot_file_picker_rows - multiboot_header)

.globl boot_file_picker_start
.globl boot_file_picker_row
.globl boot_file_picker_select
.globl boot_file_picker_go_parent
.globl boot_file_picker_page
.globl boot_file_picker_key
.globl boot_file_picker_choice
.globl boot_file_picker_begin_folder
.globl boot_file_picker_cancel_folder
.globl boot_file_picker_create_folder
.globl boot_file_picker_mode
.globl boot_file_picker_directory
.globl boot_file_picker_filename
.globl boot_file_picker_filename_cursor
.globl boot_file_picker_filename_selected
.globl boot_file_picker_selected
.globl boot_file_picker_page_index
.globl boot_file_picker_has_next
.globl boot_file_picker_error
.globl boot_file_picker_creating_folder

# EAX is the mode. EDX is the active document's optional BOOT_TEXT path.
# If that path is a file (or a proposed file), use its existing parent.
boot_file_picker_start:
    cmpl $PICKER_OPEN, %eax
    jb .Lpicker_zero
    cmpl $PICKER_SAVE, %eax
    ja .Lpicker_zero
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %edx, %ebx
    movl %eax, PICKER_MODE
    movl $0, PICKER_CREATING_FOLDER
    call .Lpicker_clear_filename
    movl $0, PICKER_CHOICE
    movl $1, PICKER_DIRECTORY
    movw $47, PICKER_DIRECTORY + 4
    movl $0, PICKER_PAGE
    movl $-1, PICKER_SELECTED
    movl $0, PICKER_ERROR
    call .Lfs_open
    testl %eax, %eax
    jz .Lpicker_start_unavailable
    testl %ebx, %ebx
    jz .Lpicker_start_ready
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    call .Lfs_validate_path
    testl %eax, %eax
    jz .Lpicker_start_ready
    movl (%ebx), %ecx
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lpicker_start_parent
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    movl $PICKER_DIRECTORY, %edi
    call .Lpicker_store_text
    jmp .Lpicker_start_ready
.Lpicker_start_parent:
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    call .Lfs_parent_length
    pushl %ecx
    call .Lfs_directory_exists
    popl %ecx
    testl %eax, %eax
    jz .Lpicker_start_ready
    pushl %ecx
    movl $PICKER_DIRECTORY, %edi
    call .Lpicker_store_text
    popl %ecx
    cmpl $PICKER_SAVE, PICKER_MODE
    jne .Lpicker_start_ready
    cmpl $1, %ecx
    je .Lpicker_start_name
    incl %ecx
.Lpicker_start_name:
    leal 4(%ebx,%ecx), %esi
    negl %ecx
    addl (%ebx), %ecx
    movl %ecx, PICKER_CURSOR
    movl $1, PICKER_NAME_SELECTED
    movl $PICKER_FILENAME, %edi
    call .Lpicker_store_text
.Lpicker_start_ready:
    call .Lpicker_refresh
    movl $1, %eax
    jmp .Lpicker_start_done
.Lpicker_start_unavailable:
    call .Lpicker_storage_unavailable
.Lpicker_start_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

# EAX is the visible zero-based row. Return BOOT_TEXT basename in EAX and
# FS_DIRECTORY or FS_FILE in EDX, or zero in both for an empty row.
boot_file_picker_row:
    xorl %edx, %edx
    cmpl $FILE_PICKER_ROWS, %eax
    jae .Lpicker_zero
    imull $PICKER_ROW_SIZE, %eax
    addl $PICKER_ROWS, %eax
    movl (%eax), %edx
    testl %edx, %edx
    jz .Lpicker_zero
    addl $4, %eax
    ret

boot_file_picker_select:
    cmpl $0, PICKER_CREATING_FOLDER
    jne .Lpicker_zero
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    call boot_file_picker_row
    testl %eax, %eax
    jz .Lpicker_select_done
    leal 4(%eax), %esi
    movl (%eax), %ecx
    cmpl $FS_DIRECTORY, %edx
    je .Lpicker_enter_directory
    cmpl $PICKER_SAVE, PICKER_MODE
    jne .Lpicker_select_file
    movl %ecx, PICKER_CURSOR
    movl $1, PICKER_NAME_SELECTED
    movl $PICKER_FILENAME, %edi
    call .Lpicker_store_text
.Lpicker_select_file:
    movl %ebx, PICKER_SELECTED
    movl $0, PICKER_ERROR
    movl $1, %eax
    jmp .Lpicker_select_done
.Lpicker_enter_directory:
    call .Lpicker_build_path
    testl %eax, %eax
    jz .Lpicker_select_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Lpicker_select_unavailable
    movl $PICKER_CHOICE + 4, %esi
    movl PICKER_CHOICE, %ecx
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lpicker_select_invalid
    call .Lpicker_use_choice_directory
    jmp .Lpicker_select_done
.Lpicker_select_invalid:
    movl $PICKER_INVALID, PICKER_ERROR
    movl $1, %eax
    jmp .Lpicker_select_done
.Lpicker_select_unavailable:
    call .Lpicker_storage_unavailable
    movl $1, %eax
.Lpicker_select_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

boot_file_picker_go_parent:
    cmpl $0, PICKER_CREATING_FOLDER
    jne .Lpicker_zero
    cmpl $1, PICKER_DIRECTORY
    jbe .Lpicker_zero
    pushl %esi
    call .Lfs_open
    testl %eax, %eax
    jz .Lpicker_parent_unavailable
    movl $PICKER_DIRECTORY + 4, %esi
    movl PICKER_DIRECTORY, %ecx
    call .Lfs_parent_length
    movl %ecx, PICKER_DIRECTORY
    movb $0, (%esi,%ecx)
    call .Lpicker_new_directory
    popl %esi
    ret
.Lpicker_parent_unavailable:
    popl %esi
    call .Lpicker_storage_unavailable
    movl $1, %eax
    ret

# EAX is a signed page direction. The visible index is zero based.
boot_file_picker_page:
    cmpl $0, PICKER_CREATING_FOLDER
    jne .Lpicker_zero
    testl %eax, %eax
    jz .Lpicker_zero
    js .Lpicker_page_previous
    cmpl $0, PICKER_NEXT
    je .Lpicker_zero
    movl $1, %eax
    jmp .Lpicker_page_step
.Lpicker_page_previous:
    cmpl $0, PICKER_PAGE
    je .Lpicker_zero
    movl $-1, %eax
.Lpicker_page_step:
    pushl %eax
    call .Lfs_open
    popl %ecx
    testl %eax, %eax
    jz .Lpicker_page_unavailable
    addl %ecx, PICKER_PAGE
    movl $-1, PICKER_SELECTED
    movl $0, PICKER_ERROR
    call .Lpicker_refresh
    movl $1, %eax
    ret
.Lpicker_page_unavailable:
    call .Lpicker_storage_unavailable
    movl $1, %eax
    ret

# Pause filename editing while collecting one child directory name. Keep the
# complete filename editor state so cancel or success can restore it exactly.
boot_file_picker_begin_folder:
    cmpl $PICKER_SAVE, PICKER_MODE
    jne .Lpicker_zero
    cmpl $0, PICKER_CREATING_FOLDER
    jne .Lpicker_zero
    pushl %esi
    pushl %edi
    movl $PICKER_FILENAME, %esi
    movl $PICKER_PENDING_FILE, %edi
    call .Lpicker_copy_file_edit
    call .Lpicker_clear_filename
    movl $-1, PICKER_SELECTED
    movl $1, PICKER_CREATING_FOLDER
    jmp .Lpicker_folder_edit_changed

boot_file_picker_cancel_folder:
    cmpl $0, PICKER_CREATING_FOLDER
    je .Lpicker_zero
    pushl %esi
    pushl %edi
    movl $PICKER_PENDING_FILE, %esi
    movl $PICKER_FILENAME, %edi
    call .Lpicker_copy_file_edit
    movl $0, PICKER_CREATING_FOLDER
.Lpicker_folder_edit_changed:
    cmpl $PICKER_UNAVAILABLE, PICKER_ERROR
    je .Lpicker_folder_edit_done
    movl $0, PICKER_ERROR
.Lpicker_folder_edit_done:
    popl %edi
    popl %esi
    movl $1, %eax
    ret

.Lpicker_copy_file_edit:
    movl $(PICKER_FILE_EDIT_SIZE / 4), %ecx
    cld
    rep movsl
    ret

# Only confirmed creations leave the nested editor. The pending file's name
# comes back in the new directory, where the normal Save As step still runs.
boot_file_picker_create_folder:
    cmpl $PICKER_SAVE, PICKER_MODE
    jne .Lpicker_zero
    cmpl $0, PICKER_CREATING_FOLDER
    je .Lpicker_zero
    pushl %esi
    pushl %edi
    call .Lfs_open
    testl %eax, %eax
    jz .Lpicker_folder_unavailable
    movl PICKER_FILENAME, %ecx
    movl $PICKER_FILENAME + 4, %esi
    call .Lpicker_build_path
    testl %eax, %eax
    jz .Lpicker_folder_invalid
    movl $PICKER_CHOICE + 4, %esi
    movl PICKER_CHOICE, %ecx
    call .Lfs_find
    testl %eax, %eax
    jnz .Lpicker_folder_exists
    pushl $PICKER_CHOICE
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
    testl %eax, %eax
    jz .Lpicker_folder_write_failed
    call boot_file_picker_cancel_folder
    call .Lpicker_use_choice_directory
    jmp .Lpicker_folder_create_done
.Lpicker_folder_write_failed:
    call .Lfs_open
    testl %eax, %eax
    jz .Lpicker_folder_unavailable
    movl $PICKER_CREATE_FAILED, %eax
    jmp .Lpicker_folder_create_error
.Lpicker_folder_unavailable:
    movl $PICKER_UNAVAILABLE, %eax
    jmp .Lpicker_folder_create_error
.Lpicker_folder_invalid:
    movl $PICKER_INVALID, %eax
    jmp .Lpicker_folder_create_error
.Lpicker_folder_exists:
    movl $PICKER_NAME_TAKEN, %eax
.Lpicker_folder_create_error:
    movl %eax, PICKER_ERROR
    xorl %eax, %eax
.Lpicker_folder_create_done:
    popl %edi
    popl %esi
    ret

# The filename field edits its own buffer, without swapping the document's
# edit context. It accepts printable ASCII and keyboard-supported accents.
boot_file_picker_key:
    cmpl $PICKER_SAVE, PICKER_MODE
    jne .Lpicker_zero
    cmpl $PICKER_UNAVAILABLE, PICKER_ERROR
    jne .Lpicker_key_edit
    cmpl $0, PICKER_CREATING_FOLDER
    je .Lpicker_zero
.Lpicker_key_edit:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl PICKER_CURSOR, %ebp
    cmpl $8, %eax
    je .Lpicker_key_backspace
    cmpl $(PICKER_KEY_BASE | 0x53), %eax
    je .Lpicker_key_delete
    cmpl $(PICKER_KEY_BASE | 0x47), %eax
    je .Lpicker_key_home
    cmpl $(PICKER_KEY_BASE | 0x4f), %eax
    je .Lpicker_key_end
    cmpl $(PICKER_KEY_BASE | 0x4b), %eax
    je .Lpicker_key_left
    cmpl $(PICKER_KEY_BASE | 0x4d), %eax
    je .Lpicker_key_right
    cmpl $47, %eax
    je .Lpicker_key_bad_name
    cmpl $92, %eax
    je .Lpicker_key_bad_name
    cmpl $32, %eax
    jb .Lpicker_key_unchanged
    cmpl $126, %eax
    jbe .Lpicker_key_single
    movl %eax, %edx
    andl $~1, %edx
    cmpl $0x010c, %edx
    je .Lpicker_key_encode
    cmpl $0x0160, %edx
    je .Lpicker_key_encode
    cmpl $0x017d, %eax
    je .Lpicker_key_encode
    cmpl $0x017e, %eax
    jne .Lpicker_key_unchanged
.Lpicker_key_encode:
    movl %eax, %ebx
    shrl $6, %ebx
    orb $0xc0, %bl
    andb $0x3f, %al
    orb $0x80, %al
    movb %al, %bh
    movl $2, %edx
    jmp .Lpicker_key_insert
.Lpicker_key_single:
    movl %eax, %ebx
    movl $1, %edx
.Lpicker_key_insert:
    cmpl $0, PICKER_NAME_SELECTED
    je .Lpicker_key_insert_at_cursor
    call .Lpicker_clear_filename
    xorl %ebp, %ebp
.Lpicker_key_insert_at_cursor:
    movl PICKER_FILENAME, %eax
    leal (%eax,%edx), %edi
    cmpl $FS_PATH_MAX, %edi
    ja .Lpicker_key_bad_name
    movl %edi, PICKER_FILENAME
    movl %eax, %ecx
    subl %ebp, %ecx
    incl %ecx
    leal PICKER_FILENAME + 4(%eax), %esi
    addl $PICKER_FILENAME + 4, %edi
    std
    rep movsb
    cld
    movb %bl, PICKER_FILENAME + 4(%ebp)
    cmpl $1, %edx
    je .Lpicker_key_insert_cursor
    movb %bh, PICKER_FILENAME + 5(%ebp)
.Lpicker_key_insert_cursor:
    addl %edx, %ebp
    movl %ebp, PICKER_CURSOR
    jmp .Lpicker_key_name_changed
.Lpicker_key_backspace:
    cmpl $0, PICKER_NAME_SELECTED
    jne .Lpicker_key_remove_selection
    testl %ebp, %ebp
    jz .Lpicker_key_unchanged
    movl %ebp, %eax
    call .Lpicker_previous_character
    movl %eax, %edi
    jmp .Lpicker_key_remove
.Lpicker_key_delete:
    cmpl $0, PICKER_NAME_SELECTED
    jne .Lpicker_key_remove_selection
    cmpl PICKER_FILENAME, %ebp
    jae .Lpicker_key_unchanged
    movl %ebp, %edi
    movl %ebp, %eax
    call .Lpicker_next_character
    movl %eax, %ebp
.Lpicker_key_remove:
    movl %ebp, %edx
    subl %edi, %edx
    movl %edi, PICKER_CURSOR
    movl PICKER_FILENAME, %ecx
    subl %edx, PICKER_FILENAME
    subl %ebp, %ecx
    incl %ecx
    leal PICKER_FILENAME + 4(%ebp), %esi
    addl $PICKER_FILENAME + 4, %edi
    cld
    rep movsb
    jmp .Lpicker_key_name_changed
.Lpicker_key_remove_selection:
    call .Lpicker_clear_filename
.Lpicker_key_name_changed:
    movl $-1, PICKER_SELECTED
    cmpl $PICKER_UNAVAILABLE, PICKER_ERROR
    je .Lpicker_key_changed
    movl $0, PICKER_ERROR
    jmp .Lpicker_key_changed
.Lpicker_key_home:
    xorl %eax, %eax
    jmp .Lpicker_key_move
.Lpicker_key_end:
    movl PICKER_FILENAME, %eax
    jmp .Lpicker_key_move
.Lpicker_key_left:
    cmpl $0, PICKER_NAME_SELECTED
    jne .Lpicker_key_home
    testl %ebp, %ebp
    jz .Lpicker_key_unchanged
    movl %ebp, %eax
    call .Lpicker_previous_character
    jmp .Lpicker_key_move
.Lpicker_key_right:
    cmpl $0, PICKER_NAME_SELECTED
    jne .Lpicker_key_end
    cmpl PICKER_FILENAME, %ebp
    jae .Lpicker_key_unchanged
    movl %ebp, %eax
    call .Lpicker_next_character
.Lpicker_key_move:
    cmpl $0, PICKER_NAME_SELECTED
    jne .Lpicker_key_store_cursor
    cmpl %ebp, %eax
    je .Lpicker_key_unchanged
.Lpicker_key_store_cursor:
    movl $0, PICKER_NAME_SELECTED
    movl %eax, PICKER_CURSOR
    jmp .Lpicker_key_changed
.Lpicker_key_bad_name:
    cmpl $PICKER_UNAVAILABLE, PICKER_ERROR
    je .Lpicker_key_unchanged
    cmpl $PICKER_INVALID, PICKER_ERROR
    je .Lpicker_key_unchanged
    movl $PICKER_INVALID, PICKER_ERROR
.Lpicker_key_changed:
    movl $1, %eax
    jmp .Lpicker_key_done
.Lpicker_key_unchanged:
    xorl %eax, %eax
.Lpicker_key_done:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lpicker_previous_character:
    decl %eax
    movzbl PICKER_FILENAME + 4(%eax), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lpicker_previous_character
    ret
.Lpicker_next_character:
    incl %eax
    cmpl PICKER_FILENAME, %eax
    jae .Lpicker_character_done
    movzbl PICKER_FILENAME + 4(%eax), %edx
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lpicker_next_character
.Lpicker_character_done:
    ret

# Return an absolute BOOT_TEXT path and boolean existence in EDX. Refuse a
# directory target and never write. The caller owns overwrite confirmation.
boot_file_picker_choice:
    pushl %esi
    cmpl $0, PICKER_CREATING_FOLDER
    jne .Lpicker_choice_zero
    call .Lfs_open
    testl %eax, %eax
    jz .Lpicker_choice_unavailable
    cmpl $PICKER_SAVE, PICKER_MODE
    je .Lpicker_choice_filename
    cmpl $PICKER_OPEN, PICKER_MODE
    jne .Lpicker_choice_invalid
    movl PICKER_SELECTED, %eax
    call boot_file_picker_row
    cmpl $FS_FILE, %edx
    jne .Lpicker_choice_invalid
    movl (%eax), %ecx
    leal 4(%eax), %esi
    jmp .Lpicker_choice_build
.Lpicker_choice_filename:
    movl PICKER_FILENAME, %ecx
    movl $PICKER_FILENAME + 4, %esi
.Lpicker_choice_build:
    call .Lpicker_build_path
    testl %eax, %eax
    jz .Lpicker_choice_invalid
    movl $PICKER_CHOICE + 4, %esi
    movl PICKER_CHOICE, %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lpicker_choice_new
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    je .Lpicker_choice_directory
    movl $1, %edx
    jmp .Lpicker_choice_valid
.Lpicker_choice_new:
    cmpl $PICKER_SAVE, PICKER_MODE
    jne .Lpicker_choice_invalid
    xorl %edx, %edx
.Lpicker_choice_valid:
    movl $0, PICKER_ERROR
    movl $PICKER_CHOICE, %eax
    jmp .Lpicker_choice_done
.Lpicker_choice_unavailable:
    call .Lpicker_storage_unavailable
    jmp .Lpicker_choice_zero
.Lpicker_choice_directory:
    movl $PICKER_IS_DIRECTORY, PICKER_ERROR
    jmp .Lpicker_choice_zero
.Lpicker_choice_invalid:
    movl $PICKER_INVALID, PICKER_ERROR
.Lpicker_choice_zero:
    xorl %edx, %edx
    xorl %eax, %eax
.Lpicker_choice_done:
    popl %esi
    ret

# ESI/ECX is a single basename, not an arbitrary path. The file-system
# validator rejects dot components and malformed UTF-8 after joining.
.Lpicker_build_path:
    testl %ecx, %ecx
    jz .Lpicker_zero
    cmpl $FS_PATH_MAX, %ecx
    ja .Lpicker_zero
    pushl %ebx
    pushl %esi
    pushl %edi
    xorl %edx, %edx
.Lpicker_check_component:
    cmpb $47, (%esi,%edx)
    je .Lpicker_build_invalid
    cmpb $92, (%esi,%edx)
    je .Lpicker_build_invalid
    incl %edx
    cmpl %ecx, %edx
    jb .Lpicker_check_component
    movl %ecx, %ebx
    movl PICKER_DIRECTORY, %ecx
    leal (%ebx,%ecx), %edx
    cmpl $1, %ecx
    je .Lpicker_build_length
    incl %edx
.Lpicker_build_length:
    cmpl $FS_PATH_MAX, %edx
    ja .Lpicker_build_invalid
    movl %edx, PICKER_CHOICE
    pushl %esi
    movl $PICKER_DIRECTORY + 4, %esi
    movl $PICKER_CHOICE + 4, %edi
    cld
    rep movsb
    cmpl $1, PICKER_DIRECTORY
    je .Lpicker_build_copy
    movb $47, (%edi)
    incl %edi
.Lpicker_build_copy:
    popl %esi
    movl %ebx, %ecx
    rep movsb
    movb $0, (%edi)
    movl $PICKER_CHOICE + 4, %esi
    movl PICKER_CHOICE, %ecx
    call .Lfs_validate_path
    jmp .Lpicker_build_done
.Lpicker_build_invalid:
    xorl %eax, %eax
.Lpicker_build_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lpicker_use_choice_directory:
    movl $PICKER_CHOICE + 4, %esi
    movl PICKER_CHOICE, %ecx
    movl $PICKER_DIRECTORY, %edi
    call .Lpicker_store_text
.Lpicker_new_directory:
    movl $0, PICKER_PAGE
    movl $-1, PICKER_SELECTED
    movl $0, PICKER_ERROR
    call .Lpicker_refresh
    movl $1, %eax
    ret

.Lpicker_storage_unavailable:
    movl $PICKER_UNAVAILABLE, PICKER_ERROR
    movl $-1, PICKER_SELECTED
    call .Lpicker_clear_rows
    xorl %eax, %eax
    ret

.Lpicker_clear_rows:
    pushl %edi
    movl $0, PICKER_NEXT
    movl $PICKER_ROWS, %edi
    movl $(FILE_PICKER_ROWS * PICKER_ROW_SIZE / 4), %ecx
    xorl %eax, %eax
    cld
    rep stosl
    popl %edi
    ret

.Lpicker_clear_filename:
    movl $0, PICKER_FILENAME
    movb $0, PICKER_FILENAME + 4
    movl $0, PICKER_CURSOR
    movl $0, PICKER_NAME_SELECTED
    ret

# The catalog is already checked by .Lfs_open when a page is refreshed.
.Lpicker_refresh:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    call .Lpicker_clear_rows
    imull $FILE_PICKER_ROWS, PICKER_PAGE, %ebx
    movl $PICKER_ROWS, %edi
    movl $(FILE_PICKER_ROWS + 1), %ebp
.Lpicker_refresh_row:
    movl %ebx, %eax
    movl $PICKER_DIRECTORY + 4, %esi
    movl PICKER_DIRECTORY, %ecx
    call .Lfs_child
    testl %eax, %eax
    jz .Lpicker_refresh_done
    cmpl $1, %ebp
    je .Lpicker_refresh_has_next
    movzbl FS_RECORD_TYPE(%eax), %edx
    cmpl $FS_LINK, %edx
    jne .Lpicker_refresh_kind
    movl $FS_FILE, %edx
.Lpicker_refresh_kind:
    movl %edx, (%edi)
    movzbl FS_RECORD_PATH_LENGTH(%eax), %ecx
    leal FS_RECORD_PATH(%eax), %esi
    movl PICKER_DIRECTORY, %edx
    cmpl $1, %edx
    je .Lpicker_refresh_copy
    incl %edx
.Lpicker_refresh_copy:
    addl %edx, %esi
    subl %edx, %ecx
    pushl %edi
    addl $4, %edi
    call .Lpicker_store_text
    popl %edi
    addl $PICKER_ROW_SIZE, %edi
    incl %ebx
    decl %ebp
    jmp .Lpicker_refresh_row
.Lpicker_refresh_has_next:
    movl $1, PICKER_NEXT
.Lpicker_refresh_done:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Store a BOOT_TEXT value with a trailing NUL for the GUI painter.
.Lpicker_store_text:
    movl %ecx, (%edi)
    addl $4, %edi
    cld
    rep movsb
    movb $0, (%edi)
    ret

.Lpicker_zero:
    xorl %eax, %eax
    ret

.balign 4
boot_file_picker_mode:
    .long 0
boot_file_picker_directory:
    .zero PICKER_TEXT_SIZE
# Snapshot this contiguous filename editor state when creating a folder.
boot_file_picker_filename:
    .zero PICKER_TEXT_SIZE
boot_file_picker_filename_cursor:
    .long 0
boot_file_picker_filename_selected:
    .long 0
boot_file_picker_selected:
    .long -1
boot_file_picker_page_index:
    .long 0
.set PICKER_FILE_EDIT_SIZE, boot_file_picker_page_index - boot_file_picker_filename
boot_file_picker_has_next:
    .long 0
boot_file_picker_error:
    .long 0
boot_file_picker_creating_folder:
    .long 0
boot_file_picker_pending_file:
    .zero PICKER_FILE_EDIT_SIZE
boot_file_picker_path:
    .zero PICKER_TEXT_SIZE
boot_file_picker_rows:
    .zero (FILE_PICKER_ROWS * PICKER_ROW_SIZE)
