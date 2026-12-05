.section .text
.code32

.set COMPACT_RLE, 1
.set COMPACT_LITERAL_MAX, 128
.set COMPACT_RUN_MAX, 130
.set COMPACT_RAW, BOOT_LOAD_ADDRESS + (.Lcompact_raw - multiboot_header)
.set COMPACT_PLAIN, BOOT_LOAD_ADDRESS + (.Lcompact_plain - multiboot_header)

.set COMPACT_IN_RECORD, -16
.set COMPACT_PACK_END, -20
.set COMPACT_PLAIN_END, -24
.set COMPACT_ORIGINAL, -12
.set COMPACT_SOURCE_END, -16
.set COMPACT_WRITE_END, -20
.set COMPACT_LITERAL_START, -24
.set COMPACT_LOGICAL_SIZE, -28

.globl boot_fs_decode_compact
.globl boot_fs_encode_compact

# EDI is a raw file record already verified by the ATA reader. Normalize its
# payload in place, keeping the compression policy while clearing the codec
# metadata. The caller still validates the resulting UTF-8 and file metadata.
boot_fs_decode_compact:
    cmpb $1, FS_RECORD_COMPACT(%edi)
    ja .Lcompact_invalid
    cmpb $0, FS_RECORD_COMPACT(%edi)
    je .Lcompact_check_literal
    cmpl $2, ATA_CATALOG_VERSION
    jne .Lcompact_invalid
    cmpb $0, FS_RECORD_CODEC(%edi)
    je .Lcompact_check_literal
    cmpb $COMPACT_RLE, FS_RECORD_CODEC(%edi)
    jne .Lcompact_invalid
    movzwl FS_RECORD_TEXT_LENGTH(%edi), %eax
    cmpl $FS_TEXT_MAX, %eax
    ja .Lcompact_invalid
    movzwl FS_RECORD_PACKED_LENGTH(%edi), %ecx
    testl %ecx, %ecx
    jz .Lcompact_invalid
    cmpl %eax, %ecx
    jae .Lcompact_invalid

    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $12, %esp
    movl %edi, COMPACT_IN_RECORD(%ebp)
    leal FS_RECORD_TEXT(%edi), %esi
    leal (%esi,%ecx), %ecx
    movl %ecx, COMPACT_PACK_END(%ebp)
    movl $COMPACT_PLAIN, %edi
    leal (%edi,%eax), %eax
    movl %eax, COMPACT_PLAIN_END(%ebp)
    cld
.Lcompact_decode_next:
    cmpl COMPACT_PACK_END(%ebp), %esi
    jae .Lcompact_decode_finish
    lodsb
    movzbl %al, %ecx
    testb $0x80, %al
    jnz .Lcompact_decode_run
    incl %ecx
    leal (%esi,%ecx), %edx
    cmpl COMPACT_PACK_END(%ebp), %edx
    ja .Lcompact_decode_bad
    leal (%edi,%ecx), %edx
    cmpl COMPACT_PLAIN_END(%ebp), %edx
    ja .Lcompact_decode_bad
    rep movsb
    jmp .Lcompact_decode_next
.Lcompact_decode_run:
    andl $0x7f, %ecx
    addl $3, %ecx
    cmpl COMPACT_PACK_END(%ebp), %esi
    jae .Lcompact_decode_bad
    leal (%edi,%ecx), %edx
    cmpl COMPACT_PLAIN_END(%ebp), %edx
    ja .Lcompact_decode_bad
    lodsb
    rep stosb
    jmp .Lcompact_decode_next
.Lcompact_decode_finish:
    cmpl COMPACT_PLAIN_END(%ebp), %edi
    jne .Lcompact_decode_bad
    movl COMPACT_IN_RECORD(%ebp), %ebx
    movl $COMPACT_PLAIN, %esi
    movzwl FS_RECORD_TEXT_LENGTH(%ebx), %ecx
    leal FS_RECORD_TEXT(%ebx), %edi
    rep movsb
    leal FS_SECTOR_BYTES(%ebx), %ecx
    subl %edi, %ecx
    xorl %eax, %eax
    rep stosb
    movb $0, FS_RECORD_CODEC(%ebx)
    movw $0, FS_RECORD_PACKED_LENGTH(%ebx)
    movl $1, %eax
    jmp .Lcompact_decode_return
