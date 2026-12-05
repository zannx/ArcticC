.section .text
.code32

# One private versioned binary record per editor window. ArcticFS stages and
# verifies a spare bank before publishing it, so interruption leaves a prior
# complete snapshot. Only dirty tabs carry text; clean tabs refer to saved files.
.set NOTE_SESSION_MAGIC, 0x31534e41  # ANS1
.set NOTE_SESSION_MAX_TABS, 6
.set NOTE_SESSION_SCRATCH, BOOT_LOAD_ADDRESS + (.Lnote_session_scratch - multiboot_header)
.set NOTE_SESSION_HEADER, 28
.set NOTE_SESSION_ROW, 24 + FS_PATH_MAX + GUI_EDIT_BYTE_LIMIT
.set NOTE_SESSION_CAPACITY, NOTE_SESSION_HEADER + NOTE_SESSION_MAX_TABS * NOTE_SESSION_ROW

# Descriptor generated from the view's stable route and independent ordinal.
.set NOTE_SESSION_ID_LOW, 0
.set NOTE_SESSION_ID_HIGH, 4
.set NOTE_SESSION_PATH, 8
.set NOTE_SESSION_SLOT_COUNT, 12
.set NOTE_SESSION_OPEN_PTR, 16
.set NOTE_SESSION_DIRTY_PTR, 20
.set NOTE_SESSION_ACTIVE_PTR, 24
.set NOTE_SESSION_DOCUMENTS, 28
.set NOTE_SESSION_PATHS, 32
.set NOTE_SESSION_OWNED_PTR, 36

.set NOTE_SESSION_OPEN, 16
.set NOTE_SESSION_DIRTY, 20
.set NOTE_SESSION_ACTIVE, 24
.set NOTE_SESSION_ROW_PATH, 0
.set NOTE_SESSION_ROW_TEXT, 4 + FS_PATH_MAX
.set NOTE_SESSION_ROW_CURSOR, 8 + FS_PATH_MAX + GUI_EDIT_BYTE_LIMIT
.set NOTE_SESSION_ROW_ANCHOR, NOTE_SESSION_ROW_CURSOR + 4
.set NOTE_SESSION_ROW_FLAGS, NOTE_SESSION_ROW_CURSOR + 8
.set NOTE_SESSION_ROW_ZOOM, NOTE_SESSION_ROW_CURSOR + 12

.set NOTE_SESSION_CONTEXT, -16
.set NOTE_SESSION_SLOT, -20
.set NOTE_SESSION_ROW_PTR, -24

.globl boot_gui_notepad_session_save
.globl boot_gui_notepad_session_restore

.if NOTE_SESSION_CAPACITY > FS_BINARY_MAX
    .error "Notepad session exceeds the ArcticFS binary record capacity"
.endif

# EAX is the generated descriptor. Avoid touching competing files or links
# at the reserved path, and delete an old recovery record when the last tab
# is explicitly saved or discarded.
boot_gui_notepad_session_save:
    fs_frame 12
    movl %eax, %ebx
    movl NOTE_SESSION_DIRTY_PTR(%ebx), %eax
    cmpl $0, (%eax)
    jne .Lnote_session_save_dirty
    movl NOTE_SESSION_OWNED_PTR(%ebx), %eax
    cmpl $0, (%eax)
    je .Lnote_session_neutral
    call .Lnote_session_probe
    cmpl $1, %eax
    jne .Lnote_session_neutral
    pushl NOTE_SESSION_PATH(%ebx)
    pushl $BOOT_TEXT
    call boot_fs_delete
    addl $8, %esp
    testl %eax, %eax
    jz .Lnote_session_neutral
    movl NOTE_SESSION_OWNED_PTR(%ebx), %edx
    movl $0, (%edx)
    jmp .Lfs_return

.Lnote_session_save_dirty:
    call .Lnote_session_probe
    testl %eax, %eax
    js .Lnote_session_neutral
    movl $NOTE_SESSION_SCRATCH, %edi
    xorl %eax, %eax
    movl $(NOTE_SESSION_CAPACITY / 4), %ecx
    cld
    rep stosl

    movl $NOTE_SESSION_MAGIC, NOTE_SESSION_SCRATCH
    movl NOTE_SESSION_SLOT_COUNT(%ebx), %eax
    movl %eax, NOTE_SESSION_SCRATCH + 4
    movl NOTE_SESSION_ID_LOW(%ebx), %eax
    movl %eax, NOTE_SESSION_SCRATCH + 8
    movl NOTE_SESSION_ID_HIGH(%ebx), %eax
    movl %eax, NOTE_SESSION_SCRATCH + 12
    movl NOTE_SESSION_OPEN_PTR(%ebx), %eax
    movl (%eax), %eax
    movl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN
    movl NOTE_SESSION_DIRTY_PTR(%ebx), %eax
    movl (%eax), %eax
    movl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_DIRTY
    movl NOTE_SESSION_ACTIVE_PTR(%ebx), %eax
    movl (%eax), %eax
    movl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_ACTIVE

    call boot_gui_edit_get_context
    movl %eax, NOTE_SESSION_CONTEXT(%ebp)
    movl $0, NOTE_SESSION_SLOT(%ebp)
    movl $(NOTE_SESSION_SCRATCH + NOTE_SESSION_HEADER), NOTE_SESSION_ROW_PTR(%ebp)
.Lnote_session_capture_slot:
    movl NOTE_SESSION_SLOT(%ebp), %eax
    cmpl NOTE_SESSION_SLOT_COUNT(%ebx), %eax
    jae .Lnote_session_publish
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN
    jnc .Lnote_session_next_capture
    movl NOTE_SESSION_PATHS(%ebx), %edx
    movl (%edx,%eax,4), %eax
    call boot_gui_edit_use_context
    movl NOTE_SESSION_ROW_PTR(%ebp), %edi
    movl GUI_DOCUMENT_LENGTH, %ecx
    cmpl $FS_PATH_MAX, %ecx
    ja .Lnote_session_abort_capture
    movl %ecx, NOTE_SESSION_ROW_PATH(%edi)
    leal NOTE_SESSION_ROW_PATH + 4(%edi), %edi
    movl $GUI_DOCUMENT_BYTES, %esi
    cld
    rep movsb

    movl NOTE_SESSION_SLOT(%ebp), %eax
    movl NOTE_SESSION_DOCUMENTS(%ebx), %edx
    movl (%edx,%eax,4), %eax
    call boot_gui_edit_use_context
    movl NOTE_SESSION_ROW_PTR(%ebp), %edi
    movl GUI_DOCUMENT_CURSOR, %eax
    movl %eax, NOTE_SESSION_ROW_CURSOR(%edi)
    movl GUI_DOCUMENT_ANCHOR, %eax
    movl %eax, NOTE_SESSION_ROW_ANCHOR(%edi)
    movl GUI_DOCUMENT_WRAP, %eax
    movl GUI_DOCUMENT_PREVIEW, %edx
    leal (%eax,%edx,2), %eax
    movl %eax, NOTE_SESSION_ROW_FLAGS(%edi)
    movl GUI_DOCUMENT_ZOOM, %eax
    movl %eax, NOTE_SESSION_ROW_ZOOM(%edi)
    movl NOTE_SESSION_SLOT(%ebp), %eax
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_DIRTY
    jnc .Lnote_session_next_capture
    movl GUI_DOCUMENT_LENGTH, %ecx
    cmpl $GUI_EDIT_BYTE_LIMIT, %ecx
    ja .Lnote_session_abort_capture
    movl %ecx, NOTE_SESSION_ROW_TEXT(%edi)
    leal NOTE_SESSION_ROW_TEXT + 4(%edi), %edi
    movl $GUI_DOCUMENT_BYTES, %esi
    cld
    rep movsb
.Lnote_session_next_capture:
    incl NOTE_SESSION_SLOT(%ebp)
    addl $NOTE_SESSION_ROW, NOTE_SESSION_ROW_PTR(%ebp)
    jmp .Lnote_session_capture_slot

.Lnote_session_abort_capture:
    movl NOTE_SESSION_CONTEXT(%ebp), %eax
    call boot_gui_edit_use_context
    jmp .Lnote_session_neutral
.Lnote_session_publish:
    movl NOTE_SESSION_CONTEXT(%ebp), %eax
    call boot_gui_edit_use_context
    imull $NOTE_SESSION_ROW, NOTE_SESSION_SLOT_COUNT(%ebx), %ecx
    addl $NOTE_SESSION_HEADER, %ecx
    movl NOTE_SESSION_PATH(%ebx), %eax
    movl $NOTE_SESSION_SCRATCH, %esi
    call boot_fs_write_binary
    testl %eax, %eax
    jz .Lnote_session_neutral
    movl NOTE_SESSION_OWNED_PTR(%ebx), %edx
    movl $1, (%edx)
    jmp .Lfs_return

# EAX is the descriptor. Validate the entire record before changing any tab.
# Return success only when dirty drafts were recovered.
boot_gui_notepad_session_restore:
    fs_frame 12
    movl %eax, %ebx
    call .Lnote_session_probe
    cmpl $1, %eax
    jne .Lnote_session_neutral
    call .Lnote_session_validate
    testl %eax, %eax
    jz .Lnote_session_neutral

    movl NOTE_SESSION_OPEN_PTR(%ebx), %edx
    movl NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN, %eax
    movl %eax, (%edx)
    movl NOTE_SESSION_DIRTY_PTR(%ebx), %edx
    movl NOTE_SESSION_SCRATCH + NOTE_SESSION_DIRTY, %eax
    movl %eax, (%edx)
    movl NOTE_SESSION_ACTIVE_PTR(%ebx), %edx
    movl NOTE_SESSION_SCRATCH + NOTE_SESSION_ACTIVE, %eax
    movl %eax, (%edx)
    movl NOTE_SESSION_OWNED_PTR(%ebx), %edx
    movl $1, (%edx)

    call boot_gui_edit_get_context
    movl %eax, NOTE_SESSION_CONTEXT(%ebp)
    movl $0, NOTE_SESSION_SLOT(%ebp)
    movl $(NOTE_SESSION_SCRATCH + NOTE_SESSION_HEADER), NOTE_SESSION_ROW_PTR(%ebp)
.Lnote_session_restore_slot:
    movl NOTE_SESSION_SLOT(%ebp), %eax
    cmpl NOTE_SESSION_SLOT_COUNT(%ebx), %eax
    jae .Lnote_session_restore_done
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN
    jnc .Lnote_session_next_restore
    movl NOTE_SESSION_PATHS(%ebx), %edx
    movl (%edx,%eax,4), %eax
    call boot_gui_edit_use_context
    movl NOTE_SESSION_ROW_PTR(%ebp), %eax
    movl $1, %edx
    call boot_gui_edit_load_document

    movl NOTE_SESSION_SLOT(%ebp), %eax
    movl NOTE_SESSION_DOCUMENTS(%ebx), %edx
    movl (%edx,%eax,4), %eax
    call boot_gui_edit_use_context
    movl NOTE_SESSION_ROW_PTR(%ebp), %edi
    movl NOTE_SESSION_SLOT(%ebp), %eax
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_DIRTY
    jc .Lnote_session_restore_draft
    cmpl $0, NOTE_SESSION_ROW_PATH(%edi)
    je .Lnote_session_restore_view
    pushl %edi
    pushl $BOOT_TEXT
    call boot_fs_read_text
    addl $8, %esp
    cmpl $BOOT_TEXT, %edx
    jne .Lnote_session_restore_view
    jmp .Lnote_session_restore_text
