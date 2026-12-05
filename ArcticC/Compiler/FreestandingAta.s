.section .text
.code32

.set ATA_DATA, 0x1f0
.set ATA_FEATURES, 0x1f1
.set ATA_SECTOR_COUNT, 0x1f2
.set ATA_LBA_LOW, 0x1f3
.set ATA_LBA_MID, 0x1f4
.set ATA_LBA_HIGH, 0x1f5
.set ATA_DEVICE, 0x1f6
.set ATA_STATUS_COMMAND, 0x1f7
.set ATA_ALT_STATUS_CONTROL, 0x3f6
.set ATA_NO_INTERRUPT, 0x02
.set ATA_MASTER_LBA, 0xe0
.set ATA_BUSY, 0x80
.set ATA_READY, 0x40
.set ATA_DEVICE_FAULT, 0x20
.set ATA_DATA_REQUEST, 0x08
.set ATA_ERROR, 0x01
.set ATA_FAIL_ON_ERROR, 0x100
.set ATA_READ_SECTOR, 0x20
.set ATA_WRITE_SECTOR, 0x30
.set ATA_FLUSH_CACHE, 0xe7
.set ATA_SECTOR_WORDS, 256
.set ATA_POLL_LIMIT, 100000
.set ATA_PRIVATE_SLOTS, 64
.set ATA_BINARY_BANK_SECTORS, 9
.set ATA_BINARY_BASE, ATA_PRIVATE_SLOTS + 1
.set ATA_BINARY_LIMIT, ATA_BINARY_BASE + ATA_PRIVATE_SLOTS * 2 * ATA_BINARY_BANK_SECTORS
.set ATA_PRIVATE_VERSION, 1
.set ATA_PRIVATE_CHECKSUMMED_VERSION, 2
.set ATA_RECORD_CRC, 12
.set ATA_CATALOG_VERSION, BOOT_LOAD_ADDRESS + (boot_ata_catalog_version - multiboot_header)
.set ATA_RECORD_BUFFER, BOOT_LOAD_ADDRESS + (boot_ata_record_buffer - multiboot_header)
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
.set ATA_VERIFY_PRIVATE, BOOT_LOAD_ADDRESS + (boot_ata_verify_private - multiboot_header)
.endif
.ifdef ARCTICC_BOOT_VOLUMES
.set ATA_VOLUME_TAG, 0x4c564341     # ACVL, in the reserved header area.
.set ATA_VOLUME_TAG_OFFSET, 12
.set ATA_VOLUME_LENGTH_OFFSET, 16
.set ATA_VOLUME_TEXT_OFFSET, 20
.set ATA_VOLUME_TEXT_MAX, 32
.set ATA_VOLUME_HEADER, BOOT_LOAD_ADDRESS + (boot_ata_private_header - multiboot_header)
.endif

# EAX is an LBA from 0 to 64 and EDI is a sector-sized receiver. Validate
# the v2 checksum before exposing a record, and hide storage-only metadata.
boot_ata_read_private_sector:
    cmpl $ATA_PRIVATE_SLOTS, %eax
    ja .Lata_failed
    pushl %ebx
    movl %eax, %ebx
    call .Lata_read_raw_sector
    testl %eax, %eax
    jz .Lata_checked_read_done
    testl %ebx, %ebx
    jz .Lata_checked_read_done
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lata_checked_read_done
    movl ATA_RECORD_CRC(%edi), %ebx
    movl $0, ATA_RECORD_CRC(%edi)
    call .Lata_record_crc
    cmpl %ebx, %eax
    sete %al
    movzbl %al, %eax
.Lata_checked_read_done:
    popl %ebx
    ret

