namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private void EmitManagedTabActions(ApplicationView view)
        {
            if (view.ManagedStripBounds is not { } strip)
                throw new NativeCompilationException($"{view.Screen.Route}: A managed application needs a TabStrip.");
            (string save, int arity) = handlerLabel(view.ManagedSaveDocument!, true);
            if (arity != 3)
                throw new NativeCompilationException($"{view.Screen.Route}: SaveDocument must take text, path and tab arguments.");

            Line($"{view.ManagedRedrawStripLabel}:");
            EmitRegionUpdate(strip, anchor: view.Anchor);
            Line("    ret");
            Line($"{view.ManagedRedrawModalLabel}:");
            EmitRegionUpdate(ManagedModal(view), anchor: ManagedModalAnchor(view));
            Line("    ret");
            Line($"{TabControlLabel(view, 0, "managed_redraw_view")}:");
            if (view.IsManagedWindow)
                Line("    call boot_view_redraw_scene");
            else
                EmitRegionUpdate(ManagedViewBounds(view), anchor: view.Anchor);
            Line("    ret");

            EmitManagedDirtyActions(view);
            EmitManagedNewTab(view);
            EmitManagedCloseActions(view);
            EmitManagedSaveActions(view, save);
            EmitEditorSessionActions(view);
        }

        private static Bounds ManagedViewBounds(ApplicationView view)
        {
            Bounds dialog = ManagedModal(view);
            int left = Math.Min(view.Bounds.X, dialog.X);
            int top = Math.Min(view.Bounds.Y, dialog.Y);
            int right = Math.Max(view.Bounds.X + view.Bounds.Width, dialog.X + dialog.Width);
            int bottom = Math.Max(view.Bounds.Y + view.Bounds.Height, dialog.Y + dialog.Height);
            return new Bounds(left, top, right - left, bottom - top);
        }

        private void EmitManagedDirtyActions(ApplicationView view)
        {
            string done = TabControlLabel(view, 0, "managed_no_dirty_change");
            Line($"{view.ManagedMarkDirtyLabel}:");
            Format($"    movl {Address(view.TabIndexLabel)}, %ecx");
            Line("    decl %ecx");
            Format($"    btsl %ecx, {Address(view.ManagedDirtyLabel)}");
            EmitEditorSessionPersist(view);
            Format($"    jc {done}");
            Format($"    jmp {view.ManagedRedrawStripLabel}");
            Line($"{view.ManagedMarkCleanLabel}:");
            Format($"    movl {Address(view.TabIndexLabel)}, %ecx");
            Line("    decl %ecx");
            Format($"    btrl %ecx, {Address(view.ManagedDirtyLabel)}");
            EmitEditorSessionPersist(view);
            Format($"    jnc {done}");
            Format($"    jmp {view.ManagedRedrawStripLabel}");
            Line($"{done}:");
            Line("    ret");
        }

        private void EmitManagedNewTab(ApplicationView view)
        {
            string full = TabControlLabel(view, 0, "managed_new_full");
            Line($"{view.ManagedNewLabel}:");
            Format($"    movl {Address(view.ManagedOpenLabel)}, %eax");
            Line("    notl %eax");
            Format($"    andl ${(1 << view.Tabs.Count) - 1}, %eax");
            Format($"    jz {full}");
            Line("    bsfl %eax, %ecx");
            Format($"    btsl %ecx, {Address(view.ManagedOpenLabel)}");
            Format($"    btrl %ecx, {Address(view.ManagedDirtyLabel)}");
            Line("    leal 1(%ecx), %eax");
            Format($"    call {view.ManagedResetLabel}");
            Format($"    movl %eax, {Address(view.TabIndexLabel)}");
            Format($"    call {TabControlLabel(view, 0, "managed_focus_document")}");
            EmitEditorSessionPersist(view);
            Format($"    call {TabControlLabel(view, 0, "managed_redraw_view")}");
            EmitManagedSlotSerial("boot_application_document_opened_text", ManagedOpenedMessage, view.TabIndexLabel);
            Line($"{full}:");
            Line("    ret");

            Line($"{TabControlLabel(view, 0, "managed_focus_document")}:");
            Format($"    movl $0, {Address(view.EditingPathLabel)}");
            Format($"    call {view.DocumentContextLabel}");
            Line("    call boot_gui_edit_select_context");
            Format($"    movl $1, {Address("boot_gui_edit_focused")}");
            Line("    ret");

            // EAX is the one-based slot index, preserved across reset.
            Line($"{view.ManagedResetLabel}:");
            Line("    pushl %eax");
            Format($"    movl {Address(view.DocumentStateTableLabel)} - 4(,%eax,4), %eax");
            Line("    call boot_gui_edit_reset_context");
            if (view.HasPathState)
            {
                Line("    movl (%esp), %eax");
                Format($"    movl {Address(view.PathStateTableLabel)} - 4(,%eax,4), %eax");
                Line("    call boot_gui_edit_reset_context");
            }
            Line("    popl %eax");
            Line("    ret");
        }

        private void EmitManagedCloseActions(ApplicationView view)
        {
            string immediate = TabControlLabel(view, 0, "managed_close_clean");
            string chooseActive = TabControlLabel(view, 0, "managed_choose_active");
            string chooseOpen = TabControlLabel(view, 0, "managed_choose_open");
            string closed = TabControlLabel(view, 0, "managed_close_complete");
            Line($"{view.ManagedRequestCloseLabel}:");
            Line("    leal -1(%eax), %ecx");
            Format($"    btl %ecx, {Address(view.ManagedDirtyLabel)}");
            Format($"    jnc {immediate}");
            Format($"    movl %eax, {Address(view.ManagedPendingLabel)}");
            Format($"    movl $0, {Address(view.ManagedFailedLabel)}");
            Format($"    call {view.ManagedRedrawModalLabel}");
            EmitManagedSlotSerial("boot_application_document_requested_text", ManagedRequestedMessage, view.ManagedPendingLabel);
            Line("    ret");
            Line($"{immediate}:");
            Format($"    jmp {view.ManagedCloseLabel}");

            Line($"{view.ManagedCancelLabel}:");
            EmitManagedSlotSerial("boot_application_document_cancelled_text", ManagedCancelledMessage, view.ManagedPendingLabel);
            Format($"    movl $0, {Address(view.ManagedPendingLabel)}");
            Format($"    movl $0, {Address(view.ManagedFailedLabel)}");
            Format($"    jmp {view.ManagedRedrawModalLabel}");

            Line($"{view.ManagedDiscardLabel}:");
            Format($"    movl {Address(view.ManagedPendingLabel)}, %eax");
            // Clean close, discard and successful save all use this operation.
            Line($"{view.ManagedCloseLabel}:");
            Line("    pushl %eax");
            Line("    leal -1(%eax), %ecx");
            Format($"    btrl %ecx, {Address(view.ManagedOpenLabel)}");
            Format($"    btrl %ecx, {Address(view.ManagedDirtyLabel)}");
            Format($"    call {view.ManagedResetLabel}");
            Format($"    movl $0, {Address(view.ManagedPendingLabel)}");
            Format($"    movl $0, {Address(view.ManagedFailedLabel)}");
            Format($"    movl {Address(view.ManagedOpenLabel)}, %edx");
            Line("    testl %edx, %edx");
            Format($"    jnz {chooseOpen}");
            // Closing the last document leaves slot one as a fresh draft.
            Format($"    movl $1, {Address(view.ManagedOpenLabel)}");
            Line("    movl $1, %eax");
            Format($"    jmp {chooseActive}");
            Line($"{chooseOpen}:");
            Format($"    cmpl %eax, {Address(view.TabIndexLabel)}");
            Format($"    jne {closed}");
            Line("    bsfl %edx, %eax");
            Line("    incl %eax");
            Line($"{chooseActive}:");
            Format($"    movl %eax, {Address(view.TabIndexLabel)}");
            Format($"    call {TabControlLabel(view, 0, "managed_focus_document")}");
            Line($"{closed}:");
            EmitEditorSessionPersist(view);
            Format($"    call {TabControlLabel(view, 0, "managed_redraw_view")}");
            Serial("boot_application_document_closed_text", ManagedClosedMessage);
            Line("    popl %eax");
            EmitManagedSerialNumber();
            Line("    ret");
        }

        private void EmitManagedSaveActions(ApplicationView view, string save)
        {
            string toolbarFailure = TabControlLabel(view, 0, "managed_toolbar_failed");
            Line($"{view.ManagedSaveCurrentLabel}:");
            if (view.HasFileDialogs)
                EmitPickerForUntitledSave(view, closing: false);
            EmitTabbedSubmit(view, save, arity: 3);
            EmitManagedCheckSaved(toolbarFailure);
            EmitRememberNamedDocument(view, view.TabIndexLabel);
            Format($"    call {view.ManagedMarkCleanLabel}");
            EmitManagedFeedback(view, "boot_application_document_saved_feedback");
            EmitManagedSlotSerial("boot_application_document_saved_text", ManagedSavedMessage, view.TabIndexLabel);
            Line("    ret");
            Line($"{toolbarFailure}:");
            EmitManagedFeedback(view, "boot_application_document_failed_feedback");
            EmitManagedSlotSerial("boot_application_document_failed_text", ManagedFailedMessage, view.TabIndexLabel);
            Line("    ret");

            string modalFailure = TabControlLabel(view, 0, "managed_modal_save_failed");
            Line($"{view.ManagedConfirmSaveLabel}:");
            if (view.HasFileDialogs)
                EmitPickerForUntitledSave(view, closing: true);
            Format($"    pushl {Address(view.TabIndexLabel)}");
            Format($"    movl {Address(view.ManagedPendingLabel)}, %eax");
            Format($"    movl %eax, {Address(view.TabIndexLabel)}");
            // A dirty inactive tab uses its own text and path, without
            // keeping it active after the callback returns.
            EmitTabbedSubmit(view, save, arity: 3);
            Line("    popl %ecx");
            Format($"    movl %ecx, {Address(view.TabIndexLabel)}");
            Line("    pushl %eax");
            Line("    pushl %edx");
            EmitRestoreSelectedContext(view);
            Line("    popl %edx");
            Line("    popl %eax");
            EmitManagedCheckSaved(modalFailure);
            EmitRememberNamedDocument(view, view.ManagedPendingLabel);
            EmitManagedSlotSerial("boot_application_document_saved_text", ManagedSavedMessage, view.ManagedPendingLabel);
            Format($"    movl {Address(view.ManagedPendingLabel)}, %eax");
            Format($"    jmp {view.ManagedCloseLabel}");
            Line($"{modalFailure}:");
            Format($"    movl $1, {Address(view.ManagedFailedLabel)}");
            Format($"    call {view.ManagedRedrawModalLabel}");
            EmitManagedSlotSerial("boot_application_document_failed_text", ManagedFailedMessage, view.ManagedPendingLabel);
            Line("    ret");
        }

        private void EmitManagedCheckSaved(string failure)
        {
            Line("    cmpl $BOOT_BOOL, %edx");
            Format($"    jne {failure}");
            Line("    testl %eax, %eax");
            Format($"    jz {failure}");
        }

        private void EmitRememberNamedDocument(ApplicationView view, string slotLabel)
        {
            if (!view.HasEditorCommands)
                return;
            Format($"    movl {Address(slotLabel)}, %eax");
            EmitSelectPickerContext(view.PathStateTableLabel);
            Format($"    movl ${Address("boot_gui_edit_input")}, %eax");
            Line("    call boot_gui_notepad_recent_record");
            EmitRestoreSelectedContext(view);
        }

        private void EmitManagedFeedback(ApplicationView view, string feedback)
        {
            Format($"    movl ${Address(feedback)}, %eax");
            EmitPinDocumentValue(view);
            Format($"    call boot_application_save_{view.Id}");
            EmitRestoreSelectedContext(view);
        }

        private void EmitManagedSlotSerial(string label, string message, string slotAddress)
        {
            Serial(label, message);
            Format($"    movl {Address(slotAddress)}, %eax");
            EmitManagedSerialNumber();
        }

        private void EmitManagedSerialNumber()
        {
            Line("    call boot_write_int");
            Line("    movb $10, %al");
            Line("    call boot_write_byte");
        }

        private void EmitManagedTabSharedActions()
        {
            // EAX is a visible zero-based column; EDX contains open slots.
            // Return zero for the first empty column, otherwise a one-based slot.
            Line("boot_application_managed_find_tab:");
            Line("    testl %edx, %edx");
            Line("    jz boot_application_managed_no_tab");
            Line("    testl %eax, %eax");
            Line("    jz boot_application_managed_tab_found");
            Line("    leal -1(%edx), %ecx");
            Line("    andl %ecx, %edx");
            Line("    decl %eax");
            Line("    jmp boot_application_managed_find_tab");
            Line("boot_application_managed_tab_found:");
            Line("    bsfl %edx, %eax");
            Line("    incl %eax");
            Line("    ret");
            Line("boot_application_managed_no_tab:");
            Line("    xorl %eax, %eax");
            Line("    ret");
        }

        private void EmitManagedTabData(ApplicationView view)
        {
            Line(".balign 4");
            Line($"{view.ManagedOpenLabel}:");
            Line("    .long 1");
            Line($"{view.ManagedDirtyLabel}:");
            Line("    .long 0");
            Line($"{view.ManagedPendingLabel}:");
            Line("    .long 0");
            Line($"{view.ManagedFailedLabel}:");
            Line("    .long 0");
        }

        private void EmitManagedTabSharedData()
        {
            EmitText("boot_application_document_opened_text", ManagedOpenedMessage);
            EmitText("boot_application_document_closed_text", ManagedClosedMessage);
            EmitText("boot_application_document_requested_text", ManagedRequestedMessage);
            EmitText("boot_application_document_cancelled_text", ManagedCancelledMessage);
            EmitText("boot_application_document_saved_text", ManagedSavedMessage);
            EmitText("boot_application_document_failed_text", ManagedFailedMessage);
            EmitFeedback("boot_application_document_saved_feedback", ManagedSavedFeedback);
            EmitFeedback("boot_application_document_failed_feedback", ManagedFailedFeedback);

            void EmitFeedback(string label, string message)
            {
                Line(".balign 4");
                Line($"{label}:");
                Format($"    .long {System.Text.Encoding.UTF8.GetByteCount(message)}");
                EmitText(label + "_bytes", message);
            }
        }
    }
}
