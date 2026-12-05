.section .text
.code32

.set ASSOC_COUNT, 16
.set ASSOC_KEY_MAX, 31
.set ASSOC_COMMAND_MAX, 256
.set ASSOC_ENTRY_KEY, 8
.set ASSOC_ENTRY_VALUE, ASSOC_ENTRY_KEY + ASSOC_KEY_MAX + 1
.set ASSOC_ENTRY_BYTES, ASSOC_ENTRY_VALUE + ASSOC_COMMAND_MAX
.set ASSOC_TABLE_BYTES, ASSOC_COUNT * ASSOC_ENTRY_BYTES
.set ASSOC_START_LIMIT, 4
.set ASSOC_START_COMMAND, CMD_PATH_BYTES
.set ASSOC_START_BYTES, ASSOC_START_COMMAND + 4 + FS_TEXT_MAX

.set ASSOC_EXTENSIONS, BOOT_LOAD_ADDRESS + (.Lassoc_extensions - multiboot_header)
.set ASSOC_TYPES, BOOT_LOAD_ADDRESS + (.Lassoc_types - multiboot_header)
.set ASSOC_START_DEPTH, BOOT_LOAD_ADDRESS + (.Lassoc_start_depth - multiboot_header)
.set ASSOC_START_FRAMES, BOOT_LOAD_ADDRESS + (.Lassoc_start_frames - multiboot_header)

.set ASSOC_KEY, -16
.set ASSOC_KEY_LENGTH, -20
.set ASSOC_VALUE, -24
.set ASSOC_VALUE_LENGTH, -28
.set ASSOC_MATCH, -32
.set ASSOC_FRAME, -36
.set ASSOC_ARGUMENTS, -40
.set ASSOC_ARGUMENT_LENGTH, -44
.set ASSOC_TEMPLATE_END, -48
.set ASSOC_FLAGS, -52
.set ASSOC_LOCALS, -ASSOC_FLAGS - 12

.globl boot_terminal_execute_associations

.macro assoc_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lassoc_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro assoc_error name
    movl $(BOOT_LOAD_ADDRESS + (.Lassoc_msg_\name - multiboot_header)), %esi
    movl $(.Lassoc_msg_\name\()_end - .Lassoc_msg_\name), %ecx
    call boot_terminal_pipeline_diagnostic
.endm

# Both association tables belong to this booted guest session. No ArcticFS
# path is reserved, and changing a table never modifies an existing file.
boot_terminal_execute_associations:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $ASSOC_LOCALS, %esp
    assoc_word assoc
    jnz .Lassoc_extensions_command
    assoc_word ftype
    jnz .Lassoc_types_command
    assoc_word start
    jnz .Lassoc_start
    xorl %eax, %eax
    jmp .Lassoc_return

.Lassoc_extensions_command:
    movl $ASSOC_EXTENSIONS, %ebx
    jmp .Lassoc_parse_table
.Lassoc_types_command:
    movl $ASSOC_TYPES, %ebx
.Lassoc_parse_table:
    movl CMD_ARGS, %esi
    movl CMD_END, %edx
    call .Lassoc_trim
    testl %ecx, %ecx
    jz .Lassoc_list
    movl %esi, ASSOC_KEY(%ebp)
    movl $0, ASSOC_VALUE(%ebp)
    movl %esi, %eax
.Lassoc_find_equals:
    cmpl %edx, %eax
    jae .Lassoc_finish_key
    cmpb $61, (%eax)
    je .Lassoc_assignment
    incl %eax
    jmp .Lassoc_find_equals
.Lassoc_assignment:
    pushl %eax
    leal 1(%eax), %esi
    call .Lassoc_trim
    movl %esi, ASSOC_VALUE(%ebp)
    movl %ecx, ASSOC_VALUE_LENGTH(%ebp)
    popl %eax
.Lassoc_finish_key:
    movl ASSOC_KEY(%ebp), %esi
    movl %eax, %edx
    call .Lassoc_trim
    movl %ecx, ASSOC_KEY_LENGTH(%ebp)
    cmpl $ASSOC_EXTENSIONS, %ebx
    jne .Lassoc_validate_key
    cmpl $2, %ecx
    jb .Lassoc_bad_syntax
    cmpb $46, (%esi)
    jne .Lassoc_bad_syntax
    leal 1(%esi), %edi
