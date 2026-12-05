.section .text
.code32

# These commands transform the active document as one undoable edit.
.globl boot_gui_notepad_markdown_command
.globl boot_gui_notepad_markdown_preview

.set MD_EDIT_START, -16
.set MD_EDIT_END, -20
.set MD_EDIT_COMMAND, -24
.set MD_EDIT_NUMBER, -28
.set MD_EDIT_SELECT_START, -32
.set MD_EDIT_SELECT_END, -36
.set MD_EDIT_SUFFIX, -40
.set MD_EDIT_SUFFIX_LENGTH, -44
.set MD_EDIT_SPAN, -48
.set MD_EDIT_BUFFER, MD_EDIT_SPAN - GUI_EDIT_BYTE_LIMIT - 24
.set MD_EDIT_BUFFER_END, MD_EDIT_BUFFER + GUI_EDIT_BYTE_LIMIT
.set MD_BOLD, 1
.set MD_ITALIC, 2
.set MD_STRIKE, 4
.set MD_LINK, 8
.set MD_CODE, 16

# EAX is the tool number, in order from Heading (1) to Clear (11).
# Return EAX=1 only if the underlying document changed.
boot_gui_notepad_markdown_command:
    cmpl $1, %eax
    jl .Lmd_command_invalid
    cmpl $11, %eax
    jg .Lmd_command_invalid
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(-12 - MD_EDIT_BUFFER), %esp
    movl %eax, MD_EDIT_COMMAND(%ebp)
    movl $-1, MD_EDIT_SELECT_START(%ebp)
    call boot_gui_document_selection_range
    movl %eax, MD_EDIT_START(%ebp)
    movl %edx, MD_EDIT_END(%ebp)
    leal MD_EDIT_BUFFER(%ebp), %edi
    cld
    cmpl $4, MD_EDIT_COMMAND(%ebp)
    jle .Lmd_command_lines
    cmpl $10, MD_EDIT_COMMAND(%ebp)
    je .Lmd_command_table
    cmpl $11, MD_EDIT_COMMAND(%ebp)
    je .Lmd_command_clear
    jmp .Lmd_command_inline

.Lmd_command_lines:
    call .Lmd_expand_lines
    movl MD_EDIT_START(%ebp), %esi
    movl $1, MD_EDIT_NUMBER(%ebp)
.Lmd_command_line:
    leal MD_EDIT_BUFFER_END(%ebp), %eax
    cmpl %eax, %edi
    ja .Lmd_command_fail
    # Keep leading indentation, then add or replace the Markdown prefix.
    movl %esi, %eax
    call .Lmd_line_end
    movl %eax, %ebx
    cmpl $4, MD_EDIT_COMMAND(%ebp)
    jne .Lmd_command_line_indent
    movl $0x20202020, (%edi)
    addl $4, %edi
    jmp .Lmd_command_line_text
.Lmd_command_line_indent:
    cmpl %ebx, %esi
    jae .Lmd_command_line_prefix
    cmpb $32, GUI_DOCUMENT_BYTES(%esi)
    jne .Lmd_command_line_prefix
    movb $32, (%edi)
    incl %esi
    incl %edi
    leal MD_EDIT_BUFFER_END(%ebp), %eax
    cmpl %eax, %edi
    jbe .Lmd_command_line_indent
    jmp .Lmd_command_fail
.Lmd_command_line_prefix:
    # Only the single current line may intentionally receive an empty marker.
    cmpl %ebx, %esi
    jne .Lmd_command_line_replace_prefix
    movl MD_EDIT_START(%ebp), %eax
    cmpl MD_EDIT_END(%ebp), %eax
    jne .Lmd_command_line_text
.Lmd_command_line_replace_prefix:
    leal GUI_DOCUMENT_BYTES(%esi), %eax
    leal GUI_DOCUMENT_BYTES(%ebx), %edx
    call .Lmd_block_prefix
    subl $GUI_DOCUMENT_BYTES, %eax
    movl %eax, %esi
    cmpl $3, MD_EDIT_COMMAND(%ebp)
    je .Lmd_command_line_number
    movw $0x2023, %ax                 # "# "
    cmpl $1, MD_EDIT_COMMAND(%ebp)
    je .Lmd_command_line_add
    movw $0x202d, %ax                 # "- "
.Lmd_command_line_add:
    stosw
    jmp .Lmd_command_line_text
.Lmd_command_line_number:
    movl MD_EDIT_NUMBER(%ebp), %eax
    incl MD_EDIT_NUMBER(%ebp)
    call .Lmd_write_number
    movw $0x202e, %ax                 # ". "
    stosw
.Lmd_command_line_text:
    movl %ebx, %ecx
    subl %esi, %ecx
    movl %ecx, %eax
    addl %edi, %eax
    leal MD_EDIT_BUFFER_END(%ebp), %edx
    cmpl %edx, %eax
    ja .Lmd_command_fail
    addl $GUI_DOCUMENT_BYTES, %esi
    rep movsb
    subl $GUI_DOCUMENT_BYTES, %esi
    cmpl MD_EDIT_END(%ebp), %ebx
    jae .Lmd_command_apply
    movb $10, (%edi)
    incl %edi
    incl %esi
    jmp .Lmd_command_line

