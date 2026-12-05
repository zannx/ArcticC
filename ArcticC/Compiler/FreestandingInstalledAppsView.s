.section .text
.code32

.set APP_VIEW, BOOT_LOAD_ADDRESS + (.Lapp_view_state - multiboot_header)
.set APP_VIEW_X, APP_VIEW + 0
.set APP_VIEW_Y, APP_VIEW + 4
.set APP_VIEW_SCREEN_X, APP_VIEW + 8
.set APP_VIEW_SCREEN_Y, APP_VIEW + 12
.set APP_VIEW_W, APP_VIEW + 16
.set APP_VIEW_H, APP_VIEW + 20
.set APP_VIEW_BG, APP_VIEW + 24
.set APP_VIEW_FG, APP_VIEW + 28
.set APP_VIEW_BAR_Y, APP_VIEW + 32
.set APP_VIEW_COUNT, APP_VIEW + 36
.set APP_VIEW_FIRST, APP_VIEW + 40
.set APP_VIEW_PICK, APP_VIEW + 44
.set APP_VIEW_CONFIRM, APP_VIEW + 48
.set boot_installed_apps_view_confirm, .Lapp_view_state + 48
.set APP_VIEW_STATUS, APP_VIEW + 52
.set APP_VIEW_GENERATION, APP_VIEW + 56
.set APP_VIEW_PATH, APP_VIEW + 60
.set APP_VIEW_TEXT, APP_VIEW + 60 + 4 + FS_PATH_MAX
.set APP_VIEW_SPACING, APP_VIEW_TEXT + 68
.set APP_VIEW_TOTAL, APP_VIEW_SPACING + 4 - APP_VIEW

.set APP_VIEW_ROWS, 4
.set APP_VIEW_ROW_TOP, 12
.set APP_VIEW_ROW_STEP, 48
.set APP_VIEW_ROW_HEIGHT, 42
.set APP_VIEW_BAR_HEIGHT, 36
.set APP_VIEW_STATUS_NONE, 0
.set APP_VIEW_STATUS_SELECT, 1
.set APP_VIEW_STATUS_CONFIRM, 2
.set APP_VIEW_STATUS_LAUNCH_FAILED, 3
.set APP_VIEW_STATUS_REMOVED, 4
.set APP_VIEW_STATUS_REMOVE_FAILED, 5
.set APP_VIEW_STATUS_CHANGED, 6

.macro app_view_rect x, y, width, height, color
    pushl \color
    pushl \height
    pushl \width
    pushl \y
    pushl \x
    call .Lapp_view_relative_fill
    addl $20, %esp
.endm

.macro app_view_text x, y, pointer, color, scale
    pushl APP_VIEW_SPACING
    pushl \scale
    pushl \color
    pushl \pointer
    pushl \y
    pushl \x
    call .Lapp_view_relative_text
    addl $24, %esp
.endm

.macro app_view_icon x, y, width, height, id
    pushl \id
    pushl \height
    pushl \width
    pushl \y
    pushl \x
    call .Lapp_view_relative_icon
    addl $20, %esp
.endm

# The graphics API adds its current screen anchor, so only add the
# widget's layout-relative coordinate here. Hit tests use the screen copy.
.Lapp_view_relative_fill:
    movl APP_VIEW_X, %eax
    addl %eax, 4(%esp)
    movl APP_VIEW_Y, %eax
    addl %eax, 8(%esp)
    jmp boot_gui_fill
.Lapp_view_relative_text:
    movl APP_VIEW_X, %eax
    addl %eax, 4(%esp)
    movl APP_VIEW_Y, %eax
    addl %eax, 8(%esp)
    jmp boot_gui_text_spaced
.Lapp_view_relative_icon:
    movl APP_VIEW_X, %eax
    addl %eax, 4(%esp)
    movl APP_VIEW_Y, %eax
    addl %eax, 8(%esp)
    jmp boot_view_draw_action_icon

boot_installed_apps_view_reset:
    movl $0, APP_VIEW_FIRST
    movl $APP_VIEW_STATUS_NONE, APP_VIEW_STATUS
