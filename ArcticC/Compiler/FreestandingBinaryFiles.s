.section .text
.code32

.set BINARY_STAGE, BOOT_LOAD_ADDRESS + (.Lbinary_stage - multiboot_header)
.set BINARY_STAGE_BYTES, ATA_BINARY_BANK_SECTORS * FS_SECTOR_BYTES
.set BINARY_BUFFER, -16
.set BINARY_LENGTH, -20
.set BINARY_SLOT, -24
.set BINARY_PATH, -28
.set BINARY_PATH_LENGTH, -32
.set BINARY_ATTRIBUTES, -36
.set BINARY_BANK, -40
.set BINARY_LBA, -44
.set BINARY_CRC, -48
.set PPM_WIDTH, -16
.set PPM_HEIGHT, -20
.set PPM_MAX_SAMPLE, -24
.set PPM_RASTER, -28

.globl boot_fs_read_binary
.globl boot_fs_write_binary
.globl boot_ppm_decode_rgb8

# ESI/ECX is a mutable bounded P6 file buffer. Return normalized RGB bytes in
# ESI and width/height in EAX/EDX, or both dimensions zero. A sequence uses
# its first image. Normalize samples in place, including big-endian 16-bit.
boot_ppm_decode_rgb8:
    fs_frame 16
    cmpl $9, %ecx
    jb .Lppm_invalid
    cmpl $FS_BINARY_MAX, %ecx
    ja .Lppm_invalid
    cmpw $0x3650, (%esi)
    jne .Lppm_invalid
    leal (%esi,%ecx), %edi
    addl $2, %esi
    movb (%esi), %al
    call .Lppm_is_space
    jnc .Lppm_invalid
    call .Lppm_number
    testl %eax, %eax
    jz .Lppm_invalid
    cmpl $FS_BINARY_MAX, %eax
    ja .Lppm_invalid
    movl %eax, PPM_WIDTH(%ebp)
    call .Lppm_number
    testl %eax, %eax
    jz .Lppm_invalid
    cmpl $FS_BINARY_MAX, %eax
    ja .Lppm_invalid
    movl %eax, PPM_HEIGHT(%ebp)
    call .Lppm_number
    testl %eax, %eax
    jz .Lppm_invalid
    movl %eax, PPM_MAX_SAMPLE(%ebp)
    cmpb $35, (%esi)
    jne .Lppm_raster_delimiter
    call .Lppm_skip_comment
    jnc .Lppm_invalid
.Lppm_raster_delimiter:
    movb (%esi), %al
    call .Lppm_is_space
    jnc .Lppm_invalid
    incl %esi

    movl PPM_WIDTH(%ebp), %ebx
    imull PPM_HEIGHT(%ebp), %ebx
    leal (%ebx,%ebx,2), %ebx
    movl %ebx, %ecx
    cmpl $255, PPM_MAX_SAMPLE(%ebp)
    jbe .Lppm_raster_bounds
    shll $1, %ecx
.Lppm_raster_bounds:
    movl %edi, %eax
    subl %esi, %eax
    cmpl %ecx, %eax
    jb .Lppm_invalid
    je .Lppm_raster_ready
    leal 1(%ecx), %edx
    cmpl %edx, %eax
    jne .Lppm_next_image
    cmpb $13, -1(%esi)              # Also accept an unambiguous CRLF separator.
    jne .Lppm_invalid
    cmpb $10, (%esi)
    jne .Lppm_invalid
    incl %esi
    jmp .Lppm_raster_ready
.Lppm_next_image:
    addl %esi, %ecx
    cmpw $0x3650, (%ecx)            # The next image starts immediately.
    jne .Lppm_invalid
.Lppm_raster_ready:
    movl %esi, PPM_RASTER(%ebp)
    cmpl $255, PPM_MAX_SAMPLE(%ebp)
    je .Lppm_decoded
    movl %esi, %edi
    movl %ebx, %ecx
    movl PPM_MAX_SAMPLE(%ebp), %ebx
    shrl $1, %ebx
    cld
.Lppm_sample:
    cmpl $255, PPM_MAX_SAMPLE(%ebp)
    ja .Lppm_sample_wide
    movzbl (%esi), %eax
    incl %esi
    jmp .Lppm_sample_scale
.Lppm_sample_wide:
    movzwl (%esi), %eax
    rolw $8, %ax
    addl $2, %esi
.Lppm_sample_scale:
    cmpl PPM_MAX_SAMPLE(%ebp), %eax
    ja .Lppm_invalid
    imull $255, %eax
    addl %ebx, %eax
    xorl %edx, %edx
    divl PPM_MAX_SAMPLE(%ebp)
    stosb
    decl %ecx
    jnz .Lppm_sample
.Lppm_decoded:
    movl PPM_RASTER(%ebp), %esi
    movl %esi, -8(%ebp)              # Return ESI through the shared epilogue.
    movl PPM_WIDTH(%ebp), %eax
    movl PPM_HEIGHT(%ebp), %edx
    jmp .Lfs_return
.Lppm_invalid:
    xorl %eax, %eax
    xorl %edx, %edx
    jmp .Lfs_return

