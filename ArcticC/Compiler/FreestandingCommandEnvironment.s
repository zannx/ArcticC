.section .text
.code32

.set ENV_NAME_MAX, 32
.set ENV_VALUE_MAX, 256
.set ENV_COUNT, 16
.set ENV_SCOPE_MAX, 8
.set ENV_NAME, 8
.set ENV_VALUE, ENV_NAME + ENV_NAME_MAX
.set ENV_ENTRY_SIZE, ENV_VALUE + ENV_VALUE_MAX
.set ENV_TABLE_SIZE, ENV_COUNT * ENV_ENTRY_SIZE
.set ENV_TABLE, BOOT_LOAD_ADDRESS + (.Lenv_table - multiboot_header)
.set ENV_SCOPES, BOOT_LOAD_ADDRESS + (.Lenv_scopes - multiboot_header)
.set ENV_SCOPE_OWNER, BOOT_LOAD_ADDRESS + (.Lenv_scope_owner - multiboot_header)
.set ENV_SCOPE_COUNT, BOOT_LOAD_ADDRESS + (.Lenv_scope_count - multiboot_header)

.macro env_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lenv_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro env_diagnostic name
    movl $(BOOT_LOAD_ADDRESS + (.Lenv_message_\name - multiboot_header)), %esi
    movl $(.Lenv_message_\name\()_end - .Lenv_message_\name), %ecx
    call boot_terminal_pipeline_diagnostic
.endm

.globl boot_terminal_execute
.globl boot_terminal_execute_environment
.globl boot_terminal_environment_read
.globl boot_terminal_environment_scan
.globl boot_terminal_environment_unwind

# Expand %NAME% once before parsing the interactive command. Each call owns
# its buffer on the stack, so a command can invoke a script or another command.
boot_terminal_execute:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $(4 + FS_TEXT_MAX), %esp
    testl %eax, %eax
    jz .Lenv_execute_ready
    movl (%eax), %ecx
    cmpl $FS_TEXT_MAX, %ecx
    ja .Lenv_execute_ready
    leal 4(%eax), %esi
    leal (%esi,%ecx), %ebx
    leal 4(%esp), %edi
    cld
.Lenv_execute_scan:
    cmpl %ebx, %esi
    jae .Lenv_execute_expanded
    movb (%esi), %al
    incl %esi
    cmpb $37, %al
    jne .Lenv_execute_append
    cmpl %ebx, %esi
    jae .Lenv_execute_append
    cmpb $37, (%esi)
    je .Lenv_execute_pair
    movl %ebx, %edx
    call boot_terminal_environment_scan
    testl %eax, %eax
    jz .Lenv_execute_literal_percent
    leal (%edi,%ecx), %edx
    addl $12, %edx
    cmpl %ebp, %edx
    ja .Lenv_execute_overflow
    rep movsb
    movl %eax, %esi
    jmp .Lenv_execute_scan
.Lenv_execute_literal_percent:
    movb $37, %al
.Lenv_execute_append:
    leal -12(%ebp), %edx
    cmpl %edx, %edi
    jae .Lenv_execute_overflow
    stosb
    jmp .Lenv_execute_scan
.Lenv_execute_pair:
    leal -13(%ebp), %edx
    cmpl %edx, %edi
    jae .Lenv_execute_overflow
    movw $0x2525, %ax
    stosw
    incl %esi
    jmp .Lenv_execute_scan
.Lenv_execute_expanded:
    movl %esp, %eax
    subl %eax, %edi
    subl $4, %edi
    movl %edi, (%eax)
.Lenv_execute_ready:
    call boot_terminal_execute_pipeline
.ifdef ARCTICC_BOOT_INVOCATION
    call boot_terminal_invocation_complete
.endif
    jmp .Lenv_execute_return
.Lenv_execute_overflow:
    env_diagnostic expansion
    xorl %eax, %eax
.Lenv_execute_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Input ESI points just after '%', EDX is the exclusive end. On a valid
# %NAME% return the raw cursor in EAX and the replacement in ESI/ECX. An
# undefined name expands to empty. An invalid expression leaves ESI intact.
boot_terminal_environment_scan:
    pushl %ebx
    pushl %edi
    movl %esi, %edi
    movl %edx, %ebx
    xorl %ecx, %ecx