.Lapp_view_clear_selection:
    movl $-1, APP_VIEW_PICK
    movl $0, APP_VIEW_PATH
    movl $0, APP_VIEW_CONFIRM
    ret

# A change to the catalog invalidates an indexed selection and any ongoing
# confirmation. A changed package at the same path must be selected afresh.
.Lapp_view_sync:
    call boot_installed_apps_refresh
    movl %eax, APP_VIEW_COUNT
    movl FS_CATALOG_GENERATION, %edx
    cmpl APP_VIEW_GENERATION, %edx
    je .Lapp_view_sync_page
    movl %edx, APP_VIEW_GENERATION
    cmpl $0, APP_VIEW_PATH
    je .Lapp_view_sync_page
    call .Lapp_view_clear_selection
    movl $APP_VIEW_STATUS_CHANGED, APP_VIEW_STATUS
.Lapp_view_sync_page:
    cmpl APP_VIEW_FIRST, %eax
    ja .Lapp_view_sync_done
    movl $0, APP_VIEW_FIRST
.Lapp_view_sync_done:
    ret

# cdecl draw(x, y, width, height, background, foreground, letter_spacing).
boot_installed_apps_view_draw:
    fs_frame
    movl 8(%ebp), %eax
    movl %eax, APP_VIEW_X
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_x - multiboot_header), %eax
    movl %eax, APP_VIEW_SCREEN_X
    movl 12(%ebp), %eax
    movl %eax, APP_VIEW_Y
    addl BOOT_LOAD_ADDRESS + (boot_gui_origin_y - multiboot_header), %eax
    movl %eax, APP_VIEW_SCREEN_Y
    movl 16(%ebp), %eax
    movl %eax, APP_VIEW_W
    movl 20(%ebp), %eax
    movl %eax, APP_VIEW_H
    subl $49, %eax
    movl %eax, APP_VIEW_BAR_Y
    movl 24(%ebp), %eax
    movl %eax, APP_VIEW_BG
    movl 28(%ebp), %eax
    movl %eax, APP_VIEW_FG
    movl 32(%ebp), %eax
    movl %eax, APP_VIEW_SPACING
    call .Lapp_view_sync
    app_view_rect $0, $0, APP_VIEW_W, APP_VIEW_H, APP_VIEW_BG

    cmpl $0, APP_VIEW_COUNT
    jne .Lapp_view_draw_rows
    app_view_text $18, $22, $(BOOT_LOAD_ADDRESS + (.Lapp_view_empty - multiboot_header)), APP_VIEW_FG, $2
    jmp .Lapp_view_draw_toolbar
.Lapp_view_draw_rows:
    movl APP_VIEW_FIRST, %ebx
    movl $APP_VIEW_ROW_TOP, %edi
.Lapp_view_draw_row_next:
    movl %ebx, %eax
    call boot_installed_app_item
    testl %eax, %eax
    jz .Lapp_view_draw_toolbar
    movl %eax, %esi
    call .Lapp_view_draw_row
    incl %ebx
    addl $APP_VIEW_ROW_STEP, %edi
    cmpl $APP_VIEW_ROW_TOP + APP_VIEW_ROWS * APP_VIEW_ROW_STEP, %edi
    jb .Lapp_view_draw_row_next

.Lapp_view_draw_toolbar:
    cmpl $0, APP_VIEW_PATH
    je .Lapp_view_draw_status
    movl $APP_VIEW_PATH, %eax
    movl $FS_PATH_MAX, %ecx
    call .Lapp_view_copy_caption
    app_view_text $18, $218, %eax, APP_VIEW_FG, $1
.Lapp_view_draw_status:
    movl APP_VIEW_STATUS, %eax
    testl %eax, %eax
    jz .Lapp_view_draw_actions
    movl BOOT_LOAD_ADDRESS + (.Lapp_view_messages - multiboot_header)(,%eax,4), %eax
    app_view_text $18, $242, %eax, APP_VIEW_FG, $1

.Lapp_view_draw_actions:
    movl $0x263e50, %edx
    cmpl $0, APP_VIEW_FIRST
    je 1f
    movl $0x245267, %edx
