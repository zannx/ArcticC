.section .text
.code32

.set CMD_PATH_BYTES, FS_PATH_MAX + 8
.set CMD_LINE_MAX, FS_TEXT_MAX
.set CMD_ARGS, BOOT_LOAD_ADDRESS + (.Lcmd_args - multiboot_header)
.set CMD_END, BOOT_LOAD_ADDRESS + (.Lcmd_end - multiboot_header)
.set CMD_LINE, BOOT_LOAD_ADDRESS + (.Lcmd_line - multiboot_header)
.set CMD_WORD, BOOT_LOAD_ADDRESS + (.Lcmd_word - multiboot_header)
.set CMD_WORD_LENGTH, BOOT_LOAD_ADDRESS + (.Lcmd_word_length - multiboot_header)
.set CMD_FIND_WORD, BOOT_LOAD_ADDRESS + (.Lcmd_find_word - multiboot_header)
.set CMD_FIND_LENGTH, BOOT_LOAD_ADDRESS + (.Lcmd_find_length - multiboot_header)
.set CMD_CWD, BOOT_LOAD_ADDRESS + (.Lcmd_cwd - multiboot_header)
.set CMD_PATH_A, BOOT_LOAD_ADDRESS + (.Lcmd_path_a - multiboot_header)
.set CMD_PATH_B, BOOT_LOAD_ADDRESS + (.Lcmd_path_b - multiboot_header)
.set CMD_PAYLOAD, BOOT_LOAD_ADDRESS + (.Lcmd_payload - multiboot_header)
.set CMD_DISPLAY, BOOT_LOAD_ADDRESS + (.Lcmd_display - multiboot_header)
.set CMD_TABLE, BOOT_LOAD_ADDRESS + (.Lcmd_table - multiboot_header)
.set CMD_TABLE_END, BOOT_LOAD_ADDRESS + (.Lcmd_table_end - multiboot_header)

.macro cmd_message name, writer=.Lcmd_write_z
    movl $(BOOT_LOAD_ADDRESS + (.Lcmd_m_\name - multiboot_header)), %esi
    call \writer
.endm

.macro cmd_entry name, routine
    .long .Lcmd_name_\name - multiboot_header
    .long .Lcmd_\routine - multiboot_header
.endm

.macro cmd_extension handler
    movl CMD_LINE, %eax
    movl CMD_WORD, %esi
    movl CMD_WORD_LENGTH, %ecx
    call \handler
    cmpl $2, %eax
    je .Lcmd_close
    testl %eax, %eax
    jnz .Lcmd_done
.endm

.globl boot_terminal_execute_single
.globl boot_terminal_next_argument
.globl boot_terminal_word_equals
.globl boot_terminal_write_prompt
.globl boot_terminal_resolve_path

# EAX is one immutable BOOT_TEXT line. Return 1 to close the terminal.
boot_terminal_execute_single:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    testl %eax, %eax
    jz .Lcmd_done
    movl %eax, CMD_LINE
    movl (%eax), %ecx
    cmpl $CMD_LINE_MAX, %ecx
    ja .Lcmd_bad_arguments
    addl $4, %eax
    movl %eax, CMD_ARGS
    leal (%eax,%ecx), %eax
    movl %eax, CMD_END
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lcmd_done
    js .Lcmd_bad_arguments
    movl %esi, CMD_WORD
    movl %ecx, CMD_WORD_LENGTH
    movl $CMD_TABLE, %ebx
.Lcmd_dispatch:
    movl (%ebx), %edi
    addl $BOOT_LOAD_ADDRESS, %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jnz .Lcmd_run_handler
    addl $8, %ebx
    cmpl $CMD_TABLE_END, %ebx
    jb .Lcmd_dispatch
.ifdef ARCTICC_BOOT_CMD_EXTRAS
    cmd_extension boot_terminal_execute_extra
.endif
.ifdef ARCTICC_BOOT_SESSION
    cmd_extension boot_terminal_execute_session
.endif
.ifdef ARCTICC_BOOT_PRESENTATION
    cmd_extension boot_terminal_execute_presentation
.endif
.ifdef ARCTICC_BOOT_DEVICES
    cmd_extension boot_terminal_execute_devices
.endif
.ifdef ARCTICC_BOOT_COMMAND_NETWORK
    cmd_extension boot_terminal_execute_network
.endif
.ifdef ARCTICC_BOOT_PROCESSES
    cmd_extension boot_terminal_execute_processes
.endif
.ifdef ARCTICC_BOOT_MANAGEMENT
    cmd_extension boot_terminal_execute_management
.endif
.ifdef ARCTICC_BOOT_JOBS
    cmd_extension boot_terminal_execute_jobs
.endif
.ifdef ARCTICC_BOOT_SERVICES
    cmd_extension boot_terminal_execute_services
.endif
.ifdef ARCTICC_BOOT_OPENFILES
    cmd_extension boot_terminal_execute_openfiles
.endif
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
    cmd_extension boot_terminal_execute_system
.endif
.ifdef ARCTICC_BOOT_VOLUMES
    cmd_extension boot_terminal_execute_volumes
.endif
.ifdef ARCTICC_BOOT_BOOT_POLICY
    cmd_extension boot_terminal_execute_boot_policy
.endif
.ifdef ARCTICC_BOOT_GUEST_POLICY
    cmd_extension boot_terminal_execute_guest_policy
.endif
.ifdef ARCTICC_BOOT_ENVIRONMENT
    cmd_extension boot_terminal_execute_environment
.endif
.ifdef ARCTICC_BOOT_COMMAND_FILES
    cmd_extension boot_terminal_execute_files
.endif
.ifdef ARCTICC_BOOT_COMMAND_STORAGE
    cmd_extension boot_terminal_execute_storage
.endif
.ifdef ARCTICC_BOOT_ATTRIBUTES
    cmd_extension boot_terminal_execute_attributes
.endif
.ifdef ARCTICC_BOOT_ACL
    cmd_extension boot_terminal_execute_acl
.endif
.ifdef ARCTICC_BOOT_COMPACT
    cmd_extension boot_terminal_execute_compact
.endif
.ifdef ARCTICC_BOOT_LINKS
    cmd_extension boot_terminal_execute_links