.Lmd_command_inline:
    movl MD_EDIT_COMMAND(%ebp), %eax
    subl $5, %eax
    shll $4, %eax
    addl $(BOOT_LOAD_ADDRESS + (.Lmd_inline_commands - multiboot_header)), %eax
    movl 8(%eax), %ecx
    movl %ecx, MD_EDIT_SUFFIX(%ebp)
    movl 12(%eax), %ecx
    movl %ecx, MD_EDIT_SUFFIX_LENGTH(%ebp)
    movl (%eax), %esi
    movl 4(%eax), %ecx
    movl %ecx, %ebx
    # With a selection already surrounded by this delimiter, remove it.
    cmpl $7, MD_EDIT_COMMAND(%ebp)
    jg .Lmd_command_wrap
    movl MD_EDIT_START(%ebp), %eax
    cmpl MD_EDIT_END(%ebp), %eax
    je .Lmd_command_wrap
    subl %ebx, %eax
    js .Lmd_command_wrap
    leal GUI_DOCUMENT_BYTES(%eax), %edi
    repe cmpsb
    jne .Lmd_command_recover_wrap
    movl MD_EDIT_END(%ebp), %eax
    addl %ebx, %eax
    cmpl GUI_DOCUMENT_LENGTH, %eax
    ja .Lmd_command_recover_wrap
    movl MD_EDIT_END(%ebp), %eax
    leal GUI_DOCUMENT_BYTES(%eax), %edi
    movl MD_EDIT_SUFFIX(%ebp), %esi
    movl %ebx, %ecx
    repe cmpsb
    jne .Lmd_command_recover_wrap
    movl MD_EDIT_START(%ebp), %esi
    movl MD_EDIT_END(%ebp), %ecx
    subl %esi, %ecx
    subl %ebx, MD_EDIT_START(%ebp)
    addl %ebx, MD_EDIT_END(%ebp)
    leal GUI_DOCUMENT_BYTES(%esi), %esi
    leal MD_EDIT_BUFFER(%ebp), %edi
    movl %ecx, %edx
    rep movsb
    movl MD_EDIT_START(%ebp), %eax
    movl %eax, MD_EDIT_SELECT_START(%ebp)
    addl %edx, %eax
    movl %eax, MD_EDIT_SELECT_END(%ebp)
    jmp .Lmd_command_apply
.Lmd_command_recover_wrap:
    movl MD_EDIT_SUFFIX(%ebp), %esi   # These styles use the same opener and closer.
    movl %ebx, %ecx
.Lmd_command_wrap:
    movl MD_EDIT_START(%ebp), %eax
    addl $GUI_DOCUMENT_BYTES, %eax
    movl %eax, MD_EDIT_SPAN(%ebp)
    movl MD_EDIT_END(%ebp), %edx
    subl MD_EDIT_START(%ebp), %edx
    jnz .Lmd_command_wrap_size
    cmpl $8, MD_EDIT_COMMAND(%ebp)
    jb .Lmd_command_wrap_size
    jne .Lmd_command_image_caption
    movl $(BOOT_LOAD_ADDRESS + (.Lmd_link_caption - multiboot_header)), MD_EDIT_SPAN(%ebp)
    movl $(.Lmd_link_caption_end - .Lmd_link_caption), %edx
    jmp .Lmd_command_wrap_size
.Lmd_command_image_caption:
    movl $(BOOT_LOAD_ADDRESS + (.Lmd_image_caption - multiboot_header)), MD_EDIT_SPAN(%ebp)
    movl $(.Lmd_image_caption_end - .Lmd_image_caption), %edx
.Lmd_command_wrap_size:
    movl %edx, %eax
    addl %ebx, %eax
    addl MD_EDIT_SUFFIX_LENGTH(%ebp), %eax
    cmpl $GUI_EDIT_BYTE_LIMIT, %eax
    ja .Lmd_command_fail
    leal MD_EDIT_BUFFER(%ebp), %edi
    rep movsb
    movl MD_EDIT_START(%ebp), %eax
    addl %ebx, %eax
    movl %eax, MD_EDIT_SELECT_START(%ebp)
    addl %edx, %eax
    movl %eax, MD_EDIT_SELECT_END(%ebp)
    movl MD_EDIT_SPAN(%ebp), %esi
    movl %edx, %ecx
    rep movsb
    cmpl $7, MD_EDIT_COMMAND(%ebp)
    jle .Lmd_command_wrap_suffix
    # Put the selection on the URL or image path, ready to replace it.
    leal 2(%eax), %eax
    movl %eax, MD_EDIT_SELECT_START(%ebp)
    addl MD_EDIT_SUFFIX_LENGTH(%ebp), %eax
    subl $3, %eax
    movl %eax, MD_EDIT_SELECT_END(%ebp)
.Lmd_command_wrap_suffix:
    movl MD_EDIT_SUFFIX(%ebp), %esi
    movl MD_EDIT_SUFFIX_LENGTH(%ebp), %ecx
    rep movsb
    jmp .Lmd_command_apply

.Lmd_command_table:
    # Insert on a separate line after the selection or current line.
    movl MD_EDIT_END(%ebp), %eax
    call .Lmd_line_end
    movl %eax, MD_EDIT_START(%ebp)
    movl %eax, MD_EDIT_END(%ebp)
    testl %eax, %eax
    jz .Lmd_command_table_copy
    movb $10, (%edi)
    incl %edi
.Lmd_command_table_copy:
    movl $(BOOT_LOAD_ADDRESS + (.Lmd_table - multiboot_header)), %esi
    movl $(.Lmd_table_end - .Lmd_table), %ecx
    rep movsb
    jmp .Lmd_command_apply

.Lmd_command_clear:
    call .Lmd_expand_lines
    movl MD_EDIT_START(%ebp), %esi
.Lmd_command_clear_line:
    movl %esi, %eax
    call .Lmd_line_end
    leal GUI_DOCUMENT_BYTES(%eax), %ebx
    leal GUI_DOCUMENT_BYTES(%esi), %eax
    movl %ebx, %edx
    call .Lmd_table_rule
    testl %eax, %eax
    jnz .Lmd_command_clear_skip_rule
    leal GUI_DOCUMENT_BYTES(%esi), %eax
    movl %ebx, %edx
    call .Lmd_block_prefix
    pushl $0                          # No style map is needed for plain text.
    pushl $0
    pushl %edi
    pushl %ebx
    pushl %eax
    call .Lmd_inline_text
    addl $20, %esp
    addl %eax, %edi
    movl %ebx, %esi
    subl $GUI_DOCUMENT_BYTES, %esi
    cmpl MD_EDIT_END(%ebp), %esi
    jae .Lmd_command_apply
    movb $10, (%edi)
    incl %edi
    incl %esi
    jmp .Lmd_command_clear_line
.Lmd_command_clear_skip_rule:
    movl %ebx, %esi
    subl $GUI_DOCUMENT_BYTES, %esi
    cmpl MD_EDIT_END(%ebp), %esi
    jae .Lmd_command_apply
    incl %esi
    jmp .Lmd_command_clear_line

