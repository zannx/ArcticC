namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string TaskbarTerminalFallbackRoute = "layout.arcticui";
        private const string TaskbarRunningCount = "boot_taskbar_running_count";
        private const string TaskbarRunningRoutes = "boot_taskbar_running_routes";
        private const int TaskbarTileWidth = 44;
        private const int TaskbarTileHeight = 40;
        private const int TaskbarTileGap = 8;
        private const int TaskbarTilePitch = TaskbarTileWidth + TaskbarTileGap;
        private const int TaskbarIdleTile = 0x1B3145;
        private const int TaskbarOpenTile = 0x233F53;
        private const int TaskbarActiveTile = 0x335C70;
        private const int TaskbarOpenMarker = 0x89A4BF;
        private const int TaskbarActiveMarker = 0x77E0CD;
        private readonly List<(TaskbarRoute Route, Bounds Bounds)> taskbarPinned = [];
        private readonly List<TaskbarRoute> taskbarRunning = [];
        private Bounds? taskbarRunningBounds;
        private Bounds? TaskbarApplicationBounds { get; set; }
        private int taskbarRunningCapacity;

        private sealed record TaskbarRoute(string Path, int Id, string Title, WidgetImage Artwork);

        private static string TaskbarKey(TaskbarRoute route) => route.Id < 0 ? "terminal" :
            route.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private void DrawTaskbarPinned(Widget widget, Bounds bounds)
        {
            if (widget.OpenLayout is not { } path || taskbarPinned.Any(entry => ApplicationPathComparer.Equals(entry.Route.Path, path)))
                return;

            TaskbarRoute route = ReadTaskbarRoute(path, contextDesktop?.StartMenu, widget);
            taskbarPinned.Add((route, bounds));
            IncludeTaskbarApplicationBounds(bounds);
            Format($"    movl ${route.Id}, %eax");
            Line("    call boot_taskbar_route_state");
            int idle = widget.Design?.Background is not null ? widget.Background ?? TaskbarIdleTile : TaskbarIdleTile;
            DrawTaskbarTile(route, bounds, "pinned", idle);
            iconHints.Add(new IconHint(bounds, route.Title, ScreenAnchor.BottomLeft, HintScope.Desk));
        }

        private void DrawTaskbarRunning(DesktopScene desktop, int left, int right, int y, int height)
        {
            var routes = applicationViews.Select(view => view.Screen.Route).ToList();
            if (hasTerminal)
                routes.Add(terminalLaunchRoute ?? TaskbarTerminalFallbackRoute);
            taskbarRunning.AddRange(routes.Where(route => !taskbarPinned.Any(entry => ApplicationPathComparer.Equals(entry.Route.Path, route)))
                .Select(route => ReadTaskbarRoute(route, desktop.StartMenu)));
            taskbarRunningCapacity = Math.Min(taskbarRunning.Count, Math.Max(0, (right - left + TaskbarTileGap) / TaskbarTilePitch));
            if (taskbarRunningCapacity == 0)
                return;

            int tileHeight = Math.Min(TaskbarTileHeight, height);
            var bounds = new Bounds(left, y + (height - tileHeight) / 2,
                taskbarRunningCapacity * TaskbarTilePitch - TaskbarTileGap, tileHeight);
            taskbarRunningBounds = bounds;
            IncludeTaskbarApplicationBounds(bounds);
            Format($"    movl {Address("boot_gui_extra_y")}, %ecx");
            Format($"    addl ${bounds.Y}, %ecx");
            Format($"    cmpl {Address("boot_gui_clip_bottom")}, %ecx");
            Line("    jge boot_taskbar_running_draw_done");
            Format($"    addl ${bounds.Height}, %ecx");
            Format($"    cmpl {Address("boot_gui_clip_top")}, %ecx");
            Line("    jle boot_taskbar_running_draw_done");
            Format($"    pushl {Address("boot_gui_origin_x")}");
            Format($"    pushl {Address("boot_gui_origin_y")}");
            SetOrigin(null, "boot_gui_extra_y");
            Format($"    movl $0, {Address(TaskbarRunningCount)}");
            foreach (TaskbarRoute route in taskbarRunning)
            {
                string key = TaskbarKey(route);
                string next = $"boot_taskbar_running_{key}_next";
                string append = $"boot_taskbar_running_{key}_append";
                string draw = $"boot_taskbar_running_{key}_draw";
                Format($"    movl ${route.Id}, %eax");
                Line("    call boot_taskbar_route_state");
                Line("    testl %eax, %eax");
                Format($"    jz {next}");
                Format($"    movl {Address(TaskbarRunningCount)}, %ecx");
                Format($"    cmpl ${taskbarRunningCapacity}, %ecx");
                Format($"    jb {append}");
                // On an unusually full bar keep the foreground app reachable.
                Line("    cmpl $1, %eax");
                Format($"    jne {next}");
                Format($"    movl ${taskbarRunningCapacity - 1}, %ecx");
                Format($"    jmp {draw}");
                Format($"{append}:");
                Format($"    incl {Address(TaskbarRunningCount)}");
                Format($"{draw}:");
                Format($"    movl ${route.Id}, {Address(TaskbarRunningRoutes)}(,%ecx,4)");
                Format($"    imull ${TaskbarTilePitch}, %ecx");
                Format($"    addl ${bounds.X}, %ecx");
                Format($"    movl %ecx, {Address("boot_gui_origin_x")}");
                DrawTaskbarTile(route, new Bounds(0, bounds.Y, TaskbarTileWidth, bounds.Height), "running", TaskbarIdleTile);
                Format($"{next}:");
            }
            Format($"    popl {Address("boot_gui_origin_y")}");
            Format($"    popl {Address("boot_gui_origin_x")}");
            Line("boot_taskbar_running_draw_done:");
        }

        private TaskbarRoute ReadTaskbarRoute(string path, Widget? startMenu, Widget? pin = null)
        {
            bool terminal = hasTerminal && (IsTerminalRoute(path) || terminalLaunchRoute is null &&
                ApplicationPathComparer.Equals(path, TaskbarTerminalFallbackRoute));
            ApplicationView? application = applicationByPath.GetValueOrDefault(path);
            if (!terminal && application is null)
                throw new NativeCompilationException($"Unknown desktop taskbar route '{path}'.");

            Widget? launcher = FindLauncher(startMenu) ?? applicationViews.Select(view => FindLauncher(view.Screen.Window))
                .FirstOrDefault(candidate => candidate is not null);
            string? title = pin?.Design?.Text ?? launcher?.Design?.Text ?? launcher?.Caption?.Prefix ??
                application?.Screen.Window.Caption?.Prefix;
            if (string.IsNullOrWhiteSpace(title))
                title = terminal ? "Terminal" : Path.GetFileNameWithoutExtension(path);
            WidgetImage artwork = pin?.TaskbarImage ?? launcher?.TaskbarImage ??
                pin?.ShortcutImage ?? pin?.Image ?? launcher?.ShortcutImage ?? launcher?.Image ??
                GetBuiltInIcon(terminal ? "terminal" : "apps");
            return new TaskbarRoute(path, terminal ? -1 : application!.Id, title, artwork);

            Widget? FindLauncher(Widget? widget)
            {
                if (widget is null)
                    return null;
                if ((widget.OpenLayout is { } target && ApplicationPathComparer.Equals(target, path)) ||
                    (terminal && widget.Role == Projects.VisualWidgetRole.Settings))
                    return widget;
                foreach (Widget child in widget.Children)
                {
                    if (FindLauncher(child) is { } found)
                        return found;
                }
                return null;
            }
        }

        private void DrawTaskbarTile(TaskbarRoute route, Bounds bounds, string layer, int idle)
        {
            string prefix = $"boot_taskbar_{layer}_{TaskbarKey(route)}";
            string open = prefix + "_open";
            string paint = prefix + "_paint";
            string image = prefix + "_image";
            Line("    pushl %eax");
            Format($"    movl ${TaskbarActiveTile}, %ecx");
            Line("    cmpl $1, %eax");
            Format($"    je {paint}");
            Format($"    movl ${TaskbarOpenTile}, %ecx");
            Line("    cmpl $2, %eax");
            Format($"    je {paint}");
            Format($"    movl ${idle}, %ecx");
            Format($"{paint}:");
            DrawRoundedRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, "%ecx", 8);
            Line("    popl %eax");
            Line("    cmpl $1, %eax");
            Format($"    jne {open}");
            DrawMarker(24, TaskbarActiveMarker);
            Format($"    jmp {image}");
            Format($"{open}:");
            Line("    cmpl $2, %eax");
            Format($"    jne {image}");
            DrawMarker(9, TaskbarOpenMarker);
            Format($"{image}:");

            int iconHeight = Math.Max(1, bounds.Height - 8);
            int size = Math.Max(1, Math.Min(TaskbarIconSize, Math.Min(bounds.Width - 6, iconHeight)));
            DrawWidgetImage(FitShortcutImage(route.Artwork, size), bounds.X, bounds.Y + 1, bounds.Width, iconHeight);

            void DrawMarker(int preferredWidth, int color)
            {
                int width = Math.Max(1, Math.Min(preferredWidth, bounds.Width - 6));
                DrawRoundedRectangle(bounds.X + (bounds.Width - width) / 2, bounds.Y + bounds.Height - 5, width, 3, color, 1);
            }
        }

        private void IncludeTaskbarApplicationBounds(Bounds next)
        {
            if (TaskbarApplicationBounds is not { } existing)
            {
                TaskbarApplicationBounds = next;
                return;
            }
            int x = Math.Min(existing.X, next.X);
            int y = Math.Min(existing.Y, next.Y);
            int right = Math.Max(existing.X + existing.Width, next.X + next.Width);
            int bottom = Math.Max(existing.Y + existing.Height, next.Y + next.Height);
            TaskbarApplicationBounds = new Bounds(x, y, right - x, bottom - y);
        }

        private void EmitTaskbarApplicationHitTests()
        {
            foreach ((TaskbarRoute route, Bounds bounds) in taskbarPinned)
            {
                string next = $"boot_taskbar_pinned_{TaskbarKey(route)}_hit_next";
                EmitHitTest(bounds, next, ScreenAnchor.BottomLeft);
                EmitTaskbarActivate(route.Path);
                Line("    jmp boot_view_press_complete");
                Format($"{next}:");
            }
            if (taskbarRunningBounds is null)
                return;

            Line("    call boot_taskbar_running_at");
            foreach (TaskbarRoute route in taskbarRunning)
            {
                string next = $"boot_taskbar_running_{TaskbarKey(route)}_hit_next";
                Format($"    cmpl ${route.Id}, %ecx");
                Format($"    jne {next}");
                EmitTaskbarActivate(route.Path);
                Line("    jmp boot_view_press_complete");
                Format($"{next}:");
            }
        }

        private void EmitTaskbarRunningHints(string ifMatched)
        {
            if (taskbarRunningBounds is null)
                return;

            Line("    call boot_taskbar_running_at");
            foreach (TaskbarRoute route in taskbarRunning)
            {
                string key = TaskbarKey(route);
                string next = $"boot_taskbar_running_{key}_hint_next";
                Format($"    cmpl ${route.Id}, %ecx");
                Format($"    jne {next}");
                Format($"    movl ${Address($"boot_taskbar_running_caption_{key}")}, %ecx");
                Format($"    jmp {ifMatched}");
                Format($"{next}:");
            }
        }

        private void EmitTaskbarApplicationUpdate()
        {
            if (TaskbarApplicationBounds is not { } bounds)
                return;
            EmitRegionUpdate(bounds, anchor: ScreenAnchor.BottomLeft);
            Line("    call boot_view_move_cursor");
        }

        private void EmitTaskbarApplicationData()
        {
            if (taskbarRunningBounds is not { } bounds)
                return;

            // Preserve the original pointer coordinates when the caller must
            // continue testing ordinary taskbar or desktop controls.
            Line("boot_taskbar_running_at:");
            EmitHitTest(bounds, "boot_taskbar_running_miss", ScreenAnchor.BottomLeft);
            Line("    pushl %eax");
            Line("    pushl %edx");
            Format($"    subl ${bounds.X}, %eax");
            Line("    xorl %edx, %edx");
            Format($"    movl ${TaskbarTilePitch}, %ecx");
            Line("    divl %ecx");
            Format($"    cmpl ${TaskbarTileWidth}, %edx");
            Line("    jae boot_taskbar_running_gap");
            Format($"    cmpl {Address(TaskbarRunningCount)}, %eax");
            Line("    jae boot_taskbar_running_gap");
            Format($"    movl {Address(TaskbarRunningRoutes)}(,%eax,4), %ecx");
            Line("    popl %edx");
            Line("    popl %eax");
            Line("    ret");
            Line("boot_taskbar_running_gap:");
            Line("    popl %edx");
            Line("    popl %eax");
            Line("boot_taskbar_running_miss:");
            Line("    xorl %ecx, %ecx");
            Line("    ret");
            Line(".balign 4");
            Format($"{TaskbarRunningCount}: .long 0");
            Format($"{TaskbarRunningRoutes}: .zero {taskbarRunningCapacity * sizeof(int)}");
            if (iconHintBounds is not { } hint)
                return;
            int columns = TextColumns(hint.Width - 12, 2, DefaultLetterSpacing(2));
            foreach (TaskbarRoute route in taskbarRunning)
            {
                string title = LayoutMeasure.ToDisplayText(route.Title);
                if (title.Length > columns)
                    title = columns > 3 ? title[..(columns - 3)] + "..." : title[..columns];
                EmitText($"boot_taskbar_running_caption_{TaskbarKey(route)}", title);
            }
        }
    }
}