.Lata_read_raw_sector:
    cmpl $ATA_BINARY_LIMIT, %eax
    jae .Lata_failed
    pushl %ebx
    pushl %edi
    call .Lata_prepare_sector
    testl %eax, %eax
    jz .Lata_read_done
    movw $ATA_STATUS_COMMAND, %dx
    movb $ATA_READ_SECTOR, %al
    outb %al, %dx
    call .Lata_delay
    movl $(ATA_FAIL_ON_ERROR | ATA_READY | ATA_DATA_REQUEST), %ebx
    call .Lata_wait
    testl %eax, %eax
    jz .Lata_read_done
    movw $ATA_DATA, %dx
    movl $ATA_SECTOR_WORDS, %ecx
    cld
    rep insw
    movl $(ATA_FAIL_ON_ERROR | ATA_READY), %ebx
    call .Lata_wait
.Lata_read_done:
    popl %edi
    popl %ebx
    ret

# Test the private disk identifier at sector zero without modifying it.
boot_ata_validate_private_image:
    pushl %edi
    movl $0, ATA_CATALOG_VERSION
    movl $(BOOT_LOAD_ADDRESS + (boot_ata_private_header - multiboot_header)), %edi
    xorl %eax, %eax
    call .Lata_read_raw_sector
    testl %eax, %eax
    jz .Lata_header_done
    cmpl $0x54435241, (%edi)       # ARCT
    jne .Lata_wrong_header
    cmpl $0x53464349, 4(%edi)      # ICFS
    jne .Lata_wrong_header
    movl 8(%edi), %eax
    cmpl $ATA_PRIVATE_VERSION, %eax
    je .Lata_valid_header
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, %eax
    jne .Lata_wrong_header
.Lata_valid_header:
    movl %eax, ATA_CATALOG_VERSION
    movl $1, %eax
    jmp .Lata_header_done
.Lata_wrong_header:
    xorl %eax, %eax
.Lata_header_done:
    popl %edi
    ret

# Write exactly one record and flush it. Independently recheck the label here
# on every write, so no caller can write sector zero or an unlabeled drive.
# EAX is the LBA and ESI points to exactly one sector of source data.
boot_ata_write_private_sector:
    cmpl $1, %eax
    jb .Lata_failed
    cmpl $ATA_PRIVATE_SLOTS, %eax
    ja .Lata_failed
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %edi
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lata_public_write_done
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lata_write_checked_record
    pushl %edi
    movl $ATA_RECORD_BUFFER, %edi
    movl $(ATA_SECTOR_WORDS / 2), %ecx
    cld
    rep movsl
    movl $ATA_RECORD_BUFFER, %edi
    call .Lata_stamp_record
    movl %edi, %esi
    popl %edi
.Lata_write_checked_record:
    movl %edi, %eax
    call .Lata_write_raw_sector
.Lata_public_write_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lata_write_raw_sector:
    cmpl $ATA_BINARY_LIMIT, %eax
    jae .Lata_failed
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %edi
    call .Lata_prepare_sector
    testl %eax, %eax
    jz .Lata_write_done
    movw $ATA_STATUS_COMMAND, %dx
    movb $ATA_WRITE_SECTOR, %al
    outb %al, %dx
    call .Lata_delay
    movl $(ATA_FAIL_ON_ERROR | ATA_READY | ATA_DATA_REQUEST), %ebx
    call .Lata_wait
    testl %eax, %eax
    jz .Lata_write_done
    movw $ATA_DATA, %dx
    movl $ATA_SECTOR_WORDS, %ecx
    cld
    rep outsw
    movl $(ATA_FAIL_ON_ERROR | ATA_READY), %ebx
    call .Lata_wait
    testl %eax, %eax
    jz .Lata_write_done
    movw $ATA_STATUS_COMMAND, %dx
    movb $ATA_FLUSH_CACHE, %al
    outb %al, %dx
    call .Lata_delay
    call .Lata_wait
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
    testl %eax, %eax
    jz .Lata_write_done
    cmpl $0, ATA_VERIFY_PRIVATE
    je .Lata_write_done
    movl %edi, %eax
    movl $(BOOT_LOAD_ADDRESS + (boot_ata_verify_buffer - multiboot_header)), %edi
    call .Lata_read_raw_sector
    testl %eax, %eax
    jz .Lata_write_done
    movl 4(%esp), %esi
    movl $(ATA_SECTOR_WORDS / 2), %ecx
    cld
    repe cmpsl
    sete %al
    movzbl %al, %eax