.Lenv_scan_next:
    cmpl %ebx, %edi
    je .Lenv_scan_invalid
    movzbl (%edi), %eax
    cmpb $37, %al
    je .Lenv_scan_end
    call .Lenv_name_byte
    testl %eax, %eax
    jz .Lenv_scan_invalid
    incl %ecx
    cmpl $ENV_NAME_MAX, %ecx
    ja .Lenv_scan_invalid
    incl %edi
    jmp .Lenv_scan_next
.Lenv_scan_end:
    testl %ecx, %ecx
    jz .Lenv_scan_invalid
    incl %edi
    call boot_terminal_environment_read
    testl %eax, %eax
    jnz .Lenv_scan_found
    xorl %ecx, %ecx
.Lenv_scan_found:
    movl %edi, %eax
    jmp .Lenv_scan_return
.Lenv_scan_invalid:
    xorl %eax, %eax
.Lenv_scan_return:
    popl %edi
    popl %ebx
    ret

# Input ESI/ECX names a variable. On success EAX=1 and ESI/ECX is its value.
boot_terminal_environment_read:
    testl %ecx, %ecx
    jz .Lenv_read_absent
    call .Lenv_lookup
    testl %eax, %eax
    jz .Lenv_read_done
    leal ENV_VALUE(%eax), %esi
    movl 4(%eax), %ecx
    movl $1, %eax
.Lenv_read_done:
    ret
.Lenv_read_absent:
    xorl %eax, %eax
    ret

# Environment commands share the dispatch ABI with the other shell modules.
boot_terminal_execute_environment:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $12, %esp
    movl %eax, %ebx
    env_word set
    jnz .Lenv_set
    env_word setlocal
    jnz .Lenv_setlocal
    env_word endlocal
    jnz .Lenv_endlocal
    xorl %eax, %eax
    jmp .Lenv_command_return

.Lenv_set:
    call .Lenv_tail
    testl %ecx, %ecx
    jz .Lenv_list
    cmpb $34, (%esi)
    jne .Lenv_parse_assignment
    cmpl $2, %ecx
    jb .Lenv_usage
    cmpb $34, -1(%esi,%ecx)
    jne .Lenv_usage
    incl %esi
    subl $2, %ecx
    jz .Lenv_usage
.Lenv_parse_assignment:
    xorl %edx, %edx
.Lenv_set_find_equal:
    cmpl %ecx, %edx
    je .Lenv_set_name
    movzbl (%esi,%edx), %eax
    cmpb $61, %al
    je .Lenv_set_name
    pushl %ecx
    movl %edx, %ecx
    call .Lenv_name_byte
    popl %ecx
    testl %eax, %eax
    jz .Lenv_usage
    incl %edx
    jmp .Lenv_set_find_equal
.Lenv_set_name:
    testl %edx, %edx
    jz .Lenv_usage
    cmpl $ENV_NAME_MAX, %edx
    ja .Lenv_usage
    cmpl %ecx, %edx
    je .Lenv_list
    leal 1(%esi,%edx), %eax
    movl %eax, -16(%ebp)
    subl %edx, %ecx
    decl %ecx
    cmpl $ENV_VALUE_MAX, %ecx
    ja .Lenv_value_error
    movl %ecx, -20(%ebp)
    movl %edx, %ecx
    movl %ecx, -24(%ebp)
    call .Lenv_lookup
    testl %eax, %eax
    jnz .Lenv_store
    cmpl $0, -20(%ebp)
    je .Lenv_handled
    movl $ENV_TABLE, %eax
.Lenv_find_free:
    cmpl $0, (%eax)
    je .Lenv_store
    addl $ENV_ENTRY_SIZE, %eax
    cmpl $(ENV_TABLE + ENV_TABLE_SIZE), %eax
    jb .Lenv_find_free
    env_diagnostic full
    jmp .Lenv_handled
.Lenv_store:
    movl -20(%ebp), %edx
    movl %edx, 4(%eax)
    testl %edx, %edx
    jz .Lenv_delete
    movl -24(%ebp), %ecx
    movl %ecx, (%eax)
    leal ENV_NAME(%eax), %edi
    cld
    rep movsb
    movl -16(%ebp), %esi
    movl %edx, %ecx
    leal ENV_VALUE(%eax), %edi
    rep movsb
    jmp .Lenv_handled
