using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ExplorerDetailsVisible = "boot_file_explorer_details_visible";
        private const int ExplorerAccent = 0x7AD8C5;
        private static readonly string[] ExplorerColumnNames = ["Ime", "Datum spremembe", "Vrsta", "Velikost"];

        private static int[] ExplorerColumnXs(FileExplorerGeometry grid)
        {
            var (modified, kind, size) = grid.ItemColumns;
            return [grid.Items.X + 10, modified, kind, size, grid.Items.X + grid.Items.Width];
        }

        private void DrawExplorerColumnHeaders(ApplicationView view, FileExplorerGeometry grid, int foreground, int spacing)
        {
            if (!grid.HasDetailColumns)
            {
                DrawExplorerText("Ime", grid.Items.X + 10, grid.Items.Y + 4, foreground, spacing);
                return;
            }
            int[] columns = ExplorerColumnXs(grid);
            string namesOnly = ExplorerLabel(view, "column_names_only");
            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, grid.PaneWidget(tree: false));
            for (int index = 0; index < ExplorerColumnNames.Length; index++)
            {
                if (index == 0)
                {
                    DrawColumn(index);
                    Format($"    cmpl ${ExplorerDetailsView}, {Address(ExplorerViewMode)}");
                    Format($"    jne {namesOnly}");
                }
                else
                    WithExplorerWidthShift(live, () => DrawColumn(index));
            }
            Line($"{namesOnly}:");

            void DrawColumn(int index)
            {
                int x = columns[index];
                int width = columns[index + 1] - x;
                string end = ExplorerLabel(view, $"sort_underline_{index}");
                string descent = ExplorerLabel(view, $"sort_descent_{index}");
                if (index != 0)
                    DrawRectangle(x - 7, grid.Items.Y + 3, 1, 18, ExplorerMix(0x244550, foreground, 30));
                DrawExplorerText(ExplorerColumnNames[index], x, grid.Items.Y + 4, foreground, spacing);
                Format($"    cmpl ${index + 1}, {Address("boot_file_explorer_sort_column")}");
                Format($"    jne {end}");
                int markerX = x + width / 2 - 7;
                Format($"    cmpl $0, {Address("boot_file_explorer_sort_descending")}");
                Format($"    jne {descent}");
                DrawRectangle(markerX, grid.Items.Y + 21, 14, 2, ExplorerAccent);
                DrawRectangle(markerX + 5, grid.Items.Y + 19, 4, 2, ExplorerAccent);
                Format($"    jmp {end}");
                Line($"{descent}:");
                DrawRectangle(markerX, grid.Items.Y + 19, 14, 2, ExplorerAccent);
                DrawRectangle(markerX + 5, grid.Items.Y + 21, 4, 2, ExplorerAccent);
                Line($"{end}:");
            }
        }

        private void DrawExplorerBreadcrumbs(ApplicationView view, FileExplorerGeometry grid, int background, int foreground,
            int spacing, int radius)
        {
            Bounds path = grid.Path;
            string end = ExplorerLabel(view, "breadcrumb_end");
            Widget? part = grid.Part(VisualWidgetKind.ExplorerPath);
            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, part);
            DrawExplorerSurface(path, background, radius, live);
            for (int index = 0; index <= 3; index++)
            {
                Bounds segment = grid.Breadcrumb(index);
                if (segment.Width <= 0)
                    continue;
                Format($"    movl ${index}, %eax");
                Line("    call boot_file_explorer_breadcrumb_name");
                Line("    testl %eax, %eax");
                Format($"    jz {end}");
                int start = segment.X + (index == 0 ? 12 : 17);
                if (index != 0)
                {
                    Line("    pushl %eax");
                    DrawText(">", segment.Y + Math.Max(0, (segment.Height - CellHeight) / 2), ExplorerAccent, 1,
                        FormattableString.Invariant($"${segment.X + 1}"));
                    Line("    popl %eax");
                }
                DrawExplorerValue("%eax", FormattableString.Invariant($"${start}"), segment.Y + Math.Max(0, (segment.Height - 2 * CellHeight) / 2),
                    foreground, TextColumns(segment.X + segment.Width - start - 4, 2, spacing), spacing);
                iconHints.Add(new IconHint(segment, index == 0 ? "Korenska mapa" : "Odpri mapo iz poti",
                    view.Anchor, HintScope.Application, view, ExplorerPart: part));
            }
            Line($"{end}:");
        }

        private void DrawExplorerToolbar(ApplicationView view, FileExplorerGeometry grid, int active, int disabled, int foreground,
            int spacing)
        {
            DrawExplorerButton(view, grid.Refresh, "refresh", "action-refresh", active, disabled, foreground, JumpUnlessMounted("refresh"),
                grid.Button(VisualExplorerAction.Refresh), hint: "Osveži prikaz");
            DrawExplorerButton(view, grid.Rename, "rename", "action-rename", active, disabled, foreground, () =>
            {
                Line("    call boot_file_explorer_properties");
                Line("    testl %eax, %eax");
                Format($"    jz {ExplorerLabel(view, "rename_disabled")}");
                Line("    cmpl $1, (%eax)");
                Format($"    je {ExplorerLabel(view, "rename_disabled")}");
            }, grid.Button(VisualExplorerAction.Rename), hint: "Preimenuj izbrani vnos");
            DrawExplorerButton(view, grid.New, "new", "action-add", active, disabled, foreground, JumpUnlessMounted("new"),
                grid.Button(VisualExplorerAction.New), "Novo", "Ustvari datoteko ali mapo");
            DrawExplorerButton(view, grid.Sort, "sort", "action-sort", active, disabled, foreground,
                part: grid.Button(VisualExplorerAction.Sort), caption: "Razvrsti");
            DrawExplorerButton(view, grid.View, "view", "action-grid", active, disabled, foreground,
                part: grid.Button(VisualExplorerAction.View), caption: grid.View.Width > 34 ? "Pogled" : "", hint: "Način prikaza");
            DrawExplorerButton(view, grid.Details, "details", "action-info", active, disabled, foreground,
                part: grid.Button(VisualExplorerAction.Details), caption: "Podrobnosti");
            string end = ExplorerLabel(view, "details_draw_end");
            if (grid.Details.Width > 0)
            {
                Format($"    cmpl $0, {Address(ExplorerDetailsVisible)}");
                Format($"    je {end}");
                ExplorerLiveBounds? detailsButton = ExplorerPartLiveBounds(view, grid.Button(VisualExplorerAction.Details));
                Bounds indicator = new(grid.Details.X + 8, grid.Details.Y + grid.Details.Height - 3,
                    Math.Max(0, grid.Details.Width - 16), 2);
                DrawExplorerWithin(grid.Details, () =>
                {
                    string origin = Address("boot_gui_origin_y");
                    if (detailsButton?.HeightGrowth is { } height)
                    {
                        Format($"    pushl {origin}");
                        Format($"    movl {Address(height)}, %ecx");
                        Format($"    addl %ecx, {origin}");
                    }
                    DrawExplorerSurface(indicator, ExplorerAccent, 0, detailsButton, growHeight: false);
                    if (detailsButton?.HeightGrowth is not null)
                        Format($"    popl {origin}");
                }, detailsButton);
            }
            Bounds details = grid.DetailsBar;
            Widget? detailPart = grid.Part(VisualWidgetKind.ExplorerDetails);
            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, detailPart);
            DrawExplorerWithin(details, () =>
            {
                int textColor = detailPart?.Foreground ?? foreground;
                int letters = detailPart?.PreferredLetterSpacing ?? spacing;
                int textY = details.Y + Math.Max(0, (details.Height - 2 * CellHeight) / 2);
                DrawExplorerSurface(details, detailPart?.Background ?? disabled, detailPart?.CornerRadius ?? 6, live);
                Line("    call boot_file_explorer_properties");
                Line("    testl %eax, %eax");
                string selected = ExplorerLabel(view, "details_selected");
                string contentDone = ExplorerLabel(view, "details_content_done");
                Format($"    jnz {selected}");
                DrawExplorerText("Izberi mapo ali datoteko za podrobnosti.", details.X + 12, textY, textColor, letters);
                Format($"    jmp {contentDone}");
                Line($"{selected}:");
                int valueX = details.X + 60;
                int right = details.X + details.Width;
                if (grid.Properties.Width > 0 && textY >= grid.Properties.Y - 2 * CellHeight &&
                    textY < grid.Properties.Y + grid.Properties.Height && grid.Properties.X > valueX)
                    right = Math.Min(right, grid.Properties.X);
                DrawExplorerValue("%eax", FormattableString.Invariant($"${valueX}"), textY,
                    textColor, TextColumns(right - valueX - 12, 2, letters), letters);
                DrawExplorerText("Pot", details.X + 12, textY, ExplorerAccent, letters);
                Line($"{contentDone}:");
            }, live);
            if (grid.Properties.Width != 0)
            {
                Line("    call boot_file_explorer_properties");
                Line("    testl %eax, %eax");
                Format($"    jz {end}");
                DrawExplorerButton(view, grid.Properties, "properties", null, active, disabled, foreground,
                    part: grid.Button(VisualExplorerAction.Properties), caption: "Lastnosti");
            }
            Line($"{end}:");

            Action JumpUnlessMounted(string key) => () =>
            {
                Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
                Format($"    jne {ExplorerLabel(view, key + "_disabled")}");
            };
        }

        private void EmitExplorerToolbarClicks(ApplicationView view, FileExplorerGeometry grid, string navigate, string redraw, string cancel)
        {
            HitButton(VisualExplorerAction.Refresh, grid.Refresh, () =>
            {
                Line("    movl $EXPLORER_REFRESH, %eax");
                Line("    call boot_file_explorer_action");
                Format($"    jmp {redraw}");
            });
            HitButton(VisualExplorerAction.New, grid.New, () => OpenToolbarMenu(ExplorerPopup.New));
            HitButton(VisualExplorerAction.Sort, grid.Sort, () => OpenToolbarMenu(ExplorerPopup.Sort));
            HitButton(VisualExplorerAction.View, grid.View, () => OpenToolbarMenu(ExplorerPopup.View));
            HitButton(VisualExplorerAction.Rename, grid.Rename, () =>
            {
                Line("    call boot_file_explorer_properties");
                Line("    testl %eax, %eax");
                Format($"    jz {cancel}");
                Line("    cmpl $1, (%eax)");
                Format($"    je {cancel}");
                Format($"    movl ${(int)ExplorerPopup.Rename}, %eax");
                Format($"    call {ExplorerPopupOpenName}");
                Line("    jmp boot_view_press_complete");
            });
            HitButton(VisualExplorerAction.Details, grid.Details, () =>
            {
                Format($"    xorl $1, {Address(ExplorerDetailsVisible)}");
                Format($"    jmp {redraw}");
            });
            string afterProperties = ExplorerLabel(view, "after_properties_button");
            if (grid.Details.Width > 0)
            {
                Format($"    cmpl $0, {Address(ExplorerDetailsVisible)}");
                Format($"    je {afterProperties}");
            }
            HitButton(VisualExplorerAction.Properties, grid.Properties, () =>
            {
                Line("    call boot_file_explorer_properties");
                Line("    testl %eax, %eax");
                Format($"    jz {cancel}");
                Line("    call boot_explorer_open_properties");
                Line("    jmp boot_view_press_complete");
            });
            Line($"{afterProperties}:");

            if (grid.Path.Width > 0)
                for (int index = 0; index <= 3; index++)
                    Hit(grid.Breadcrumb(index), "breadcrumb_" + index, grid.Part(VisualWidgetKind.ExplorerPath), () =>
                    {
                        Format($"    movl ${index}, %eax");
                        Line("    call boot_file_explorer_breadcrumb_open");
                        Line("    testl %eax, %eax");
                        Format($"    jnz {navigate}");
                        Format($"    jmp {cancel}");
                    }, growHeight: true);

            string noHeaders = ExplorerLabel(view, "toolbar_no_list_headers");
            Format($"    cmpl ${ExplorerThumbnailView}, {Address(ExplorerViewMode)}");
            Format($"    je {noHeaders}");
            if (grid.HasDetailColumns)
            {
                int[] columns = ExplorerColumnXs(grid);
                string detailed = ExplorerLabel(view, "toolbar_detailed_header");
                string headerDone = ExplorerLabel(view, "toolbar_header_done");
                int height = Math.Min(24, grid.Items.Height);
                Widget? part = grid.PaneWidget(tree: false);
                Format($"    cmpl ${ExplorerDetailsView}, {Address(ExplorerViewMode)}");
                Format($"    je {detailed}");
                Hit(grid.Items with { Height = height }, "sort_names_only", part, () => SortColumn(1), growWidth: true);
                Format($"    jmp {headerDone}");
                Line($"{detailed}:");
                for (int index = 0; index < ExplorerColumnNames.Length; index++)
                {
                    int left = index == 0 ? grid.Items.X : columns[index] - 7;
                    int right = index == 3 ? columns[index + 1] : columns[index + 1] - 7;
                    Hit(new Bounds(left, grid.Items.Y, right - left, height), "sort_column_" + index, part, () => SortColumn(index + 1),
                        growWidth: index == 0, shiftXByWidth: index != 0);
                }
                Line($"{headerDone}:");
            }
            else if (grid.Items.Width > 0)
                Hit(grid.Items with { Height = Math.Min(24, grid.Items.Height) }, "sort_names_only", grid.PaneWidget(tree: false),
                    () => SortColumn(1), growWidth: true);
            Line($"{noHeaders}:");

            void HitButton(VisualExplorerAction action, Bounds bounds, Action onClick) =>
                Hit(bounds, action.ToString(), grid.Button(action), onClick, growWidth: true, growHeight: true);

            void Hit(Bounds bounds, string key, Widget? part, Action action, bool growWidth = false, bool growHeight = false,
                bool shiftXByWidth = false)
            {
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    return;
                string next = ExplorerLabel(view, "toolbar_after_" + key);
                EmitExplorerPartHitTest(view, part, bounds, next, growWidth, growHeight, shiftXByWidth);
                action();
                Line($"{next}:");
            }

            void OpenToolbarMenu(ExplorerPopup mode)
            {
                if (mode == ExplorerPopup.New)
                {
                    Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
                    Format($"    jne {cancel}");
                }
                Format($"    movl ${(int)mode}, %eax");
                Line("    call boot_explorer_open_toolbar_menu");
                Line("    jmp boot_view_press_complete");
            }

            void SortColumn(int index)
            {
                Format($"    movl ${index}, %eax");
                Line("    call boot_file_explorer_sort_by_column");
                Format($"    jmp {redraw}");
            }
        }
    }
}
