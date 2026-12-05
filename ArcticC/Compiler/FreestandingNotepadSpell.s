.section .text
.code32

# The dictionary is an immutable little-endian count, offsets from the file
# start, and lexicographically sorted lowercase, NUL-terminated UTF-8 words.
.globl boot_gui_notepad_spell_command
.globl boot_gui_notepad_spell_accept
.globl boot_gui_notepad_spell_status
.globl boot_gui_notepad_spell_clear_status

.set SPELL_DICTIONARY, BOOT_LOAD_ADDRESS + (.Lspell_dictionary - multiboot_header)
.set SPELL_WORD, BOOT_LOAD_ADDRESS + (.Lspell_word - multiboot_header)
.set SPELL_CANDIDATE, BOOT_LOAD_ADDRESS + (.Lspell_candidate - multiboot_header)
.set SPELL_STATUS, BOOT_LOAD_ADDRESS + (.Lspell_status - multiboot_header)
.set SPELL_CONTEXT, BOOT_LOAD_ADDRESS + (.Lspell_context - multiboot_header)
.set SPELL_REVISION, BOOT_LOAD_ADDRESS + (.Lspell_revision - multiboot_header)
.set SPELL_START, BOOT_LOAD_ADDRESS + (.Lspell_start - multiboot_header)
.set SPELL_END, BOOT_LOAD_ADDRESS + (.Lspell_end - multiboot_header)
.set SPELL_SUGGESTION, BOOT_LOAD_ADDRESS + (.Lspell_suggestion - multiboot_header)
.set SPELL_VISIBLE, BOOT_LOAD_ADDRESS + (.Lspell_visible - multiboot_header)
.set SPELL_WORD_LENGTH, BOOT_LOAD_ADDRESS + (.Lspell_word_length - multiboot_header)
.set SPELL_OFFSET, BOOT_LOAD_ADDRESS + (.Lspell_offset - multiboot_header)
.set SPELL_LETTERS, BOOT_LOAD_ADDRESS + (.Lspell_letters - multiboot_header)
.set SPELL_SUGGEST_LIMIT, 24
.set SPELL_STATUS_LIMIT, 28

.set SPELL_SCAN_START, -16
.set SPELL_SCAN_END, -20
.set SPELL_SCAN_FIRST_START, -24
.set SPELL_SCAN_FIRST_END, -28
.set SPELL_SCAN_TOKEN, -32

# Select the next word that is absent from the bundled list, wrapping once.
# This changes selection only, so EAX=0 carries no dirty flag to the caller.
boot_gui_notepad_spell_command:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(-12 - SPELL_SCAN_TOKEN), %esp
    call boot_gui_edit_get_context
    movl %eax, SPELL_CONTEXT
    movl GUI_DOCUMENT_REVISION, %eax
    movl %eax, SPELL_REVISION
    movl $0, SPELL_SUGGESTION
    movl $1, SPELL_VISIBLE
    movl $-1, SPELL_START
    movl $-1, SPELL_SCAN_FIRST_START(%ebp)
    call boot_gui_document_selection_range
    movl %eax, SPELL_SCAN_START(%ebp)
    movl %edx, SPELL_SCAN_END(%ebp)
    xorl %esi, %esi
.Lspell_scan:
    cmpl GUI_DOCUMENT_LENGTH, %esi
    jae .Lspell_scan_wrap
    movl %esi, %eax
    call .Lspell_document_letter
    testl %ebx, %ebx
    jnz .Lspell_scan_word
    incl %esi
    jmp .Lspell_scan
.Lspell_scan_word:
    movl %esi, SPELL_SCAN_TOKEN(%ebp)
    call .Lspell_copy_word
    # One-letter words and initials are not flagged.
    cmpl $1, %edx
    jbe .Lspell_scan
    movl $SPELL_WORD, %eax
    call .Lspell_lookup
    testl %eax, %eax
    jnz .Lspell_scan
    movl SPELL_SCAN_TOKEN(%ebp), %eax
    cmpl SPELL_SCAN_END(%ebp), %eax
    jae .Lspell_scan_found
    movl SPELL_SCAN_START(%ebp), %edx
    cmpl SPELL_SCAN_END(%ebp), %edx
    jne .Lspell_scan_remember
    cmpl %edx, %esi
    ja .Lspell_scan_found           # A collapsed caret inside this word.