.Lassoc_extension_byte:
    cmpl %edx, %edi
    jae .Lassoc_validate_key
    cmpb $46, (%edi)
    je .Lassoc_bad_syntax
    incl %edi
    jmp .Lassoc_extension_byte
.Lassoc_validate_key:
    call .Lassoc_valid_name
    testl %eax, %eax
    jz .Lassoc_bad_syntax
    call .Lassoc_lookup
    cmpl $0, ASSOC_VALUE(%ebp)
    je .Lassoc_query
    cmpl $0, ASSOC_VALUE_LENGTH(%ebp)
    je .Lassoc_unset
    testl %eax, %eax
    cmovzl %edx, %eax
    testl %eax, %eax
    jz .Lassoc_full
    movl %eax, ASSOC_MATCH(%ebp)
    movl ASSOC_VALUE(%ebp), %esi
    movl ASSOC_VALUE_LENGTH(%ebp), %ecx
    cmpl $ASSOC_EXTENSIONS, %ebx
    jne .Lassoc_validate_template
    call .Lassoc_valid_name
    testl %eax, %eax
    jz .Lassoc_bad_syntax
    jmp .Lassoc_store
.Lassoc_validate_template:
    cmpl $ASSOC_COMMAND_MAX, %ecx
    ja .Lassoc_too_long
    movl %esi, %edi
    leal (%esi,%ecx), %edx
.Lassoc_template_byte:
    cmpl %edx, %edi
    jae .Lassoc_store
    movb (%edi), %al
    cmpb $9, %al
    je .Lassoc_template_next
    cmpb $32, %al
    jb .Lassoc_bad_syntax
    cmpb $127, %al
    je .Lassoc_bad_syntax
.Lassoc_template_next:
    incl %edi
    jmp .Lassoc_template_byte
.Lassoc_store:
    movl ASSOC_MATCH(%ebp), %ebx
    movl %ecx, 4(%ebx)
    leal ASSOC_ENTRY_VALUE(%ebx), %edi
    cld
    rep movsb
    movl ASSOC_KEY(%ebp), %esi
    movl ASSOC_KEY_LENGTH(%ebp), %ecx
    movl %ecx, (%ebx)
    leal ASSOC_ENTRY_KEY(%ebx), %edi
.Lassoc_copy_key_byte:
    lodsb
    cmpb $65, %al
    jb .Lassoc_copy_key
    cmpb $90, %al
    ja .Lassoc_copy_key
    orb $32, %al
.Lassoc_copy_key:
    stosb
    decl %ecx
    jnz .Lassoc_copy_key_byte
    movb $0, (%edi)
    movl %ebx, %eax
    jmp .Lassoc_query
.Lassoc_unset:
    testl %eax, %eax
    jz .Lassoc_handled
    movl $0, (%eax)
    jmp .Lassoc_handled
.Lassoc_query:
    testl %eax, %eax
    jz .Lassoc_not_found
    call .Lassoc_print
    jmp .Lassoc_handled
.Lassoc_list:
    leal ASSOC_TABLE_BYTES(%ebx), %edi
.Lassoc_list_next:
    cmpl %edi, %ebx
    jae .Lassoc_handled
    cmpl $0, (%ebx)
    je .Lassoc_list_skip
    movl %ebx, %eax
    call .Lassoc_print
.Lassoc_list_skip:
    addl $ASSOC_ENTRY_BYTES, %ebx
    jmp .Lassoc_list_next

.Lassoc_start:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lassoc_start_usage
    assoc_word wait
    jz .Lassoc_start_usage
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lassoc_start_usage
    testl %ecx, %ecx
    jz .Lassoc_start_usage
    movl ASSOC_START_DEPTH, %eax
    cmpl $ASSOC_START_LIMIT, %eax
    jae .Lassoc_start_depth_error
    imull $ASSOC_START_BYTES, %eax
    leal ASSOC_START_FRAMES(%eax), %eax
    movl %eax, ASSOC_FRAME(%ebp)
    cmpl $4, %ecx
    jb .Lassoc_start_normal_file
    movl -4(%esi,%ecx), %eax
    orl $0x20202000, %eax
    cmpl $0x7461622e, %eax
    jne .Lassoc_start_normal_file

    # Forward the original batch invocation, letting normal PATH and argument
    # rules handle it. ESI points one byte after the opening quote if quoted.
    cmpb $34, -1(%esi)
    jne .Lassoc_start_batch_copy
    decl %esi
