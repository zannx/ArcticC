.section .text
.code32

.set ACL_PATH, BOOT_LOAD_ADDRESS + (.Lacl_path - multiboot_header)

.macro acl_select name, handler
    movl $(BOOT_LOAD_ADDRESS + (.Lacl_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lacl_\handler
.endm

.macro acl_write name, writer=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lacl_message_\name - multiboot_header)), %esi
    movl $(.Lacl_message_\name\()_end - .Lacl_message_\name), %ecx
    call \writer
.endm

.globl boot_terminal_execute_acl

boot_terminal_execute_acl:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    acl_select icacls, icacls
    acl_select cacls, cacls
    xorl %eax, %eax
    jmp .Lacl_return

.Lacl_icacls:
    xorl %ebx, %ebx
    jmp .Lacl_parse_path
.Lacl_cacls:
    movl $1, %ebx
.Lacl_parse_path:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lacl_invalid
    movl $ACL_PATH, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lacl_invalid
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lacl_invalid
    jz .Lacl_query
    testl %ebx, %ebx
    jnz .Lacl_parse_cacls
    acl_select deny, deny
    acl_select remove, clear
    jmp .Lacl_invalid

.Lacl_deny:
    movl $(BOOT_LOAD_ADDRESS + (.Lacl_word_everyone_write - multiboot_header)), %edi
    movl $FS_ACL_DENY_WRITE, %ebp
    jmp .Lacl_expect_principal
.Lacl_clear:
    movl $(BOOT_LOAD_ADDRESS + (.Lacl_word_everyone - multiboot_header)), %edi
    xorl %ebp, %ebp
.Lacl_expect_principal:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lacl_invalid
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lacl_invalid
    jmp .Lacl_change

.Lacl_parse_cacls:
    movl $(BOOT_LOAD_ADDRESS + (.Lacl_word_edit - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lacl_invalid
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lacl_invalid
    movl $(BOOT_LOAD_ADDRESS + (.Lacl_word_replace - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lacl_invalid
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lacl_invalid
    acl_select everyone_read, cacls_read
    acl_select everyone_full, cacls_full
    jmp .Lacl_invalid
.Lacl_cacls_read:
    movl $FS_ACL_DENY_WRITE, %ebp
    jmp .Lacl_change
.Lacl_cacls_full:
    xorl %ebp, %ebp
.Lacl_change:
    call .Lcmd_no_arguments
    jnz .Lacl_invalid
    call .Lacl_open_file
    testl %eax, %eax
    jz .Lacl_file_error
    pushl %ebp
    pushl $BOOT_BOOL
    pushl $ACL_PATH
    pushl $BOOT_TEXT
    call boot_fs_set_acl
    addl $16, %esp
    testl %eax, %eax
    jz .Lacl_write_failed

.Lacl_query:
    call .Lacl_open_file
    testl %eax, %eax
    jz .Lacl_file_error
    movzbl FS_RECORD_ACL(%eax), %ebx
    movl ACL_PATH, %ecx
    movl $(ACL_PATH + 4), %esi
    call boot_terminal_write
    testl $FS_ACL_DENY_WRITE, %ebx
    jnz .Lacl_show_read
    acl_write full
    jmp .Lacl_handled
.Lacl_show_read:
    acl_write read
    jmp .Lacl_handled

# Return the positive record pointer, or zero with EDX=1 for unavailable.
.Lacl_open_file:
    call .Lfs_open
    testl %eax, %eax
    jz .Lacl_no_volume
    movl ACL_PATH, %ecx
    movl $(ACL_PATH + 4), %esi
    call .Lfs_find
    xorl %edx, %edx
    testl %eax, %eax
    jz .Lacl_open_done
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lacl_open_done
    xorl %eax, %eax
.Lacl_open_done:
    ret
.Lacl_no_volume:
    movl $1, %edx
    ret

.Lacl_file_error:
    testl %edx, %edx
    jnz .Lacl_unavailable
    acl_write missing, boot_terminal_pipeline_diagnostic
    jmp .Lacl_handled
.Lacl_unavailable:
    acl_write unavailable, boot_terminal_pipeline_diagnostic
    jmp .Lacl_handled
.Lacl_write_failed:
    acl_write write_failed, boot_terminal_pipeline_diagnostic
    jmp .Lacl_handled
.Lacl_invalid:
    acl_write invalid, boot_terminal_pipeline_diagnostic
.Lacl_handled:
    movl $1, %eax
.Lacl_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lacl_word_icacls: .asciz "icacls"
.Lacl_word_cacls: .asciz "cacls"
.Lacl_word_deny: .asciz "/deny"
.Lacl_word_remove: .asciz "/remove:d"
.Lacl_word_edit: .asciz "/e"
.Lacl_word_replace: .asciz "/p"
.Lacl_word_everyone: .asciz "everyone"
.Lacl_word_everyone_write: .asciz "everyone:w"
.Lacl_word_everyone_read: .asciz "everyone:r"
.Lacl_word_everyone_full: .asciz "everyone:f"
.Lacl_message_full: .ascii " Everyone:(F)\n"
.Lacl_message_full_end:
.Lacl_message_read: .ascii " Everyone:(R) (write, move and delete denied)\n"
.Lacl_message_read_end:
.Lacl_message_missing: .ascii "The ACL command requires an existing ArcticFS file.\n"
.Lacl_message_missing_end:
.Lacl_message_unavailable: .ascii "No valid ArcticFS guest volume was found.\n"
.Lacl_message_unavailable_end:
.Lacl_message_write_failed: .ascii "The guest drive could not update that ACL.\n"
.Lacl_message_write_failed_end:
.Lacl_message_invalid: .ascii "Invalid ICACLS or CACLS arguments. Type HELP for syntax.\n"
.Lacl_message_invalid_end:

.balign 4
.Lacl_path: .zero FS_PATH_MAX + 8