# Read a positive decimal header token, skipping ASCII space and comments.
# On success ESI stops on a delimiter, strictly before EDI.
.Lppm_number:
    cmpl %edi, %esi
    jae .Lppm_bad_number
    movb (%esi), %al
    cmpb $35, %al
    je .Lppm_number_comment
    call .Lppm_is_space
    jnc .Lppm_first_digit
    incl %esi
    jmp .Lppm_number
.Lppm_number_comment:
    call .Lppm_skip_comment
    jc .Lppm_number
    jmp .Lppm_bad_number
.Lppm_first_digit:
    movzbl (%esi), %eax
    subl $48, %eax
    cmpl $9, %eax
    ja .Lppm_bad_number
    incl %esi
.Lppm_more_digits:
    cmpl %edi, %esi
    jae .Lppm_bad_number
    movzbl (%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Lppm_number_done
    imull $10, %eax
    addl %edx, %eax
    cmpl $65535, %eax
    ja .Lppm_bad_number
    incl %esi
    jmp .Lppm_more_digits
.Lppm_bad_number:
    xorl %eax, %eax
.Lppm_number_done:
    ret

.Lppm_skip_comment:
    incl %esi
    cmpl %edi, %esi
    jae .Lppm_not_space
    cmpb $10, (%esi)
    je .Lppm_space
    cmpb $13, (%esi)
    jne .Lppm_skip_comment
.Lppm_space:
    stc
    ret
.Lppm_is_space:
    cmpb $32, %al
    je .Lppm_space
    subb $9, %al
    cmpb $4, %al
    jbe .Lppm_space
.Lppm_not_space:
    clc
    ret

# EAX canonical BOOT_TEXT path, EDI destination, ECX destination capacity.
# Return the byte count, or zero without changing the destination on failure.
boot_fs_read_binary:
    fs_frame 8
    testl %eax, %eax
    jz .Lbinary_failed
    testl %edi, %edi
    jz .Lbinary_failed
    movl %eax, %ebx
    movl %edi, BINARY_BUFFER(%ebp)
    movl %ecx, BINARY_LENGTH(%ebp)
    call .Lbinary_open
    testl %eax, %eax
    jz .Lbinary_failed
    movl %ebx, %eax
    call .Lbinary_path
    testl %eax, %eax
    jz .Lbinary_failed
    call .Lfs_find
    call .Lfs_resolve_regular
    testl %eax, %eax
    jz .Lbinary_failed
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Lbinary_failed
    movl %eax, %ebx
    movzwl FS_RECORD_BINARY_LENGTH(%eax), %ecx
    cmpl BINARY_LENGTH(%ebp), %ecx
    ja .Lbinary_failed
    movzbl FS_RECORD_BINARY_BANK(%eax), %edx
    call .Lbinary_bank_lba
    call .Lbinary_read_bank
    testl %eax, %eax
    jz .Lbinary_failed
    movl $BINARY_STAGE, %esi
    movzwl FS_RECORD_BINARY_LENGTH(%ebx), %ecx
    call boot_ata_crc32
    cmpl FS_RECORD_BINARY_CRC(%ebx), %eax
    jne .Lbinary_failed
    movzwl FS_RECORD_BINARY_LENGTH(%ebx), %ecx
    movl %ecx, %eax
    movl BINARY_BUFFER(%ebp), %edi
    cld
    rep movsb
    jmp .Lfs_return

# EAX canonical BOOT_TEXT path, ESI source, ECX byte count. Return EAX bool.
# Only a successful, flushed catalog-sector write publishes the staged bank.
boot_fs_write_binary:
    fs_frame 36
    testl %eax, %eax
    jz .Lbinary_failed
    testl %esi, %esi
    jz .Lbinary_failed
    testl %ecx, %ecx
    jz .Lbinary_failed
    cmpl $FS_BINARY_MAX, %ecx
    ja .Lbinary_failed
    movl %eax, %ebx
    movl %esi, BINARY_BUFFER(%ebp)
    movl %ecx, BINARY_LENGTH(%ebp)
    call .Lbinary_open
    testl %eax, %eax
    jz .Lbinary_failed
    movl %ebx, %eax
    call .Lbinary_path
    testl %eax, %eax
    jz .Lbinary_failed
    movl %esi, BINARY_PATH(%ebp)
    movl %ecx, BINARY_PATH_LENGTH(%ebp)
    movl $FS_ATTRIBUTE_ARCHIVE, BINARY_ATTRIBUTES(%ebp)
    movl $0, BINARY_BANK(%ebp)
    call .Lfs_find
    testl %eax, %eax
    jz .Lbinary_create
    call .Lfs_resolve_regular
    testl %eax, %eax
    jz .Lbinary_failed
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Lbinary_failed
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%eax)
    jnz .Lbinary_failed
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%eax)
    jnz .Lbinary_failed
    leal FS_RECORD_PATH(%eax), %edx
    movl %edx, BINARY_PATH(%ebp)
    movzbl FS_RECORD_PATH_LENGTH(%eax), %edx
    movl %edx, BINARY_PATH_LENGTH(%ebp)
    movzbl FS_RECORD_ATTRIBUTES(%eax), %edx
    orl %edx, BINARY_ATTRIBUTES(%ebp)
    movzbl FS_RECORD_BINARY_BANK(%eax), %edx
    xorl $1, %edx
    movl %edx, BINARY_BANK(%ebp)
    jmp .Lbinary_stage_write
