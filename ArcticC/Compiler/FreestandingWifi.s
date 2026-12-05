.section .text
.code32

# std:system.wifiConnect uses the ArcticC tag/value argument convention.
boot_wifi_connect_selected:
    cmpl $BOOT_TEXT, 4(%esp)
    jne .Lwifi_join_bad_password
    movl 8(%esp), %eax
    movl (%eax), %ecx
    addl $4, %eax
    pushl %ecx
    pushl %eax
    call boot_wifi_join
    addl $8, %esp
    movl $BOOT_INT, %edx
    ret
.Lwifi_join_bad_password:
    movl $-2, %eax
    movl $BOOT_INT, %edx
    ret

boot_wifi_dhcp_selected:
    call boot_wifi_dhcp
    movl $BOOT_INT, %edx
    ret