1:
    movl $12, %eax
    movl $112, %ecx
    movl $0, %esi
    call .Lapp_view_draw_action
    movl $0x263e50, %edx
    movl APP_VIEW_FIRST, %eax
    addl $APP_VIEW_ROWS, %eax
    cmpl APP_VIEW_COUNT, %eax
    jae 2f
    movl $0x245267, %edx
2:
    movl $132, %eax
    movl $112, %ecx
    movl $1, %esi
    call .Lapp_view_draw_action

    movl APP_VIEW_W, %eax
    subl $224, %eax
    movl $96, %ecx
    movl $0x263e50, %edx
    movl $2, %esi
    cmpl $0, APP_VIEW_PATH
    je 3f
    movl $0x146459, %edx
    cmpl $0, APP_VIEW_CONFIRM
    je 3f
    movl $0x245267, %edx
    movl $5, %esi
3:
    call .Lapp_view_draw_action
    movl APP_VIEW_W, %eax
    subl $120, %eax
    movl $108, %ecx
    movl $0x263e50, %edx
    movl $3, %esi
    cmpl $0, APP_VIEW_PATH
    je 4f
    movl $0x773c45, %edx
    cmpl $0, APP_VIEW_CONFIRM
    je 4f
    movl $0x943d49, %edx
    movl $4, %esi
4:
    call .Lapp_view_draw_action
    jmp .Lfs_return

# EAX relative X, ECX width, EDX fill, ESI built-in action icon index.
.Lapp_view_draw_action:
    pushl %eax
    pushl %ecx
    app_view_rect %eax, APP_VIEW_BAR_Y, %ecx, $APP_VIEW_BAR_HEIGHT, %edx
    popl %ecx
    popl %eax
    app_view_icon %eax, APP_VIEW_BAR_Y, %ecx, $APP_VIEW_BAR_HEIGHT, %esi
    ret

# EBX index, EDI row Y, ESI validated catalog record.
.Lapp_view_draw_row:
    movl $0x203a52, %edx
    cmpl APP_VIEW_PICK, %ebx
    jne .Lapp_view_draw_row_box
    movl $0x2d5a70, %edx
.Lapp_view_draw_row_box:
    movl APP_VIEW_W, %ecx
    subl $24, %ecx
    app_view_rect $12, %edi, %ecx, $APP_VIEW_ROW_HEIGHT, %edx
    movl INSTALLED_APP_ICON(%esi), %eax
    xorl %ecx, %ecx
    cmpl $3, %eax
    cmova %ecx, %eax
    movl BOOT_LOAD_ADDRESS + (.Lapp_view_icon_colors - multiboot_header)(,%eax,4), %ecx
    addl $6, %eax
    pushl %eax
    leal 6(%edi), %edx
    app_view_rect $20, %edx, $30, $30, %ecx
    popl %eax
    leal 6(%edi), %edx
    app_view_icon $20, %edx, $30, $30, %eax

    movl APP_VIEW_W, %eax
    subl $190, %eax
    xorl %edx, %edx
    movl $12, %ecx
    divl %ecx
    movl %eax, %ecx
    leal INSTALLED_APP_NAME(%esi), %eax
    call .Lapp_view_copy_caption
    leal 13(%edi), %edx
    app_view_text $60, %edx, %eax, APP_VIEW_FG, $2
    leal INSTALLED_APP_VERSION(%esi), %eax
    movl $20, %ecx
    call .Lapp_view_copy_caption
    movl APP_VIEW_W, %ecx
    subl $130, %ecx
    leal 17(%edi), %edx
    app_view_text %ecx, %edx, %eax, APP_VIEW_FG, $1
    ret

# EAX byte-counted guest UTF-8 and ECX available glyph cells. Copy complete
# characters to a private 65-byte ASCIIZ painter buffer.
.Lapp_view_copy_caption:
    pushl %esi
    pushl %edi
    movl %eax, %esi
    cld
    lodsl
    movl $64, %edx
    cmpl %edx, %eax
    cmoval %edx, %eax
    leal (%esi,%eax), %edx
    movl $APP_VIEW_TEXT, %edi
.Lapp_view_caption_character:
    cmpl %edx, %esi
    jae .Lapp_view_caption_done
    testl %ecx, %ecx
    jz .Lapp_view_caption_done
    decl %ecx
    movsb
