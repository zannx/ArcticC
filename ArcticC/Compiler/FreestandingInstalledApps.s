.section .text
.code32

# Public compositor record: three inline BOOT_TEXT values and one icon ID.
.set INSTALLED_APP_PATH, 0
.set INSTALLED_APP_NAME, 72
.set INSTALLED_APP_VERSION, 144
.set INSTALLED_APP_ICON, 176
.set INSTALLED_APP_BYTES, 180
.set INSTALLED_APPS_PREFIX_BYTES, 6      # /apps/
.set INSTALLED_APPS_SUFFIX_BYTES, 6      # .acapp
.set INSTALLED_APPS_TABLE, BOOT_LOAD_ADDRESS + (.Linstalled_apps_table - multiboot_header)
.set INSTALLED_APPS_COUNT, BOOT_LOAD_ADDRESS + (.Linstalled_apps_count - multiboot_header)
.set INSTALLED_APPS_GENERATION, BOOT_LOAD_ADDRESS + (.Linstalled_apps_generation - multiboot_header)
.set INSTALLED_APPS_READY, BOOT_LOAD_ADDRESS + (.Linstalled_apps_ready - multiboot_header)

.globl boot_installed_apps_refresh
.globl boot_installed_app_item
.globl boot_installed_app_launch
.globl boot_installed_app_remove

# Rebuild the catalogue only when ArcticFS changes. The table owns copies of
# the metadata and keys, never pointers into the mutable ATA or package buffers.
boot_installed_apps_refresh:
    cmpl $0, INSTALLED_APPS_READY
    je .Linstalled_apps_rebuild
    movl FS_CATALOG_GENERATION, %eax
    cmpl INSTALLED_APPS_GENERATION, %eax
    jne .Linstalled_apps_rebuild
    movl INSTALLED_APPS_COUNT, %eax
    ret
.Linstalled_apps_rebuild:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl $0, INSTALLED_APPS_COUNT
    call .Lfs_open
    testl %eax, %eax
    jz .Linstalled_apps_publish
    movl $FS_CATALOG, %ebx
    movl $INSTALLED_APPS_TABLE, %ebp
.Linstalled_apps_slot:
    cmpb $FS_BINARY, FS_RECORD_TYPE(%ebx)
    jne .Linstalled_apps_next
    leal FS_RECORD_PATH(%ebx), %esi
    movzbl FS_RECORD_PATH_LENGTH(%ebx), %ecx
    call .Linstalled_apps_direct_path
    testl %eax, %eax
    jz .Linstalled_apps_next
    leal INSTALLED_APP_PATH(%ebp), %edi
    call .Linstalled_apps_store_text
    leal INSTALLED_APP_PATH(%ebp), %eax
    call boot_package_load
    testl %eax, %eax
    jz .Linstalled_apps_next
    call .Linstalled_apps_read_metadata
    addl $INSTALLED_APP_BYTES, %ebp
    incl INSTALLED_APPS_COUNT
.Linstalled_apps_next:
    addl $FS_SECTOR_BYTES, %ebx
    cmpl $FS_CATALOG_END, %ebx
    jb .Linstalled_apps_slot
    cmpl $0, FS_CACHED
    jne .Linstalled_apps_publish
    movl $0, INSTALLED_APPS_COUNT
.Linstalled_apps_publish:
    movl FS_CATALOG_GENERATION, %eax
    movl %eax, INSTALLED_APPS_GENERATION
    movl $1, INSTALLED_APPS_READY
    movl INSTALLED_APPS_COUNT, %eax
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# EAX zero-based table index, returns a catalogue record or null. Refresh
# once before traversing; the snapshots are valid until the next rebuild.
boot_installed_app_item:
    cmpl INSTALLED_APPS_COUNT, %eax
    jae .Linstalled_apps_false
    imull $INSTALLED_APP_BYTES, %eax
    addl $INSTALLED_APPS_TABLE, %eax
    ret

