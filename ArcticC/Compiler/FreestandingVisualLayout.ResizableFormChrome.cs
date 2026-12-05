namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ApplicationWindowWidth = "boot_app_window_width";
        private const string ApplicationWindowHeight = "boot_app_window_height";

        private void DrawNormalFormChrome(Widget window, Bounds normal, FormColors colors, int background,
            ScreenAnchor anchor, (Bounds Minimize, Bounds Maximize, Bounds Close) controls, bool showTitle = true)
        {
            (string? x, string? y) = AnchorOrigin(anchor);
            SetOrigin(x, y);
            int radius = Math.Min(window.CornerRadius ?? 0, FormHeaderHeight / 2);
            Bounds header = normal with { Height = FormHeaderHeight };
            Bounds lowerHeader = header with { Y = normal.Y + FormHeaderHeight - radius, Height = radius };
            if (anchor == ScreenAnchor.Application)
            {
                DrawResizableFormRectangle(normal, background, radius, useWindowHeight: true);
                DrawResizableFormRectangle(header, colors.TitleBarBackground, radius);
                if (radius != 0)
                    DrawResizableFormRectangle(lowerHeader, colors.TitleBarBackground, 0);
                if (showTitle)
                    DrawResizableFormTitle(window, normal, controls.Minimize, colors.TitleBarForeground);
                (string? right, string? top) = AnchorOrigin(ScreenAnchor.ApplicationRight);
                SetOrigin(right, top);
            }
            else
            {
                DrawRoundedRectangle(normal.X, normal.Y, normal.Width, normal.Height, background, radius);
                DrawRoundedRectangle(header.X, header.Y, header.Width, header.Height, colors.TitleBarBackground, radius);
                if (radius != 0)
                    DrawRectangle(lowerHeader.X, lowerHeader.Y, lowerHeader.Width, lowerHeader.Height, colors.TitleBarBackground);
                if (showTitle)
                    DrawFormTitle(window, normal, controls.Minimize, colors.TitleBarForeground);
            }
            DrawFormTitleButtons(controls.Minimize, controls.Maximize, controls.Close, colors, maximized: false);
        }

        private void DrawResizableFormRectangle(Bounds bounds, int color, int radius, bool useWindowHeight = false)
        {
            int corner = FitCornerRadius(bounds.Width, bounds.Height, radius);
            if (corner != 0)
            {
                if (!roundedBands.ContainsKey(corner))
                    roundedBands.Add(corner, RoundedCornerBands(corner));
                Format($"    pushl ${Address(RoundedTableLabel(corner))}");
                Push(corner);
            }
            Push(color);
            if (useWindowHeight)
                Format($"    pushl {Address(ApplicationWindowHeight)}");
            else
                Push(bounds.Height);
            Format($"    pushl {Address(ApplicationWindowWidth)}");
            Push(bounds.Y, bounds.X);
            Line(corner == 0 ? "    call boot_gui_fill" : $"    call {RoundedFillLabel}");
            Line(corner == 0 ? "    addl $20, %esp" : "    addl $28, %esp");
        }

        private void DrawResizableFormTitle(Widget window, Bounds bounds, Bounds minimize, int foreground)
        {
            string title = window.Caption?.Prefix ?? string.Empty;
            if (title.Length == 0)
                return;

            string clipRight = Address("boot_gui_clip_right");
            string right = Address(AnchorOrigin(ScreenAnchor.ApplicationRight).X!);
            Format($"    pushl {clipRight}");
            Format($"    movl {right}, %eax");
            Format($"    addl ${minimize.X - FormTitleInset}, %eax");
            Format($"    cmpl {clipRight}, %eax");
            Format($"    cmovg {clipRight}, %eax");
            Format($"    movl %eax, {clipRight}");

            int scale = Math.Min(window.Scale, 3);
            int x = bounds.X + FormTitleInset;
            int y = bounds.Y + (FormHeaderHeight - CellHeight * scale) / 2;
            DrawText(title, y, foreground, scale, FormattableString.Invariant($"${x}"), window.LetterSpacing);
            Format($"    popl {clipRight}");
        }

        private void EmitResizableFormTitleHitTest(Bounds bounds, string ifOutside)
        {
            (string? x, string? y) = AnchorOrigin(ScreenAnchor.Application);
            Line("    movl %eax, %ecx");
            Format($"    subl {Address(x!)}, %ecx");
            Format($"    subl ${bounds.X}, %ecx");
            Format($"    cmpl {Address(ApplicationWindowWidth)}, %ecx");
            Format($"    jae {ifOutside}");
            Line("    movl %edx, %ecx");
            Format($"    subl {Address(y!)}, %ecx");
            Format($"    subl ${bounds.Y}, %ecx");
            Format($"    cmpl ${FormHeaderHeight}, %ecx");
            Format($"    jae {ifOutside}");
        }
    }
}