.Lnote_session_restore_draft:
    leal NOTE_SESSION_ROW_TEXT(%edi), %eax
.Lnote_session_restore_text:
    movl $1, %edx
    call boot_gui_edit_load_document
.Lnote_session_restore_view:
    movl NOTE_SESSION_ROW_PTR(%ebp), %edi
    movl NOTE_SESSION_ROW_ANCHOR(%edi), %eax
    movl NOTE_SESSION_ROW_CURSOR(%edi), %edx
    call boot_gui_document_set_selection
    movl NOTE_SESSION_ROW_FLAGS(%edi), %eax
    movl %eax, %edx
    andl $1, %eax
    shrl $1, %edx
    movl %eax, GUI_DOCUMENT_WRAP
    movl %edx, GUI_DOCUMENT_PREVIEW
    movl NOTE_SESSION_ROW_ZOOM(%edi), %eax
    movl %eax, GUI_DOCUMENT_ZOOM
.Lnote_session_next_restore:
    incl NOTE_SESSION_SLOT(%ebp)
    addl $NOTE_SESSION_ROW, NOTE_SESSION_ROW_PTR(%ebp)
    jmp .Lnote_session_restore_slot
.Lnote_session_restore_done:
    movl NOTE_SESSION_CONTEXT(%ebp), %eax
    call boot_gui_edit_use_context
    movl $1, %eax
    jmp .Lfs_return
.Lnote_session_neutral:
    xorl %eax, %eax
    jmp .Lfs_return

# Return 0 when absent, 1 for a matching version/identity, -1 if inaccessible
# or occupied by any other file. Inspect the catalog type before the public
# binary API can resolve links, and never write or delete an unknown format.
.Lnote_session_probe:
    call .Lbinary_open
    testl %eax, %eax
    jz .Lnote_session_blocked
    movl NOTE_SESSION_PATH(%ebx), %eax
    call .Lbinary_path
    testl %eax, %eax
    jz .Lnote_session_blocked
    call .Lfs_find
    testl %eax, %eax
    jz .Lnote_session_probe_end
    cmpb $FS_BINARY, FS_RECORD_TYPE(%eax)
    jne .Lnote_session_blocked
    movl NOTE_SESSION_PATH(%ebx), %eax
    movl $NOTE_SESSION_SCRATCH, %edi
    movl $NOTE_SESSION_CAPACITY, %ecx
    call boot_fs_read_binary
    movl NOTE_SESSION_SLOT_COUNT(%ebx), %edx
    testl %edx, %edx
    jz .Lnote_session_blocked
    cmpl $NOTE_SESSION_MAX_TABS, %edx
    ja .Lnote_session_blocked
    cmpl %edx, NOTE_SESSION_SCRATCH + 4
    jne .Lnote_session_blocked
    imull $NOTE_SESSION_ROW, %edx, %edx
    addl $NOTE_SESSION_HEADER, %edx
    cmpl %edx, %eax
    jne .Lnote_session_blocked
    cmpl $NOTE_SESSION_MAGIC, NOTE_SESSION_SCRATCH
    jne .Lnote_session_blocked
    movl NOTE_SESSION_ID_LOW(%ebx), %eax
    cmpl %eax, NOTE_SESSION_SCRATCH + 8
    jne .Lnote_session_blocked
    movl NOTE_SESSION_ID_HIGH(%ebx), %eax
    cmpl %eax, NOTE_SESSION_SCRATCH + 12
    jne .Lnote_session_blocked
    movl $1, %eax
.Lnote_session_probe_end:
    ret
.Lnote_session_blocked:
    movl $-1, %eax
    ret