.Lapp_view_caption_continuation:
    cmpl %edx, %esi
    jae .Lapp_view_caption_done
    movb (%esi), %al
    andb $0xc0, %al
    cmpb $0x80, %al
    jne .Lapp_view_caption_character
    movsb
    jmp .Lapp_view_caption_continuation
.Lapp_view_caption_done:
    movb $0, (%edi)
    movl $APP_VIEW_TEXT, %eax
    popl %edi
    popl %esi
    ret

# EAX mouse X, EDX mouse Y. Return 1 handled, 2 repaint, 3 close after launch.
boot_installed_apps_view_press:
    pushl %edx
    pushl %eax
    call .Lapp_view_press
    addl $8, %esp
    ret
.Lapp_view_press:
    fs_frame
    call .Lapp_view_sync
    movl 8(%ebp), %ebx
    subl APP_VIEW_SCREEN_X, %ebx
    movl 12(%ebp), %edi
    subl APP_VIEW_SCREEN_Y, %edi
    cmpl APP_VIEW_BAR_Y, %edi
    jb .Lapp_view_hit_row
    movl APP_VIEW_BAR_Y, %eax
    addl $APP_VIEW_BAR_HEIGHT, %eax
    cmpl %eax, %edi
    jae .Lapp_view_press_handled
    cmpl $12, %ebx
    jb .Lapp_view_press_handled
    cmpl $124, %ebx
    jb .Lapp_view_hit_prev
    cmpl $132, %ebx
    jb .Lapp_view_press_handled
    cmpl $244, %ebx
    jb .Lapp_view_hit_next
    movl APP_VIEW_W, %eax
    subl %ebx, %eax
    cmpl $224, %eax
    ja .Lapp_view_press_handled
    cmpl $128, %eax
    ja .Lapp_view_hit_launch
    cmpl $120, %eax
    ja .Lapp_view_press_handled
    cmpl $12, %eax
    ja .Lapp_view_hit_remove
    jmp .Lapp_view_press_handled

.Lapp_view_hit_row:
    cmpl $12, %ebx
    jb .Lapp_view_press_handled
    movl APP_VIEW_W, %eax
    subl $12, %eax
    cmpl %eax, %ebx
    jae .Lapp_view_press_handled
    movl %edi, %eax
    subl $APP_VIEW_ROW_TOP, %eax
    cmpl $APP_VIEW_ROWS * APP_VIEW_ROW_STEP, %eax
    jae .Lapp_view_press_handled
    xorl %edx, %edx
    movl $APP_VIEW_ROW_STEP, %ecx
    divl %ecx
    cmpl $APP_VIEW_ROW_HEIGHT, %edx
    jae .Lapp_view_press_handled
    addl APP_VIEW_FIRST, %eax
    movl %eax, %ebx
    call boot_installed_app_item
    testl %eax, %eax
    jz .Lapp_view_press_handled
    movl %ebx, APP_VIEW_PICK
    movl $0, APP_VIEW_CONFIRM
    movl $APP_VIEW_STATUS_NONE, APP_VIEW_STATUS
    leal INSTALLED_APP_PATH(%eax), %esi
    movl (%esi), %ecx
    addl $4, %ecx
    movl $APP_VIEW_PATH, %edi
    cld
    rep movsb
    jmp .Lapp_view_press_redraw
.Lapp_view_hit_prev:
    cmpl $0, APP_VIEW_FIRST
    je .Lapp_view_press_handled
    subl $APP_VIEW_ROWS, APP_VIEW_FIRST
    jmp .Lapp_view_changed_page
.Lapp_view_hit_next:
    movl APP_VIEW_FIRST, %eax
    addl $APP_VIEW_ROWS, %eax
    cmpl APP_VIEW_COUNT, %eax
    jae .Lapp_view_press_handled
    movl %eax, APP_VIEW_FIRST
.Lapp_view_changed_page:
    call .Lapp_view_clear_selection
    movl $APP_VIEW_STATUS_NONE, APP_VIEW_STATUS
    jmp .Lapp_view_press_redraw