.Lmd_command_apply:
    leal MD_EDIT_BUFFER(%ebp), %eax
    subl %eax, %edi
    pushl %edi
    pushl %eax
    pushl MD_EDIT_END(%ebp)
    pushl MD_EDIT_START(%ebp)
    call boot_gui_document_replace_range
    addl $16, %esp
    testl %eax, %eax
    jz .Lmd_command_end
    movl MD_EDIT_SELECT_START(%ebp), %eax
    testl %eax, %eax
    js .Lmd_command_changed
    movl MD_EDIT_SELECT_END(%ebp), %edx
    call boot_gui_document_set_selection
.Lmd_command_changed:
    movl $1, %eax
    jmp .Lmd_command_end
.Lmd_command_fail:
    xorl %eax, %eax
.Lmd_command_end:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret
.Lmd_command_invalid:
    xorl %eax, %eax
    ret

# Expand a selection to complete lines, excluding a trailing line the
# selection ends just before. EBP is the command frame.
.Lmd_expand_lines:
    movl MD_EDIT_END(%ebp), %eax
    cmpl MD_EDIT_START(%ebp), %eax
    je .Lmd_expand_end
    cmpb $10, GUI_DOCUMENT_BYTES - 1(%eax)
    jne .Lmd_expand_end
    decl %eax
.Lmd_expand_end:
    call .Lmd_line_end
    movl %eax, MD_EDIT_END(%ebp)
    movl MD_EDIT_START(%ebp), %eax
.Lmd_expand_start:
    testl %eax, %eax
    jz .Lmd_expand_ready
    cmpb $10, GUI_DOCUMENT_BYTES - 1(%eax)
    je .Lmd_expand_ready
    decl %eax
    jmp .Lmd_expand_start
.Lmd_expand_ready:
    movl %eax, MD_EDIT_START(%ebp)
    ret

.Lmd_line_end:
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lmd_line_return
    cmpb $10, GUI_DOCUMENT_BYTES(%eax)
    je .Lmd_line_return
    incl %eax
    jmp .Lmd_line_end
.Lmd_line_return:
    ret

# EAX is the item number and EDI is the scratch output cursor.
.Lmd_write_number:
    pushl $0
    movl $10, %ecx
.Lmd_number_divide:
    xorl %edx, %edx
    divl %ecx
    addb $48, %dl
    pushl %edx
    testl %eax, %eax
    jnz .Lmd_number_divide
.Lmd_number_emit:
    popl %eax
    testl %eax, %eax
    jz .Lmd_number_done
    stosb
    jmp .Lmd_number_emit
.Lmd_number_done:
    ret

# EAX is the first non-space byte, EDX the end. Return EAX after a heading
# or list marker (when recognized), and ECX with that marker's ASCII kind.
.Lmd_block_prefix:
    xorl %ecx, %ecx
    cmpl %edx, %eax
    jae .Lmd_block_no_prefix
    movzbl (%eax), %ecx
    cmpb $35, %cl
    je .Lmd_block_heading
    cmpb $45, %cl
    je .Lmd_block_bullet
    cmpb $42, %cl
    je .Lmd_block_bullet
    cmpb $43, %cl
    je .Lmd_block_bullet
    cmpb $48, %cl
    jb .Lmd_block_no_prefix
    cmpb $57, %cl
    ja .Lmd_block_no_prefix
    pushl %eax
.Lmd_block_digits:
    incl %eax
    cmpl %edx, %eax
    jae .Lmd_block_unwind
    cmpb $48, (%eax)
    jb .Lmd_block_number_marker
    cmpb $57, (%eax)
    jbe .Lmd_block_digits
.Lmd_block_number_marker:
    cmpb $46, (%eax)
    je .Lmd_block_check_space
    cmpb $41, (%eax)
    je .Lmd_block_check_space
    jmp .Lmd_block_unwind
.Lmd_block_heading:
    pushl %eax
.Lmd_block_hashes:
    incl %eax
    cmpl %edx, %eax
    jae .Lmd_block_unwind
    cmpb $35, (%eax)
    je .Lmd_block_hashes
    pushl %edx
    movl %eax, %edx
    subl 4(%esp), %edx
    cmpl $6, %edx
    popl %edx
    ja .Lmd_block_unwind
    decl %eax
    jmp .Lmd_block_check_space
.Lmd_block_bullet:
    pushl %eax
.Lmd_block_check_space:
    incl %eax
    cmpl %edx, %eax
    jae .Lmd_block_unwind
    cmpb $32, (%eax)
    jne .Lmd_block_unwind
    incl %eax
    addl $4, %esp
    ret
.Lmd_block_unwind:
    popl %eax
.Lmd_block_no_prefix:
    xorl %ecx, %ecx
    ret

.balign 4
.Lmd_inline_commands:
    .long BOOT_LOAD_ADDRESS + (.Lmd_bold - multiboot_header), 2
    .long BOOT_LOAD_ADDRESS + (.Lmd_bold - multiboot_header), 2
    .long BOOT_LOAD_ADDRESS + (.Lmd_italic - multiboot_header), 1
    .long BOOT_LOAD_ADDRESS + (.Lmd_italic - multiboot_header), 1
    .long BOOT_LOAD_ADDRESS + (.Lmd_strike - multiboot_header), 2
    .long BOOT_LOAD_ADDRESS + (.Lmd_strike - multiboot_header), 2
    .long BOOT_LOAD_ADDRESS + (.Lmd_link - multiboot_header), 1
    .long BOOT_LOAD_ADDRESS + (.Lmd_link_end - multiboot_header), 11
    .long BOOT_LOAD_ADDRESS + (.Lmd_image - multiboot_header), 2
    .long BOOT_LOAD_ADDRESS + (.Lmd_image_end - multiboot_header), 13
.Lmd_bold:       .ascii "**"
.Lmd_italic:     .ascii "*"
.Lmd_strike:     .ascii "~~"
.Lmd_link:       .ascii "["
.Lmd_link_end:   .ascii "](https://)"
.Lmd_link_caption: .ascii "Povezava"
.Lmd_link_caption_end:
.Lmd_image:      .ascii "!["
.Lmd_image_end:  .ascii "](/slika.ppm)"
.Lmd_image_caption: .ascii "Opis slike"
.Lmd_image_caption_end:
.Lmd_table:
    .ascii "| Stolpec 1 | Stolpec 2 |\n"
    .ascii "| --- | --- |\n"
    .ascii "| ... | ... |\n"
