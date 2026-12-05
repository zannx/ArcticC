using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int CalendarPadding = 16;
    private const int CalendarColumns = 7;
    private const int CalendarRows = 6;
    private const int CalendarCellInset = 2;
    private const string CalendarOpenedMessage = "GUI calendar opened\n";
    private const string CalendarClosedMessage = "GUI calendar closed\n";

    private static readonly string[] CalendarMonths =
        ["Januar", "Februar", "Marec", "April", "Maj", "Junij", "Julij", "Avgust", "September", "Oktober", "November", "December"];
    private static readonly string[] CalendarWeekdays = ["Po", "To", "Sr", "Če", "Pe", "So", "Ne"];

    private static int CalendarArrowWidth(int scale) => Math.Max(32, CellWidth * scale + 8);
    private static int CalendarHeadingHeight(int scale) => Math.Max(30, CellHeight * scale + 8);
    private static int CalendarWeekdayHeight(int scale) => CellHeight * scale + 8;

    private sealed record CalendarStyle(int Width, int Height, int Scale, int Background, int Foreground, int Accent, int LetterSpacing);

    private sealed record CalendarPlacement(Bounds Bounds, CalendarStyle Style)
    {
        internal int HeaderY => Bounds.Y + CalendarPadding;
        internal int WeekdayY => HeaderY + CalendarHeadingHeight(Style.Scale);
        internal int GridY => WeekdayY + CalendarWeekdayHeight(Style.Scale);
        internal int DayWidth => (Bounds.Width - 2 * CalendarPadding) / CalendarColumns;
        internal int DayHeight => (Bounds.Y + Bounds.Height - CalendarPadding - GridY) / CalendarRows;
        internal int GridX => Bounds.X + (Bounds.Width - DayWidth * CalendarColumns) / 2;
        internal Bounds Previous => new(Bounds.X + CalendarPadding, HeaderY, CalendarArrowWidth(Style.Scale), CalendarHeadingHeight(Style.Scale));
        internal Bounds Next => Previous with { X = Bounds.X + Bounds.Width - CalendarPadding - CalendarArrowWidth(Style.Scale) };
    }

    private sealed partial class LayoutMeasure
    {
        private CalendarStyle MeasureCalendar(VisualDesignNode? node, int? inheritedSpacing)
        {
            int scale = Math.Max(1, ((node?.FontSize ?? 16) + 4) / CellHeight);
            int spacing = node?.LetterSpacing ?? inheritedSpacing ?? DefaultLetterSpacing(scale);
            int titleColumns = CalendarMonths.Max(month => month.Length) + 5;
            int dayCellWidth = TextWidth(2, scale, spacing) + 2 * CalendarCellInset;
            int titleWidth = TextWidth(titleColumns, scale, spacing) + 2 * (CalendarArrowWidth(scale) + 4);
            int minimumWidth = 2 * CalendarPadding + Math.Max(CalendarColumns * dayCellWidth, titleWidth);
            int minimumHeight = 2 * CalendarPadding + CalendarHeadingHeight(scale) + CalendarWeekdayHeight(scale) +
                CalendarRows * (CellHeight * scale + 2 * CalendarCellInset);
            int width = node?.Width ?? Math.Max(324, minimumWidth);
            int height = node?.Height ?? Math.Max(260, minimumHeight);
            if (width < minimumWidth || height < minimumHeight || width > ScreenWidth - 2 * DesktopMargin)
                throw Error("The Calendar must fit the screen and have room for its heading and days.");

            return new CalendarStyle(width, height, scale, ParseColor(node?.Background) ?? 0x172C42,
                ParseColor(node?.Foreground) ?? 0xE3EEF6, ParseColor(node?.Accent) ?? 0x279488, spacing);
        }
    }

    private sealed partial class AssemblyOutput
    {
        private void EmitCalendarHitTests(ClockPlacement clock)
        {
            CalendarPlacement calendar = clock.Calendar;
            EmitHitTest(clock.Bounds, "boot_calendar_test_popup", ScreenAnchor.BottomRight);
            Line("    jmp boot_calendar_toggle");
            Line("boot_calendar_test_popup:");
            Format($"    cmpl $0, {Address("boot_calendar_open")}");
            Line("    je boot_calendar_after_hit_tests");
            EmitHitTest(calendar.Bounds, "boot_calendar_click_outside", ScreenAnchor.BottomRight);
            EmitHitTest(calendar.Previous, "boot_calendar_test_next", ScreenAnchor.BottomRight);
            Line("    jmp boot_calendar_previous_month");
            Line("boot_calendar_test_next:");
            EmitHitTest(calendar.Next, "boot_view_press_complete", ScreenAnchor.BottomRight);
            Line("    jmp boot_calendar_next_month");
            Line("boot_calendar_click_outside:");
            Line("    pushl %eax");
            Line("    pushl %edx");
            Line("    call boot_calendar_hide");
            Line("    popl %edx");
            Line("    popl %eax");
            Line("boot_calendar_after_hit_tests:");
        }

        private void EmitCalendarKeyHandling()
        {
            Format($"    cmpl $0, {Address("boot_calendar_open")}");
            Line("    je boot_calendar_after_keys");
            Line("    cmpl $27, %edx");
            Line("    jne boot_view_key_complete");
            Line("    call boot_calendar_hide");
            Line("    jmp boot_view_key_complete");
            Line("boot_calendar_after_keys:");
        }

        private void EmitCalendar(CalendarPlacement calendar)
        {
            EmitCalendarActions(calendar.Bounds);
            EmitCalendarDateSync();
            EmitCalendarPainter(calendar);
        }

        private void EmitCalendarActions(Bounds bounds)
        {
            Line("boot_calendar_toggle:");
            Format($"    cmpl $0, {Address("boot_calendar_open")}");
            Line("    je boot_calendar_show");
            Line("    call boot_calendar_hide");
            Line("    jmp boot_view_press_complete");

            Line("boot_calendar_show:");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    je boot_calendar_start");
            Line("    call boot_shell_hide_menu");
            Line("boot_calendar_start:");
            Format($"    movl $1, {Address("boot_calendar_open")}");
            Format($"    movl $1, {Address("boot_calendar_follow_today")}");
            Format($"    movl $-1, {Address("boot_calendar_today")}");
            Format($"    movl $0, {Address("boot_calendar_year")}");
            Line("    call boot_rtc_read_datetime");
            Line("    call boot_calendar_sync_date");
            Format($"    movl $1, {Address("boot_calendar_dirty")}");
            Line("    call boot_calendar_redraw_pending");
            Serial("boot_calendar_opened_text", CalendarOpenedMessage);
            Line("    jmp boot_view_press_complete");

            Line("boot_calendar_hide:");
            Format($"    movl $0, {Address("boot_calendar_open")}");
            Format($"    movl $0, {Address("boot_calendar_dirty")}");
            Line("    call boot_calendar_repaint");
            Serial("boot_calendar_closed_text", CalendarClosedMessage);
            Line("    ret");

            Line("boot_calendar_previous_month:");
            Line("    movl $-1, %eax");
            Line("    jmp boot_calendar_change_month");
            Line("boot_calendar_next_month:");
            Line("    movl $1, %eax");
            Line("boot_calendar_change_month:");
            Format($"    movl {Address("boot_calendar_year")}, %edx");
            Line("    testl %edx, %edx");
            Line("    je boot_view_press_complete");
            Format($"    addl {Address("boot_calendar_month")}, %eax");
            Line("    jz boot_calendar_previous_year");
            Line("    cmpl $13, %eax");
            Line("    jne boot_calendar_store_month");
            Line("    cmpl $9999, %edx");
            Line("    jae boot_view_press_complete");
            Line("    incl %edx");
            Line("    movl $1, %eax");
            Line("    jmp boot_calendar_store_month");
            Line("boot_calendar_previous_year:");
            Line("    cmpl $100, %edx");
            Line("    jbe boot_view_press_complete");
            Line("    decl %edx");
            Line("    movl $12, %eax");
            Line("boot_calendar_store_month:");
            Format($"    movl %eax, {Address("boot_calendar_month")}");
            Format($"    movl %edx, {Address("boot_calendar_year")}");
            Format($"    movl $0, {Address("boot_calendar_follow_today")}");
            Line("    call boot_calendar_repaint");
            Line("    jmp boot_view_press_complete");

            Line("boot_calendar_redraw_pending:");
            Format($"    cmpl $0, {Address("boot_calendar_dirty")}");
            Line("    je boot_calendar_repaint_done");
            Format($"    movl $0, {Address("boot_calendar_dirty")}");
            Line("boot_calendar_repaint:");
            EmitRegionUpdate(bounds, anchor: ScreenAnchor.BottomRight);
            Line("boot_calendar_repaint_done:");
            Line("    ret");
        }

        private void EmitCalendarDateSync()
        {
            // EDX is the validated packed RTC date. Preserve EAX and EDX for the clock.
            Line("boot_calendar_sync_date:");
            Format($"    cmpl $0, {Address("boot_calendar_open")}");
            Line("    je boot_calendar_sync_done");
            Line("    cmpl $-1, %edx");
            Line("    je boot_calendar_sync_done");
            Format($"    cmpl {Address("boot_calendar_today")}, %edx");
            Line("    je boot_calendar_sync_done");
            Format($"    movl %edx, {Address("boot_calendar_today")}");
            Format($"    movl $1, {Address("boot_calendar_dirty")}");
            Format($"    cmpl $0, {Address("boot_calendar_follow_today")}");
            Line("    je boot_calendar_sync_done");
            Line("    pushl %eax");
            Line("    call boot_calendar_date_year");
            Format($"    movl %eax, {Address("boot_calendar_year")}");
            Line("    movzbl %dh, %ecx");
            Format($"    movl %ecx, {Address("boot_calendar_month")}");
            Line("    popl %eax");
            Line("boot_calendar_sync_done:");
            Line("    ret");

            Line("boot_calendar_date_year:");
            Line("    movl %edx, %eax");
            Line("    shrl $24, %eax");
            Line("    imull $100, %eax");
            Line("    movl %edx, %ecx");
            Line("    shrl $16, %ecx");
            Line("    andl $0xff, %ecx");
            Line("    addl %ecx, %eax");
            Line("    ret");

            Line("boot_calendar_highlighted_day:");
            Format($"    movl {Address("boot_calendar_today")}, %edx");
            Line("    cmpl $-1, %edx");
            Line("    je boot_calendar_no_today");
            Line("    call boot_calendar_date_year");
            Format($"    cmpl {Address("boot_calendar_year")}, %eax");
            Line("    jne boot_calendar_no_today");
            Line("    movzbl %dh, %eax");
            Format($"    cmpl {Address("boot_calendar_month")}, %eax");
            Line("    jne boot_calendar_no_today");
            Line("    movzbl %dl, %eax");
            Line("    ret");
            Line("boot_calendar_no_today:");
            Line("    xorl %eax, %eax");
            Line("    ret");
        }

        private void EmitCalendarPainter(CalendarPlacement calendar)
        {
            Bounds bounds = calendar.Bounds;
            CalendarStyle style = calendar.Style;
            Line("boot_calendar_draw_if_open:");
            Format($"    cmpl $0, {Address("boot_calendar_open")}");
            Line("    je boot_calendar_draw_done");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            Line("    pushl %ebp");
            SetOrigin("boot_gui_extra_x", "boot_gui_extra_y");
            DrawRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, style.Background);
            Format($"    cmpl $0, {Address("boot_calendar_year")}");
            Line("    je boot_calendar_draw_unavailable");

            DrawCalendarLabel("<", calendar.Previous, style);
            DrawCalendarLabel(">", calendar.Next, style);
            Line("    call boot_calendar_draw_title");
            for (int i = 0; i < CalendarWeekdays.Length; i++)
            {
                var heading = new Bounds(calendar.GridX + i * calendar.DayWidth, calendar.WeekdayY,
                    calendar.DayWidth, CalendarWeekdayHeight(style.Scale));
                DrawCalendarLabel(CalendarWeekdays[i], heading, style);
            }
            Format($"    movl {Address("boot_calendar_year")}, %eax");
            Format($"    movl {Address("boot_calendar_month")}, %ecx");
            Line("    call boot_calendar_month_info");
            Line("    cmpl $-1, %eax");
            Line("    je boot_calendar_draw_finish");
            Line("    movl %eax, %edi");
            Line("    movl %edx, %ebp");
            Line("    call boot_calendar_highlighted_day");
            Line("    pushl %eax");
            Line("    movl $1, %ebx");
            EmitCalendarDays(calendar);
            Line("    addl $4, %esp");
            Line("    jmp boot_calendar_draw_finish");

            Line("boot_calendar_draw_unavailable:");
            DrawCalendarLabel("Datum ni na voljo", bounds, style);
            Line("boot_calendar_draw_finish:");
            Line("    popl %ebp");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("boot_calendar_draw_done:");
            Line("    ret");

            EmitCalendarTitle(calendar);
        }

        private void DrawCalendarLabel(string text, Bounds bounds, CalendarStyle style)
        {
            int x = bounds.X + (bounds.Width - TextWidth(text.Length, style.Scale, style.LetterSpacing)) / 2;
            int y = bounds.Y + (bounds.Height - CellHeight * style.Scale) / 2;
            DrawText(text, y, style.Foreground, style.Scale, FormattableString.Invariant($"${x}"), style.LetterSpacing);
        }

        private void EmitCalendarTitle(CalendarPlacement calendar)
        {
            CalendarStyle style = calendar.Style;
            int textY = calendar.HeaderY + (CalendarHeadingHeight(style.Scale) - CellHeight * style.Scale) / 2;
            int cellWidth = TextAdvance(style.Scale, style.LetterSpacing);
            Line("boot_calendar_draw_title:");
            Format($"    movl {Address("boot_calendar_month")}, %eax");
            Line("    decl %eax");
            Format($"    movzbl {Address("boot_calendar_month_lengths")}(%eax), %esi");
            Format($"    movl {Address("boot_calendar_month_labels")}(,%eax,4), %edi");
            Line("    leal 5(%esi), %ecx");
            Format($"    imull ${cellWidth}, %ecx");
            Format($"    subl ${style.LetterSpacing}, %ecx");
            Format($"    movl ${calendar.Bounds.Width}, %ebx");
            Line("    subl %ecx, %ebx");
            Line("    shrl $1, %ebx");
            Format($"    addl ${calendar.Bounds.X}, %ebx");
            Push(style.LetterSpacing, style.Scale, style.Foreground);
            Line("    pushl %edi");
            Push(textY);
            Line("    pushl %ebx");
            Line("    call boot_gui_text_spaced");
            Line("    addl $24, %esp");

            Format($"    movl {Address("boot_calendar_year")}, %eax");
            Line("    xorl %edx, %edx");
            Line("    movl $100, %ecx");
            Line("    divl %ecx");
            Line("    pushl %edx");
            Line("    call boot_clock_digit_pair");
            Format($"    movw %ax, {Address("boot_calendar_year_text")}");
            Line("    popl %eax");
            Line("    call boot_clock_digit_pair");
            Format($"    movw %ax, {Address("boot_calendar_year_text")} + 2");
            Line("    incl %esi");
            Format($"    imull ${cellWidth}, %esi");
            Line("    addl %ebx, %esi");
            Push(style.LetterSpacing, style.Scale, style.Foreground);
            Format($"    pushl ${Address("boot_calendar_year_text")}");
            Push(textY);
            Line("    pushl %esi");
            Line("    call boot_gui_text_spaced");
            Line("    addl $24, %esp");
            Line("    ret");
        }

        private void EmitCalendarDays(CalendarPlacement calendar)
        {
            CalendarStyle style = calendar.Style;
            int dayTextWidth = TextWidth(2, style.Scale, style.LetterSpacing);
            int lineHeight = CellHeight * style.Scale;
            Line("boot_calendar_draw_day:");
            Line("    movl %edi, %eax");
            Line("    xorl %edx, %edx");
            Format($"    movl ${CalendarColumns}, %ecx");
            Line("    divl %ecx");
            Format($"    imull ${calendar.DayWidth}, %edx");
            Format($"    addl ${calendar.GridX}, %edx");
            Format($"    imull ${calendar.DayHeight}, %eax");
            Format($"    addl ${calendar.GridY}, %eax");
            Line("    cmpl (%esp), %ebx");
            Line("    jne boot_calendar_draw_day_text");
            Line("    pushl %eax");
            Line("    pushl %edx");
            Format($"    addl ${CalendarCellInset}, %eax");
            Format($"    addl ${CalendarCellInset}, %edx");
            Push(style.Accent, calendar.DayHeight - 2 * CalendarCellInset, calendar.DayWidth - 2 * CalendarCellInset);
            Line("    pushl %eax");
            Line("    pushl %edx");
            Line("    call boot_gui_fill");
            Line("    addl $20, %esp");
            Line("    popl %edx");
            Line("    popl %eax");

            Line("boot_calendar_draw_day_text:");
            Format($"    leal {Address("boot_calendar_day_labels")} - 3(%ebx,%ebx,2), %ecx");
            Format($"    addl ${(calendar.DayHeight - lineHeight) / 2}, %eax");
            Format($"    addl ${(calendar.DayWidth - dayTextWidth) / 2}, %edx");
            Line("    cmpl $10, %ebx");
            Line("    jae boot_calendar_draw_day_label");
            Line("    incl %ecx");
            Format($"    addl ${TextAdvance(style.Scale, style.LetterSpacing) / 2}, %edx");
            Line("boot_calendar_draw_day_label:");
            Push(style.LetterSpacing, style.Scale, style.Foreground);
            Line("    pushl %ecx");
            Line("    pushl %eax");
            Line("    pushl %edx");
            Line("    call boot_gui_text_spaced");
            Line("    addl $24, %esp");
            Line("    incl %edi");
            Line("    incl %ebx");
            Line("    cmpl %ebp, %ebx");
            Line("    jbe boot_calendar_draw_day");
        }

        private void EmitCalendarState()
        {
            Line(".balign 4");
            EmitCalendarNumber("boot_calendar_open", 0);
            EmitCalendarNumber("boot_calendar_dirty", 0);
            EmitCalendarNumber("boot_calendar_follow_today", 0);
            EmitCalendarNumber("boot_calendar_today", -1);
            EmitCalendarNumber("boot_calendar_month", 0);
            EmitCalendarNumber("boot_calendar_year", 0);
            EmitText("boot_calendar_opened_text", CalendarOpenedMessage);
            EmitText("boot_calendar_closed_text", CalendarClosedMessage);
            EmitText("boot_calendar_year_text", "0000");

            Line(".balign 4");
            Line("boot_calendar_month_labels:");
            for (int index = 0; index < CalendarMonths.Length; index++)
            {
                string label = FormattableString.Invariant($"boot_calendar_month_{index + 1}");
                Format($"    .long {Address(label)}");
            }
            Line("boot_calendar_month_lengths:");
            Line("    .byte " + string.Join(", ", CalendarMonths.Select(month => month.Length.ToString(CultureInfo.InvariantCulture))));
            for (int index = 0; index < CalendarMonths.Length; index++)
                EmitText(FormattableString.Invariant($"boot_calendar_month_{index + 1}"), CalendarMonths[index]);

            Line("boot_calendar_day_labels:");
            for (int day = 1; day <= 31; day++)
            {
                string text = day.ToString(CultureInfo.InvariantCulture).PadLeft(2);
                Format($"    .byte {(byte)text[0]}, {(byte)text[1]}, 0");
            }

            void EmitCalendarNumber(string label, int value)
            {
                Format($"{label}:");
                Format($"    .long {value}");
            }
        }
    }
}
