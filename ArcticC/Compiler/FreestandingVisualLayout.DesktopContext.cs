namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int ContextPanelWidth = 332;
        private const int ContextPanelMargin = 8;
        private const int ContextRowTop = 44;
        private const int ContextRowHeight = 42;
        private const int ContextTextColor = 0xDDEEF4;
        private const int ContextMutedColor = 0x8CB9C3;
        private const int ContextAccentColor = 0x66D2C0;
        private const string ContextPageLabel = "boot_desktop_context_page";
        private const string ContextXLabel = "boot_desktop_context_x";
        private const string ContextYLabel = "boot_desktop_context_y";
        private const string ContextShortcutSizeLabel = "boot_desktop_shortcut_size";
        private const string ContextShortcutVisibleLabel = "boot_desktop_shortcut_visible";
        private const string ContextShortcutSortLabel = "boot_desktop_shortcut_sort";
        private const string ContextWallpaperLabel = "boot_desktop_context_wallpaper";
        private const string ContextWallpaperColorsLabel = "boot_desktop_context_wallpaper_colors";
        private const string ContextOpenedMessage = "GUI desktop context opened\n";
        private const string ContextClosedMessage = "GUI desktop context closed\n";
        private const string ContextRefreshedMessage = "GUI desktop refreshed\n";
        private const string ContextChangedMessage = "GUI desktop preference changed\n";

        private DesktopScene? contextDesktop;
        private DesktopContextPanel[] contextPanels = [];
        private int contextPanelHeight;
        private bool ContextDesktopEnabled => contextDesktop?.ContextMenu == true;

        private enum DesktopContextPage { Main = 1, View, Sort, Wallpaper, More }
        private enum DesktopContextAction { Page, Launch, Refresh, Set, Toggle }
        private sealed record DesktopContextItem(string Text, DesktopContextAction Action,
            string? Target = null, int Value = 0, int? Color = null);
        private sealed record DesktopContextPanel(DesktopContextPage Page, string Title, DesktopContextItem[] Items)
        {
            internal int Height => ContextRowTop + Items.Length * ContextRowHeight + ContextPanelMargin;
            internal string DrawLabel => ContextLabel(Page, "draw");
            internal string HitLabel => ContextLabel(Page, "hit");
        }

        private void DrawDesktopContextBackground(DesktopScene desktop)
        {
            contextDesktop = desktop;
            SetOrigin(null, null);
            if (!ContextDesktopEnabled)
            {
                DrawProjectWallpaper(desktop);
                return;
            }

            contextPanels = PrepareDesktopContextPanels(desktop.Background, desktop.BackgroundImage is not null);
            contextPanelHeight = contextPanels.Max(panel => panel.Height);
            if (ScreenHeight - desktop.Taskbar.Height < contextPanelHeight + 2 * ContextPanelMargin)
                throw new NativeCompilationException("The desktop work area is too short for the context menu.");

            Format($"    movl {Address(ContextWallpaperLabel)}, %eax");
            bool hasProjectWallpaper = desktop.BackgroundImage is not null || desktop.WallpaperAnimation is not null;
            if (hasProjectWallpaper)
            {
                Line("    testl %eax, %eax");
                Line("    jnz .Ldesktop_wallpaper_solid");
                DrawProjectWallpaper(desktop);
                Line("    jmp .Ldesktop_wallpaper_done");
                Line(".Ldesktop_wallpaper_solid:");
            }
            Format($"    pushl {Address(ContextWallpaperColorsLabel)}(,%eax,4)");
            Format($"    pushl {Address("boot_gui_height")}");
            DrawScreenWidth(y: 0);
            if (hasProjectWallpaper)
                Line(".Ldesktop_wallpaper_done:");
        }

        private void DrawProjectWallpaper(DesktopScene desktop)
        {
            if (desktop.BackgroundImage is { } image)
                DrawDesktopWallpaper(image);
            else
                DrawScreenBackground(desktop.Background);
            if (desktop.WallpaperAnimation is not null)
                DrawWallpaperAnimation();
        }

        private DesktopContextPanel[] PrepareDesktopContextPanels(int background, bool hasWallpaper)
        {
            var main = new List<DesktopContextItem>();
            if (applicationViews.Count != 0)
            {
                main.Add(ContextPage("Pogled", DesktopContextPage.View));
                main.Add(ContextPage("Razvrsti po", DesktopContextPage.Sort));
            }
            main.Add(new DesktopContextItem("Osveži", DesktopContextAction.Refresh));
            AddApplication(main, "Novo", "namizje-novo.arcticui");
            AddApplication(main, "Nastavitve zaslona", "nastavitve.arcticui");
            main.Add(ContextPage("Prilagodi", DesktopContextPage.Wallpaper));
            main.Add(new DesktopContextItem(hasTerminal ? "Odpri Terminal" : "Odpri sistemsko konzolo", DesktopContextAction.Launch,
                "boot_shell_open_settings"));
            var more = new List<DesktopContextItem>();
            AddApplication(more, "Datoteke", "datoteke.arcticui");
            AddApplication(more, "Diagnostika", "diagnostika.arcticui");
            AddApplication(more, "O sistemu", "o-sistemu.arcticui");
            if (more.Count != 0)
            {
                main.Add(ContextPage("Več možnosti", DesktopContextPage.More));
                more.Add(ContextPage("Nazaj", DesktopContextPage.Main));
            }

            var panels = new List<DesktopContextPanel>
            {
                new(DesktopContextPage.Main, "Namizje", main.ToArray()),
                new(DesktopContextPage.Wallpaper, "Ozadje namizja", [
                    ContextSetting(hasWallpaper ? "Slika iz projekta" : "Barva iz projekta", ContextWallpaperLabel, 0,
                        hasWallpaper ? null : background),
                    ContextSetting("Arktično morje", ContextWallpaperLabel, 1, 0x114C5C),
                    ContextSetting("Polarna noč", ContextWallpaperLabel, 2, 0x262F58),
                    ContextSetting("Severni gozd", ContextWallpaperLabel, 3, 0x204436),
                    ContextPage("Nazaj", DesktopContextPage.Main),
                ]),
            };
            if (applicationViews.Count != 0)
            {
                panels.Add(new DesktopContextPanel(DesktopContextPage.View, "Pogled", [
                    ContextSetting("Majhne bližnjice", ContextShortcutSizeLabel, 0),
                    ContextSetting("Srednje bližnjice", ContextShortcutSizeLabel, 1),
                    ContextSetting("Velike bližnjice", ContextShortcutSizeLabel, 2),
                    new("Pokaži bližnjice", DesktopContextAction.Toggle, ContextShortcutVisibleLabel, 1),
                    ContextPage("Nazaj", DesktopContextPage.Main),
                ]));
                panels.Add(new DesktopContextPanel(DesktopContextPage.Sort, "Razvrsti po", [
                    ContextSetting("Vrstni red menija Start", ContextShortcutSortLabel, 0),
                    ContextSetting("Ime", ContextShortcutSortLabel, 1),
                    ContextPage("Nazaj", DesktopContextPage.Main),
                ]));
            }
            if (more.Count != 0)
                panels.Add(new DesktopContextPanel(DesktopContextPage.More, "Več možnosti", more.ToArray()));
            return panels.ToArray();

            void AddApplication(List<DesktopContextItem> items, string caption, string route)
            {
                if (FindBuiltInView(route) is { } application)
                    items.Add(new DesktopContextItem(caption, DesktopContextAction.Launch, application.OpenLabel));
            }
        }

        private static DesktopContextItem ContextPage(string text, DesktopContextPage page) =>
            new(text, DesktopContextAction.Page, Value: (int)page);

        private static DesktopContextItem ContextSetting(string text, string label, int value, int? color = null) =>
            new(text, DesktopContextAction.Set, label, value, color);

        private static string ContextLabel(DesktopContextPage page, string part) =>
            FormattableString.Invariant($"boot_desktop_context_{(int)page}_{part}");

        private static Bounds DesktopContextRow(int row) =>
            new(8, ContextRowTop + row * ContextRowHeight, ContextPanelWidth - 16, ContextRowHeight);

        private void DrawDesktopContextOverlay()
        {
            if (!ContextDesktopEnabled)
                return;

            const string complete = "boot_desktop_context_draw_complete";
            Format($"    cmpl $0, {Address(ContextPageLabel)}");
            Format($"    je {complete}");
            Line("    call boot_desktop_context_clamp");
            SetOrigin(ContextXLabel, ContextYLabel);
            foreach (DesktopContextPanel panel in contextPanels)
            {
                Format($"    cmpl ${(int)panel.Page}, {Address(ContextPageLabel)}");
                Format($"    jne {panel.DrawLabel}");
                DrawDesktopContextPanel(panel);
                Format($"    jmp {complete}");
                Format($"{panel.DrawLabel}:");
            }
            Format($"{complete}:");
        }

        private void DrawDesktopContextPanel(DesktopContextPanel panel)
        {
            DrawRoundedRectangle(0, 0, ContextPanelWidth, panel.Height, 0x437083, 15);
            DrawRoundedRectangle(1, 1, ContextPanelWidth - 2, panel.Height - 2, 0x142C3B, 14);
            DrawText(panel.Title, 14, ContextAccentColor, 2, "$20");
            DrawRectangle(17, 36, ContextPanelWidth - 34, 1, 0x315367);

            for (int row = 0; row < panel.Items.Length; row++)
            {
                DesktopContextItem item = panel.Items[row];
                Bounds bounds = DesktopContextRow(row);
                int textY = bounds.Y + (bounds.Height - CellHeight * 2) / 2;
                if (item.Action is DesktopContextAction.Set or DesktopContextAction.Toggle)
                {
                    string notSelected = ContextLabel(panel.Page, $"draw_unselected_{row}");
                    Format($"    cmpl ${item.Value}, {Address(item.Target!)}");
                    Format($"    jne {notSelected}");
                    DrawRoundedRectangle(bounds.X + 3, bounds.Y + 2, bounds.Width - 6, bounds.Height - 4, 0x234B57, 8);
                    DrawRoundedRectangle(bounds.X + 9, bounds.Y + 17, 8, 8, ContextAccentColor, 4);
                    Format($"{notSelected}:");
                }

                DrawText(item.Text, textY, ContextTextColor, 2, "$38");
                if (item.Action == DesktopContextAction.Page && item.Value != (int)DesktopContextPage.Main)
                    DrawText(">", textY, ContextMutedColor, 2, "$301");
                if (item.Color is int color)
                {
                    DrawRoundedRectangle(289, bounds.Y + 10, 26, 22, 0x75939C, 5);
                    DrawRoundedRectangle(291, bounds.Y + 12, 22, 18, color, 3);
                }
            }
        }

        private void EmitDesktopContextEventDispatch()
        {
            if (!ContextDesktopEnabled && !HasExplorerContext)
                Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("    cmpl $5, %eax");
            Line("    je boot_desktop_context_right_press");
            Line("    cmpl $6, %eax");
            Line("    je boot_desktop_context_right_release");
            if (!ContextDesktopEnabled && !HasExplorerContext)
                Line(".endif");
        }

        private void EmitDesktopContextLeftClick()
        {
            if (!ContextDesktopEnabled)
                return;

            const string next = "boot_desktop_context_after_hit";
            Format($"    cmpl $0, {Address(ContextPageLabel)}");
            Format($"    je {next}");
            Format($"    subl {Address(ContextXLabel)}, %eax");
            Format($"    subl {Address(ContextYLabel)}, %edx");
            foreach (DesktopContextPanel panel in contextPanels)
            {
                Format($"    cmpl ${(int)panel.Page}, {Address(ContextPageLabel)}");
                Format($"    jne {panel.HitLabel}");
                for (int row = 0; row < panel.Items.Length; row++)
                {
                    string outside = ContextLabel(panel.Page, $"miss_{row}");
                    EmitDesktopContextHitTest(DesktopContextRow(row), outside);
                    EmitDesktopContextItemAction(panel.Items[row]);
                    Format($"{outside}:");
                }
                EmitDesktopContextHitTest(new Bounds(0, 0, ContextPanelWidth, panel.Height), "boot_desktop_context_click_close");
                Line("    jmp boot_view_press_complete");
                Format($"{panel.HitLabel}:");
            }
            Line("    jmp boot_desktop_context_click_close");
            Format($"{next}:");
        }

        private void EmitDesktopContextHitTest(Bounds bounds, string outside)
        {
            Format($"    cmpl ${bounds.X}, %eax");
            Format($"    jl {outside}");
            Format($"    cmpl ${bounds.X + bounds.Width}, %eax");
            Format($"    jge {outside}");
            Format($"    cmpl ${bounds.Y}, %edx");
            Format($"    jl {outside}");
            Format($"    cmpl ${bounds.Y + bounds.Height}, %edx");
            Format($"    jge {outside}");
        }

        private void EmitDesktopContextItemAction(DesktopContextItem item)
        {
            switch (item.Action)
            {
                case DesktopContextAction.Page:
                    Format($"    movl ${item.Value}, {Address(ContextPageLabel)}");
                    Line("    call boot_desktop_context_redraw");
                    Line("    jmp boot_view_press_complete");
                    break;
                case DesktopContextAction.Launch:
                    Line("    call boot_desktop_context_close");
                    Format($"    jmp {item.Target}");
                    break;
                case DesktopContextAction.Refresh:
                    Line("    jmp boot_desktop_context_refresh");
                    break;
                case DesktopContextAction.Set:
                    Format($"    movl ${item.Value}, {Address(item.Target!)}");
                    Line("    jmp boot_desktop_context_changed");
                    break;
                case DesktopContextAction.Toggle:
                    Format($"    xorl $1, {Address(item.Target!)}");
                    Line("    jmp boot_desktop_context_changed");
                    break;
            }
        }

        private void EmitDesktopContextKeys()
        {
            if (!ContextDesktopEnabled)
                return;

            Format($"    cmpl $0, {Address(ContextPageLabel)}");
            Line("    je boot_desktop_context_after_keys");
            Line("    cmpl $27, %edx");
            Line("    jne boot_view_key_complete");
            Line("    call boot_desktop_context_close");
            Line("    jmp boot_view_key_complete");
            Line("boot_desktop_context_after_keys:");
        }

        private void EmitDesktopContextActions()
        {
            if (!ContextDesktopEnabled && !HasExplorerContext)
                Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("boot_desktop_context_right_press:");
            if (ContextDesktopEnabled)
                EmitDesktopPointerPress();
            EmitExplorerRightPress();
            if (ContextDesktopEnabled)
                EmitOpenDesktopContext();
            Line("boot_desktop_context_right_press_complete:");
            Line("    call boot_view_refresh_display");
            EmitInputAck('Q');
            Line("    jmp boot_view_poll");

            Line("boot_desktop_context_right_release:");
            Line("    call boot_view_refresh_display");
            EmitInputAck('U');
            Line("    jmp boot_view_poll");
            if (!ContextDesktopEnabled)
            {
                if (!HasExplorerContext)
                    Line(".endif");
                return;
            }

            Line("boot_desktop_context_click_close:");
            Line("    call boot_desktop_context_close");
            Line("    jmp boot_view_press_complete");
            Line("boot_desktop_context_close:");
            Format($"    movl $0, {Address(ContextPageLabel)}");
            Line("    call boot_desktop_context_redraw");
            Serial("boot_desktop_context_closed_text", ContextClosedMessage);
            Line("    ret");

            Line("boot_desktop_context_refresh:");
            Serial("boot_desktop_context_refreshed_text", ContextRefreshedMessage);
            Line("    jmp boot_desktop_context_redraw_desktop");
            Line("boot_desktop_context_changed:");
            Serial("boot_desktop_context_changed_text", ContextChangedMessage);
            Line("boot_desktop_context_redraw_desktop:");
            Format($"    movl $0, {Address(ContextPageLabel)}");
            Line("    call boot_view_redraw_scene");
            Line("    jmp boot_view_press_complete");

            EmitDesktopContextPosition();
            updateBufferBytes = Math.Max(updateBufferBytes, ContextPanelWidth * contextPanelHeight * sizeof(int));
            Line("boot_desktop_context_redraw:");
            Push(contextPanelHeight, ContextPanelWidth);
            Format($"    pushl {Address(ContextYLabel)}");
            Format($"    pushl {Address(ContextXLabel)}");
            Line("    call boot_gui_update_begin");
            Line("    addl $16, %esp");
            Line("    call boot_view_paint_scene");
            Line("    jmp boot_gui_update_end");
        }

        private void EmitOpenDesktopContext()
        {
            const string complete = "boot_desktop_context_right_press_complete";
            const string open = "boot_desktop_context_open";
            const string workspaceClick = "boot_desktop_context_workspace_click";
            EmitDesktopContextBlockIf("boot_shell_menu_open");
            if (!HasManagedTerminal)
                EmitDesktopContextBlockIf("boot_shell_settings_open");
            if (contextDesktop?.HasDesktopFiles == true)
                EmitDesktopContextBlockIf("boot_desktop_folder_browser");
            if (HasWindowManager)
            {
                foreach (ApplicationView view in applicationViews)
                {
                    if (!view.IsManagedWindow)
                    {
                        Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                        Format($"    je {complete}");
                    }
                    if (view.HasManagedTabs)
                        EmitDesktopContextBlockIf(view.ManagedPendingLabel);
                }
                if (applicationViews.Any(view => view.HasFileDialogs))
                    EmitDesktopContextBlockIf(FileDialogModeLabel);
                Line("    call boot_app_window_at");
                Line("    testl %eax, %eax");
                Format($"    jnz {complete}");
            }
            else if (applicationViews.Count != 0)
                EmitDesktopContextBlockIf("boot_application_active");
            if (desktopClock is not null)
                EmitDesktopContextBlockIf("boot_calendar_open");

            Format($"    movl {Address("boot_gui_height")}, %eax");
            Format($"    subl ${contextDesktop!.Taskbar.Height}, %eax");
            Format($"    cmpl %eax, {Address("boot_gui_mouse_y")}");
            Format($"    jl {workspaceClick}");
            Format($"    cmpl $0, {Address(ContextPageLabel)}");
            Format($"    je {complete}");
            Line("    call boot_desktop_context_close");
            Format($"    jmp {complete}");
            Format($"{workspaceClick}:");
            Format($"    cmpl $0, {Address(ContextPageLabel)}");
            Format($"    je {open}");
            Line("    call boot_desktop_context_close");
            Format($"{open}:");
            Format($"    movl {Address("boot_gui_mouse_x")}, %eax");
            Format($"    movl %eax, {Address(ContextXLabel)}");
            Format($"    movl {Address("boot_gui_mouse_y")}, %eax");
            Format($"    movl %eax, {Address(ContextYLabel)}");
            Format($"    movl ${(int)DesktopContextPage.Main}, {Address(ContextPageLabel)}");
            Line("    call boot_desktop_context_clamp");
            Line("    call boot_desktop_context_redraw");
            Serial("boot_desktop_context_opened_text", ContextOpenedMessage);

            void EmitDesktopContextBlockIf(string state)
            {
                Format($"    cmpl $0, {Address(state)}");
                Format($"    jne {complete}");
            }
        }

        private void EmitDesktopContextPosition()
        {
            Line("boot_desktop_context_clamp:");
            Format($"    movl ${ContextPanelMargin}, %edx");
            Clamp("boot_gui_width", ContextXLabel, ContextPanelWidth);
            Clamp("boot_gui_height", ContextYLabel, contextPanelHeight + contextDesktop!.Taskbar.Height);
            Line("    ret");

            void Clamp(string size, string position, int extent)
            {
                Format($"    movl {Address(size)}, %ecx");
                Format($"    subl ${extent + ContextPanelMargin}, %ecx");
                Format($"    movl {Address(position)}, %eax");
                Line("    cmpl %ecx, %eax");
                Line("    cmovgl %ecx, %eax");
                Line("    cmpl %edx, %eax");
                Line("    cmovll %edx, %eax");
                Format($"    movl %eax, {Address(position)}");
            }
        }

        private void EmitDesktopContextData()
        {
            if (!ContextDesktopEnabled)
                return;

            Line(".balign 4");
            EmitContextNumber(ContextPageLabel, 0);
            EmitContextNumber(ContextXLabel, 0);
            EmitContextNumber(ContextYLabel, 0);
            EmitContextNumber(ContextShortcutSizeLabel, 1);
            EmitContextNumber(ContextShortcutVisibleLabel, contextDesktop?.ShowShortcuts == false ? 0 : 1);
            EmitContextNumber(ContextShortcutSortLabel, 0);
            EmitContextNumber(ContextWallpaperLabel, 0);
            Format($"{ContextWallpaperColorsLabel}:");
            foreach (DesktopContextItem item in contextPanels.Single(panel => panel.Page == DesktopContextPage.Wallpaper).Items)
            {
                if (item.Target == ContextWallpaperLabel)
                    Format($"    .long {item.Color ?? contextDesktop!.Background}");
            }
            EmitText("boot_desktop_context_opened_text", ContextOpenedMessage);
            EmitText("boot_desktop_context_closed_text", ContextClosedMessage);
            EmitText("boot_desktop_context_refreshed_text", ContextRefreshedMessage);
            EmitText("boot_desktop_context_changed_text", ContextChangedMessage);

            void EmitContextNumber(string label, int value)
            {
                Format($"{label}:");
                Format($"    .long {value}");
            }
        }
    }
}