.Lmd_table_end:

.set MD_INLINE_STYLE_MAP, -16
.set MD_INLINE_STYLE, -20
.set MD_INLINE_MARKER, -24
.set MD_INLINE_OPEN, -28
.set MD_INLINE_CLOSE, -32
.set MD_INLINE_NEXT, -36

# inline_text(start, end, output, optional style map, flags/depth). Returns
# output bytes used. Output is no larger than the source and excludes NUL.
# Styled runs recurse to read nested inline markup, up to 8 levels.
.Lmd_inline_text:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(-12 - MD_INLINE_NEXT), %esp
    movl 8(%ebp), %esi
    movl 12(%ebp), %ebx
    movl 16(%ebp), %edi
    movl 20(%ebp), %eax
    movl %eax, MD_INLINE_STYLE_MAP(%ebp)
.Lmd_inline_scan:
    cmpl %ebx, %esi
    jae .Lmd_inline_done
    movzbl (%esi), %eax
    cmpl $0x800, 24(%ebp)
    jae .Lmd_inline_emit
    testl $MD_CODE, 24(%ebp)
    jnz .Lmd_inline_emit
    leal 1(%esi), %edx
    cmpl %ebx, %edx
    jae .Lmd_inline_emit
    cmpb $92, %al
    je .Lmd_inline_escape
    cmpb $91, %al
    je .Lmd_inline_link
    cmpb $33, %al
    je .Lmd_inline_image
    cmpb $42, %al
    je .Lmd_inline_emphasis
    cmpb $95, %al
    je .Lmd_inline_emphasis
    cmpb $126, %al
    je .Lmd_inline_strike
    cmpb $96, %al
    jne .Lmd_inline_emit
    movl $MD_CODE, MD_INLINE_STYLE(%ebp)
    jmp .Lmd_inline_one_marker
.Lmd_inline_escape:
    movzbl (%edx), %ecx
    # Backslashes quote ASCII punctuation only.
    cmpb $33, %cl
    jb .Lmd_inline_emit
    cmpb $47, %cl
    jbe .Lmd_inline_escape_match
    cmpb $58, %cl
    jb .Lmd_inline_emit
    cmpb $64, %cl
    jbe .Lmd_inline_escape_match
    cmpb $91, %cl
    jb .Lmd_inline_emit
    cmpb $96, %cl
    jbe .Lmd_inline_escape_match
    cmpb $123, %cl
    jb .Lmd_inline_emit
    cmpb $126, %cl
    ja .Lmd_inline_emit
.Lmd_inline_escape_match:
    movl %ecx, %eax
    incl %esi
    jmp .Lmd_inline_emit
.Lmd_inline_image:
    cmpb $91, (%edx)
    jne .Lmd_inline_emit
    incl %edx
.Lmd_inline_link:
    movl %edx, MD_INLINE_OPEN(%ebp)
.Lmd_inline_link_close:
    leal 1(%edx), %ecx
    cmpl %ebx, %ecx
    jae .Lmd_inline_literal
    cmpb $93, (%edx)
    jne .Lmd_inline_link_next
    cmpb $40, (%ecx)
    je .Lmd_inline_link_target
.Lmd_inline_link_next:
    movl %ecx, %edx
    jmp .Lmd_inline_link_close
.Lmd_inline_link_target:
    movl %edx, MD_INLINE_CLOSE(%ebp)
    leal 2(%edx), %edx
    xorl %ecx, %ecx
.Lmd_inline_link_target_byte:
    cmpl %ebx, %edx
    jae .Lmd_inline_literal
    cmpb $40, (%edx)
    je .Lmd_inline_link_nested
    cmpb $41, (%edx)
    jne .Lmd_inline_link_target_next
    testl %ecx, %ecx
    jz .Lmd_inline_link_consume
    decl %ecx
    jmp .Lmd_inline_link_target_next
.Lmd_inline_link_nested:
    incl %ecx
.Lmd_inline_link_target_next:
    incl %edx
    jmp .Lmd_inline_link_target_byte
.Lmd_inline_link_consume:
    incl %edx
    movl %edx, MD_INLINE_NEXT(%ebp)
    movl $MD_LINK, MD_INLINE_STYLE(%ebp)
    jmp .Lmd_inline_span
.Lmd_inline_emphasis:
    movl $MD_ITALIC, MD_INLINE_STYLE(%ebp)
    cmpb %al, (%edx)
    jne .Lmd_inline_one_marker
    movl $MD_BOLD, MD_INLINE_STYLE(%ebp)
    incl %edx
    cmpl %ebx, %edx
    jae .Lmd_inline_literal
    cmpb %al, (%edx)
    jne .Lmd_inline_marker_ready
    movl $(MD_BOLD | MD_ITALIC), MD_INLINE_STYLE(%ebp)
    incl %edx
    jmp .Lmd_inline_marker_ready
.Lmd_inline_strike:
    cmpb %al, (%edx)
    jne .Lmd_inline_emit
    movl $MD_STRIKE, MD_INLINE_STYLE(%ebp)
    incl %edx
    jmp .Lmd_inline_marker_ready
.Lmd_inline_one_marker:
    # EDX already points one byte beyond ESI.
.Lmd_inline_marker_ready:
    cmpl %ebx, %edx
    jae .Lmd_inline_literal
    cmpb $32, (%edx)
    je .Lmd_inline_literal
    movl %edx, MD_INLINE_OPEN(%ebp)
    movl %edx, %ecx
    subl %esi, %ecx
    movl %ecx, MD_INLINE_MARKER(%ebp)
    incl %edx
.Lmd_inline_find_closer:
    leal (%edx,%ecx), %eax
    cmpl %ebx, %eax
    ja .Lmd_inline_literal
    cmpb $32, -1(%edx)
    je .Lmd_inline_try_next_closer
    cmpb $92, -1(%edx)
    je .Lmd_inline_try_next_closer
    movb (%esi), %al
    cmpb %al, (%edx)
    jne .Lmd_inline_try_next_closer
    cmpl $1, %ecx
    je .Lmd_inline_match
    cmpb %al, 1(%edx)
    jne .Lmd_inline_try_next_closer
    cmpl $2, %ecx
    je .Lmd_inline_match
    cmpb %al, 2(%edx)
    je .Lmd_inline_match