.Lassoc_start_batch_copy:
    movl CMD_END, %ecx
    subl %esi, %ecx
    movl ASSOC_FRAME(%ebp), %edi
    movl %ecx, ASSOC_START_COMMAND(%edi)
    addl $(ASSOC_START_COMMAND + 4), %edi
    cld
    rep movsb
    jmp .Lassoc_start_dispatch

.Lassoc_start_normal_file:
    pushl %esi
    pushl %ecx
    movl CMD_ARGS, %esi
    movl CMD_END, %edx
    call .Lassoc_trim
    movl %esi, ASSOC_ARGUMENTS(%ebp)
    movl %ecx, ASSOC_ARGUMENT_LENGTH(%ebp)
    popl %ecx
    popl %esi
    movl ASSOC_FRAME(%ebp), %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lassoc_start_missing_file
    pushl ASSOC_FRAME(%ebp)
    pushl $BOOT_TEXT
    call boot_fs_is_file
    addl $8, %esp
    testl %eax, %eax
    jz .Lassoc_start_missing_file

    movl ASSOC_FRAME(%ebp), %eax
    leal 4(%eax), %edx
    movl (%eax), %ecx
    leal (%edx,%ecx), %edi
    movl %edi, %esi
.Lassoc_start_extension:
    cmpl %edx, %esi
    jbe .Lassoc_start_no_type
    decl %esi
    cmpb $47, (%esi)
    je .Lassoc_start_no_type
    cmpb $46, (%esi)
    jne .Lassoc_start_extension
    movl %edi, %ecx
    subl %esi, %ecx
    movl $ASSOC_EXTENSIONS, %ebx
    call .Lassoc_lookup
    testl %eax, %eax
    jz .Lassoc_start_no_type
    leal ASSOC_ENTRY_VALUE(%eax), %esi
    movl 4(%eax), %ecx
    movl $ASSOC_TYPES, %ebx
    call .Lassoc_lookup
    testl %eax, %eax
    jz .Lassoc_start_no_command
    leal ASSOC_ENTRY_VALUE(%eax), %ebx
    movl 4(%eax), %ecx
    addl %ebx, %ecx
    movl %ecx, ASSOC_TEMPLATE_END(%ebp)
    movl $0, ASSOC_FLAGS(%ebp)       # Inside quote, inserted path.
    movl ASSOC_FRAME(%ebp), %edi
    addl $(ASSOC_START_COMMAND + 4), %edi
.Lassoc_start_expand:
    cmpl ASSOC_TEMPLATE_END(%ebp), %ebx
    jae .Lassoc_start_template_done
    movzbl (%ebx), %eax
    incl %ebx
    cmpb $34, %al
    jne .Lassoc_expand_percent
    xorl $1, ASSOC_FLAGS(%ebp)
    jmp .Lassoc_expand_byte
.Lassoc_expand_percent:
    cmpb $37, %al
    jne .Lassoc_expand_byte
    cmpl ASSOC_TEMPLATE_END(%ebp), %ebx
    jae .Lassoc_expand_byte
    movb (%ebx), %dl
    cmpb $37, %dl
    je .Lassoc_expand_literal_percent
    cmpb $49, %dl
    je .Lassoc_expand_path
    cmpb $76, %dl
    je .Lassoc_expand_path
    cmpb $108, %dl
    je .Lassoc_expand_path
    cmpb $42, %dl
    jne .Lassoc_expand_byte
    incl %ebx
    movl ASSOC_ARGUMENTS(%ebp), %esi
    movl ASSOC_ARGUMENT_LENGTH(%ebp), %ecx
    call .Lassoc_append_span
    jc .Lassoc_too_long
    jmp .Lassoc_start_expand
.Lassoc_expand_literal_percent:
    incl %ebx
.Lassoc_expand_byte:
    call .Lassoc_append_byte
    jc .Lassoc_too_long
    jmp .Lassoc_start_expand
.Lassoc_expand_path:
    incl %ebx
    orl $2, ASSOC_FLAGS(%ebp)
    call .Lassoc_append_path
    jc .Lassoc_too_long
    jmp .Lassoc_start_expand
.Lassoc_start_template_done:
    testl $1, ASSOC_FLAGS(%ebp)
    jnz .Lassoc_start_bad_template
    testl $2, ASSOC_FLAGS(%ebp)
    jnz .Lassoc_start_size
    movb $32, %al
    call .Lassoc_append_byte
    jc .Lassoc_too_long
    call .Lassoc_append_path
    jc .Lassoc_too_long