.Lspell_scan_remember:
    cmpl $-1, SPELL_SCAN_FIRST_START(%ebp)
    jne .Lspell_scan
    movl %eax, SPELL_SCAN_FIRST_START(%ebp)
    movl %esi, SPELL_SCAN_FIRST_END(%ebp)
    jmp .Lspell_scan
.Lspell_scan_wrap:
    movl SPELL_SCAN_FIRST_START(%ebp), %esi
    testl %esi, %esi
    js .Lspell_scan_known
    call .Lspell_copy_word
    movl SPELL_SCAN_FIRST_START(%ebp), %eax
    movl SPELL_SCAN_FIRST_END(%ebp), %esi
.Lspell_scan_found:
    movl %eax, SPELL_START
    movl %esi, SPELL_END
    movl %esi, %edx
    call boot_gui_document_set_selection
    movl $0, GUI_DOCUMENT_PREVIEW
    call .Lspell_suggest
    movl %eax, SPELL_SUGGESTION
    call .Lspell_display_word
    jmp .Lspell_scan_done
.Lspell_scan_known:
    movl $(BOOT_LOAD_ADDRESS + (.Lspell_known_text - multiboot_header)), %esi
    movl $SPELL_STATUS, %edi
    movl $(.Lspell_known_text_end - .Lspell_known_text), %ecx
    cld
    rep movsb
.Lspell_scan_done:
    xorl %eax, %eax
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# Only show a result while the same document, revision and marked word
# remain active. A different tab never receives this tab's suggestion.
boot_gui_notepad_spell_status:
    cmpl $0, SPELL_VISIBLE
    je .Lspell_status_none
    call boot_gui_edit_get_context
    cmpl SPELL_CONTEXT, %eax
    jne .Lspell_status_none
    movl GUI_DOCUMENT_REVISION, %eax
    cmpl SPELL_REVISION, %eax
    jne .Lspell_status_none
    cmpl $-1, SPELL_START
    je .Lspell_status_active
    call boot_gui_document_selection_range
    cmpl SPELL_START, %eax
    jne .Lspell_status_none
    cmpl SPELL_END, %edx
    jne .Lspell_status_none
.Lspell_status_active:
    movl $SPELL_STATUS, %eax
    ret
.Lspell_status_none:
    xorl %eax, %eax
    ret

boot_gui_notepad_spell_clear_status:
    movl $0, SPELL_VISIBLE
    ret

# Replace the marked word with its still-current suggestion as one edit.
boot_gui_notepad_spell_accept:
    call boot_gui_notepad_spell_status
    testl %eax, %eax
    jz .Lspell_status_none
    movl SPELL_SUGGESTION, %eax
    testl %eax, %eax
    jz .Lspell_status_none
    pushl %esi
    pushl %edi
    movl %eax, %esi
    movl $SPELL_CANDIDATE, %edi
    cld
.Lspell_accept_copy:
    lodsb
    stosb
    testb %al, %al
    jnz .Lspell_accept_copy
    subl $(SPELL_CANDIDATE + 1), %edi
    movl SPELL_START, %eax
    movzbl GUI_DOCUMENT_BYTES(%eax), %edx
    cmpb $65, %dl
    jb .Lspell_accept_accents
    cmpb $90, %dl
    jbe .Lspell_accept_capitalize
.Lspell_accept_accents:
    cmpb $0xc4, %dl
    jne .Lspell_accept_c5
    cmpb $0x8c, GUI_DOCUMENT_BYTES + 1(%eax)
    je .Lspell_accept_capitalize
.Lspell_accept_c5:
    cmpb $0xc5, %dl
    jne .Lspell_accept_apply
    movzbl GUI_DOCUMENT_BYTES + 1(%eax), %edx
    cmpb $0xa0, %dl
    je .Lspell_accept_capitalize
    cmpb $0xbd, %dl
    jne .Lspell_accept_apply
.Lspell_accept_capitalize:
    movzbl SPELL_CANDIDATE, %edx
    cmpb $97, %dl
    jb .Lspell_accept_apply
    cmpb $122, %dl
    ja .Lspell_accept_upper_utf8
    subb $32, SPELL_CANDIDATE
    jmp .Lspell_accept_apply
.Lspell_accept_upper_utf8:
    cmpb $0xc4, %dl
    je .Lspell_accept_upper_c4
    cmpb $0xc5, %dl
    jne .Lspell_accept_apply
    cmpb $0xa1, SPELL_CANDIDATE + 1
    je .Lspell_accept_upper_accent
    cmpb $0xbe, SPELL_CANDIDATE + 1
    jne .Lspell_accept_apply
    jmp .Lspell_accept_upper_accent
.Lspell_accept_upper_c4:
    cmpb $0x8d, SPELL_CANDIDATE + 1
    jne .Lspell_accept_apply
.Lspell_accept_upper_accent:
    decb SPELL_CANDIDATE + 1
.Lspell_accept_apply:
    pushl %edi
    pushl $SPELL_CANDIDATE
    pushl SPELL_END
    pushl SPELL_START
    call boot_gui_document_replace_range
    addl $16, %esp
    testl %eax, %eax
    jz .Lspell_accept_done
    movl $0, SPELL_VISIBLE
.Lspell_accept_done:
    popl %edi
    popl %esi
    ret

# EAX is a document byte offset. Return EBX as a normalized, packed letter
# (zero for punctuation) and EDX as its original byte width.
.Lspell_document_letter:
    xorl %ebx, %ebx
    movl $1, %edx
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lspell_letter_done
    movzbl GUI_DOCUMENT_BYTES(%eax), %ecx
    cmpb $65, %cl
    jb .Lspell_letter_done
    cmpb $90, %cl
    jbe .Lspell_letter_upper
    cmpb $97, %cl
    jb .Lspell_letter_done
    cmpb $122, %cl
    jbe .Lspell_letter_ascii
    incl %eax
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lspell_letter_done
    cmpb $0xc4, %cl
    je .Lspell_letter_c4
    cmpb $0xc5, %cl
    jne .Lspell_letter_done
    movb GUI_DOCUMENT_BYTES(%eax), %ch
    cmpb $0xa0, %ch
    je .Lspell_letter_lower_accent
    cmpb $0xbd, %ch
    je .Lspell_letter_lower_accent
    cmpb $0xa1, %ch
    je .Lspell_letter_accent
    cmpb $0xbe, %ch
    je .Lspell_letter_accent
    ret
.Lspell_letter_c4:
    movb GUI_DOCUMENT_BYTES(%eax), %ch
    cmpb $0x8c, %ch
    je .Lspell_letter_lower_accent
    cmpb $0x8d, %ch
    jne .Lspell_letter_done
    jmp .Lspell_letter_accent
.Lspell_letter_lower_accent:
    incb %ch
.Lspell_letter_accent:
    incl %edx
.Lspell_letter_ascii:
    movl %ecx, %ebx
    ret
.Lspell_letter_upper:
    addl $32, %ecx
    jmp .Lspell_letter_ascii
.Lspell_letter_done:
    ret

# Copy the next word into SPELL_WORD, advancing ESI to its end. Return
# normalized byte count in EAX and glyph count in EDX.
.Lspell_copy_word:
    pushl %ebx
    pushl %edi
    movl $SPELL_WORD, %edi
    pushl $0
.Lspell_copy_letter:
    movl %esi, %eax
    call .Lspell_document_letter
    testl %ebx, %ebx
    jz .Lspell_copy_done
    movb %bl, (%edi)
    cmpl $2, %edx
    jne .Lspell_copy_advance
    movb %bh, 1(%edi)
.Lspell_copy_advance:
    addl %edx, %edi
    addl %edx, %esi
    incl (%esp)
    jmp .Lspell_copy_letter
