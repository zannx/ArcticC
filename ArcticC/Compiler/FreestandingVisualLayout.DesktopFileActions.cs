using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string DesktopFolderBrowserLabel = "boot_desktop_folder_browser";
        private const string DesktopDocumentOpeningLabel = "boot_desktop_document_opening";
        private const string DesktopOpenItemPathLabel = "boot_desktop_open_item_path";
        private const string DesktopFolderOpenedMessage = "GUI desktop folder opened\n";
        private const string DesktopFolderClosedMessage = "GUI desktop folder closed\n";
        private const string DesktopDocumentOpenedMessage = "GUI desktop document opened\n";
        private const string DesktopDocumentOpenFailedMessage = "GUI desktop document open failed\n";

        private ApplicationView? DesktopFileNotesView => FindBuiltInView("belezka.arcticui") is { } view &&
            (contextDesktop?.HasDesktopFiles == true || view.HasManagedTabs && view.HasFileDialogs &&
                applicationViews.Any(application => application.FileExplorerBounds is not null)) ? view : null;

        private void DrawDesktopFolderBrowser()
        {
            if (DesktopFileNotesView is not { } view)
                return;

            Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
            Line("    je boot_desktop_folder_browser_draw_done");
            DrawFileDialog(view);
            Line("boot_desktop_folder_browser_draw_done:");
        }

        private void EmitDesktopFolderBrowserHitTests()
        {
            if (DesktopFileNotesView is null)
                return;

            Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
            Line("    jne boot_desktop_folder_browser_hit");
        }

        private void EmitDesktopFolderBrowserKeys()
        {
            if (DesktopFileNotesView is null)
                return;

            Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
            Line("    jne boot_desktop_folder_browser_key");
        }

        private void EmitDesktopFileActions()
        {
            if (DesktopFileNotesView is not { } view)
                return;

            ButtonTarget? button = view.Buttons.FirstOrDefault(candidate =>
                candidate.FileDialog == VisualFileDialog.Open && candidate.Handler is not null);
            if (button?.Handler is not { } handler)
                throw new NativeCompilationException($"{view.Screen.Route}: Desktop files need an Open button and handler.");

            EmitDesktopOpenItem();
            EmitDesktopFolderBrowserActions(view);
            EmitDesktopOpenDocument(view, handler);
        }

        private void EmitDesktopOpenItem()
        {
            // EAX is the length-prefixed guest path, EDX the ArcticFS item kind.
            // Keep a private copy because repainting can refresh the desktop catalog.
            Line("boot_desktop_open_item:");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_press_complete");
            Line("    movl (%eax), %ecx");
            Line("    testl %ecx, %ecx");
            Line("    jz boot_view_press_complete");
            Line("    cmpl $FS_PATH_MAX, %ecx");
            Line("    ja boot_view_press_complete");
            Line("    pushl %esi");
            Line("    pushl %edi");
            Line("    movl %eax, %esi");
            Format($"    movl ${Address(DesktopOpenItemPathLabel)}, %edi");
            Line("    addl $4, %ecx");
            Line("    cld");
            Line("    rep movsb");
            Line("    movb $0, (%edi)");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    cmpl $FS_DIRECTORY, %edx");
            Line("    je boot_desktop_open_directory");
            Line("    cmpl $FS_FILE, %edx");
            Line("    jne boot_view_press_complete");
            Format($"    movl ${Address(DesktopOpenItemPathLabel)}, %eax");
            Line("    call boot_desktop_open_document");
            Line("    testl %eax, %eax");
            Line("    jnz boot_view_press_complete");
            Format($"    movl {Address("boot_file_picker_error")}, %eax");
            Line("    jmp boot_desktop_open_folder_browser");
            Line("boot_desktop_open_directory:");
            Line("    xorl %eax, %eax");
            Line("boot_desktop_open_folder_browser:");
            Format($"    movl ${Address(DesktopOpenItemPathLabel)}, %edx");
            Line("    call boot_desktop_folder_browser_start");
            Line("    jmp boot_view_press_complete");
        }

        private void EmitDesktopFolderBrowserActions(ApplicationView view)
        {
            Line("boot_desktop_folder_browser_start:");
            Line("    pushl %eax");
            Format($"    movl ${FileDialogOpenMode}, %eax");
            Line("    call boot_file_picker_start");
            Line("    popl %ecx");
            Line("    testl %eax, %eax");
            Line("    jz boot_desktop_folder_browser_show");
            Format($"    movl %ecx, {Address("boot_file_picker_error")}");
            Line("boot_desktop_folder_browser_show:");
            Format($"    movl $1, {Address(DesktopFolderBrowserLabel)}");
            Format($"    movl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    call {view.FileDialogRedrawLabel}");
            Serial("boot_desktop_folder_opened_text", DesktopFolderOpenedMessage);
            Line("    ret");

            Line("boot_desktop_folder_browser_close:");
            Format($"    movl $0, {Address(DesktopFolderBrowserLabel)}");
            Format($"    movl $0, {Address(FileDialogModeLabel)}");
            Format($"    call {view.FileDialogRedrawLabel}");
            Serial("boot_desktop_folder_closed_text", DesktopFolderClosedMessage);
            Line("    ret");

            Line("boot_desktop_folder_browser_open_document:");
            Line("    call boot_desktop_open_document");
            Line("    testl %eax, %eax");
            Format($"    jz {view.FileDialogRedrawLabel}");
            Line("    ret");
        }

        private void EmitDesktopOpenDocument(ApplicationView view, string handler)
        {
            (string label, int arity) = handlerLabel(handler, true);
            Line("boot_desktop_open_document:");
            Line("    pushl %eax");
            Line("    call boot_gui_edit_get_context");
            Line("    pushl %eax");
            Format($"    pushl {Address("boot_gui_edit_focused")}");
            Format($"    movl ${Address(label)}, {Address(view.FileDialogOpenHandlerLabel)}");
            Format($"    movl ${arity}, {Address(view.FileDialogOpenArityLabel)}");
            Format($"    movl ${FileDialogOpenMode}, {Address(FileDialogModeLabel)}");
            Format($"    movl $1, {Address(DesktopDocumentOpeningLabel)}");
            Line("    movl 8(%esp), %eax");
            Format($"    call {view.FileDialogCommitLabel}");
            Format($"    movl $0, {Address(DesktopDocumentOpeningLabel)}");
            Line("    testl %eax, %eax");
            Line("    jz boot_desktop_open_document_failed");
            Line("    addl $12, %esp");
            Format($"    movl $0, {Address(DesktopFolderBrowserLabel)}");
            if (view.IsForm)
                Format($"    movl $0, {Address(view.FormMinimizedLabel)}");
            EmitManagedWindowShow(view);
            Format($"    movl ${view.Id}, {Address("boot_application_active")}");
            Line("    call boot_view_redraw_scene");
            Serial(view.MessageLabel, view.Message);
            Serial("boot_desktop_document_opened_text", DesktopDocumentOpenedMessage);
            Line("    movl $1, %eax");
            Line("    ret");

            Line("boot_desktop_open_document_failed:");
            Line("    movl 4(%esp), %eax");
            Line("    call boot_gui_edit_use_context");
            Line("    popl %eax");
            Format($"    movl %eax, {Address("boot_gui_edit_focused")}");
            Line("    addl $8, %esp");
            Serial("boot_desktop_document_open_failed_text", DesktopDocumentOpenFailedMessage);
            Line("    xorl %eax, %eax");
            Line("    ret");
        }

        private void EmitFileExplorerFileOpening()
        {
            if (!applicationViews.Any(view => view.FileExplorerBounds is not null))
                return;

            Line("boot_file_explorer_open_file:");
            bool usesLegacyNavigation = !HasManagedWindows ||
                applicationViews.Any(view => view.FileExplorerBounds is not null && !view.IsManagedWindow);
            if (usesLegacyNavigation)
            {
                Line("    pushl %edx");
                Line("    pushl %ecx");
                Line("    call boot_application_push_parent");
                Line("    popl %ecx");
                Line("    popl %edx");
                Line("    testl %eax, %eax");
                Line("    jz .Lfile_explorer_open_return");
            }

            if (DesktopFileNotesView is not null)
            {
                Line("    cmpl $FS_FILE, %ecx");
                Line("    jne .Lfile_explorer_try_image");
                Line("    movl %edx, %eax");
                Line("    call boot_desktop_open_document");
                Line("    testl %eax, %eax");
                Line("    jnz .Lfile_explorer_open_return");
                Format($"    movl $0, {Address(FileDialogModeLabel)}");
                Line("    jmp .Lfile_explorer_open_cancel_parent");
                Line(".Lfile_explorer_try_image:");
            }
            if (FindBuiltInView("slike.arcticui") is { PixelCanvas: { ReadOnly: true }, InputField: { Field.Multiline: false } } imageView)
            {
                Line("    cmpl $FS_BINARY, %ecx");
                Line("    jne .Lfile_explorer_open_cancel_parent");
                Line("    pushl %edx");
                Line("    pushl $BOOT_TEXT");
                Line("    call boot_pixel_tools_view");
                Line("    addl $4, %esp");
                Line("    popl %edx");
                Line("    testl %eax, %eax");
                Line("    jz .Lfile_explorer_open_cancel_parent");
                Line("    pushl %edx");
                EmitEditContext(imageView.EditStateLabel);
                Line("    popl %eax");
                Line("    xorl %edx, %edx");
                Line("    call boot_gui_edit_load_document");
                if (imageView.IsForm)
                    Format($"    movl $0, {Address(imageView.FormMinimizedLabel)}");
                EmitManagedWindowShow(imageView);
                Format($"    movl ${imageView.Id}, {Address("boot_application_active")}");
                Line("    call boot_view_redraw_scene");
                Serial(imageView.MessageLabel, imageView.Message);
                Line("    movl $1, %eax");
                Line("    ret");
            }
            Line(".Lfile_explorer_open_cancel_parent:");
            if (usesLegacyNavigation)
                Format($"    decl {Address(ApplicationNavigationDepth)}");
            Line("    xorl %eax, %eax");
            Line(".Lfile_explorer_open_return:");
            Line("    ret");
        }

        private void EmitDesktopFileActionData()
        {
            if (DesktopFileNotesView is null)
                return;

            Line(".balign 4");
            Format($"{DesktopFolderBrowserLabel}:");
            Line("    .long 0");
            Format($"{DesktopDocumentOpeningLabel}:");
            Line("    .long 0");
            Format($"{DesktopOpenItemPathLabel}:");
            Line("    .zero 4 + FS_PATH_MAX + 1");
            EmitText("boot_desktop_folder_opened_text", DesktopFolderOpenedMessage);
            EmitText("boot_desktop_folder_closed_text", DesktopFolderClosedMessage);
            EmitText("boot_desktop_document_opened_text", DesktopDocumentOpenedMessage);
            EmitText("boot_desktop_document_open_failed_text", DesktopDocumentOpenFailedMessage);
        }
    }
}
