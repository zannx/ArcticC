using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int FormChromeColor = 0x20394C;
        private const int FormControlColor = 0x29495F;
        private const int FormCloseColor = 0x873C45;
        private const int FormTitleColor = 0xF1F6FC;
        private const int FormControlWidth = 36;
        private const int FormControlGap = 4;
        private const int FormControlInset = 5;
        private const int FormTitleInset = 12;
        private FormControls? form;

        private void DrawForm(Widget window, Bounds normal)
        {
            var maximized = new Bounds(0, 0, ScreenWidth, FormHeaderHeight);
            (Bounds minimize, Bounds maximize, Bounds close) = FormTitleButtons(normal);
            (Bounds maxMinimize, Bounds maxRestore, Bounds maxClose) = FormTitleButtons(maximized);
            VisualDesignNode? design = window.Design;
            form = new FormControls(normal, minimize, maximize, close, maxMinimize, maxRestore, maxClose, design);
            FormColors colors = ReadFormColors(design);

            int background = window.Background ?? WindowColor;
            Format($"    cmpl $0, {Address("boot_form_maximized")}");
            Line("    je boot_form_draw_normal");
            DrawScreenBackground(background);
            DrawScreenStrip(0, FormHeaderHeight, colors.TitleBarBackground);
            DrawFormTitle(window, maximized, maxMinimize, colors.TitleBarForeground);
            SetOrigin("boot_gui_extra_x", null);
            DrawFormTitleButtons(maxMinimize, maxRestore, maxClose, colors, maximized: true);
            Line("    jmp boot_form_draw_content");

            Line("boot_form_draw_normal:");
            SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            int headerRadius = Math.Min(window.CornerRadius ?? 0, FormHeaderHeight / 2);
            DrawRoundedRectangle(normal.X, normal.Y, normal.Width, normal.Height, background, headerRadius);
            DrawRoundedRectangle(normal.X, normal.Y, normal.Width, FormHeaderHeight, colors.TitleBarBackground, headerRadius);
            if (headerRadius != 0)
                DrawRectangle(normal.X, normal.Y + FormHeaderHeight - headerRadius, normal.Width, headerRadius, colors.TitleBarBackground);
            DrawFormTitle(window, normal, minimize, colors.TitleBarForeground);
            DrawFormTitleButtons(minimize, maximize, close, colors, maximized: false);

            // Both sizes share one content layout and one set of event targets.
            Line("boot_form_draw_content:");
            SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            DrawWidget(window with { Height = window.Height - FormHeaderHeight, Background = null, Caption = null },
                normal.X, normal.Y + FormHeaderHeight);
        }

        private static (Bounds Minimize, Bounds Maximize, Bounds Close) FormTitleButtons(Bounds window)
        {
            int x = window.X + window.Width - FormControlInset - FormControlWidth;
            int y = window.Y + FormControlInset;
            int height = FormHeaderHeight - 2 * FormControlInset;
            int stride = FormControlWidth + FormControlGap;
            return (new Bounds(x - 2 * stride, y, FormControlWidth, height),
                new Bounds(x - stride, y, FormControlWidth, height),
                new Bounds(x, y, FormControlWidth, height));
        }

        private static FormColors ReadFormColors(VisualDesignNode? design) => new(
            ReadUiColor(design?.TitleBarBackground) ?? FormChromeColor,
            ReadUiColor(design?.TitleBarForeground) ?? FormTitleColor,
            ReadUiColor(design?.ControlBackground) ?? FormControlColor,
            ReadUiColor(design?.ControlForeground) ?? FormTitleColor,
            ReadUiColor(design?.CloseBackground) ?? FormCloseColor);

        private void DrawFormTitle(Widget window, Bounds bounds, Bounds minimize, int foreground)
        {
            string title = window.Caption?.Prefix ?? string.Empty;
            int scale = Math.Min(window.Scale, 3);
            int x = bounds.X + FormTitleInset;
            int columns = TextColumns(minimize.X - x - FormTitleInset, scale, window.LetterSpacing);
            if (columns == 0 || title.Length == 0)
                return;

            int y = bounds.Y + (FormHeaderHeight - CellHeight * scale) / 2;
            DrawText(title[..Math.Min(title.Length, columns)], y, foreground, scale,
                FormattableString.Invariant($"${x}"), window.LetterSpacing);
        }

        private void DrawFormTitleButtons(Bounds minimize, Bounds maximize, Bounds close, FormColors colors, bool maximized)
        {
            DrawRectangle(minimize.X, minimize.Y, minimize.Width, minimize.Height, colors.ControlBackground);
            int centerY = minimize.Y + minimize.Height / 2;
            int centerX = minimize.X + minimize.Width / 2;
            DrawRectangle(centerX - 6, centerY + 3, 12, 2, colors.ControlForeground);

            DrawRectangle(maximize.X, maximize.Y, maximize.Width, maximize.Height, colors.ControlBackground);
            centerX = maximize.X + maximize.Width / 2;
            if (maximized)
            {
                DrawFormControlOutline(centerX - 3, centerY - 6, 9, 8, colors.ControlForeground);
                DrawRectangle(centerX - 6, centerY - 3, 9, 8, colors.ControlBackground);
                DrawFormControlOutline(centerX - 6, centerY - 3, 9, 8, colors.ControlForeground);
            }
            else
                DrawFormControlOutline(centerX - 5, centerY - 5, 11, 10, colors.ControlForeground);

            DrawRectangle(close.X, close.Y, close.Width, close.Height, colors.CloseBackground);
            centerX = close.X + close.Width / 2;
            for (int offset = -4; offset <= 4; offset++)
            {
                DrawRectangle(centerX + offset, centerY + offset, 2, 2, colors.ControlForeground);
                DrawRectangle(centerX + offset, centerY - offset, 2, 2, colors.ControlForeground);
            }
        }

        private void DrawFormControlOutline(int x, int y, int width, int height, int foreground)
        {
            DrawRectangle(x, y, width, 1, foreground);
            DrawRectangle(x, y + height - 1, width, 1, foreground);
            DrawRectangle(x, y + 1, 1, height - 2, foreground);
            DrawRectangle(x + width - 1, y + 1, 1, height - 2, foreground);
        }

        private void DrawFormTaskbarEntry(Bounds bounds, bool showWhenClosed)
        {
            Format($"    cmpl $0, {Address("boot_form_minimized")}");
            if (showWhenClosed)
            {
                Line("    jne boot_form_taskbar_restore");
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne boot_form_taskbar_done");
                DrawEntry("Odpri");
                Line("    jmp boot_form_taskbar_done");
                Line("boot_form_taskbar_restore:");
            }
            else
                Line("    je boot_form_taskbar_done");
            DrawEntry("Obnovi");
            Line("boot_form_taskbar_done:");

            void DrawEntry(string label)
            {
                const int scale = 2;
                int background = ReadUiColor(form?.Design?.ControlBackground) ?? ButtonColor;
                int foreground = ReadUiColor(form?.Design?.ControlForeground) ?? FormTitleColor;
                DrawRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, background);
                int x = bounds.X + (bounds.Width - label.Length * CellWidth * scale) / 2;
                int y = bounds.Y + (bounds.Height - CellHeight * scale) / 2;
                DrawText(label, y, foreground, scale, FormattableString.Invariant($"${x}"));
            }
        }

        private static int? ReadUiColor(string? color) =>
            color is null ? null : int.Parse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        private readonly record struct FormColors(int TitleBarBackground, int TitleBarForeground,
            int ControlBackground, int ControlForeground, int CloseBackground);
    }

    private sealed record FormControls(Bounds Normal, Bounds Minimize, Bounds Maximize, Bounds Close,
        Bounds MaxMinimize, Bounds MaxRestore, Bounds MaxClose, VisualDesignNode? Design);
}