.Lspell_copy_done:
    movb $0, (%edi)
    movl %edi, %eax
    subl $SPELL_WORD, %eax
    movl %eax, SPELL_WORD_LENGTH
    popl %edx
    popl %edi
    popl %ebx
    ret

# EAX points to a NUL word; return a dictionary word or zero. The compare
# is unsigned UTF-8 byte order, matching the generated dictionary order.
.Lspell_lookup:
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl %eax
    pushl $0
    pushl SPELL_DICTIONARY
    cld
.Lspell_lookup_next:
    movl 4(%esp), %eax
    cmpl (%esp), %eax
    jae .Lspell_lookup_missing
    addl (%esp), %eax
    shrl $1, %eax
    movl SPELL_DICTIONARY + 4(,%eax,4), %edi
    addl $SPELL_DICTIONARY, %edi
    movl %edi, %ebx
    movl 8(%esp), %esi
.Lspell_lookup_compare:
    movzbl (%esi), %edx
    cmpb (%edi), %dl
    jb .Lspell_lookup_earlier
    ja .Lspell_lookup_later
    testb %dl, %dl
    jz .Lspell_lookup_equal
    incl %esi
    incl %edi
    jmp .Lspell_lookup_compare
.Lspell_lookup_earlier:
    movl %eax, (%esp)
    jmp .Lspell_lookup_next
.Lspell_lookup_later:
    incl %eax
    movl %eax, 4(%esp)
    jmp .Lspell_lookup_next
.Lspell_lookup_equal:
    movl %ebx, %eax
    jmp .Lspell_lookup_done
.Lspell_lookup_missing:
    xorl %eax, %eax
.Lspell_lookup_done:
    addl $12, %esp
    popl %edi
    popl %esi
    popl %ebx
    ret

.set SPELL_TRANSPOSE_FIRST, -16
.set SPELL_TRANSPOSE_MIDDLE, -20
.set SPELL_TRANSPOSE_END, -24
.set SPELL_TRANSPOSE_BYTES, -28

# Test a bounded, one-edit neighborhood rather than scanning the wordlist.
# Prefer a swapped pair or missing caron over less specific corrections.
.Lspell_suggest:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(-12 - SPELL_TRANSPOSE_BYTES), %esp
    xorl %esi, %esi
    xorl %edi, %edi
.Lspell_collect_offsets:
    cmpl SPELL_WORD_LENGTH, %esi
    jae .Lspell_offsets_ready
    cmpl $SPELL_SUGGEST_LIMIT, %edi
    jae .Lspell_suggest_none
    movl %esi, SPELL_OFFSET(,%edi,4)
    incl %edi
    cmpb $0x80, SPELL_WORD(%esi)
    jb .Lspell_offset_ascii
    incl %esi
.Lspell_offset_ascii:
    incl %esi
    jmp .Lspell_collect_offsets
.Lspell_offsets_ready:
    movl %esi, SPELL_OFFSET(,%edi,4)
    xorl %esi, %esi
.Lspell_transpose:
    leal 1(%esi), %eax
    cmpl %edi, %eax
    jae .Lspell_diacritic_begin
    movl SPELL_OFFSET(,%esi,4), %eax
    movl %eax, SPELL_TRANSPOSE_FIRST(%ebp)
    movl SPELL_OFFSET + 4(,%esi,4), %edx
    movl %edx, SPELL_TRANSPOSE_MIDDLE(%ebp)
    movl SPELL_OFFSET + 8(,%esi,4), %ebx
    movl %ebx, SPELL_TRANSPOSE_END(%ebp)
    call .Lspell_read_packed
    movl %ecx, SPELL_TRANSPOSE_BYTES(%ebp)
    movl SPELL_TRANSPOSE_MIDDLE(%ebp), %eax
    movl %ebx, %edx
    call .Lspell_read_packed
    movl %ecx, %ebx
    movl %edx, %ecx
    subl %eax, %ecx
    shll $3, %ecx
    movl SPELL_TRANSPOSE_BYTES(%ebp), %eax
    shll %cl, %eax
    orl %ebx, %eax
    movl %eax, %ecx
    movl SPELL_TRANSPOSE_FIRST(%ebp), %eax
    movl SPELL_TRANSPOSE_END(%ebp), %edx
    call .Lspell_try_edit
    testl %eax, %eax
    jnz .Lspell_suggest_done
    incl %esi
    jmp .Lspell_transpose
.Lspell_diacritic_begin:
    xorl %esi, %esi
.Lspell_diacritic:
    cmpl %edi, %esi
    jae .Lspell_delete_begin
    movl SPELL_OFFSET(,%esi,4), %eax
    movl SPELL_OFFSET + 4(,%esi,4), %edx
    call .Lspell_read_packed
    movl $0x8dc4, %ebx
    cmpb $99, %cl
    je .Lspell_try_diacritic
    movl $0xa1c5, %ebx
    cmpb $115, %cl
    je .Lspell_try_diacritic
    movl $0xbec5, %ebx
    cmpb $122, %cl
    je .Lspell_try_diacritic
    movl $99, %ebx
    cmpl $0x8dc4, %ecx
    je .Lspell_try_diacritic
    movl $115, %ebx
    cmpl $0xa1c5, %ecx
    je .Lspell_try_diacritic
    movl $122, %ebx
    cmpl $0xbec5, %ecx
    jne .Lspell_next_diacritic
.Lspell_try_diacritic:
    movl %ebx, %ecx
    call .Lspell_try_edit
    testl %eax, %eax
    jnz .Lspell_suggest_done
.Lspell_next_diacritic:
    incl %esi
    jmp .Lspell_diacritic
.Lspell_delete_begin:
    xorl %esi, %esi
.Lspell_delete:
    cmpl %edi, %esi
    jae .Lspell_replace_begin
    movl SPELL_OFFSET(,%esi,4), %eax
    movl SPELL_OFFSET + 4(,%esi,4), %edx
    xorl %ecx, %ecx
    call .Lspell_try_edit
    testl %eax, %eax
    jnz .Lspell_suggest_done
    incl %esi
    jmp .Lspell_delete
.Lspell_replace_begin:
    xorl %esi, %esi
.Lspell_replace:
    cmpl %edi, %esi
    jae .Lspell_insert_begin
    movl $SPELL_LETTERS, %ebx
.Lspell_replace_letter:
    movl (%ebx), %ecx
    testl %ecx, %ecx
    jz .Lspell_replace_next
    movl SPELL_OFFSET(,%esi,4), %eax
    movl SPELL_OFFSET + 4(,%esi,4), %edx
    call .Lspell_try_edit
    testl %eax, %eax
    jnz .Lspell_suggest_done
    addl $4, %ebx
    jmp .Lspell_replace_letter
.Lspell_replace_next:
    incl %esi
    jmp .Lspell_replace
.Lspell_insert_begin:
    xorl %esi, %esi
.Lspell_insert:
    cmpl %edi, %esi
    ja .Lspell_suggest_none
    movl $SPELL_LETTERS, %ebx
.Lspell_insert_letter:
    movl (%ebx), %ecx
    testl %ecx, %ecx
    jz .Lspell_insert_next
    movl SPELL_OFFSET(,%esi,4), %eax
    movl %eax, %edx
    call .Lspell_try_edit
    testl %eax, %eax
    jnz .Lspell_suggest_done
    addl $4, %ebx
    jmp .Lspell_insert_letter
.Lspell_insert_next:
    incl %esi
    jmp .Lspell_insert
.Lspell_suggest_none:
    xorl %eax, %eax
.Lspell_suggest_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# Pack the letter delimited by EAX and EDX into ECX, low byte first.
.Lspell_read_packed:
    movzbl SPELL_WORD(%eax), %ecx
    incl %eax
    cmpl %edx, %eax
    jae .Lspell_pack_done
    movb SPELL_WORD(%eax), %ch
.Lspell_pack_done:
    decl %eax
    ret