.Lbinary_create:
    movl BINARY_PATH_LENGTH(%ebp), %ecx
    call .Lfs_parent_length
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lbinary_failed
    call .Lfs_find_free
    testl %eax, %eax
    jz .Lbinary_failed
.Lbinary_stage_write:
    movl %eax, BINARY_SLOT(%ebp)
    movl BINARY_BANK(%ebp), %edx
    call .Lbinary_bank_lba
    movl %eax, BINARY_LBA(%ebp)
    movl $BINARY_STAGE, %edi
    movl $(BINARY_STAGE_BYTES / 4), %ecx
    xorl %eax, %eax
    cld
    rep stosl
    movl BINARY_BUFFER(%ebp), %esi
    movl $BINARY_STAGE, %edi
    movl BINARY_LENGTH(%ebp), %ecx
    rep movsb
    movl $BINARY_STAGE, %esi
    movl BINARY_LENGTH(%ebp), %ecx
    call boot_ata_crc32
    movl %eax, BINARY_CRC(%ebp)
    movl BINARY_LBA(%ebp), %eax
    movl BINARY_LENGTH(%ebp), %ecx
    call .Lbinary_write_bank
    testl %eax, %eax
    jz .Lbinary_failed

    movl BINARY_LBA(%ebp), %eax
    movl BINARY_LENGTH(%ebp), %ecx
    call .Lbinary_read_bank
    testl %eax, %eax
    jz .Lbinary_failed
    movl $BINARY_STAGE, %esi
    movl BINARY_LENGTH(%ebp), %ecx
    call boot_ata_crc32
    cmpl BINARY_CRC(%ebp), %eax
    jne .Lbinary_failed

    call .Lfs_clear_record
    movl $FS_WRITE, %edi
    movb $FS_BINARY, FS_RECORD_TYPE(%edi)
    movl BINARY_LENGTH(%ebp), %eax
    movw %ax, FS_RECORD_BINARY_LENGTH(%edi)
    movl BINARY_ATTRIBUTES(%ebp), %eax
    movb %al, FS_RECORD_ATTRIBUTES(%edi)
    movl BINARY_BANK(%ebp), %eax
    movb %al, FS_RECORD_BINARY_BANK(%edi)
    movl BINARY_CRC(%ebp), %eax
    movl %eax, FS_RECORD_BINARY_CRC(%edi)
    movl BINARY_PATH_LENGTH(%ebp), %ecx
    movb %cl, FS_RECORD_PATH_LENGTH(%edi)
    addl $FS_RECORD_PATH, %edi
    movl BINARY_PATH(%ebp), %esi
    rep movsb
    movl BINARY_SLOT(%ebp), %eax
    call .Lfs_store_changed_record
    jmp .Lfs_return
.Lbinary_failed:
    xorl %eax, %eax
    jmp .Lfs_return

.Lbinary_open:
    call .Lfs_open
    testl %eax, %eax
    jz .Lbinary_invalid
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lbinary_invalid
    ret
.Lbinary_path:
    movl $BOOT_TEXT, %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Lbinary_invalid
    cmpl $2, %ecx
    jb .Lbinary_invalid
    ret
.Lbinary_invalid:
    xorl %eax, %eax
    ret

# EAX validated catalog pointer, EDX bank. Return the first sector's LBA.
.Lbinary_bank_lba:
    subl $FS_CATALOG, %eax
    shrl $9, %eax
    imull $(ATA_BINARY_BANK_SECTORS * 2), %eax
    imull $ATA_BINARY_BANK_SECTORS, %edx
    leal ATA_BINARY_BASE(%eax,%edx), %eax
    ret

# EAX first sector and ECX byte count. Transfer at most one bank between
# the media and the shared staging area, which is never accessible to users.
.macro binary_transfer name, transport, buffer
.Lbinary_\name\()_bank:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    movl $BINARY_STAGE, \buffer
    addl $FS_SECTOR_BYTES - 1, %ecx
    shrl $9, %ecx
    leal (%ebx,%ecx), %ecx
    pushl %ecx
.Lbinary_\name\()_sector:
    movl %ebx, %eax
    call \transport
    testl %eax, %eax
    jz .Lbinary_\name\()_done
    addl $FS_SECTOR_BYTES, \buffer
    incl %ebx
    cmpl (%esp), %ebx
    jb .Lbinary_\name\()_sector
.Lbinary_\name\()_done:
    addl $4, %esp
    popl %edi
    popl %esi
    popl %ebx
    ret
.endm

binary_transfer read, boot_ata_read_binary_sector, %edi
binary_transfer write, boot_ata_write_binary_sector, %esi

.balign 4
.Lbinary_stage:
    .zero BINARY_STAGE_BYTES
