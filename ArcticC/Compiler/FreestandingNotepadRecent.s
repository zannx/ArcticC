.section .text
.code32

.set RECENT_LIMIT, 5
.set RECENT_SLOT, (4 + FS_PATH_MAX + 4) & ~3
.set RECENT_COUNT, BOOT_LOAD_ADDRESS + (boot_gui_notepad_recent_count - multiboot_header)
.set RECENT_ENTRIES, BOOT_LOAD_ADDRESS + (.Lrecent_entries - multiboot_header)
.set RECENT_LOADED, BOOT_LOAD_ADDRESS + (.Lrecent_loaded - multiboot_header)
.set RECENT_PROTECTED, BOOT_LOAD_ADDRESS + (.Lrecent_protected - multiboot_header)
.set RECENT_INDEX, BOOT_LOAD_ADDRESS + (.Lrecent_index_path - multiboot_header)
.set RECENT_HEADER, BOOT_LOAD_ADDRESS + (.Lrecent_header - multiboot_header)
.set RECENT_HEADER_BYTES, .Lrecent_header_end - .Lrecent_header
.set RECENT_OUTPUT, BOOT_LOAD_ADDRESS + (.Lrecent_output - multiboot_header)

.globl boot_gui_notepad_recent_count
.globl boot_gui_notepad_recent_path
.globl boot_gui_notepad_recent_record
.globl boot_gui_notepad_recent_refresh

# EAX is the zero-based row. Return the tagged path or zero; its bytes also
# have a trailing NUL for the renderer. The list is stable until a write.
boot_gui_notepad_recent_path:
    cmpl RECENT_COUNT, %eax
    jae .Lrecent_missing_row
    imull $RECENT_SLOT, %eax, %eax
    addl $RECENT_ENTRIES, %eax
    ret
.Lrecent_missing_row:
    xorl %eax, %eax
    ret

# EAX is the absolute document path from a successful open/save. Keep the
# newest unique path first. A failed metadata write never fails the document.
boot_gui_notepad_recent_record:
    fs_frame
    testl %eax, %eax
    jz .Lrecent_record_done
    movl %eax, %ebx
    call .Lrecent_load
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    call .Lrecent_valid_path
    testl %eax, %eax
    jz .Lrecent_record_done
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    call .Lrecent_find
    testl %eax, %eax
    jnz .Lrecent_record_after_first
    cmpl $0, RECENT_COUNT
    jne .Lrecent_record_done
.Lrecent_record_after_first:
    cmpl RECENT_COUNT, %eax
    jb .Lrecent_record_move
    cmpl $RECENT_LIMIT, %eax
    jb .Lrecent_record_grow
    decl %eax
    jmp .Lrecent_record_move
.Lrecent_record_grow:
    incl RECENT_COUNT
.Lrecent_record_move:
    # Shift equally sized rows towards higher addresses. The first row is
    # then copied from the original picker/path-context buffer.
    imull $RECENT_SLOT, %eax, %ecx
    leal RECENT_ENTRIES + RECENT_SLOT - 4(%ecx), %edi
    leal -RECENT_SLOT(%edi), %esi
    shrl $2, %ecx
    std
    rep movsl
    cld
    leal 4(%ebx), %esi
    movl (%ebx), %ecx
    movl $RECENT_ENTRIES, %edi
    call .Lrecent_store_row
    call .Lrecent_persist
.Lrecent_record_done:
    jmp .Lfs_return

# Remove deleted/moved or now binary documents before displaying the list.
boot_gui_notepad_recent_refresh:
    fs_frame
    call .Lrecent_load
    xorl %ebx, %ebx
    xorl %edi, %edi
.Lrecent_refresh_loop:
    cmpl RECENT_COUNT, %ebx
    jae .Lrecent_refresh_done
    movl %ebx, %eax
    call boot_gui_notepad_recent_path
    call .Lrecent_lookup
    call .Lfs_resolve_file
    testl %eax, %eax
    jz .Lrecent_refresh_remove
    incl %ebx
    jmp .Lrecent_refresh_loop