.Lenv_delete:
    movl $0, (%eax)
    jmp .Lenv_handled

.Lenv_list:
    movl %esi, -16(%ebp)
    movl %ecx, -20(%ebp)
    movl $0, -24(%ebp)
    movl $ENV_TABLE, %ebx
.Lenv_list_entry:
    cmpl $0, (%ebx)
    je .Lenv_list_next
    movl %ebx, %edi
    movl -16(%ebp), %esi
    movl -20(%ebp), %ecx
    call .Lenv_prefix
    testl %eax, %eax
    jz .Lenv_list_next
    movl $1, -24(%ebp)
    leal ENV_NAME(%ebx), %esi
    movl (%ebx), %ecx
    call boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lenv_equal - multiboot_header)), %esi
    movl $1, %ecx
    call boot_terminal_write
    leal ENV_VALUE(%ebx), %esi
    movl 4(%ebx), %ecx
    call boot_terminal_write
    call boot_terminal_newline
.Lenv_list_next:
    addl $ENV_ENTRY_SIZE, %ebx
    cmpl $(ENV_TABLE + ENV_TABLE_SIZE), %ebx
    jb .Lenv_list_entry
    cmpl $0, -24(%ebp)
    jne .Lenv_handled
    cmpl $0, -20(%ebp)
    je .Lenv_handled
    env_diagnostic undefined
    jmp .Lenv_handled

.Lenv_setlocal:
    call .Lenv_tail
    testl %ecx, %ecx
    jnz .Lenv_usage
    movl BATCH_DEPTH, %edx
    testl %edx, %edx
    jz .Lenv_handled
    movl ENV_SCOPE_COUNT, %eax
    cmpl $ENV_SCOPE_MAX, %eax
    jae .Lenv_scope_full
    movl %edx, ENV_SCOPE_OWNER(,%eax,4)
    incl ENV_SCOPE_COUNT
    imull $ENV_TABLE_SIZE, %eax, %edi
    addl $ENV_SCOPES, %edi
    movl $ENV_TABLE, %esi
    movl $(ENV_TABLE_SIZE / 4), %ecx
    cld
    rep movsl
    jmp .Lenv_handled
.Lenv_endlocal:
    call .Lenv_tail
    testl %ecx, %ecx
    jnz .Lenv_usage
    call .Lenv_unwind_one
    jmp .Lenv_handled
.Lenv_scope_full:
    env_diagnostic scope
    jmp .Lenv_handled
.Lenv_value_error:
    env_diagnostic value
    jmp .Lenv_handled
.Lenv_usage:
    env_diagnostic usage
.Lenv_handled:
    movl $1, %eax
.Lenv_command_return:
    leal -12(%ebp), %esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Recover the original unparsed command tail, keeping spaces inside values.
.Lenv_tail:
    leal 4(%ebx), %edx
    addl (%ebx), %edx
    addl %ecx, %esi
    cmpl %edx, %esi
    je .Lenv_tail_end
    cmpb $34, (%esi)
    jne .Lenv_tail_skip
    incl %esi
.Lenv_tail_skip:
    cmpl %edx, %esi
    je .Lenv_tail_end
    cmpb $32, (%esi)
    je .Lenv_tail_step
    cmpb $9, (%esi)
    jne .Lenv_tail_end
.Lenv_tail_step:
    incl %esi
    jmp .Lenv_tail_skip
.Lenv_tail_end:
    movl %edx, %ecx
    subl %esi, %ecx
    ret

# Restore only scopes owned by the current script. Called before decreasing
# batch depth, including on an implicit EOF or an early EXIT /B.
boot_terminal_environment_unwind:
    call .Lenv_unwind_one
    testl %eax, %eax
    jnz boot_terminal_environment_unwind
    ret
.Lenv_unwind_one:
    movl ENV_SCOPE_COUNT, %eax
.ifdef ARCTICC_BOOT_INVOCATION
    cmpl INVOCATION_SCOPE_FLOOR, %eax
    jbe .Lenv_no_current_scope