# Require a canonical, direct, nonempty relative child name under /apps.
# ESI/ECX are a validated path span and are preserved.
.Linstalled_apps_direct_path:
    cmpl $(INSTALLED_APPS_PREFIX_BYTES + 1 + INSTALLED_APPS_SUFFIX_BYTES), %ecx
    jb .Linstalled_apps_false
    cmpl $0x7070612f, (%esi)           # /app
    jne .Linstalled_apps_false
    cmpw $0x2f73, 4(%esi)              # s/
    jne .Linstalled_apps_false
    pushl %ecx
    call .Lfs_parent_length
    cmpl $(INSTALLED_APPS_PREFIX_BYTES - 1), %ecx
    popl %ecx
    jne .Linstalled_apps_false
    jmp .Lproc_package_filename

# EBP is the destination record; PROC_PACKAGE_RUN has been fully validated.
.Linstalled_apps_read_metadata:
    cmpl $PROC_PACKAGE_METADATA_VERSION, PROC_PACKAGE_RUN + 8
    jne .Linstalled_apps_legacy_metadata
    movl PROC_PACKAGE_RUN + 12, %eax
    leal PROC_PACKAGE_RUN + PROC_PACKAGE_HEADER(%eax), %edx
    movzbl 2(%edx), %eax
    movl %eax, INSTALLED_APP_ICON(%ebp)
    movzbl (%edx), %ecx
    leal PROC_PACKAGE_METADATA_HEADER(%edx), %esi
    leal INSTALLED_APP_NAME(%ebp), %edi
    call .Linstalled_apps_store_text
    movzbl 1(%edx), %ecx
    leal INSTALLED_APP_VERSION(%ebp), %edi
    jmp .Linstalled_apps_store_text
.Linstalled_apps_legacy_metadata:
    movl $0, INSTALLED_APP_ICON(%ebp)
    movl INSTALLED_APP_PATH(%ebp), %ecx
    subl $(INSTALLED_APPS_PREFIX_BYTES + INSTALLED_APPS_SUFFIX_BYTES), %ecx
    leal INSTALLED_APP_PATH + 4 + INSTALLED_APPS_PREFIX_BYTES(%ebp), %esi
    leal INSTALLED_APP_NAME(%ebp), %edi
    call .Linstalled_apps_store_text
    movl $(BOOT_LOAD_ADDRESS + (.Linstalled_apps_unknown - multiboot_header)), %esi
    movl $(.Linstalled_apps_unknown_end - .Linstalled_apps_unknown), %ecx
    leal INSTALLED_APP_VERSION(%ebp), %edi
.Linstalled_apps_store_text:
    movl %ecx, (%edi)
    addl $4, %edi
    cld
    rep movsb
    movb $0, (%edi)
    ret

# EAX canonical BOOT_TEXT pointer. Validate the current on-disk object even
# when the visual catalogue has not yet refreshed. Symbolic links are excluded.
.Linstalled_apps_load_entry:
    pushl %ebx
    pushl %esi
    testl %eax, %eax
    jz .Linstalled_apps_load_failed
    movl %eax, %ebx
    movl $BOOT_TEXT, %edx
    call .Lfs_argument_path
    testl %eax, %eax
    jz .Linstalled_apps_load_failed
    call .Linstalled_apps_direct_path
    testl %eax, %eax
    jz .Linstalled_apps_load_failed
    pushl %ecx
    call .Lfs_open
    popl %ecx
    testl %eax, %eax
    jz .Linstalled_apps_load_failed
    call .Lfs_find
    testl %eax, %eax
    jz .Linstalled_apps_load_failed
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Linstalled_apps_load_failed
    movl %ebx, %eax
    call boot_package_load
    jmp .Linstalled_apps_load_done
.Linstalled_apps_load_failed:
    xorl %eax, %eax