.Lmd_inline_try_next_closer:
    incl %edx
    jmp .Lmd_inline_find_closer
.Lmd_inline_match:
    movl %edx, MD_INLINE_CLOSE(%ebp)
    addl %ecx, %edx
    movl %edx, MD_INLINE_NEXT(%ebp)
.Lmd_inline_span:
    movl 24(%ebp), %eax
    addl $0x100, %eax
    orl MD_INLINE_STYLE(%ebp), %eax
    pushl %eax
    pushl MD_INLINE_STYLE_MAP(%ebp)
    pushl %edi
    pushl MD_INLINE_CLOSE(%ebp)
    pushl MD_INLINE_OPEN(%ebp)
    call .Lmd_inline_text
    addl $20, %esp
    addl %eax, %edi
    cmpl $0, MD_INLINE_STYLE_MAP(%ebp)
    je .Lmd_inline_resume
    addl %eax, MD_INLINE_STYLE_MAP(%ebp)
.Lmd_inline_resume:
    movl MD_INLINE_NEXT(%ebp), %esi
    jmp .Lmd_inline_scan
.Lmd_inline_literal:
    movzbl (%esi), %eax
.Lmd_inline_emit:
    movb %al, (%edi)
    incl %edi
    incl %esi
    movl MD_INLINE_STYLE_MAP(%ebp), %edx
    testl %edx, %edx
    jz .Lmd_inline_scan
    movl 24(%ebp), %eax
    movb %al, (%edx)
    incl MD_INLINE_STYLE_MAP(%ebp)
    jmp .Lmd_inline_scan
.Lmd_inline_done:
    movl %edi, %eax
    subl 16(%ebp), %eax
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

.set MD_PREVIEW_SOURCE, -16
.set MD_PREVIEW_LINE_END, -20
.set MD_PREVIEW_Y, -24
.set MD_PREVIEW_BOTTOM, -28
.set MD_PREVIEW_X, -32
.set MD_PREVIEW_WIDTH, -36
.set MD_PREVIEW_SCALE, -40
.set MD_PREVIEW_ADVANCE, -44
.set MD_PREVIEW_STYLE, -48
.set MD_PREVIEW_COLOR, -52
.set MD_PREVIEW_LENGTH, -56
.set MD_PREVIEW_TERMINATOR, -60
.set MD_PREVIEW_ROW_HEIGHT, -64
.set MD_PREVIEW_BULLET_OFFSET, -68
.set MD_PREVIEW_STYLES, MD_PREVIEW_BULLET_OFFSET - GUI_EDIT_BYTE_LIMIT
.set MD_PREVIEW_TEXT, MD_PREVIEW_STYLES - GUI_EDIT_BYTE_LIMIT - 1

# Draw a lightweight Markdown view of the current UTF-8 document.
# cdecl preview(x, y, rgb, scale, columns, rows, spacing).
boot_gui_notepad_markdown_preview:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(-12 - MD_PREVIEW_TEXT), %esp
    cmpl $0, GUI_DOCUMENT_LENGTH
    je .Lmd_preview_done
    cmpl $0, 24(%ebp)
    jle .Lmd_preview_done
    cmpl $0, 28(%ebp)
    jle .Lmd_preview_done
    movl 12(%ebp), %eax
    movl %eax, MD_PREVIEW_Y(%ebp)
    movl 20(%ebp), %ecx
    imull $GUI_CELL_HEIGHT, %ecx, %edx
    imull 28(%ebp), %edx
    addl %edx, %eax
    movl %eax, MD_PREVIEW_BOTTOM(%ebp)
    imull $GUI_CELL_WIDTH, %ecx, %eax
    addl 32(%ebp), %eax
    imull 24(%ebp), %eax
    movl %eax, MD_PREVIEW_WIDTH(%ebp)
    xorl %eax, %eax
    movl GUI_DOCUMENT_TOP, %ecx
.Lmd_preview_skip_rows:
    testl %ecx, %ecx
    jz .Lmd_preview_begin
    call .Lmd_line_end
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lmd_preview_done
    incl %eax
    decl %ecx
    jmp .Lmd_preview_skip_rows
.Lmd_preview_begin:
    movl %eax, MD_PREVIEW_SOURCE(%ebp)
.Lmd_preview_line:
    movl MD_PREVIEW_SOURCE(%ebp), %eax
    call .Lmd_line_end
    movl %eax, MD_PREVIEW_LINE_END(%ebp)
    leal GUI_DOCUMENT_BYTES(%eax), %ebx
    movl MD_PREVIEW_SOURCE(%ebp), %esi
    addl $GUI_DOCUMENT_BYTES, %esi
    movl 20(%ebp), %eax
    movl %eax, MD_PREVIEW_SCALE(%ebp)
    movl $-1, MD_PREVIEW_BULLET_OFFSET(%ebp)
    xorl %edi, %edi

    # Keep list indentation. Drop the leading heading hashes.
    movl %esi, %eax
.Lmd_preview_indent:
    cmpl %ebx, %eax
    jae .Lmd_preview_prefix
    cmpb $32, (%eax)
    jne .Lmd_preview_prefix
    incl %eax
    jmp .Lmd_preview_indent
.Lmd_preview_prefix:
    pushl %eax
    movl %ebx, %edx
    call .Lmd_block_prefix
    popl %edx
    cmpl $35, %ecx
    jne .Lmd_preview_bullet_prefix
    movl %eax, %esi
    movl $MD_BOLD, %edi
    cmpl $GUI_MAX_SCALE, MD_PREVIEW_SCALE(%ebp)
    jge .Lmd_preview_parse
    incl MD_PREVIEW_SCALE(%ebp)
    jmp .Lmd_preview_parse
.Lmd_preview_bullet_prefix:
    cmpb $45, %cl
    je .Lmd_preview_bullet_found
    cmpb $42, %cl
    je .Lmd_preview_bullet_found
    cmpb $43, %cl
    jne .Lmd_preview_parse