.Lassoc_start_size:
    movl ASSOC_FRAME(%ebp), %eax
    movl %edi, %ecx
    subl %eax, %ecx
    subl $(ASSOC_START_COMMAND + 4), %ecx
    movl %ecx, ASSOC_START_COMMAND(%eax)
.Lassoc_start_dispatch:
    incl ASSOC_START_DEPTH
    movl ASSOC_FRAME(%ebp), %eax
    addl $ASSOC_START_COMMAND, %eax
    call boot_terminal_execute_pipeline
    decl ASSOC_START_DEPTH
    jmp .Lassoc_handled

.Lassoc_bad_syntax:
    assoc_error syntax
    jmp .Lassoc_handled
.Lassoc_not_found:
    assoc_error not_found
    jmp .Lassoc_handled
.Lassoc_full:
    assoc_error full
    jmp .Lassoc_handled
.Lassoc_start_usage:
    assoc_error start_usage
    jmp .Lassoc_handled
.Lassoc_start_missing_file:
    assoc_error missing_file
    jmp .Lassoc_handled
.Lassoc_start_no_type:
    assoc_error no_type
    jmp .Lassoc_handled
.Lassoc_start_no_command:
    assoc_error no_command
    jmp .Lassoc_handled
.Lassoc_start_bad_template:
    assoc_error bad_template
    jmp .Lassoc_handled
.Lassoc_start_depth_error:
    assoc_error depth
    jmp .Lassoc_handled
.Lassoc_too_long:
    assoc_error too_long
.Lassoc_handled:
    movl $1, %eax
.Lassoc_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# ESI..EDX span, with leading and trailing spaces and tabs removed.
.Lassoc_trim:
    cmpl %edx, %esi
    jae .Lassoc_trim_size
    cmpb $32, (%esi)
    je .Lassoc_trim_forward
    cmpb $9, (%esi)
    jne .Lassoc_trim_tail
.Lassoc_trim_forward:
    incl %esi
    jmp .Lassoc_trim
.Lassoc_trim_tail:
    cmpl %esi, %edx
    jbe .Lassoc_trim_size
    cmpb $32, -1(%edx)
    je .Lassoc_trim_backward
    cmpb $9, -1(%edx)
    jne .Lassoc_trim_size
.Lassoc_trim_backward:
    decl %edx
    jmp .Lassoc_trim_tail
.Lassoc_trim_size:
    movl %edx, %ecx
    subl %esi, %ecx
    ret

.Lassoc_valid_name:
    testl %ecx, %ecx
    jz .Lassoc_invalid_name
    cmpl $ASSOC_KEY_MAX, %ecx
    ja .Lassoc_invalid_name
    movl %esi, %edi
    leal (%esi,%ecx), %edx
.Lassoc_name_byte:
    movzbl (%edi), %eax
    cmpb $46, %al
    je .Lassoc_name_next
    cmpb $45, %al
    je .Lassoc_name_next
    cmpb $95, %al
    je .Lassoc_name_next
    subl $48, %eax
    cmpl $9, %eax
    jbe .Lassoc_name_next
    movzbl (%edi), %eax
    orl $32, %eax
    subl $97, %eax
    cmpl $25, %eax
    ja .Lassoc_invalid_name
.Lassoc_name_next:
    incl %edi
    cmpl %edx, %edi
    jb .Lassoc_name_byte
    movl $1, %eax
    ret
.Lassoc_invalid_name:
    xorl %eax, %eax
    ret

# Search EBX table for ESI/ECX key. Return record in EAX, first free in EDX.
.Lassoc_lookup:
    pushl %ebx
    pushl %edi
    pushl $0
    movl %ebx, %edi
    addl $ASSOC_TABLE_BYTES, %ebx
.Lassoc_lookup_next:
    cmpl %ebx, %edi
    jae .Lassoc_lookup_missing
    cmpl $0, (%edi)
    jne .Lassoc_lookup_key
    cmpl $0, (%esp)
    jne .Lassoc_lookup_advance
    movl %edi, (%esp)
    jmp .Lassoc_lookup_advance