.Linstalled_apps_load_done:
    popl %esi
    popl %ebx
    ret

# EAX canonical path -> PID or 0, with no terminal side effects.
boot_installed_app_launch:
    call .Linstalled_apps_load_entry
    testl %eax, %eax
    jz .Linstalled_apps_false
    movl (%eax), %ecx
    addl $4, %eax
    jmp boot_process_start_background

# EAX canonical path -> bool. Preserve permissions, other files, and any
# running instance. Compare the path to the process's owned launch name.
boot_installed_app_remove:
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebx
    call .Linstalled_apps_load_entry
    testl %eax, %eax
    jz .Linstalled_apps_remove_failed
    xorl %edi, %edi
.Linstalled_apps_process:
    movl %edi, %eax
    call boot_process_background_info
    testl %eax, %eax
    jz .Linstalled_apps_process_next
    movl (%ebx), %ecx
    cmpb $0, (%edx,%ecx)
    jne .Linstalled_apps_process_next
    pushl %edi
    movl %edx, %edi
    leal 4(%ebx), %esi
    cld
    repe cmpsb
    popl %edi
    je .Linstalled_apps_remove_failed
.Linstalled_apps_process_next:
    incl %edi
    cmpl $PROCESS_BACKGROUND_COUNT, %edi
    jb .Linstalled_apps_process
    pushl %ebx
    pushl $BOOT_TEXT
    call boot_fs_delete
    addl $8, %esp
    jmp .Linstalled_apps_remove_done
.Linstalled_apps_remove_failed:
    xorl %eax, %eax
.Linstalled_apps_remove_done:
    popl %edi
    popl %esi
    popl %ebx
    ret

.Linstalled_apps_false:
    xorl %eax, %eax
    ret

.globl boot_system_installed_app_count
.globl boot_system_installed_app_name
.globl boot_system_installed_app_version
.globl boot_system_installed_app_path
.globl boot_system_installed_app_icon
.globl boot_system_uninstall_app

boot_system_installed_app_count:
    call boot_installed_apps_refresh
    movl $BOOT_INT, %edx
    ret
boot_system_installed_app_name:
    movl $INSTALLED_APP_NAME, %eax
    jmp .Linstalled_apps_get_text
boot_system_installed_app_version:
    movl $INSTALLED_APP_VERSION, %eax
    jmp .Linstalled_apps_get_text
boot_system_installed_app_path:
    movl $INSTALLED_APP_PATH, %eax
.Linstalled_apps_get_text:
    fs_frame
    movl %eax, %ebx
    call .Linstalled_apps_get_item
    testl %eax, %eax
    jz .Lfs_return_null
    movl (%eax,%ebx), %ecx
    leal 4(%eax,%ebx), %esi
    jmp .Lfs_return_text
boot_system_installed_app_icon:
    fs_frame
    call .Linstalled_apps_get_item
    testl %eax, %eax
    jz .Lfs_return_null
    movl INSTALLED_APP_ICON(%eax), %eax
    movl $BOOT_INT, %edx
    jmp .Lfs_return
.Linstalled_apps_get_item:
    cmpl $BOOT_INT, 8(%ebp)
    jne .Linstalled_apps_false
    call boot_installed_apps_refresh
    movl 12(%ebp), %eax
    jmp boot_installed_app_item

boot_system_uninstall_app:
    fs_frame
    cmpl $BOOT_TEXT, 8(%ebp)
    jne .Lfs_return_false
    movl 12(%ebp), %eax
    call boot_installed_app_remove
    jmp .Lfs_return_bool

.Linstalled_apps_unknown: .ascii "neznana"
.Linstalled_apps_unknown_end:
.balign 4
.Linstalled_apps_ready: .long 0
.Linstalled_apps_count: .long 0
.Linstalled_apps_generation: .long 0
.Linstalled_apps_table: .zero ATA_PRIVATE_SLOTS * INSTALLED_APP_BYTES