.endif
.ifdef ARCTICC_BOOT_BATCH_CONTROL
    cmd_extension boot_terminal_execute_control
.endif
.ifdef ARCTICC_BOOT_INVOCATION
    cmd_extension boot_terminal_execute_invocation
.endif
.ifdef ARCTICC_BOOT_ASSOCIATIONS
    cmd_extension boot_terminal_execute_associations
.endif
.ifdef ARCTICC_BOOT_BATCH
    cmd_extension boot_terminal_execute_batch
.endif
    cmd_message unknown, .Lcmd_write_error_z
    jmp .Lcmd_done
.Lcmd_run_handler:
    movl 4(%ebx), %eax
    addl $BOOT_LOAD_ADDRESS, %eax
    jmp *%eax

.Lcmd_help:
    cmd_message help
    jmp .Lcmd_done
.Lcmd_ver:
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
    cmd_message version
    jmp .Lcmd_done
.Lcmd_cls:
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
    call boot_terminal_pipe_active
    testl %eax, %eax
    jnz .Lcmd_pipe_control
    call boot_terminal_clear
    jmp .Lcmd_done
.Lcmd_pipe_control:
    cmd_message pipe_control, .Lcmd_write_error_z
    jmp .Lcmd_done
.Lcmd_exit:
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
.Lcmd_close:
    movl $1, %eax
    jmp .Lcmd_return
.Lcmd_empty_echo:
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
    call boot_terminal_newline
    jmp .Lcmd_done

# Echo leaves the message untouched. An unquoted single greater-than sign
# optionally writes the message and one line break to a guest text file.
.Lcmd_echo:
    call .Lcmd_skip_spaces
    cmp CMD_END, %eax
    je .Lcmd_echo_status
    movl %eax, %ebx
    movl %eax, %ebp
    xorl %edx, %edx
.Lcmd_echo_scan:
    cmp CMD_END, %ebp
    je .Lcmd_echo_plain
    cmpb $34, (%ebp)
    jne .Lcmd_echo_redirect_check
    xorl $1, %edx
.Lcmd_echo_redirect_check:
    testl %edx, %edx
    jnz .Lcmd_echo_next
    cmpb $62, (%ebp)
    je .Lcmd_echo_redirect
.Lcmd_echo_next:
    incl %ebp
    jmp .Lcmd_echo_scan
.Lcmd_echo_plain:
    movl %ebp, %ecx
    subl %ebx, %ecx
    movl %ebx, %esi
    call boot_terminal_write
    call boot_terminal_newline
    jmp .Lcmd_done
.Lcmd_echo_status:
    cmd_message echo_status
    jmp .Lcmd_done
.Lcmd_echo_redirect:
    leal 1(%ebp), %eax
    movl %eax, CMD_ARGS
    call .Lcmd_one_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
.Lcmd_echo_trim:
    cmpl %ebx, %ebp
    je .Lcmd_echo_store
    movb -1(%ebp), %al
    cmpb $32, %al
    je .Lcmd_echo_trim_one
    cmpb $9, %al
    jne .Lcmd_echo_store
.Lcmd_echo_trim_one:
    decl %ebp
    jmp .Lcmd_echo_trim
.Lcmd_echo_store:
    movl %ebp, %ecx
    subl %ebx, %ecx
    cmpl $FS_TEXT_MAX, %ecx
    jae .Lcmd_bad_arguments
    leal 1(%ecx), %eax
    movl %eax, CMD_PAYLOAD
    movl %ebx, %esi
    movl $(CMD_PAYLOAD + 4), %edi
    cld
    rep movsb
    movb $10, (%edi)
    call .Lfs_open
    testl %eax, %eax
    jz .Lcmd_no_storage
    movl $CMD_PATH_A, %eax
    call .Lcmd_write_file
    testl %eax, %eax
    jz .Lcmd_operation_failed
    jmp .Lcmd_done

