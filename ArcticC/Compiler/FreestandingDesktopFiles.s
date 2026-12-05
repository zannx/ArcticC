.section .text
.code32

.set DESKTOP_FILES_TEXT_BYTES, FS_PATH_MAX + 8
.set DESKTOP_FILES_NAME, 4
.set DESKTOP_FILES_PATH, DESKTOP_FILES_NAME + DESKTOP_FILES_TEXT_BYTES
.set DESKTOP_FILES_ITEM_BYTES, DESKTOP_FILES_PATH + DESKTOP_FILES_TEXT_BYTES
.set DESKTOP_FILES_LEGACY_PARENT, BOOT_LOAD_ADDRESS + (boot_desktop_files_legacy_parent - multiboot_header)
.set DESKTOP_FILES_USER_PARENT, BOOT_LOAD_ADDRESS + (boot_desktop_files_user_parent - multiboot_header)
.set DESKTOP_FILES_SCAN_PARENT, -16
.set DESKTOP_FILES_SCAN_PARENT_LENGTH, -20
.set DESKTOP_FILES_SCAN_ORDER, -24
.set DESKTOP_FILES_COUNT, BOOT_LOAD_ADDRESS + (boot_desktop_files_count - multiboot_header)
.set DESKTOP_FILES_ORDER, BOOT_LOAD_ADDRESS + (boot_desktop_files_order - multiboot_header)
.set DESKTOP_FILES_GENERATION, BOOT_LOAD_ADDRESS + (boot_desktop_files_generation - multiboot_header)
.set DESKTOP_FILES_INDEX, BOOT_LOAD_ADDRESS + (boot_desktop_files_index - multiboot_header)
.set DESKTOP_FILES_ITEMS, BOOT_LOAD_ADDRESS + (boot_desktop_files_items - multiboot_header)

.globl boot_desktop_files_refresh
.globl boot_desktop_files_item
.globl boot_desktop_files_count

# EAX selects slot order (0) or name order (1). Complete snapshots only change
# after a catalog update or an order change. A repaint of the same view does
# not reread the disk, even when the previous mount found no private image.
boot_desktop_files_refresh:
    cmpl $1, %eax
    sete %al
    movzbl %al, %eax
    movl FS_CATALOG_GENERATION, %edx
    cmpl DESKTOP_FILES_ORDER, %eax
    jne .Ldesktop_files_rebuild
    cmpl DESKTOP_FILES_GENERATION, %edx
    jne .Ldesktop_files_rebuild
    movl DESKTOP_FILES_COUNT, %eax
    ret

.Ldesktop_files_rebuild:
    fs_frame 12
    movl %eax, DESKTOP_FILES_SCAN_ORDER(%ebp)
    movl $0, DESKTOP_FILES_COUNT
    cmpl $1, FS_CACHED
    je .Ldesktop_files_load
    cmpl $-1, DESKTOP_FILES_ORDER
    je .Ldesktop_files_mount
    cmpl DESKTOP_FILES_GENERATION, %edx
    je .Ldesktop_files_commit
.Ldesktop_files_mount:
    call .Lfs_open
    testl %eax, %eax
    jz .Ldesktop_files_commit
.Ldesktop_files_load:
    # Keep showing an existing legacy desktop, even if a user desktop also exists.
    movl $DESKTOP_FILES_LEGACY_PARENT, %esi
    movl $DESKTOP_FILES_LEGACY_PARENT_LENGTH, %edi
    movl %edi, %ecx
    call .Lfs_directory_exists
    testl %eax, %eax
    jnz .Ldesktop_files_parent_chosen
    movl $DESKTOP_FILES_USER_PARENT, %esi
    movl $DESKTOP_FILES_USER_PARENT_LENGTH, %edi
    movl %edi, %ecx
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Ldesktop_files_commit
.Ldesktop_files_parent_chosen:
    movl %esi, DESKTOP_FILES_SCAN_PARENT(%ebp)
    movl %edi, DESKTOP_FILES_SCAN_PARENT_LENGTH(%ebp)
    movl $FS_CATALOG, %ebx
    movl $DESKTOP_FILES_ITEMS, %edi

# Scan bounded, validated slots once. Only direct children are copied, and
# both displayed names and paths stay independent of mutable sector buffers.
.Ldesktop_files_slot:
    cmpb $0, FS_RECORD_TYPE(%ebx)
    je .Ldesktop_files_next
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    leal FS_RECORD_PATH(%ebx), %esi
    call .Lfs_parent_length
    cmpl DESKTOP_FILES_SCAN_PARENT_LENGTH(%ebp), %ecx
    jne .Ldesktop_files_next
    pushl %edi
    movl DESKTOP_FILES_SCAN_PARENT(%ebp), %edi
    cld
    repe cmpsb
    popl %edi
    jne .Ldesktop_files_next

    movl DESKTOP_FILES_COUNT, %eax
    movl %edi, DESKTOP_FILES_INDEX(,%eax,4)
    incl DESKTOP_FILES_COUNT
    movzbl FS_RECORD_TYPE(%ebx), %eax
    cmpl $FS_LINK, %eax
    jne .Ldesktop_files_kind
    movl $FS_FILE, %eax