# Try replacing offsets [EAX, EDX) with packed ECX. Return a dictionary
# word or zero. The packed replacement can contain up to four UTF-8 bytes.
.Lspell_try_edit:
    pushl %esi
    pushl %edi
    pushl %edx
    pushl %ecx
    movl %eax, %ecx
    movl $SPELL_WORD, %esi
    movl $SPELL_CANDIDATE, %edi
    cld
    rep movsb
    popl %eax
.Lspell_try_packed:
    testl %eax, %eax
    jz .Lspell_try_suffix
    stosb
    shrl $8, %eax
    jmp .Lspell_try_packed
.Lspell_try_suffix:
    popl %edx
    leal SPELL_WORD(%edx), %esi
    movl SPELL_WORD_LENGTH, %ecx
    subl %edx, %ecx
    incl %ecx
    rep movsb
    movl $SPELL_CANDIDATE, %eax
    call .Lspell_lookup
    popl %edi
    popl %esi
    ret

.Lspell_display_word:
    movl $SPELL_STATUS, %edi
    cmpl $0, SPELL_SUGGESTION
    jne .Lspell_display_suggestion
    movl $(BOOT_LOAD_ADDRESS + (.Lspell_unknown_text - multiboot_header)), %esi
    movl $(.Lspell_unknown_text_end - .Lspell_unknown_text), %ecx
    cld
    rep movsb
    movl $SPELL_WORD, %esi
    movl $(SPELL_STATUS_LIMIT - (.Lspell_unknown_text_end - .Lspell_unknown_text)), %ecx
    jmp .Lspell_display_last
.Lspell_display_suggestion:
    movl $SPELL_WORD, %esi
    movl $12, %ecx
    call .Lspell_display_glyphs
    movb $32, (%edi)
    movb $62, 1(%edi)
    movb $32, 2(%edi)
    addl $3, %edi
    movl SPELL_SUGGESTION, %esi
    movl $(SPELL_STATUS_LIMIT - 15), %ecx
.Lspell_display_last:
    call .Lspell_display_glyphs
    movb $0, (%edi)
    ret

# Append at most ECX glyphs from ESI to EDI without splitting UTF-8.
.Lspell_display_glyphs:
    xorl %edx, %edx
.Lspell_display_byte:
    movb (%esi), %al
    testb %al, %al
    jz .Lspell_display_done
    movb %al, %dl
    andb $0xc0, %dl
    cmpb $0x80, %dl
    je .Lspell_display_copy
    testl %ecx, %ecx
    jz .Lspell_display_done
    decl %ecx
.Lspell_display_copy:
    incl %esi
    movb %al, (%edi)
    incl %edi
    jmp .Lspell_display_byte
.Lspell_display_done:
    ret

.Lspell_unknown_text: .ascii "Neznano: "
.Lspell_unknown_text_end:
.Lspell_known_text:   .asciz "Ni neznanih besed"
.Lspell_known_text_end:

.balign 4
.Lspell_letters:
    .long 97, 98, 99, 0x8dc4, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110
    .long 111, 112, 113, 114, 115, 0xa1c5, 116, 117, 118, 119, 120, 121, 122, 0xbec5, 0
.Lspell_visible:     .long 0
.Lspell_context:     .long 0
.Lspell_revision:    .long 0
.Lspell_start:       .long -1
.Lspell_end:         .long 0
.Lspell_suggestion:  .long 0
.Lspell_word_length: .long 0
.Lspell_offset:      .space (SPELL_SUGGEST_LIMIT + 1) * 4
.Lspell_word:        .space GUI_EDIT_BYTE_LIMIT + 1
.Lspell_candidate:   .space GUI_EDIT_BYTE_LIMIT + 3
.Lspell_status:      .space (4 * SPELL_STATUS_LIMIT) + 1

.balign 4
.Lspell_dictionary:
    .incbin "notepad-sl.bin"
    .asciz "Slovenian word list: Cibej, Arhar Holdt, Dobrovoljc and Krek, Gigafida 2.0 (2019), adapted under CC BY-SA 4.0, https://hdl.handle.net/11356/1273"