.endif
.Lata_write_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

# These are internal whole-sector transports for the filesystem's fixed
# binary banks. Neither can address the label or the catalog.
boot_ata_read_binary_sector:
    cmpl $ATA_BINARY_BASE, %eax
    jb .Lata_failed
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lata_failed
    jmp .Lata_read_raw_sector

boot_ata_write_binary_sector:
    cmpl $ATA_BINARY_BASE, %eax
    jb .Lata_failed
    cmpl $ATA_BINARY_LIMIT, %eax
    jae .Lata_failed
    pushl %eax
    call boot_ata_validate_private_image
    testl %eax, %eax
    popl %eax
    jz .Lata_failed
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Lata_failed
    jmp .Lata_write_raw_sector

.ifdef ARCTICC_BOOT_VOLUMES
# ESI/ECX is validated label text. Sector zero is reachable only here, after
# checking the reference emulator, filesystem marker and metadata layout.
# No byte outside the reserved ACVL extension is modified.
boot_ata_write_volume_label:
    cmpl $ATA_VOLUME_TEXT_MAX, %ecx
    ja .Lata_failed
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %ecx, %ebx
    call boot_terminal_reference_qemu
    testl %eax, %eax
    jz .Lata_label_failed
    call boot_ata_validate_private_image
    testl %eax, %eax
    jz .Lata_label_failed
    cmpl $ATA_VOLUME_TAG, ATA_VOLUME_HEADER + ATA_VOLUME_TAG_OFFSET
    je .Lata_label_update
    movl $(ATA_VOLUME_HEADER + ATA_VOLUME_TAG_OFFSET), %edi
    movl $(ATA_VOLUME_TEXT_OFFSET + ATA_VOLUME_TEXT_MAX - ATA_VOLUME_TAG_OFFSET), %ecx
    xorl %eax, %eax
    cld
    repe scasb
    jne .Lata_label_failed
.Lata_label_update:
    movl $ATA_VOLUME_TAG, ATA_VOLUME_HEADER + ATA_VOLUME_TAG_OFFSET
    movl %ebx, ATA_VOLUME_HEADER + ATA_VOLUME_LENGTH_OFFSET
    movl $(ATA_VOLUME_HEADER + ATA_VOLUME_TEXT_OFFSET), %edi
    movl $(ATA_VOLUME_TEXT_MAX / 4), %ecx
    xorl %eax, %eax
    cld
    rep stosl
    movl $(ATA_VOLUME_HEADER + ATA_VOLUME_TEXT_OFFSET), %edi
    movl 4(%esp), %esi
    movl %ebx, %ecx
    rep movsb
    movl $ATA_VOLUME_HEADER, %esi
    call .Lata_write_volume_header
    jmp .Lata_label_return
.Lata_label_failed:
    xorl %eax, %eax
.Lata_label_return:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Lata_write_volume_header:
    xorl %eax, %eax
    jmp .Lata_write_raw_sector
.endif

# CRC-32 (IEEE) over the complete raw record, with its checksum field zero.
# Use the software polynomial so v2 still runs on the reference x86 target.
.Lata_stamp_record:
    movl $0, ATA_RECORD_CRC(%edi)
    call .Lata_record_crc
    movl %eax, ATA_RECORD_CRC(%edi)
    ret
.Lata_record_crc:
    pushl %esi
    movl %edi, %esi
    movl $(ATA_SECTOR_WORDS * 2), %ecx
    call boot_ata_crc32
    popl %esi
    ret

