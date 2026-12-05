.section .text
.code32

.set BOOT_LOG_CATEGORY_BYTES, 64
.set BOOT_LOG_MESSAGE_BYTES, 256

boot_log_info:
    movl $(BOOT_LOAD_ADDRESS + (.Lboot_log_info - multiboot_header)), %ecx
    movl $(.Lboot_log_info_end - .Lboot_log_info), %edx
    jmp .Lboot_log_write
boot_log_warn:
    movl $(BOOT_LOAD_ADDRESS + (.Lboot_log_warn - multiboot_header)), %ecx
    movl $(.Lboot_log_warn_end - .Lboot_log_warn), %edx
    jmp .Lboot_log_write
boot_log_panic_message:
boot_log_error:
    movl $(BOOT_LOAD_ADDRESS + (.Lboot_log_error - multiboot_header)), %ecx
    movl $(.Lboot_log_error_end - .Lboot_log_error), %edx

# Two text arguments as tag/payload stack pairs. ECX/EDX select the level.
# Return whether the values fit one record. Panic emits UD2 in the caller.
.Lboot_log_write:
    pushl %ebp
    movl %esp, %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    xorl %eax, %eax
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Lboot_log_done
    cmpl $BOOT_TEXT, 16(%ebp)
    jne .Lboot_log_done
    movl 12(%ebp), %esi
    cmpl $BOOT_LOG_CATEGORY_BYTES, (%esi)
    ja .Lboot_log_done
    movl 20(%ebp), %esi
    cmpl $BOOT_LOG_MESSAGE_BYTES, (%esi)
    ja .Lboot_log_done

    movl %ecx, %ebx
    movl %edx, %edi
    movl $(BOOT_LOAD_ADDRESS + (.Lboot_log_prefix - multiboot_header)), %esi
    movl $(.Lboot_log_prefix_end - .Lboot_log_prefix), %ecx
    call boot_write_bytes
    call boot_get_ticks
    call boot_write_int
    movl %ebx, %esi
    movl %edi, %ecx
    call boot_write_bytes
    movl 12(%ebp), %esi
    call .Lboot_log_text_hex
    movb $32, %al
    call boot_write_byte
    movl 20(%ebp), %esi
    call .Lboot_log_text_hex
    movb $10, %al
    call boot_write_byte
    movl $1, %eax
.Lboot_log_done:
    movl $BOOT_BOOL, %edx
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# Encode text bytes using uppercase hexadecimal so embedded newlines or
# protocol prefixes cannot create another record. An empty field is "-".
.Lboot_log_text_hex:
    movl (%esi), %ecx
    addl $4, %esi
    testl %ecx, %ecx
    jnz .Lboot_log_hex_byte
    movb $45, %al
    jmp boot_write_byte
.Lboot_log_hex_byte:
    movzbl (%esi), %eax
    incl %esi
    pushl %eax
    shrl $4, %eax
    call .Lboot_diagnostic_hex_digit
    popl %eax
    andl $15, %eax
    call .Lboot_diagnostic_hex_digit
    decl %ecx
    jnz .Lboot_log_hex_byte
    ret

.Lboot_diagnostic_hex_digit:
    addb $48, %al
    cmpb $57, %al
    jbe .Lboot_diagnostic_write_digit
    addb $7, %al
.Lboot_diagnostic_write_digit:
    jmp boot_write_byte

# EAX is an unsigned 32-bit value. Emit all eight hexadecimal digits.
.Lboot_diagnostic_hex32:
    movl %eax, %ebx
    movl $8, %ecx
.Lboot_diagnostic_hex32_digit:
    roll $4, %ebx
    movl %ebx, %eax
    andl $15, %eax
    call .Lboot_diagnostic_hex_digit
    decl %ecx
    jnz .Lboot_diagnostic_hex32_digit
    ret

# The processor supplies EIP, CS and EFLAGS. The IDT stubs normalize the
# first two words to vector and error code. This handler never returns.
boot_cpu_fault:
    cli
    cld
    movw $TIMER_DATA_SELECTOR, %ax
    movw %ax, %ds
    movl %esp, %ebp
    movl $(BOOT_LOAD_ADDRESS + (.Lboot_fault_prefix - multiboot_header)), %esi
    movl $(.Lboot_fault_prefix_end - .Lboot_fault_prefix), %ecx
    call boot_write_bytes
    movl 0(%ebp), %eax
    call boot_write_int
    movb $32, %al
    call boot_write_byte
    movl 4(%ebp), %eax
    call .Lboot_diagnostic_hex32
    movb $32, %al
    call boot_write_byte
    movl 8(%ebp), %eax
    call .Lboot_diagnostic_hex32
    movb $32, %al
    call boot_write_byte
    leal 20(%ebp), %eax
    testb $3, 12(%ebp)
    jz .Lboot_fault_stack
    movl 20(%ebp), %eax
.Lboot_fault_stack:
    call .Lboot_diagnostic_hex32
    movb $32, %al
    call boot_write_byte
    movl 16(%ebp), %eax
    call .Lboot_diagnostic_hex32
    movb $10, %al
    call boot_write_byte
    jmp boot_timer_fault

.Lboot_log_prefix:
    .ascii "\nACLOG1 "
.Lboot_log_prefix_end:
.Lboot_log_info:
    .ascii " INFO "
.Lboot_log_info_end:
.Lboot_log_warn:
    .ascii " WARN "
.Lboot_log_warn_end:
.Lboot_log_error:
    .ascii " ERROR "
.Lboot_log_error_end:
.Lboot_fault_prefix:
    .ascii "\nACFAULT1 "
.Lboot_fault_prefix_end:
