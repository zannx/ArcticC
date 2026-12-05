using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int ClockHorizontalPadding = 8;
    private const int ClockVerticalPadding = 4;
    private const int ClockSampleIntervalTicks = 10;

    private sealed record ClockPlacement(Bounds Bounds, int Background, int Foreground, int Scale, string Format,
        string? DateFormat, CalendarPlacement Calendar, int LetterSpacing);

    private sealed partial class LayoutMeasure
    {
        private Widget MeasureClock(VisualDesignNode node, int availableWidth, int scale, int spacing, int? preferredSpacing,
            int foreground, int? background)
        {
            int columns = Math.Max(node.ClockFormat.Length, node.ClockDateFormat?.Length ?? 0);
            int rows = node.ClockDateFormat is null ? 1 : 2;
            int minimumWidth = TextWidth(columns, scale, spacing) + 2 * ClockHorizontalPadding;
            int width = Math.Min(availableWidth, node.Width ?? minimumWidth);
            if (width < minimumWidth)
                throw Error("The Clock is too narrow for its format.");

            int height = FitHeight(node, rows * CellHeight * scale + 2 * ClockVerticalPadding);
            return new Widget(width, height, 0, background, Caption: null, foreground, scale,
                Handler: null, [], Field: null, ClockFormat: node.ClockFormat, ClockDateFormat: node.ClockDateFormat,
                Calendar: MeasureCalendar(node.Children.SingleOrDefault(), preferredSpacing), LetterSpacing: spacing);
        }
    }

    private sealed partial class AssemblyOutput
    {
        private void EmitDesktopClock(ClockPlacement clock)
        {
            Bounds bounds = clock.Bounds;
            int lineHeight = CellHeight * clock.Scale;
            int textHeight = lineHeight * (clock.DateFormat is null ? 1 : 2);
            int textY = bounds.Y + (bounds.Height - textHeight) / 2;

            Line("boot_clock_draw:");
            DrawRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, clock.Background);
            DrawLine("boot_clock_text", textY, clock.Format.Length);
            if (clock.DateFormat is { } dateFormat)
                DrawLine("boot_clock_date_text", textY + lineHeight, dateFormat.Length);
            Line("    ret");

            Line("boot_clock_initialize:");
            Line("    call boot_get_ticks");
            Format($"    movl %eax, {Address("boot_clock_last_sample")}");
            Line("    jmp boot_clock_update_text");

            Line("boot_clock_poll:");
            Line("    call boot_get_ticks");
            Line("    movl %eax, %ecx");
            Format($"    subl {Address("boot_clock_last_sample")}, %eax");
            Line("    andl $0x7fffffff, %eax");
            Format($"    cmpl ${ClockSampleIntervalTicks}, %eax");
            Line("    jb boot_clock_poll_done");
            Format($"    movl %ecx, {Address("boot_clock_last_sample")}");
            Line("    call boot_clock_update_text");
            Line("    testl %eax, %eax");
            Line("    jz boot_clock_poll_calendar");
            SetOrigin("boot_gui_extra_x", "boot_gui_extra_y");
            EmitRegionUpdate(bounds, "boot_clock_draw", ScreenAnchor.BottomRight);
            Line("boot_clock_poll_calendar:");
            Line("    call boot_calendar_redraw_pending");
            SetOrigin(null, null);
            Line("    jmp boot_view_move_cursor");
            Line("boot_clock_poll_done:");
            Line("    ret");

            EmitClockTextUpdate(clock);

            void DrawLine(string label, int y, int length)
            {
                int textWidth = TextWidth(length, clock.Scale, clock.LetterSpacing);
                int x = bounds.X + (bounds.Width - textWidth) / 2;
                Push(clock.LetterSpacing, clock.Scale, clock.Foreground);
                Format($"    pushl ${Address(label)}");
                Push(y, x);
                Line("    call boot_gui_text_spaced");
                Line("    addl $24, %esp");
            }
        }

        private void EmitClockTextUpdate(ClockPlacement clock)
        {
            bool showSeconds = clock.Format == VisualMarkup.ClockHourMinuteSecondFormat;
            string? dateFormat = clock.DateFormat;
            Line("boot_clock_update_text:");
            if (dateFormat is null)
            {
                Format($"    cmpl $0, {Address("boot_calendar_open")}");
                Line("    jne boot_clock_sample_calendar");
                Line("    call boot_rtc_read_time");
                Line("    jmp boot_clock_sample_complete");
                Line("boot_clock_sample_calendar:");
            }
            Line("    call boot_rtc_read_datetime");
            Line("    call boot_calendar_sync_date");
            if (dateFormat is null)
                Line("boot_clock_sample_complete:");
            Line("    cmpl $-1, %eax");
            Line("    je boot_clock_text_unchanged");
            if (!showSeconds)
                Line("    andl $0x00ffff00, %eax");
            Format($"    cmpl {Address("boot_clock_displayed")}, %eax");
            if (dateFormat is not null)
            {
                Line("    jne boot_clock_text_changed");
                Format($"    cmpl {Address("boot_clock_displayed_date")}, %edx");
            }
            Line("    je boot_clock_text_unchanged");
            if (dateFormat is not null)
            {
                Line("boot_clock_text_changed:");
                Format($"    movl %edx, {Address("boot_clock_displayed_date")}");
            }
            Format($"    movl %eax, {Address("boot_clock_displayed")}");
            Line("    movl %eax, %ecx");
            Line("    shrl $16, %eax");
            Line("    call boot_clock_digit_pair");
            Format($"    movw %ax, {Address("boot_clock_text")}");
            Line("    movzbl %ch, %eax");
            Line("    call boot_clock_digit_pair");
            Format($"    movw %ax, {Address("boot_clock_text")} + 3");
            if (showSeconds)
            {
                Line("    movzbl %cl, %eax");
                Line("    call boot_clock_digit_pair");
                Format($"    movw %ax, {Address("boot_clock_text")} + 6");
            }
            if (dateFormat is not null)
                Line("    call boot_clock_update_date_text");
            Line("    movl $1, %eax");
            Line("    ret");
            Line("boot_clock_text_unchanged:");
            Line("    xorl %eax, %eax");
            Line("    ret");

            Line("boot_clock_digit_pair:");
            Line("    movb $10, %dl");
            Line("    divb %dl");
            Line("    addw $0x3030, %ax");
            Line("    ret");

            if (dateFormat is not null)
                EmitDateTextUpdate(dateFormat);
        }

        private void EmitDateTextUpdate(string format)
        {
            int year = format.IndexOf("yyyy", StringComparison.Ordinal);
            int month = format.IndexOf("MM", StringComparison.Ordinal);
            int day = format.IndexOf("dd", StringComparison.Ordinal);
            (int Offset, int Shift)[] components = [(year, 24), (year + 2, 16), (month, 8), (day, 0)];

            Line("boot_clock_update_date_text:");
            Format($"    movl {Address("boot_clock_displayed_date")}, %ecx");
            Line("    cmpl $-1, %ecx");
            Line("    je boot_clock_clear_date_text");
            foreach ((int offset, int shift) in components)
            {
                Line("    movl %ecx, %eax");
                if (shift != 0)
                    Format($"    shrl ${shift}, %eax");
                Line("    andl $0xff, %eax");
                Line("    call boot_clock_digit_pair");
                Format($"    movw %ax, {Address("boot_clock_date_text")} + {offset}");
            }
            Line("    ret");
            Line("boot_clock_clear_date_text:");
            foreach (var (offset, _) in components)
                Format($"    movw $0x2d2d, {Address("boot_clock_date_text")} + {offset}");
            Line("    ret");
        }

        private void EmitClockState(ClockPlacement clock)
        {
            Line(".balign 4");
            Line("boot_clock_last_sample:");
            Line("    .long 0");
            Line("boot_clock_displayed:");
            Line("    .long -1");
            if (clock.DateFormat is { } dateFormat)
            {
                Line("boot_clock_displayed_date:");
                Line("    .long -1");
                EmitText("boot_clock_date_text", new string(dateFormat.Select(character => char.IsLetter(character) ? '-' : character).ToArray()));
            }
            EmitText("boot_clock_text", clock.Format == VisualMarkup.ClockHourMinuteSecondFormat ? "--:--:--" : "--:--");
        }
    }
}
