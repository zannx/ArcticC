namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int ShortcutMargin = 12;
        private const int ShortcutGap = 6;
        private const int ShortcutForeground = 0xF2F9FB;
        private const int ShortcutTextShadow = 0x111A22;
        private const string DesktopShortcutSelection = "boot_desktop_shortcut_selected";
        private const string DesktopShortcutClickStamp = "boot_desktop_shortcut_click_stamp";
        private readonly List<DesktopShortcutLayout> desktopShortcutLayouts = [];
        private int desktopShortcutTaskbarHeight;

        private sealed record DesktopShortcut(int Id, Widget Launcher, ApplicationView? Application, string Caption);
        private sealed record DesktopShortcutLayout(int Size, bool ByName, int IconSize,
            IReadOnlyList<(DesktopShortcut Shortcut, Bounds Bounds)> Items);

        private void PrepareDesktopShortcuts(DesktopScene desktop)
        {
            if (!ContextDesktopEnabled)
                return;

            var shortcuts = new List<DesktopShortcut>();
            foreach (Widget launcher in desktop.StartMenu.Children)
            {
                ApplicationView? application = launcher.OpenLayout is { } route ? applicationByPath.GetValueOrDefault(route) : null;
                bool terminal = hasTerminal && (launcher.Role == Projects.VisualWidgetRole.Settings || IsTerminalRoute(launcher.OpenLayout));
                if (application is null && (!terminal || launcher.Image is null))
                    continue;

                string caption = launcher.Caption?.Prefix ?? LayoutMeasure.ToDisplayText(launcher.Design?.Text ??
                    application?.Screen.Window.Design?.Text ?? "Terminal");
                shortcuts.Add(new DesktopShortcut(shortcuts.Count + 1, launcher, application, caption));
            }
            if (shortcuts.Count == 0)
                return;

            desktopShortcutTaskbarHeight = desktop.Taskbar.Height;
            int workspaceHeight = ScreenHeight - desktopShortcutTaskbarHeight;
            DesktopShortcut[] sorted = shortcuts.OrderBy(shortcut => shortcut.Caption, StringComparer.InvariantCultureIgnoreCase).ToArray();
            for (int size = 0; size < 3; size++)
            {
                (int width, int height, int icon) = size switch { 0 => (92, 56, 18), 1 => (100, 60, 22), _ => (108, 68, 26) };
                int rows = Math.Max(1, (workspaceHeight - 2 * ShortcutMargin + ShortcutGap) / (height + ShortcutGap));
                desktopShortcutLayouts.Add(ArrangeDesktopShortcuts(shortcuts, size, byName: false, width, height, rows, icon));
                desktopShortcutLayouts.Add(ArrangeDesktopShortcuts(sorted, size, byName: true, width, height, rows, icon));
            }
        }

        private void DrawDesktopShortcuts()
        {
            if (desktopShortcutLayouts.Count == 0)
                return;

            Format($"    cmpl $0, {Address(ContextShortcutVisibleLabel)}");
            Line("    je boot_desktop_shortcut_draw_done");
            EmitDesktopShortcutLayouts("draw", layout =>
            {
                foreach ((DesktopShortcut shortcut, Bounds bounds) in layout.Items)
                {
                    Format($"    movl ${shortcut.Id}, %eax");
                    Line("    call boot_desktop_shortcut_geometry");
                    Format($"    movl %eax, {Address("boot_gui_origin_x")}");
                    Format($"    movl %edx, {Address("boot_gui_origin_y")}");
                    DrawDesktopShortcut(shortcut, bounds with { X = 0, Y = 0 }, layout);
                }
            });
            SetOrigin(null, null);
        }

        private static DesktopShortcutLayout ArrangeDesktopShortcuts(IReadOnlyList<DesktopShortcut> shortcuts,
            int size, bool byName, int width, int height, int rows, int iconSize)
        {
            var items = new (DesktopShortcut Shortcut, Bounds Bounds)[shortcuts.Count];
            for (int index = 0; index < shortcuts.Count; index++)
            {
                int x = ShortcutMargin + index / rows * (width + ShortcutGap);
                int y = ShortcutMargin + index % rows * (height + ShortcutGap);
                items[index] = (shortcuts[index], new Bounds(x, y, width, height));
            }
            return new DesktopShortcutLayout(size, byName, iconSize, items);
        }

        private void DrawDesktopShortcut(DesktopShortcut shortcut, Bounds bounds, DesktopShortcutLayout layout)
        {
            string unselected = FormattableString.Invariant($".Ldesktop_shortcut_unselected_{layout.Size}_{(layout.ByName ? 1 : 0)}_{shortcut.Id}");
            Format($"    cmpl ${shortcut.Id}, {Address(DesktopShortcutSelection)}");
            Format($"    jne {unselected}");
            DrawRoundedRectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 4, bounds.Height - 4,
                DesktopFileSelectedBackground, radius: 8);
            Format($"{unselected}:");

            int iconSize = layout.IconSize;
            int iconX = bounds.X + (bounds.Width - iconSize) / 2;
            int iconY = bounds.Y + 2;
            WidgetImage artwork = shortcut.Launcher.ShortcutImage ?? shortcut.Launcher.Image ?? GetBuiltInIcon("apps");
            DrawWidgetImage(FitShortcutImage(artwork, iconSize), iconX, iconY, iconSize, iconSize);

            const int scale = 2;
            int spacing = shortcut.Launcher.PreferredLetterSpacing ?? DefaultLetterSpacing(scale);
            int columns = TextColumns(bounds.Width - 8, scale, spacing);
            int textY = iconY + iconSize + 2;
            foreach (string line in DesktopShortcutCaptionLines(shortcut.Caption, columns))
            {
                int textX = bounds.X + (bounds.Width - TextWidth(line.Length, scale, spacing)) / 2;
                DrawText(line, textY + 1, ShortcutTextShadow, scale, FormattableString.Invariant($"${textX + 1}"), spacing);
                DrawText(line, textY, ShortcutForeground, scale, FormattableString.Invariant($"${textX}"), spacing);
                textY += CellHeight * scale + 1;
            }
        }

        private static IReadOnlyList<string> DesktopShortcutCaptionLines(string caption, int columns)
        {
            caption = caption.Trim();
            if (columns <= 0 || caption.Length == 0)
                return [];
            if (caption.Length <= columns)
                return [caption];

            int boundary = caption.LastIndexOf(' ', columns);
            if (boundary < Math.Max(1, columns / 2))
                boundary = columns;
            string first = caption[..boundary].TrimEnd();
            string second = caption[boundary..].TrimStart();
            if (second.Length > columns)
            {
                int dots = Math.Min(3, columns);
                second = second[..(columns - dots)].TrimEnd() + new string('.', dots);
            }
            return [first, second];
        }

        private void EmitDesktopShortcutHitTests()
        {
            if (desktopShortcutLayouts.Count == 0)
                return;

            Format($"    cmpl $0, {Address(ContextShortcutVisibleLabel)}");
            Line("    je boot_desktop_shortcut_test_done");
            Format($"    cmpl $0, {Address("boot_shell_menu_open")}");
            Line("    jne boot_desktop_shortcut_test_done");
            if (!HasManagedTerminal)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne boot_desktop_shortcut_test_done");
            }
            if (applicationViews.Count != 0 && !HasWindowManager)
            {
                Format($"    cmpl $0, {Address("boot_application_active")}");
                Line("    jne boot_desktop_shortcut_test_done");
            }
            if (desktopClock is not null)
            {
                Format($"    cmpl $0, {Address("boot_calendar_open")}");
                Line("    jne boot_desktop_shortcut_test_done");
            }

            EmitDesktopShortcutLayouts("test", layout =>
            {
                for (int index = layout.Items.Count - 1; index >= 0; index--)
                {
                    DesktopShortcut shortcut = layout.Items[index].Shortcut;
                    string next = FormattableString.Invariant($"boot_desktop_shortcut_hit_{layout.Size}_{(layout.ByName ? 1 : 0)}_{index}");
                    Line("    pushl %eax");
                    Line("    pushl %edx");
                    Format($"    movl ${shortcut.Id}, %eax");
                    Line("    call boot_desktop_shortcut_contains");
                    Line("    testl %eax, %eax");
                    Line("    popl %edx");
                    Line("    popl %eax");
                    Format($"    jz {next}");
                    Format($"    movl ${shortcut.Id}, %eax");
                    Line("    call boot_desktop_shortcut_press");
                    Line("    jmp boot_view_press_complete");
                    Format($"{next}:");
                }
            });
        }

        private void EmitDesktopShortcutActions()
        {
            if (desktopShortcutLayouts.Count == 0)
                return;

            string selection = Address(DesktopShortcutSelection);
            string clickStamp = Address(DesktopShortcutClickStamp);
            Line("boot_desktop_shortcut_press:");
            Line("    pushl %ebx");
            Line("    movl %eax, %ebx");
            Line("    movl $0, DESKTOP_SHORTCUT_OPEN_PENDING");
            Format($"    cmpl {selection}, %eax");
            Line("    jne .Ldesktop_shortcut_select");
            Format($"    movl ${clickStamp}, %eax");
            Line("    call boot_desktop_click_is_double");
            Line("    testl %eax, %eax");
            Line("    jz .Ldesktop_shortcut_select");
            Line("    movl %ebx, DESKTOP_SHORTCUT_OPEN_PENDING");

            Line(".Ldesktop_shortcut_select:");
            if (desktopFileGrid is not null)
                Line("    call boot_desktop_tile_clear_visual_selection");
            Format($"    pushl {selection}");
            Format($"    movl %ebx, {selection}");
            Format($"    movl ${clickStamp}, %eax");
            Line("    call boot_desktop_click_record");
            Line("    popl %eax");
            Line("    cmpl %ebx, %eax");
            Line("    je .Ldesktop_shortcut_select_done");
            Line("    call boot_desktop_shortcut_repaint");
            Line("    movl %ebx, %eax");
            Line("    call boot_desktop_shortcut_repaint");
            Line(".Ldesktop_shortcut_select_done:");
            Line("    movl %ebx, %eax");
            Line("    call boot_desktop_shortcut_capture");
            Line("    popl %ebx");
            Line("    ret");

            Line("boot_desktop_shortcut_clear_unless_current_press:");
            Format($"    movl {selection}, %eax");
            Line("    testl %eax, %eax");
            Line("    jz .Ldesktop_shortcut_clear_done");
            Format($"    movl {Address(DesktopPressSerial)}, %ecx");
            Format($"    cmpl {clickStamp}, %ecx");
            Line("    je .Ldesktop_shortcut_clear_done");
            Line(".Ldesktop_shortcut_clear:");
            Format($"    movl $0, {selection}");
            Line("    jmp boot_desktop_shortcut_repaint");
            Line(".Ldesktop_shortcut_clear_done:");
            Line("    ret");

            Line("boot_desktop_shortcut_open:");
            foreach ((DesktopShortcut shortcut, Bounds _) in desktopShortcutLayouts[0].Items)
            {
                string next = FormattableString.Invariant($".Ldesktop_shortcut_open_next_{shortcut.Id}");
                Format($"    cmpl ${shortcut.Id}, %eax");
                Format($"    jne {next}");
                if (shortcut.Application is { } application)
                {
                    EmitAction(shortcut.Launcher.Handler, "boot_view_press_complete");
                    Format($"    jmp {application.OpenLabel}");
                }
                else
                    Line("    jmp boot_shell_open_settings");
                Format($"{next}:");
            }
            Line("    jmp boot_view_press_complete");

            EmitDesktopShortcutDrag();

            Line(".balign 4");
            Format($"{DesktopShortcutSelection}: .long 0");
            Format($"{DesktopShortcutClickStamp}: .long 0, 0, 0, 0");
        }

        private readonly Dictionary<(WidgetImage Image, int Size), WidgetImage> shortcutImages = [];

        private WidgetImage FitShortcutImage(WidgetImage image, int size)
        {
            if (image.Width <= size && image.Height <= size)
                return image;
            if (shortcutImages.TryGetValue((image, size), out WidgetImage? fitted))
                return fitted;
            byte[] rgba = (byte[])image.BgraPixels.Clone();
            for (int offset = 0; offset < rgba.Length; offset += 4)
                (rgba[offset], rgba[offset + 2]) = (rgba[offset + 2], rgba[offset]);
            fitted = FitWidgetImage(new BootPng(image.Width, image.Height, rgba), size, size);
            shortcutImages.Add((image, size), fitted);
            return fitted;
        }

        private void EmitDesktopShortcutLayouts(string operation, Action<DesktopShortcutLayout> emit)
        {
            string done = $"boot_desktop_shortcut_{operation}_done";
            foreach (DesktopShortcutLayout layout in desktopShortcutLayouts)
            {
                int order = layout.ByName ? 1 : 0;
                string next = FormattableString.Invariant($"boot_desktop_shortcut_{operation}_{layout.Size}_{order}_next");
                Format($"    cmpl ${layout.Size}, {Address(ContextShortcutSizeLabel)}");
                Format($"    jne {next}");
                Format($"    cmpl ${order}, {Address(ContextShortcutSortLabel)}");
                Format($"    jne {next}");
                emit(layout);
                Format($"    jmp {done}");
                Format($"{next}:");
            }
            Format($"{done}:");
        }
    }
}