.Lmd_preview_bullet_found:
    subl %esi, %edx
    movl %edx, MD_PREVIEW_BULLET_OFFSET(%ebp)
    movl %eax, %esi
.Lmd_preview_parse:
    movl MD_PREVIEW_SCALE(%ebp), %eax
    imull $GUI_CELL_HEIGHT, %eax, %edx
    movl %edx, MD_PREVIEW_ROW_HEIGHT(%ebp)
    addl MD_PREVIEW_Y(%ebp), %edx
    cmpl MD_PREVIEW_BOTTOM(%ebp), %edx
    jg .Lmd_preview_done
    imull $GUI_CELL_WIDTH, %eax
    addl 32(%ebp), %eax
    movl %eax, MD_PREVIEW_ADVANCE(%ebp)
    movl 8(%ebp), %eax
    movl %eax, MD_PREVIEW_X(%ebp)
    movl MD_PREVIEW_BULLET_OFFSET(%ebp), %edx
    testl %edx, %edx
    jns .Lmd_preview_draw_bullet
.ifdef ARCTICC_BOOT_FS_COMPACT_CODEC
    call .Lmd_preview_image
    testl %eax, %eax
    jnz .Lmd_preview_next_line
.endif
.Lmd_preview_table_or_text:
    movl %esi, %eax
    movl %ebx, %edx
    call .Lmd_table_rule
    testl %eax, %eax
    jnz .Lmd_preview_table_rule
    leal MD_PREVIEW_STYLES(%ebp), %eax
    leal MD_PREVIEW_TEXT(%ebp), %ecx
    pushl %edi
    pushl %eax
    pushl %ecx
    pushl %ebx
    pushl %esi
    call .Lmd_inline_text
    addl $20, %esp
    movl %eax, MD_PREVIEW_LENGTH(%ebp)
    movb $0, MD_PREVIEW_TEXT(%ebp,%eax)
    xorl %esi, %esi
    jmp .Lmd_preview_run
.Lmd_preview_draw_bullet:
    imull MD_PREVIEW_ADVANCE(%ebp), %edx
    movl %edx, %ecx
    leal (%eax,%edx), %eax
    movl MD_PREVIEW_SCALE(%ebp), %edx
    incl %eax
    imull $(GUI_CELL_HEIGHT / 2), %edx
    addl MD_PREVIEW_Y(%ebp), %edx
    addl MD_PREVIEW_ADVANCE(%ebp), %ecx
    addl MD_PREVIEW_ADVANCE(%ebp), %ecx
    cmpl MD_PREVIEW_WIDTH(%ebp), %ecx
    ja .Lmd_preview_next_line
    addl %ecx, MD_PREVIEW_X(%ebp)
    pushl 16(%ebp)
    pushl MD_PREVIEW_SCALE(%ebp)
    pushl MD_PREVIEW_SCALE(%ebp)
    pushl %edx
    pushl %eax
    call boot_gui_fill
    addl $20, %esp
    jmp .Lmd_preview_table_or_text
.Lmd_preview_run:
    cmpl MD_PREVIEW_LENGTH(%ebp), %esi
    jae .Lmd_preview_next_line
    movzbl MD_PREVIEW_STYLES(%ebp,%esi), %eax
    movl %eax, MD_PREVIEW_STYLE(%ebp)
    movl %esi, %edi
    xorl %ebx, %ebx
.Lmd_preview_count:
    movl %ebx, %ecx
    incl %ecx
    imull MD_PREVIEW_ADVANCE(%ebp), %ecx
    addl MD_PREVIEW_X(%ebp), %ecx
    subl 8(%ebp), %ecx
    cmpl MD_PREVIEW_WIDTH(%ebp), %ecx
    jg .Lmd_preview_draw_run
    incl %ebx
.Lmd_preview_glyph:
    incl %edi
    cmpl MD_PREVIEW_LENGTH(%ebp), %edi
    jae .Lmd_preview_draw_run
    movzbl MD_PREVIEW_TEXT(%ebp,%edi), %eax
    andb $0xc0, %al
    cmpb $0x80, %al
    je .Lmd_preview_glyph
    movzbl MD_PREVIEW_STYLES(%ebp,%edi), %eax
    cmpl MD_PREVIEW_STYLE(%ebp), %eax
    je .Lmd_preview_count
.Lmd_preview_draw_run:
    testl %ebx, %ebx
    jz .Lmd_preview_next_line
    movzbl MD_PREVIEW_TEXT(%ebp,%edi), %eax
    movl %eax, MD_PREVIEW_TERMINATOR(%ebp)
    movb $0, MD_PREVIEW_TEXT(%ebp,%edi)
    movl 16(%ebp), %eax
    testl $MD_CODE, MD_PREVIEW_STYLE(%ebp)
    jz .Lmd_preview_link_color
    movl $0x70411d, %eax
.Lmd_preview_link_color:
    testl $MD_LINK, MD_PREVIEW_STYLE(%ebp)
    jz .Lmd_preview_color_ready
    movl $0x135e88, %eax
.Lmd_preview_color_ready:
    movl %eax, MD_PREVIEW_COLOR(%ebp)
    movl MD_PREVIEW_X(%ebp), %eax
    call .Lmd_preview_draw_text
    testl $MD_BOLD, MD_PREVIEW_STYLE(%ebp)
    jz .Lmd_preview_rule
    movl MD_PREVIEW_X(%ebp), %eax
    incl %eax
    call .Lmd_preview_draw_text
.Lmd_preview_rule:
    movl MD_PREVIEW_STYLE(%ebp), %eax
    testl $(MD_LINK | MD_STRIKE), %eax
    jz .Lmd_preview_run_done
    movl MD_PREVIEW_SCALE(%ebp), %edx
    testl $MD_STRIKE, %eax
    jnz .Lmd_preview_strike
    imull $(GUI_CELL_HEIGHT - 2), %edx
    jmp .Lmd_preview_draw_rule
.Lmd_preview_strike:
    imull $(GUI_CELL_HEIGHT / 2), %edx
