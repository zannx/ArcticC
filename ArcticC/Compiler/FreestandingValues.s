# SPDX-License-Identifier: MIT
# Copyright (c) 2020 Žan Luka Artič
# See LICENSES/MIT.txt for the license text.

.section .text
.code32

# EAX is a value payload and EDX its BOOT_* tag. Returns null in EAX/EDX.
boot_print:
    pushl %ebx
    pushl %esi
    pushl %edi
    cmpl $BOOT_NULL, %edx
    je boot_print_done
    cmpl $BOOT_INT, %edx
    je boot_print_int
    cmpl $BOOT_BOOL, %edx
    je boot_print_bool
    cmpl $BOOT_TEXT, %edx
    je boot_print_text
    cmpl $BOOT_CHAR, %edx
    je boot_print_char
    cmpl $BOOT_BUFFER, %edx
    je boot_print_buffer
    popl %edi
    popl %esi
    popl %ebx
    jmp boot_type_error

boot_print_int:
    call boot_write_int
    jmp boot_print_done

boot_print_bool:
    testl %eax, %eax
    jz boot_print_false
    movl $(BOOT_LOAD_ADDRESS + (boot_true_text - multiboot_header)), %esi
    movl $4, %ecx
    call boot_write_bytes
    jmp boot_print_done
boot_print_false:
    movl $(BOOT_LOAD_ADDRESS + (boot_false_text - multiboot_header)), %esi
    movl $5, %ecx
    call boot_write_bytes
    jmp boot_print_done

boot_print_text:
    movl %eax, %esi
    movl (%esi), %ecx
    addl $4, %esi
    call boot_write_bytes
    jmp boot_print_done

boot_print_char:
    call boot_write_char
    jmp boot_print_done

boot_print_buffer:
    movl $(BOOT_LOAD_ADDRESS + (boot_buffer_text - multiboot_header)), %esi
    movl $(boot_buffer_text_end - boot_buffer_text), %ecx
    call boot_write_bytes

boot_print_done:
    popl %edi
    popl %esi
    popl %ebx
    xorl %eax, %eax
    movl $BOOT_NULL, %edx
    ret

# Left value: EAX payload / EDX tag. Right value: ECX payload / EBX tag.
# The result is a strict boolean in EAX with BOOT_BOOL in EDX.
boot_equal:
    pushl %ebx
    pushl %esi
    pushl %edi
    cmpl %ebx, %edx
    jne boot_equal_false
    cmpl $BOOT_NULL, %edx
    je boot_equal_true
    cmpl $BOOT_TEXT, %edx
    je boot_equal_text
    cmpl $BOOT_BUFFER, %edx
    ja boot_equal_invalid
    cmpl %ecx, %eax
    je boot_equal_true
boot_equal_false:
    xorl %eax, %eax
    jmp boot_equal_done
boot_equal_true:
    movl $1, %eax
    jmp boot_equal_done

boot_equal_text:
    movl %eax, %esi
    movl %ecx, %edi
    movl (%esi), %eax
    cmpl (%edi), %eax
    jne boot_equal_false
    movl %eax, %ecx
    testl %ecx, %ecx
    jz boot_equal_true
    addl $4, %esi
    addl $4, %edi
    cld
    repe cmpsb
    sete %al
    movzbl %al, %eax
boot_equal_done:
    popl %edi
    popl %esi
    popl %ebx
    movl $BOOT_BOOL, %edx
    ret
boot_equal_invalid:
    popl %edi
    popl %esi
    popl %ebx
    jmp boot_type_error

# Print the signed 32-bit integer in EAX without requiring a C runtime.
boot_write_int:
    pushl %ebp
    movl %esp, %ebp
    subl $16, %esp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    testl %ebx, %ebx
    jns boot_write_int_magnitude
    movb $45, %al
    call boot_write_byte
    negl %ebx
boot_write_int_magnitude:
    leal -1(%ebp), %edi
    xorl %ecx, %ecx
boot_write_int_digits:
    movl %ebx, %eax
    xorl %edx, %edx
    movl $10, %esi
    divl %esi
    addb $48, %dl
    movb %dl, (%edi)
    decl %edi
    incl %ecx
    movl %eax, %ebx
    testl %ebx, %ebx
    jnz boot_write_int_digits
    leal 1(%edi), %esi
    call boot_write_bytes
    popl %edi
    popl %esi
    popl %ebx
    leave
    ret

# Encode the UTF-16 code unit in EAX as UTF-8. Isolated surrogates become the
# replacement character so boot_print never emits malformed UTF-8.
boot_write_char:
    pushl %ebx
    andl $0xffff, %eax
    movl %eax, %ebx
    cmpl $0x7f, %ebx
    jbe boot_write_char_one
    cmpl $0x7ff, %ebx
    jbe boot_write_char_two
    cmpl $0xd800, %ebx
    jb boot_write_char_three
    cmpl $0xdfff, %ebx
    jbe boot_write_char_replacement
boot_write_char_three:
    movl %ebx, %eax
    shrl $12, %eax
    andb $0x0f, %al
    orb $0xe0, %al
    call boot_write_byte
    movl %ebx, %eax
    shrl $6, %eax
    andb $0x3f, %al
    orb $0x80, %al
    call boot_write_byte
    movl %ebx, %eax
    andb $0x3f, %al
    orb $0x80, %al
    call boot_write_byte
    jmp boot_write_char_done
boot_write_char_two:
    movl %ebx, %eax
    shrl $6, %eax
    andb $0x1f, %al
    orb $0xc0, %al
    call boot_write_byte
    movl %ebx, %eax
    andb $0x3f, %al
    orb $0x80, %al
    call boot_write_byte
    jmp boot_write_char_done
boot_write_char_one:
    movl %ebx, %eax
    call boot_write_byte
    jmp boot_write_char_done
boot_write_char_replacement:
    movb $0xef, %al
    call boot_write_byte
    movb $0xbf, %al
    call boot_write_byte
    movb $0xbd, %al
    call boot_write_byte
boot_write_char_done:
    popl %ebx
    ret

.balign 4
boot_true_text:
    .ascii "true"
boot_false_text:
    .ascii "false"
boot_buffer_text:
    .ascii "<buffer>"
boot_buffer_text_end:
