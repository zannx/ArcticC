.section .text
.code32

.set FS_SECTOR_BYTES, 512
.set FS_RECORD_TYPE, 0
.set FS_RECORD_PATH_LENGTH, 1
.set FS_RECORD_TEXT_LENGTH, 2
# Byte four was zero in records written by the original runtime.
.set FS_RECORD_ATTRIBUTES, 4
# The next reserved byte holds the single-principal file policy. Zero is Full.
.set FS_RECORD_ACL, 5
# Compact policy is preserved in the catalog. Codec and packed length are
# present only in an encoded disk record. Bytes 12..15 belong to ATA CRCs.
.set FS_RECORD_COMPACT, 6
.set FS_RECORD_CODEC, 7
.set FS_RECORD_PACKED_LENGTH, 8
# ATA replaces the checksum slot with the optional DOS datetime in memory.
.set FS_RECORD_MODIFIED, ATA_RECORD_CRC
.set FS_RECORD_PATH, 16
.set FS_RECORD_TEXT, 80
.set FS_PATH_MAX, 64
.set FS_TEXT_MAX, (FS_SECTOR_BYTES - FS_RECORD_TEXT)
.set FS_DIRECTORY, 1
.set FS_FILE, 2
.set FS_LINK, 3
.set FS_BINARY, 4
# A v2 binary record points to one of two banks belonging to this catalog slot.
.set FS_RECORD_BINARY_LENGTH, 2
.set FS_RECORD_BINARY_BANK, 6
.set FS_RECORD_BINARY_RESERVED, 7
.set FS_RECORD_BINARY_CRC, 8
.set FS_BINARY_MAX, 4120
.set FS_ATTRIBUTE_READ_ONLY, 0x01
.set FS_ATTRIBUTE_ARCHIVE, 0x20
.set FS_ATTRIBUTE_MASK, FS_ATTRIBUTE_READ_ONLY | FS_ATTRIBUTE_ARCHIVE
.set FS_ACL_DENY_WRITE, 0x01
.set FS_CATALOG, (BOOT_LOAD_ADDRESS + (boot_fs_catalog - multiboot_header))
.set FS_CATALOG_END, (FS_CATALOG + ATA_PRIVATE_SLOTS * FS_SECTOR_BYTES)
.set FS_WRITE, (BOOT_LOAD_ADDRESS + (boot_fs_writing - multiboot_header))
.set FS_CACHED, (BOOT_LOAD_ADDRESS + (boot_fs_cached - multiboot_header))
.set FS_CATALOG_GENERATION, (BOOT_LOAD_ADDRESS + (boot_fs_catalog_generation - multiboot_header))

# Locals shared by record-creating and other mutating entry points.
.set FS_SLOT, -16
.set FS_PATH, -20
.set FS_PATH_LENGTH, -24
.set FS_TEXT, -28
.set FS_TEXT_LENGTH, -32
.set FS_ATTRIBUTES, -36
.set FS_ACL, -40
.set FS_COMPACT, -44
.set FS_MODIFIED, -48

.macro fs_frame locals=0
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    .if \locals
        subl $\locals, %esp
    .endif
.endm

# All public path arguments are BOOT_TEXT values; validate length and canonical
# bytes before using them as record keys. ESI and ECX return the view on success.
.Lfs_argument_path:
    cmpl $BOOT_TEXT, %edx
    jne .Lfs_invalid
    movl (%eax), %ecx
    leal 4(%eax), %esi
    pushl %ecx
    call .Lfs_validate_path
    popl %ecx
    ret

.Lfs_validate_path:
    cmpl $1, %ecx
    jb .Lfs_invalid
    cmpl $FS_PATH_MAX, %ecx
    ja .Lfs_invalid
    cmpb $47, (%esi)
    jne .Lfs_invalid
    pushl %ebx
    pushl %esi
    pushl %edi
    leal (%esi,%ecx), %edi
    call .Lfs_validate_utf8
    testl %eax, %eax
    jz .Lfs_path_done
    incl %esi
    cmpl %edi, %esi
    je .Lfs_path_valid             # Root is the only path ending in '/'.
    movl %esi, %ebx
.Lfs_path_byte:
    cmpl %edi, %esi
    je .Lfs_path_component
    movzbl (%esi), %eax
    cmpb $47, %al
    je .Lfs_path_component
    cmpb $32, %al
    jb .Lfs_bad_path
    cmpb $127, %al
    je .Lfs_bad_path
    cmpb $92, %al
    je .Lfs_bad_path
    incl %esi
    jmp .Lfs_path_byte
.Lfs_path_component:
    movl %esi, %eax
    subl %ebx, %eax
    jz .Lfs_bad_path
    cmpl $1, %eax
    jne .Lfs_path_check_dot_dot
    cmpb $46, (%ebx)
    je .Lfs_bad_path
.Lfs_path_check_dot_dot:
    cmpl $2, %eax
    jne .Lfs_path_next
    cmpw $0x2e2e, (%ebx)
    je .Lfs_bad_path
.Lfs_path_next:
    cmpl %edi, %esi
    je .Lfs_path_valid
    incl %esi
    movl %esi, %ebx
    jmp .Lfs_path_byte
.Lfs_bad_path:
    xorl %eax, %eax
    jmp .Lfs_path_done
.Lfs_path_valid:
    movl $1, %eax
.Lfs_path_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

# Strict UTF-8 over an already bounded ESI/ECX byte range. Reject invalid
# continuation bytes, overlong values, surrogates, and values above U+10FFFF.
.Lfs_validate_utf8:
    pushl %ebx
    pushl %esi
    leal (%esi,%ecx), %edx
.Lfs_utf8_next:
    cmpl %edx, %esi
    jae .Lfs_utf8_valid
    movzbl (%esi), %eax
    incl %esi
    cmpb $0x80, %al
    jb .Lfs_utf8_next
    cmpb $0xc2, %al
    jb .Lfs_utf8_bad
    movw $0xbf80, %bx
    movl $1, %ecx
    cmpb $0xdf, %al
    jbe .Lfs_utf8_check_trails
    movl $2, %ecx
    cmpb $0xe0, %al
    jne .Lfs_utf8_not_e0
    movb $0xa0, %bl
.Lfs_utf8_not_e0:
    cmpb $0xed, %al
    jne .Lfs_utf8_not_ed
    movb $0x9f, %bh
.Lfs_utf8_not_ed:
    cmpb $0xef, %al
    jbe .Lfs_utf8_check_trails
    cmpb $0xf4, %al
    ja .Lfs_utf8_bad
    movl $3, %ecx
    cmpb $0xf0, %al
    jne .Lfs_utf8_not_f0
    movb $0x90, %bl
.Lfs_utf8_not_f0:
    cmpb $0xf4, %al
    jne .Lfs_utf8_check_trails
    movb $0x8f, %bh
.Lfs_utf8_check_trails:
    leal (%esi,%ecx), %eax
    cmpl %edx, %eax
    ja .Lfs_utf8_bad
    movb (%esi), %al
    cmpb %bl, %al
    jb .Lfs_utf8_bad
    cmpb %bh, %al
    ja .Lfs_utf8_bad
    incl %esi
    decl %ecx
    jz .Lfs_utf8_next
.Lfs_utf8_trail:
    movb (%esi), %al
    andb $0xc0, %al
    cmpb $0x80, %al
    jne .Lfs_utf8_bad
    incl %esi
    decl %ecx
    jnz .Lfs_utf8_trail
    jmp .Lfs_utf8_next
.Lfs_utf8_bad:
    xorl %eax, %eax
    jmp .Lfs_utf8_done
.Lfs_utf8_valid:
    movl $1, %eax
.Lfs_utf8_done:
    popl %esi
    popl %ebx
    ret

# Check sector format before allowing any query or mutation. Directory keys
# cannot use '/', and directory entries have no payload.
.Lfs_check_record:
    movzbl FS_RECORD_TYPE(%edi), %eax
    testl %eax, %eax
    jz .Lfs_valid
    cmpl $FS_BINARY, %eax
    ja .Lfs_invalid
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    cmpl $2, %ecx
    jb .Lfs_invalid
    leal FS_RECORD_PATH(%edi), %esi
    call .Lfs_validate_path
    testl %eax, %eax
    jz .Lfs_invalid
    movzwl FS_RECORD_TEXT_LENGTH(%edi), %ecx
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%edi)
    jne .Lfs_check_file_record
    cmpb $0, FS_RECORD_ATTRIBUTES(%edi)
    jne .Lfs_invalid
    cmpb $0, FS_RECORD_ACL(%edi)
    jne .Lfs_invalid
    testl %ecx, %ecx
    jz .Lfs_valid
    jmp .Lfs_invalid
.Lfs_check_file_record:
    cmpb $FS_LINK, FS_RECORD_TYPE(%edi)
    je .Lfs_check_link_record
    testb $(0xff ^ FS_ATTRIBUTE_MASK), FS_RECORD_ATTRIBUTES(%edi)
    jnz .Lfs_invalid
    testb $(0xff ^ FS_ACL_DENY_WRITE), FS_RECORD_ACL(%edi)
    jnz .Lfs_invalid
    cmpb $FS_BINARY, FS_RECORD_TYPE(%edi)
    je .Lfs_check_binary_record
    cmpl $FS_TEXT_MAX, %ecx
    ja .Lfs_invalid
.ifdef ARCTICC_BOOT_FS_COMPACT_CODEC
    call boot_fs_decode_compact
    testl %eax, %eax
    jz .Lfs_invalid
    movzwl FS_RECORD_TEXT_LENGTH(%edi), %ecx
.endif
    leal FS_RECORD_TEXT(%edi), %esi
    jmp .Lfs_validate_utf8

.Lfs_check_binary_record:
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lfs_invalid
    testl %ecx, %ecx
    jz .Lfs_invalid
    cmpl $FS_BINARY_MAX, %ecx
    ja .Lfs_invalid
    cmpb $1, FS_RECORD_BINARY_BANK(%edi)
    ja .Lfs_invalid
    cmpb $0, FS_RECORD_BINARY_RESERVED(%edi)
    jne .Lfs_invalid
    pushl %edi
    addl $FS_RECORD_TEXT, %edi
    movl $(FS_TEXT_MAX / 4), %ecx
    xorl %eax, %eax
    cld
    repe scasl
    popl %edi
    jne .Lfs_invalid
    jmp .Lfs_valid

# Only checked v2 images can carry symbolic links. The data is one canonical
# absolute guest path (not text contents), and the file metadata stays zero.
.Lfs_check_link_record:
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lfs_invalid
    cmpl $0, 4(%edi)
    jne .Lfs_invalid
    cmpl $0, 8(%edi)
    jne .Lfs_invalid
    cmpl $2, %ecx
    jb .Lfs_invalid
    leal FS_RECORD_TEXT(%edi), %esi
    jmp .Lfs_validate_path

.Lfs_valid:
    movl $1, %eax
    ret
.Lfs_invalid:
    xorl %eax, %eax
    ret

# The catalog is only cached on a successfully checked image. Recheck the
# media marker on every API operation and invalidate after any write failure.
.Lfs_open:
    pushl %ebx
    pushl %esi
    pushl %edi
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lfs_open_failed
    cmpl $1, FS_CACHED
    je .Lfs_open_done
    movl $FS_CATALOG, %edi
    movl $1, %ebx
.Lfs_read_catalog:
    movl %ebx, %eax
    call boot_ata_read_private_sector
    testl %eax, %eax
    jz .Lfs_open_failed
    call .Lfs_check_record
    testl %eax, %eax
    jz .Lfs_open_failed
    addl $FS_SECTOR_BYTES, %edi
    incl %ebx
    cmpl $ATA_PRIVATE_SLOTS, %ebx
    jbe .Lfs_read_catalog

    # Uniqueness and existing parent directories are checked against the
    # complete catalog, since files can occupy slots before their directory.
    movl $FS_CATALOG, %edi
.Lfs_check_hierarchy:
    cmpb $0, FS_RECORD_TYPE(%edi)
    je .Lfs_check_next_record
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    leal FS_RECORD_PATH(%edi), %esi
    call .Lfs_find
    cmpl %edi, %eax
    jne .Lfs_open_failed
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    call .Lfs_parent_length
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lfs_open_failed
.Lfs_check_next_record:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lfs_check_hierarchy
    movl $1, FS_CACHED
    incl FS_CATALOG_GENERATION
    movl $1, %eax
    jmp .Lfs_open_done
.Lfs_open_failed:
    call .Lfs_invalidate_catalog
    xorl %eax, %eax
.Lfs_open_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lfs_invalidate_catalog:
    cmpl $0, FS_CACHED
    je .Lfs_invalidate_done
    movl $0, FS_CACHED
    incl FS_CATALOG_GENERATION
.Lfs_invalidate_done:
    ret

# ESI/ECX is a validated key. Find its first occupied slot, or return zero.
# Preserve ESI so the caller can reuse the same path for a parent check.
.Lfs_find:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %esi, %edx
    movl %ecx, %ebx
    movl $FS_CATALOG, %eax
.Lfs_find_slot:
    cmpb $0, FS_RECORD_TYPE(%eax)
    je .Lfs_find_next
    cmpb %bl, FS_RECORD_PATH_LENGTH(%eax)
    jne .Lfs_find_next
    movl %edx, %esi
    leal FS_RECORD_PATH(%eax), %edi
    movl %ebx, %ecx
    cld
    repe cmpsb
    je .Lfs_find_done
.Lfs_find_next:
    addl $FS_SECTOR_BYTES, %eax
    cmpl $FS_CATALOG_END, %eax
    jb .Lfs_find_slot
    xorl %eax, %eax
.Lfs_find_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

# Text readers and command scripts must never treat extent bytes as inline text.
.Lfs_resolve_file:
    call .Lfs_resolve_regular
    testl %eax, %eax
    jz .Lfs_resolve_text_done
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lfs_invalid
.Lfs_resolve_text_done:
    ret

# Resolve a raw catalog entry to a regular text or binary file. Mounting,
# hierarchy checks, deletion and renaming deliberately use the raw entry.
.Lfs_resolve_regular:
    pushl %ebx
    movl $ATA_PRIVATE_SLOTS, %ebx
.Lfs_resolve_file_next:
    testl %eax, %eax
    jz .Lfs_resolve_file_done
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lfs_resolve_file_done
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    je .Lfs_resolve_file_done
    cmpb $FS_LINK, FS_RECORD_TYPE(%eax)
    jne .Lfs_resolve_file_bad
    testl %ebx, %ebx
    jz .Lfs_resolve_file_bad
    decl %ebx
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    leal FS_RECORD_TEXT(%eax), %esi
    call .Lfs_find
    jmp .Lfs_resolve_file_next
.Lfs_resolve_file_bad:
    xorl %eax, %eax
.Lfs_resolve_file_done:
    popl %ebx
    ret

.Lfs_find_free:
    movl $FS_CATALOG, %eax
.Lfs_find_free_slot:
    cmpb $0, FS_RECORD_TYPE(%eax)
    je .Lfs_find_free_done
    addl $FS_SECTOR_BYTES, %eax
    cmpl $FS_CATALOG_END, %eax
    jb .Lfs_find_free_slot
    xorl %eax, %eax
.Lfs_find_free_done:
    ret

# Find the length of the parent prefix of a validated path other than '/'.
# The root is represented by its single slash rather than an empty prefix.
.Lfs_parent_length:
    decl %ecx
.Lfs_parent_scan:
    cmpb $47, (%esi,%ecx)
    je .Lfs_parent_found
    decl %ecx
    jmp .Lfs_parent_scan
.Lfs_parent_found:
    testl %ecx, %ecx
    jnz .Lfs_parent_done
    incl %ecx
.Lfs_parent_done:
    ret

.Lfs_directory_exists:
    cmpl $1, %ecx
    je .Lfs_valid
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_invalid
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    je .Lfs_valid
    jmp .Lfs_invalid

# Find the EAX-th direct child of parent ESI/ECX, in current slot order.
.Lfs_child:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %ecx
    movl %eax, %ebp
    movl %esi, %ebx
    movl $FS_CATALOG, %edi
.Lfs_child_scan:
    cmpb $0, FS_RECORD_TYPE(%edi)
    je .Lfs_child_next
    movzbl FS_RECORD_PATH_LENGTH(%edi), %ecx
    leal FS_RECORD_PATH(%edi), %esi
    call .Lfs_parent_length
    cmpl (%esp), %ecx
    jne .Lfs_child_next
    pushl %edi
    movl %ebx, %edi
    cld
    repe cmpsb
    popl %edi
    jne .Lfs_child_next
    testl %ebp, %ebp
    jz .Lfs_child_found
    decl %ebp
.Lfs_child_next:
    addl $FS_SECTOR_BYTES, %edi
    cmpl $FS_CATALOG_END, %edi
    jb .Lfs_child_scan
    xorl %edi, %edi
.Lfs_child_found:
    movl %edi, %eax
    addl $4, %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Allocate a BOOT_TEXT snapshot, independent of mutable sector storage.
# ESI/ECX supplies an already validated byte range.
.Lfs_copy_text:
    pushl %esi
    pushl %edi
    pushl %ecx
    leal 4(%ecx), %eax
    movl $BOOT_INT, %edx
    call boot_allocate
    popl %ecx
    testl %eax, %eax
    jz .Lfs_copy_done
    movl %ecx, (%eax)
    leal 4(%eax), %edi
    cld
    rep movsb
.Lfs_copy_done:
    popl %edi
    popl %esi
    ret

.Lfs_clear_record:
    pushl %edi
    movl $FS_WRITE, %edi
    xorl %eax, %eax
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep stosl
    popl %edi
    ret

# EAX is the catalog slot corresponding to a single scratch record. Preserve
# the date for metadata-only changes, including same-slot directory renames.
.Lfs_store_record:
    xorl %edx, %edx
    cmpb $0, FS_WRITE + FS_RECORD_TYPE
    je .Lfs_set_preserved_modified
    movl FS_RECORD_MODIFIED(%eax), %edx
.Lfs_set_preserved_modified:
    movl %edx, FS_WRITE + FS_RECORD_MODIFIED
    jmp .Lfs_store_record_with_timestamp

.Lfs_store_changed_record:
    pushl %eax
    call boot_rtc_read_dos_datetime
    movl %eax, FS_WRITE + FS_RECORD_MODIFIED
    popl %eax

# Only mirror the scratch bytes and the committed optional date into RAM
# when the device confirms its catalog flush.
.Lfs_store_record_with_timestamp:
    pushl %esi
    pushl %edi
    movl %eax, %edi
    subl $FS_CATALOG, %eax
    shrl $9, %eax
    incl %eax
    movl $FS_WRITE, %esi
.ifdef ARCTICC_BOOT_FS_COMPACT_CODEC
    pushl %eax
    call boot_fs_encode_compact
    popl %eax
.endif
    call boot_ata_write_private_sector
    testl %eax, %eax
    jz .Lfs_store_failed
    movl %edx, FS_WRITE + FS_RECORD_MODIFIED
    movl $FS_WRITE, %esi           # Keep the normalized bytes in the catalog.
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep movsl
    incl FS_CATALOG_GENERATION
    jmp .Lfs_store_done
.Lfs_store_failed:
    call .Lfs_invalidate_catalog
.Lfs_store_done:
    popl %edi
    popl %esi
    ret

# Build a record using the mutating caller's frame, then persist its one slot.
# EBX carries the record kind, which has already been checked by the caller.
.Lfs_make_record:
    call .Lfs_clear_record
    movl $FS_WRITE, %edi
    movb %bl, FS_RECORD_TYPE(%edi)
    movl FS_ATTRIBUTES(%ebp), %eax
    movb %al, FS_RECORD_ATTRIBUTES(%edi)
    movl FS_ACL(%ebp), %eax
    movb %al, FS_RECORD_ACL(%edi)
    movl FS_COMPACT(%ebp), %eax
    movb %al, FS_RECORD_COMPACT(%edi)
    movl FS_MODIFIED(%ebp), %eax
    movl %eax, FS_RECORD_MODIFIED(%edi)
    movl FS_PATH_LENGTH(%ebp), %ecx
    movb %cl, FS_RECORD_PATH_LENGTH(%edi)
    movl FS_TEXT_LENGTH(%ebp), %eax
    movw %ax, FS_RECORD_TEXT_LENGTH(%edi)
    movl FS_PATH(%ebp), %esi
    addl $FS_RECORD_PATH, %edi
    cld
    rep movsb
    movl FS_TEXT_LENGTH(%ebp), %ecx
    testl %ecx, %ecx
    jz .Lfs_make_record_store
    movl FS_TEXT(%ebp), %esi
    movl $(FS_WRITE + FS_RECORD_TEXT), %edi
    rep movsb
.Lfs_make_record_store:
    movl FS_SLOT(%ebp), %eax
    jmp .Lfs_store_record_with_timestamp

.globl boot_fs_available
.globl boot_fs_exists
.globl boot_fs_is_file
.globl boot_fs_is_directory
.globl boot_fs_create_directory
.globl boot_fs_child_path
.globl boot_fs_read_text
.globl boot_fs_write_text
.globl boot_fs_move
.globl boot_fs_entry
.globl boot_fs_delete
.globl boot_fs_set_attributes
.globl boot_fs_set_acl
.globl boot_fs_create_link

boot_fs_available:
    call .Lfs_open
    movl $BOOT_BOOL, %edx
    ret

boot_fs_exists:
    xorl %eax, %eax
    jmp .Lfs_check_type
boot_fs_is_file:
    movl $FS_FILE, %eax
    jmp .Lfs_check_type
boot_fs_is_directory:
    movl $FS_DIRECTORY, %eax
.Lfs_check_type:
    fs_frame
    movl %eax, %ebx
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $1, %ecx
    jne .Lfs_check_named_type
    movl $FS_DIRECTORY, %ecx
    jmp .Lfs_check_matched_type
.Lfs_check_named_type:
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $FS_FILE, %ebx
    jne .Lfs_check_raw_type
    call .Lfs_resolve_regular
    testl %eax, %eax
    jnz .Lfs_return_true
    jmp .Lfs_return_false
.Lfs_check_raw_type:
    movzbl FS_RECORD_TYPE(%eax), %ecx
.Lfs_check_matched_type:
    testl %ebx, %ebx
    jz .Lfs_return_true
    cmpl %ecx, %ebx
    je .Lfs_return_true
    jmp .Lfs_return_false

boot_fs_create_directory:
    movl $FS_DIRECTORY, %eax
    jmp .Lfs_write_entry

# Create a v2 link to an existing readable file using two tagged absolute
# guest paths, link first. The destination must be absent and its parent real.
boot_fs_create_link:
    fs_frame 20
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $2, %ecx
    jb .Lfs_return_false
    movl %esi, FS_PATH(%ebp)
    movl %ecx, FS_PATH_LENGTH(%ebp)
    call .Lfs_find
    testl %eax, %eax
    jnz .Lfs_return_false
    movl FS_PATH_LENGTH(%ebp), %ecx
    call .Lfs_parent_length
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lfs_return_false
    movl 20(%ebp), %eax
    movl 16(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $2, %ecx
    jb .Lfs_return_false
    movl %esi, FS_TEXT(%ebp)
    movl %ecx, FS_TEXT_LENGTH(%ebp)
    call .Lfs_find
    call .Lfs_resolve_regular
    testl %eax, %eax
    jz .Lfs_return_false
    call .Lfs_find_free
    testl %eax, %eax
    jz .Lfs_return_false
    movl %eax, FS_SLOT(%ebp)
    call .Lfs_clear_record
    movl $FS_WRITE, %edi
    movb $FS_LINK, FS_RECORD_TYPE(%edi)
    movl FS_PATH_LENGTH(%ebp), %ecx
    movb %cl, FS_RECORD_PATH_LENGTH(%edi)
    movl FS_TEXT_LENGTH(%ebp), %eax
    movw %ax, FS_RECORD_TEXT_LENGTH(%edi)
    movl FS_PATH(%ebp), %esi
    addl $FS_RECORD_PATH, %edi
    cld
    rep movsb
    movl FS_TEXT_LENGTH(%ebp), %ecx
    movl FS_TEXT(%ebp), %esi
    movl $(FS_WRITE + FS_RECORD_TEXT), %edi
    rep movsb
    movl FS_SLOT(%ebp), %eax
    call .Lfs_store_changed_record
    jmp .Lfs_return_bool

# Join an absolute ArcticFS path and one validated child name. The result
# owns its bytes and remains valid when the caller edits the source name.
boot_fs_child_path:
    fs_frame FS_PATH_MAX
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_null
    cmpl $BOOT_TEXT, 16(%ebp)
    jne .Lfs_return_null
    movl %ecx, %ebx
    movl 20(%ebp), %edx
    movl (%edx), %ecx
    decl %ecx
    cmpl $(FS_PATH_MAX - 1), %ecx
    ja .Lfs_return_null
    incl %ecx
    leal (%ebx,%ecx), %edi
    cmpl $1, %ebx
    je .Lfs_child_path_length
    incl %edi
.Lfs_child_path_length:
    cmpl $FS_PATH_MAX, %edi
    ja .Lfs_return_null
    leal 4(%edx), %edi
    movb $47, %al
    cld
    repne scasb
    je .Lfs_return_null

    leal -FS_PATH_MAX-12(%ebp), %edi
    movl %ebx, %ecx
    rep movsb
    cmpl $1, %ebx
    je .Lfs_child_path_name
    movb $47, (%edi)
    incl %edi
.Lfs_child_path_name:
    leal 4(%edx), %esi
    movl (%edx), %ecx
    rep movsb
    leal -FS_PATH_MAX-12(%ebp), %esi
    movl %edi, %ecx
    subl %esi, %ecx
    pushl %ecx
    call .Lfs_validate_path
    popl %ecx
    testl %eax, %eax
    jz .Lfs_return_null
    jmp .Lfs_return_text

boot_fs_write_text:
    movl $FS_FILE, %eax
.Lfs_write_entry:
    fs_frame 36
    movl %eax, %ebx
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $1, %ecx
    jne .Lfs_write_named_entry
    cmpl $FS_DIRECTORY, %ebx
    je .Lfs_return_true
    jmp .Lfs_return_false
.Lfs_write_named_entry:
    movl %esi, FS_PATH(%ebp)
    movl %ecx, FS_PATH_LENGTH(%ebp)
    movl $0, FS_TEXT_LENGTH(%ebp)
    movl $0, FS_ATTRIBUTES(%ebp)
    movl $0, FS_ACL(%ebp)
    movl $0, FS_COMPACT(%ebp)
    cmpl $FS_FILE, %ebx
    jne .Lfs_write_find_slot
    movl $FS_ATTRIBUTE_ARCHIVE, FS_ATTRIBUTES(%ebp)
    cmpl $BOOT_TEXT, 16(%ebp)
    jne .Lfs_return_false
    movl 20(%ebp), %eax
    movl (%eax), %ecx
    cmpl $FS_TEXT_MAX, %ecx
    ja .Lfs_return_false
    leal 4(%eax), %esi
    movl %esi, FS_TEXT(%ebp)
    movl %ecx, FS_TEXT_LENGTH(%ebp)
    call .Lfs_validate_utf8
    testl %eax, %eax
    jz .Lfs_return_false
.Lfs_write_find_slot:
    movl FS_PATH(%ebp), %esi
    movl FS_PATH_LENGTH(%ebp), %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_write_new_entry
    cmpl $FS_DIRECTORY, %ebx
    jne .Lfs_write_resolved_file
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    je .Lfs_return_true
    jmp .Lfs_return_false
.Lfs_write_resolved_file:
    call .Lfs_resolve_file
    testl %eax, %eax
    jz .Lfs_return_false
    leal FS_RECORD_PATH(%eax), %edx
    movl %edx, FS_PATH(%ebp)
    movzbl FS_RECORD_PATH_LENGTH(%eax), %edx
    movl %edx, FS_PATH_LENGTH(%ebp)
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%eax)
    jnz .Lfs_return_false
    movzbl FS_RECORD_ACL(%eax), %edx
    testl $FS_ACL_DENY_WRITE, %edx
    jnz .Lfs_return_false
    movl %edx, FS_ACL(%ebp)
    movzbl FS_RECORD_ATTRIBUTES(%eax), %edx
    orl %edx, FS_ATTRIBUTES(%ebp)
    movzbl FS_RECORD_COMPACT(%eax), %edx
    movl %edx, FS_COMPACT(%ebp)
    jmp .Lfs_write_store
