using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal string FileDialogCommitLabel => Label("picker_commit", Id);
        internal string FileDialogStartLabel => Label("picker_start", Id);
        internal string FileDialogOpenHandlerLabel => Label("picker_open_handler", Id);
        internal string FileDialogOpenArityLabel => Label("picker_open_arity", Id);
    }

    private sealed partial class AssemblyOutput
    {
        private const int FileDialogOpenMode = 1;
        private const int FileDialogSaveMode = 2;
        private const int FileDialogOpenFailed = 4;
        private const int FileDialogSaveFailed = 5;
        private const int FileDialogNoFreeTab = 6;
        private const string PickerSelectedPath = "-4(%ebp)";
        private const string PickerTargetSlot = "-8(%ebp)";
        private const string PickerDocument = "-12(%ebp)";
        private const string PickerPathSnapshot = "-16(%ebp)";
        private const string PickerOpenedDocument = "-20(%ebp)";

        private void EmitFileDialogButton(ApplicationView view, ButtonTarget button)
        {
            EmitCallFileDialog(view, button);
            Line("    jmp boot_view_press_complete");
        }

        private void EmitCallFileDialog(ApplicationView view, ButtonTarget button)
        {
            if (button.FileDialog == VisualFileDialog.Open)
                EmitFileDialogOpenHandler(view, button);
            int mode = button.FileDialog == VisualFileDialog.Open ? FileDialogOpenMode : FileDialogSaveMode;
            Format($"    movl ${mode}, %eax");
            Format($"    call {view.FileDialogStartLabel}");
        }

        private void EmitFileDialogOpenHandler(ApplicationView view, ButtonTarget button)
        {
            if (button.Handler is not { } handler)
                throw new NativeCompilationException($"{view.Screen.Route}: FileDialog=Open needs a Click handler.");
            (string label, int arity) = handlerLabel(handler, true);
            Format($"    movl ${Address(label)}, {Address(view.FileDialogOpenHandlerLabel)}");
            Format($"    movl ${arity}, {Address(view.FileDialogOpenArityLabel)}");
        }

        private void EmitPickerForUntitledSave(ApplicationView view, bool closing)
        {
            string named = DocumentPickerLabel(view, closing ? "close_has_path" : "save_has_path");
            string slot = closing ? view.ManagedPendingLabel : view.TabIndexLabel;
            Format($"    movl {Address(slot)}, %eax");
            EmitSelectPickerContext(view.PathStateTableLabel);
            Format($"    pushl {Address("boot_gui_edit_input")}");
            EmitRestoreSelectedContext(view);
            Line("    popl %eax");
            Line("    testl %eax, %eax");
            Format($"    jnz {named}");
            Format($"    movl ${FileDialogSaveMode}, %eax");
            Format($"    jmp {view.FileDialogStartLabel}");
            Line($"{named}:");
        }

        private void EmitDocumentFileDialogActions(ApplicationView view)
        {
            if (view.InputField is null)
                throw new NativeCompilationException($"{view.Screen.Route}: File dialogs need a document TextBox.");

            Line($"{view.FileDialogStartLabel}:");
            Line("    pushl %eax");
            EmitGetPickerTargetSlot(view);
            EmitSelectPickerContext(view.PathStateTableLabel);
            Format($"    movl ${Address("boot_gui_edit_input")}, %edx");
            Line("    movl (%esp), %eax");
            Line("    call boot_file_picker_start");
            Line("    addl $4, %esp");
            EmitRestoreSelectedContext(view);
            Format($"    movl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    call {view.FileDialogRedrawLabel}");
            EmitManagedSlotSerial("boot_application_file_picker_opened_text", "GUI file picker opened: ", "boot_file_picker_mode");
            Line("    ret");

            string open = DocumentPickerLabel(view, "commit_open");
            Line($"{view.FileDialogCommitLabel}:");
            Line("    pushl %ebp");
            Line("    movl %esp, %ebp");
            Line("    subl $20, %esp");
            Format($"    movl %eax, {PickerSelectedPath}");
            EmitGetPickerTargetSlot(view);
            Format($"    movl %eax, {PickerTargetSlot}");
            Format($"    cmpl ${FileDialogOpenMode}, {Address("boot_file_picker_mode")}");
            Format($"    je {open}");
            EmitPickerSave(view);
            Line($"{open}:");
            EmitPickerOpen(view);
        }

        private void EmitGetPickerTargetSlot(ApplicationView view)
        {
            Format($"    movl {Address(view.ManagedPendingLabel)}, %eax");
            Format($"    movl {Address(view.TabIndexLabel)}, %ecx");
            Line("    testl %eax, %eax");
            Line("    cmove %ecx, %eax");
        }

        private void EmitPickerSave(ApplicationView view)
        {
            (string handler, int arity) = handlerLabel(view.ManagedSaveDocument!, true);
            if (arity != 3)
                throw new NativeCompilationException($"{view.Screen.Route}: SaveDocument must take text, path and tab arguments.");
            string failed = DocumentPickerLabel(view, "save_failed");
            string keepOpen = DocumentPickerLabel(view, "save_keeps_open");
            EmitPickerHandlerArguments(view);
            Format($"    call {handler}");
            Line("    addl $24, %esp");
            EmitManagedCheckSaved(failed);
            EmitRememberPickerDocument(view);

            Format($"    movl $0, {Address("boot_file_picker_mode")}");
            Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
            Format($"    je {keepOpen}");
            EmitManagedSlotSerial("boot_application_document_saved_text", ManagedSavedMessage, view.ManagedPendingLabel);
            Format($"    movl {PickerTargetSlot}, %eax");
            Format($"    call {view.ManagedCloseLabel}");
            EmitFinishPickerCommit(view, repaintView: false);

            Line($"{keepOpen}:");
            EmitAdoptPickerPath(view);
            Format($"    call {view.ManagedMarkCleanLabel}");
            EmitManagedFeedback(view, "boot_application_document_saved_feedback");
            EmitManagedSlotSerial("boot_application_document_saved_text", ManagedSavedMessage, view.TabIndexLabel);
            EmitFinishPickerCommit(view, repaintView: true);

            Line($"{failed}:");
            EmitRejectPickerCommit(FileDialogSaveFailed);
        }

        private void EmitPickerOpen(ApplicationView view)
        {
            string slotReady = DocumentPickerLabel(view, "open_slot_ready");
            string noSlot = DocumentPickerLabel(view, "open_no_slot");
            string oneArgument = DocumentPickerLabel(view, "open_one_argument");
            string callbackDone = DocumentPickerLabel(view, "open_callback_done");
            string existingTab = DocumentPickerLabel(view, "open_existing_tab");
            string failed = DocumentPickerLabel(view, "open_failed");

            // Opening elsewhere preserves the current draft. Do not claim or reset that slot until the read succeeds.
            Format($"    movl {PickerTargetSlot}, %ecx");
            Line("    decl %ecx");
            Format($"    btl %ecx, {Address(view.ManagedDirtyLabel)}");
            Format($"    jnc {slotReady}");
            Format($"    movl {Address(view.ManagedOpenLabel)}, %eax");
            Line("    notl %eax");
            Format($"    andl ${(1 << view.Tabs.Count) - 1}, %eax");
            Format($"    jz {noSlot}");
            Line("    bsfl %eax, %ecx");
            Line("    incl %ecx");
            Format($"    movl %ecx, {PickerTargetSlot}");

            Line($"{slotReady}:");
            Format($"    cmpl $1, {Address(view.FileDialogOpenArityLabel)}");
            Format($"    je {oneArgument}");
            EmitPickerHandlerArguments(view);
            Format($"    call *{Address(view.FileDialogOpenHandlerLabel)}");
            Line("    addl $24, %esp");
            Format($"    jmp {callbackDone}");
            Line($"{oneArgument}:");
            Line("    xorl %eax, %eax");
            Format($"    movl {PickerSelectedPath}, %edx");
            Line("    call boot_gui_edit_snapshot");
            Format($"    movl %eax, {PickerPathSnapshot}");
            Line("    pushl %eax");
            Line("    pushl $BOOT_TEXT");
            Format($"    call *{Address(view.FileDialogOpenHandlerLabel)}");
            Line("    addl $8, %esp");

            Line($"{callbackDone}:");
            Line("    cmpl $BOOT_TEXT, %edx");
            Format($"    jne {failed}");
            Format($"    movl %eax, {PickerOpenedDocument}");
            Format($"    movl {PickerTargetSlot}, %eax");
            Format($"    cmpl {Address(view.TabIndexLabel)}, %eax");
            Format($"    je {existingTab}");
            Format($"    call {view.ManagedResetLabel}");
            Line("    leal -1(%eax), %ecx");
            Format($"    btsl %ecx, {Address(view.ManagedOpenLabel)}");
            Format($"    movl %eax, {Address(view.TabIndexLabel)}");
            Line($"{existingTab}:");
            Format($"    movl $0, {Address("boot_file_picker_mode")}");
            Format($"    movl {PickerOpenedDocument}, %eax");
            EmitPinDocumentValue(view);
            Format($"    movl ${(view.InputField!.Field.Multiline ? 1 : 0)}, %edx");
            Line("    call boot_gui_edit_load_document");
            EmitClearDocumentFeedback(view);
            EmitAdoptPickerPath(view);
            Format($"    call {TabControlLabel(view, 0, "managed_focus_document")}");
            Format($"    call {view.ManagedMarkCleanLabel}");
            EmitRememberPickerDocument(view);
            Serial("boot_application_input_loaded_text", ApplicationInputLoadedMessage);
            EmitFinishPickerCommit(view, repaintView: true, deferDesktopOpenRepaint: true);

            Line($"{noSlot}:");
            EmitRejectPickerCommit(FileDialogNoFreeTab);
            Line($"{failed}:");
            EmitRejectPickerCommit(FileDialogOpenFailed);
        }

        private void EmitPickerHandlerArguments(ApplicationView view)
        {
            Format($"    movl {PickerTargetSlot}, %eax");
            EmitSelectPickerContext(view.DocumentStateTableLabel);
            Line("    call boot_gui_edit_submit");
            Format($"    movl %eax, {PickerDocument}");
            Format($"    movl {PickerSelectedPath}, %edx");
            Line("    call boot_gui_edit_snapshot");
            Format($"    movl %eax, {PickerPathSnapshot}");
            EmitRestoreSelectedContext(view);
            Format($"    pushl {PickerTargetSlot}");
            Line("    pushl $BOOT_INT");
            Format($"    pushl {PickerPathSnapshot}");
            Line("    pushl $BOOT_TEXT");
            Format($"    pushl {PickerDocument}");
            Line("    pushl $BOOT_TEXT");
        }

        private void EmitAdoptPickerPath(ApplicationView view)
        {
            Format($"    movl {PickerTargetSlot}, %eax");
            EmitSelectPickerContext(view.PathStateTableLabel);
            Format($"    movl {PickerPathSnapshot}, %eax");
            // Paths are read-only here. Preserve every UTF-8 glyph using the full document loader.
            Line("    movl $1, %edx");
            Line("    call boot_gui_edit_load_document");
            EmitRestoreSelectedContext(view);
        }

        private void EmitRememberPickerDocument(ApplicationView view)
        {
            if (!view.HasEditorCommands)
                return;
            Format($"    movl {PickerPathSnapshot}, %eax");
            Line("    call boot_gui_notepad_recent_record");
        }

        private void EmitSelectPickerContext(string table)
        {
            Format($"    movl {Address(table)} - 4(,%eax,4), %eax");
            Line("    call boot_gui_edit_use_context");
        }

        private void EmitFinishPickerCommit(ApplicationView view, bool repaintView, bool deferDesktopOpenRepaint = false)
        {
            bool canDeferRepaint = deferDesktopOpenRepaint && view == DesktopFileNotesView;
            string done = DocumentPickerLabel(view, "open_commit_complete");
            if (canDeferRepaint)
            {
                Format($"    cmpl $0, {Address(DesktopDocumentOpeningLabel)}");
                Format($"    jne {done}");
            }
            if (repaintView)
                Format($"    call {TabControlLabel(view, 0, "managed_redraw_view")}");
            Format($"    call {view.FileDialogRedrawLabel}");
            if (canDeferRepaint)
                Format($"{done}:");
            Line("    movl $1, %eax");
            Line("    leave");
            Line("    ret");
        }

        private void EmitRejectPickerCommit(int error)
        {
            Format($"    movl ${error}, {Address("boot_file_picker_error")}");
            Line("    xorl %eax, %eax");
            Line("    leave");
            Line("    ret");
        }

        private void EmitDocumentFileDialogData(ApplicationView view)
        {
            Line(".balign 4");
            Line($"{view.FileDialogOpenHandlerLabel}:");
            Line("    .long 0");
            Line($"{view.FileDialogOpenArityLabel}:");
            Line("    .long 0");
        }

        private static string DocumentPickerLabel(ApplicationView view, string action) =>
            FormattableString.Invariant($"boot_application_{view.Id}_document_picker_{action}");
    }
}
