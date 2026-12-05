.section .text
.code32

.globl boot_gui_zoom_load_preference
.globl boot_gui_zoom_save_preference

.ifdef ARCTICC_BOOT_DRIVER_STORAGE
.set ZOOM_PREFERENCE_PATH, BOOT_LOAD_ADDRESS + (.Lzoom_preference_path - multiboot_header)
.set ZOOM_SYSTEM_DIRECTORY, BOOT_LOAD_ADDRESS + (.Lzoom_system_directory - multiboot_header)
.set ZOOM_SETTINGS_DIRECTORY, BOOT_LOAD_ADDRESS + (.Lzoom_settings_directory - multiboot_header)
.set ZOOM_PREFERENCE_VERSION, 0x31305a41 # AZ01

boot_gui_zoom_load_preference:
    call boot_fs_available
    testl %eax, %eax
    jz .Lzoom_preference_return
    call .Lzoom_preference_read
    testl %eax, %eax
    jz .Lzoom_preference_return
    jmp boot_gui_zoom_apply

boot_gui_zoom_save_preference:
    pushl %esi
    pushl %edi
    movl BOOT_LOAD_ADDRESS + (boot_gui_zoom_percent - multiboot_header), %edi
    call boot_fs_available
    testl %eax, %eax
    jz .Lzoom_preference_saved
    movl $ZOOM_SYSTEM_DIRECTORY, %eax
    call .Lzoom_preference_ensure_directory
    testl %eax, %eax
    jz .Lzoom_preference_saved
    movl $ZOOM_SETTINGS_DIRECTORY, %eax
    call .Lzoom_preference_ensure_directory
    testl %eax, %eax
    jz .Lzoom_preference_saved

    movl $ZOOM_PREFERENCE_PATH, %eax
    call .Lzoom_preference_find
    testl %eax, %eax
    jz .Lzoom_preference_write
    # Leave unrelated files and links at the settings path alone.
    call .Lzoom_preference_read
    testl %eax, %eax
    jz .Lzoom_preference_saved
    cmpl %edi, %eax
    je .Lzoom_preference_saved
.Lzoom_preference_write:
    movl $(BOOT_LOAD_ADDRESS + (.Lzoom_preference_100 - multiboot_header)), %eax
    cmpl $85, %edi
    jne .Lzoom_preference_try_75
    movl $(BOOT_LOAD_ADDRESS + (.Lzoom_preference_85 - multiboot_header)), %eax
    jmp .Lzoom_preference_store
.Lzoom_preference_try_75:
    cmpl $75, %edi
    jne .Lzoom_preference_store
    movl $(BOOT_LOAD_ADDRESS + (.Lzoom_preference_75 - multiboot_header)), %eax
.Lzoom_preference_store:
    pushl %eax
    pushl $BOOT_TEXT
    pushl $ZOOM_PREFERENCE_PATH
    pushl $BOOT_TEXT
    call boot_fs_write_text
    addl $16, %esp
.Lzoom_preference_saved:
    popl %edi
    popl %esi
.Lzoom_preference_return:
    ret

.Lzoom_preference_read:
    pushl %esi
    movl $ZOOM_PREFERENCE_PATH, %eax
    call .Lzoom_preference_find
    testl %eax, %eax
    jz .Lzoom_preference_invalid
    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
    jne .Lzoom_preference_invalid
    pushl $ZOOM_PREFERENCE_PATH
    pushl $BOOT_TEXT
    call boot_fs_read_text
    addl $8, %esp
    cmpl $BOOT_TEXT, %edx
    jne .Lzoom_preference_invalid
    cmpl $8, (%eax)
    jne .Lzoom_preference_invalid
    cmpl $ZOOM_PREFERENCE_VERSION, 4(%eax)
    jne .Lzoom_preference_invalid
    movl 8(%eax), %ecx
    movl $75, %eax
    cmpl $0x0a353730, %ecx # 075 and LF
    je .Lzoom_preference_read_done
    movl $85, %eax
    cmpl $0x0a353830, %ecx # 085 and LF
    je .Lzoom_preference_read_done
    movl $100, %eax
    cmpl $0x0a303031, %ecx # 100 and LF
    je .Lzoom_preference_read_done
.Lzoom_preference_invalid:
    xorl %eax, %eax
.Lzoom_preference_read_done:
    popl %esi
    ret

.Lzoom_preference_find:
    movl (%eax), %ecx
    leal 4(%eax), %esi
    jmp .Lfs_find

.Lzoom_preference_ensure_directory:
    pushl %eax
    call .Lzoom_preference_find
    testl %eax, %eax
    jz .Lzoom_preference_create_directory
    addl $4, %esp
    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
    sete %al
    movzbl %al, %eax
    ret
.Lzoom_preference_create_directory:
    pushl $BOOT_TEXT
    call boot_fs_create_directory
    addl $8, %esp
    ret

.balign 4
.Lzoom_system_directory:
    .long .Lzoom_system_directory_end - .Lzoom_system_directory - 4
    .ascii "/sistem"
.Lzoom_system_directory_end:
.Lzoom_settings_directory:
    .long .Lzoom_settings_directory_end - .Lzoom_settings_directory - 4
    .ascii "/sistem/nastavitve"
.Lzoom_settings_directory_end:
.Lzoom_preference_path:
    .long .Lzoom_preference_path_end - .Lzoom_preference_path - 4
    .ascii "/sistem/nastavitve/povecava"
.Lzoom_preference_path_end:
.Lzoom_preference_75:
    .long 8
    .ascii "AZ01075\n"
.Lzoom_preference_85:
    .long 8
    .ascii "AZ01085\n"
.Lzoom_preference_100:
    .long 8
    .ascii "AZ01100\n"
.else
boot_gui_zoom_load_preference:
boot_gui_zoom_save_preference:
    ret
.endif
