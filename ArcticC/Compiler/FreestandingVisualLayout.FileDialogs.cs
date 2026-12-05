namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal string FileDialogRedrawLabel => Label("file_dialog_redraw", Id);
        internal string FileDialogPaintLabel => Label("file_dialog_paint", Id);
    }

    private sealed partial class AssemblyOutput
    {
        private const int FileDialogWidth = 688;
        private const int FileDialogHeight = 460;
        private const int FileDialogRows = 6;
        private const int FileDialogRowHeight = 40;
        private const int FileDialogForeground = 0x182940;
        private const int FileDialogMuted = 0x425D7B;
        private const int FileDialogControl = 0xE5ECF6;
        private const int FileDialogPrimary = 0x2757A4;
        private const int FileDialogWarning = 0x9D451B;
        private const string FileDialogOverwriteLabel = "boot_file_dialog_overwrite";
        private const string FileDialogModeLabel = "boot_file_picker_mode";
        private const string FileDialogFolderModeLabel = "boot_file_picker_creating_folder";
        private const string FileDialogFolderCreatedMessage = "GUI file picker folder created\n";
        private const string FileDialogFolderCancelledMessage = "GUI file picker folder cancelled\n";

        private bool HasFileDialogApplications => applicationViews.Any(view => view.HasFileDialogs);

        private Bounds FileDialogBounds()
        {
            int height = ScreenHeight - applicationTaskbarHeight;
            if (height < FileDialogHeight + 2 * DesktopMargin)
                throw new NativeCompilationException("The desktop work area is too short for the file picker.");
            return new Bounds((ScreenWidth - FileDialogWidth) / 2, (height - FileDialogHeight) / 2,
                FileDialogWidth, FileDialogHeight);
        }

        private static Bounds FileDialogBox(Bounds frame, int x, int y, int width, int height) =>
            new(frame.X + x, frame.Y + y, width, height);

        private static Bounds FileDialogRow(Bounds frame, int row) =>
            FileDialogBox(frame, 20, 101 + row * FileDialogRowHeight, 648, FileDialogRowHeight);

        private static Bounds FileDialogParent(Bounds frame) => FileDialogBox(frame, 530, 56, 138, 36);
        private static Bounds FileDialogPrevious(Bounds frame) => FileDialogBox(frame, 20, 414, 114, 34);
        private static Bounds FileDialogNext(Bounds frame) => FileDialogBox(frame, 145, 414, 114, 34);
        private static Bounds FileDialogNewFolder(Bounds frame) => FileDialogBox(frame, 267, 414, 115, 34);
        private static Bounds FileDialogCancel(Bounds frame) => FileDialogBox(frame, 390, 414, 124, 34);
        private static Bounds FileDialogConfirm(Bounds frame) => FileDialogBox(frame, 528, 414, 140, 34);

        private static string FileDialogLabel(ApplicationView view, string action) =>
            FormattableString.Invariant($"boot_file_dialog_{view.Id}_{action}");

        private void DrawFileDialog(ApplicationView view)
        {
            if (view.HasFileDialogs)
            {
                RegisterFileDialogHints(view, FileDialogBounds());
                Format($"    call {view.FileDialogPaintLabel}");
            }
        }

        private void EmitFileDialogPainter(ApplicationView view)
        {
            string done = FileDialogLabel(view, "draw_done");
            string open = FileDialogLabel(view, "title_open");
            string folder = FileDialogLabel(view, "title_folder");
            string titleDone = FileDialogLabel(view, "title_done");
            Format($"{view.FileDialogPaintLabel}:");
            Format($"    cmpl $0, {Address(FileDialogModeLabel)}");
            Format($"    je {done}");
            SetOrigin("boot_gui_center_x", null);
            Bounds frame = FileDialogBounds();
            DrawRoundedRectangle(frame.X, frame.Y, frame.Width, frame.Height, 0xB8C6D9, 16);
            DrawRoundedRectangle(frame.X + 2, frame.Y + 2, frame.Width - 4, frame.Height - 4, 0xF8FAFC, 14);
            DrawRoundedRectangle(frame.X + 2, frame.Y + 2, frame.Width - 4, 46, 0xE6EDF8, 14);
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {folder}");
            Format($"    cmpl $1, {Address(FileDialogModeLabel)}");
            Format($"    je {open}");
            DrawFileDialogText("Shrani kot", frame.X + 20, frame.Y + 13, FileDialogForeground, scale: 3);
            Format($"    jmp {titleDone}");
            Format($"{open}:");
            if (view == DesktopFileNotesView)
            {
                string attached = FileDialogLabel(view, "title_attached");
                Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
                Format($"    je {attached}");
                DrawFileDialogText("Datoteke", frame.X + 20, frame.Y + 13, FileDialogForeground, scale: 3);
                Format($"    jmp {titleDone}");
                Format($"{attached}:");
            }
            DrawFileDialogText("Odpri dokument", frame.X + 20, frame.Y + 13, FileDialogForeground, scale: 3);
            Format($"    jmp {titleDone}");
            Format($"{folder}:");
            DrawFileDialogText("Nova mapa", frame.X + 20, frame.Y + 13, FileDialogForeground, scale: 3);
            Format($"{titleDone}:");

            DrawFileDialogText("Mapa:", frame.X + 20, frame.Y + 66, FileDialogMuted);
            DrawFileDialogValue($"${Address("boot_file_picker_directory")}", frame.X + 91,
                frame.Y + 66, FileDialogForeground, 34);
            DrawFileDialogParentButton(view, frame);
            for (int row = 0; row < FileDialogRows; row++)
                DrawFileDialogRow(view, frame, row);

            DrawFileDialogName(view, frame);
            DrawFileDialogStatus(view, frame);
            DrawFileDialogFooter(view, frame);
            Format($"{done}:");
            Line("    ret");
        }

        private void DrawFileDialogText(string text, int x, int y, int color, int scale = 2) =>
            DrawText(text, y, color, scale, FormattableString.Invariant($"${x}"));

        private void DrawFileDialogValue(string textOperand, int x, int y, int color, int columns, bool filename = false)
        {
            if (filename)
            {
                Format($"    pushl {Address("boot_file_picker_filename_selected")}");
                Format($"    pushl {Address("boot_file_picker_filename_cursor")}");
            }
            else
                Push(0, -1);
            Push(columns, color);
            Format($"    pushl {textOperand}");
            Push(y, x);
            Line("    call boot_file_dialog_text");
            Line("    addl $28, %esp");
        }

        private void DrawFileDialogButton(Bounds bounds, string icon, int background, int foreground)
        {
            DrawRoundedRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, background, 7);
            DrawSystemIcon(bounds, icon, foreground);
        }

        private void DrawFileDialogParentButton(ApplicationView view, Bounds frame)
        {
            string disabled = FileDialogLabel(view, "parent_disabled");
            string done = FileDialogLabel(view, "parent_done");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {disabled}");
            Format($"    cmpl $1, {Address("boot_file_picker_directory")}");
            Format($"    jle {disabled}");
            DrawFileDialogButton(FileDialogParent(frame), "action-up", FileDialogControl, FileDialogForeground);
            Format($"    jmp {done}");
            Format($"{disabled}:");
            DrawFileDialogButton(FileDialogParent(frame), "action-up", 0xEBEFF4, 0x687A91);
            Format($"{done}:");
        }

        private void DrawFileDialogRow(ApplicationView view, Bounds frame, int row)
        {
            Bounds bounds = FileDialogRow(frame, row);
            string selected = FileDialogLabel(view, $"row_selected_{row}");
            string unselected = FileDialogLabel(view, $"row_unselected_{row}");
            string fillDone = FileDialogLabel(view, $"row_filled_{row}");
            string file = FileDialogLabel(view, $"row_file_{row}");
            string text = FileDialogLabel(view, $"row_text_{row}");
            string done = FileDialogLabel(view, $"row_done_{row}");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {unselected}");
            Format($"    cmpl ${row}, {Address("boot_file_picker_selected")}");
            Format($"    je {selected}");
            Format($"{unselected}:");
            DrawRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, row % 2 == 0 ? 0xFFFFFF : 0xF3F6FB);
            Format($"    jmp {fillDone}");
            Format($"{selected}:");
            DrawRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, 0xD8E9FC);
            Format($"{fillDone}:");

            Format($"    movl ${row}, %eax");
            Line("    call boot_file_picker_row");
            Line("    testl %eax, %eax");
            Format($"    jz {done}");
            Line("    pushl %eax");
            Line("    cmpl $1, %edx");
            Format($"    jne {file}");
            DrawFileDialogText("Mapa", bounds.X + 12, bounds.Y + 12, FileDialogMuted);
            Format($"    jmp {text}");
            Format($"{file}:");
            DrawFileDialogText("Datoteka", bounds.X + 12, bounds.Y + 12, FileDialogMuted);
            Format($"{text}:");
            Line("    popl %eax");
            DrawFileDialogValue("%eax", bounds.X + 120, bounds.Y + 12, FileDialogForeground, 44);
            Format($"{done}:");
        }

        private void DrawFileDialogName(ApplicationView view, Bounds frame)
        {
            string saveAs = FileDialogLabel(view, "filename_save_as");
            string folder = FileDialogLabel(view, "filename_folder");
            string inputField = FileDialogLabel(view, "filename_input");
            string done = FileDialogLabel(view, "filename_done");
            Format($"    cmpl $2, {Address(FileDialogModeLabel)}");
            Format($"    je {saveAs}");
            DrawFileDialogText("Izberi datoteko ali odpri mapo.", frame.X + 20, frame.Y + 358, FileDialogMuted);
            Format($"    jmp {done}");
            Format($"{saveAs}:");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {folder}");
            DrawFileDialogText("Ime datoteke", frame.X + 20, frame.Y + 358, FileDialogForeground);
            Format($"    jmp {inputField}");
            Format($"{folder}:");
            DrawFileDialogText("Ime mape", frame.X + 20, frame.Y + 358, FileDialogForeground);
            Format($"{inputField}:");
            Bounds input = FileDialogBox(frame, 174, 348, 494, 36);
            DrawRoundedRectangle(input.X, input.Y, input.Width, input.Height, 0x4569B9, 7);
            DrawRoundedRectangle(input.X + 2, input.Y + 2, input.Width - 4, input.Height - 4, 0xFFFFFF, 5);
            DrawFileDialogValue($"${Address("boot_file_picker_filename")}", input.X + 10,
                input.Y + 10, FileDialogForeground, 39, filename: true);
            Format($"{done}:");
        }

        private void DrawFileDialogStatus(ApplicationView view, Bounds frame)
        {
            string done = FileDialogLabel(view, "status_done");
            string overwrite = FileDialogLabel(view, "status_overwrite");
            string invalidFolderName = FileDialogLabel(view, "status_invalid_folder_name");
            string[] errors =
            [
                "Izberi datoteko ali vpiši veljavno ime.",
                "Shramba v gostu ni na voljo.",
                "Izbrana pot je mapa.",
                "Datoteke ni mogoče prebrati.",
                "Shranjevanje ni uspelo. Osnutek je ohranjen.",
                "Vsi zavihki so zasedeni.",
                "Mapa ali datoteka s tem imenom že obstaja.",
                "Mape ni mogoče ustvariti.",
            ];
            Format($"    movl {Address("boot_file_picker_error")}, %eax");
            for (int index = 0; index < errors.Length; index++)
            {
                Format($"    cmpl ${index + 1}, %eax");
                Format($"    je {FileDialogLabel(view, $"status_error_{index}")}");
            }
            Format($"    cmpl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    jne {overwrite}");
            Format($"    jmp {done}");
            for (int index = 0; index < errors.Length; index++)
            {
                Format($"{FileDialogLabel(view, $"status_error_{index}")}:");
                if (index == 0)
                {
                    Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
                    Format($"    jne {invalidFolderName}");
                }
                DrawFileDialogText(errors[index], frame.X + 20, frame.Y + 390, FileDialogWarning);
                Format($"    jmp {done}");
            }
            Format($"{invalidFolderName}:");
            DrawFileDialogText("Vpiši veljavno ime mape.", frame.X + 20, frame.Y + 390, FileDialogWarning);
            Format($"    jmp {done}");
            Format($"{overwrite}:");
            DrawFileDialogText("Datoteka obstaja. Potrdi prepis.",
                frame.X + 20, frame.Y + 390, FileDialogWarning);
            Format($"{done}:");
        }

        private void DrawFileDialogFooter(ApplicationView view, Bounds frame)
        {
            DrawFileDialogPageButton(view, FileDialogPrevious(frame), "action-back", "boot_file_picker_page_index", "previous");
            DrawFileDialogPageButton(view, FileDialogNext(frame), "action-next", "boot_file_picker_has_next", "next");
            string folder = FileDialogLabel(view, "confirm_create_folder");
            string overwrite = FileDialogLabel(view, "confirm_overwrite");
            string save = FileDialogLabel(view, "confirm_save");
            string done = FileDialogLabel(view, "confirm_painted");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {folder}");
            DrawFileDialogNewFolderButton(view, frame);
            DrawFileDialogButton(FileDialogCancel(frame), "action-cancel", FileDialogControl, FileDialogForeground);
            Format($"    cmpl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    jne {overwrite}");
            Format($"    cmpl $2, {Address(FileDialogModeLabel)}");
            Format($"    je {save}");
            DrawFileDialogButton(FileDialogConfirm(frame), "action-open", FileDialogPrimary, 0xFFFFFF);
            Format($"    jmp {done}");
            Format($"{save}:");
            DrawFileDialogButton(FileDialogConfirm(frame), "action-save", FileDialogPrimary, 0xFFFFFF);
            Format($"    jmp {done}");
            Format($"{overwrite}:");
            DrawFileDialogButton(FileDialogConfirm(frame), "action-confirm", FileDialogWarning, 0xFFFFFF);
            Format($"    jmp {done}");
            Format($"{folder}:");
            DrawFileDialogButton(FileDialogCancel(frame), "action-back", FileDialogControl, FileDialogForeground);
            DrawFileDialogButton(FileDialogConfirm(frame), "action-confirm", FileDialogPrimary, 0xFFFFFF);
            Format($"{done}:");
        }

        private void DrawFileDialogNewFolderButton(ApplicationView view, Bounds frame)
        {
            string disabled = FileDialogLabel(view, "new_folder_disabled");
            string done = FileDialogLabel(view, "new_folder_painted");
            Format($"    cmpl $2, {Address(FileDialogModeLabel)}");
            Format($"    jne {done}");
            Format($"    cmpl $2, {Address("boot_file_picker_error")}");
            Format($"    je {disabled}");
            DrawFileDialogButton(FileDialogNewFolder(frame), "action-add", FileDialogControl, FileDialogForeground);
            Format($"    jmp {done}");
            Format($"{disabled}:");
            DrawFileDialogButton(FileDialogNewFolder(frame), "action-add", 0xEBEFF4, 0x687A91);
            Format($"{done}:");
        }

        private void DrawFileDialogPageButton(ApplicationView view, Bounds bounds, string icon, string available, string action)
        {
            string disabled = FileDialogLabel(view, action + "_disabled");
            string done = FileDialogLabel(view, action + "_done");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {disabled}");
            Format($"    cmpl $0, {Address(available)}");
            Format($"    je {disabled}");
            DrawFileDialogButton(bounds, icon, FileDialogControl, FileDialogForeground);
            Format($"    jmp {done}");
            Format($"{disabled}:");
            DrawFileDialogButton(bounds, icon, 0xEBEFF4, 0x687A91);
            Format($"{done}:");
        }

        private void EmitFileDialogHitTests()
        {
            if (!HasFileDialogApplications)
                return;

            Format($"    cmpl $0, {Address(FileDialogModeLabel)}");
            Line("    je boot_file_dialog_after_hit_tests");
            Bounds frame = FileDialogBounds();
            foreach (ApplicationView view in applicationViews.Where(view => view.HasFileDialogs))
            {
                string nextView = FileDialogLabel(view, "hit_next");
                string regularNavigation = FileDialogLabel(view, "hit_navigation");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {nextView}");
                if (view == DesktopFileNotesView)
                    Line("boot_desktop_folder_browser_hit:");
                EmitFileDialogHit(view, FileDialogCancel(frame), "cancel", FileDialogLabel(view, "cancel"));
                EmitFileDialogHit(view, FileDialogConfirm(frame), "confirm", FileDialogLabel(view, "confirm"));
                Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
                Line("    jne boot_view_press_complete");
                Format($"    cmpl $2, {Address(FileDialogModeLabel)}");
                Format($"    jne {regularNavigation}");
                EmitFileDialogHit(view, FileDialogNewFolder(frame), "new_folder", "boot_file_picker_begin_folder", update: true);
                Format($"{regularNavigation}:");
                EmitFileDialogHit(view, FileDialogParent(frame), "parent", "boot_file_picker_go_parent", update: true);
                EmitFileDialogHit(view, FileDialogPrevious(frame), "previous", "boot_file_picker_page", update: true, argument: -1);
                EmitFileDialogHit(view, FileDialogNext(frame), "next", "boot_file_picker_page", update: true, argument: 1);
                for (int row = 0; row < FileDialogRows; row++)
                    EmitFileDialogHit(view, FileDialogRow(frame, row), $"row_{row}", "boot_file_picker_select", update: true, argument: row);
                Line("    jmp boot_view_press_complete");
                Format($"{nextView}:");
            }
            Line("    jmp boot_view_press_complete");
            Line("boot_file_dialog_after_hit_tests:");
        }

        private void EmitFileDialogHit(ApplicationView view, Bounds bounds, string target, string operation,
            bool update = false, int? argument = null)
        {
            string outside = FileDialogLabel(view, "hit_outside_" + target);
            EmitHitTest(bounds, outside, ScreenAnchor.TopCenter);
            if (argument is int value)
                Format($"    movl ${value}, %eax");
            Format($"    call {operation}");
            if (update)
                Format($"    call {FileDialogLabel(view, "update")}");
            Line("    jmp boot_view_press_complete");
            Format($"{outside}:");
        }

        private void EmitFileDialogKeys()
        {
            if (!HasFileDialogApplications)
                return;

            Format($"    cmpl $0, {Address(FileDialogModeLabel)}");
            Line("    je boot_file_dialog_after_keys");
            foreach (ApplicationView view in applicationViews.Where(view => view.HasFileDialogs))
            {
                string nextView = FileDialogLabel(view, "key_next");
                string cancel = FileDialogLabel(view, "key_cancel");
                string confirm = FileDialogLabel(view, "key_confirm");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {nextView}");
                if (view == DesktopFileNotesView)
                    Line("boot_desktop_folder_browser_key:");
                Line("    cmpl $27, %edx");
                Format($"    je {cancel}");
                Line("    cmpl $10, %edx");
                Format($"    je {confirm}");
                Line("    cmpl $13, %edx");
                Format($"    je {confirm}");
                Format($"    cmpl $2, {Address(FileDialogModeLabel)}");
                Line("    jne boot_view_key_complete");
                Line("    movl %edx, %eax");
                Line("    call boot_file_picker_key");
                Format($"    call {FileDialogLabel(view, "update")}");
                Line("    jmp boot_view_key_complete");
                Format($"{cancel}:");
                Format($"    call {FileDialogLabel(view, "cancel")}");
                Line("    jmp boot_view_key_complete");
                Format($"{confirm}:");
                Format($"    call {FileDialogLabel(view, "confirm")}");
                Line("    jmp boot_view_key_complete");
                Format($"{nextView}:");
            }
            Line("    jmp boot_view_key_complete");
            Line("boot_file_dialog_after_keys:");
        }

        private void EmitFileDialogActions(ApplicationView view)
        {
            if (!view.HasFileDialogs)
                return;

            EmitFileDialogPainter(view);
            Format($"{view.FileDialogRedrawLabel}:");
            EmitRegionUpdate(FileDialogBounds(), anchor: ScreenAnchor.TopCenter);
            Line("    ret");

            string cancelDialog = FileDialogLabel(view, "cancel_dialog");
            Format($"{FileDialogLabel(view, "cancel")}:");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    je {cancelDialog}");
            Line("    call boot_file_picker_cancel_folder");
            Serial("boot_file_dialog_folder_cancelled_text", FileDialogFolderCancelledMessage);
            Format($"    jmp {view.FileDialogRedrawLabel}");
            Format($"{cancelDialog}:");
            if (view == DesktopFileNotesView)
            {
                Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
                Line("    jne boot_desktop_folder_browser_close");
            }
            Format($"    movl $0, {Address(FileDialogModeLabel)}");
            Format($"    movl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    jmp {view.FileDialogRedrawLabel}");

            string unchanged = FileDialogLabel(view, "unchanged");
            Format($"{FileDialogLabel(view, "update")}:");
            Line("    testl %eax, %eax");
            Format($"    jz {unchanged}");
            Format($"    movl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    jmp {view.FileDialogRedrawLabel}");
            Format($"{unchanged}:");
            Line("    ret");

            string commit = FileDialogLabel(view, "commit_selected_path");
            string createFolder = FileDialogLabel(view, "commit_new_folder");
            Format($"{FileDialogLabel(view, "confirm")}:");
            Format($"    cmpl $0, {Address(FileDialogFolderModeLabel)}");
            Format($"    jne {createFolder}");
            Line("    call boot_file_picker_choice");
            Line("    testl %eax, %eax");
            Format($"    jz {view.FileDialogRedrawLabel}");
            Format($"    cmpl $2, {Address(FileDialogModeLabel)}");
            Format($"    jne {commit}");
            Line("    testl %edx, %edx");
            Format($"    jz {commit}");
            Format($"    cmpl $0, {Address(FileDialogOverwriteLabel)}");
            Format($"    jne {commit}");
            Format($"    movl $1, {Address(FileDialogOverwriteLabel)}");
            Format($"    jmp {view.FileDialogRedrawLabel}");

            Format($"{commit}:");
            if (view == DesktopFileNotesView)
            {
                Format($"    cmpl $0, {Address(DesktopFolderBrowserLabel)}");
                Line("    jne boot_desktop_folder_browser_open_document");
            }
            Format($"    call {view.FileDialogCommitLabel}");
            Line("    testl %eax, %eax");
            Format($"    jz {view.FileDialogRedrawLabel}");
            Format($"    movl $0, {Address(FileDialogOverwriteLabel)}");
            Line("    ret");

            Format($"{createFolder}:");
            Line("    call boot_file_picker_create_folder");
            Line("    testl %eax, %eax");
            Format($"    jz {view.FileDialogRedrawLabel}");
            Serial("boot_file_dialog_folder_created_text", FileDialogFolderCreatedMessage);
            Format($"    jmp {view.FileDialogRedrawLabel}");
        }

        private void EmitFileDialogData()
        {
            if (!HasFileDialogApplications)
                return;

            EmitFileDialogTextPainter();
            Line(".balign 4");
            Format($"{FileDialogOverwriteLabel}:");
            Line("    .long 0");
            EmitText("boot_file_dialog_folder_created_text", FileDialogFolderCreatedMessage);
            EmitText("boot_file_dialog_folder_cancelled_text", FileDialogFolderCancelledMessage);
        }

        private void EmitFileDialogTextPainter()
        {
            // Folder and filenames are length-prefixed UTF-8. Copy a bounded window without
            // chopping a character and let the shared font renderer handle unsupported glyphs.
            Format($".set FILE_DIALOG_SELECTION_COLOR, {FileDialogPrimary}");
            Line("""
                .set FILE_DIALOG_CARET_COLUMN, -16
                .set FILE_DIALOG_TEXT_END, -20
                .set FILE_DIALOG_TEXT_BUFFER, FILE_DIALOG_TEXT_END - (FS_PATH_MAX + 1)

                # cdecl text(x, y, text, color, columns, caret byte offset or -1, selected).
                boot_file_dialog_text:
                    pushl %ebp
                    movl %esp, %ebp
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    subl $(-12 - FILE_DIALOG_TEXT_BUFFER), %esp

                    movl 16(%ebp), %esi
                    movl (%esi), %ecx
                    movl $FS_PATH_MAX, %eax
                    cmpl %eax, %ecx
                    cmoval %eax, %ecx
                    addl $4, %esi
                    leal (%esi,%ecx), %edi
                    movl %edi, FILE_DIALOG_TEXT_END(%ebp)
                    movl %esi, %ebx
                    movl $-1, FILE_DIALOG_CARET_COLUMN(%ebp)
                    movl 28(%ebp), %eax
                    testl %eax, %eax
                    js .Lfile_dialog_text_window
                    cmpl %ecx, %eax
                    cmoval %ecx, %eax

                    leal (%esi,%eax), %edx
                    movl %esi, %eax
                    xorl %ecx, %ecx
                .Lfile_dialog_text_count_to_caret:
                    cmpl %edx, %eax
                    jae .Lfile_dialog_text_scroll
                    movzbl (%eax), %edi
                    andl $0xc0, %edi
                    cmpl $0x80, %edi
                    je .Lfile_dialog_text_count_next
                    incl %ecx
                .Lfile_dialog_text_count_next:
                    incl %eax
                    jmp .Lfile_dialog_text_count_to_caret

                .Lfile_dialog_text_scroll:
                    movl 24(%ebp), %eax
                    cmpl $0, 32(%ebp)
                    jne .Lfile_dialog_text_fit_caret
                    decl %eax
                .Lfile_dialog_text_fit_caret:
                    cmpl %eax, %ecx
                    jbe .Lfile_dialog_text_save_caret
                    movl %ecx, %edx
                    subl %eax, %edx
                    movl %eax, %ecx
                .Lfile_dialog_text_skip_character:
                    incl %ebx
                    cmpl FILE_DIALOG_TEXT_END(%ebp), %ebx
                    jae .Lfile_dialog_text_save_caret
                    movzbl (%ebx), %eax
                    andl $0xc0, %eax
                    cmpl $0x80, %eax
                    je .Lfile_dialog_text_skip_character
                    decl %edx
                    jnz .Lfile_dialog_text_skip_character
                .Lfile_dialog_text_save_caret:
                    movl %ecx, FILE_DIALOG_CARET_COLUMN(%ebp)

                .Lfile_dialog_text_window:
                    movl %ebx, %eax
                    movl 24(%ebp), %edx
                .Lfile_dialog_text_find_end:
                    cmpl FILE_DIALOG_TEXT_END(%ebp), %eax
                    jae .Lfile_dialog_text_copy
                    movzbl (%eax), %ecx
                    andl $0xc0, %ecx
                    cmpl $0x80, %ecx
                    je .Lfile_dialog_text_next_byte
                    testl %edx, %edx
                    jz .Lfile_dialog_text_copy
                    decl %edx
                .Lfile_dialog_text_next_byte:
                    incl %eax
                    jmp .Lfile_dialog_text_find_end

                .Lfile_dialog_text_copy:
                    movl %eax, %ecx
                    subl %ebx, %ecx
                    movl %ebx, %esi
                    leal FILE_DIALOG_TEXT_BUFFER(%ebp), %edi
                    cld
                    rep movsb
                    movb $0, (%edi)
                    movl 20(%ebp), %ebx
                    cmpl $0, 32(%ebp)
                    je .Lfile_dialog_text_paint
                    movl $-1, FILE_DIALOG_CARET_COLUMN(%ebp)
                    movl 24(%ebp), %ecx
                    subl %edx, %ecx
                    jz .Lfile_dialog_text_paint
                    imull $(GUI_CELL_WIDTH * 2), %ecx
                    pushl $FILE_DIALOG_SELECTION_COLOR
                    pushl $(GUI_CELL_HEIGHT * 2)
                    pushl %ecx
                    pushl 12(%ebp)
                    pushl 8(%ebp)
                    call boot_gui_fill
                    addl $20, %esp
                    movl $0xffffff, %ebx
                .Lfile_dialog_text_paint:
                    leal FILE_DIALOG_TEXT_BUFFER(%ebp), %eax
                    pushl $2
                    pushl %ebx
                    pushl %eax
                    pushl 12(%ebp)
                    pushl 8(%ebp)
                    call boot_gui_text
                    addl $20, %esp

                    movl FILE_DIALOG_CARET_COLUMN(%ebp), %eax
                    testl %eax, %eax
                    js .Lfile_dialog_text_done
                    imull $(GUI_CELL_WIDTH * 2), %eax
                    addl 8(%ebp), %eax
                    movl 12(%ebp), %edx
                    incl %edx
                    pushl 20(%ebp)
                    pushl $(GUI_CELL_HEIGHT * 2 - 2)
                    pushl $2
                    pushl %edx
                    pushl %eax
                    call boot_gui_fill
                .Lfile_dialog_text_done:
                    leal -12(%ebp), %esp
                    popl %edi
                    popl %esi
                    popl %ebx
                    popl %ebp
                    ret
                """);
        }
    }
}
