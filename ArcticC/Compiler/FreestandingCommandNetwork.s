.section .text
.code32

# The command shell passes its current verb in ESI/ECX.
.macro network_dispatch name
    movl $(BOOT_LOAD_ADDRESS + (.Lnetwork_word_\name - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lnetwork_dispatch_next\@
    popl %edi
    jmp boot_network_command_\name
.Lnetwork_dispatch_next\@:
.endm

boot_terminal_execute_network:
    pushl %edi
    network_dispatch pci
    network_dispatch ahci
    network_dispatch net
    network_dispatch http
    network_dispatch update
    network_dispatch wifi
    network_dispatch usb
    popl %edi
    ret

# Cdecl adapter for the shell's shared argument lexer.
boot_network_command_argument:
    pushl %esi
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lnetwork_argument_done
    movl 8(%esp), %edx
    movl %esi, (%edx)
    movl %ecx, 4(%edx)
.Lnetwork_argument_done:
    popl %esi
    ret

# The usual shell output also feeds the terminal transcript and serial trace.
boot_network_command_write:
    pushl %esi
    movl 8(%esp), %esi
    movl 12(%esp), %ecx
    call boot_terminal_write
    popl %esi
    ret

.Lnetwork_word_pci:
    .asciz "pci"
.Lnetwork_word_ahci:
    .asciz "ahci"
.Lnetwork_word_net:
    .asciz "net"
.Lnetwork_word_http:
    .asciz "http"
.Lnetwork_word_update:
    .asciz "update"
.Lnetwork_word_wifi:
    .asciz "wifi"
.Lnetwork_word_usb:
    .asciz "usb"
