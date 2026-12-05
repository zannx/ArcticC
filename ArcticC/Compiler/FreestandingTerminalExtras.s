.section .text
.code32

.globl boot_terminal_execute_extra

.macro terminal_extra_write start, end
    movl $(BOOT_LOAD_ADDRESS + (\start - multiboot_header)), %esi
    movl $(\end - \start), %ecx
    call boot_terminal_write
.endm

.macro terminal_extra_word word, destination
    movl $(BOOT_LOAD_ADDRESS + (\word - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz \destination
.endm

# ESI and ECX describe the command; the core owns its remaining argument cursor.
# Return one if this extension handled it, zero for an unknown command.
boot_terminal_execute_extra:
    pushl %ebx
    pushl %esi
    pushl %edi
    terminal_extra_word .Lterminal_extra_date_word, .Lterminal_extra_date
    terminal_extra_word .Lterminal_extra_time_word, .Lterminal_extra_time
    terminal_extra_word .Lterminal_extra_vol_word, .Lterminal_extra_vol
    terminal_extra_word .Lterminal_extra_rem_word, .Lterminal_extra_handled
    xorl %eax, %eax
    jmp .Lterminal_extra_done

.Lterminal_extra_date:
    call .Lterminal_extra_read_clock_switch
    testl %eax, %eax
    jz .Lterminal_extra_parameter
    call boot_rtc_read_datetime
    cmpl $-1, %edx
    je .Lterminal_extra_clock_unavailable
    movl %edx, %ebx
    terminal_extra_write .Lterminal_extra_date_prefix, .Lterminal_extra_date_prefix_end
    subl $10, %esp
    movl %esp, %edi
    movl %ebx, %eax
    shrl $24, %eax
    call .Lterminal_extra_two_digits
    movl %ebx, %eax
    shrl $16, %eax
    andl $255, %eax
    call .Lterminal_extra_two_digits
    movb $'-', (%edi)
    incl %edi
    movzbl %bh, %eax
    call .Lterminal_extra_two_digits
    movb $'-', (%edi)
    incl %edi
    movzbl %bl, %eax
    call .Lterminal_extra_two_digits
    movl %esp, %esi
    movl $10, %ecx
    call boot_terminal_write
    addl $10, %esp
    jmp .Lterminal_extra_newline

.Lterminal_extra_time:
    call .Lterminal_extra_read_clock_switch
    testl %eax, %eax
    jz .Lterminal_extra_parameter
    call boot_rtc_read_time
    cmpl $-1, %eax
    je .Lterminal_extra_clock_unavailable
    movl %eax, %ebx
    terminal_extra_write .Lterminal_extra_time_prefix, .Lterminal_extra_time_prefix_end
    subl $8, %esp
    movl %esp, %edi
    movl %ebx, %eax
    shrl $16, %eax
    call .Lterminal_extra_two_digits
    movb $':', (%edi)
    incl %edi
    movzbl %bh, %eax
    call .Lterminal_extra_two_digits
    movb $':', (%edi)
    incl %edi
    movzbl %bl, %eax
    call .Lterminal_extra_two_digits
    movl %esp, %esi
    movl $8, %ecx
    call boot_terminal_write
    addl $8, %esp
    jmp .Lterminal_extra_newline

.Lterminal_extra_vol:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lterminal_extra_volume_lookup
    js .Lterminal_extra_parameter
    movl $(BOOT_LOAD_ADDRESS + (.Lterminal_extra_c_drive - multiboot_header)), %edi
    call boot_terminal_word_equals
    movl %eax, %ebx
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lterminal_extra_parameter
    testl %ebx, %ebx
    jz .Lterminal_extra_unknown_drive
.Lterminal_extra_volume_lookup:
.ifdef ARCTICC_BOOT_VOLUMES
    call boot_terminal_volume_label
    testl %eax, %eax
    jz .Lterminal_extra_no_volume
    pushl %esi
    pushl %ecx
    terminal_extra_write .Lterminal_extra_volume_prefix, .Lterminal_extra_volume_prefix_end
    popl %ecx
    popl %esi
    call boot_terminal_write
.else
    call boot_fs_available
    testl %eax, %eax
    jz .Lterminal_extra_no_volume
    terminal_extra_write .Lterminal_extra_volume, .Lterminal_extra_volume_end
.endif
    jmp .Lterminal_extra_newline

.Lterminal_extra_unknown_drive:
    terminal_extra_write .Lterminal_extra_drive_error, .Lterminal_extra_drive_error_end
    jmp .Lterminal_extra_newline
.Lterminal_extra_no_volume:
    terminal_extra_write .Lterminal_extra_volume_error, .Lterminal_extra_volume_error_end
    jmp .Lterminal_extra_newline
.Lterminal_extra_clock_unavailable:
    terminal_extra_write .Lterminal_extra_rtc_error, .Lterminal_extra_rtc_error_end
    jmp .Lterminal_extra_newline
.Lterminal_extra_parameter:
    terminal_extra_write .Lterminal_extra_arg_error, .Lterminal_extra_arg_error_end
.Lterminal_extra_newline:
    call boot_terminal_newline
.Lterminal_extra_handled:
    movl $1, %eax
.Lterminal_extra_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

# Clock commands accept no argument or /T and never ask to change the RTC.
.Lterminal_extra_read_clock_switch:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lterminal_extra_clock_switch_ok
    js .Lterminal_extra_clock_switch_bad
    movl $(BOOT_LOAD_ADDRESS + (.Lterminal_extra_t_switch - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lterminal_extra_clock_switch_bad
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lterminal_extra_clock_switch_bad
.Lterminal_extra_clock_switch_ok:
    movl $1, %eax
    ret
.Lterminal_extra_clock_switch_bad:
    xorl %eax, %eax
    ret

# EAX is an RTC component in 0..99. Append two decimal digits to EDI.
.Lterminal_extra_two_digits:
    xorl %edx, %edx
    movl $10, %ecx
    divl %ecx
    addb $'0', %al
    addb $'0', %dl
    movb %al, (%edi)
    movb %dl, 1(%edi)
    addl $2, %edi
    ret

.Lterminal_extra_date_word: .asciz "date"
.Lterminal_extra_time_word: .asciz "time"
.Lterminal_extra_vol_word: .asciz "vol"
.Lterminal_extra_rem_word: .asciz "rem"
.Lterminal_extra_t_switch: .asciz "/t"
.Lterminal_extra_c_drive: .asciz "c:"
.Lterminal_extra_date_prefix: .ascii "Current date: "
.Lterminal_extra_date_prefix_end:
.Lterminal_extra_time_prefix: .ascii "Current time: "
.Lterminal_extra_time_prefix_end:
.Lterminal_extra_volume: .ascii "Volume in drive C is ArcticFS"
.Lterminal_extra_volume_end:
.Lterminal_extra_volume_prefix: .ascii "Volume in drive C is "
.Lterminal_extra_volume_prefix_end:
.Lterminal_extra_drive_error: .ascii "The system cannot find the drive specified."
.Lterminal_extra_drive_error_end:
.Lterminal_extra_volume_error: .ascii "The device is not ready."
.Lterminal_extra_volume_error_end:
.Lterminal_extra_rtc_error: .ascii "The guest clock is unavailable."
.Lterminal_extra_rtc_error_end:
.Lterminal_extra_arg_error: .ascii "Invalid parameter."
.Lterminal_extra_arg_error_end:
