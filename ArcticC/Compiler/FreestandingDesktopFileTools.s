.section .text
.code32

.set FS_TOOLS_TRASH_PREFIX, 0x736f6b2f # /kos in little-endian order
.set FS_TOOLS_TRASH_PREFIX_LENGTH, 4
.set FS_TOOLS_COUNT, 1
.set FS_TOOLS_IN_TRASH, 2
.set FS_TOOLS_SELECT_INDEX, -16
.set FS_TOOLS_QUERY, -20
.set FS_TOOLS_QUERY_LENGTH, -24
.set FS_TOOLS_SELECT_COUNT, -28
.set FS_TOOLS_MIRROR_LENGTH, -16
.set FS_TOOLS_FIRST_CREATED, -20
.set FS_TOOLS_LAST_CREATED, -24
.set FS_TOOLS_CLEANUP_LIMIT, -28
.set FS_TOOLS_PATH, -28 - 4 - FS_PATH_MAX
.set FS_TOOLS_PATH_FRAME, -FS_TOOLS_PATH - 12

.globl boot_fs_find_file
.globl boot_fs_find_file_count
.globl boot_fs_trash_entry
.globl boot_fs_trash_count
.globl boot_fs_trash_file
.globl boot_fs_restore_file

# Search a validated guest catalog. The query matches anywhere in the full
# path, folds ASCII case, and compares all other UTF-8 bytes literally.
boot_fs_find_file:
    xorl %eax, %eax
    jmp .Lfs_tools_select
boot_fs_find_file_count:
    movl $FS_TOOLS_COUNT, %eax
    jmp .Lfs_tools_select
boot_fs_trash_entry:
    movl $FS_TOOLS_IN_TRASH, %eax
    jmp .Lfs_tools_select
boot_fs_trash_count:
    movl $(FS_TOOLS_IN_TRASH | FS_TOOLS_COUNT), %eax
.Lfs_tools_select:
    fs_frame 16
    movl %eax, %ebx
    movl $0, FS_TOOLS_SELECT_COUNT(%ebp)
    testl $FS_TOOLS_IN_TRASH, %ebx
    jnz .Lfs_tools_select_trash_args
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Lfs_tools_select_none
    movl 12(%ebp), %eax
    movl (%eax), %ecx
    testl %ecx, %ecx
    jz .Lfs_tools_select_none
    cmpl $FS_PATH_MAX, %ecx
    ja .Lfs_tools_select_none
    addl $4, %eax
    movl %eax, FS_TOOLS_QUERY(%ebp)
    movl %ecx, FS_TOOLS_QUERY_LENGTH(%ebp)
    leal 16(%ebp), %esi
    jmp .Lfs_tools_select_index
.Lfs_tools_select_trash_args:
    leal 8(%ebp), %esi
.Lfs_tools_select_index:
    testl $FS_TOOLS_COUNT, %ebx
    jnz .Lfs_tools_select_open
    cmpl $BOOT_INT, (%esi)
    jne .Lfs_return_null
    movl 4(%esi), %eax
    cmpl $ATA_PRIVATE_SLOTS, %eax
    jae .Lfs_return_null
    movl %eax, FS_TOOLS_SELECT_INDEX(%ebp)
.Lfs_tools_select_open:
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_tools_select_none
    movl $FS_CATALOG, %edi
.Lfs_tools_select_slot:
    cmpb $FS_FILE, FS_RECORD_TYPE(%edi)
    je .Lfs_tools_select_path
    cmpb $FS_BINARY, FS_RECORD_TYPE(%edi)
    jne .Lfs_tools_select_next
.Lfs_tools_select_path:
    leal FS_RECORD_PATH(%edi), %esi
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    call .Lfs_tools_trash_prefix
    testl $FS_TOOLS_IN_TRASH, %ebx
    jnz .Lfs_tools_select_trash_path
    testl %eax, %eax
    jnz .Lfs_tools_select_next
    call .Lfs_tools_contains
    testl %eax, %eax
    jz .Lfs_tools_select_next
    jmp .Lfs_tools_select_match
.Lfs_tools_select_trash_path:
    testl %eax, %eax
    jz .Lfs_tools_select_next
    cmpl $FS_TOOLS_TRASH_PREFIX_LENGTH + 1, %ecx
    jbe .Lfs_tools_select_next
    addl $FS_TOOLS_TRASH_PREFIX_LENGTH, %esi
    subl $FS_TOOLS_TRASH_PREFIX_LENGTH, %ecx
.Lfs_tools_select_match:
    movl FS_TOOLS_SELECT_COUNT(%ebp), %eax
    incl FS_TOOLS_SELECT_COUNT(%ebp)
    testl $FS_TOOLS_COUNT, %ebx
    jnz .Lfs_tools_select_next
    cmpl FS_TOOLS_SELECT_INDEX(%ebp), %eax
    je .Lfs_return_text
.Lfs_tools_select_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lfs_tools_select_slot
.Lfs_tools_select_none:
    testl $FS_TOOLS_COUNT, %ebx
    jz .Lfs_return_null
    movl FS_TOOLS_SELECT_COUNT(%ebp), %eax
    movl $BOOT_INT, %edx
    jmp .Lfs_return

# ESI/ECX validated path, return 1 for /kos itself or a child, with the input
# view intact. A sibling such as /kosilo is an ordinary searchable path.
.Lfs_tools_trash_prefix:
    xorl %eax, %eax
    cmpl $FS_TOOLS_TRASH_PREFIX_LENGTH, %ecx
    jb .Lfs_tools_trash_prefix_done
    cmpl $FS_TOOLS_TRASH_PREFIX, (%esi)
    jne .Lfs_tools_trash_prefix_done
    cmpl $FS_TOOLS_TRASH_PREFIX_LENGTH, %ecx
    je .Lfs_tools_trash_prefix_match
    cmpb $47, FS_TOOLS_TRASH_PREFIX_LENGTH(%esi)
    jne .Lfs_tools_trash_prefix_done
.Lfs_tools_trash_prefix_match:
    movl $1, %eax
.Lfs_tools_trash_prefix_done:
    ret

# ESI/ECX path, bounded query in the outer selection frame. Return EAX bool,
# preserving the path as a possible result of the search.
.Lfs_tools_contains:
    pushl %ebx
    pushl %edi
    pushl %esi
    pushl %ecx
    movl %ecx, %ebx
    subl FS_TOOLS_QUERY_LENGTH(%ebp), %ebx
    jb .Lfs_tools_contains_no
    incl %ebx
    movl %esi, %edx
.Lfs_tools_contains_candidate:
    movl %edx, %esi
    movl FS_TOOLS_QUERY(%ebp), %edi
    movl FS_TOOLS_QUERY_LENGTH(%ebp), %ecx
.Lfs_tools_contains_byte:
    movb (%esi), %al
    cmpb $65, %al
    jb .Lfs_tools_contains_query_byte
    cmpb $90, %al
    ja .Lfs_tools_contains_query_byte
    orb $32, %al
.Lfs_tools_contains_query_byte:
    movb (%edi), %ah
    cmpb $65, %ah
    jb .Lfs_tools_contains_compare
    cmpb $90, %ah
    ja .Lfs_tools_contains_compare
    orb $32, %ah
.Lfs_tools_contains_compare:
    cmpb %al, %ah
    jne .Lfs_tools_contains_next
    incl %esi
    incl %edi
    decl %ecx
    jnz .Lfs_tools_contains_byte
    movl $1, %eax
    jmp .Lfs_tools_contains_done
.Lfs_tools_contains_next:
    incl %edx
    decl %ebx
    jnz .Lfs_tools_contains_candidate
.Lfs_tools_contains_no:
    xorl %eax, %eax
.Lfs_tools_contains_done:
    popl %ecx
    popl %esi
    popl %edi
    popl %ebx
    ret

# Save an ordinary or binary guest file by moving its catalog record. The
# mirrored absolute path survives reboot without another metadata record.
boot_fs_trash_file:
    fs_frame FS_TOOLS_PATH_FRAME
    call .Lfs_tools_make_trash_path
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl (%eax), %ecx
    leal 4(%eax), %esi
    call .Lfs_find
    call .Lfs_tools_can_move
    testl %eax, %eax
    jz .Lfs_return_false
    leal FS_TOOLS_PATH + 4(%ebp), %esi
    movl FS_TOOLS_MIRROR_LENGTH(%ebp), %ecx
    call .Lfs_find
    testl %eax, %eax
    jnz .Lfs_return_false

    # Count missing mirror directories first. A full catalog, file in the
    # way, or existing trash entry leaves both source and mirror unchanged.
    movl $FS_TOOLS_TRASH_PREFIX_LENGTH, %ebx
    xorl %edi, %edi
.Lfs_tools_preflight_parent:
    cmpl FS_TOOLS_MIRROR_LENGTH(%ebp), %ebx
    jae .Lfs_tools_preflight_space
    cmpb $47, (%esi,%ebx)
    jne .Lfs_tools_preflight_next
    movl %ebx, %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_tools_preflight_missing
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    jne .Lfs_return_false
    jmp .Lfs_tools_preflight_next
.Lfs_tools_preflight_missing:
    incl %edi
.Lfs_tools_preflight_next:
    incl %ebx
    jmp .Lfs_tools_preflight_parent
.Lfs_tools_preflight_space:
    testl %edi, %edi
    jz .Lfs_tools_make_parents
    movl $FS_CATALOG, %eax
.Lfs_tools_preflight_free_slot:
    cmpb $0, FS_RECORD_TYPE(%eax)
    jne .Lfs_tools_preflight_next_slot
    decl %edi
    jz .Lfs_tools_make_parents
.Lfs_tools_preflight_next_slot:
    addl $FS_SECTOR_BYTES, %eax
    cmpl $FS_CATALOG_END, %eax
    jb .Lfs_tools_preflight_free_slot
    jmp .Lfs_return_false

.Lfs_tools_make_parents:
    movl $0, FS_TOOLS_FIRST_CREATED(%ebp)
    movl $0, FS_TOOLS_LAST_CREATED(%ebp)
    movl $FS_TOOLS_TRASH_PREFIX_LENGTH, %ebx
.Lfs_tools_make_parent:
    cmpl FS_TOOLS_MIRROR_LENGTH(%ebp), %ebx
    jae .Lfs_tools_trash_move
    cmpb $47, (%esi,%ebx)
    jne .Lfs_tools_make_parent_next
    movl %ebx, %ecx
    call .Lfs_find
    testl %eax, %eax
    jnz .Lfs_tools_make_parent_next
    movl %ebx, FS_TOOLS_PATH(%ebp)
    leal FS_TOOLS_PATH(%ebp), %eax
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
    testl %eax, %eax
    jz .Lfs_tools_trash_rollback
    cmpl $0, FS_TOOLS_FIRST_CREATED(%ebp)
    jne .Lfs_tools_make_parent_recorded
    movl %ebx, FS_TOOLS_FIRST_CREATED(%ebp)
.Lfs_tools_make_parent_recorded:
    movl %ebx, FS_TOOLS_LAST_CREATED(%ebp)
.Lfs_tools_make_parent_next:
    incl %ebx
    jmp .Lfs_tools_make_parent
.Lfs_tools_trash_move:
    movl FS_TOOLS_MIRROR_LENGTH(%ebp), %eax
    movl %eax, FS_TOOLS_PATH(%ebp)
    leal FS_TOOLS_PATH(%ebp), %eax
    pushl %eax
    pushl $BOOT_TEXT
    pushl 12(%ebp)
    pushl $BOOT_TEXT
    call boot_fs_move
    addl $16, %esp
    testl %eax, %eax
    jnz .Lfs_return_true
