namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int ExplorerTabLimit = 4;
        private const int ExplorerTabWidth = 154;
        private const int ExplorerCompactTabWidth = 36;
        private const int ExplorerTabStripWidth = 12 + ExplorerTabLimit * ExplorerTabWidth + 32;
        private const string ExplorerTabCount = "boot_file_explorer_tab_count";
        private const string ExplorerActiveTab = "boot_file_explorer_active_tab";

        private static Bounds ExplorerTab(Bounds title, int width, int index) =>
            new(title.X + 8 + index * width, title.Y + 4, width - 3, Math.Clamp(title.Height - 7, 1, 29));

        private static Bounds ExplorerNewTab(Bounds title, int width, int index)
        {
            Bounds tab = ExplorerTab(title, width, index);
            return tab with { X = tab.X + 2, Width = 28 };
        }

        private static Bounds ExplorerCloseTab(Bounds tab) =>
            new(tab.X + tab.Width - 16, tab.Y, 16, tab.Height);

        private void DrawExplorerTitleTabs(ApplicationView view, Bounds title, FormColors colors, string state, string? widthSource,
            bool inTitleBar = true, int radius = 6, int? letterSpacing = null)
        {
            if (inTitleBar)
                Line("    call boot_file_explorer_refresh");
            int spacing = letterSpacing ?? DefaultLetterSpacing(2);
            string key = "tabs_draw_" + state;
            EmitExplorerTabWidths(view, key, title.Width, widthSource, inTitleBar, DrawTabs);

            void DrawTabs(int width, string layout)
            {
                string end = ExplorerLabel(view, layout + "_end");
                for (int index = 0; index < ExplorerTabLimit; index++)
                {
                    string absent = ExplorerLabel(view, layout + "_absent_" + index);
                    string inactive = ExplorerLabel(view, layout + "_inactive_" + index);
                    string draw = ExplorerLabel(view, layout + "_text_" + index);
                    Bounds tab = ExplorerTab(title, width, index);
                    Format($"    cmpl ${index}, {Address(ExplorerTabCount)}");
                    Format($"    jbe {absent}");
                    Format($"    cmpl ${index}, {Address(ExplorerActiveTab)}");
                    Format($"    jne {inactive}");
                    DrawRoundedRectangle(tab.X, tab.Y, tab.Width, tab.Height, colors.ControlBackground, radius);
                    DrawRectangle(tab.X + 6, tab.Y + Math.Max(0, tab.Height - 2), tab.Width - 12, 2, ExplorerAccent);
                    Line("    call boot_file_explorer_header_identity");
                    Format($"    jmp {draw}");
                    Line($"{inactive}:");
                    Format($"    movl ${index}, %eax");
                    Line("    call boot_file_explorer_tab_name");
                    Line($"{draw}:");
                    Line("    pushl %eax");
                    DrawExplorerKindIcon(view, layout + "_icon_" + index,
                        new Bounds(tab.X + 4, tab.Y, width <= ExplorerCompactTabWidth ? 15 : 24, tab.Height));
                    Line("    popl %eax");
                    int textY = tab.Y + Math.Max(0, (tab.Height - 2 * CellHeight) / 2);
                    if (width > 64)
                    {
                        int nameX = tab.X + 30;
                        DrawExplorerValue("%eax", FormattableString.Invariant($"${nameX}"), textY,
                            colors.TitleBarForeground, TextColumns(tab.Width - 50, 2, spacing), spacing);
                    }
                    Bounds close = ExplorerCloseTab(tab);
                    DrawExplorerText("x", close.X + 3, textY, colors.TitleBarForeground, spacing);
                    string next = ExplorerLabel(view, layout + "_next_" + index);
                    Format($"    jmp {next}");
                    Line($"{absent}:");
                    DrawSystemIcon(ExplorerNewTab(title, width, index), "action-add", colors.TitleBarForeground);
                    Format($"    jmp {end}");
                    Line($"{next}:");
                }
                Line($"{end}:");
            }
        }

        private void EmitExplorerTitleTabClicks(ApplicationView view, Bounds title, ScreenAnchor anchor, string state, string? widthSource,
            bool inTitleBar = true)
        {
            string key = "tabs_click_" + state;
            string outside = ExplorerLabel(view, key + "_outside");
            if (!inTitleBar)
                EmitExplorerBoundsHitTest(view, view.FileExplorerLayout?.Part(ArcticC.Projects.VisualWidgetKind.ExplorerTabs),
                    title, outside, growWidth: true, growHeight: true);
            EmitExplorerTabWidths(view, key, title.Width, widthSource, inTitleBar, TestTabs);
            if (!inTitleBar)
                Line($"{outside}:");

            void TestTabs(int width, string layout)
            {
                string end = ExplorerLabel(view, layout + "_end");
                for (int index = 0; index < ExplorerTabLimit; index++)
                {
                    string absent = ExplorerLabel(view, layout + "_absent_" + index);
                    string tabBody = ExplorerLabel(view, layout + "_tab_" + index);
                    string next = ExplorerLabel(view, layout + "_next_" + index);
                    Bounds tab = ExplorerTab(title, width, index);
                    Format($"    cmpl ${index}, {Address(ExplorerTabCount)}");
                    Format($"    jbe {absent}");
                    Hit(ExplorerCloseTab(tab), tabBody);
                    Format($"    cmpl $1, {Address(ExplorerTabCount)}");
                    string tabClose = ExplorerLabel(view, layout + "_close_" + index);
                    Format($"    jne {tabClose}");
                    EmitExplorerSearchBlur();
                    Line("    call boot_application_close");
                    Line("    jmp boot_view_press_complete");
                    Line($"{tabClose}:");
                    Format($"    movl ${index}, %eax");
                    Line("    call boot_file_explorer_close_tab");
                    Finish();
                    Line($"{tabBody}:");
                    Hit(tab, next);
                    Format($"    movl ${index}, %eax");
                    Line("    call boot_file_explorer_select_tab");
                    Finish();
                    Line($"{absent}:");
                    Hit(ExplorerNewTab(title, width, index), end);
                    Line("    call boot_file_explorer_add_tab");
                    Finish();
                    Line($"{next}:");
                }
                Line($"{end}:");
            }

            void Hit(Bounds bounds, string ifOutside)
            {
                if (inTitleBar)
                    EmitHitTest(bounds, ifOutside, anchor);
                else
                    EmitExplorerBoundsHitTest(view, view.FileExplorerLayout?.Part(ArcticC.Projects.VisualWidgetKind.ExplorerTabs),
                        bounds, ifOutside);
            }

            void Finish()
            {
                Format($"    call {ExplorerLabel(view, "tab_changed")}");
                Line("    jmp boot_view_press_complete");
            }
        }

        private void EmitExplorerTabWidths(ApplicationView view, string key, int referenceWidth, string? widthSource, bool inTitleBar,
            Action<int, string> generate)
        {
            int margin = ExplorerTabStripWidth - ExplorerTabLimit * ExplorerTabWidth;
            if (inTitleBar)
                margin += 3 * (FormControlWidth + FormControlGap) + 10;
            if (widthSource is null && referenceWidth >= ExplorerTabLimit * ExplorerTabWidth + margin)
            {
                generate(ExplorerTabWidth, key);
                return;
            }
            string compact = ExplorerLabel(view, key + "_compact");
            string done = ExplorerLabel(view, key + "_done");
            Format($"    movl {Address(ExplorerTabCount)}, %ecx");
            Format($"    imull ${ExplorerTabWidth}, %ecx");
            Format($"    addl ${margin}, %ecx");
            if (widthSource is null)
            {
                Format($"    cmpl ${referenceWidth}, %ecx");
                Format($"    jg {compact}");
            }
            else
            {
                Format($"    cmpl %ecx, {Address(widthSource)}");
                Format($"    jl {compact}");
            }
            generate(ExplorerTabWidth, key + "_wide");
            Format($"    jmp {done}");
            Line($"{compact}:");
            int compactWidth = inTitleBar ? ExplorerCompactTabWidth :
                Math.Clamp((referenceWidth - 12) / ExplorerTabLimit, ExplorerCompactTabWidth, ExplorerTabWidth);
            generate(compactWidth, key + "_narrow");
            Line($"{done}:");
        }

        private void DrawExplorerKindIcon(ApplicationView view, string key, Bounds box)
        {
            string drawEnd = ExplorerLabel(view, key + "_drawn");
            foreach ((string kind, string icon) in new[]
            {
                ("FS_DIRECTORY", "files"), ("EXPLORER_KIND_PACKAGE", "apps"), ("EXPLORER_KIND_IMAGE", "images"),
            })
            {
                string next = ExplorerLabel(view, key + "_after_" + kind);
                Format($"    cmpl ${kind}, %edx");
                Format($"    jne {next}");
                DrawIcon(icon);
                Format($"    jmp {drawEnd}");
                Line($"{next}:");
            }
            DrawIcon("note");
            Line($"{drawEnd}:");

            void DrawIcon(string name)
            {
                WidgetImage icon = GetBuiltInIcon(name, size: Math.Min(box.Width, box.Height));
                DrawWidgetImage(icon, box.X, box.Y, box.Width, box.Height);
            }
        }

        private int explorerTitleUpdateIndex;

        private void EmitExplorerTitleRefresh(ApplicationView view)
        {
            if (!view.IsForm || view.FileExplorerLayout is { IsComposed: true })
                return;
            string key = "title_refresh_" + explorerTitleUpdateIndex++;
            string normal = ExplorerLabel(view, key + "_normal");
            string done = ExplorerLabel(view, key + "_done");
            Format($"    cmpl $0, {Address(view.FormMaximizedLabel)}");
            Format($"    je {normal}");
            EmitRegionUpdate(new Bounds(0, 0, ExplorerTabStripWidth, FormHeaderHeight), anchor: ScreenAnchor.TopLeft);
            Format($"    jmp {done}");
            Line($"{normal}:");
            EmitRegionUpdate(new Bounds(view.Bounds.X, view.Bounds.Y, ExplorerTabStripWidth, FormHeaderHeight),
                anchor: view.IsManagedWindow ? ScreenAnchor.Application : view.Anchor);
            Line($"{done}:");
        }

        private void EmitExplorerTabActions(ApplicationView view)
        {
            string changed = ExplorerLabel(view, "tab_changed");
            string done = ExplorerLabel(view, "tab_no_change");
            Line($"{changed}:");
            Line("    testl %eax, %eax");
            Format($"    jz {done}");
            EmitExplorerSearchBlur();
            Format($"    movl $0, {Address(ExplorerActionStatus)}");
            Line("    call boot_file_explorer_report_directory");
            Serial("boot_explorer_tabs_changed_text", "GUI explorer tabs changed\n");
            Line("    jmp boot_view_redraw_scene");
            Line($"{done}:");
            Line("    ret");
            EmitText("boot_explorer_tabs_changed_text", "GUI explorer tabs changed\n");
        }

        private void EmitExplorerTabKeys(ApplicationView view)
        {
            string close = ExplorerLabel(view, "tabs_key_close");
            string next = ExplorerLabel(view, "tabs_key_next");
            string previous = ExplorerLabel(view, "tabs_key_previous");
            string select = ExplorerLabel(view, "tabs_key_select");
            string finish = ExplorerLabel(view, "tabs_key_finish");
            string done = ExplorerLabel(view, "tabs_key_done");
            Line("    cmpl $0x120074, %edx"); // Ctrl+T
            Format($"    jne {close}");
            Line("    call boot_file_explorer_add_tab");
            Format($"    jmp {finish}");
            Line($"{close}:");
            Line("    cmpl $0x120077, %edx"); // Ctrl+W
            Format($"    jne {next}");
            Format($"    cmpl $1, {Address(ExplorerTabCount)}");
            string tabClose = ExplorerLabel(view, "tabs_key_close_one_of_many");
            Format($"    jne {tabClose}");
            EmitExplorerSearchBlur();
            Line("    call boot_application_close");
            Line("    jmp boot_view_key_complete");
            Line($"{tabClose}:");
            Format($"    movl {Address(ExplorerActiveTab)}, %eax");
            Line("    call boot_file_explorer_close_tab");
            Format($"    jmp {finish}");
            Line($"{next}:");
            Line("    cmpl $0x120009, %edx"); // Ctrl+Tab
            Format($"    jne {previous}");
            Format($"    movl {Address(ExplorerActiveTab)}, %eax");
            Line("    incl %eax");
            Format($"    cmpl {Address(ExplorerTabCount)}, %eax");
            Format($"    jb {select}");
            Line("    xorl %eax, %eax");
            Format($"    jmp {select}");
            Line($"{previous}:");
            Line("    cmpl $0x120109, %edx"); // Ctrl+Shift+Tab
            Format($"    jne {done}");
            Format($"    movl {Address(ExplorerActiveTab)}, %eax");
            Line("    testl %eax, %eax");
            Format($"    cmovz {Address(ExplorerTabCount)}, %eax");
            Line("    decl %eax");
            Line($"{select}:");
            Line("    call boot_file_explorer_select_tab");
            Line($"{finish}:");
            Format($"    call {ExplorerLabel(view, "tab_changed")}");
            Line("    jmp boot_view_key_complete");
            Line($"{done}:");
        }
    }
}
