using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ExplorerViewMode = "boot_file_explorer_view_mode";
        private const int ExplorerDetailsView = 0;
        private const int ExplorerNamesView = 1;
        private const int ExplorerThumbnailView = 2;
        private const string ExplorerTotalItemCount = "boot_file_explorer_total_item_count";

        private static readonly (VisualExplorerAction Action, int View, string Icon, string Hint)[] ExplorerViewSwitches =
        [
            (VisualExplorerAction.ViewDetails, ExplorerDetailsView, "action-sort", "Podrobni seznam"),
            (VisualExplorerAction.ViewThumbnails, ExplorerThumbnailView, "action-grid", "Velike sličice"),
        ];

        private void DrawExplorerFooter(ApplicationView view, FileExplorerGeometry grid, int active, int disabled, int foreground)
        {
            if (grid.Part(VisualWidgetKind.ExplorerItemCount) is { } count)
                DrawExplorerItemCount(view, grid.BoundsOf(count), count, grid.Explorer.Background ?? 0x172C42);

            foreach (var (action, mode, icon, hint) in ExplorerViewSwitches)
            {
                if (grid.Button(action) is not { } part)
                    continue;

                Bounds box = grid.BoundsOf(part);
                DrawExplorerButton(view, box, action.ToString(), icon, active, disabled, foreground, part: part, hint: hint);
                string inactive = ExplorerLabel(view, $"inactive_{action}");
                Format($"    cmpl ${mode}, {Address(ExplorerViewMode)}");
                Format($"    jne {inactive}");
                ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, part);
                DrawExplorerWithin(box, () =>
                    DrawExplorerSurface(new Bounds(box.X + 6, box.Y + box.Height - 3, Math.Max(0, box.Width - 12), 2),
                        ExplorerAccent, 0, live, growHeight: false), live);
                Line($"{inactive}:");
            }
        }

        private void DrawExplorerItemCount(ApplicationView view, Bounds box, Widget part, int background)
        {
            ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, part);
            DrawExplorerWithin(box, () =>
            {
                DrawExplorerSurface(box, part.Background ?? background, part.CornerRadius ?? 6, live);

                int spacing = part.PreferredLetterSpacing ?? DefaultLetterSpacing(2);
                int advance = TextAdvance(2, spacing);
                int x = box.X + 2;
                int y = box.Y + Math.Max(0, (box.Height - 2 * CellHeight) / 2);
                string done = ExplorerLabel(view, "item_count_done");
                string single = ExplorerLabel(view, "item_count_single");
                string dual = ExplorerLabel(view, "item_count_dual");
                string few = ExplorerLabel(view, "item_count_few");
                string many = ExplorerLabel(view, "item_count_many");
                Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
                Format($"    jne {done}");

                Push(spacing, 2, part.Foreground);
                Format($"    pushl {Address(ExplorerTotalItemCount)}");
                Push(y, x);
                Line("    call boot_gui_number_spaced");
                Line("    addl $24, %esp");
                Format($"    movl {Address(ExplorerTotalItemCount)}, %eax");
                Line("    cmpl $1, %eax");
                Format($"    je {single}");
                Line("    cmpl $2, %eax");
                Format($"    je {dual}");
                Line("    cmpl $3, %eax");
                Format($"    je {few}");
                Line("    cmpl $4, %eax");
                Format($"    je {few}");
                Line("    cmpl $10, %eax");
                Format($"    jae {many}");
                DrawExplorerText("elementov", x + 2 * advance, y, part.Foreground, spacing);
                Format($"    jmp {done}");
                Line($"{many}:");
                DrawExplorerText("elementov", x + 3 * advance, y, part.Foreground, spacing);
                Format($"    jmp {done}");
                Line($"{single}:");
                DrawExplorerText("element", x + 2 * advance, y, part.Foreground, spacing);
                Format($"    jmp {done}");
                Line($"{dual}:");
                DrawExplorerText("elementa", x + 2 * advance, y, part.Foreground, spacing);
                Format($"    jmp {done}");
                Line($"{few}:");
                DrawExplorerText("elementi", x + 2 * advance, y, part.Foreground, spacing);
                Line($"{done}:");
            }, live);
        }

        private void EmitExplorerFooterClicks(ApplicationView view, FileExplorerGeometry grid, string redraw)
        {
            foreach (var (action, mode, _, _) in ExplorerViewSwitches)
            {
                if (grid.Button(action) is not { } part)
                    continue;

                string miss = ExplorerLabel(view, $"after_{action}");
                EmitExplorerPartHitTest(view, part, grid.BoundsOf(part), miss, growWidth: true, growHeight: true);
                EmitExplorerViewChange(mode, redraw);
                Line($"{miss}:");
            }
        }

        private void EmitExplorerViewChange(int mode, string redraw)
        {
            Format($"    movl ${mode}, {Address(ExplorerViewMode)}");
            Line("    call boot_file_explorer_cancel_click");
            Format($"    jmp {redraw}");
        }
    }
}