.endif
    testl %eax, %eax
    jz .Lenv_no_current_scope
    decl %eax
    movl BATCH_DEPTH, %edx
    cmpl %edx, ENV_SCOPE_OWNER(,%eax,4)
    jne .Lenv_no_current_scope
    movl %eax, ENV_SCOPE_COUNT
    pushl %esi
    pushl %edi
    imull $ENV_TABLE_SIZE, %eax, %esi
    addl $ENV_SCOPES, %esi
    movl $ENV_TABLE, %edi
    movl $(ENV_TABLE_SIZE / 4), %ecx
    cld
    rep movsl
    popl %edi
    popl %esi
    movl $1, %eax
    ret
.Lenv_no_current_scope:
    xorl %eax, %eax
    ret

# ESI/ECX are a validated name view. Preserve both while locating a record.
.Lenv_lookup:
    pushl %edi
    movl $ENV_TABLE, %edi
.Lenv_lookup_entry:
    cmpl (%edi), %ecx
    jne .Lenv_lookup_next
    call .Lenv_prefix
    testl %eax, %eax
    jnz .Lenv_lookup_found
.Lenv_lookup_next:
    addl $ENV_ENTRY_SIZE, %edi
    cmpl $(ENV_TABLE + ENV_TABLE_SIZE), %edi
    jb .Lenv_lookup_entry
    xorl %eax, %eax
    jmp .Lenv_lookup_done
.Lenv_lookup_found:
    movl %edi, %eax
.Lenv_lookup_done:
    popl %edi
    ret

.Lenv_prefix:
    cmpl (%edi), %ecx
    ja .Lenv_prefix_no
    pushl %ebx
    pushl %edx
    xorl %edx, %edx
.Lenv_prefix_byte:
    cmpl %ecx, %edx
    je .Lenv_prefix_yes
    movb (%esi,%edx), %al
    movb ENV_NAME(%edi,%edx), %bl
    orb $32, %al
    orb $32, %bl
    cmpb %al, %bl
    jne .Lenv_prefix_fail
    incl %edx
    jmp .Lenv_prefix_byte
.Lenv_prefix_yes:
    movl $1, %eax
    jmp .Lenv_prefix_restore
.Lenv_prefix_fail:
    xorl %eax, %eax
.Lenv_prefix_restore:
    popl %edx
    popl %ebx
    ret
.Lenv_prefix_no:
    xorl %eax, %eax
    ret

# AL is one candidate name byte and ECX is its offset within the name.
.Lenv_name_byte:
    cmpb $95, %al
    je .Lenv_name_valid
    cmpb $48, %al
    jb .Lenv_name_letter
    cmpb $57, %al
    ja .Lenv_name_letter
    testl %ecx, %ecx
    jnz .Lenv_name_valid
    jmp .Lenv_name_invalid
.Lenv_name_letter:
    orb $32, %al
    cmpb $97, %al
    jb .Lenv_name_invalid
    cmpb $122, %al
    ja .Lenv_name_invalid
.Lenv_name_valid:
    movl $1, %eax
    ret
.Lenv_name_invalid:
    xorl %eax, %eax
    ret

.Lenv_word_set: .asciz "set"
.Lenv_word_setlocal: .asciz "setlocal"
.Lenv_word_endlocal: .asciz "endlocal"
.Lenv_equal: .byte 61
.Lenv_message_expansion: .ascii "Expanded command exceeds the terminal line limit.\n"
.Lenv_message_expansion_end:
.Lenv_message_usage: .ascii "Use SET [name[=value]], SETLOCAL, or ENDLOCAL.\n"
.Lenv_message_usage_end:
.Lenv_message_undefined: .ascii "Environment variable prefix not found.\n"
.Lenv_message_undefined_end:
.Lenv_message_full: .ascii "The terminal environment is full.\n"
.Lenv_message_full_end:
.Lenv_message_scope: .ascii "SETLOCAL nesting limit reached.\n"
.Lenv_message_scope_end:
.Lenv_message_value: .ascii "An environment value can have at most 256 bytes.\n"
.Lenv_message_value_end:

.balign 4
.Lenv_scope_count: .long 0
.Lenv_scope_owner: .zero ENV_SCOPE_MAX * 4
.Lenv_table: .zero ENV_TABLE_SIZE
.Lenv_scopes: .zero ENV_SCOPE_MAX * ENV_TABLE_SIZE