.Lmd_preview_draw_rule:
    addl MD_PREVIEW_Y(%ebp), %edx
    movl %ebx, %eax
    imull MD_PREVIEW_ADVANCE(%ebp), %eax
    pushl MD_PREVIEW_COLOR(%ebp)
    pushl $1
    pushl %eax
    pushl %edx
    pushl MD_PREVIEW_X(%ebp)
    call boot_gui_fill
    addl $20, %esp
.Lmd_preview_run_done:
    movl MD_PREVIEW_TERMINATOR(%ebp), %eax
    movb %al, MD_PREVIEW_TEXT(%ebp,%edi)
    imull MD_PREVIEW_ADVANCE(%ebp), %ebx
    addl %ebx, MD_PREVIEW_X(%ebp)
    movl %edi, %esi
    jmp .Lmd_preview_run
.Lmd_preview_table_rule:
    movl MD_PREVIEW_LINE_END(%ebp), %eax
    subl MD_PREVIEW_SOURCE(%ebp), %eax
    imull MD_PREVIEW_ADVANCE(%ebp), %eax
    cmpl MD_PREVIEW_WIDTH(%ebp), %eax
    cmovgl MD_PREVIEW_WIDTH(%ebp), %eax
    movl MD_PREVIEW_SCALE(%ebp), %edx
    imull $(GUI_CELL_HEIGHT / 2), %edx
    addl MD_PREVIEW_Y(%ebp), %edx
    pushl $0x8c9faa
    pushl $1
    pushl %eax
    pushl %edx
    pushl 8(%ebp)
    call boot_gui_fill
    addl $20, %esp
.Lmd_preview_next_line:
    movl MD_PREVIEW_LINE_END(%ebp), %eax
    cmpl GUI_DOCUMENT_LENGTH, %eax
    jae .Lmd_preview_done
    incl %eax
    movl %eax, MD_PREVIEW_SOURCE(%ebp)
    movl MD_PREVIEW_ROW_HEIGHT(%ebp), %eax
    addl %eax, MD_PREVIEW_Y(%ebp)
    jmp .Lmd_preview_line
.Lmd_preview_done:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# EAX and EDX delimit a line. Recognize a Markdown table delimiter row.
.Lmd_table_rule:
    xorl %ecx, %ecx
.Lmd_table_rule_char:
    cmpl %edx, %eax
    jae .Lmd_table_rule_done
    cmpb $124, (%eax)
    je .Lmd_table_rule_pipe
    cmpb $45, (%eax)
    je .Lmd_table_rule_dash
    cmpb $32, (%eax)
    je .Lmd_table_rule_next
    cmpb $58, (%eax)
    jne .Lmd_table_rule_invalid
    jmp .Lmd_table_rule_next
.Lmd_table_rule_pipe:
    orl $1, %ecx
    jmp .Lmd_table_rule_next
.Lmd_table_rule_dash:
    orl $2, %ecx
.Lmd_table_rule_next:
    incl %eax
    jmp .Lmd_table_rule_char
.Lmd_table_rule_done:
    cmpl $3, %ecx
    sete %al
    movzbl %al, %eax
    ret
.Lmd_table_rule_invalid:
    xorl %eax, %eax
    ret

# Draw at EAX, using EBP's preview frame and ESI as the text offset.
.Lmd_preview_draw_text:
    leal MD_PREVIEW_TEXT(%ebp,%esi), %edx
    testl $MD_ITALIC, MD_PREVIEW_STYLE(%ebp)
    jnz .Lmd_preview_italic
    pushl 32(%ebp)
    pushl MD_PREVIEW_SCALE(%ebp)
    pushl MD_PREVIEW_COLOR(%ebp)
    pushl %edx
    pushl MD_PREVIEW_Y(%ebp)
    pushl %eax
    call boot_gui_text_spaced
    addl $24, %esp
    ret

# Shear italic text by drawing each glyph row with a decreasing x offset.
# Preserve the caller's framebuffer clip rectangle while doing so.
.set MD_CLIP_TOP, BOOT_LOAD_ADDRESS + (boot_gui_clip_top - multiboot_header)
.set MD_CLIP_BOTTOM, BOOT_LOAD_ADDRESS + (boot_gui_clip_bottom - multiboot_header)
.Lmd_preview_italic:
    pushl %ebx
    pushl %esi
    pushl %edi
    pushl MD_CLIP_TOP
    pushl MD_CLIP_BOTTOM
    pushl %eax
    pushl %edx
    movl MD_PREVIEW_Y(%ebp), %esi
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header), %esi
    movl MD_PREVIEW_SCALE(%ebp), %edi
    imull $GUI_CELL_HEIGHT, %edi
    xorl %ebx, %ebx
.Lmd_italic_row:
    leal (%esi,%ebx), %eax
    cmpl 12(%esp), %eax
    jl .Lmd_italic_next
    cmpl 8(%esp), %eax
    jge .Lmd_italic_done
    movl %eax, MD_CLIP_TOP
    incl %eax
    movl %eax, MD_CLIP_BOTTOM
    movl %edi, %eax
    subl %ebx, %eax
    decl %eax
    shrl $2, %eax
    addl 4(%esp), %eax
    movl (%esp), %edx
    pushl 32(%ebp)
    pushl MD_PREVIEW_SCALE(%ebp)
    pushl MD_PREVIEW_COLOR(%ebp)
    pushl %edx
    pushl MD_PREVIEW_Y(%ebp)
    pushl %eax
    call boot_gui_text_spaced
    addl $24, %esp
.Lmd_italic_next:
    incl %ebx
    cmpl %edi, %ebx
    jb .Lmd_italic_row
.Lmd_italic_done:
    addl $8, %esp
    popl MD_CLIP_BOTTOM
    popl MD_CLIP_TOP
    popl %edi
    popl %esi
    popl %ebx
    ret

.ifdef ARCTICC_BOOT_FS_COMPACT_CODEC
.set MD_IMAGE_PATH, BOOT_LOAD_ADDRESS + (.Lmd_image_path - multiboot_header)
.set MD_IMAGE_FILE, BOOT_LOAD_ADDRESS + (.Lmd_image_file - multiboot_header)
.set MD_IMAGE_PIXELS, BOOT_LOAD_ADDRESS + (.Lmd_image_pixels - multiboot_header)