.Lapp_view_hit_launch:
    cmpl $0, APP_VIEW_PATH
    je .Lapp_view_press_select
    cmpl $0, APP_VIEW_CONFIRM
    jne .Lapp_view_press_cancel
    movl $APP_VIEW_PATH, %eax
    call boot_installed_app_launch
    testl %eax, %eax
    jz .Lapp_view_launch_failed
    movl $(BOOT_LOAD_ADDRESS + (.Lapp_view_trace_launched - multiboot_header)), %esi
    movl $(.Lapp_view_trace_launched_end - .Lapp_view_trace_launched), %ecx
    call boot_write_bytes
    call boot_write_int
    movb $10, %al
    call boot_write_byte
    movl $3, %eax
    jmp .Lfs_return
.Lapp_view_launch_failed:
    movl $APP_VIEW_STATUS_LAUNCH_FAILED, APP_VIEW_STATUS
    jmp .Lapp_view_press_redraw
.Lapp_view_press_cancel:
    movl $0, APP_VIEW_CONFIRM
    movl $APP_VIEW_STATUS_NONE, APP_VIEW_STATUS
    jmp .Lapp_view_press_redraw
.Lapp_view_hit_remove:
    cmpl $0, APP_VIEW_PATH
    je .Lapp_view_press_select
    cmpl $0, APP_VIEW_CONFIRM
    jne .Lapp_view_remove_selected
    movl $1, APP_VIEW_CONFIRM
    movl $APP_VIEW_STATUS_CONFIRM, APP_VIEW_STATUS
    jmp .Lapp_view_press_redraw
.Lapp_view_remove_selected:
    movl $0, APP_VIEW_CONFIRM
    movl $APP_VIEW_PATH, %eax
    call boot_installed_app_remove
    testl %eax, %eax
    jz .Lapp_view_remove_failed
    call .Lapp_view_clear_selection
    movl $APP_VIEW_STATUS_REMOVED, APP_VIEW_STATUS
    movl $(BOOT_LOAD_ADDRESS + (.Lapp_view_trace_removed - multiboot_header)), %esi
    movl $(.Lapp_view_trace_removed_end - .Lapp_view_trace_removed), %ecx
    call boot_write_bytes
    jmp .Lapp_view_press_redraw
.Lapp_view_remove_failed:
    movl $APP_VIEW_STATUS_REMOVE_FAILED, APP_VIEW_STATUS
    jmp .Lapp_view_press_redraw
.Lapp_view_press_select:
    movl $APP_VIEW_STATUS_SELECT, APP_VIEW_STATUS
.Lapp_view_press_redraw:
    movl $2, %eax
    jmp .Lfs_return
.Lapp_view_press_handled:
    movl $1, %eax
    jmp .Lfs_return

.Lapp_view_empty: .asciz "Ni nameščenih aplikacij."
.Lapp_view_select: .asciz "Najprej izberi aplikacijo."
.Lapp_view_confirm: .asciz "Odstrani izbrani paket?"
.Lapp_view_launch_failed_text: .asciz "Zagon ni uspel. Preveri paket in prosta procesna mesta."
.Lapp_view_removed: .asciz "Aplikacija je odstranjena."
.Lapp_view_remove_failed_text: .asciz "Odstranitev ni uspela. Zapri aplikacijo in preveri dovoljenja."
.Lapp_view_changed: .asciz "Seznam se je spremenil. Ponovno izberi aplikacijo."
.Lapp_view_trace_launched: .ascii "GUI installed app launched: "
.Lapp_view_trace_launched_end:
.Lapp_view_trace_removed: .ascii "GUI installed app removed\n"
.Lapp_view_trace_removed_end:
.balign 4
.Lapp_view_icon_colors:
    .long 0x34647a, 0x176c52, 0x68498a, 0x925930
.Lapp_view_messages:
    .long 0
    .long BOOT_LOAD_ADDRESS + (.Lapp_view_select - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lapp_view_confirm - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lapp_view_launch_failed_text - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lapp_view_removed - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lapp_view_remove_failed_text - multiboot_header)
    .long BOOT_LOAD_ADDRESS + (.Lapp_view_changed - multiboot_header)
.Lapp_view_state: .zero APP_VIEW_TOTAL