.Lrecent_refresh_remove:
    movl %ebx, %eax
    call .Lrecent_remove
    movl $1, %edi
    jmp .Lrecent_refresh_loop
.Lrecent_refresh_done:
    testl %edi, %edi
    jz .Lrecent_refresh_return
    call .Lrecent_persist
.Lrecent_refresh_return:
    jmp .Lfs_return

.Lrecent_remove:
    pushl %esi
    pushl %edi
    movl RECENT_COUNT, %ecx
    decl %ecx
    movl %ecx, RECENT_COUNT
    subl %eax, %ecx
    imull $(RECENT_SLOT / 4), %ecx, %ecx
    imull $RECENT_SLOT, %eax, %eax
    leal RECENT_ENTRIES(%eax), %edi
    leal RECENT_SLOT(%edi), %esi
    cld
    rep movsl
    popl %edi
    popl %esi
    ret

# Open the catalog, validate a guest path, and return its raw catalog entry.
.Lrecent_lookup:
    pushl %eax
    call .Lfs_open
    testl %eax, %eax
    popl %eax
    jz .Lrecent_lookup_missing
    movl $BOOT_TEXT, %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lrecent_lookup_missing
    jmp .Lfs_find
.Lrecent_lookup_missing:
    xorl %eax, %eax
    ret

# The exact path of the internal index is never a recent document.
.Lrecent_valid_path:
    cmpl $2, %ecx
    jb .Lrecent_invalid_path
    pushl %ecx
    call .Lfs_validate_path
    popl %ecx
    testl %eax, %eax
    jz .Lrecent_invalid_path
    cmpl RECENT_INDEX, %ecx
    jne .Lrecent_valid_path_done
    pushl %edi
    pushl %esi
    pushl %ecx
    movl $(RECENT_INDEX + 4), %edi
    cld
    repe cmpsb
    popl %ecx
    popl %esi
    popl %edi
    je .Lrecent_invalid_path
.Lrecent_valid_path_done:
    movl $1, %eax
    ret
.Lrecent_invalid_path:
    xorl %eax, %eax
    ret

# ESI / ECX bytes and length. Return the matching row index, or the count.
.Lrecent_find:
    pushl %edi
    xorl %eax, %eax
    movl $RECENT_ENTRIES, %edi
.Lrecent_find_loop:
    cmpl RECENT_COUNT, %eax
    jae .Lrecent_find_done
    cmpl (%edi), %ecx
    jne .Lrecent_find_next
    pushl %esi
    pushl %edi
    pushl %ecx
    addl $4, %edi
    cld
    repe cmpsb
    popl %ecx
    popl %edi
    popl %esi
    je .Lrecent_find_done
.Lrecent_find_next:
    addl $RECENT_SLOT, %edi
    incl %eax
    jmp .Lrecent_find_loop
.Lrecent_find_done:
    popl %edi
    ret

# ESI / ECX bytes and length, EDI slot. Store both render and filesystem forms.
.Lrecent_store_row:
    movl %ecx, (%edi)
    addl $4, %edi
    cld
    rep movsb
    movb $0, (%edi)
    ret

.Lrecent_load:
    cmpl $0, RECENT_LOADED
    jne .Lrecent_load_done
    movl $1, RECENT_LOADED
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $RECENT_INDEX, %eax
    call .Lrecent_lookup
    testl %eax, %eax
    jz .Lrecent_load_return
    # Never overwrite an unrelated file, directory, binary, or symlink.
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lrecent_load_protect
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ebx
    cmpl $RECENT_HEADER_BYTES, %ebx
    jb .Lrecent_load_protect
    leal FS_RECORD_TEXT(%eax), %esi
    movl $RECENT_HEADER, %edi
    movl $RECENT_HEADER_BYTES, %ecx
    cld
    repe cmpsb
    jne .Lrecent_load_protect
    subl $RECENT_HEADER_BYTES, %ebx
    addl %esi, %ebx
