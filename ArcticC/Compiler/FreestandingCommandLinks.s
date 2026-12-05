.section .text
.code32

.set CMD_LINK_PATH, BOOT_LOAD_ADDRESS + (.Llinks_path - multiboot_header)
.set CMD_LINK_TARGET, BOOT_LOAD_ADDRESS + (.Llinks_target - multiboot_header)

.macro links_message name, writer=boot_terminal_pipeline_diagnostic
    movl $(BOOT_LOAD_ADDRESS + (.Llinks_message_\name - multiboot_header)), %esi
    movl $(.Llinks_message_\name\()_end - .Llinks_message_\name), %ecx
    call \writer
.endm

.globl boot_terminal_execute_links

# MKLINK link target. Both arguments are converted by the normal guest path
# resolver. No host paths, directories or dangling targets are created.
boot_terminal_execute_links:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $(BOOT_LOAD_ADDRESS + (.Llinks_word_mklink - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Llinks_return
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Llinks_invalid
    movl $CMD_LINK_PATH, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Llinks_invalid
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Llinks_invalid
    movl $CMD_LINK_TARGET, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Llinks_invalid
    call .Lcmd_no_arguments
    jnz .Llinks_invalid
    call .Lfs_open
    testl %eax, %eax
    jz .Llinks_unavailable
    cmpl $ATA_PRIVATE_CHECKSUMMED_VERSION, ATA_CATALOG_VERSION
    jne .Llinks_need_v2
    cmpl $1, CMD_LINK_PATH
    je .Llinks_occupied
    movl CMD_LINK_PATH, %ecx
    movl $(CMD_LINK_PATH + 4), %esi
    call .Lfs_find
    testl %eax, %eax
    jnz .Llinks_occupied
    movl CMD_LINK_TARGET, %ecx
    movl $(CMD_LINK_TARGET + 4), %esi
    call .Lfs_find
    call .Lfs_resolve_file
    testl %eax, %eax
    jz .Llinks_missing_target
    pushl $CMD_LINK_TARGET
    pushl $BOOT_TEXT
    pushl $CMD_LINK_PATH
    pushl $BOOT_TEXT
    call boot_fs_create_link
    addl $16, %esp
    testl %eax, %eax
    jz .Llinks_write_failed
    links_message created, boot_terminal_write
    jmp .Llinks_handled
.Llinks_invalid:
    links_message invalid
    jmp .Llinks_handled
.Llinks_unavailable:
    links_message unavailable
    jmp .Llinks_handled
.Llinks_need_v2:
    links_message need_v2
    jmp .Llinks_handled
.Llinks_occupied:
    links_message occupied
    jmp .Llinks_handled
.Llinks_missing_target:
    links_message missing_target
    jmp .Llinks_handled
.Llinks_write_failed:
    links_message write_failed
.Llinks_handled:
    movl $1, %eax
.Llinks_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

.Llinks_word_mklink: .asciz "mklink"
.Llinks_message_created: .ascii "Symbolic link created.\n"
.Llinks_message_created_end:
.Llinks_message_invalid: .ascii "Use MKLINK link target for an ArcticFS file symbolic link.\n"
.Llinks_message_invalid_end:
.Llinks_message_unavailable: .ascii "No valid ArcticFS guest volume was found.\n"
.Llinks_message_unavailable_end:
.Llinks_message_need_v2: .ascii "MKLINK requires ArcticFS v2. Use CONVERT C: /FS:ARCTICFS2.\n"
.Llinks_message_need_v2_end:
.Llinks_message_occupied: .ascii "The symbolic link path already exists.\n"
.Llinks_message_occupied_end:
.Llinks_message_missing_target: .ascii "The symbolic link target must resolve to an existing regular file.\n"
.Llinks_message_missing_target_end:
.Llinks_message_write_failed: .ascii "Could not create the link. Check its parent directory and free space.\n"
.Llinks_message_write_failed_end:

.balign 4
.Llinks_path: .zero FS_PATH_MAX + 8
.Llinks_target: .zero FS_PATH_MAX + 8
