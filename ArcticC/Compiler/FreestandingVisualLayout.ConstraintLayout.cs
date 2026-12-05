using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed record ConstraintPanel(VisualConstraintLayout Plan, int? Width, int? Height);
    private sealed record ConstraintHit(string Panel, string Child);
    private sealed record ConstraintCaption(ConstraintHit Bounds, int Height);

    private static void ValidateConstraintLayouts(VisualDesignNode root, string path)
    {
        if (!ContainsPanel(root))
            return;

        if (root.Terminal || root.Children is not [{ Kind: VisualWidgetKind.ConstraintLayout } panel])
            throw new NativeCompilationException($"{path}: In a freestanding layout, ConstraintLayout must be the only direct child of an ordinary Window or Form.");

        foreach (VisualDesignNode child in panel.Children)
        {
            if (child is { Kind: VisualWidgetKind.FileExplorer, ExplorerResponsive: true })
                continue;
            if (child.Kind is not (VisualWidgetKind.TextBlock or VisualWidgetKind.Button or VisualWidgetKind.Guideline or VisualWidgetKind.Barrier or VisualWidgetKind.Chain))
                throw new NativeCompilationException($"{path}: A freestanding ConstraintLayout supports TextBlock, Button, Guideline, Barrier, Chain and a responsive FileExplorer. {child.Kind} is not available in this layout.");
        }

        static bool ContainsPanel(VisualDesignNode node) =>
            node.Kind == VisualWidgetKind.ConstraintLayout || node.Children.Any(ContainsPanel);
    }

    private sealed partial class LayoutMeasure
    {
        private Widget MeasureConstraintPanel(VisualDesignNode node, int availableWidth, int? availableHeight,
            int inheritedColor, int? inheritedFont, int? inheritedSpacing)
        {
            int width = Math.Min(availableWidth, node.Width ?? availableWidth);
            int height = Math.Min(availableHeight ?? ScreenHeight, node.Height ?? availableHeight ?? 240);
            int foreground = ParseColor(node.Foreground) ?? inheritedColor;
            int? preferredFont = node.FontSize ?? inheritedFont;
            int? preferredSpacing = node.LetterSpacing ?? inheritedSpacing;
            Widget[] children = node.Children.Select(child =>
            {
                if (child.Kind is VisualWidgetKind.Guideline or VisualWidgetKind.Barrier or VisualWidgetKind.Chain)
                    return new Widget(0, 0, 0, null, null, foreground, 1, null, [], null);
                if (child.Kind == VisualWidgetKind.FileExplorer)
                    return Measure(child, int.MaxValue, foreground, preferredFont, preferredSpacing);

                // Fixed and Match dimensions come from the compiled plan. Measure children's
                // natural sizes and preserve the ordinary font, color, and handler rules.
                Widget measured = Measure(child with { Width = null, Height = null }, int.MaxValue,
                    foreground, preferredFont, preferredSpacing);
                return child.Kind == VisualWidgetKind.TextBlock
                    ? measured with { Width = Math.Max(1, measured.Caption?.MaximumWidth ?? 0) }
                    : measured;
            }).ToArray();

            return new Widget(width, height, 0, ParseColor(node.Background), null, foreground, 1, null,
                children, null, CornerRadius: node.CornerRadius,
                Constraints: new ConstraintPanel(node.ConstraintLayout!, node.Width, node.Height));
        }
    }

    private sealed partial class AssemblyOutput
    {
        // The panel and each child use one absolute rectangle for pixels, clicks, and updates.
        private const int ConstraintX = 0;
        private const int ConstraintY = 4;
        private const int ConstraintWidth = 8;
        private const int ConstraintHeight = 12;
        private const int ConstraintRectangleBytes = 16;
        private readonly List<string> constraintRectangles = [];
        private readonly List<ConstraintCaption> mainConstraintCaptions = [];
        private int constraintLabelSequence;
        private int constraintRadiusCount;

        private void DrawConstraintPanel(Widget widget, ConstraintPanel panel, int x, int y)
        {
            string panelLabel = NewConstraintRectangle();
            string[] children = widget.Children.Select(_ => NewConstraintRectangle()).ToArray();
            EmitConstraintPanelBounds(widget, panel, x, y, panelLabel);
            EmitConstraintAxis(panel.Plan.Horizontal, horizontal: true, panelLabel, children, widget.Children);
            EmitConstraintAxis(panel.Plan.Vertical, horizontal: false, panelLabel, children, widget.Children);

            string originX = Address("boot_gui_origin_x");
            string originY = Address("boot_gui_origin_y");
            Format($"    pushl {originX}");
            Format($"    pushl {originY}");
            SetOrigin(null, null);
            SaveConstraintClip();
            IntersectConstraintClip(panelLabel);
            if (widget.Background is int panelColor)
                EmitConstraintFill(panelLabel, panelColor, widget.CornerRadius);
            for (int index = 0; index < children.Length; index++)
            {
                Widget child = widget.Children[index];
                if (child.Width == 0 && child.Height == 0)
                    continue;
                string bounds = children[index];
                SaveConstraintClip();
                IntersectConstraintClip(bounds);
                if (child.Design?.Kind == VisualWidgetKind.FileExplorer)
                {
                    DrawFileExplorer(child, 0, 0, bounds);
                    RestoreConstraintClip();
                    continue;
                }
                if (child.Background is int childColor)
                    EmitConstraintFill(bounds, childColor, child.CornerRadius);
                if (child.Image is { } image)
                    EmitConstraintImage(bounds, image, child.Design?.ShowButtonImageCaption == true);
                if (child.Caption is { } caption)
                    EmitConstraintCaption(bounds, child, caption, panelLabel);
                RestoreConstraintClip();

                if (child.Handler is not null || child.OpenLayout is not null ||
                    child.Design?.EditorCommand is not (null or VisualEditorCommand.None))
                {
                    var target = new ButtonTarget(new Bounds(0, 0, 0, 0), child.Handler, child.ResultTargetInput,
                        child.FileDialog, child.OpenLayout, new ConstraintHit(panelLabel, bounds),
                        child.Design?.EditorCommand ?? VisualEditorCommand.None);
                    (drawingApplication?.Buttons ?? buttons).Add(target);
                }
            }
            RestoreConstraintClip();
            Format($"    popl {originY}");
            Format($"    popl {originX}");
        }

        private string NewConstraintRectangle()
        {
            string label = FormattableString.Invariant($"boot_constraint_rectangle_{constraintRectangles.Count}");
            constraintRectangles.Add(label);
            return label;
        }

        private static string RectangleWord(string label, int byteOffset) =>
            Address(FormattableString.Invariant($"{label} + {byteOffset}"));

        private void EmitConstraintPanelBounds(Widget widget, ConstraintPanel panel, int x, int y, string label)
        {
            // Fixed Windows retain their authored surface. Forms and desktop Workspace Windows
            // use the actual client area so right/bottom anchors follow resize, snap, and maximize.
            if (drawingApplication is { IsManagedWindow: true } view)
            {
                int left = x - view.Bounds.X;
                int top = y - view.Bounds.Y - FormHeaderHeight;
                EmitAxis(label, ConstraintX, ConstraintWidth, "boot_app_content_left", "boot_app_content_right", left,
                    WindowPadding, panel.Width, widget.Width, view.HasResponsiveExplorer ? ContentOriginX : null);
                EmitAxis(label, ConstraintY, ConstraintHeight, "boot_app_content_top", "boot_app_content_bottom", top,
                    WindowPadding, panel.Height, widget.Height, view.HasResponsiveExplorer ? ContentOriginY : null);
                return;
            }

            Bounds? reference = drawingApplication is { IsWorkspace: true } workspace ? workspace.Bounds : form?.Normal;
            if (reference is { } window && (drawingApplication is null || drawingApplication.IsWorkspace))
            {
                string done = NewConstraintLabel("panel_bounds");
                string normal = NewConstraintLabel("normal_panel_bounds");
                if (drawingApplication is not { IsWorkspace: true })
                {
                    Format($"    cmpl $0, {Address("boot_form_maximized")}");
                    Format($"    je {normal}");
                }

                int dockHeight = applicationTaskbarHeight == 0 ? FormTaskbarHeight : applicationTaskbarHeight;
                EmitAxis(label, ConstraintX, ConstraintWidth, null, "boot_gui_width", x - window.X,
                    WindowPadding, panel.Width, widget.Width);
                EmitAxis(label, ConstraintY, ConstraintHeight, null, "boot_gui_height", y - window.Y,
                    WindowPadding + dockHeight, panel.Height, widget.Height);
                Format($"    jmp {done}");
                Format($"{normal}:");
                EmitFixedBounds();
                Format($"{done}:");
                return;
            }

            EmitFixedBounds();

            void EmitFixedBounds()
            {
                EmitAxis(label, ConstraintX, ConstraintWidth, "boot_gui_origin_x", null, x, 0, null, widget.Width);
                EmitAxis(label, ConstraintY, ConstraintHeight, "boot_gui_origin_y", null, y, 0, null, widget.Height);
            }

            void EmitAxis(string output, int startOffset, int sizeOffset, string? near, string? far,
                int inset, int tail, int? cap, int fixedSize, string? scrolledOrigin = null)
            {
                if (near is null)
                    Format($"    movl ${inset}, %eax");
                else
                {
                    Format($"    movl {Address(near)}, %eax");
                    Format($"    addl ${inset}, %eax");
                }
                Format($"    movl %eax, {RectangleWord(output, startOffset)}");
                if (far is null)
                {
                    Format($"    movl ${fixedSize}, {RectangleWord(output, sizeOffset)}");
                    return;
                }
                Format($"    movl {Address(far)}, %edx");
                Line("    subl %eax, %edx");
                Format($"    subl ${tail}, %edx");
                ClampConstraintExtent("%edx", "%ecx");
                if (cap is int size)
                {
                    Format($"    movl ${size}, %ecx");
                    Line("    cmpl %ecx, %edx");
                    Line("    cmovg %ecx, %edx");
                }
                if (scrolledOrigin is not null)
                {
                    // Retain the Explorer's authored surface inside a smaller viewport.
                    Format($"    movl ${fixedSize}, %ecx");
                    Line("    cmpl %ecx, %edx");
                    Line("    cmovl %ecx, %edx");
                    string windowOrigin = startOffset == ConstraintX ? "boot_app_window_offset_x" : "boot_app_window_offset_y";
                    Format($"    movl {Address(scrolledOrigin)}, %ecx");
                    Format($"    subl {Address(windowOrigin)}, %ecx");
                    Format($"    addl %ecx, {RectangleWord(output, startOffset)}");
                }
                Format($"    movl %edx, {RectangleWord(output, sizeOffset)}");
            }
        }

        private string NewConstraintLabel(string purpose) =>
            FormattableString.Invariant($".Lconstraint_{purpose}_{constraintLabelSequence++}");

        private void EmitConstraintAxis(IReadOnlyList<VisualConstraintStep> steps, bool horizontal, string panel,
            IReadOnlyList<string> labels, IReadOnlyList<Widget> children)
        {
            int start = horizontal ? ConstraintX : ConstraintY;
            int size = horizontal ? ConstraintWidth : ConstraintHeight;
            foreach (VisualConstraintStep step in steps)
            {
                if (step.SuppliedByChain)
                    continue;

                string label = labels[step.Index];
                if (step.Barrier is { } barrier)
                {
                    EmitTarget(barrier.Targets[0], "%eax");
                    foreach (VisualConstraintTarget target in barrier.Targets.Skip(1))
                    {
                        EmitTarget(target, "%edx");
                        Line("    cmpl %edx, %eax");
                        Line(barrier.FarEdge ? "    cmovl %edx, %eax" : "    cmovg %edx, %eax");
                    }
                    int margin = barrier.FarEdge ? barrier.Margin : -barrier.Margin;
                    Format($"    addl ${margin}, %eax");
                    Format($"    movl %eax, {RectangleWord(label, start)}");
                    Format($"    movl $0, {RectangleWord(label, size)}");
                    continue;
                }
                Widget child = children[step.Index];
                int intrinsic = horizontal ? child.Width : child.Height;
                int fixedSize = step.Sizing == VisualConstraintSizing.Fixed ? step.Size : intrinsic;

                if (step.Near is { } near)
                {
                    EmitTarget(near, "%eax");
                    Format($"    addl ${step.NearMargin}, %eax");
                }
                if (step.Far is { } far)
                {
                    EmitTarget(far, "%edx");
                    Format($"    subl ${step.FarMargin}, %edx");
                }

                if (step.Near.HasValue && step.Far.HasValue)
                {
                    Line("    subl %eax, %edx");
                    ClampConstraintExtent("%edx", "%ecx");
                    if (step.Chain is { } chain)
                    {
                        EmitConstraintChain(chain, step.Bias, horizontal, labels, children);
                        Format($"    movl $0, {RectangleWord(label, start)}");
                        Format($"    movl $0, {RectangleWord(label, size)}");
                        continue;
                    }
                    if (step.Sizing == VisualConstraintSizing.Match)
                        Format($"    movl %edx, {RectangleWord(label, size)}");
                    else
                    {
                        Format($"    movl ${fixedSize}, {RectangleWord(label, size)}");
                        if (step.Bias != 0)
                        {
                            Format($"    subl ${fixedSize}, %edx");
                            ClampConstraintExtent("%edx", "%ecx");
                            Line("    pushl %eax");
                            EmitConstraintScale("%edx", step.Bias, 100);
                            Line("    popl %edx");
                            Line("    addl %edx, %eax");
                        }
                    }
                }
                else
                {
                    Format($"    movl ${fixedSize}, {RectangleWord(label, size)}");
                    if (!step.Near.HasValue)
                    {
                        if (step.Far.HasValue)
                            Format($"    leal {-fixedSize}(%edx), %eax");
                        else
                            Line("    xorl %eax, %eax");
                    }
                }
                Format($"    movl %eax, {RectangleWord(label, start)}");
            }

            // Siblings refer to local coordinates while the plan runs. Translate
            // each completed axis once, after all references to it have resolved.
            if (steps.Count != 0)
            {
                Format($"    movl {RectangleWord(panel, start)}, %eax");
                foreach (string label in labels)
                    Format($"    addl %eax, {RectangleWord(label, start)}");
            }

            void EmitTarget(VisualConstraintTarget target, string register)
            {
                if (target.Index == VisualConstraintTarget.Parent)
                {
                    if (target.FarEdge)
                        Format($"    movl {RectangleWord(panel, size)}, {register}");
                    else
                        Format($"    xorl {register}, {register}");
                    return;
                }
                string sibling = labels[target.Index];
                Format($"    movl {RectangleWord(sibling, start)}, {register}");
                if (target.FarEdge)
                    Format($"    addl {RectangleWord(sibling, size)}, {register}");
            }
        }

        private void EmitConstraintChain(VisualConstraintChainStep chain, int bias, bool horizontal,
            IReadOnlyList<string> labels, IReadOnlyList<Widget> children)
        {
            int start = horizontal ? ConstraintX : ConstraintY;
            int size = horizontal ? ConstraintWidth : ConstraintHeight;
            int occupied = chain.Gap * (chain.Members.Count - 1);
            int totalWeight = 0;
            foreach (VisualConstraintChainMember member in chain.Members)
            {
                Widget child = children[member.Index];
                int extent = member.Sizing switch
                {
                    VisualConstraintSizing.Match => 0,
                    VisualConstraintSizing.Fixed => member.Size,
                    _ => horizontal ? child.Width : child.Height,
                };
                if (member.Sizing == VisualConstraintSizing.Match)
                    totalWeight += member.Weight;
                else
                    Format($"    movl ${extent}, {RectangleWord(labels[member.Index], size)}");
                occupied += extent + member.NearMargin + member.FarMargin;
            }

            // EAX/EDX are the start and available extent already solved from the chain's anchors.
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    movl %eax, %ebx");
            Line("    movl %edx, %esi");
            Format($"    subl ${occupied}, %esi");
            ClampConstraintExtent("%esi", "%eax");
            if (totalWeight != 0)
            {
                Line("    pushl %edi");
                Line("    xorl %edi, %edi");
                int cumulativeWeight = 0;
                foreach (VisualConstraintChainMember member in chain.Members.Where(member => member.Sizing == VisualConstraintSizing.Match))
                {
                    cumulativeWeight += member.Weight;
                    EmitConstraintScale("%esi", cumulativeWeight, totalWeight);
                    Line("    movl %eax, %edx");
                    Line("    subl %edi, %eax");
                    Format($"    movl %eax, {RectangleWord(labels[member.Index], size)}");
                    Line("    movl %edx, %edi");
                }
                Line("    popl %edi");
            }

            int count = chain.Members.Count;
            for (int index = 0; index < count; index++)
            {
                VisualConstraintChainMember member = chain.Members[index];
                string label = labels[member.Index];
                Format($"    addl ${member.NearMargin}, %ebx");
                if (totalWeight == 0)
                {
                    (int numerator, int denominator) = chain.Style switch
                    {
                        VisualConstraintChainStyle.Packed => (bias, 100),
                        VisualConstraintChainStyle.SpreadInside => (index, count - 1),
                        _ => (index + 1, count + 1),
                    };
                    EmitConstraintScale("%esi", numerator, denominator);
                    Line("    addl %ebx, %eax");
                    Format($"    movl %eax, {RectangleWord(label, start)}");
                }
                else
                    Format($"    movl %ebx, {RectangleWord(label, start)}");
                Format($"    addl {RectangleWord(label, size)}, %ebx");
                Format($"    addl ${member.FarMargin + chain.Gap}, %ebx");
            }
            Line("    popl %esi");
            Line("    popl %ebx");
        }

        private void EmitConstraintScale(string nonnegative, int numerator, int denominator)
        {
            if (numerator == 0)
            {
                Line("    xorl %eax, %eax");
                return;
            }
            Format($"    movl {nonnegative}, %eax");
            if (numerator == denominator)
                return;
            // Keep the 64-bit product so weighted boundaries match ArrangeChain.
            Format($"    movl ${numerator}, %ecx");
            Line("    mull %ecx");
            Format($"    movl ${denominator}, %ecx");
            Line("    divl %ecx");
        }

        private void ClampConstraintExtent(string value, string zero)
        {
            Format($"    xorl {zero}, {zero}");
            Format($"    testl {value}, {value}");
            Format($"    cmovl {zero}, {value}");
        }

        private void SaveConstraintClip()
        {
            foreach (string edge in ApplicationClipEdges)
                Format($"    pushl {Address(edge)}");
        }

        private void RestoreConstraintClip()
        {
            for (int index = ApplicationClipEdges.Length - 1; index >= 0; index--)
                Format($"    popl {Address(ApplicationClipEdges[index])}");
        }

        private void IntersectConstraintClip(string label)
        {
            for (int edge = 0; edge < ApplicationClipEdges.Length; edge++)
            {
                bool near = edge < 2;
                int offset = edge % 2 * sizeof(int);
                string clip = Address(ApplicationClipEdges[edge]);
                Format($"    movl {RectangleWord(label, offset)}, %eax");
                if (!near)
                    Format($"    addl {RectangleWord(label, offset + ConstraintWidth)}, %eax");
                Format($"    movl {clip}, %ecx");
                Line("    cmpl %ecx, %eax");
                Format($"    cmov{(near ? "l" : "g")} %ecx, %eax");
                Format($"    movl %eax, {clip}");
            }
        }

        private void EmitConstraintFill(string bounds, int color, int? radius)
        {
            string square = NewConstraintLabel("square");
            string done = NewConstraintLabel("fill_done");
            if (radius is > 0)
            {
                // Pick the exact corner radius the resolved dimensions can hold.
                int maximum = radius.Value;
                constraintRadiusCount = Math.Max(constraintRadiusCount, maximum);
                Format($"    movl {RectangleWord(bounds, ConstraintWidth)}, %eax");
                Format($"    movl {RectangleWord(bounds, ConstraintHeight)}, %ecx");
                Line("    cmpl %ecx, %eax");
                Line("    cmovg %ecx, %eax");
                Line("    sarl $1, %eax");
                Line("    testl %eax, %eax");
                Format($"    jle {square}");
                Format($"    movl ${maximum}, %ecx");
                Line("    cmpl %ecx, %eax");
                Line("    cmovg %ecx, %eax");
                Format($"    pushl {Address("boot_constraint_radius_tables")}(,%eax,4)");
                Line("    pushl %eax");
                Push(color);
                PushConstraintRectangle(bounds);
                Format($"    call {RoundedFillLabel}");
                Line("    addl $28, %esp");
                Format($"    jmp {done}");
            }
            Format($"{square}:");
            Push(color);
            PushConstraintRectangle(bounds);
            Line("    call boot_gui_fill");
            Line("    addl $20, %esp");
            Format($"{done}:");
        }

        private void PushConstraintRectangle(string bounds)
        {
            for (int offset = ConstraintHeight; offset >= ConstraintX; offset -= sizeof(int))
                Format($"    pushl {RectangleWord(bounds, offset)}");
        }

        private void EmitConstraintImage(string bounds, WidgetImage image, bool showCaption)
        {
            Format($"    pushl ${Address(RegisterWidgetImage(image))}");
            Push(image.Height, image.Width);
            CenterConstraintText(bounds, ConstraintY, ConstraintHeight, image.Height, "%eax");
            Line("    pushl %eax");
            if (showCaption)
            {
                Format($"    movl {RectangleWord(bounds, ConstraintX)}, %eax");
                Format($"    addl ${8 + (24 - image.Width) / 2}, %eax");
            }
            else
                CenterConstraintText(bounds, ConstraintX, ConstraintWidth, image.Width, "%eax");
            Line("    pushl %eax");
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
        }

        private void CenterConstraintText(string bounds, int position, int extent, int textSize, string result)
        {
            Format($"    movl {RectangleWord(bounds, extent)}, {result}");
            Format($"    subl ${textSize}, {result}");
            Format($"    sarl $1, {result}");
            Format($"    addl {RectangleWord(bounds, position)}, {result}");
        }

        private void EmitConstraintCaption(string bounds, Widget widget, Caption caption, string panel)
        {
            int height = widget.Scale * CellHeight;
            int spacing = widget.LetterSpacing;
            if (caption.Binding is null)
            {
                CenterConstraintText(bounds, ConstraintY, ConstraintHeight, height, "%edx");
                if (widget.Image is not null && widget.Design?.ShowButtonImageCaption == true)
                {
                    Format($"    movl {RectangleWord(bounds, ConstraintX)}, %eax");
                    Line("    addl $38, %eax");
                }
                else
                    CenterConstraintText(bounds, ConstraintX, ConstraintWidth, caption.MaximumWidth, "%eax");
                DrawText(caption.Prefix, "%edx", widget.Foreground, widget.Scale, "%eax", spacing);
                return;
            }

            hasCounterCaption = true;
            (drawingApplication?.ConstraintCaptions ?? mainConstraintCaptions).Add(new ConstraintCaption(new(panel, bounds), height));
            Line("    pushl %ebx");
            Line("    pushl %edi");
            Line("    pushl %esi");
            string counter = Address(drawingApplication?.CounterLabel ?? "boot_view_counter");
            int cell = TextAdvance(widget.Scale, spacing);
            int prefixWidth = caption.Prefix.Length * cell;
            int affixWidth = prefixWidth + caption.Suffix.Length * cell;
            Format($"    movl {counter}, %eax");
            Line("    call boot_view_counter_digits");
            Format($"    imull ${cell}, %eax, %edi");
            Format($"    movl {RectangleWord(bounds, ConstraintWidth)}, %ebx");
            Format($"    subl ${affixWidth - spacing}, %ebx");
            Line("    subl %edi, %ebx");
            Line("    sarl $1, %ebx");
            Format($"    addl {RectangleWord(bounds, ConstraintX)}, %ebx");
            CenterConstraintText(bounds, ConstraintY, ConstraintHeight, height, "%esi");
            if (caption.Prefix.Length != 0)
                DrawText(caption.Prefix, "%esi", widget.Foreground, widget.Scale, "%ebx", spacing);
            Push(spacing, widget.Scale, widget.Foreground);
            Format($"    pushl {counter}");
            Line("    pushl %esi");
            Format($"    leal {prefixWidth}(%ebx), %eax");
            Line("    pushl %eax");
            Line("    call boot_gui_number_spaced");
            Line("    addl $24, %esp");
            if (caption.Suffix.Length != 0)
            {
                Format($"    leal {prefixWidth}(%ebx,%edi), %eax");
                DrawText(caption.Suffix, "%esi", widget.Foreground, widget.Scale, "%eax", spacing);
            }
            Line("    popl %esi");
            Line("    popl %edi");
            Line("    popl %ebx");
        }

        private static IEnumerable<ButtonTarget> ButtonHitOrder(IReadOnlyList<ButtonTarget> elements) =>
            elements.Count > 0 && elements[0].Constraint is not null ? elements.Reverse() : elements;

        private void EmitButtonHitTest(ButtonTarget button, string ifOutside, ScreenAnchor anchor)
        {
            if (button.Constraint is not { } target)
            {
                EmitHitTest(button.Bounds, ifOutside, anchor);
                return;
            }

            TestRectangle(target.Panel);
            TestRectangle(target.Child);

            void TestRectangle(string bounds)
            {
                TestAxis("%eax", bounds, ConstraintX, ConstraintWidth);
                TestAxis("%edx", bounds, ConstraintY, ConstraintHeight);
            }
            void TestAxis(string coordinate, string bounds, int position, int extent)
            {
                Format($"    movl {coordinate}, %ecx");
                Format($"    subl {RectangleWord(bounds, position)}, %ecx");
                Format($"    cmpl {RectangleWord(bounds, extent)}, %ecx");
                Format($"    jae {ifOutside}");
            }
        }

        private void EmitConstraintCaptionUpdates(IReadOnlyList<ConstraintCaption> captions)
        {
            foreach (ConstraintCaption caption in captions)
            {
                string done = NewConstraintLabel("caption_unchanged");
                string label = caption.Bounds.Child;
                string panel = caption.Bounds.Panel;
                const int maximumFramebufferWidth = 2560; // GUI_MAX_WIDTH in FreestandingGraphics.s.
                updateBufferBytes = Math.Max(updateBufferBytes, maximumFramebufferWidth * caption.Height * sizeof(int));
                Line("    pushl %ebx");
                Line("    pushl %esi");
                Line("    pushl %edi");
                Format($"    movl {RectangleWord(label, ConstraintX)}, %esi");
                Format($"    movl {RectangleWord(label, ConstraintWidth)}, %ecx");
                Line("    addl %esi, %ecx");
                Format($"    movl {RectangleWord(panel, ConstraintX)}, %edi");
                Format($"    movl {RectangleWord(panel, ConstraintWidth)}, %eax");
                Line("    addl %edi, %eax");
                Line("    cmpl %edi, %esi");
                Line("    cmovl %edi, %esi");
                Line("    cmpl %eax, %ecx");
                Line("    cmovg %eax, %ecx");
                ClampConstraintExtent("%esi", "%edx");
                Format($"    movl {Address("boot_gui_width")}, %eax");
                Line("    cmpl %eax, %ecx");
                Line("    cmovg %eax, %ecx");
                Line("    subl %esi, %ecx");
                Format($"    jle {done}");

                Format($"    movl {RectangleWord(label, ConstraintY)}, %edi");
                Format($"    movl {RectangleWord(label, ConstraintHeight)}, %ebx");
                Line("    addl %edi, %ebx");
                CenterConstraintText(label, ConstraintY, ConstraintHeight, caption.Height, "%edx");
                Format($"    leal {caption.Height}(%edx), %eax");
                Line("    cmpl %edi, %edx");
                Line("    cmovl %edi, %edx");
                Line("    cmpl %ebx, %eax");
                Line("    cmovg %ebx, %eax");
                Format($"    movl {RectangleWord(panel, ConstraintY)}, %edi");
                Format($"    movl {RectangleWord(panel, ConstraintHeight)}, %ebx");
                Line("    addl %edi, %ebx");
                Line("    cmpl %edi, %edx");
                Line("    cmovl %edi, %edx");
                Line("    cmpl %ebx, %eax");
                Line("    cmovg %ebx, %eax");
                ClampConstraintExtent("%edx", "%ebx");
                Format($"    movl {Address("boot_gui_height")}, %ebx");
                Line("    cmpl %ebx, %eax");
                Line("    cmovg %ebx, %eax");
                Line("    subl %edx, %eax");
                Format($"    jle {done}");
                Line("    pushl %eax");
                Line("    pushl %ecx");
                Line("    pushl %edx");
                Line("    pushl %esi");
                Line("    call boot_gui_update_begin");
                Line("    addl $16, %esp");
                Line("    call boot_view_paint_scene");
                Line("    call boot_gui_update_end");
                Format($"{done}:");
                Line("    popl %edi");
                Line("    popl %esi");
                Line("    popl %ebx");
            }
        }

        private void EmitConstraintData()
        {
            if (constraintRectangles.Count == 0)
                return;
            Line(".balign 4");
            foreach (string rectangle in constraintRectangles)
            {
                Format($"{rectangle}:");
                Format($"    .zero {ConstraintRectangleBytes}");
            }
            if (constraintRadiusCount == 0)
                return;
            Line("boot_constraint_radius_tables:");
            Line("    .long 0");
            for (int radius = 1; radius <= constraintRadiusCount; radius++)
            {
                if (!roundedBands.ContainsKey(radius))
                    roundedBands.Add(radius, RoundedCornerBands(radius));
                Format($"    .long {Address(RoundedTableLabel(radius))}");
            }
        }
    }
}