.Ldesktop_files_kind:
    movl %eax, (%edi)
    movl %edi, %edx
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    leal FS_RECORD_PATH(%ebx), %esi
    leal DESKTOP_FILES_PATH(%edx), %edi
    call .Ldesktop_files_store_text
    movl DESKTOP_FILES_SCAN_PARENT_LENGTH(%ebp), %ecx
    incl %ecx
    leal FS_RECORD_PATH(%ebx,%ecx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %eax
    subl %ecx, %eax
    movl %eax, %ecx
    leal DESKTOP_FILES_NAME(%edx), %edi
    call .Ldesktop_files_store_text
    leal DESKTOP_FILES_ITEM_BYTES(%edx), %edi
.Ldesktop_files_next:
    addl $FS_SECTOR_BYTES, %ebx
    cmpl $FS_CATALOG_END, %ebx
    jb .Ldesktop_files_slot
    cmpl $0, DESKTOP_FILES_SCAN_ORDER(%ebp)
    je .Ldesktop_files_commit
    call .Ldesktop_files_sort
.Ldesktop_files_commit:
    movl DESKTOP_FILES_SCAN_ORDER(%ebp), %eax
    movl %eax, DESKTOP_FILES_ORDER
    movl FS_CATALOG_GENERATION, %edx
    movl %edx, DESKTOP_FILES_GENERATION
    movl DESKTOP_FILES_COUNT, %eax
    jmp .Lfs_return

# EAX is the zero-based visible index. Return BOOT_TEXT basename in EAX,
# ArcticFS kind in EDX, and BOOT_TEXT full path in ECX, or all zero.
boot_desktop_files_item:
    cmpl DESKTOP_FILES_COUNT, %eax
    jae .Ldesktop_files_missing
    movl DESKTOP_FILES_INDEX(,%eax,4), %eax
    movl (%eax), %edx
    leal DESKTOP_FILES_PATH(%eax), %ecx
    addl $DESKTOP_FILES_NAME, %eax
    ret
.Ldesktop_files_missing:
    xorl %eax, %eax
    xorl %ecx, %ecx
    xorl %edx, %edx
    ret

.Ldesktop_files_store_text:
    movl %ecx, (%edi)
    addl $4, %edi
    rep movsb
    movb $0, (%edi)
    ret

# The fixed-size index is sorted in place, keeping the snapshot values still.
.Ldesktop_files_sort:
    pushl %ebp
    movl $1, %ebp
.Ldesktop_files_sort_item:
    cmpl DESKTOP_FILES_COUNT, %ebp
    jae .Ldesktop_files_sort_done
    movl DESKTOP_FILES_INDEX(,%ebp,4), %ebx
    movl %ebp, %edx
.Ldesktop_files_compare:
    testl %edx, %edx
    jz .Ldesktop_files_insert
    movl DESKTOP_FILES_INDEX - 4(,%edx,4), %ecx
    leal DESKTOP_FILES_NAME + 4(%ebx), %esi
    leal DESKTOP_FILES_NAME + 4(%ecx), %edi
    call .Ldesktop_files_compare_name
    jae .Ldesktop_files_insert
    movl %ecx, DESKTOP_FILES_INDEX(,%edx,4)
    decl %edx
    jmp .Ldesktop_files_compare
.Ldesktop_files_insert:
    movl %ebx, DESKTOP_FILES_INDEX(,%edx,4)
    incl %ebp
    jmp .Ldesktop_files_sort_item
.Ldesktop_files_sort_done:
    popl %ebp
    ret

# Compare validated UTF-8 bytes as unsigned values. The terminating NUL sorts
# a shared prefix before a longer name. Carry means left sorts before right.
.Ldesktop_files_compare_name:
    movb (%esi), %al
    cmpb (%edi), %al
    jne .Ldesktop_files_name_ordered
    testb %al, %al
    jz .Ldesktop_files_name_ordered
    incl %esi
    incl %edi
    jmp .Ldesktop_files_compare_name
.Ldesktop_files_name_ordered:
    ret

boot_desktop_files_legacy_parent:
    .ascii "/namizje"
.set DESKTOP_FILES_LEGACY_PARENT_LENGTH, . - boot_desktop_files_legacy_parent
boot_desktop_files_user_parent:
    .ascii "/uporabniki/uporabnik/namizje"
.set DESKTOP_FILES_USER_PARENT_LENGTH, . - boot_desktop_files_user_parent
.balign 4
boot_desktop_files_count:
    .long 0
boot_desktop_files_order:
    .long -1
boot_desktop_files_generation:
    .long 0
boot_desktop_files_index:
    .zero ATA_PRIVATE_SLOTS * 4
boot_desktop_files_items:
    .zero ATA_PRIVATE_SLOTS * DESKTOP_FILES_ITEM_BYTES