# ESI/ECX byte span, returns the standard little-endian CRC-32 value in EAX.
boot_ata_crc32:
    pushl %ebx
    pushl %esi
    movl $-1, %eax
    testl %ecx, %ecx
    jz .Lata_crc_finish
.Lata_crc_byte:
    movzbl (%esi), %edx
    incl %esi
    xorl %edx, %eax
    movl $8, %ebx
.Lata_crc_bit:
    shrl $1, %eax
    jnc .Lata_crc_advance
    xorl $0xedb88320, %eax
.Lata_crc_advance:
    decl %ebx
    jnz .Lata_crc_bit
    decl %ecx
    jnz .Lata_crc_byte
.Lata_crc_finish:
    notl %eax
    popl %esi
    popl %ebx
    ret

# Select the legacy primary IDE master and program one LBA28 sector. Keep
# device interrupts disabled since this driver uses bounded status polling.
.Lata_prepare_sector:
.ifdef ARCTICC_BOOT_HARDWARE_PREVIEW
    # Keep filesystem calls available while leaving the disk controller untouched.
    jmp .Lata_failed
.else
    pushl %eax
    movw $ATA_ALT_STATUS_CONTROL, %dx
    movb $ATA_NO_INTERRUPT, %al
    outb %al, %dx
    movl (%esp), %eax
    shrl $24, %eax
    andb $0x0f, %al
    orb $ATA_MASTER_LBA, %al
    movw $ATA_DEVICE, %dx
    outb %al, %dx
    call .Lata_delay
    movl $ATA_READY, %ebx
    call .Lata_wait
    popl %ecx
    testl %eax, %eax
    jz .Lata_failed
    movw $ATA_FEATURES, %dx
    xorb %al, %al
    outb %al, %dx
    movw $ATA_SECTOR_COUNT, %dx
    movb $1, %al
    outb %al, %dx
    movw $ATA_LBA_LOW, %dx
    movb %cl, %al
    outb %al, %dx
    movw $ATA_LBA_MID, %dx
    movb %ch, %al
    outb %al, %dx
    movw $ATA_LBA_HIGH, %dx
    shrl $16, %ecx
    movb %cl, %al
    outb %al, %dx
    movl $1, %eax
    ret
.endif

# BL is the requested READY/DRQ combination. BH enables device error checks.
# Poll only a bounded time. A floating or absent primary bus fails promptly.
.Lata_wait:
    movw $ATA_ALT_STATUS_CONTROL, %dx
    movl $ATA_POLL_LIMIT, %ecx
.Lata_poll:
    inb %dx, %al
    testb %al, %al
    jz .Lata_failed
    cmpb $0xff, %al
    je .Lata_failed
    testb $ATA_BUSY, %al
    jnz .Lata_poll_again
    testb %bh, %bh
    jz .Lata_check_phase
    testb $(ATA_ERROR | ATA_DEVICE_FAULT), %al
    jnz .Lata_failed
.Lata_check_phase:
    andb $(ATA_READY | ATA_DATA_REQUEST), %al
    cmpb %bl, %al
    je .Lata_ready
.Lata_poll_again:
    pause
    decl %ecx
    jnz .Lata_poll
.Lata_failed:
    xorl %eax, %eax
    ret
.Lata_ready:
    movl $1, %eax
    ret

.Lata_delay:
    movw $ATA_ALT_STATUS_CONTROL, %dx
    inb %dx, %al
    inb %dx, %al
    inb %dx, %al
    inb %dx, %al
    ret

.balign 4
boot_ata_private_header:
    .zero (ATA_SECTOR_WORDS * 2)
boot_ata_catalog_version:
    .long 0
boot_ata_record_buffer:
    .zero (ATA_SECTOR_WORDS * 2)
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
boot_ata_verify_private:
    .long 0
boot_ata_verify_buffer:
    .zero (ATA_SECTOR_WORDS * 2)
.endif