.Lfs_write_new_entry:
    movl FS_PATH_LENGTH(%ebp), %ecx
    call .Lfs_parent_length
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lfs_return_false
    call .Lfs_find_free
    testl %eax, %eax
    jz .Lfs_return_false
.Lfs_write_store:
    movl %eax, FS_SLOT(%ebp)
    call boot_rtc_read_dos_datetime
    movl %eax, FS_MODIFIED(%ebp)
    call .Lfs_make_record
    jmp .Lfs_return_bool

boot_fs_read_text:
    fs_frame
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_null
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_null
    call .Lfs_find
    call .Lfs_resolve_file
    testl %eax, %eax
    jz .Lfs_return_null
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    leal FS_RECORD_TEXT(%eax), %esi
    jmp .Lfs_return_text

boot_fs_move:
    fs_frame 36
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_return_false
    movzbl FS_RECORD_TYPE(%eax), %ebx
    cmpl $FS_FILE, %ebx
    je .Lfs_move_metadata
    cmpl $FS_BINARY, %ebx
    je .Lfs_move_metadata
    cmpl $FS_LINK, %ebx
    jne .Lfs_return_false
.Lfs_move_metadata:
    movzbl FS_RECORD_ATTRIBUTES(%eax), %edx
    testl $FS_ATTRIBUTE_READ_ONLY, %edx
    jnz .Lfs_return_false
    movl %edx, FS_ATTRIBUTES(%ebp)
    movzbl FS_RECORD_ACL(%eax), %edx
    testl $FS_ACL_DENY_WRITE, %edx
    jnz .Lfs_return_false
    movl %edx, FS_ACL(%ebp)
    movzbl FS_RECORD_COMPACT(%eax), %edx
    movl %edx, FS_COMPACT(%ebp)
    movl FS_RECORD_MODIFIED(%eax), %edx
    movl %edx, FS_MODIFIED(%ebp)
    movl %eax, FS_SLOT(%ebp)
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    movl %ecx, FS_TEXT_LENGTH(%ebp)
    leal FS_RECORD_TEXT(%eax), %ecx
    movl %ecx, FS_TEXT(%ebp)

    movl 20(%ebp), %eax
    movl 16(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $1, %ecx
    je .Lfs_return_false
    movl %esi, FS_PATH(%ebp)
    movl %ecx, FS_PATH_LENGTH(%ebp)
    call .Lfs_find
    cmpl FS_SLOT(%ebp), %eax
    je .Lfs_return_true
    testl %eax, %eax
    jnz .Lfs_return_false
    movl FS_PATH_LENGTH(%ebp), %ecx
    call .Lfs_parent_length
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $FS_LINK, %ebx
    jne .Lfs_move_store
    movl FS_SLOT(%ebp), %eax
    movl FS_PATH(%ebp), %esi
    movl FS_PATH_LENGTH(%ebp), %ecx
    call .Lfs_link_move_allowed
    testl %eax, %eax
    jz .Lfs_return_false
.Lfs_move_store:
    cmpl $FS_BINARY, %ebx
    je .Lfs_move_binary
    call .Lfs_make_record
    jmp .Lfs_return_bool

.Lfs_move_binary:
    # Keep the extent's slot, active bank, and payload CRC unchanged.
    movl FS_SLOT(%ebp), %esi
    movl $FS_WRITE, %edi
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep movsl
    movl $(FS_WRITE + FS_RECORD_PATH), %edi
    movl $(FS_PATH_MAX / 4), %ecx
    xorl %eax, %eax
    rep stosl
    movl FS_PATH_LENGTH(%ebp), %ecx
    movb %cl, FS_WRITE + FS_RECORD_PATH_LENGTH
    movl FS_PATH(%ebp), %esi
    movl $(FS_WRITE + FS_RECORD_PATH), %edi
    rep movsb
    movl FS_SLOT(%ebp), %eax
    call .Lfs_store_record
    jmp .Lfs_return_bool

# Check a proposed link rename without changing the catalog. A reference to
# the new key would create a cycle; a reference back to the old key will
# instead become dangling as soon as the rename commits. EAX is the raw link
# record, ESI/ECX its proposed canonical key.
.Lfs_link_move_allowed:
    fs_frame 8
    movl %ecx, -16(%ebp)
    movl %eax, -20(%ebp)
    movl $ATA_PRIVATE_SLOTS, %ebx
.Lfs_link_move_next:
    testl %ebx, %ebx
    jz .Lfs_return_false
    decl %ebx
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    leal FS_RECORD_TEXT(%eax), %esi
    cmpl -16(%ebp), %ecx
    jne .Lfs_link_move_lookup
    pushl %esi
    pushl %ecx
    movl -8(%ebp), %edi
    cld
    repe cmpsb
    popl %ecx
    popl %esi
    je .Lfs_return_false
.Lfs_link_move_lookup:
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_return_true
    cmpl -20(%ebp), %eax
    je .Lfs_return_true
    cmpb $FS_LINK, FS_RECORD_TYPE(%eax)
    je .Lfs_link_move_next
    jmp .Lfs_return_true

boot_fs_entry:
    fs_frame 4
    cmpl $BOOT_INT, 16(%ebp)
    jne .Lfs_return_null
    cmpl $ATA_PRIVATE_SLOTS, 20(%ebp)
    jae .Lfs_return_null
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_null
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_null
    movl %ecx, -16(%ebp)
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lfs_return_null
    movl -16(%ebp), %ecx
    movl 20(%ebp), %eax
    call .Lfs_child
    testl %eax, %eax
    jz .Lfs_return_null
    movzbl FS_RECORD_PATH_LENGTH(%eax), %ecx
    leal FS_RECORD_PATH(%eax), %esi
    jmp .Lfs_return_text

boot_fs_delete:
    fs_frame 4
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    cmpl $1, %ecx
    je .Lfs_return_false
    movl %ecx, -16(%ebp)
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_return_false
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%eax)
    jnz .Lfs_return_false
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%eax)
    jnz .Lfs_return_false
    movl %eax, %edi
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    jne .Lfs_delete_empty
    movl -16(%ebp), %ecx
    xorl %eax, %eax
    call .Lfs_child
    testl %eax, %eax
    jnz .Lfs_return_false
