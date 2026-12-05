using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal string EditorMenuLabel => Label("editor_menu", Id);
        internal string EditorMenuSelectionLabel => Label("editor_menu_selection", Id);
        internal string EditorDispatchLabel => Label("editor_dispatch", Id);
        internal string EditorFinishLabel => Label("editor_finish", Id);
        internal Bounds? EditorStatusBounds { get; set; }
    }

    private sealed partial class AssemblyOutput
    {
        private const int EditorMenuX = 300;
        private const int EditorMenuY = 164;
        private const int EditorMenuWidth = 424;
        private const int EditorMenuFirstRow = EditorMenuY + 45;
        private const int EditorMenuRowHeight = 30;
        private const int EditorIconSize = 22;
        private const int EditorIconInset = 10;
        private const int EditorIconLabelOffset = EditorIconInset * 2 + EditorIconSize;
        private const string EditorIconDirectory = "ArcticC.SystemTemplate.apps/belezka/icons/notepad-";
        private const int EditorPanel = 0xEAF1F5;
        private const int EditorPanelBorder = 0x7B98A8;
        private const int EditorHighlight = 0xC4DBE5;
        private const int EditorInk = 0x173148;
        private static readonly Lazy<Dictionary<string, string>> EditorIconResourceNames = new(() =>
            typeof(FreestandingVisualLayout).Assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("ArcticC.SystemTemplate.apps/", StringComparison.Ordinal))
                .ToDictionary(name => name.Replace('\\', '/'), StringComparer.Ordinal));
        private readonly Dictionary<string, WidgetImage> editorIcons = new(StringComparer.Ordinal);
        private static readonly EditorMenu[] EditorMenus =
        [
            new(VisualEditorCommand.FileMenu, "Datoteka",
            [
                new("Nov zavihek", VisualEditorCommand.NewTab, "Ctrl+N"),
                new("Odpri", VisualEditorCommand.Open, "Ctrl+O"),
                new("Nedavne datoteke", VisualEditorCommand.RecentMenu),
                new("Shrani", VisualEditorCommand.Save, "Ctrl+S"),
                new("Shrani kot", VisualEditorCommand.SaveAs, "Ctrl+Shift+S"),
                new("Zapri zavihek", VisualEditorCommand.CloseTab, "Ctrl+W"),
                new("Zapri okno", VisualEditorCommand.Exit),
            ]),
            new(VisualEditorCommand.EditMenu, "Uredi",
            [
                new("Razveljavi", VisualEditorCommand.Undo, "Ctrl+Z"),
                new("Ponovi", VisualEditorCommand.Redo, "Ctrl+Y"),
                new("Izreži", VisualEditorCommand.Cut, "Ctrl+X"),
                new("Kopiraj", VisualEditorCommand.Copy, "Ctrl+C"),
                new("Prilepi", VisualEditorCommand.Paste, "Ctrl+V"),
                new("Izbriši", VisualEditorCommand.DeleteSelection, "Delete"),
                new("Izberi vse", VisualEditorCommand.SelectAll, "Ctrl+A"),
                new("Najdi", VisualEditorCommand.Find, "Ctrl+F"),
                new("Najdi naslednje", VisualEditorCommand.FindNext, "F3"),
                new("Najdi prejšnje", VisualEditorCommand.FindPrevious, "Shift+F3"),
                new("Zamenjaj", VisualEditorCommand.Replace, "Ctrl+H"),
                new("Pojdi na vrstico", VisualEditorCommand.GoTo, "Ctrl+G"),
                new("Vstavi čas in datum", VisualEditorCommand.InsertDate, "F5"),
                new("Preveri črkovanje", VisualEditorCommand.Spelling, "F7"),
                new("Uporabi predlog", VisualEditorCommand.AcceptSpelling, "Ctrl+F7"),
            ]),
            new(VisualEditorCommand.ViewMenu, "Pogled",
            [
                new("Prelom vrstic", VisualEditorCommand.WordWrap),
                new("Povečaj", VisualEditorCommand.ZoomIn, "Ctrl++"),
                new("Pomanjšaj", VisualEditorCommand.ZoomOut, "Ctrl+-"),
                new("Privzeta velikost", VisualEditorCommand.ZoomReset, "Ctrl+0"),
                new("Predogled / vir", VisualEditorCommand.MarkdownPreview),
            ]),
            new(VisualEditorCommand.MarkdownMenu, "Markdown",
            [
                new("Naslov", VisualEditorCommand.Heading),
                new("Označen seznam", VisualEditorCommand.Bullets),
                new("Oštevilčen seznam", VisualEditorCommand.NumberedList),
                new("Zamakni element", VisualEditorCommand.IndentList),
                new("Krepko", VisualEditorCommand.Bold, "Ctrl+B"),
                new("Ležeče", VisualEditorCommand.Italic, "Ctrl+I"),
                new("Prečrtano", VisualEditorCommand.Strikethrough),
                new("Povezava", VisualEditorCommand.Link, "Ctrl+K"),
                new("Lokalna slika", VisualEditorCommand.Image),
                new("Tabela", VisualEditorCommand.Table),
                new("Odstrani oblikovanje", VisualEditorCommand.ClearFormatting),
                new("Predogled / vir", VisualEditorCommand.MarkdownPreview),
            ]),
        ];

        private static readonly (int Key, VisualEditorCommand Command)[] EditorShortcuts =
        [
            (0x120061, VisualEditorCommand.SelectAll), (0x120078, VisualEditorCommand.Cut),
            (3, VisualEditorCommand.Copy), (0x120076, VisualEditorCommand.Paste),
            (0x12007a, VisualEditorCommand.Undo), (0x120079, VisualEditorCommand.Redo),
            (0x12017a, VisualEditorCommand.Redo), (0x120066, VisualEditorCommand.Find),
            (0x120068, VisualEditorCommand.Replace), (0x13003d, VisualEditorCommand.FindNext),
            (0x13013d, VisualEditorCommand.FindPrevious), (0x120067, VisualEditorCommand.GoTo),
            (0x12003d, VisualEditorCommand.ZoomIn), (0x12013d, VisualEditorCommand.ZoomIn),
            (0x12002b, VisualEditorCommand.ZoomIn), (0x12012b, VisualEditorCommand.ZoomIn),
            (0x12002d, VisualEditorCommand.ZoomOut), (0x120030, VisualEditorCommand.ZoomReset),
            (0x13003f, VisualEditorCommand.InsertDate), (0x12006e, VisualEditorCommand.NewTab),
            (0x12016e, VisualEditorCommand.NewWindow),
            (0x120074, VisualEditorCommand.NewTab), (0x12006f, VisualEditorCommand.Open),
            (0x120073, VisualEditorCommand.Save), (0x120173, VisualEditorCommand.SaveAs),
            (0x120077, VisualEditorCommand.CloseTab), (0x13023e, VisualEditorCommand.CloseTab),
            (0x120062, VisualEditorCommand.Bold),
            (0x120069, VisualEditorCommand.Italic), (0x12006b, VisualEditorCommand.Link),
            (0x130041, VisualEditorCommand.Spelling), (0x130241, VisualEditorCommand.AcceptSpelling),
        ];

        private static Bounds EditorMenuRow(int index) =>
            new(EditorMenuX + 8, EditorMenuFirstRow + index * EditorMenuRowHeight, EditorMenuWidth - 16, EditorMenuRowHeight);

        private static string EditorCommandIcon(VisualEditorCommand command) => command switch
        {
            VisualEditorCommand.FileMenu => "file-menu",
            VisualEditorCommand.EditMenu => "edit-menu",
            VisualEditorCommand.ViewMenu => "view-menu",
            VisualEditorCommand.MarkdownMenu => "markdown-menu",
            VisualEditorCommand.NewTab => "new-tab",
            VisualEditorCommand.Open => "open",
            VisualEditorCommand.RecentMenu => "recent",
            VisualEditorCommand.Save => "save",
            VisualEditorCommand.SaveAs => "save-as",
            VisualEditorCommand.CloseTab => "close-tab",
            VisualEditorCommand.Exit => "close-window",
            VisualEditorCommand.NewWindow => "new-window",
            VisualEditorCommand.Undo => "undo",
            VisualEditorCommand.Redo => "redo",
            VisualEditorCommand.Cut => "cut",
            VisualEditorCommand.Copy => "copy",
            VisualEditorCommand.Paste => "paste",
            VisualEditorCommand.DeleteSelection => "delete",
            VisualEditorCommand.SelectAll => "select-all",
            VisualEditorCommand.Find => "find",
            VisualEditorCommand.FindNext => "find-next",
            VisualEditorCommand.FindPrevious => "find-previous",
            VisualEditorCommand.Replace => "replace",
            VisualEditorCommand.GoTo => "go-to",
            VisualEditorCommand.InsertDate => "insert-date",
            VisualEditorCommand.Spelling => "spelling",
            VisualEditorCommand.AcceptSpelling => "accept-spelling",
            VisualEditorCommand.WordWrap => "wrap",
            VisualEditorCommand.ZoomIn => "zoom-in",
            VisualEditorCommand.ZoomOut => "zoom-out",
            VisualEditorCommand.ZoomReset => "zoom-reset",
            VisualEditorCommand.MarkdownPreview => "preview",
            VisualEditorCommand.Heading => "heading",
            VisualEditorCommand.Bullets => "bullets",
            VisualEditorCommand.NumberedList => "numbered-list",
            VisualEditorCommand.IndentList => "indent",
            VisualEditorCommand.Bold => "bold",
            VisualEditorCommand.Italic => "italic",
            VisualEditorCommand.Strikethrough => "strikethrough",
            VisualEditorCommand.Link => "link",
            VisualEditorCommand.Image => "image",
            VisualEditorCommand.Table => "table",
            VisualEditorCommand.ClearFormatting => "clear-formatting",
            _ => throw new NativeCompilationException($"No icon is defined for the editor command '{command}'."),
        };

        private void DrawEditorIcon(string name, Bounds bounds)
        {
            if (!editorIcons.TryGetValue(name, out WidgetImage? icon))
            {
                string path = EditorIconDirectory + name + ".png";
                if (!EditorIconResourceNames.Value.TryGetValue(path, out string? resource))
                    throw new NativeCompilationException($"Missing ArcticC editor icon '{name}'.");
                using Stream source = typeof(FreestandingVisualLayout).Assembly.GetManifestResourceStream(resource)
                    ?? throw new NativeCompilationException($"Could not open ArcticC editor icon '{name}'.");
                var png = new byte[checked((int)source.Length)];
                source.ReadExactly(png);
                icon = FitWidgetImage(BootPng.Decode(path, png, maximumDimension: 64), EditorIconSize, EditorIconSize);
                editorIcons.Add(name, icon);
            }
            DrawWidgetImage(icon, bounds.X + EditorIconInset, bounds.Y, EditorIconSize, bounds.Height);
        }

        private static IEnumerable<EditorMenu> MenusFor(ApplicationView view) => EditorMenus.Select(menu =>
            menu.Command == VisualEditorCommand.FileMenu && view.EditorWindowCount > 1
                ? menu with { Items = [.. menu.Items, new("Novo okno", VisualEditorCommand.NewWindow, "Ctrl+Shift+N")] }
                : menu);

        private void EmitEditorMenuData(ApplicationView view)
        {
            Line(".balign 4");
            Line($"{view.EditorMenuLabel}:");
            Line("    .long 0");
            Line($"{view.EditorMenuSelectionLabel}:");
            Line("    .long 0");
            Line($"{view.EditorRecentErrorLabel}:");
            Line("    .long 0");
            EmitText(Label(view, "recent_opened_text"), RecentOpenedMessage);
            EmitEditorWindowData(view);
        }

        private void DrawEditorOverlays(ApplicationView view)
        {
            if (!view.HasEditorCommands)
                return;
            string done = Label(view, "draw_overlay_done");
            string menus = Label(view, "draw_overlay_menus");
            Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
            Format($"    jne {done}");
            SetOrigin(null, null);
            Format($"    cmpl $0, {Address("boot_gui_notepad_dialog_active")}");
            Format($"    je {menus}");
            Line("    call boot_gui_notepad_dialog_draw");
            Format($"    jmp {done}");

            Line($"{menus}:");
            SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            DrawRecentDocuments(view, done);
            foreach (EditorMenu menu in MenusFor(view))
            {
                string next = Label(view, $"draw_menu_next_{(int)menu.Command}");
                Format($"    cmpl ${(int)menu.Command}, {Address(view.EditorMenuLabel)}");
                Format($"    jne {next}");
                int height = EditorMenuFirstRow - EditorMenuY + menu.Items.Length * EditorMenuRowHeight + 8;
                DrawRoundedRectangle(EditorMenuX, EditorMenuY, EditorMenuWidth, height, EditorPanelBorder, radius: 8);
                DrawRoundedRectangle(EditorMenuX + 1, EditorMenuY + 1, EditorMenuWidth - 2, height - 2, EditorPanel, radius: 7);
                Bounds header = new(EditorMenuX + 8, EditorMenuY, EditorMenuWidth - 16, EditorMenuFirstRow - EditorMenuY);
                DrawEditorIcon(EditorCommandIcon(menu.Command), header);
                DrawText(menu.Title, EditorMenuY + 13, EditorInk, 2,
                    FormattableString.Invariant($"${header.X + EditorIconLabelOffset}"));
                for (int index = 0; index < menu.Items.Length; index++)
                {
                    Bounds bounds = EditorMenuRow(index);
                    string unselected = Label(view, $"draw_menu_row_{(int)menu.Command}_{index}");
                    Format($"    cmpl ${index}, {Address(view.EditorMenuSelectionLabel)}");
                    Format($"    jne {unselected}");
                    DrawRoundedRectangle(bounds.X, bounds.Y + 1, bounds.Width, bounds.Height - 2, EditorHighlight, radius: 4);
                    Line($"{unselected}:");
                    EditorMenuItem item = menu.Items[index];
                    DrawEditorIcon(EditorCommandIcon(item.Command), bounds);
                    DrawText(item.Title, bounds.Y + 7, EditorInk, 2,
                        FormattableString.Invariant($"${bounds.X + EditorIconLabelOffset}"));
                    if (item.Shortcut is not null)
                        DrawText(item.Shortcut, bounds.Y + 11, EditorInk, 1, FormattableString.Invariant($"${bounds.X + bounds.Width - 103}"));
                }
                Format($"    jmp {done}");
                Line($"{next}:");
            }
            Line($"{done}:");
            SetOrigin(null, null);
        }

        private void EmitEditorOverlayHitTests()
        {
            foreach (ApplicationView view in applicationViews.Where(candidate => candidate.HasEditorCommands))
            {
                string next = Label(view, "press_overlay_next");
                string menuTest = Label(view, "press_overlay_menus");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Format($"    cmpl $0, {Address("boot_gui_notepad_dialog_active")}");
                Format($"    je {menuTest}");
                Line("    pushl %eax");
                Line("    pushl %edx");
                FocusEditorDocument(view);
                Line("    popl %edx");
                Line("    popl %eax");
                Line("    call boot_gui_notepad_dialog_click");
                Format($"    call {view.EditorFinishLabel}");
                Line("    jmp boot_view_press_complete");

                Line($"{menuTest}:");
                EmitRecentDocumentHitTests(view);
                foreach (EditorMenu menu in MenusFor(view))
                {
                    string nextMenu = Label(view, $"press_next_menu_{(int)menu.Command}");
                    Format($"    cmpl ${(int)menu.Command}, {Address(view.EditorMenuLabel)}");
                    Format($"    jne {nextMenu}");
                    for (int index = 0; index < menu.Items.Length; index++)
                    {
                        string nextItem = Label(view, $"press_menu_row_{(int)menu.Command}_{index}");
                        EmitHitTest(EditorMenuRow(index), nextItem);
                        RunEditorCommand(view, menu.Items[index].Command, "boot_view_press_complete");
                        Line($"{nextItem}:");
                    }
                    CloseEditorMenu(view, "boot_view_press_complete");
                    Line($"{nextMenu}:");
                }
                Line($"{next}:");
            }
        }

        private void EmitEditorOverlayKeys()
        {
            foreach (ApplicationView view in applicationViews.Where(candidate => candidate.HasEditorCommands))
            {
                string next = Label(view, "keys_overlay_next");
                string menuTest = Label(view, "keys_overlay_menus");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Format($"    cmpl $0, {Address("boot_gui_notepad_dialog_active")}");
                Format($"    je {menuTest}");
                Line("    pushl %edx");
                FocusEditorDocument(view);
                Line("    popl %eax");
                Line("    call boot_gui_notepad_dialog_key");
                Format($"    call {view.EditorFinishLabel}");
                Line("    jmp boot_view_key_complete");

                Line($"{menuTest}:");
                EmitRecentDocumentKeys(view);
                foreach (EditorMenu menu in MenusFor(view))
                {
                    string nextMenu = Label(view, $"keys_next_menu_{(int)menu.Command}");
                    string up = Label(view, $"keys_up_{(int)menu.Command}");
                    string down = Label(view, $"keys_down_{(int)menu.Command}");
                    string select = Label(view, $"keys_select_{(int)menu.Command}");
                    string update = Label(view, $"keys_update_{(int)menu.Command}");
                    string close = Label(view, $"keys_close_{(int)menu.Command}");
                    Format($"    cmpl ${(int)menu.Command}, {Address(view.EditorMenuLabel)}");
                    Format($"    jne {nextMenu}");
                    Line("    cmpl $27, %edx");
                    Format($"    je {close}");
                    Line("    cmpl $0x110048, %edx");
                    Format($"    je {up}");
                    Line("    cmpl $0x110050, %edx");
                    Format($"    je {down}");
                    Line("    cmpl $10, %edx");
                    Format($"    je {select}");
                    Line("    cmpl $13, %edx");
                    Format($"    jne boot_view_key_complete");
                    Line($"{select}:");
                    for (int index = 0; index < menu.Items.Length; index++)
                    {
                        string nextItem = Label(view, $"keys_menu_row_{(int)menu.Command}_{index}");
                        Format($"    cmpl ${index}, {Address(view.EditorMenuSelectionLabel)}");
                        Format($"    jne {nextItem}");
                        RunEditorCommand(view, menu.Items[index].Command, "boot_view_key_complete");
                        Line($"{nextItem}:");
                    }
                    Line($"{close}:");
                    CloseEditorMenu(view, "boot_view_key_complete");
                    Line($"{up}:");
                    Format($"    decl {Address(view.EditorMenuSelectionLabel)}");
                    Format($"    jns {update}");
                    Format($"    movl ${menu.Items.Length - 1}, {Address(view.EditorMenuSelectionLabel)}");
                    Format($"    jmp {update}");
                    Line($"{down}:");
                    Format($"    incl {Address(view.EditorMenuSelectionLabel)}");
                    Format($"    cmpl ${menu.Items.Length}, {Address(view.EditorMenuSelectionLabel)}");
                    Format($"    jb {update}");
                    Format($"    movl $0, {Address(view.EditorMenuSelectionLabel)}");
                    Line($"{update}:");
                    Line("    call boot_view_redraw_scene");
                    Line("    jmp boot_view_key_complete");
                    Line($"{nextMenu}:");
                }
                Line($"{next}:");
            }
        }

        private void EmitEditorShortcuts(ApplicationView view)
        {
            if (!view.HasEditorCommands)
                return;
            foreach ((int key, VisualEditorCommand command) in EditorShortcuts)
            {
                if (command == VisualEditorCommand.NewWindow && view.EditorWindowCount == 1)
                    continue;
                string next = Label(view, $"shortcut_next_{key}");
                Format($"    cmpl ${key}, %edx");
                Format($"    jne {next}");
                RunEditorCommand(view, command, "boot_view_key_complete");
                Line($"{next}:");
            }
        }

        private void RunEditorCommand(ApplicationView view, VisualEditorCommand command, string completion)
        {
            Format($"    movl ${(int)command}, %eax");
            Format($"    call {view.EditorDispatchLabel}");
            Format($"    jmp {completion}");
        }

        private void CloseEditorMenu(ApplicationView view, string completion)
        {
            Format($"    movl $0, {Address(view.EditorMenuLabel)}");
            Line("    call boot_view_redraw_scene");
            Format($"    jmp {completion}");
        }

        private void ResetActiveEditorOverlays()
        {
            foreach (ApplicationView view in applicationViews.Where(candidate => candidate.HasEditorCommands))
            {
                string next = Label(view, "reset_overlay_next");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Format($"    movl $0, {Address(view.EditorMenuLabel)}");
                Format($"    movl $0, {Address("boot_gui_notepad_dialog_active")}");
                Line($"{next}:");
            }
        }

        private void FocusEditorDocument(ApplicationView view) =>
            Format($"    call {TabControlLabel(view, 0, "managed_focus_document")}");

        private void DrawEditorStatus(ApplicationView view, Widget widget, Caption caption, int x, int y)
        {
            view.EditorStatusBounds = new Bounds(x, y, widget.Width, widget.Scale * CellHeight);
            string feedback = Label(view, "status_feedback");
            string done = Label(view, "status_done");
            Format($"    cmpl $0, {Address("boot_gui_edit_result")}");
            Format($"    jne {feedback}");
            int columns = TextColumns(Math.Max(0, widget.Width - 8), widget.Scale, widget.LetterSpacing);
            Format($"    movl ${columns}, %eax");
            Line("    call boot_gui_notepad_status");
            Push(widget.LetterSpacing, widget.Scale, widget.Foreground);
            Line("    pushl %eax");
            Push(y, x + 8);
            Line("    call boot_gui_text_spaced");
            Line("    addl $24, %esp");
            Format($"    jmp {done}");
            Line($"{feedback}:");
            DrawCaption(widget with { Design = null }, caption, x, y);
            Line($"{done}:");
        }

        private void EmitEditorDocumentRedraw(ApplicationView view, FieldPlacement field)
        {
            if (view.EditorStatusBounds is not { } status)
            {
                Format($"    call {view.RedrawFieldLabel}");
                return;
            }
            Bounds document = field.Bounds;
            int left = Math.Min(document.X, status.X);
            int top = Math.Min(document.Y, status.Y);
            int right = Math.Max(document.X + document.Width, status.X + status.Width);
            int bottom = Math.Max(document.Y + document.Height, status.Y + status.Height);
            EmitRegionUpdate(new Bounds(left, top, right - left, bottom - top), anchor: view.Anchor);
        }

        private void EmitEditorCommandDispatch(ApplicationView view)
        {
            ButtonTarget open = view.Buttons.FirstOrDefault(button => button.FileDialog == VisualFileDialog.Open && button.Handler is not null)
                ?? throw new NativeCompilationException($"{view.Screen.Route}: EditorCommand requires an Open file dialog with a Click handler.");
            ButtonTarget saveAs = view.Buttons.FirstOrDefault(button => button.FileDialog == VisualFileDialog.SaveAs)
                ?? throw new NativeCompilationException($"{view.Screen.Route}: EditorCommand requires a SaveAs file dialog.");
            if (view.InputField?.Field.Multiline != true)
                throw new NativeCompilationException($"{view.Screen.Route}: EditorCommand requires a multiline TextBox.");

            string openMenu = Label(view, "dispatch_menu");
            string skipDirty = Label(view, "finish_no_edit");
            Line($"{view.EditorDispatchLabel}:");
            Format($"    cmpl ${(int)VisualEditorCommand.FileMenu}, %eax");
            Format($"    jae {openMenu}");
            Format($"    movl $0, {Address(view.EditorMenuLabel)}");

            EmitFileCommand(VisualEditorCommand.NewTab, () => Format($"    call {view.ManagedNewLabel}"));
            EmitFileCommand(VisualEditorCommand.Open, () => EmitCallFileDialog(view, open));
            EmitFileCommand(VisualEditorCommand.Save, () => Format($"    call {view.ManagedSaveCurrentLabel}"));
            EmitFileCommand(VisualEditorCommand.SaveAs, () => EmitCallFileDialog(view, saveAs));
            EmitFileCommand(VisualEditorCommand.CloseTab, () =>
            {
                Format($"    movl {Address(view.TabIndexLabel)}, %eax");
                Format($"    call {view.ManagedRequestCloseLabel}");
            });
            EmitFileCommand(VisualEditorCommand.Exit, () => Line("    call boot_application_close"), repaint: false);
            if (view.EditorWindowCount > 1)
                EmitFileCommand(VisualEditorCommand.NewWindow, () => Format($"    call {view.EditorNewWindowLabel}"), repaint: false);

            Line("    pushl %eax");
            FocusEditorDocument(view);
            Line("    popl %eax");
            string runCommand = Label(view, "dispatch_builtin");
            Format($"    cmpl ${(int)VisualEditorCommand.Spelling}, %eax");
            Format($"    jne {runCommand}");
            Line("    pushl %eax");
            EmitClearDocumentFeedback(view);
            Line("    popl %eax");
            Line($"{runCommand}:");
            Line("    call boot_gui_notepad_command");
            Format($"    jmp {view.EditorFinishLabel}");

            Line($"{openMenu}:");
            Format($"    movl %eax, {Address(view.EditorMenuLabel)}");
            Format($"    movl $0, {Address(view.EditorMenuSelectionLabel)}");
            string repaintMenu = Label(view, "repaint_menu");
            Format($"    cmpl ${(int)VisualEditorCommand.RecentMenu}, %eax");
            Format($"    jne {repaintMenu}");
            Format($"    movl $0, {Address(view.EditorRecentErrorLabel)}");
            Line("    call boot_gui_notepad_recent_refresh");
            Line($"{repaintMenu}:");
            Line("    jmp boot_view_redraw_scene");

            Line($"{view.EditorFinishLabel}:");
            Line("    testl %eax, %eax");
            Format($"    jz {skipDirty}");
            Format($"    call {view.ManagedMarkDirtyLabel}");
            EmitClearDocumentFeedback(view);
            Line($"{skipDirty}:");
            Line("    jmp boot_view_redraw_scene");
            EmitRecentDocumentOpen(view, open);
            if (view.EditorWindowCount > 1)
                EmitEditorNewWindowAction(view);

            void EmitFileCommand(VisualEditorCommand command, Action action, bool repaint = true)
            {
                string next = Label(view, $"dispatch_next_{(int)command}");
                Format($"    cmpl ${(int)command}, %eax");
                Format($"    jne {next}");
                action();
                Line(repaint ? "    jmp boot_view_redraw_scene" : "    ret");
                Line($"{next}:");
            }
        }

        private static string Label(ApplicationView view, string suffix) =>
            FormattableString.Invariant($"boot_application_editor_{view.Id}_{suffix}");

        private sealed record EditorMenu(VisualEditorCommand Command, string Title, EditorMenuItem[] Items);
        private sealed record EditorMenuItem(string Title, VisualEditorCommand Command, string? Shortcut = null);
    }
}
