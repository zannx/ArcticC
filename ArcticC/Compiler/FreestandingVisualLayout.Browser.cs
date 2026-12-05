using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int BrowserInset = 12;
    private const int BrowserToolbarHeight = 42;
    private const int BrowserRowHeight = 24;
    private const int BrowserTextScale = 2;

    private sealed partial class LayoutMeasure
    {
        private Widget MeasureBrowserPage(VisualDesignNode node, int availableWidth, int foreground, int background)
        {
            int width = node.Width ?? availableWidth;
            int height = node.Height ?? 398;
            if (width < 420 || width > availableWidth || height < 144)
                throw Error("BrowserPage requires at least 420 pixels of width and 144 pixels of height.");
            return new Widget(width, height, 0, background, null, foreground, BrowserTextScale, null, [], null,
                node.Role, Design: node, CornerRadius: node.CornerRadius);
        }
    }

    private sealed partial class AssemblyOutput
    {
        private static Bounds BrowserBack(Bounds pane) => new(pane.X + BrowserInset, pane.Y + 6, 90, 29);
        private static Bounds BrowserGo(Bounds pane) => new(pane.X + BrowserInset + 98, pane.Y + 6, 72, 29);
        private static Bounds BrowserUp(Bounds pane) => new(pane.X + pane.Width - BrowserInset - 128, pane.Y + 6, 60, 29);
        private static Bounds BrowserDown(Bounds pane) => new(pane.X + pane.Width - BrowserInset - 60, pane.Y + 6, 60, 29);
        private static int BrowserRows(Bounds pane) => (pane.Height - BrowserToolbarHeight - BrowserInset) / BrowserRowHeight;
        private static Bounds BrowserRow(Bounds pane, int index) =>
            new(pane.X + BrowserInset, pane.Y + BrowserToolbarHeight + index * BrowserRowHeight,
                pane.Width - 2 * BrowserInset, BrowserRowHeight);
        private static string BrowserLabel(ApplicationView view, string action) => view.TestNextLabel + "_browser_" + action;

        private void DrawBrowserPage(Widget widget, int x, int y)
        {
            if (drawingApplication is not { IsForm: true, BrowserPageBounds: null, InputField.Field.Multiline: false,
                    InputField.Field.Password: false } view || !hasTerminal ||
                applicationViews.Any(other => other.BrowserPageBounds is not null))
                throw new NativeCompilationException("Place one BrowserPage widget after a single-line TextBox in a desktop Form in a project with a Terminal layout.");

            var pane = new Bounds(x, y, widget.Width, widget.Height);
            view.BrowserPageBounds = pane;
            Bounds row = BrowserRow(pane, 0);
            int spacing = DefaultLetterSpacing(BrowserTextScale);
            int columns = TextColumns(row.Width - 12, BrowserTextScale, spacing);
            int rows = BrowserRows(pane);
            int statusX = BrowserGo(pane).X + BrowserGo(pane).Width + BrowserInset;
            int statusWidth = BrowserUp(pane).X - statusX - BrowserInset;
            string label = view.DrawNextLabel + "_browser";
            string statusDone = label + "_status_done";
            string rowsDone = label + "_rows_done";

            Line("    call boot_browser_background");
            Line("    cmpl $-1, %eax");
            Format($"    movl ${widget.Background!.Value}, %ecx");
            Line("    cmove %ecx, %eax");
            DrawRoundedRectangle(x, y, pane.Width, pane.Height, "%eax", widget.CornerRadius);
            DrawRoundedRectangle(x, y, pane.Width, BrowserToolbarHeight - 3, 0xDDE8EF, widget.CornerRadius);
            BrowserButton(BrowserBack(pane), "Nazaj", 0x2E4C60);
            BrowserButton(BrowserGo(pane), "Odpri", 0x196254);
            BrowserButton(BrowserUp(pane), "Gor", 0x2E4C60);
            BrowserButton(BrowserDown(pane), "Dol", 0x2E4C60);
            Line("    call boot_browser_status");
            Line("    testl %eax, %eax");
            Format($"    jz {statusDone}");
            DrawBrowserString(statusX, y + 13, TextColumns(statusWidth, BrowserTextScale, spacing), spacing, widget.Foreground);
            Line($"{statusDone}:");

            Push(rows, columns);
            Line("    call boot_browser_view");
            Line("    addl $8, %esp");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            for (int index = 0; index < rows; index++)
            {
                row = BrowserRow(pane, index);
                string paint = label + "_paint_" + index;
                string backgroundDone = label + "_background_done_" + index;
                string textDone = label + "_text_done_" + index;
                Push(index);
                Line("    call boot_browser_line");
                Line("    addl $4, %esp");
                Line("    testl %eax, %eax");
                Format($"    jz {rowsDone}");
                Line("    movl %eax, %ebx");
                Push(index);
                Line("    call boot_browser_line_style");
                Line("    addl $4, %esp");
                Line("    movl %eax, %esi");
                Push(index);
                Line("    call boot_browser_line_paint");
                Line("    addl $4, %esp");
                Line("    movl %eax, %edi");
                Line("    movl (%edi), %eax");
                Line("    cmpl $-1, %eax");
                Format($"    jne {paint}");
                Line("    cmpl $2, %esi");
                Format($"    jb {backgroundDone}");
                Line("    movl $0xEBF4FB, %eax");
                Line($"{paint}:");
                DrawRoundedRectangle(row.X, row.Y + 1, row.Width, row.Height - 2, "%eax", 4);
                Line($"{backgroundDone}:");

                Format($"    movl ${widget.Foreground}, %eax");
                Line("    movl $0x0C5E52, %edx");
                Line("    cmpl $1, %esi");
                Line("    cmove %edx, %eax");
                Line("    movl $0x19588A, %edx");
                Line("    cmpl $2, %esi");
                Line("    cmovae %edx, %eax");
                Line("    movl 4(%edi), %esi");
                Line("    cmpl $-1, %esi");
                Line("    cmove %eax, %esi");
                DrawRowText(0);
                Line("    cmpl $0, 12(%edi)");
                Format($"    je {textDone}");
                DrawRowText(1);
                Line($"{textDone}:");

                void DrawRowText(int boldOffset)
                {
                    Format($"    imull ${TextAdvance(BrowserTextScale, spacing)}, 8(%edi), %ecx");
                    Format($"    addl ${row.X + 6 + boldOffset}, %ecx");
                    Line("    movl %esi, %edx");
                    Line("    movl %ebx, %eax");
                    DrawBrowserString("%ecx", row.Y + (row.Height - BrowserTextScale * CellHeight) / 2, columns, spacing);
                }
            }
            Line($"{rowsDone}:");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");

            void BrowserButton(Bounds bounds, string caption, int color)
            {
                DrawRoundedRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, color, 5);
                DrawText(caption, bounds.Y + (bounds.Height - BrowserTextScale * CellHeight) / 2,
                    0xF5FAFC, BrowserTextScale, FormattableString.Invariant($"${bounds.X + 10}"), spacing);
            }
        }

        private void DrawBrowserString(int x, int y, int columns, int spacing, int color) =>
            DrawBrowserString(FormattableString.Invariant($"${x}"), y, columns, spacing, color);

        private void DrawBrowserString(string x, int y, int columns, int spacing, int? color = null)
        {
            Push(columns, spacing, BrowserTextScale);
            if (color is int value)
                Push(value);
            else
                Line("    pushl %edx");
            Line("    pushl %eax");
            Push(y);
            Format($"    pushl {x}");
            Line("    call boot_gui_text_columns");
            Line("    addl $28, %esp");
        }

        private void EmitBrowserInput(ApplicationView view)
        {
            if (view.BrowserPageBounds is not { } pane)
                return;

            Button(BrowserBack(pane), "back", () =>
            {
                Line("    call boot_browser_back");
                Format($"    call {BrowserLabel(view, "navigation_result")}");
            });
            Button(BrowserGo(pane), "go", () => Format($"    call {BrowserLabel(view, "open")}"));
            Button(BrowserUp(pane), "up", () => Scroll(-3));
            Button(BrowserDown(pane), "down", () => Scroll(3));
            for (int index = 0; index < BrowserRows(pane); index++)
            {
                int clicked = index;
                Button(BrowserRow(pane, index), "row_" + index, () =>
                {
                    Push(clicked);
                    Line("    call boot_browser_line_style");
                    Line("    addl $4, %esp");
                    Line("    cmpl $2, %eax");
                    Line("    jb boot_view_press_complete");
                    Push(clicked);
                    Line("    call boot_browser_follow");
                    Line("    addl $4, %esp");
                    Format($"    call {BrowserLabel(view, "navigation_result")}");
                });
            }

            void Button(Bounds bounds, string name, Action activate)
            {
                string miss = BrowserLabel(view, "miss_" + name);
                EmitHitTest(bounds, miss, view.Anchor);
                activate();
                Line("    call boot_view_move_cursor");
                Line("    jmp boot_view_press_complete");
                Line($"{miss}:");
            }

            void Scroll(int delta)
            {
                Push(delta);
                Line("    call boot_browser_scroll");
                Line("    addl $4, %esp");
                Format($"    call {BrowserLabel(view, "redraw")}");
            }
        }

        private void EmitBrowserKeys(ApplicationView view)
        {
            if (view.BrowserPageBounds is null)
                return;

            string other = BrowserLabel(view, "other_key");
            Line("    cmpl $13, %edx");
            Format($"    jne {other}");
            Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
            Format($"    je {other}");
            Format($"    call {BrowserLabel(view, "open")}");
            Line("    call boot_view_move_cursor");
            Line("    jmp boot_view_key_complete");
            Line($"{other}:");
        }

        private void EmitBrowserControlReport(ApplicationView view)
        {
            if (view.BrowserPageBounds is not { } pane || view.InputField is not { } field)
                return;

            string done = BrowserLabel(view, "controls_reported");
            Line("    call boot_terminal_reference_qemu");
            Line("    testl %eax, %eax");
            Format($"    jz {done}");
            Serial(BrowserLabel(view, "control_report"), BrowserControlsMessage(pane, field.Bounds));
            Line($"{done}:");
        }

        private static string BrowserControlsMessage(Bounds pane, Bounds field)
        {
            Bounds back = BrowserBack(pane);
            Bounds row = BrowserRow(pane, 0);
            return FormattableString.Invariant($"Browser controls: {field.X + 35} {field.Y + field.Height / 2} {back.X + back.Width / 2} {back.Y + back.Height / 2} {row.X + 12} {row.Y + row.Height / 2} {BrowserRowHeight}\r\n");
        }

        private void EmitBrowserActions(ApplicationView view)
        {
            if (view.BrowserPageBounds is not { } pane || view.InputField is not { } field)
                return;

            string changed = BrowserLabel(view, "navigation_result");
            string redraw = BrowserLabel(view, "redraw");
            string noCommit = BrowserLabel(view, "no_commit");
            string controls = BrowserLabel(view, "control_report");
            string address = BrowserLabel(view, "address_report");
            string newline = BrowserLabel(view, "report_end");
            Format($"{BrowserLabel(view, "open")}:");
            Format($"    movl ${Address("boot_gui_edit_input")}, %eax");
            Line("    pushl (%eax)");
            Line("    addl $4, %eax");
            Line("    pushl %eax");
            Line("    call boot_browser_open");
            Line("    addl $8, %esp");
            Line($"{changed}:");
            Line("    testl %eax, %eax");
            Format($"    jz {noCommit}");
            Line("    call boot_browser_url_text");
            Line("    testl %eax, %eax");
            Format($"    jz {noCommit}");
            Line("    xorl %edx, %edx");
            Line("    call boot_gui_edit_load_document");
            Line("    call boot_terminal_reference_qemu");
            Line("    testl %eax, %eax");
            Format($"    jz {noCommit}");
            Serial(address, "Browser address: ");
            Format($"    movl {Address("boot_gui_edit_input")}, %ecx");
            Format($"    movl $({Address("boot_gui_edit_input")} + 4), %esi");
            Line("    call boot_write_bytes");
            Serial(newline, "\r\n");
            Line($"{noCommit}:");
            Format($"    call {view.RedrawFieldLabel}");
            Line($"{redraw}:");
            EmitRegionUpdate(pane, anchor: view.Anchor);
            Line("    ret");

            EmitText(controls, BrowserControlsMessage(pane, field.Bounds));
            EmitText(address, "Browser address: ");
            EmitText(newline, "\r\n");
        }
    }
}