.Lcompact_decode_bad:
    xorl %eax, %eax
.Lcompact_decode_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret
.Lcompact_check_literal:
    cmpb $0, FS_RECORD_CODEC(%edi)
    jne .Lcompact_invalid
    cmpw $0, FS_RECORD_PACKED_LENGTH(%edi)
    jne .Lcompact_invalid
    movl $1, %eax
    ret
.Lcompact_invalid:
    xorl %eax, %eax
    ret

# ESI is the canonical record. Return ESI pointing to the raw record for the
# ATA write and EAX containing stored payload bytes. Never modify the caller's
# canonical scratch. If packing gives no gain, return the original unchanged.
boot_fs_encode_compact:
    cmpb $FS_FILE, FS_RECORD_TYPE(%esi)
    jne .Lcompact_encode_literal
    cmpb $1, FS_RECORD_COMPACT(%esi)
    jne .Lcompact_encode_literal
    cmpl $2, ATA_CATALOG_VERSION
    jne .Lcompact_encode_literal
    movzwl FS_RECORD_TEXT_LENGTH(%esi), %eax
    cmpl $3, %eax
    jb .Lcompact_encode_literal
    cmpl $FS_TEXT_MAX, %eax
    ja .Lcompact_encode_literal

    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %edi
    subl $20, %esp
    movl %esi, COMPACT_ORIGINAL(%ebp)
    movl %eax, COMPACT_LOGICAL_SIZE(%ebp)
    leal FS_RECORD_TEXT(%esi,%eax), %edx
    movl %edx, COMPACT_SOURCE_END(%ebp)
    leal COMPACT_RAW + FS_RECORD_TEXT - 1(%eax), %edx
    movl %edx, COMPACT_WRITE_END(%ebp)
    movl $COMPACT_RAW, %edi
    movl $FS_RECORD_TEXT, %ecx
    cld
    rep movsb

.Lcompact_encode_next:
    cmpl COMPACT_SOURCE_END(%ebp), %esi
    jae .Lcompact_encode_finish
    call .Lcompact_run_length
    cmpl $3, %eax
    jb .Lcompact_literal_start
    leal 2(%edi), %edx
    cmpl COMPACT_WRITE_END(%ebp), %edx
    ja .Lcompact_encode_fallback
    leal -3(%eax), %edx
    orb $0x80, %dl
    movb %dl, (%edi)
    movb (%esi), %dl
    movb %dl, 1(%edi)
    addl %eax, %esi
    addl $2, %edi
    jmp .Lcompact_encode_next
.Lcompact_literal_start:
    movl %esi, COMPACT_LITERAL_START(%ebp)
.Lcompact_literal_scan:
    incl %esi
    cmpl COMPACT_SOURCE_END(%ebp), %esi
    jae .Lcompact_literal_emit
    movl %esi, %edx
    subl COMPACT_LITERAL_START(%ebp), %edx
    cmpl $COMPACT_LITERAL_MAX, %edx
    jae .Lcompact_literal_emit
    call .Lcompact_run_length
    cmpl $3, %eax
    jb .Lcompact_literal_scan
.Lcompact_literal_emit:
    movl %esi, %eax
    subl COMPACT_LITERAL_START(%ebp), %eax
    leal 1(%edi,%eax), %edx
    cmpl COMPACT_WRITE_END(%ebp), %edx
    ja .Lcompact_encode_fallback
    movl %eax, %ecx
    decl %eax
    stosb
    movl COMPACT_LITERAL_START(%ebp), %esi
    rep movsb
    jmp .Lcompact_encode_next
.Lcompact_encode_finish:
    movl %edi, %ebx
    subl $(COMPACT_RAW + FS_RECORD_TEXT), %ebx
    movb $COMPACT_RLE, COMPACT_RAW + FS_RECORD_CODEC
    movw %bx, COMPACT_RAW + FS_RECORD_PACKED_LENGTH
    movl $(COMPACT_RAW + FS_SECTOR_BYTES), %ecx
    subl %edi, %ecx
    xorl %eax, %eax
    rep stosb
    movl %ebx, %eax
    movl $COMPACT_RAW, %esi
    jmp .Lcompact_encode_return