.Lrecent_load_line:
    cmpl $RECENT_LIMIT, RECENT_COUNT
    jae .Lrecent_load_return
    cmpl %ebx, %esi
    jae .Lrecent_load_return
    movl %esi, %edi
.Lrecent_load_scan:
    cmpl %ebx, %edi
    jae .Lrecent_load_row
    cmpb $10, (%edi)
    je .Lrecent_load_row
    incl %edi
    jmp .Lrecent_load_scan
.Lrecent_load_row:
    movl %edi, %ecx
    subl %esi, %ecx
    pushl %edi
    call .Lrecent_valid_path
    testl %eax, %eax
    jz .Lrecent_load_next
    call .Lrecent_find
    cmpl RECENT_COUNT, %eax
    jb .Lrecent_load_next
    imull $RECENT_SLOT, %eax, %eax
    leal RECENT_ENTRIES(%eax), %edi
    call .Lrecent_store_row
    incl RECENT_COUNT
.Lrecent_load_next:
    popl %esi
    incl %esi
    jmp .Lrecent_load_line
.Lrecent_load_protect:
    movl $1, RECENT_PROTECTED
.Lrecent_load_return:
    popl %edi
    popl %esi
    popl %ebx
.Lrecent_load_done:
    ret

.Lrecent_persist:
    cmpl $0, RECENT_PROTECTED
    jne .Lrecent_persist_done
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $RECENT_INDEX, %eax
    call .Lrecent_lookup
    testl %eax, %eax
    jz .Lrecent_build_index
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lrecent_persist_pop
    cmpw $RECENT_HEADER_BYTES, FS_RECORD_TEXT_LENGTH(%eax)
    jb .Lrecent_persist_pop
    leal FS_RECORD_TEXT(%eax), %esi
    movl $RECENT_HEADER, %edi
    movl $RECENT_HEADER_BYTES, %ecx
    cld
    repe cmpsb
    jne .Lrecent_persist_pop
.Lrecent_build_index:
    movl $(RECENT_OUTPUT + 4), %edi
    movl $RECENT_HEADER, %esi
    movl $RECENT_HEADER_BYTES, %ecx
    cld
    rep movsb
    movl $RECENT_ENTRIES, %ebx
    xorl %edx, %edx
.Lrecent_persist_row:
    cmpl RECENT_COUNT, %edx
    jae .Lrecent_persist_store
    movl (%ebx), %ecx
    leal 4(%ebx), %esi
    rep movsb
    movb $10, (%edi)
    incl %edi
    addl $RECENT_SLOT, %ebx
    incl %edx
    jmp .Lrecent_persist_row
.Lrecent_persist_store:
    subl $(RECENT_OUTPUT + 4), %edi
    movl %edi, RECENT_OUTPUT
    pushl $RECENT_OUTPUT
    pushl $BOOT_TEXT
    pushl $RECENT_INDEX
    pushl $BOOT_TEXT
    call boot_fs_write_text
    addl $16, %esp
.Lrecent_persist_pop:
    popl %edi
    popl %esi
    popl %ebx
.Lrecent_persist_done:
    ret

.balign 4
.Lrecent_index_path:
    .long .Lrecent_index_end - .Lrecent_index_text
.Lrecent_index_text:
    .ascii "/programski-podatki/belezka-nedavno.acrecent"
.Lrecent_index_end:
.Lrecent_header:
    .ascii "ArcticC Notepad recent v1\n"
.Lrecent_header_end:
.balign 4
boot_gui_notepad_recent_count: .long 0
.Lrecent_loaded:              .long 0
.Lrecent_protected:           .long 0
.Lrecent_entries:             .zero RECENT_LIMIT * RECENT_SLOT
.Lrecent_output:              .zero 4 + RECENT_HEADER_BYTES + RECENT_LIMIT * (FS_PATH_MAX + 1)
