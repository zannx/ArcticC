using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ExplorerHitPart = "boot_file_explorer_hit_part";

        private void EmitExplorerPartHitOrder(ApplicationView view, FileExplorerGeometry grid, bool rightClick)
        {
            if (!grid.IsComposed)
                return;

            string key = rightClick ? "hover_right" : "hover_left";
            string done = ExplorerLabel(view, key + "_done");
            string target = Address(ExplorerHitPart);
            Format($"    movl $0, {target}");
            foreach (Widget part in grid.Explorer.Children.OrderByDescending(part => VisualExplorerParts.PaintOrder(part.Design!)))
            {
                VisualDesignNode node = part.Design!;
                string miss = ExplorerLabel(view, $"{key}_after_{node.Id}");
                bool properties = node.ExplorerAction == VisualExplorerAction.Properties;
                if ((properties || node.Kind == VisualWidgetKind.ExplorerDetails) && grid.Details.Width > 0)
                {
                    Format($"    cmpl $0, {Address(ExplorerDetailsVisible)}");
                    Format($"    je {miss}");
                }
                if (properties)
                {
                    Format($"    cmpl $0, {Address("boot_file_explorer_selected")}");
                    Format($"    je {miss}");
                }
                EmitExplorerBoundsHitTest(view, part, grid.BoundsOf(part), miss, growWidth: true, growHeight: true);
                Format($"    movl ${node.Id}, {target}");
                Format($"    jmp {done}");
                Line($"{miss}:");
            }
            Line($"{done}:");
        }

        private void EmitExplorerPartHitTest(ApplicationView view, Widget? part, Bounds bounds, string ifOutside,
            bool growWidth = false, bool growHeight = false, bool shiftXByWidth = false)
        {
            if (view.FileExplorerLayout is { IsComposed: true })
            {
                if (part?.Design is not { } node)
                {
                    Format($"    jmp {ifOutside}");
                    return;
                }
                Format($"    cmpl ${node.Id}, {Address(ExplorerHitPart)}");
                Format($"    jne {ifOutside}");
            }
            EmitExplorerBoundsHitTest(view, part, bounds, ifOutside, part is not null && growWidth,
                part is not null && growHeight, part is not null && shiftXByWidth);
        }
    }
}