.Lassoc_lookup_key:
    cmpl (%edi), %ecx
    jne .Lassoc_lookup_advance
    addl $ASSOC_ENTRY_KEY, %edi
    call boot_terminal_word_equals
    subl $ASSOC_ENTRY_KEY, %edi
    testl %eax, %eax
    jnz .Lassoc_lookup_found
.Lassoc_lookup_advance:
    addl $ASSOC_ENTRY_BYTES, %edi
    jmp .Lassoc_lookup_next
.Lassoc_lookup_found:
    movl %edi, %eax
    jmp .Lassoc_lookup_return
.Lassoc_lookup_missing:
    xorl %eax, %eax
.Lassoc_lookup_return:
    popl %edx
    popl %edi
    popl %ebx
    ret

.Lassoc_print:
    pushl %ebx
    movl %eax, %ebx
    leal ASSOC_ENTRY_KEY(%ebx), %esi
    movl (%ebx), %ecx
    call boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lassoc_equals - multiboot_header)), %esi
    movl $1, %ecx
    call boot_terminal_write
    leal ASSOC_ENTRY_VALUE(%ebx), %esi
    movl 4(%ebx), %ecx
    call boot_terminal_write
    call boot_terminal_newline
    popl %ebx
    ret

.Lassoc_append_path:
    testl $1, ASSOC_FLAGS(%ebp)
    jnz .Lassoc_append_path_bytes
    movb $34, %al
    call .Lassoc_append_byte
    jc .Lassoc_append_return
.Lassoc_append_path_bytes:
    movl ASSOC_FRAME(%ebp), %eax
    leal 4(%eax), %esi
    movl (%eax), %ecx
    call .Lassoc_append_span
    jc .Lassoc_append_return
    testl $1, ASSOC_FLAGS(%ebp)
    jnz .Lassoc_append_return
    movb $34, %al
.Lassoc_append_byte:
    movl ASSOC_FRAME(%ebp), %edx
    addl $(ASSOC_START_COMMAND + 4 + FS_TEXT_MAX), %edx
    cmpl %edx, %edi
    jae .Lassoc_append_overflow
    cld
    stosb
    clc
.Lassoc_append_return:
    ret
.Lassoc_append_span:
    movl ASSOC_FRAME(%ebp), %edx
    addl $(ASSOC_START_COMMAND + 4 + FS_TEXT_MAX), %edx
    leal (%edi,%ecx), %eax
    cmpl %edx, %eax
    ja .Lassoc_append_overflow
    cld
    rep movsb
    clc
    ret
.Lassoc_append_overflow:
    stc
    ret

.Lassoc_word_assoc: .asciz "assoc"
.Lassoc_word_ftype: .asciz "ftype"
.Lassoc_word_start: .asciz "start"
.Lassoc_word_wait: .asciz "/wait"
.Lassoc_equals: .byte 61
.Lassoc_msg_syntax: .ascii "Use ASSOC [.ext[=type]] or FTYPE [type[=command]].\n"
.Lassoc_msg_syntax_end:
.Lassoc_msg_not_found: .ascii "Association or file type not found.\n"
.Lassoc_msg_not_found_end:
.Lassoc_msg_full: .ascii "Association or file type table is full.\n"
.Lassoc_msg_full_end:
.Lassoc_msg_start_usage: .ascii "Use START /WAIT guest-file [arguments].\n"
.Lassoc_msg_start_usage_end:
.Lassoc_msg_missing_file: .ascii "Guest file not found or unavailable.\n"
.Lassoc_msg_missing_file_end:
.Lassoc_msg_no_type: .ascii "No association exists for this guest file.\n"
.Lassoc_msg_no_type_end:
.Lassoc_msg_no_command: .ascii "No command is defined for this file type.\n"
.Lassoc_msg_no_command_end:
.Lassoc_msg_bad_template: .ascii "Unbalanced quotes in the file type command.\n"
.Lassoc_msg_bad_template_end:
.Lassoc_msg_depth: .ascii "START nesting limit reached.\n"
.Lassoc_msg_depth_end:
.Lassoc_msg_too_long: .ascii "File type command or expanded line is too long.\n"
.Lassoc_msg_too_long_end:

.balign 4
.Lassoc_extensions: .zero ASSOC_TABLE_BYTES
.Lassoc_types: .zero ASSOC_TABLE_BYTES
.Lassoc_start_depth: .long 0
.Lassoc_start_frames: .zero ASSOC_START_LIMIT * ASSOC_START_BYTES