.Lnote_session_validate:
    movl NOTE_SESSION_SLOT_COUNT(%ebx), %ecx
    movl $-1, %eax
    shll %cl, %eax
    movl NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN, %edx
    testl %edx, %eax
    jnz .Lnote_session_invalid
    notl %edx
    movl NOTE_SESSION_SCRATCH + NOTE_SESSION_DIRTY, %eax
    testl %eax, %eax
    jz .Lnote_session_invalid
    testl %edx, %eax
    jnz .Lnote_session_invalid
    movl NOTE_SESSION_SCRATCH + NOTE_SESSION_ACTIVE, %eax
    decl %eax
    cmpl %ecx, %eax
    jae .Lnote_session_invalid
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN
    jnc .Lnote_session_invalid

    movl $0, NOTE_SESSION_SLOT(%ebp)
    movl $(NOTE_SESSION_SCRATCH + NOTE_SESSION_HEADER), NOTE_SESSION_ROW_PTR(%ebp)
.Lnote_session_validate_slot:
    movl NOTE_SESSION_SLOT(%ebp), %eax
    cmpl NOTE_SESSION_SLOT_COUNT(%ebx), %eax
    jae .Lnote_session_valid
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_OPEN
    jnc .Lnote_session_next_validate
    movl NOTE_SESSION_ROW_PTR(%ebp), %edi
    cmpl $3, NOTE_SESSION_ROW_FLAGS(%edi)
    ja .Lnote_session_invalid
    cmpl $-1, NOTE_SESSION_ROW_ZOOM(%edi)
    jl .Lnote_session_invalid
    cmpl $2, NOTE_SESSION_ROW_ZOOM(%edi)
    jg .Lnote_session_invalid
    cmpl $GUI_EDIT_BYTE_LIMIT, NOTE_SESSION_ROW_CURSOR(%edi)
    ja .Lnote_session_invalid
    cmpl $GUI_EDIT_BYTE_LIMIT, NOTE_SESSION_ROW_ANCHOR(%edi)
    ja .Lnote_session_invalid
    cmpl $0, NOTE_SESSION_ROW_PATH(%edi)
    je .Lnote_session_validate_draft
    movl %edi, %eax
    call .Lbinary_path
    testl %eax, %eax
    jz .Lnote_session_invalid
.Lnote_session_validate_draft:
    movl NOTE_SESSION_SLOT(%ebp), %eax
    btl %eax, NOTE_SESSION_SCRATCH + NOTE_SESSION_DIRTY
    jnc .Lnote_session_next_validate
    movl NOTE_SESSION_ROW_PTR(%ebp), %edi
    movl NOTE_SESSION_ROW_TEXT(%edi), %ecx
    cmpl $GUI_EDIT_BYTE_LIMIT, %ecx
    ja .Lnote_session_invalid
    leal NOTE_SESSION_ROW_TEXT + 4(%edi), %esi
    movl NOTE_SESSION_ROW_CURSOR(%edi), %eax
    call .Lnote_session_validate_boundary
    testl %eax, %eax
    jz .Lnote_session_invalid
    movl NOTE_SESSION_ROW_ANCHOR(%edi), %eax
    call .Lnote_session_validate_boundary
    testl %eax, %eax
    jz .Lnote_session_invalid
    call .Lgui_document_validate_replacement
    testl %eax, %eax
    jz .Lnote_session_invalid
.Lnote_session_next_validate:
    incl NOTE_SESSION_SLOT(%ebp)
    addl $NOTE_SESSION_ROW, NOTE_SESSION_ROW_PTR(%ebp)
    jmp .Lnote_session_validate_slot
.Lnote_session_valid:
    movl $1, %eax
    ret
.Lnote_session_validate_boundary:
    cmpl %ecx, %eax
    ja .Lnote_session_invalid
    je .Lnote_session_valid
    movb (%esi,%eax), %dl
    andb $0xc0, %dl
    cmpb $0x80, %dl
    jne .Lnote_session_valid
.Lnote_session_invalid:
    xorl %eax, %eax
    ret

.balign 4
.Lnote_session_scratch:
    .zero NOTE_SESSION_CAPACITY
