.section .text
.code32

.set PRESENT_PROMPT_LENGTH, BOOT_LOAD_ADDRESS + (.Lpresentation_prompt_length - multiboot_header)
.set PRESENT_PROMPT_TEXT, BOOT_LOAD_ADDRESS + (.Lpresentation_prompt_text - multiboot_header)
.set PRESENT_PALETTE, BOOT_LOAD_ADDRESS + (.Lpresentation_palette - multiboot_header)
.set PRESENT_PROMPT_CODES, BOOT_LOAD_ADDRESS + (.Lpresentation_prompt_codes - multiboot_header)

.globl boot_terminal_execute_presentation
.globl boot_terminal_write_custom_prompt

.macro presentation_word name
    movl $(BOOT_LOAD_ADDRESS + (.Lpresentation_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lpresentation_\name
.endm

.macro presentation_write name, destination=boot_terminal_write
    movl $(BOOT_LOAD_ADDRESS + (.Lpresentation_text_\name - multiboot_header)), %esi
    movl $(.Lpresentation_text_\name\()_end - .Lpresentation_text_\name), %ecx
    call \destination
.endm

# ESI and ECX identify the command. Return one when handled or zero when absent.
boot_terminal_execute_presentation:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    presentation_word color
    presentation_word prompt
    presentation_word title
    presentation_word pause
    presentation_word doskey
    presentation_word chcp
    presentation_word mode
    xorl %eax, %eax
    jmp .Lpresentation_return

.Lpresentation_color:
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lpresentation_pipe_control
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lpresentation_invalid
    jz .Lpresentation_color_reset
    cmpl $1, %ecx
    jb .Lpresentation_invalid
    cmpl $2, %ecx
    ja .Lpresentation_invalid
    movzbl (%esi), %eax
    call .Lpresentation_hex_digit
    testl %eax, %eax
    js .Lpresentation_invalid
    movl PRESENT_PALETTE(,%eax,4), %ebx
    movl $TERM_BACKGROUND, %ebp
    cmpl $1, %ecx
    je .Lpresentation_color_apply
    movl %ebx, %ebp
    movzbl 1(%esi), %eax
    call .Lpresentation_hex_digit
    testl %eax, %eax
    js .Lpresentation_invalid
    movl PRESENT_PALETTE(,%eax,4), %ebx
.Lpresentation_color_apply:
    call .Lcmd_no_arguments
    jnz .Lpresentation_invalid
    cmpl %ebp, %ebx
    je .Lpresentation_same_color
    movl %ebx, %eax
    movl %ebp, %edx
    call boot_terminal_set_colors
    jmp .Lpresentation_handled
.Lpresentation_color_reset:
    call boot_terminal_reset_colors
    jmp .Lpresentation_handled

# EAX is one ASCII byte. Return a hex digit or -1 without changing ESI/ECX.
.Lpresentation_hex_digit:
    cmpb $'0', %al
    jb .Lpresentation_hex_invalid
    cmpb $'9', %al
    jbe .Lpresentation_hex_decimal
    orb $32, %al
    cmpb $'a', %al
    jb .Lpresentation_hex_invalid
    cmpb $'f', %al
    ja .Lpresentation_hex_invalid
    subl $('a' - 10), %eax
    ret
.Lpresentation_hex_decimal:
    subl $'0', %eax
    ret
.Lpresentation_hex_invalid:
    movl $-1, %eax
    ret

.Lpresentation_prompt:
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lpresentation_pipe_control
    call .Lpresentation_read_text
    testl %eax, %eax
    jz .Lpresentation_invalid
    movl %ecx, PRESENT_PROMPT_LENGTH
    movl $PRESENT_PROMPT_TEXT, %edi
    cld
    rep movsb
    jmp .Lpresentation_handled

.Lpresentation_title:
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lpresentation_pipe_control
    call .Lpresentation_read_text
    testl %eax, %eax
    jz .Lpresentation_invalid
    call boot_terminal_set_title
    jmp .Lpresentation_handled

# TITLE and PROMPT accept the whole remainder, with optional outer quotes.
.Lpresentation_read_text:
    call .Lcmd_skip_spaces
    movl %eax, %esi
    movl %edx, %ecx
    subl %eax, %ecx
    jz .Lpresentation_text_valid
    cmpb $34, (%esi)
    jne .Lpresentation_text_valid
    cmpl $2, %ecx
    jb .Lpresentation_text_bad_quotes
    cmpb $34, -1(%esi,%ecx)
    jne .Lpresentation_text_bad_quotes
    incl %esi
    subl $2, %ecx
.Lpresentation_text_valid:
    movl $1, %eax
    ret
.Lpresentation_text_bad_quotes:
    xorl %eax, %eax
    ret

# Called during prompt capture. Custom prompt text is expanded at each
# command boundary so $P follows the current guest working directory.
boot_terminal_write_custom_prompt:
    movl PRESENT_PROMPT_LENGTH, %eax
    testl %eax, %eax
    jz .Lpresentation_prompt_default
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $PRESENT_PROMPT_TEXT, %ebx
    leal (%ebx,%eax), %edi
.Lpresentation_prompt_next:
    cmpl %edi, %ebx
    jae .Lpresentation_prompt_done
    cmpb $'$', (%ebx)
    je .Lpresentation_prompt_escape
    movl %ebx, %esi
.Lpresentation_prompt_plain:
    incl %ebx
    cmpl %edi, %ebx
    jae .Lpresentation_prompt_write_plain
    cmpb $'$', (%ebx)
    jne .Lpresentation_prompt_plain
.Lpresentation_prompt_write_plain:
    movl %ebx, %ecx
    subl %esi, %ecx
    call boot_terminal_write
    jmp .Lpresentation_prompt_next

.Lpresentation_prompt_escape:
    leal 1(%ebx), %eax
    cmpl %edi, %eax
    jae .Lpresentation_prompt_literal_dollar
    movzbl (%eax), %edx
    cmpb $'$', %dl
    je .Lpresentation_prompt_code
    andb $0xdf, %dl
    cmpb $'P', %dl
    je .Lpresentation_prompt_path
.Lpresentation_prompt_code:
    movl $PRESENT_PROMPT_CODES, %eax
.Lpresentation_prompt_lookup:
    cmpb $0, (%eax)
    je .Lpresentation_prompt_literal_dollar
    cmpb %dl, (%eax)
    je .Lpresentation_prompt_substitute
    addl $2, %eax
    jmp .Lpresentation_prompt_lookup
.Lpresentation_prompt_path:
    addl $2, %ebx
    call .Lcmd_format_cwd
    call boot_terminal_write
    jmp .Lpresentation_prompt_next
.Lpresentation_prompt_literal_dollar:
    movl %ebx, %esi
    incl %ebx
    jmp .Lpresentation_prompt_write_byte
.Lpresentation_prompt_substitute:
    leal 1(%eax), %esi
    addl $2, %ebx
.Lpresentation_prompt_write_byte:
    movl $1, %ecx
    call boot_terminal_write
    jmp .Lpresentation_prompt_next
.Lpresentation_prompt_done:
    movl $1, %eax
    popl %edi
    popl %esi
    popl %ebx
.Lpresentation_prompt_default:
    ret

.Lpresentation_pause:
    call .Lcmd_no_arguments
    jnz .Lpresentation_invalid
.ifdef ARCTICC_BOOT_JOBS
    cmpl $0, BATCH_JOB_ACTIVE
    jne .Lpresentation_job_control
.endif
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lpresentation_pipe_control
    presentation_write pause
    call boot_terminal_wait_key
    testl %eax, %eax
    jnz .Lpresentation_handled
    presentation_write timeout, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled

.Lpresentation_doskey:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lpresentation_doskey_usage
    movl $(BOOT_LOAD_ADDRESS + (.Lpresentation_switch_history - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lpresentation_doskey_usage
    call .Lcmd_no_arguments
    jnz .Lpresentation_doskey_usage
    call boot_terminal_write_history
    jmp .Lpresentation_handled

.Lpresentation_chcp:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lpresentation_chcp_report
    js .Lpresentation_invalid
    movl $(BOOT_LOAD_ADDRESS + (.Lpresentation_code_page - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lpresentation_chcp_unavailable
    call .Lcmd_no_arguments
    jnz .Lpresentation_invalid
.Lpresentation_chcp_report:
    presentation_write code_page
    jmp .Lpresentation_handled

.Lpresentation_mode:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lpresentation_mode_report
    js .Lpresentation_invalid
    movl $(BOOT_LOAD_ADDRESS + (.Lpresentation_mode_con - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lpresentation_mode_usage
    call .Lcmd_no_arguments
    jnz .Lpresentation_mode_usage
.Lpresentation_mode_report:
    call boot_terminal_get_mode
    movl %eax, %ebx
    movl %edx, %ebp
    presentation_write mode_columns
    movl %ebx, %eax
    call .Lpresentation_write_number
    call boot_terminal_newline
    presentation_write mode_rows
    movl %ebp, %eax
    call .Lpresentation_write_number
    call boot_terminal_newline
    jmp .Lpresentation_handled

# Write the nonnegative EAX value as decimal using only a small stack buffer.
.Lpresentation_write_number:
    pushl %esi
    pushl %edi
    subl $12, %esp
    leal 12(%esp), %edi
    movl $10, %ecx
.Lpresentation_number_digit:
    xorl %edx, %edx
    divl %ecx
    addb $'0', %dl
    decl %edi
    movb %dl, (%edi)
    testl %eax, %eax
    jnz .Lpresentation_number_digit
    movl %edi, %esi
    leal 12(%esp), %ecx
    subl %edi, %ecx
    call boot_terminal_write
    addl $12, %esp
    popl %edi
    popl %esi
    ret

.Lpresentation_invalid:
    presentation_write invalid, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled
.Lpresentation_same_color:
    presentation_write same_color, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled
.Lpresentation_pipe_control:
    presentation_write pipe_control, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled
.Lpresentation_job_control:
    presentation_write job_control, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled
.Lpresentation_doskey_usage:
    presentation_write doskey_usage, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled
.Lpresentation_chcp_unavailable:
    presentation_write chcp_unavailable, boot_terminal_pipeline_diagnostic
    jmp .Lpresentation_handled
.Lpresentation_mode_usage:
    presentation_write mode_usage, boot_terminal_pipeline_diagnostic
.Lpresentation_handled:
    movl $1, %eax
.Lpresentation_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Lpresentation_word_color: .asciz "color"
.Lpresentation_word_prompt: .asciz "prompt"
.Lpresentation_word_title: .asciz "title"
.Lpresentation_word_pause: .asciz "pause"
.Lpresentation_word_doskey: .asciz "doskey"
.Lpresentation_word_chcp: .asciz "chcp"
.Lpresentation_word_mode: .asciz "mode"
.Lpresentation_switch_history: .asciz "/history"
.Lpresentation_code_page: .asciz "65001"
.Lpresentation_mode_con: .asciz "con"
.Lpresentation_prompt_codes:
    .ascii "G>L<S B|Q=NC$$"
    .byte 0
.Lpresentation_text_pause: .ascii "Press any key to continue . . .\n"
.Lpresentation_text_pause_end:
.Lpresentation_text_timeout: .ascii "No key was pressed. Continuing.\n"
.Lpresentation_text_timeout_end:
.Lpresentation_text_code_page: .ascii "Active code page: 65001\n"
.Lpresentation_text_code_page_end:
.Lpresentation_text_mode_columns: .ascii "Status for device CON:\nColumns: "
.Lpresentation_text_mode_columns_end:
.Lpresentation_text_mode_rows: .ascii "Rows: "
.Lpresentation_text_mode_rows_end:
.Lpresentation_text_invalid: .ascii "Invalid parameter.\n"
.Lpresentation_text_invalid_end:
.Lpresentation_text_same_color: .ascii "Foreground and background colors must differ.\n"
.Lpresentation_text_same_color_end:
.Lpresentation_text_pipe_control: .ascii "Interactive console commands cannot run in a pipeline.\n"
.Lpresentation_text_pipe_control_end:
.Lpresentation_text_job_control: .ascii "PAUSE needs an interactive console. It cannot run as a scheduled job.\n"
.Lpresentation_text_job_control_end:
.Lpresentation_text_doskey_usage: .ascii "Use DOSKEY /HISTORY to show recent commands.\n"
.Lpresentation_text_doskey_usage_end:
.Lpresentation_text_chcp_unavailable: .ascii "Only UTF-8 code page 65001 is supported.\n"
.Lpresentation_text_chcp_unavailable_end:
.Lpresentation_text_mode_usage: .ascii "Use MODE CON to show the current console size.\n"
.Lpresentation_text_mode_usage_end:

.balign 4
.Lpresentation_palette:
    .long 0x000000, 0x0037da, 0x13a10e, 0x3a96dd, 0xc50f1f, 0x881798, 0xc19c00, 0xcccccc
    .long 0x767676, 0x3b78ff, 0x16c60c, 0x61d6d6, 0xe74856, 0xb4009e, 0xf9f1a5, 0xf2f2f2
.Lpresentation_prompt_length:
    .long 0
.Lpresentation_prompt_text:
    .zero CMD_LINE_MAX
