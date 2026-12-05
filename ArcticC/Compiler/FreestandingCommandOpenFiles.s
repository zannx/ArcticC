.section .text
.code32

.set OPEN_DOCUMENT_TABLE, BOOT_LOAD_ADDRESS + (boot_guest_open_documents - multiboot_header)
.set OPEN_DOCUMENT_LENGTH, boot_gui_edit_input - boot_gui_edit_focused
.set OPEN_DOCUMENT_ACTIVE, BOOT_LOAD_ADDRESS + (boot_gui_edit_context - multiboot_header)
.set OPEN_DOCUMENT_EDITOR, BOOT_LOAD_ADDRESS + (boot_gui_edit_focused - multiboot_header)

.macro openfiles_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lopenfiles_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
.endm

.macro openfiles_message name, routine=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lopenfiles_\name - multiboot_header)), %esi
    movl $(.Lopenfiles_\name\()_end - .Lopenfiles_\name), %ecx
    call \routine
.endm

.globl boot_terminal_execute_openfiles
boot_terminal_execute_openfiles:
    pushl %edi
    openfiles_word command
    jz .Lopenfiles_unknown
    pushl %esi
    pushl %ebx
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lopenfiles_list
    js .Lopenfiles_bad_arguments
    openfiles_word query
    jz .Lopenfiles_bad_arguments
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lopenfiles_bad_arguments
.Lopenfiles_list:
    movl $OPEN_DOCUMENT_TABLE, %ebx
    xorl %edi, %edi
.Lopenfiles_entry:
    movl (%ebx), %eax
    testl %eax, %eax
    jz .Lopenfiles_report_empty
    movl 4(%ebx), %edx
    testl %edx, (%eax)
    jz .Lopenfiles_next
    movl 8(%ebx), %eax
    cmpl OPEN_DOCUMENT_ACTIVE, %eax
    jne .Lopenfiles_get_path
    movl $OPEN_DOCUMENT_EDITOR, %eax
.Lopenfiles_get_path:
    movl OPEN_DOCUMENT_LENGTH(%eax), %ecx
    testl %ecx, %ecx
    jz .Lopenfiles_next              # Untitled tabs have no associated file.
    cmpl $FS_PATH_MAX, %ecx
    ja .Lopenfiles_next
    leal OPEN_DOCUMENT_LENGTH + 4(%eax), %esi
    call boot_terminal_write
    call boot_terminal_newline
    movl $1, %edi
.Lopenfiles_next:
    addl $12, %ebx
    jmp .Lopenfiles_entry
.Lopenfiles_report_empty:
    testl %edi, %edi
    jnz .Lopenfiles_handled
    openfiles_message empty
    jmp .Lopenfiles_handled
.Lopenfiles_bad_arguments:
    openfiles_message invalid, boot_terminal_pipeline_diagnostic
.Lopenfiles_handled:
    movl $1, %eax
    popl %ebx
    popl %esi
    popl %edi
    ret
.Lopenfiles_unknown:
    xorl %eax, %eax
    popl %edi
    ret

.Lopenfiles_word_command: .asciz "openfiles"
.Lopenfiles_word_query: .asciz "/query"
.Lopenfiles_empty: .ascii "No guest documents are currently open.\n"
.Lopenfiles_empty_end:
.Lopenfiles_invalid: .ascii "Use OPENFILES /QUERY to list open guest documents.\n"
.Lopenfiles_invalid_end:
