# ArcticC OS terminal extension. Only compiled into the opt-in desktop build.
.section .text
.code32
.set CC2_SOURCE, BOOT_LOAD_ADDRESS + (.Lccsource - multiboot_header)
.set CC2_RESULT, BOOT_LOAD_ADDRESS + (.Lccresult - multiboot_header)
.set CC2_MODE, BOOT_LOAD_ADDRESS + (.Lccmode - multiboot_header)
.set CC2_LENGTH, BOOT_LOAD_ADDRESS + (.Lcclength - multiboot_header)
.set CC2_SAVED, BOOT_LOAD_ADDRESS + (.Lccsaved - multiboot_header)

.macro cc2_text name, target=.Lcmd_write_z
    movl $(BOOT_LOAD_ADDRESS + (.Lcc_\name - multiboot_header)), %esi
    call \target
.endm

cc2_terminal:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $(BOOT_LOAD_ADDRESS + (.Lcc_cmd - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lcc_return
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcc_usage
    movl $0, CC2_MODE
    movl $(BOOT_LOAD_ADDRESS + (.Lcc_check - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lcc_input
    movl $(BOOT_LOAD_ADDRESS + (.Lcc_build - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lcc_usage
    movl $1, CC2_MODE
.Lcc_input:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcc_usage
    movl $CMD_PATH_A, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lcc_usage
    cmpl $0, CC2_MODE
    je .Lcc_arguments
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcc_usage
    cmpl $6, %ecx
    jbe .Lcc_usage
    pushl %esi
    pushl %ecx
    leal -6(%esi,%ecx), %esi
    movl $6, %ecx
    movl $(BOOT_LOAD_ADDRESS + (.Lcc_ext - multiboot_header)), %edi
    call boot_terminal_word_equals
    popl %ecx
    popl %esi
    testl %eax, %eax
    jz .Lcc_usage
    movl $CMD_PATH_B, %eax
    call boot_terminal_resolve_path
    testl %eax, %eax
    jz .Lcc_usage
.Lcc_arguments:
    call boot_terminal_next_argument
    testl %eax, %eax
    jnz .Lcc_usage
    call .Lfs_open
    testl %eax, %eax
    jz .Lcc_source_error
    movl CMD_PATH_A, %ecx
    movl $(CMD_PATH_A + 4), %esi
    call .Lfs_find
    call .Lfs_resolve_file
    testl %eax, %eax
    jz .Lcc_source_error
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    cmpl $FS_TEXT_MAX, %ecx
    ja .Lcc_source_error
    movl %ecx, CC2_SOURCE
    leal FS_RECORD_TEXT(%eax), %esi
    movl $(CC2_SOURCE + 4), %edi
    cld
    rep movsb
    movl $0, CC2_LENGTH
    call cc2Entry
    testl %eax, %eax
    jz .Lcc_done
    cmpl $0, CC2_MODE
    je .Lcc_valid
    # Exclusive publication. The command runs synchronously on the desktop.
    call .Lfs_open
    testl %eax, %eax
    jz .Lcc_write_error
    movl CMD_PATH_B, %ecx
    movl $(CMD_PATH_B + 4), %esi
    call .Lfs_find
    testl %eax, %eax
    jnz .Lcc_exists
    movl CC2_LENGTH, %ecx
    subl $PROC_PACKAGE_HEADER, %ecx
    jbe .Lcc_write_error
    movl $(CC2_RESULT + PROC_PACKAGE_HEADER), %esi
    call boot_ata_crc32
    movl %eax, CC2_RESULT + 20
    movl $CC2_RESULT, %eax
    movl CC2_LENGTH, %ecx
    call .Lpackage_validate
    testl %eax, %eax
    jz .Lcc_write_error
    movl $CMD_PATH_B, %eax
    movl $CC2_RESULT, %esi
    movl CC2_LENGTH, %ecx
    call boot_fs_write_binary
    testl %eax, %eax
    jz .Lcc_write_error
    cc2_text built
    jmp .Lcc_done
.Lcc_valid:
    cc2_text ok
    jmp .Lcc_done
.Lcc_usage:
    cc2_text usage_message, .Lcmd_write_error_z
    jmp .Lcc_done
.Lcc_source_error:
    cc2_text missing, .Lcmd_write_error_z
    jmp .Lcc_done
.Lcc_write_error:
    cc2_text failed, .Lcmd_write_error_z
    jmp .Lcc_done
.Lcc_exists:
    cc2_text exists_message, .Lcmd_write_error_z
.Lcc_done:
    movl $1, %eax
.Lcc_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# ArcticC freestanding functions take stack pairs of tag and payload.
cc2Read:
    movl 8(%esp), %eax
    cmpl CC2_SOURCE, %eax
    jae .Lcc_eof
    movzbl CC2_SOURCE + 4(%eax), %eax
    jmp .Lcc_integer
.Lcc_eof:
    movl $-1, %eax
    jmp .Lcc_integer
cc2Mode:
    movl CC2_MODE, %eax
    jmp .Lcc_integer
cc2Write:
    movl CC2_LENGTH, %ecx
    cmpl $FS_BINARY_MAX, %ecx
    jae .Lcc_fail
    movl 8(%esp), %eax
    cmpl $255, %eax
    ja .Lcc_fail
    movb %al, CC2_RESULT(%ecx)
    incl CC2_LENGTH
    movl $1, %eax
    jmp .Lcc_integer
.Lcc_fail:
    xorl %eax, %eax
.Lcc_integer:
    movl $BOOT_INT, %edx
    ret

# A bad source unwinds just the compiler invocation. cc2Entry still releases
# its checked arena, and control returns to the ordinary terminal command.
cc2Try:
    pushl %ebp
    movl %esp, CC2_SAVED
    call cc2Worker
    popl %ebp
    ret
cc2Abort:
    cc2_text error, .Lcmd_write_error_z
    movl 16(%esp), %eax
    subl $16, %esp
    leal 16(%esp), %esi
    movl $10, %ebx
.Lcc_digit:
    xorl %edx, %edx
    divl %ebx
    addb $48, %dl
    decl %esi
    movb %dl, (%esi)
    testl %eax, %eax
    jnz .Lcc_digit
    leal 16(%esp), %ecx
    subl %esi, %ecx
    call boot_terminal_pipeline_diagnostic
    addl $16, %esp
    cc2_text separator, .Lcmd_write_error_z
    movl 8(%esp), %esi
    movl (%esi), %ecx
    addl $4, %esi
    call boot_terminal_pipeline_diagnostic
    call boot_terminal_newline
    movl CC2_SAVED, %esp
    popl %ebp
    jmp .Lcc_fail

.Lcc_cmd:       .asciz "arcticc2"
.Lcc_check:     .asciz "check"
.Lcc_build:     .asciz "build"
.Lcc_ext:       .asciz ".acapp"
.Lcc_ok:        .asciz "ArcticC 2 check OK\n"
.Lcc_built:     .asciz "ArcticC 2 saved .acapp\n"
.Lcc_error:     .asciz "ArcticC 2 line "
.Lcc_separator: .asciz " - "
.Lcc_usage_message: .asciz "arcticc2 check source | arcticc2 build source new.acapp\n"
.Lcc_missing:   .asciz "ArcticC 2 needs a readable ArcticFS text file.\n"
.Lcc_failed:    .asciz "ArcticC 2 cannot save this package. Check ArcticFS v2 and free space.\n"
.Lcc_exists_message: .asciz "ArcticC 2 output already exists.\n"
.balign 4
.Lccsaved:  .long 0
.Lccmode:   .long 0
.Lcclength: .long 0
.Lccsource: .space FS_TEXT_MAX + 4
.Lccresult: .space FS_BINARY_MAX
.balign 4