.Lfs_delete_empty:
    call .Lfs_clear_record
    movl %edi, %eax
    call .Lfs_store_record
    jmp .Lfs_return_bool

# Set the selected file attribute bits using tagged path, mask and value.
# It must be possible to clear read-only without changing the file data.
boot_fs_set_attributes:
    fs_frame
    cmpl $BOOT_INT, 16(%ebp)
    jne .Lfs_return_false
    cmpl $BOOT_INT, 24(%ebp)
    jne .Lfs_return_false
    movl 20(%ebp), %ebx
    testl $~FS_ATTRIBUTE_MASK, %ebx
    jnz .Lfs_return_false
    notl %ebx
    movl 28(%ebp), %edi
    testl %ebx, %edi
    jnz .Lfs_return_false
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_return_false
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lfs_attributes_file
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Lfs_return_false
.Lfs_attributes_file:
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%eax)
    jnz .Lfs_return_false
    movzbl FS_RECORD_ATTRIBUTES(%eax), %ecx
    andl %ecx, %ebx
    orl %edi, %ebx
    cmpl %ecx, %ebx
    je .Lfs_return_true
    movl $FS_RECORD_ATTRIBUTES, %edx
    jmp .Lfs_apply_metadata

# Explicit ACL administration can reverse a deny without changing contents
# or attributes. Arguments are a tagged path and a tagged boolean deny flag.
boot_fs_set_acl:
    fs_frame
    cmpl $BOOT_BOOL, 16(%ebp)
    jne .Lfs_return_false
    movl 20(%ebp), %ebx
    cmpl $1, %ebx
    ja .Lfs_return_false
    call .Lfs_open
    testl %eax, %eax
    jz .Lfs_return_false
    movl 12(%ebp), %eax
    movl 8(%ebp), %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lfs_return_false
    call .Lfs_find
    testl %eax, %eax
    jz .Lfs_return_false
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lfs_acl_file
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Lfs_return_false
.Lfs_acl_file:
    cmpb %bl, FS_RECORD_ACL(%eax)
    je .Lfs_return_true
    movl $FS_RECORD_ACL, %edx

# EAX is the validated file slot, EDX the metadata byte offset, BL its
# replacement. Preserve the rest of the record and update through the guard.
.Lfs_apply_metadata:
    movl %eax, %esi
    movl $FS_WRITE, %edi
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep movsl
    movb %bl, FS_WRITE(%edx)
    call .Lfs_store_record
    jmp .Lfs_return_bool

.Lfs_return_true:
    movl $1, %eax
    jmp .Lfs_return_bool
.Lfs_return_false:
    xorl %eax, %eax
.Lfs_return_bool:
    movl $BOOT_BOOL, %edx
    jmp .Lfs_return
.Lfs_return_text:
    call .Lfs_copy_text
    testl %eax, %eax
    jz .Lfs_return_null
    movl $BOOT_TEXT, %edx
    jmp .Lfs_return
.Lfs_return_null:
    xorl %eax, %eax
    movl $BOOT_NULL, %edx
.Lfs_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.balign 4
boot_fs_cached:
    .long 0
boot_fs_catalog_generation:
    .long 0
boot_fs_writing:
    .zero FS_SECTOR_BYTES
boot_fs_catalog:
    .zero (ATA_PRIVATE_SLOTS * FS_SECTOR_BYTES)