.Lcompact_encode_fallback:
    movl COMPACT_ORIGINAL(%ebp), %esi
    movl COMPACT_LOGICAL_SIZE(%ebp), %eax
.Lcompact_encode_return:
    leal -8(%ebp), %esp
    popl %edi
    popl %ebx
    popl %ebp
    ret
.Lcompact_encode_literal:
    movzwl FS_RECORD_TEXT_LENGTH(%esi), %eax
    ret

# ESI points at an available byte. Return up to 130 consecutive equal bytes.
.Lcompact_run_length:
    movzbl (%esi), %ebx
    movl $1, %eax
.Lcompact_run_next:
    cmpl $COMPACT_RUN_MAX, %eax
    jae .Lcompact_run_done
    leal (%esi,%eax), %ecx
    cmpl COMPACT_SOURCE_END(%ebp), %ecx
    jae .Lcompact_run_done
    cmpb %bl, (%ecx)
    jne .Lcompact_run_done
    incl %eax
    jmp .Lcompact_run_next
.Lcompact_run_done:
    ret

.balign 4
.Lcompact_raw: .zero FS_SECTOR_BYTES
.Lcompact_plain: .zero FS_TEXT_MAX

.ifdef ARCTICC_BOOT_COMPACT
.set COMPACT_NUMBER, BOOT_LOAD_ADDRESS + (.Lcompact_number - multiboot_header)
.globl boot_terminal_execute_compact

.macro compact_text name, destination=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lcompact_text_\name - multiboot_header)), %esi
    movl $(.Lcompact_text_\name\()_end - .Lcompact_text_\name), %ecx
    call \destination
.endm

