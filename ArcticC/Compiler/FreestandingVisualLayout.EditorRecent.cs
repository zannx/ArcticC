using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal string EditorRecentErrorLabel => Label("editor_recent_error", Id);
    }

    private sealed partial class AssemblyOutput
    {
        private const int RecentLimit = 5;
        private const int RecentX = 156;
        private const int RecentWidth = 712;
        private const int RecentHeight = 250;
        private const string RecentOpenedMessage = "GUI recent document opened\n";

        private static Bounds RecentRow(int index) =>
            new(RecentX + 8, EditorMenuFirstRow + index * EditorMenuRowHeight, RecentWidth - 16, EditorMenuRowHeight);

        private void DrawRecentDocuments(ApplicationView view, string done)
        {
            string notRecent = Label(view, "draw_not_recent");
            Format($"    cmpl ${(int)VisualEditorCommand.RecentMenu}, {Address(view.EditorMenuLabel)}");
            Format($"    jne {notRecent}");
            DrawRoundedRectangle(RecentX, EditorMenuY, RecentWidth, RecentHeight, EditorPanelBorder, radius: 8);
            DrawRoundedRectangle(RecentX + 1, EditorMenuY + 1, RecentWidth - 2, RecentHeight - 2, EditorPanel, radius: 7);
            Bounds header = new(RecentX + 8, EditorMenuY, RecentWidth - 16, EditorMenuFirstRow - EditorMenuY);
            DrawEditorIcon(EditorCommandIcon(VisualEditorCommand.RecentMenu), header);
            DrawText("Nedavne datoteke", EditorMenuY + 13, EditorInk, 2,
                FormattableString.Invariant($"${header.X + EditorIconLabelOffset}"));

            for (int index = 0; index < RecentLimit; index++)
            {
                string next = Label(view, $"recent_draw_next_{index}");
                string unselected = Label(view, $"recent_draw_unselected_{index}");
                Bounds row = RecentRow(index);
                Format($"    cmpl ${index}, {Address("boot_gui_notepad_recent_count")}");
                Format($"    jbe {next}");
                Format($"    cmpl ${index}, {Address(view.EditorMenuSelectionLabel)}");
                Format($"    jne {unselected}");
                DrawRoundedRectangle(row.X, row.Y + 1, row.Width, row.Height - 2, EditorHighlight, radius: 4);
                Line($"{unselected}:");
                DrawEditorIcon("document", row);
                Format($"    movl ${index}, %eax");
                Line("    call boot_gui_notepad_recent_path");
                Line("    addl $4, %eax");
                Push(-2, 2, EditorInk);
                Line("    pushl %eax");
                Push(row.Y + 7, row.X + EditorIconLabelOffset);
                Line("    call boot_gui_text_spaced");
                Line("    addl $24, %esp");
                Line($"{next}:");
            }

            string nonempty = Label(view, "recent_draw_nonempty");
            Format($"    cmpl $0, {Address("boot_gui_notepad_recent_count")}");
            Format($"    jne {nonempty}");
            DrawText("Zaenkrat ni nedavnih datotek.", EditorMenuFirstRow + 7, EditorInk, 2,
                FormattableString.Invariant($"${RecentX + 18}"));
            Line($"{nonempty}:");

            string noError = Label(view, "recent_draw_no_error");
            Format($"    cmpl $0, {Address(view.EditorRecentErrorLabel)}");
            Format($"    je {noError}");
            DrawText("Dokumenta ni bilo mogoče odpreti.", EditorMenuY + RecentHeight - 32, 0x873C45, 2,
                FormattableString.Invariant($"${RecentX + 18}"));
            Line($"{noError}:");
            Bounds close = new(RecentX + RecentWidth - 187, EditorMenuY + RecentHeight - 39, 179, EditorMenuRowHeight);
            DrawEditorIcon(EditorCommandIcon(VisualEditorCommand.Exit), close);
            DrawText("Zapri  Esc", close.Y + 7, EditorInk, 2,
                FormattableString.Invariant($"${close.X + EditorIconLabelOffset}"));
            Format($"    jmp {done}");
            Line($"{notRecent}:");
        }

        private void EmitRecentDocumentHitTests(ApplicationView view)
        {
            string nextOverlay = Label(view, "press_not_recent");
            Format($"    cmpl ${(int)VisualEditorCommand.RecentMenu}, {Address(view.EditorMenuLabel)}");
            Format($"    jne {nextOverlay}");
            for (int index = 0; index < RecentLimit; index++)
            {
                string next = Label(view, $"recent_press_next_{index}");
                EmitHitTest(RecentRow(index), next);
                Format($"    movl ${index}, %eax");
                Format($"    call {Label(view, "recent_open")}");
                Line("    jmp boot_view_press_complete");
                Line($"{next}:");
            }
            CloseEditorMenu(view, "boot_view_press_complete");
            Line($"{nextOverlay}:");
        }

        private void EmitRecentDocumentKeys(ApplicationView view)
        {
            string next = Label(view, "keys_not_recent");
            string up = Label(view, "recent_keys_up");
            string down = Label(view, "recent_keys_down");
            string redraw = Label(view, "recent_keys_redraw");
            string close = Label(view, "recent_keys_close");
            string pick = Label(view, "recent_keys_pick");
            Format($"    cmpl ${(int)VisualEditorCommand.RecentMenu}, {Address(view.EditorMenuLabel)}");
            Format($"    jne {next}");
            Line("    cmpl $27, %edx");
            Format($"    je {close}");
            Format($"    cmpl $0, {Address("boot_gui_notepad_recent_count")}");
            Line("    je boot_view_key_complete");
            Line("    cmpl $0x110048, %edx");
            Format($"    je {up}");
            Line("    cmpl $0x110050, %edx");
            Format($"    je {down}");
            Line("    cmpl $10, %edx");
            Format($"    je {pick}");
            Line("    cmpl $13, %edx");
            Line("    jne boot_view_key_complete");
            Line($"{pick}:");
            Format($"    movl {Address(view.EditorMenuSelectionLabel)}, %eax");
            Format($"    call {Label(view, "recent_open")}");
            Line("    jmp boot_view_key_complete");
            Line($"{close}:");
            CloseEditorMenu(view, "boot_view_key_complete");

            Line($"{up}:");
            Format($"    decl {Address(view.EditorMenuSelectionLabel)}");
            Format($"    jns {redraw}");
            Format($"    movl {Address("boot_gui_notepad_recent_count")}, %eax");
            Line("    decl %eax");
            Format($"    movl %eax, {Address(view.EditorMenuSelectionLabel)}");
            Format($"    jmp {redraw}");
            Line($"{down}:");
            Format($"    incl {Address(view.EditorMenuSelectionLabel)}");
            Format($"    movl {Address(view.EditorMenuSelectionLabel)}, %eax");
            Format($"    cmpl {Address("boot_gui_notepad_recent_count")}, %eax");
            Format($"    jb {redraw}");
            Format($"    movl $0, {Address(view.EditorMenuSelectionLabel)}");
            Line($"{redraw}:");
            Line("    call boot_view_redraw_scene");
            Line("    jmp boot_view_key_complete");
            Line($"{next}:");
        }

        private void EmitRecentDocumentOpen(ApplicationView view, ButtonTarget open)
        {
            string noEntry = Label(view, "recent_open_missing");
            string failed = Label(view, "recent_open_failed");
            Line($"{Label(view, "recent_open")}:");
            Line("    call boot_gui_notepad_recent_path");
            Line("    testl %eax, %eax");
            Format($"    jz {noEntry}");
            Line("    pushl %eax");
            EmitFileDialogOpenHandler(view, open);
            Format($"    movl ${FileDialogOpenMode}, {Address(FileDialogModeLabel)}");
            Format($"    movl $0, {Address(view.EditorMenuLabel)}");
            Line("    popl %eax");
            Format($"    call {view.FileDialogCommitLabel}");
            Line("    testl %eax, %eax");
            Format($"    jz {failed}");
            Serial(Label(view, "recent_opened_text"), RecentOpenedMessage);
            Line("    ret");
            Line($"{failed}:");
            Format($"    movl $0, {Address(FileDialogModeLabel)}");
            Format($"    movl ${(int)VisualEditorCommand.RecentMenu}, {Address(view.EditorMenuLabel)}");
            Format($"    movl $1, {Address(view.EditorRecentErrorLabel)}");
            Line("    jmp boot_view_redraw_scene");
            Line($"{noEntry}:");
            Line("    ret");
        }
    }
}
