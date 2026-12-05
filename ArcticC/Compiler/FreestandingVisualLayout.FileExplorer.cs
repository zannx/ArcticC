using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int FileExplorerWidth = 880;
    private const int FileExplorerHeight = 446;
    private const int FileExplorerMinimumWidth = 720;
    private const int FileExplorerMinimumHeight = 410;
    private const int FileExplorerRows = 10;
    private const int FileExplorerRowHeight = 21;
    private const int FileExplorerIndent = 12;
    private const int FileExplorerIndentLimit = 9;
    private const int FileExplorerArrowWidth = 20;
    private const int FileExplorerCommandPitch = 44;
    internal static readonly (int Modified, int Kind, int Size) FileExplorerColumnRightInsets = (348, 178, 86);
    internal static readonly (string Action, string Icon, string Hint, string? Status)[] FileExplorerCommands =
    [
        ("OPEN", "action-open", "Odpri izbrano", null),
        ("CUT", "action-cut", "Izreži datoteko", "Izrezano. Odpri ciljno mapo."),
        ("COPY", "action-copy", "Kopiraj datoteko", "Kopirano. Odpri ciljno mapo."),
        ("PASTE", "action-paste", "Prilepi v trenutno mapo", "Datoteka je prilepljena."),
        ("TRASH", "action-trash", "Premakni datoteko v koš", "Datoteka je v košu."),
    ];

    private sealed partial class LayoutMeasure
    {
        private Widget MeasureFileExplorer(VisualDesignNode node, int availableWidth, int foreground, int background)
        {
            int width = node.Width ?? Math.Min(FileExplorerWidth, availableWidth);
            int height = node.Height ?? FileExplorerHeight;
            if (width < FileExplorerMinimumWidth || width > availableWidth || height is < FileExplorerMinimumHeight or > 580)
                throw Error("FileExplorer requires at least 720 pixels of width and a height from 410 to 580 pixels.");
            Widget[] parts = node.Children.Select(part =>
            {
                var defaults = VisualExplorerParts.DefaultBounds(part.Kind, part.ExplorerAction);
                int partWidth = part.Width ?? defaults.Width;
                int partHeight = part.Height ?? defaults.Height;
                WidgetImage? image = part.Kind == VisualWidgetKind.ExplorerButton && part.ButtonImage is not null
                    ? MeasureButtonImage(part, Math.Min(24, Math.Max(1, partWidth - 4)), Math.Min(24, Math.Max(1, partHeight - 4)))
                    : null;
                return new Widget(partWidth, partHeight, 0, ParseColor(part.Background), null,
                    ParseColor(part.Foreground) ?? foreground, 2, null, [], null, part.Role, Design: part,
                    CornerRadius: part.CornerRadius, Image: image, PreferredLetterSpacing: part.LetterSpacing ?? node.LetterSpacing);
            }).ToArray();
            return new Widget(width, height, 0, background, null, foreground, 2, null, parts, null, node.Role, Design: node);
        }
    }

    private readonly record struct FileExplorerGeometry(Bounds Frame, Widget Explorer, string? ResponsiveRectangle = null)
    {
        internal bool IsComposed => Explorer.Children.Count != 0;
        internal Widget? Part(VisualWidgetKind kind) => Explorer.Children.FirstOrDefault(child => child.Design?.Kind == kind);
        internal Widget? Button(VisualExplorerAction action) =>
            Explorer.Children.FirstOrDefault(child => child.Design?.ExplorerAction == action);

        internal Bounds PartBounds(VisualWidgetKind kind) => BoundsOf(Part(kind));
        private Bounds ButtonBounds(VisualExplorerAction action, Bounds legacy) => IsComposed ? BoundsOf(Button(action)) : legacy;
        private Bounds PartBounds(VisualWidgetKind kind, Bounds legacy) => IsComposed ? PartBounds(kind) : legacy;
        internal Bounds BoundsOf(Widget? part) => part?.Design is { } design
            ? Box(design.ExplorerX, design.ExplorerY, part.Width, part.Height) : Box(0, 0, 0, 0);

        private int TreeWidth => Math.Clamp(Frame.Width / 3, 224, 276);
        internal Bounds Up => ButtonBounds(VisualExplorerAction.Up, Box(88, 6, 34, 34));
        internal Bounds History(bool forward) => ButtonBounds(forward ? VisualExplorerAction.Forward : VisualExplorerAction.Back,
            Box(forward ? 50 : 12, 6, 34, 34));
        internal Bounds Refresh => ButtonBounds(VisualExplorerAction.Refresh, Box(126, 6, 34, 34));
        internal Bounds Path => PartBounds(VisualWidgetKind.ExplorerPath, Box(170, 6, Frame.Width - 378, 34));
        internal Bounds Search => PartBounds(VisualWidgetKind.ExplorerSearch, Box(Frame.Width - 198, 6, 186, 34));
        internal Bounds New => ButtonBounds(VisualExplorerAction.New, Box(12, 47, 108, 34));
        internal Bounds Rename => ButtonBounds(VisualExplorerAction.Rename, Box(128 + 4 * FileExplorerCommandPitch, 47, 38, 34));
        private bool NarrowToolbar => Frame.Width < 820;
        internal Bounds Sort => ButtonBounds(VisualExplorerAction.Sort, Box(128 + 6 * FileExplorerCommandPitch + 6, 47, NarrowToolbar ? 110 : 133, 34));
        internal Bounds View => ButtonBounds(VisualExplorerAction.View, Box(NarrowToolbar ? 516 : 539, 47, NarrowToolbar ? 34 : 112, 34));
        internal Bounds Details => ButtonBounds(VisualExplorerAction.Details, Box(Frame.Width - 166, 47, 154, 34));
        internal Bounds Tree => PartBounds(VisualWidgetKind.ExplorerTree, Box(12, 90, TreeWidth, 24 + FileExplorerRows * FileExplorerRowHeight));
        internal Bounds Items => PartBounds(VisualWidgetKind.ExplorerList, Box(24 + TreeWidth, 90, Frame.Width - TreeWidth - 36,
            24 + FileExplorerRows * FileExplorerRowHeight));
        internal Bounds DetailsBar => PartBounds(VisualWidgetKind.ExplorerDetails, Box(12, 332, Frame.Width - 24, 30));
        internal Bounds Properties => ButtonBounds(VisualExplorerAction.Properties, Box(Frame.Width - 132, 332, 120, 30));
        internal Bounds Status => PartBounds(VisualWidgetKind.ExplorerStatus,
            new Bounds(Items.X + 110, FooterY, Math.Max(0, Items.Width - 110), 30));
        internal Bounds Tabs => PartBounds(VisualWidgetKind.ExplorerTabs);
        internal bool HasDetailColumns => Items.Width >= 420;
        internal (int Modified, int Kind, int Size) ItemColumns
        {
            get
            {
                var (modified, kind, size) = FileExplorerColumnRightInsets;
                int right = Items.X + Items.Width;
                return (right - modified, right - kind, right - size);
            }
        }
        internal static VisualExplorerAction CommandAction(int index) => Enum.Parse<VisualExplorerAction>(FileExplorerCommands[index].Action, true);
        internal Bounds Command(int index) => ButtonBounds(CommandAction(index),
            Box(128 + (index < 4 ? index : index + 1) * FileExplorerCommandPitch, 47, 38, 34));
        internal Bounds Breadcrumb(int index)
        {
            int rootWidth = Math.Min(62, Math.Max(0, Path.Width - 4));
            int componentWidth = (Path.Width - rootWidth - 8) / 3;
            return index == 0 ? new Bounds(Path.X + 4, Path.Y, rootWidth, Path.Height) :
                new Bounds(Path.X + 4 + rootWidth + (index - 1) * componentWidth, Path.Y, componentWidth, Path.Height);
        }
        private int FooterY => Frame.Y + Frame.Height - 40;
        internal Bounds Pane(bool tree) => tree ? Tree : Items;
        internal Widget? PaneWidget(bool tree) => Part(tree ? VisualWidgetKind.ExplorerTree : VisualWidgetKind.ExplorerList);
        internal int Rows(bool tree) => Math.Max(0, (Pane(tree).Height - 24) / FileExplorerRowHeight);
        internal Bounds Row(bool tree, int index)
        {
            Bounds pane = Pane(tree);
            return new Bounds(pane.X + 2, pane.Y + 24 + index * FileExplorerRowHeight, pane.Width - 4, FileExplorerRowHeight);
        }
        internal static VisualExplorerAction PageAction(bool tree, bool next) => (tree, next) switch
        {
            (true, false) => VisualExplorerAction.TreePrevious,
            (true, true) => VisualExplorerAction.TreeNext,
            (false, false) => VisualExplorerAction.ItemsPrevious,
            _ => VisualExplorerAction.ItemsNext,
        };
        internal Bounds Page(bool tree, bool next) => ButtonBounds(PageAction(tree, next),
            new Bounds(Pane(tree).X + (next ? 50 : 2), FooterY, 42, 30));
        private Bounds Box(int x, int y, int width, int height) => new(Frame.X + x, Frame.Y + y, width, height);
    }

    private sealed partial class AssemblyOutput
    {
        private const string ExplorerActionStatus = "boot_file_explorer_action_status";
        private const string ExplorerPathPrefix = "boot_file_explorer_path_prefix";
        private const string ExplorerPathLabel = "boot_file_explorer_path";
        private bool emittedFileExplorerHelpers;

        private static string ExplorerLabel(ApplicationView view, string action) =>
            FormattableString.Invariant($"boot_file_explorer_view_{view.Id}_{action}");

        private static string ExplorerOffset(bool tree) => tree ? "boot_file_explorer_tree_offset" : "boot_file_explorer_item_offset";
        private static string ExplorerCount(bool tree) => tree ? "boot_file_explorer_tree_count" : "boot_file_explorer_item_count";

        private void DrawFileExplorer(Widget widget, int x, int y, string? responsiveRectangle = null)
        {
            if (drawingApplication is not { IsWorkspace: false, FileExplorerBounds: null } view)
                throw new NativeCompilationException("Place one FileExplorer in a centered desktop application Window or Form.");

            var frame = new Bounds(x, y, widget.Width, widget.Height);
            var grid = new FileExplorerGeometry(frame, widget, responsiveRectangle);
            view.FileExplorerLayout = grid;
            int foreground = widget.Foreground;
            int background = widget.Background ?? 0x172C42;
            int paneInk = ExplorerMix(background, foreground, 9);
            int chrome = ExplorerMix(background, foreground, 17);
            int spacing = widget.PreferredLetterSpacing ?? DefaultLetterSpacing(2);

            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            var liveFrame = ExplorerPartLiveBounds(view);
            if (responsiveRectangle is not null)
                EmitExplorerLiveGeometry(view, grid, responsiveRectangle);
            EmitExplorerPageGeometry(view, grid);
            WithExplorerOrigins(liveFrame, Paint);
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");

            void Paint()
            {
                DrawExplorerSurface(frame, background, widget.Design?.CornerRadius ?? 10, liveFrame);
                BeginExplorerClip(frame, liveFrame);
                Line("    call boot_file_explorer_refresh");
                DrawExplorerParts(view, grid, background, paneInk, chrome, foreground, spacing);
                DrawExplorerButton(view, grid.Up, "up", "action-up", chrome, paneInk, foreground, () =>
                {
                    Format($"    cmpl $1, {Address(ExplorerPathLabel)}");
                    Format($"    jle {ExplorerLabel(view, "up_disabled")}");
                }, grid.Button(VisualExplorerAction.Up), hint: "Nadrejena mapa");
                foreach (bool forward in new[] { false, true })
                {
                    string key = forward ? "history_forward" : "history_back";
                    DrawExplorerButton(view, grid.History(forward), key, forward ? "action-next" : "action-back", chrome, paneInk,
                        foreground, () => EmitExplorerHistoryDisabled(forward, ExplorerLabel(view, key + "_disabled")),
                        grid.Button(forward ? VisualExplorerAction.Forward : VisualExplorerAction.Back),
                        hint: forward ? "Naprej v zgodovini map" : "Nazaj v zgodovini map");
                }
                foreach (bool tree in new[] { true, false })
                {
                    DrawExplorerPage(view, grid, tree, next: false, chrome, paneInk, foreground);
                    DrawExplorerPage(view, grid, tree, next: true, chrome, paneInk, foreground);
                }
                DrawExplorerCommands(view, grid, chrome, paneInk, foreground, spacing);
                DrawExplorerToolbar(view, grid, chrome, paneInk, foreground, spacing);
                DrawExplorerFooter(view, grid, chrome, paneInk, foreground);
                RestoreConstraintClip();
            }
        }

        private void DrawExplorerParts(ApplicationView view, FileExplorerGeometry grid, int background, int paneInk,
            int chrome, int foreground, int spacing)
        {
            if (grid.Part(VisualWidgetKind.ExplorerTabs) is { } tabs)
            {
                Bounds bounds = grid.Tabs;
                ExplorerLiveBounds? live = ExplorerPartLiveBounds(view, tabs);
                DrawExplorerWithin(bounds, () =>
                {
                    if (tabs.Background is int color)
                        DrawExplorerSurface(bounds, color, tabs.CornerRadius ?? 6, live);
                    var colors = new FormColors(tabs.Background ?? background, tabs.Foreground, chrome, tabs.Foreground, chrome);
                    DrawExplorerTitleTabs(view, bounds, colors, "composed", null, inTitleBar: false,
                        tabs.CornerRadius ?? 6, tabs.PreferredLetterSpacing ?? DefaultLetterSpacing(2));
                }, live);
            }

            DrawPart(grid.Path, VisualWidgetKind.ExplorerPath, (box, ink, text, letters, radius, _) =>
                DrawExplorerBreadcrumbs(view, grid, ink, text, letters, radius));
            DrawPart(grid.Search, VisualWidgetKind.ExplorerSearch, (box, ink, text, letters, radius, node) =>
                DrawExplorerSearch(view, box, ink, text, letters, node?.Placeholder ?? "Išči v mapi", radius));
            DrawPane(tree: true);
            DrawPane(tree: false);

            void DrawPart(Bounds bounds, VisualWidgetKind kind, Action<Bounds, int, int, int, int, VisualDesignNode?> paint)
            {
                Widget? part = grid.Part(kind);
                DrawExplorerWithin(bounds, () => paint(bounds, part?.Background ?? paneInk, part?.Foreground ?? foreground,
                    part?.PreferredLetterSpacing ?? spacing, part?.CornerRadius ?? 6, part?.Design),
                    part is null ? null : ExplorerPartLiveBounds(view, part));
            }

            void DrawPane(bool tree)
            {
                DrawPart(grid.Pane(tree), tree ? VisualWidgetKind.ExplorerTree : VisualWidgetKind.ExplorerList,
                    (bounds, ink, text, letters, radius, _) =>
                    {
                        int header = ExplorerMix(ink, text, 9);
                        int highlight = ExplorerMix(ink, 0x357D99, 60);
                        int compactSpacing = Math.Min(letters, DefaultLetterSpacing(2));
                        ExplorerLiveBounds? live = grid.PaneWidget(tree) is { } part ? ExplorerPartLiveBounds(view, part) : null;
                        string unavailable = ExplorerLabel(view, tree ? "tree_offline" : "items_offline");
                        string done = ExplorerLabel(view, tree ? "tree_done" : "items_done");
                        string empty = ExplorerLabel(view, "empty_directory");
                        string noItems = ExplorerLabel(view, "no_visible_items");
                        DrawExplorerSurface(bounds, ink, radius, live);
                        if (!tree)
                        {
                            string list = ExplorerLabel(view, "draw_details_or_names");
                            Format($"    cmpl ${ExplorerThumbnailView}, {Address(ExplorerViewMode)}");
                            Format($"    jne {list}");
                            Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
                            Format($"    jne {unavailable}");
                            Format($"    cmpl $0, {Address(ExplorerCount(tree: false))}");
                            Format($"    je {noItems}");
                            DrawExplorerGallery(view, grid, text, highlight, letters);
                            Format($"    jmp {done}");
                            Line($"{list}:");
                        }
                        DrawExplorerSurface(bounds with { Height = 24 }, header, radius, live, growHeight: false);
                        if (tree)
                            DrawExplorerText("Drevo map", bounds.X + 10, bounds.Y + 4, text, letters);
                        else
                            DrawExplorerColumnHeaders(view, grid, text, compactSpacing);
                        Format($"    cmpl $1, {Address("boot_file_explorer_mounted")}");
                        Format($"    jne {unavailable}");
                        DrawExplorerRows(view, grid, tree, text, highlight, letters, compactSpacing, live);
                        if (!tree)
                        {
                            Format($"    cmpl $0, {Address(ExplorerCount(tree: false))}");
                            Format($"    jne {done}");
                            Line($"{noItems}:");
                            Format($"    cmpl $0, {Address(ExplorerSearchQuery)}");
                            Format($"    je {empty}");
                            DrawExplorerText("Ni zadetkov.", bounds.X + 12, bounds.Y + 34, text, letters);
                            Format($"    jmp {done}");
                            Line($"{empty}:");
                            DrawExplorerText("Mapa je prazna.", bounds.X + 12, bounds.Y + 34, text, letters);
                        }
                        Format($"    jmp {done}");
                        Line($"{unavailable}:");
                        if (!tree)
                            DrawExplorerText("Trajni disk ni priklopljen.", bounds.X + 12, bounds.Y + 34, text, letters);
                        Line($"{done}:");
                    });
            }
        }

        private void DrawExplorerRows(ApplicationView view, FileExplorerGeometry grid, bool tree, int foreground,
            int highlight, int spacing, int detailSpacing, ExplorerLiveBounds? live)
        {
            if (live?.HeightGrowth is null)
            {
                for (int row = 0; row < grid.Rows(tree); row++)
                    DrawRow(row, null);
                return;
            }

            string index = ExplorerPaintingRow(view);
            string indexWord = Address(index);
            string y = Address("boot_gui_origin_y");
            string key = tree ? "tree_live_rows" : "item_live_rows";
            string next = ExplorerLabel(view, key);
            string done = ExplorerLabel(view, key + "_done");
            Format($"    pushl {y}");
            Format($"    movl $0, {indexWord}");
            Line($"{next}:");
            Format($"    movl {indexWord}, %eax");
            Format($"    cmpl {Address(ExplorerPageRows(tree))}, %eax");
            Format($"    jae {done}");
            DrawRow(0, index);
            Format($"    addl ${FileExplorerRowHeight}, {y}");
            Format($"    incl {indexWord}");
            Format($"    jmp {next}");
            Line($"{done}:");
            Format($"    popl {y}");

            void DrawRow(int row, string? liveRow)
            {
                if (tree)
                    DrawExplorerTreeRow(view, grid.Row(true, row), row, foreground, highlight, spacing, live, liveRow);
                else
                    DrawExplorerItemRow(view, grid, row, foreground, highlight, spacing, detailSpacing, live, liveRow);
            }
        }

        private void DrawExplorerWithin(Bounds box, Action paint, ExplorerLiveBounds? live = null)
        {
            if (box.Width <= 0 || box.Height <= 0)
                return;
            WithExplorerOrigins(live, () =>
            {
                BeginExplorerClip(box, live);
                paint();
                RestoreConstraintClip();
            });
        }

        private void BeginExplorerClip(Bounds box, ExplorerLiveBounds? live = null)
        {
            SaveConstraintClip();
            int[] edges = [box.X, box.Y, box.X + box.Width, box.Y + box.Height];
            for (int index = 0; index < edges.Length; index++)
            {
                string axis = index % 2 == 0 ? "boot_gui_origin_x" : "boot_gui_origin_y";
                string clip = Address(ApplicationClipEdges[index]);
                Format($"    movl {Address(axis)}, %eax");
                Format($"    addl ${edges[index]}, %eax");
                string? growth = index switch { 2 => live?.WidthGrowth, 3 => live?.HeightGrowth, _ => null };
                if (growth is not null)
                    Format($"    addl {Address(growth)}, %eax");
                Format($"    movl {clip}, %ecx");
                Line("    cmpl %ecx, %eax");
                Format($"    cmov{(index < 2 ? "l" : "g")} %ecx, %eax");
                Format($"    movl %eax, {clip}");
            }
        }

        private void DrawExplorerCommands(ApplicationView view, FileExplorerGeometry grid, int active, int disabled,
            int foreground, int spacing)
        {
            for (int index = 0; index < FileExplorerCommands.Length; index++)
            {
                var (action, icon, hint, _) = FileExplorerCommands[index];
                string key = "command_" + action;
                Bounds bounds = grid.Command(index);
                DrawExplorerButton(view, bounds, key, icon, active, disabled, foreground, () =>
                {
                    Format($"    movl $EXPLORER_{action}, %eax");
                    Line("    call boot_file_explorer_action_enabled");
                    Line("    testl %eax, %eax");
                    Format($"    jz {ExplorerLabel(view, key + "_disabled")}");
                }, grid.Button(FileExplorerGeometry.CommandAction(index)), hint: hint);
            }

            Bounds statusBounds = grid.Status;
            if (statusBounds.Width == 0)
                return;
            Widget? statusWidget = grid.Part(VisualWidgetKind.ExplorerStatus);
            int statusInk = statusWidget?.Foreground ?? foreground;
            int statusSpacing = statusWidget?.PreferredLetterSpacing ?? spacing;
            ExplorerLiveBounds? live = statusWidget is null ? null : ExplorerPartLiveBounds(view, statusWidget);
            DrawExplorerWithin(statusBounds, () =>
            {
                if (statusWidget is not null)
                    DrawExplorerSurface(statusBounds, statusWidget.Background ?? grid.Explorer.Background ?? 0x172C42,
                        statusWidget.CornerRadius ?? 6, live);
                DrawStatus("OPEN", "Datoteke ni mogoče odpreti.");
                foreach (var (action, _, _, status) in FileExplorerCommands)
                    if (status is not null)
                        DrawStatus(action, status);
                DrawStatus("ACTION_FAILED", "Ukaz ni uspel.");
                DrawStatus("DESTINATION_USED", "Ciljno ime je že zasedeno.");
                DrawStatus("PATH_COPIED", "Pot je kopirana.");
                DrawStatus("RENAMED", "Vnos je preimenovan.");
                DrawStatus("FOLDER_CREATED", "Mapa je ustvarjena.");
                DrawStatus("FILE_CREATED", "Datoteka je ustvarjena.");
                DrawStatus("REFRESH", "Mapa je osvežena.");
            }, live);

            void DrawStatus(string action, string message)
            {
                string done = ExplorerLabel(view, "status_next_" + action);
                Format($"    cmpl $EXPLORER_{action}, {Address(ExplorerActionStatus)}");
                Format($"    jne {done}");
                DrawExplorerText(message, statusBounds.X,
                    statusBounds.Y + Math.Max(0, (statusBounds.Height - 2 * CellHeight) / 2), statusInk, statusSpacing);
                Line($"{done}:");
            }
        }

        private void DrawExplorerTreeRow(ApplicationView view, Bounds bounds, int row, int foreground, int highlight, int spacing,
            ExplorerLiveBounds? live, string? liveRow)
        {
            string end = ExplorerLabel(view, $"tree_row_{row}_done");
            string noArrow = ExplorerLabel(view, $"tree_row_{row}_no_arrow");
            string expanded = ExplorerLabel(view, $"tree_row_{row}_expanded");
            string folder = ExplorerLabel(view, $"tree_row_{row}_folder");
            string name = ExplorerLabel(view, $"tree_row_{row}_name");
            ExplorerRowIndex(tree: true, row, liveRow);
            Line("    call boot_file_explorer_tree_row");
            Line("    testl %eax, %eax");
            Format($"    jz {end}");
            Line("    movl %eax, %esi");
            Line("    movl %ecx, %edi");
            ExplorerIndentPixels();
            Line("    movl %edx, %ebx");
            DrawExplorerSelection(view, bounds, $"tree_{row}", highlight, tree: true, live);

            Line("    testl $2, %edi");
            Format($"    jz {noArrow}");
            Line("    testl $4, %edi");
            Format($"    jnz {expanded}");
            DrawExplorerRowIcon("action-next", bounds.X + 1, bounds.Y, "%ebx", foreground);
            Format($"    jmp {noArrow}");
            Format($"{expanded}:");
            DrawExplorerRowIcon("action-down", bounds.X + 1, bounds.Y, "%ebx", foreground);
            Format($"{noArrow}:");
            Line("    testl %ebx, %ebx");
            Format($"    jnz {folder}");
            DrawExplorerRowIcon("disk", bounds.X + 24, bounds.Y, "%ebx");
            Format($"    jmp {name}");
            Format($"{folder}:");
            DrawExplorerRowIcon("files", bounds.X + 24, bounds.Y, "%ebx");
            Format($"{name}:");

            // Reserve the space consumed by indents, including on the deepest visible folders.
            int advance = TextAdvance(2, spacing);
            Format($"    movl ${bounds.Width - 56 - 2 * CellWidth}, %eax");
            if (live?.WidthGrowth is { } growth)
                Format($"    addl {Address(growth)}, %eax");
            Line("    subl %ebx, %eax");
            Line("    xorl %edx, %edx");
            Line("    testl %eax, %eax");
            Line("    cmovl %edx, %eax");
            Format($"    movl ${advance}, %ecx");
            Line("    divl %ecx");
            Line("    incl %eax");
            Format($"    leal {bounds.X + 52}(%ebx), %ecx");
            DrawExplorerValue("%esi", "%ecx", bounds.Y + 3, foreground, "%eax", spacing);
            Format($"{end}:");
        }

        private void DrawExplorerItemRow(ApplicationView view, FileExplorerGeometry grid, int row, int foreground,
            int highlight, int spacing, int detailSpacing, ExplorerLiveBounds? live, string? liveRow)
        {
            Bounds bounds = grid.Row(tree: false, row);
            string end = ExplorerLabel(view, $"item_row_{row}_done");
            string folder = ExplorerLabel(view, $"item_row_{row}_folder");
            string package = ExplorerLabel(view, $"item_row_{row}_package");
            string image = ExplorerLabel(view, $"item_row_{row}_image");
            string metadata = ExplorerLabel(view, $"item_row_{row}_metadata");
            string detailed = ExplorerLabel(view, $"item_row_{row}_detailed");
            var (modifiedX, kindX, sizeX) = grid.ItemColumns;
            int textY = bounds.Y + 3;
            ExplorerRowIndex(tree: false, row, liveRow);
            Line("    call boot_file_explorer_item_row");
            Line("    testl %eax, %eax");
            Format($"    jz {end}");
            Line("    movl %eax, %esi");
            Line("    movl %edx, %ebx");
            Line("    movl %ecx, %edi");
            DrawExplorerSelection(view, bounds, $"item_{row}", highlight, tree: false, live);
            Line("    movl %ebx, %edx");
            DrawExplorerKindIcon(view, $"item_{row}_icon", new Bounds(bounds.X + 6, bounds.Y, 20, FileExplorerRowHeight));
            if (grid.HasDetailColumns)
            {
                Format($"    cmpl ${ExplorerDetailsView}, {Address(ExplorerViewMode)}");
                Format($"    je {detailed}");
            }
            DrawName(bounds.Width - 48);
            if (!grid.HasDetailColumns)
            {
                Line($"{end}:");
                return;
            }
            Format($"    jmp {end}");
            Line($"{detailed}:");
            DrawName(modifiedX - bounds.X - 46);
            WithExplorerWidthShift(live, () =>
            {
                string noSize = ExplorerLabel(view, $"item_row_{row}_no_size");
                Line("    cmpl $FS_DIRECTORY, %ebx");
                Format($"    je {folder}");
                Line("    cmpl $EXPLORER_KIND_PACKAGE, %ebx");
                Format($"    je {package}");
                Line("    cmpl $EXPLORER_KIND_IMAGE, %ebx");
                Format($"    je {image}");
                DrawExplorerText("Datoteka", kindX, textY, foreground, detailSpacing);
                Format($"    jmp {metadata}");
                Format($"{folder}:");
                DrawExplorerText("Mapa", kindX, textY, foreground, detailSpacing);
                Format($"    jmp {metadata}");
                Format($"{package}:");
                DrawExplorerText("Program", kindX, textY, foreground, detailSpacing);
                Format($"    jmp {metadata}");
                Format($"{image}:");
                DrawExplorerText("Slika", kindX, textY, foreground, detailSpacing);
                Format($"{metadata}:");
                ExplorerRowIndex(tree: false, row, liveRow);
                Line("    call boot_file_explorer_item_details");
                Line("    movl %edx, %ebx");
                Push(detailSpacing, 2, foreground);
                Line("    pushl %eax");
                Push(textY, modifiedX);
                Line("    call boot_gui_text_spaced");
                Line("    addl $24, %esp");
                Line("    testl %ebx, %ebx");
                Format($"    js {noSize}");
                DrawExplorerFileSize(view, row, sizeX, textY, foreground, detailSpacing);
                Line($"{noSize}:");
            });
            Format($"{end}:");

            void DrawName(int width)
            {
                string textX = FormattableString.Invariant($"${bounds.X + 36}");
                if (live?.WidthGrowth is not { } growth)
                {
                    DrawExplorerValue("%esi", textX, textY, foreground, TextColumns(width, 2, spacing), spacing);
                    return;
                }
                Format($"    movl {Address(growth)}, %eax");
                Format($"    addl ${Math.Max(0, width - 2 * CellWidth)}, %eax");
                Line("    xorl %edx, %edx");
                Format($"    movl ${TextAdvance(2, spacing)}, %ecx");
                Line("    divl %ecx");
                Line("    incl %eax");
                DrawExplorerValue("%esi", textX, textY, foreground, "%eax", spacing);
            }
        }

        private void DrawExplorerFileSize(ApplicationView view, int row, int x, int y, int color, int spacing)
        {
            int advance = TextAdvance(2, spacing);
            int unitX = x + 7 * advance;
            string digitsReady = ExplorerLabel(view, $"item_row_{row}_size_digits");
            Format($"    movl ${unitX - 2 * advance}, %eax");
            foreach (int threshold in new[] { 10, 100, 1000 })
            {
                Format($"    cmpl ${threshold}, %ebx");
                Format($"    jb {digitsReady}");
                Format($"    subl ${advance}, %eax");
            }
            Line($"{digitsReady}:");
            Push(spacing, 2, color);
            Line("    pushl %ebx");
            Push(y);
            Line("    pushl %eax");
            Line("    call boot_gui_number_spaced");
            Line("    addl $24, %esp");
            DrawExplorerText("B", unitX, y, color, spacing);
        }

        private void DrawExplorerSelection(ApplicationView view, Bounds bounds, string key, int highlight, bool tree,
            ExplorerLiveBounds? live)
        {
            string done = ExplorerLabel(view, key + "_unselected");
            Line(tree ? "    testl $9, %edi" : "    testl %edi, %edi");
            Format($"    jz {done}");
            DrawExplorerSurface(bounds, highlight, 5, live, growHeight: false);
            Format($"{done}:");
        }

        private void DrawExplorerPage(ApplicationView view, FileExplorerGeometry grid, bool tree, bool next,
            int active, int disabled, int foreground)
        {
            if (ExplorerEmittedRows(view, grid, tree) == 0)
                return;
            string key = (tree ? "tree" : "item") + (next ? "_next" : "_previous");
            DrawExplorerButton(view, grid.Page(tree, next), key, next ? "action-next" : "action-back", active, disabled,
                foreground, () => ExplorerPageDisabled(tree, next, ExplorerLabel(view, key + "_disabled")),
                grid.Button(FileExplorerGeometry.PageAction(tree, next)), hint: next ? "Naslednja stran" : "Prejšnja stran");
        }

        private void DrawExplorerButton(ApplicationView view, Bounds box, string key, string? icon, int active,
            int disabled, int foreground, Action? jumpWhenDisabled = null, Widget? part = null, string caption = "", string? hint = null)
        {
            if (box.Width == 0 || box.Height == 0)
                return;
            if (part?.Background is int authoredColor)
            {
                active = authoredColor;
                disabled = ExplorerMix(authoredColor, disabled, 60);
            }
            int ink = part?.Foreground ?? foreground;
            string label = part?.Design?.ExplorerButtonText ?? caption;
            int letterSpacing = part?.PreferredLetterSpacing ?? DefaultLetterSpacing(2);
            int radius = part?.CornerRadius ?? 6;
            ExplorerLiveBounds? live = part is null ? null : ExplorerPartLiveBounds(view, part);
            DrawExplorerWithin(box, () =>
            {
                if (jumpWhenDisabled is null)
                {
                    Paint(active, ink);
                    return;
                }
                string dim = ExplorerLabel(view, key + "_disabled");
                string done = ExplorerLabel(view, key + "_face_done");
                jumpWhenDisabled();
                Paint(active, ink);
                Format($"    jmp {done}");
                Format($"{dim}:");
                Paint(disabled, ExplorerMix(disabled, ink, 52));
                Line($"{done}:");
            }, live);
            if (hint is not null)
                iconHints.Add(new IconHint(box, hint, view.Anchor, HintScope.Application, view,
                    ExplorerPart: part, ExplorerFullBounds: true));

            void Paint(int color, int textColor)
            {
                DrawExplorerSurface(box, color, radius, live);
                bool hasIcon = icon is not null || part?.Image is not null;
                int size = Math.Min(24, Math.Max(1, Math.Min(box.Width - 4, box.Height - 4)));
                var iconBox = label.Length == 0 ? box : new Bounds(box.X + 5, box.Y, size, box.Height);
                if (part?.Image is { } image)
                    DrawWidgetImage(image, iconBox.X, iconBox.Y, iconBox.Width, iconBox.Height);
                else if (icon is not null)
                    DrawWidgetImage(GetBuiltInIcon(icon, textColor, size), iconBox.X, iconBox.Y, iconBox.Width, iconBox.Height);
                if (label.Length != 0)
                    DrawExplorerText(label, box.X + (hasIcon ? size + 6 : 12),
                        box.Y + Math.Max(0, (box.Height - 2 * CellHeight) / 2), textColor, letterSpacing);
            }
        }

        private void ExplorerPageDisabled(bool tree, bool next, string destination)
        {
            if (next)
            {
                Format($"    movl {Address(ExplorerOffset(tree))}, %ecx");
                Format($"    addl {Address(ExplorerPageRows(tree))}, %ecx");
                Format($"    cmpl {Address(ExplorerCount(tree))}, %ecx");
                Format($"    jae {destination}");
            }
            else
            {
                Format($"    cmpl $0, {Address(ExplorerOffset(tree))}");
                Format($"    je {destination}");
            }
        }

        private void EmitExplorerHistoryDisabled(bool forward, string destination)
        {
            string index = Address("boot_file_explorer_history_index");
            if (forward)
            {
                Format($"    movl {index}, %eax");
                Format($"    cmpl {Address("boot_file_explorer_history_last")}, %eax");
            }
            else
                Format($"    cmpl $0, {index}");
            Format($"    je {destination}");
        }

        private void DrawExplorerRowIcon(string name, int x, int y, string indent, int? foreground = null)
        {
            WidgetImage icon = GetBuiltInIcon(name, foreground, size: 20);
            string data = RegisterWidgetImage(icon);
            Format($"    leal {x + (24 - icon.Width) / 2}({indent}), %eax");
            Format($"    pushl ${Address(data)}");
            Push(icon.Height, icon.Width, y + (FileExplorerRowHeight - icon.Height) / 2);
            Line("    pushl %eax");
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
        }

        private void DrawExplorerText(string text, int x, int y, int color, int spacing) =>
            DrawText(text, y, color, 2, FormattableString.Invariant($"${x}"), spacing);

        private void DrawExplorerValue(string value, string x, int y, int color, int columns, int spacing) =>
            DrawExplorerValue(value, x, y, color, FormattableString.Invariant($"${columns}"), spacing);

        private void DrawExplorerValue(string value, string x, int y, int color, string columns, int spacing)
        {
            Push(spacing);
            Format($"    pushl {columns}");
            Push(color);
            Format($"    pushl {value}");
            Push(y);
            Format($"    pushl {x}");
            Line("    call .Lfile_explorer_draw_text");
            Line("    addl $24, %esp");
        }

        private void ExplorerRowIndex(bool tree, int row, string? liveRow = null)
        {
            Format($"    movl {Address(ExplorerOffset(tree))}, %eax");
            if (liveRow is not null)
                Format($"    addl {Address(liveRow)}, %eax");
            else if (row != 0)
                Format($"    addl ${row}, %eax");
        }

        private void ExplorerIndentPixels()
        {
            Format($"    movl ${FileExplorerIndentLimit}, %eax");
            Line("    cmpl %eax, %edx");
            Line("    cmova %eax, %edx");
            Format($"    imull ${FileExplorerIndent}, %edx");
        }

        private static int ExplorerMix(int background, int foreground, int percent)
        {
            int result = 0;
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int from = background >> shift & 255;
                int to = foreground >> shift & 255;
                result |= (from + (to - from) * percent / 100) << shift;
            }
            return result;
        }

        private void EmitFileExplorerInput(ApplicationView view)
        {
            if (view.FileExplorerLayout is not { } grid)
                return;

            Bounds frame = grid.Frame;
            string outside = ExplorerLabel(view, "outside");
            string redraw = ExplorerLabel(view, "repaint");
            string navigate = ExplorerLabel(view, "navigate");
            string cancel = ExplorerLabel(view, "cancel_click");
            string notUp = ExplorerLabel(view, "not_up");
            string open = ExplorerLabel(view, "open_file");
            EmitExplorerBoundsHitTest(view, null, frame, outside, growWidth: true, growHeight: true);
            EmitExplorerPartHitOrder(view, grid, rightClick: false);
            if (grid.Search.Width > 0)
                EmitExplorerSearchClick(view, grid.Part(VisualWidgetKind.ExplorerSearch), grid.Search);
            if (grid.Tabs.Width > 0)
            {
                string afterTabs = ExplorerLabel(view, "after_composed_tabs");
                EmitExplorerPartHitTest(view, grid.Part(VisualWidgetKind.ExplorerTabs), grid.Tabs, afterTabs,
                    growWidth: true, growHeight: true);
                EmitExplorerTitleTabClicks(view, grid.Tabs, view.Anchor, "composed", null, inTitleBar: false);
                Line($"{afterTabs}:");
            }
            EmitExplorerFooterClicks(view, grid, redraw);
            EmitExplorerToolbarClicks(view, grid, navigate, redraw, cancel);
            EmitExplorerPartHitTest(view, grid.Button(VisualExplorerAction.Up), grid.Up, notUp, growWidth: true, growHeight: true);
            Line("    call boot_file_explorer_parent");
            Line("    testl %eax, %eax");
            Format($"    jnz {navigate}");
            Format($"    jmp {cancel}");
            Format($"{notUp}:");
            foreach (bool forward in new[] { false, true })
            {
                string next = ExplorerLabel(view, forward ? "not_history_forward" : "not_history_back");
                EmitExplorerPartHitTest(view, grid.Button(forward ? VisualExplorerAction.Forward : VisualExplorerAction.Back),
                    grid.History(forward), next, growWidth: true, growHeight: true);
                EmitExplorerHistoryDisabled(forward, cancel);
                Format($"    movl ${(forward ? 1 : -1)}, %eax");
                Line("    call boot_file_explorer_history_move");
                Line("    testl %eax, %eax");
                Format($"    jnz {navigate}");
                Format($"    jmp {cancel}");
                Format($"{next}:");
            }
            for (int index = 0; index < FileExplorerCommands.Length; index++)
            {
                string action = FileExplorerCommands[index].Action;
                string next = ExplorerLabel(view, "not_command_" + action);
                EmitExplorerPartHitTest(view, grid.Button(FileExplorerGeometry.CommandAction(index)), grid.Command(index), next,
                    growWidth: true, growHeight: true);
                Format($"    movl $EXPLORER_{action}, %eax");
                Line("    call boot_file_explorer_action");
                Line("    cmpl $2, %eax");
                Format($"    je {open}");
                Line("    testl %eax, %eax");
                Format($"    jz {cancel}");
                if (action == "OPEN")
                    Format($"    jmp {navigate}");
                else
                {
                    Line("    call boot_file_explorer_report_directory");
                    Format($"    jmp {redraw}");
                }
                Line($"{next}:");
            }
            foreach (bool tree in new[] { true, false })
            {
                EmitExplorerPageHit(view, grid, tree, next: false, redraw, cancel);
                EmitExplorerPageHit(view, grid, tree, next: true, redraw, cancel);
            }
            string treeRowsDone = ExplorerLabel(view, "tree_row_hits_done");
            for (int row = 0; row < ExplorerEmittedRows(view, grid, tree: true); row++)
            {
                EmitExplorerRowLimit(view, tree: true, row, treeRowsDone);
                EmitExplorerTreeHit(view, grid.PaneWidget(tree: true), grid.Row(tree: true, row), row, navigate, cancel);
            }
            Line($"{treeRowsDone}:");
            if (grid.Items.Width > 0)
            {
                string list = ExplorerLabel(view, "item_list_hit");
                Format($"    cmpl ${ExplorerThumbnailView}, {Address(ExplorerViewMode)}");
                Format($"    jne {list}");
                EmitExplorerGalleryHitIndex(view, grid, cancel);
                PressItem();
                Line($"{list}:");
            }
            for (int row = 0; row < ExplorerEmittedRows(view, grid, tree: false); row++)
            {
                EmitExplorerRowLimit(view, tree: false, row, cancel);
                string next = ExplorerLabel(view, $"different_item_{row}");
                EmitExplorerPartHitTest(view, grid.PaneWidget(tree: false), grid.Row(tree: false, row), next, growWidth: true);
                ExplorerRowIndex(tree: false, row);
                PressItem();
                Format($"{next}:");
            }
            Format($"{cancel}:");
            Line("    call boot_file_explorer_cancel_click");
            Line("    jmp boot_view_press_complete");
            Format($"{open}:");
            Line("    call boot_file_explorer_open_file");
            Line("    testl %eax, %eax");
            Line("    jnz boot_view_press_complete");
            Format($"    movl $EXPLORER_OPEN, {Address(ExplorerActionStatus)}");
            Format($"    jmp {redraw}");
            Format($"{navigate}:");
            Format($"    movl $0, {Address(ExplorerActionStatus)}");
            Line("    call boot_file_explorer_report_directory");
            Format($"{redraw}:");
            EmitExplorerTitleRefresh(view);
            EmitExplorerUpdate(view, frame);
            Line("    call boot_view_move_cursor");
            Line("    jmp boot_view_press_complete");
            Format($"{outside}:");

            void PressItem()
            {
                Line("    call boot_file_explorer_item_press");
                Line("    cmpl $2, %eax");
                Format($"    je {open}");
                Line("    cmpl $1, %eax");
                Format($"    je {navigate}");
                Format($"    jmp {cancel}");
            }
        }

        private void EmitExplorerTreeHit(ApplicationView view, Widget? part, Bounds bounds, int row, string navigate, string cancel)
        {
            string next = ExplorerLabel(view, $"different_tree_{row}");
            string missing = ExplorerLabel(view, $"missing_tree_{row}");
            string press = ExplorerLabel(view, $"press_tree_{row}");
            EmitExplorerPartHitTest(view, part, bounds, next, growWidth: true);
            Line("    pushl %eax");
            ExplorerRowIndex(tree: true, row);
            Line("    pushl %eax");
            Line("    call boot_file_explorer_tree_row");
            Line("    testl %eax, %eax");
            Format($"    jz {missing}");
            ExplorerIndentPixels();
            Format($"    addl ${bounds.X + 1}, %edx");
            Line("    movl 4(%esp), %eax");
            if ((ExplorerPartLiveBounds(view, part)?.X ?? AnchorOrigin(view.Anchor).X) is { } origin)
                Format($"    subl {Address(origin)}, %eax");
            Line("    subl %edx, %eax");
            Line("    xorl %edx, %edx");
            Line("    testl $2, %ecx");
            Format($"    jz {press}");
            Format($"    cmpl ${FileExplorerArrowWidth}, %eax");
            Line("    setb %dl");
            Format($"{press}:");
            Line("    popl %eax");
            Line("    addl $4, %esp");
            Line("    call boot_file_explorer_tree_press");
            Line("    testl %eax, %eax");
            Format($"    jnz {navigate}");
            Format($"    jmp {cancel}");
            Format($"{missing}:");
            Line("    addl $8, %esp");
            Format($"    jmp {cancel}");
            Format($"{next}:");
        }

        private void EmitExplorerPageHit(ApplicationView view, FileExplorerGeometry grid, bool tree, bool next,
            string redraw, string cancel)
        {
            if (grid.Page(tree, next).Width == 0 || ExplorerEmittedRows(view, grid, tree) == 0)
                return;
            string after = ExplorerLabel(view, $"skip_{(tree ? "tree" : "item")}_{(next ? "next" : "previous")}_press");
            EmitExplorerPartHitTest(view, grid.Button(FileExplorerGeometry.PageAction(tree, next)), grid.Page(tree, next), after,
                growWidth: true, growHeight: true);
            ExplorerPageDisabled(tree, next, cancel);
            Format($"    movl {Address(ExplorerPageRows(tree))}, %ecx");
            string offset = Address(ExplorerOffset(tree));
            if (next)
                Format($"    addl %ecx, {offset}");
            else
            {
                Format($"    movl {offset}, %eax");
                Line("    xorl %edx, %edx");
                Line("    subl %ecx, %eax");
                Line("    cmovl %edx, %eax");
                Format($"    movl %eax, {offset}");
            }
            Format($"    movl $0, {Address(ExplorerActionStatus)}");
            Line("    call boot_file_explorer_cancel_click");
            Format($"    jmp {redraw}");
            Format($"{after}:");
        }

        private void EmitFileExplorerActions(ApplicationView view)
        {
            if (view.FileExplorerLayout is not { } grid || emittedFileExplorerHelpers)
                return;
            emittedFileExplorerHelpers = true;
            Line(".balign 4");
            Format($"{ExplorerPageRows(true)}: .long {Math.Max(1, grid.Rows(tree: true))}");
            Format($"{ExplorerPageRows(false)}: .long {Math.Max(1, grid.Rows(tree: false))}");
            if (grid.ResponsiveRectangle is not null)
            {
                foreach (string state in new[] { ExplorerGrowthX(view), ExplorerGrowthY(view), ExplorerRightOrigin(view),
                             ExplorerBottomOrigin(view), ExplorerPaintingRow(view) })
                    Format($"{state}: .long 0");
                if (view.IsManagedWindow)
                    EmitExplorerLiveUpdate();
            }
            EmitExplorerSearchActions();
            EmitExplorerTabActions(view);
            Line($"{ExplorerDetailsVisible}: .long 0");
            Line($"{ExplorerViewMode}: .long {ExplorerDetailsView}");
            if (grid.IsComposed)
                Line($"{ExplorerHitPart}: .long 0");
            Format($$"""
                boot_file_explorer_report_directory:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl ${{Address(ExplorerPathLabel)}}, %esi
                    movl (%esi), %ebx
                    testl %ebx, %ebx
                    jz .Lfile_explorer_report_done
                    cmpl $FS_PATH_MAX, %ebx
                    ja .Lfile_explorer_report_done
                    movl ${{Address("boot_file_explorer_reported_path")}}, %edi
                    cmpl (%edi), %ebx
                    jne .Lfile_explorer_report_changed
                    addl $4, %esi
                    addl $4, %edi
                    movl %ebx, %ecx
                    cld
                    repe cmpsb
                    je .Lfile_explorer_report_done
                .Lfile_explorer_report_changed:
                    movl ${{Address(ExplorerPathLabel)}}, %esi
                    movl ${{Address("boot_file_explorer_reported_path")}}, %edi
                    leal 4(%ebx), %ecx
                    cld
                    rep movsb
                """);
            Serial(ExplorerPathPrefix, "GUI file explorer directory: ");
            Format($"    movl $({Address("boot_file_explorer_reported_path")} + 4), %esi");
            Line("    movl %ebx, %ecx");
            Line("    call boot_write_bytes");
            Line("    movb $10, %al");
            Line("    call boot_write_byte");
            Line(".Lfile_explorer_report_done:");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("    ret");

            // Keep complete UTF-8 characters when a path or filename exceeds a pane's width.
            Line("""
                .Lfile_explorer_draw_text:
                    pushl %ebp
                    movl %esp, %ebp
                    pushl %esi
                    pushl %edi
                    subl $FS_PATH_MAX + 1, %esp
                    movl 16(%ebp), %esi
                    testl %esi, %esi
                    jz .Lfile_explorer_text_return
                    movl 24(%ebp), %ecx
                    testl %ecx, %ecx
                    jle .Lfile_explorer_text_return
                    movl (%esi), %eax
                    movl $FS_PATH_MAX, %edx
                    cmpl %edx, %eax
                    cmova %edx, %eax
                    addl $4, %esi
                    leal (%esi,%eax), %edx
                    movl %esp, %edi
                    cld
                .Lfile_explorer_text_character:
                    cmpl %edx, %esi
                    jae .Lfile_explorer_text_done
                    testl %ecx, %ecx
                    jz .Lfile_explorer_text_done
                    movsb
                    decl %ecx
                .Lfile_explorer_text_continuation:
                    cmpl %edx, %esi
                    jae .Lfile_explorer_text_done
                    movb (%esi), %al
                    andb $0xc0, %al
                    cmpb $0x80, %al
                    jne .Lfile_explorer_text_character
                    movsb
                    jmp .Lfile_explorer_text_continuation
                .Lfile_explorer_text_done:
                    movb $0, (%edi)
                    movl %esp, %eax
                    pushl 28(%ebp)
                    pushl $2
                    pushl 20(%ebp)
                    pushl %eax
                    pushl 12(%ebp)
                    pushl 8(%ebp)
                    call boot_gui_text_spaced
                .Lfile_explorer_text_return:
                    leal -8(%ebp), %esp
                    popl %edi
                    popl %esi
                    leave
                    ret
                .balign 4
                """);
            Line("boot_file_explorer_reported_path: .zero 4 + FS_PATH_MAX");
            EmitText(ExplorerPathPrefix, "GUI file explorer directory: ");
        }
    }
}