# ESI and ECX describe the verb. COMPACT accepts a file and an optional
# /C or /U. Compression changes its encoding, never the record count.
boot_terminal_execute_compact:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $(BOOT_LOAD_ADDRESS + (.Lcompact_word - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lcompact_command
    xorl %eax, %eax
    jmp .Lcompact_command_return
.Lcompact_command:
    xorl %ebp, %ebp
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcompact_usage
    movl $(BOOT_LOAD_ADDRESS + (.Lcompact_option_c - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lcompact_command_compress
    movl $(BOOT_LOAD_ADDRESS + (.Lcompact_option_u - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lcompact_command_path
    movl $2, %ebp
    jmp .Lcompact_command_option
.Lcompact_command_compress:
    movl $1, %ebp
.Lcompact_command_option:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcompact_usage
.Lcompact_command_path:
    call .Lcmd_resolve_one_path
    testl %eax, %eax
    jz .Lcompact_usage
    call .Lcmd_open_and_find_a
    testl %eax, %eax
    jnz .Lcompact_command_check_file
    testl %edx, %edx
    jnz .Lcompact_storage_error
    jmp .Lcompact_missing
.Lcompact_command_check_file:
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lcompact_missing
    movl %eax, %ebx
    testl %ebp, %ebp
    jz .Lcompact_report
    cmpl $1, %ebp
    jne .Lcompact_command_permissions
    cmpl $2, ATA_CATALOG_VERSION
    jne .Lcompact_needs_upgrade
.Lcompact_command_permissions:
    xorl %eax, %eax
    cmpl $1, %ebp
    sete %al
    cmpb FS_RECORD_COMPACT(%ebx), %al
    je .Lcompact_report
    testb $FS_ATTRIBUTE_READ_ONLY, FS_RECORD_ATTRIBUTES(%ebx)
    jnz .Lcompact_write_denied
    testb $FS_ACL_DENY_WRITE, FS_RECORD_ACL(%ebx)
    jnz .Lcompact_write_denied
    movb %al, %dl
    movl %ebx, %esi
    movl $FS_WRITE, %edi
    movl $(FS_SECTOR_BYTES / 4), %ecx
    cld
    rep movsl
    movb %dl, FS_WRITE + FS_RECORD_COMPACT
    movl %ebx, %eax
    call .Lfs_store_record
    testl %eax, %eax
    jz .Lcompact_storage_error

.Lcompact_report:
    # Inspect the stored sector to report its actual representation. This
    # also covers a valid encoding chosen by a different compatible writer.
    movzwl FS_RECORD_TEXT_LENGTH(%ebx), %ebp
    cmpb $0, FS_RECORD_COMPACT(%ebx)
    je .Lcompact_report_plain
    movl %ebx, %eax
    subl $FS_CATALOG, %eax
    shrl $9, %eax
    incl %eax
    movl $COMPACT_RAW, %edi
    call boot_ata_read_private_sector
    testl %eax, %eax
    jz .Lcompact_storage_error
    cmpb $COMPACT_RLE, COMPACT_RAW + FS_RECORD_CODEC
    jne .Lcompact_report_literal
    movzwl COMPACT_RAW + FS_RECORD_PACKED_LENGTH, %ebp
    compact_text rle
    jmp .Lcompact_report_sizes
.Lcompact_report_literal:
    compact_text literal
    jmp .Lcompact_report_sizes
.Lcompact_report_plain:
    compact_text plain
.Lcompact_report_sizes:
    movzwl FS_RECORD_TEXT_LENGTH(%ebx), %eax
    call .Lcompact_print_number
    compact_text stored
    movl %ebp, %eax
    call .Lcompact_print_number
    compact_text unchanged
    jmp .Lcompact_handled

.Lcompact_print_number:
    movl $(COMPACT_NUMBER + 12), %esi
    movl $10, %ecx
.Lcompact_print_digit:
    xorl %edx, %edx
    divl %ecx
    addb $'0', %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Lcompact_print_digit
    movl $(COMPACT_NUMBER + 12), %ecx
    subl %esi, %ecx
    jmp boot_terminal_write

.Lcompact_usage:
    compact_text usage, boot_terminal_pipeline_diagnostic
    jmp .Lcompact_handled
.Lcompact_missing:
    compact_text missing, boot_terminal_pipeline_diagnostic
    jmp .Lcompact_handled
.Lcompact_storage_error:
    compact_text storage_error, boot_terminal_pipeline_diagnostic
    jmp .Lcompact_handled
.Lcompact_needs_upgrade:
    compact_text upgrade, boot_terminal_pipeline_diagnostic
    jmp .Lcompact_handled
.Lcompact_write_denied:
    compact_text write_denied, boot_terminal_pipeline_diagnostic
.Lcompact_handled:
    movl $1, %eax
.Lcompact_command_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lcompact_word: .asciz "compact"
.Lcompact_option_c: .asciz "/c"
.Lcompact_option_u: .asciz "/u"
.Lcompact_text_usage: .ascii "Use COMPACT [/C|/U] file.\n"
.Lcompact_text_usage_end:
.Lcompact_text_missing: .ascii "COMPACT requires an existing guest text file.\n"
.Lcompact_text_missing_end:
.Lcompact_text_storage_error: .ascii "The guest file could not be read or saved.\n"
.Lcompact_text_storage_error_end:
.Lcompact_text_upgrade: .ascii "COMPACT /C requires ArcticFS v2. Use CONVERT C: /FS:ARCTICFS2 first.\n"
.Lcompact_text_upgrade_end:
.Lcompact_text_write_denied: .ascii "This guest file is read-only or denies writes.\n"
.Lcompact_text_write_denied_end:
.Lcompact_text_rle: .ascii "Compressed (RLE). Logical bytes: "
.Lcompact_text_rle_end:
.Lcompact_text_literal: .ascii "Compression enabled, stored literally. Logical bytes: "
.Lcompact_text_literal_end:
.Lcompact_text_plain: .ascii "Uncompressed. Logical bytes: "
.Lcompact_text_plain_end:
.Lcompact_text_stored: .ascii ", stored payload bytes: "
.Lcompact_text_stored_end:
.Lcompact_text_unchanged: .ascii ". Uses one record slot.\n"
.Lcompact_text_unchanged_end:
.balign 4
.Lcompact_number: .zero 12
.endif