# Draw a standalone Markdown image from a local ArcticFS binary file.
# The P6 PPM format is also used by the desktop drawing and viewing tools.
# ESI and EBX delimit the source line and EBP is the preview frame.
.Lmd_preview_image:
    movl %ebx, %eax
    subl %esi, %eax
    cmpl $6, %eax
    jb .Lmd_image_missing
    cmpw $0x5b21, (%esi)              # "!["
    jne .Lmd_image_missing
    cmpb $41, -1(%ebx)
    jne .Lmd_image_missing
    leal 2(%esi), %edx
.Lmd_image_find_target:
    leal 2(%edx), %eax
    cmpl %ebx, %eax
    jae .Lmd_image_missing
    cmpw $0x285d, (%edx)              # "]("
    je .Lmd_image_target
    incl %edx
    jmp .Lmd_image_find_target
.Lmd_image_target:
    cmpb $47, (%eax)                  # Accept absolute guest paths only.
    jne .Lmd_image_missing
    leal -1(%ebx), %ecx
    subl %eax, %ecx
    cmpl $FS_PATH_MAX, %ecx
    ja .Lmd_image_missing
    movl %ecx, MD_IMAGE_PATH
    pushl %esi
    pushl %edi
    movl %eax, %esi
    movl $(MD_IMAGE_PATH + 4), %edi
    cld
    rep movsb
    movl $MD_IMAGE_PATH, %eax
    movl $MD_IMAGE_FILE, %edi
    movl $FS_BINARY_MAX, %ecx
    call boot_fs_read_binary
    cmpl $8, %eax
    jb .Lmd_image_fail
    # P6 followed by whitespace, then width, height and max sample value.
    cmpw $0x3650, MD_IMAGE_FILE
    jne .Lmd_image_fail
    cmpb $32, MD_IMAGE_FILE + 2
    ja .Lmd_image_fail
    leal MD_IMAGE_FILE(%eax), %edi
    movl $(MD_IMAGE_FILE + 2), %esi
    call .Lmd_image_number
    testl %eax, %eax
    jle .Lmd_image_fail
    cmpl MD_PREVIEW_WIDTH(%ebp), %eax
    ja .Lmd_image_fail
    pushl %eax
    call .Lmd_image_number
    testl %eax, %eax
    jle .Lmd_image_fail_width
    movl MD_PREVIEW_BOTTOM(%ebp), %edx
    subl MD_PREVIEW_Y(%ebp), %edx
    cmpl %edx, %eax
    ja .Lmd_image_fail_width
    pushl %eax
    call .Lmd_image_number
    cmpl $255, %eax
    jne .Lmd_image_fail_size
    cmpl %edi, %esi
    jae .Lmd_image_fail_size
    cmpb $13, (%esi)
    jne .Lmd_image_separator
    leal 1(%esi), %eax
    cmpl %edi, %eax
    jae .Lmd_image_fail_size
    cmpb $10, (%eax)
    jne .Lmd_image_separator
    movl %eax, %esi
.Lmd_image_separator:
    cmpb $32, (%esi)
    ja .Lmd_image_fail_size
    incl %esi
    movl (%esp), %ecx
    imull 4(%esp), %ecx
    leal (%ecx,%ecx,2), %eax
    addl %esi, %eax
    cmpl %edi, %eax
    jne .Lmd_image_fail_size
    movl $MD_IMAGE_PIXELS, %edi
.Lmd_image_pixel:
    movzbl (%esi), %eax
    shll $16, %eax
    movb 1(%esi), %ah
    movb 2(%esi), %al
    stosl
    addl $3, %esi
    decl %ecx
    jnz .Lmd_image_pixel
    movl (%esp), %eax
    cmpl MD_PREVIEW_ROW_HEIGHT(%ebp), %eax
    jle .Lmd_image_draw
    movl %eax, MD_PREVIEW_ROW_HEIGHT(%ebp)
.Lmd_image_draw:
    pushl $MD_IMAGE_PIXELS
    pushl 4(%esp)
    pushl 12(%esp)
    pushl MD_PREVIEW_Y(%ebp)
    pushl 8(%ebp)
    call boot_gui_draw_pixels
    addl $28, %esp
    popl %edi
    popl %esi
    movl $1, %eax
    ret
.Lmd_image_fail_size:
    addl $4, %esp
.Lmd_image_fail_width:
    addl $4, %esp
.Lmd_image_fail:
    popl %edi
    popl %esi
.Lmd_image_missing:
    xorl %eax, %eax
    ret

# Read one unsigned PPM header token, skipping whitespace and comments.
# ESI advances up to the delimiter, EDI bounds the file, EAX is -1 on error.
.Lmd_image_number:
    cmpl %edi, %esi
    jae .Lmd_image_number_error
    cmpb $35, (%esi)
    je .Lmd_image_comment
    cmpb $32, (%esi)
    ja .Lmd_image_first_digit
    incl %esi
    jmp .Lmd_image_number
.Lmd_image_comment:
    incl %esi
    cmpl %edi, %esi
    jae .Lmd_image_number_error
    cmpb $10, (%esi)
    jne .Lmd_image_comment
    jmp .Lmd_image_number
.Lmd_image_first_digit:
    movzbl (%esi), %eax
    subl $48, %eax
    cmpl $9, %eax
    ja .Lmd_image_number_error
    incl %esi
.Lmd_image_digit:
    cmpl %edi, %esi
    jae .Lmd_image_number_error
    movzbl (%esi), %edx
    subl $48, %edx
    cmpl $9, %edx
    ja .Lmd_image_number_done
    imull $10, %eax
    addl %edx, %eax
    cmpl $FS_BINARY_MAX, %eax
    ja .Lmd_image_number_error
    incl %esi
    jmp .Lmd_image_digit
.Lmd_image_number_done:
    ret
.Lmd_image_number_error:
    movl $-1, %eax
    ret

.balign 4
.Lmd_image_path:   .space 4 + FS_PATH_MAX
.Lmd_image_file:   .space FS_BINARY_MAX
.Lmd_image_pixels: .space (FS_BINARY_MAX / 3) * 4
.endif