.Lfs_tools_trash_rollback:
    movl FS_TOOLS_FIRST_CREATED(%ebp), %edx
    testl %edx, %edx
    jz .Lfs_return_false
    movl FS_TOOLS_LAST_CREATED(%ebp), %eax
    call .Lfs_tools_remove_empty_parents
    jmp .Lfs_return_false

boot_fs_restore_file:
    fs_frame FS_TOOLS_PATH_FRAME
    call .Lfs_tools_make_trash_path
    testl %eax, %eax
    jz .Lfs_return_false
    leal FS_TOOLS_PATH + 4(%ebp), %esi
    movl FS_TOOLS_MIRROR_LENGTH(%ebp), %ecx
    call .Lfs_find
    call .Lfs_tools_can_move
    testl %eax, %eax
    jz .Lfs_return_false

    # Existing paths, missing original parents and protected files are handled
    # by the ordinary safe rename. Never replace a file at its original path.
    leal FS_TOOLS_PATH(%ebp), %eax
    pushl 12(%ebp)
    pushl $BOOT_TEXT
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_move
    addl $16, %esp
    testl %eax, %eax
    jz .Lfs_return_false
    movl FS_TOOLS_MIRROR_LENGTH(%ebp), %ecx
    call .Lfs_parent_length
    movl %ecx, %eax
    movl $FS_TOOLS_TRASH_PREFIX_LENGTH, %edx
    call .Lfs_tools_remove_empty_parents
    jmp .Lfs_return_true

.Lfs_tools_make_trash_path:
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_tools_bad_trash_path
    cmpl $1, %ecx
    jbe .Lfs_tools_bad_trash_path
    cmpl $(FS_PATH_MAX - FS_TOOLS_TRASH_PREFIX_LENGTH), %ecx
    ja .Lfs_tools_bad_trash_path
    call .Lfs_tools_trash_prefix
    testl %eax, %eax
    jnz .Lfs_tools_bad_trash_path
    leal FS_TOOLS_TRASH_PREFIX_LENGTH(%ecx), %eax
    movl %eax, FS_TOOLS_MIRROR_LENGTH(%ebp)
    movl %eax, FS_TOOLS_PATH(%ebp)
    movl $FS_TOOLS_TRASH_PREFIX, FS_TOOLS_PATH + 4(%ebp)
    leal FS_TOOLS_PATH + 4 + FS_TOOLS_TRASH_PREFIX_LENGTH(%ebp), %edi
    cld
    rep movsb
    jmp .Lfs_open
.Lfs_tools_bad_trash_path:
    xorl %eax, %eax
    ret

.Lfs_tools_can_move:
    testl %eax, %eax
    jz .Lfs_tools_bad_trash_path
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lfs_tools_check_protection
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Lfs_tools_bad_trash_path
.Lfs_tools_check_protection:
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%eax)
    jnz .Lfs_tools_bad_trash_path
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%eax)
    jnz .Lfs_tools_bad_trash_path
    movl $1, %eax
    ret

# EAX deepest mirror directory length, EDX shortest removable prefix. The FS
# only deletes directories with no children. Stop at any occupied ancestor.
.Lfs_tools_remove_empty_parents:
    movl %edx, FS_TOOLS_CLEANUP_LIMIT(%ebp)
    movl %eax, %ebx
    leal FS_TOOLS_PATH + 4(%ebp), %esi
.Lfs_tools_remove_parent:
    cmpl FS_TOOLS_CLEANUP_LIMIT(%ebp), %ebx
    jb .Lfs_tools_cleanup_done
    movl %ebx, %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_tools_cleanup_done
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    jne .Lfs_tools_cleanup_done
    movl %ebx, FS_TOOLS_PATH(%ebp)
    leal FS_TOOLS_PATH(%ebp), %eax
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_delete
    addl $8, %esp
    testl %eax, %eax
    jz .Lfs_tools_cleanup_done
    movl %ebx, %ecx
    call .Lfs_parent_length
    movl %ecx, %ebx
    jmp .Lfs_tools_remove_parent
.Lfs_tools_cleanup_done:
    ret
