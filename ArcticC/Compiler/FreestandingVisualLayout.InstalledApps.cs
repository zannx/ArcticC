using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class LayoutMeasure
    {
        private Widget MeasureInstalledApps(VisualDesignNode node, int availableWidth, int foreground, int background)
        {
            int width = node.Width ?? Math.Min(740, availableWidth);
            int height = node.Height ?? 336;
            if (width < 470 || width > availableWidth || height is < 310 or > 480)
                throw Error("InstalledApps requires at least 470 pixels of width and a height from 310 to 480 pixels.");
            return new Widget(width, height, 0, background, null, foreground, 1, null, [], null, node.Role, Design: node);
        }
    }

    private sealed partial class AssemblyOutput
    {
        private void DrawInstalledApps(Widget widget, int x, int y)
        {
            if (!hasTerminal || drawingApplication is not { InstalledAppsBounds: null } view)
                throw new NativeCompilationException("Place one InstalledApps widget in a desktop application Window on a project with a Terminal layout.");

            view.InstalledAppsBounds = new Bounds(x, y, widget.Width, widget.Height);
            RegisterInstalledAppHints(view, view.InstalledAppsBounds);
            Push(widget.PreferredLetterSpacing ?? DefaultLetterSpacing(2),
                widget.Foreground, widget.Background!.Value, widget.Height, widget.Width, y, x);
            Line("    call boot_installed_apps_view_draw");
            Line("    addl $28, %esp");
        }

        private void EmitInstalledAppsInput(ApplicationView view)
        {
            if (view.InstalledAppsBounds is not { } bounds)
                return;

            string outside = view.TestNextLabel + "_outside_installed_apps";
            string handled = view.TestNextLabel + "_installed_apps_handled";
            EmitHitTest(bounds, outside, view.Anchor);
            Line("    call boot_installed_apps_view_press");
            Line("    cmpl $3, %eax");
            Format($"    jne {handled}");
            ClearApplicationNavigation();
            Line("    call boot_application_close");
            Line("    jmp boot_view_press_complete");
            Format($"{handled}:");
            Line("    cmpl $2, %eax");
            Line("    jne boot_view_press_complete");
            EmitRegionUpdate(bounds, anchor: view.Anchor);
            Line("    call boot_view_move_cursor");
            Line("    jmp boot_view_press_complete");
            Format($"{outside}:");
        }

        private void EmitInstalledAppsUpdate()
        {
            foreach (ApplicationView view in applicationViews)
            {
                if (view.InstalledAppsBounds is not { } bounds)
                    continue;
                string hidden = view.TestNextLabel + "_installed_apps_update_hidden";
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {hidden}");
                EmitRegionUpdate(bounds, anchor: view.Anchor);
                Line("    jmp boot_view_package_install_idle");
                Format($"{hidden}:");
            }
        }
    }
}