.Lcmd_cd:
    call boot_terminal_next_argument
    testl %eax, %eax
    jz .Lcmd_show_directory
    js .Lcmd_bad_arguments
    movl $(BOOT_LOAD_ADDRESS + (.Lcmd_option_d - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lcmd_cd_resolve
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcmd_bad_arguments
.Lcmd_cd_resolve:
    movl $CMD_PATH_A, %edi
    call .Lcmd_resolve_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
    call .Lfs_open
    testl %eax, %eax
    jz .Lcmd_no_storage
    movl CMD_PATH_A, %ecx
    movl $(CMD_PATH_A + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lcmd_not_found
    movl CMD_PATH_A, %ecx
    movl %ecx, CMD_CWD
    movl $(CMD_PATH_A + 4), %esi
    movl $(CMD_CWD + 4), %edi
    cld
    rep movsb
    jmp .Lcmd_done
.Lcmd_show_directory:
    call .Lcmd_format_cwd
    call boot_terminal_write
    call boot_terminal_newline
    jmp .Lcmd_done

.Lcmd_dir:
    xorl %ebx, %ebx
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lcmd_bad_arguments
    jz .Lcmd_dir_cwd
    movl $(BOOT_LOAD_ADDRESS + (.Lcmd_option_b - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lcmd_dir_path
    movl $1, %ebx
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lcmd_bad_arguments
    jz .Lcmd_dir_cwd
.Lcmd_dir_path:
    movl $CMD_PATH_A, %edi
    call .Lcmd_resolve_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
    movl $CMD_PATH_A, %ebp
    jmp .Lcmd_dir_open
.Lcmd_dir_cwd:
    movl $CMD_CWD, %ebp
.Lcmd_dir_open:
    call .Lfs_open
    testl %eax, %eax
    jz .Lcmd_no_storage
    movl (%ebp), %ecx
    leal 4(%ebp), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jnz .Lcmd_dir_list
    movl (%ebp), %ecx
    call .Lfs_find
    testl %eax, %eax
    jz .Lcmd_not_found
    call .Lcmd_dir_item
    jmp .Lcmd_done
.Lcmd_dir_list:
    xorl %edi, %edi
.Lcmd_dir_next:
    movl %edi, %eax
    movl (%ebp), %ecx
    leal 4(%ebp), %esi
    call .Lfs_child
    testl %eax, %eax
    jz .Lcmd_done
    call .Lcmd_dir_item
    incl %edi
    cmpl $ATA_PRIVATE_SLOTS, %edi
    jb .Lcmd_dir_next
    jmp .Lcmd_done

.Lcmd_dir_item:
    pushl %eax
    testl %ebx, %ebx
    jnz .Lcmd_dir_item_name
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    jne .Lcmd_dir_file_item
    cmd_message dir_prefix
    jmp .Lcmd_dir_item_name
.Lcmd_dir_file_item:
    cmpb $FS_LINK, FS_RECORD_TYPE(%eax)
    jne .Lcmd_dir_regular_item
    cmd_message link_prefix
    jmp .Lcmd_dir_item_name
.Lcmd_dir_regular_item:
    cmd_message file_prefix
.Lcmd_dir_item_name:
    popl %eax
    leal FS_RECORD_PATH(%eax), %esi
    movzbl FS_RECORD_PATH_LENGTH(%eax), %edx
    movl %edx, %ecx
    call .Lfs_parent_length
    cmpl $1, %ecx
    je .Lcmd_dir_root_item
    incl %ecx
.Lcmd_dir_root_item:
    addl %ecx, %esi
    subl %ecx, %edx
    movl %edx, %ecx
    call boot_terminal_write
    jmp boot_terminal_newline

.Lcmd_mkdir:
    call .Lcmd_one_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lfs_open
    testl %eax, %eax
    jz .Lcmd_no_storage
    pushl $CMD_PATH_A
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
    testl %eax, %eax
    jz .Lcmd_operation_failed
    jmp .Lcmd_done
.Lcmd_rmdir:
    movl $FS_DIRECTORY, %ebx
    jmp .Lcmd_delete
.Lcmd_del:
    movl $FS_FILE, %ebx
.Lcmd_delete:
    call .Lcmd_one_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_open_and_find_a
    testl %eax, %eax
    jz .Lcmd_find_error
    cmpb %bl, FS_RECORD_TYPE(%eax)
    je .Lcmd_delete_kind
    cmpl $FS_FILE, %ebx
    jne .Lcmd_not_found
    cmpb $FS_LINK, FS_RECORD_TYPE(%eax)
    jne .Lcmd_not_found
.Lcmd_delete_kind:
    cmpl $FS_DIRECTORY, %ebx
    jne .Lcmd_remove_entry
    movl CMD_CWD, %ecx
    cmpl CMD_PATH_A, %ecx
    jne .Lcmd_remove_entry
    movl $(CMD_CWD + 4), %esi
    movl $(CMD_PATH_A + 4), %edi
    cld
    repe cmpsb
    je .Lcmd_operation_failed
.Lcmd_remove_entry:
    pushl $CMD_PATH_A
    pushl $BOOT_TEXT
    call boot_fs_delete
    addl $8, %esp
    testl %eax, %eax
    jz .Lcmd_operation_failed
    jmp .Lcmd_done

.Lcmd_type:
    call .Lcmd_one_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_open_file_a
    testl %eax, %eax
    jz .Lcmd_find_error
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    leal FS_RECORD_TEXT(%eax), %esi
    call boot_terminal_write
    jmp .Lcmd_done

# MORE sends a guest file or the preceding stage's data to the existing
# scrollable transcript. It can also pass that text to another stage.
.Lcmd_more:
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lcmd_bad_arguments
    jz .Lcmd_more_pipe
    call .Lcmd_resolve_one_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_open_file_a
    testl %eax, %eax
    jz .Lcmd_find_error
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    leal FS_RECORD_TEXT(%eax), %esi
    jmp .Lcmd_more_write
.Lcmd_more_pipe:
    call boot_terminal_pipe_read
    testl %eax, %eax
    jz .Lcmd_bad_arguments
.Lcmd_more_write:
    call boot_terminal_write
    jmp .Lcmd_done

# FIND [/I] "text" [file]. Search within each line independently; the optional
# switch folds ASCII letters while leaving other UTF-8 bytes intact.
.Lcmd_find:
    xorl %ebx, %ebx
    call .Lcmd_skip_spaces
    cmpl %edx, %eax
    je .Lcmd_bad_arguments
    cmpb $34, (%eax)
    je .Lcmd_find_quoted
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcmd_bad_arguments
    movl $(BOOT_LOAD_ADDRESS + (.Lcmd_option_i - multiboot_header)), %edi
    call boot_terminal_word_equals
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    movl $1, %ebx
    call .Lcmd_skip_spaces
    cmpl %edx, %eax
    je .Lcmd_bad_arguments
    cmpb $34, (%eax)
    jne .Lcmd_bad_arguments
.Lcmd_find_quoted:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcmd_bad_arguments
    testl %ecx, %ecx
    jz .Lcmd_bad_arguments
    movl %esi, CMD_FIND_WORD
    movl %ecx, CMD_FIND_LENGTH
    call boot_terminal_next_argument
    testl %eax, %eax
    js .Lcmd_bad_arguments
    jz .Lcmd_find_pipe
    call .Lcmd_resolve_one_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_open_file_a
    testl %eax, %eax
    jz .Lcmd_find_error
    leal FS_RECORD_TEXT(%eax), %edi
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ebp
    addl %edi, %ebp
    jmp .Lcmd_find_line
.Lcmd_find_pipe:
    call boot_terminal_pipe_read
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    movl %esi, %edi
    leal (%esi,%ecx), %ebp
.Lcmd_find_line:
    cmpl %ebp, %edi
    jae .Lcmd_done
    movl %edi, %esi
.Lcmd_find_line_scan:
    cmpl %ebp, %esi
    je .Lcmd_find_line_end
    cmpb $10, (%esi)
    je .Lcmd_find_line_end
    incl %esi
    jmp .Lcmd_find_line_scan
.Lcmd_find_line_end:
    pushl %esi
    movl %esi, %ecx
    subl %edi, %ecx
    jz .Lcmd_find_next_line
    cmpl %ebp, %esi
    je .Lcmd_find_line_match
    cmpb $13, -1(%esi)
    jne .Lcmd_find_line_match
    decl %ecx
.Lcmd_find_line_match:
    pushl %ecx
    call .Lcmd_find_match
    popl %ecx
    testl %eax, %eax
    jz .Lcmd_find_next_line
    movl %edi, %esi
    call boot_terminal_write
    call boot_terminal_newline
.Lcmd_find_next_line:
    popl %edi
    cmpl %ebp, %edi
    je .Lcmd_done
    incl %edi
    jmp .Lcmd_find_line

# EDI is the line and ECX its byte length. EBP and EDI are the caller's
# file and line cursors. No candidate can read past the line boundary.
.Lcmd_find_match:
    subl CMD_FIND_LENGTH, %ecx
    jb .Lcmd_false
    pushl %ebp
    pushl %edi
    leal (%edi,%ecx), %ebp
    movl CMD_FIND_LENGTH, %ecx
    movl CMD_FIND_WORD, %esi
.Lcmd_find_candidate:
    xorl %edx, %edx
.Lcmd_find_compare:
    movb (%edi,%edx), %al
    movb (%esi,%edx), %ah
    testl %ebx, %ebx
    jz .Lcmd_find_compare_bytes
    cmpb $65, %al
    jb .Lcmd_find_pattern_case
    cmpb $90, %al
    ja .Lcmd_find_pattern_case
    orb $32, %al
.Lcmd_find_pattern_case:
    cmpb $65, %ah
    jb .Lcmd_find_compare_bytes
    cmpb $90, %ah
    ja .Lcmd_find_compare_bytes
    orb $32, %ah
.Lcmd_find_compare_bytes:
    cmpb %al, %ah
    jne .Lcmd_find_next_candidate
    incl %edx
    cmpl %ecx, %edx
    jb .Lcmd_find_compare
    movl $1, %eax
    jmp .Lcmd_find_match_done
.Lcmd_find_next_candidate:
    incl %edi
    cmpl %ebp, %edi
    jbe .Lcmd_find_candidate
    xorl %eax, %eax
.Lcmd_find_match_done:
    popl %edi
    popl %ebp
    ret

# COPY and MOVE accept a target file or an existing directory. REN changes
# only the basename in the source directory. None overwrites other entries.
.Lcmd_copy:
    xorl %ebx, %ebx
    jmp .Lcmd_transfer
.Lcmd_move:
    movl $1, %ebx
    jmp .Lcmd_transfer
.Lcmd_ren:
    movl $2, %ebx
.Lcmd_transfer:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcmd_bad_arguments
    movl $CMD_PATH_A, %edi
    call .Lcmd_resolve_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    call .Lcmd_open_and_find_a
    testl %eax, %eax
    jz .Lcmd_find_error
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    je .Lcmd_transfer_source
    cmpb $FS_LINK, FS_RECORD_TYPE(%eax)
    jne .Lcmd_not_found
.Lcmd_transfer_source:
    movl %eax, %ebp
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcmd_bad_arguments
    cmpl $2, %ebx
    je .Lcmd_transfer_rename
    movl $CMD_PATH_B, %edi
    call .Lcmd_resolve_path
    testl %eax, %eax
    jz .Lcmd_bad_arguments
    movl CMD_PATH_B, %ecx
    movl $(CMD_PATH_B + 4), %esi
    call .Lfs_directory_exists
    testl %eax, %eax
    jz .Lcmd_transfer_target
    movl CMD_PATH_B, %eax
    movzbl FS_RECORD_PATH_LENGTH(%ebp), %edx
    leal FS_RECORD_PATH(%ebp), %esi
    movl %edx, %ecx
    call .Lfs_parent_length
    cmpl $1, %ecx
    je .Lcmd_transfer_basename
    incl %ecx
.Lcmd_transfer_basename:
    addl %ecx, %esi
    subl %ecx, %edx
    movl %edx, %ecx
    call .Lcmd_append_basename
    jmp .Lcmd_transfer_joined
.Lcmd_transfer_rename:
    pushl %esi
    pushl %ecx
    movl $(CMD_PATH_A + 4), %esi
    movl CMD_PATH_A, %ecx
    call .Lfs_parent_length
    movl %ecx, %eax
    movl $(CMD_PATH_B + 4), %edi
    cld
    rep movsb
    popl %ecx
    popl %esi
    call .Lcmd_append_basename
.Lcmd_transfer_joined:
    testl %eax, %eax
    jz .Lcmd_bad_arguments
.Lcmd_transfer_target:
    call .Lcmd_no_arguments
    jnz .Lcmd_bad_arguments
    movl CMD_PATH_B, %ecx
    movl $(CMD_PATH_B + 4), %esi
    call .Lfs_find
    testl %eax, %eax
    jnz .Lcmd_destination_used
    testl %ebx, %ebx
    jnz .Lcmd_move_file
    movl %ebp, %eax
    call .Lfs_resolve_file
    testl %eax, %eax
    jz .Lcmd_not_found
    movzwl FS_RECORD_TEXT_LENGTH(%eax), %ecx
    movl %ecx, CMD_PAYLOAD
    leal FS_RECORD_TEXT(%eax), %esi
    movl $(CMD_PAYLOAD + 4), %edi
    cld
    rep movsb
    movl $CMD_PATH_B, %eax
    call .Lcmd_write_file
    jmp .Lcmd_transfer_result
.Lcmd_move_file:
    pushl $CMD_PATH_B
    pushl $BOOT_TEXT
    pushl $CMD_PATH_A
    pushl $BOOT_TEXT
    call boot_fs_move
    addl $16, %esp
.Lcmd_transfer_result:
    testl %eax, %eax
    jz .Lcmd_operation_failed
    cmd_message transfer_done
    jmp .Lcmd_done

.Lcmd_find_error:
    testl %edx, %edx
    jz .Lcmd_not_found
.Lcmd_no_storage:
    cmd_message no_storage, .Lcmd_write_error_z
    jmp .Lcmd_done
.Lcmd_not_found:
    cmd_message not_found, .Lcmd_write_error_z
    jmp .Lcmd_done
.Lcmd_destination_used:
    cmd_message destination_used, .Lcmd_write_error_z
    jmp .Lcmd_done
.Lcmd_operation_failed:
    cmd_message operation_failed, .Lcmd_write_error_z
    jmp .Lcmd_done
.Lcmd_bad_arguments:
    cmd_message bad_arguments, .Lcmd_write_error_z
.Lcmd_done:
    xorl %eax, %eax
.Lcmd_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Argument lexer shared with standalone commands. On success ESI/ECX is an
# unescaped view of one unquoted word or one fully quoted argument. The only
# separators are space and tab. A malformed quote returns -1, not end of line.
boot_terminal_next_argument:
    call .Lcmd_skip_spaces
    cmpl %edx, %eax
    je .Lcmd_arg_end
    cmpb $34, (%eax)
    je .Lcmd_arg_quoted_start
    movl %eax, %esi
.Lcmd_arg_word:
    cmpl %edx, %eax
    je .Lcmd_arg_word_done
    movb (%eax), %cl
    cmpb $32, %cl
    je .Lcmd_arg_word_done
    cmpb $9, %cl
    je .Lcmd_arg_word_done
    cmpb $34, %cl
    je .Lcmd_arg_invalid
    incl %eax
    jmp .Lcmd_arg_word
.Lcmd_arg_word_done:
    movl %eax, %ecx
    subl %esi, %ecx
    jmp .Lcmd_arg_return
.Lcmd_arg_quoted_start:
    incl %eax
    movl %eax, %esi
.Lcmd_arg_quoted:
    cmpl %edx, %eax
    je .Lcmd_arg_invalid
    cmpb $34, (%eax)
    je .Lcmd_arg_quoted_done
    incl %eax
    jmp .Lcmd_arg_quoted
.Lcmd_arg_quoted_done:
    movl %eax, %ecx
    subl %esi, %ecx
    incl %eax
    cmpl %edx, %eax
    je .Lcmd_arg_return
    cmpb $32, (%eax)
    je .Lcmd_arg_return
    cmpb $9, (%eax)
    jne .Lcmd_arg_invalid
.Lcmd_arg_return:
    movl %eax, CMD_ARGS
    movl $1, %eax
    ret
.Lcmd_arg_invalid:
    movl %edx, CMD_ARGS
    movl $-1, %eax
    ret
.Lcmd_arg_end:
    movl %edx, CMD_ARGS
    xorl %eax, %eax
    ret

.Lcmd_skip_spaces:
    movl CMD_ARGS, %eax
    movl CMD_END, %edx
.Lcmd_skip_one:
    cmpl %edx, %eax
    je .Lcmd_skip_end
    cmpb $32, (%eax)
    je .Lcmd_skip_advance
    cmpb $9, (%eax)
    jne .Lcmd_skip_end
.Lcmd_skip_advance:
    incl %eax
    jmp .Lcmd_skip_one
.Lcmd_skip_end:
    ret

# ESI/ECX is an argument view. EDI points to a NUL-terminated lowercase
# ASCII comparison word. Preserve both inputs and return a boolean in EAX.
boot_terminal_word_equals:
    xorl %edx, %edx
.Lcmd_compare_word:
    cmpl %ecx, %edx
    jae .Lcmd_check_word_end
    movzbl (%esi,%edx), %eax
    cmpb $65, %al
    jb .Lcmd_compare_byte
    cmpb $90, %al
    ja .Lcmd_compare_byte
    orb $32, %al
.Lcmd_compare_byte:
    cmpb $0, (%edi,%edx)
    je .Lcmd_false
    cmpb (%edi,%edx), %al
    jne .Lcmd_false
    incl %edx
    jmp .Lcmd_compare_word
.Lcmd_check_word_end:
    xorl %eax, %eax
    cmpb $0, (%edi,%edx)
    sete %al
    ret

.Lcmd_no_arguments:
    call boot_terminal_next_argument
    testl %eax, %eax
    ret

.Lcmd_one_path:
    call boot_terminal_next_argument
    cmpl $1, %eax
    jne .Lcmd_false
.Lcmd_resolve_one_path:
    movl $CMD_PATH_A, %edi
    call .Lcmd_resolve_path
    testl %eax, %eax
    jz .Lcmd_false
    call .Lcmd_no_arguments
    jnz .Lcmd_false
    movl $1, %eax
    ret

# Resolve a DOS-style path in the single private guest drive. The common
# ArcticFS validator remains the final authority on UTF-8 and canonically
# bounded component names. EDI supplies a writable BOOT_TEXT buffer.
boot_terminal_resolve_path:
    pushl %edi
    movl %eax, %edi
    call .Lcmd_resolve_path
    popl %edi
    ret

.Lcmd_resolve_path:
    testl %ecx, %ecx
    jz .Lcmd_false
    pushl %ebx
    pushl %ebp
    pushl %edi
    leal (%esi,%ecx), %ebp
    movl %edi, %ebx
    addl $4, %edi
    leal 5(%ebx), %eax
    pushl %eax                      # Root boundary for '..', including aliases.
    cmpl $2, %ecx
    jb .Lcmd_path_form
    cmpb $58, 1(%esi)
    jne .Lcmd_path_form
    movzbl (%esi), %eax
    orb $32, %al
    cmpb $99, %al
    je .Lcmd_path_primary_drive
.ifdef ARCTICC_BOOT_VOLUMES
    call boot_terminal_drive_alias
    testl %eax, %eax
    jz .Lcmd_path_bad
    addl $2, %esi
    pushl %esi
    movl (%eax), %ecx
    leal 4(%eax), %esi
    cld
    rep movsb
    popl %esi
    movl %edi, (%esp)
    jmp .Lcmd_path_component
.else
    jmp .Lcmd_path_bad
.endif
.Lcmd_path_primary_drive:
    addl $2, %esi
.Lcmd_path_form:
    cld
    cmpl %ebp, %esi
    je .Lcmd_path_relative
    cmpb $47, (%esi)
    je .Lcmd_path_root
    cmpb $92, (%esi)
    je .Lcmd_path_root
.Lcmd_path_relative:
    pushl %esi
    movl CMD_CWD, %ecx
    movl $(CMD_CWD + 4), %esi
    rep movsb
    popl %esi
    jmp .Lcmd_path_component
.Lcmd_path_root:
    movb $47, (%edi)
    incl %edi
.Lcmd_path_component:
    cmpl %ebp, %esi
    je .Lcmd_path_done
    cmpb $47, (%esi)
    je .Lcmd_path_separator
    cmpb $92, (%esi)
    je .Lcmd_path_separator
    movl %esi, %edx
.Lcmd_path_scan:
    cmpl %ebp, %esi
    je .Lcmd_path_part
    movb (%esi), %al
    cmpb $47, %al
    je .Lcmd_path_part
    cmpb $92, %al
    je .Lcmd_path_part
    call .Lcmd_check_name_byte
    jc .Lcmd_path_bad
    incl %esi
    jmp .Lcmd_path_scan
.Lcmd_path_separator:
    incl %esi
    jmp .Lcmd_path_component
.Lcmd_path_part:
    movl %esi, %ecx
    subl %edx, %ecx
    cmpl $1, %ecx
    jne .Lcmd_path_parent_check
    cmpb $46, (%edx)
    je .Lcmd_path_component
    jmp .Lcmd_path_append
.Lcmd_path_parent_check:
    cmpl $2, %ecx
    jne .Lcmd_path_append
    cmpw $0x2e2e, (%edx)
    jne .Lcmd_path_append
    movl (%esp), %eax
.Lcmd_path_remove:
    cmpl %eax, %edi
    jbe .Lcmd_path_component
    decl %edi
    cmpb $47, (%edi)
    jne .Lcmd_path_remove
    jmp .Lcmd_path_component
.Lcmd_path_append:
    leal 5(%ebx), %eax
    cmpl %eax, %edi
    je .Lcmd_path_append_bytes
    movb $47, (%edi)
    incl %edi
.Lcmd_path_append_bytes:
    leal (%edi,%ecx), %eax
    subl %ebx, %eax
    cmpl $(4 + FS_PATH_MAX), %eax
    ja .Lcmd_path_bad
    pushl %esi
    movl %edx, %esi
    rep movsb
    popl %esi
    jmp .Lcmd_path_component
.Lcmd_path_done:
    movb $0, (%edi)
    leal 4(%ebx), %esi
    movl %edi, %ecx
    subl %esi, %ecx
    movl %ecx, (%ebx)
    call .Lfs_validate_path
    jmp .Lcmd_path_return
.Lcmd_path_bad:
    xorl %eax, %eax
.Lcmd_path_return:
    addl $4, %esp
    popl %edi
    popl %ebp
    popl %ebx
    ret

# Append exactly one basename to the first EAX bytes of PATH_B. ESI/ECX is
# the name, so REN cannot leave the original parent using either slash style.
.Lcmd_append_basename:
    testl %ecx, %ecx
    jz .Lcmd_false
    pushl %ebx
    movl %eax, %edx
    xorl %ebx, %ebx
.Lcmd_basename_byte:
    movb (%esi,%ebx), %al
    cmpb $47, %al
    je .Lcmd_basename_bad
    cmpb $92, %al
    je .Lcmd_basename_bad
    call .Lcmd_check_name_byte
    jc .Lcmd_basename_bad
    incl %ebx
    cmpl %ecx, %ebx
    jb .Lcmd_basename_byte
    leal (%edx,%ecx), %eax
    cmpl $1, %edx
    je .Lcmd_basename_length
    incl %eax
.Lcmd_basename_length:
    cmpl $FS_PATH_MAX, %eax
    ja .Lcmd_basename_bad
    movl %eax, CMD_PATH_B
    leal CMD_PATH_B + 4(%edx), %edi
    cmpl $1, %edx
    je .Lcmd_basename_copy
    movb $47, (%edi)
    incl %edi
.Lcmd_basename_copy:
    cld
    rep movsb
    movb $0, (%edi)
    movl $(CMD_PATH_B + 4), %esi
    movl CMD_PATH_B, %ecx
    call .Lfs_validate_path
    popl %ebx
    ret
.Lcmd_basename_bad:
    popl %ebx
.Lcmd_false:
    xorl %eax, %eax
    ret

# Reserved CMD syntax has no filename expansion or device interpretation.
.Lcmd_check_name_byte:
    cmpb $34, %al
    je .Lcmd_reserved_byte
    cmpb $42, %al
    je .Lcmd_reserved_byte
    cmpb $58, %al
    je .Lcmd_reserved_byte
    cmpb $60, %al
    jb .Lcmd_normal_byte
    cmpb $63, %al
    jbe .Lcmd_reserved_byte
    cmpb $124, %al
    je .Lcmd_reserved_byte
.Lcmd_normal_byte:
    clc
    ret
.Lcmd_reserved_byte:
    stc
    ret

.Lcmd_open_and_find_a:
    call .Lfs_open
    testl %eax, %eax
    jz .Lcmd_find_no_storage
    movl CMD_PATH_A, %ecx
    movl $(CMD_PATH_A + 4), %esi
    call .Lfs_find
    xorl %edx, %edx
    ret
.Lcmd_find_no_storage:
    movl $1, %edx
    ret

.Lcmd_open_file_a:
    call .Lcmd_open_and_find_a
    testl %eax, %eax
    jz .Lcmd_open_file_done
    call .Lfs_resolve_file
    xorl %edx, %edx
.Lcmd_open_file_done:
    ret

.Lcmd_write_file:
    pushl $CMD_PAYLOAD
    pushl $BOOT_TEXT
    pushl %eax
    pushl $BOOT_TEXT
    call boot_fs_write_text
    addl $16, %esp
    ret

# Return the working directory in a fixed display buffer with DOS separators.
.Lcmd_format_cwd:
    movl CMD_CWD, %edx
    xorl %ecx, %ecx
    movw $0x3a43, CMD_DISPLAY
.Lcmd_format_cwd_byte:
    movb CMD_CWD + 4(%ecx), %al
    cmpb $47, %al
    jne .Lcmd_format_cwd_store
    movb $92, %al
.Lcmd_format_cwd_store:
    movb %al, CMD_DISPLAY + 2(%ecx)
    incl %ecx
    cmpl %edx, %ecx
    jb .Lcmd_format_cwd_byte
    addl $2, %ecx
    movl $CMD_DISPLAY, %esi
    ret

boot_terminal_write_prompt:
    pushl %esi
    call .Lcmd_format_cwd
    movb $62, (%esi,%ecx)
    incl %ecx
    call boot_terminal_write
    popl %esi
    ret

.Lcmd_write_z:
    call .Lcmd_text_length
    jmp boot_terminal_write
.Lcmd_write_error_z:
    call .Lcmd_text_length
    jmp boot_terminal_pipeline_diagnostic
.Lcmd_text_length:
    xorl %ecx, %ecx
.Lcmd_write_z_length:
    cmpb $0, (%esi,%ecx)
    je .Lcmd_write_z_done
    incl %ecx
    jmp .Lcmd_write_z_length
.Lcmd_write_z_done:
    ret

.balign 4
.Lcmd_table:
    cmd_entry help, help
    cmd_entry usage, help
    cmd_entry echo, echo
    cmd_entry echo_dot, empty_echo
    cmd_entry ver, ver
    cmd_entry cls, cls
    cmd_entry exit, exit
    cmd_entry dir, dir
    cmd_entry cd, cd
    cmd_entry chdir, cd
    cmd_entry drive, cd
    cmd_entry md, mkdir
    cmd_entry mkdir, mkdir
    cmd_entry rd, rmdir
    cmd_entry rmdir, rmdir
    cmd_entry type, type
    cmd_entry more, more
    cmd_entry find, find
    cmd_entry copy, copy
    cmd_entry move, move
    cmd_entry ren, ren
    cmd_entry rename, ren
    cmd_entry del, del
    cmd_entry erase, del
.Lcmd_table_end:
.Lcmd_name_help:     .asciz "help"
.Lcmd_name_usage:    .asciz "/?"
.Lcmd_name_echo:     .asciz "echo"
.Lcmd_name_echo_dot: .asciz "echo."
.Lcmd_name_ver:      .asciz "ver"
.Lcmd_name_cls:      .asciz "cls"
.Lcmd_name_exit:     .asciz "exit"
.Lcmd_name_dir:      .asciz "dir"
.Lcmd_name_cd:       .asciz "cd"
.Lcmd_name_chdir:    .asciz "chdir"
.Lcmd_name_drive:    .asciz "c:"
.Lcmd_name_md:       .asciz "md"
.Lcmd_name_mkdir:    .asciz "mkdir"
.Lcmd_name_rd:       .asciz "rd"
.Lcmd_name_rmdir:    .asciz "rmdir"
.Lcmd_name_type:     .asciz "type"
.Lcmd_name_more:     .asciz "more"
.Lcmd_name_find:     .asciz "find"
.Lcmd_name_copy:     .asciz "copy"
.Lcmd_name_move:     .asciz "move"
.Lcmd_name_ren:      .asciz "ren"
.Lcmd_name_rename:   .asciz "rename"
.Lcmd_name_del:      .asciz "del"
.Lcmd_name_erase:    .asciz "erase"
.Lcmd_option_b:      .asciz "/b"
.Lcmd_option_d:      .asciz "/d"
.Lcmd_option_i:      .asciz "/i"

.Lcmd_m_help:
    .ascii "ArcticC OS command shell\n"
    .ascii "HELP  VER  CLS  EXIT  ECHO text [> file]\n"
    .ascii "DIR [/B] [path]  CD [/D] [path]  MD path  RD path\n"
    .ascii "TYPE file  COPY source dest  MOVE source dest\n"
    .ascii "REN source newname  DEL file  FIND [/I] \"text\" [file]\n"
    .ascii "MORE [file]  command | FIND \"text\" | MORE\n"
.ifdef ARCTICC_BOOT_CMD_EXTRAS
    .ascii "DATE [/T]  TIME [/T]  VOL [C:]  REM text\n"
.endif
.ifdef ARCTICC_BOOT_SESSION
    .ascii "PUSHD path  POPD  HOSTNAME  SORT [/R] [file]\n"
.endif
.ifdef ARCTICC_BOOT_COMMAND_FILES
    .ascii "TREE [path] [/F] [/A]  FC [/C] file1 file2\n"
    .ascii "FINDSTR [/I] [/L] [/N] [/V] pattern [file]\n"
    .ascii "FINDSTR /C:\"literal text\" [file] uses a quoted literal.\n"
.endif
.ifdef ARCTICC_BOOT_COMMAND_STORAGE
    .ascii "COMP file1 file2  REPLACE /Y source destination\n"
    .ascii "XCOPY source destination [/S] [/E]  CHKDSK [C:]\n"
    .ascii "ROBOCOPY source-dir destination-dir [/S] [/E] [/L]\n"
    .ascii "RECOVER file (read-only)\n"
.endif
.ifdef ARCTICC_BOOT_ATTRIBUTES
    .ascii "ATTRIB [+R|-R] [+A|-A] [file]\n"
    .ascii "FSUTIL VOLUME DISKFREE C:  FSUTIL FSINFO VOLUMEINFO C:\n"
.endif
.ifdef ARCTICC_BOOT_ACL
    .ascii "ICACLS file [/DENY Everyone:W|/REMOVE:D Everyone]\n"
    .ascii "CACLS file [/E /P Everyone:R|F]\n"
.endif
.ifdef ARCTICC_BOOT_COMPACT
    .ascii "COMPACT [/C|/U] file (ArcticFS v2 compression)\n"
.endif
.ifdef ARCTICC_BOOT_LINKS
    .ascii "MKLINK link target (ArcticFS v2 file link)\n"
.endif
.ifdef ARCTICC_BOOT_ENVIRONMENT
    .ascii "SET [name[=value]]  SETLOCAL  ENDLOCAL\n"
.endif
.ifdef ARCTICC_BOOT_COMMAND_SYSTEM
    .ascii "SYSTEMINFO  PATH  VERIFY [ON|OFF]\n"
    .ascii "SHUTDOWN /S /T 0 or SHUTDOWN /R /T 0\n"
.endif
.ifdef ARCTICC_BOOT_VOLUMES
    .ascii "SUBST [X: path|X: /D]  DISKPART /S file\n"
    .ascii "LABEL [C: [name|/D]]  FORMAT C: /Q /Y (private guest volume)\n"
.endif
.ifdef ARCTICC_BOOT_BOOT_POLICY
    .ascii "BCDEDIT /ENUM  BCDEDIT /TIMEOUT N\n"
    .ascii "CHKNTFS C:  CHKNTFS /C C:  CHKNTFS /X C:  CHKNTFS /D\n"
.endif
.ifdef ARCTICC_BOOT_GUEST_POLICY
    .ascii "CONVERT C: /FS:ARCTICFS2  GPRESULT /R [/SCOPE COMPUTER|USER]\n"
.endif
.ifdef ARCTICC_BOOT_PRESENTATION
    .ascii "COLOR [hex]  PROMPT [text]  TITLE [text]  PAUSE\n"
    .ascii "DOSKEY /HISTORY  CHCP [65001]  MODE [CON]\n"
.endif
.ifdef ARCTICC_BOOT_DEVICES
    .ascii "DRIVERQUERY [/V] [/FO TABLE|LIST|CSV] [/NH]\n"
    .ascii "PRINT [file]  PRINT /D:COM1 file  PRINT /C job-id  PRINT /FLUSH\n"
.endif
.ifdef ARCTICC_BOOT_COMMAND_NETWORK
    .ascii "PCI LIST  NET DHCP  NET IP  NET ECHO IPv4 port\n"
    .ascii "AHCI PROBE  Identify a SATA disk and test a read\n"
    .ascii "HTTP GET http://IPv4[:port]/path\n"
    .ascii "UPDATE CHECK | DOWNLOAD | STATUS | DISCARD\n"
    .ascii "WIFI LIST  WIFI IDENTIFY [USB] vendor:device  USB LIST\n"
    .ascii "WIFI PROBE  WIFI INSPECT frame-hex\n"
    .ascii "WIFI NATIVE ETSI  WIFI NATIVE OFF  WIFI NATIVE STATUS\n"
.endif
.ifdef ARCTICC_BOOT_PROCESSES
    .ascii "PROC LIST  PROC RUN name-or-file.acapp [--background]  PROC PS  PROC STOP pid\n"
    .ascii "PROC INSTALL file.acapp bytes  PROC DATA hex  PROC COMMIT  PROC CANCEL\n"
    .ascii "PROC RECEIVE file.acapp\n"
.endif
.ifdef ARCTICC_BOOT_MANAGEMENT
    .ascii "BREAK [ON|OFF]  WMIC OS|LOGICALDISK GET [property,...] [/VALUE]\n"
.endif
.ifdef ARCTICC_BOOT_JOBS
    .ascii "TASKLIST  TASKKILL [/F] /PID id\n"
    .ascii "SCHTASKS /CREATE /TN name /TR script.bat [/SC ONCE /ST HH:mm] [/F]\n"
    .ascii "SCHTASKS /QUERY [/TN name]  SCHTASKS /RUN|/END|/DELETE /TN name\n"
.endif
.ifdef ARCTICC_BOOT_SERVICES
    .ascii "SC CREATE name BINPATH= script.bat  SC QUERY [name]\n"
    .ascii "SC START|STOP|DELETE name (local guest script services)\n"
.endif
.ifdef ARCTICC_BOOT_OPENFILES
    .ascii "OPENFILES /QUERY\n"
.endif
.ifdef ARCTICC_BOOT_BATCH_CONTROL
    .ascii "IF [/I] [NOT] text1==text2 command\n"
    .ascii "IF [NOT] EXIST path command  IF [NOT] DEFINED name command\n"
    .ascii "IF condition (command) ELSE (command)\n"
    .ascii "FOR %i IN (items) DO command (use %%i in batch files)\n"
    .ascii "FOR /L %i IN (start,step,end) DO command\n"
.endif
.ifdef ARCTICC_BOOT_BATCH
    .ascii "CALL script.bat  GOTO label\n"
.endif
.ifdef ARCTICC_BOOT_INVOCATION
    .ascii "CMD /C command  CMD /K command  SHIFT [/n] (batch only)\n"
.endif
.ifdef ARCTICC_BOOT_ASSOCIATIONS
    .ascii "ASSOC [.ext[=type]]  FTYPE [type[=command]]\n"
    .ascii "START /WAIT guest-file [arguments]\n"
.endif
    .asciz "Use quotes around paths containing spaces. C: is the guest drive.\n"
.Lcmd_m_version: .asciz "ArcticC OS [ArcticFS command shell]\n"
.Lcmd_m_echo_status: .asciz "ECHO is on.\n"
.Lcmd_m_unknown: .asciz "Unknown command. Type HELP for supported commands.\n"
.Lcmd_m_bad_arguments: .asciz "Invalid command argument or path. Type HELP for syntax.\n"
.Lcmd_m_pipe_control: .asciz "CLS cannot clear the terminal from a pipeline.\n"
.Lcmd_m_no_storage: .asciz "The ArcticFS guest drive is unavailable.\n"
.Lcmd_m_not_found: .asciz "The system cannot find the file or path specified.\n"
.Lcmd_m_operation_failed: .asciz "The operation could not be completed. Check the target and free space.\n"
.Lcmd_m_destination_used: .asciz "The destination already exists.\n"
.Lcmd_m_transfer_done: .asciz "        1 file processed.\n"
.Lcmd_m_dir_prefix: .asciz "<DIR>  "
.Lcmd_m_file_prefix: .asciz "       "
.Lcmd_m_link_prefix: .asciz "<SYMLINK>  "

.balign 4
.Lcmd_args: .long 0
.Lcmd_end: .long 0
.Lcmd_line: .long 0
.Lcmd_word: .long 0
.Lcmd_word_length: .long 0
.Lcmd_find_word: .long 0
.Lcmd_find_length: .long 0
.Lcmd_cwd:
    .long 1
    .byte 47
    .zero CMD_PATH_BYTES - 5
.Lcmd_path_a: .zero CMD_PATH_BYTES
.Lcmd_path_b: .zero CMD_PATH_BYTES
.Lcmd_payload: .zero FS_TEXT_MAX + 4
.Lcmd_display: .zero FS_PATH_MAX + 4
