using System.Drawing.Drawing2D;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private static readonly VisualConstraintEdge[] ConstraintEdges = Enum.GetValues<VisualConstraintEdge>();
    private readonly List<ConstraintLinkPreview> constraintLinks = [];

    private ConstraintLinkPreview AttachConstraintLinks(Panel canvas, ConstraintSlot[] slots)
    {
        var links = new ConstraintLinkPreview(canvas, slots);
        constraintLinks.Add(links);
        foreach (VisualConstraintEdge edge in ConstraintEdges)
        {
            string caption = $"Povezava {edge}";
            var grip = new ConstraintGrip
            {
                Text = caption, AccessibleName = caption, AccessibleRole = AccessibleRole.Grip, TabStop = false,
                BackColor = Color.White, Margin = Padding.Empty,
                Visible = false, Cursor = Cursors.Cross,
            };
            buttonImageTooltip.SetToolTip(grip, "Povleci na rob starša ali na rob gradnika z ID-jem.");
            links.Grips.Add(edge, grip);
            canvas.Controls.Add(grip);
            grip.BringToFront();
            grip.MouseDown += (_, args) =>
            {
                if (args.Button != MouseButtons.Left || SelectedConstraintSlot(links) is not { } slot ||
                    !CommitPendingProperties() || grip.IsDisposed)
                    return;
                Point point = canvas.PointToClient(grip.PointToScreen(args.Location));
                links.Drag = new(slot, edge, grip, point, point);
                grip.Focus();
                grip.Capture = true;
            };
            grip.MouseMove += (_, args) =>
            {
                if (links.Drag is not { } drag || drag.Grip != grip)
                    return;
                links.Drag = drag with { Point = canvas.PointToClient(grip.PointToScreen(args.Location)) };
                canvas.Invalidate();
            };
            grip.MouseUp += (_, args) =>
            {
                if (args.Button != MouseButtons.Left || links.Drag is not { } drag || drag.Grip != grip)
                    return;
                Point point = canvas.PointToClient(grip.PointToScreen(args.Location));
                CancelConstraintDrag(links);
                if (Math.Abs(point.X - drag.Start.X) + Math.Abs(point.Y - drag.Start.Y) < Scale(5) ||
                    FindConstraintTarget(links, drag, point) is not { } target)
                    return;
                PropertyChanged?.Invoke(drag.Slot.Node.Id, ConstraintEdgeProperty(edge), $"{target.Target ?? "parent"}.{target.Edge}");
            };
            grip.MouseCaptureChanged += (_, _) =>
            {
                if (!grip.Capture && links.Drag?.Grip == grip)
                    CancelConstraintDrag(links);
            };
            grip.KeyDown += (_, args) =>
            {
                if (args.KeyCode != Keys.Escape || links.Drag?.Grip != grip)
                    return;
                args.SuppressKeyPress = true;
                CancelConstraintDrag(links);
            };
        }
        canvas.Paint += (_, args) => PaintConstraintLinks(links, args.Graphics);
        return links;
    }

    private void RefreshConstraintLinks()
    {
        foreach (ConstraintLinkPreview links in constraintLinks)
            PositionConstraintLinks(links);
    }

    private void PositionConstraintLinks(ConstraintLinkPreview links)
    {
        ConstraintSlot? slot = SelectedConstraintSlot(links);
        int size = Math.Max(6, Scale(9));
        foreach ((VisualConstraintEdge edge, ConstraintGrip grip) in links.Grips)
        {
            if (slot is null || links.Canvas.Width < size || links.Canvas.Height < size)
            {
                grip.Visible = false;
                continue;
            }
            Point anchor = EdgePoint(slot.Control.Bounds, edge);
            bool nearCanvas = anchor.X >= 0 && anchor.Y >= 0 && anchor.X <= links.Canvas.Width && anchor.Y <= links.Canvas.Height;
            if (nearCanvas)
            {
                int x = Math.Clamp(anchor.X - size / 2, 0, links.Canvas.Width - size);
                int y = Math.Clamp(anchor.Y - size / 2, 0, links.Canvas.Height - size);
                grip.SetBounds(x, y, size, size);
            }
            grip.Visible = nearCanvas;
        }
        links.Canvas.Invalidate();
    }

    private ConstraintSlot? SelectedConstraintSlot(ConstraintLinkPreview links) => links.Slots.FirstOrDefault(slot =>
        slot.Node.Id == selectedWidget?.Id && slot.Node.Constraints is not null &&
        ConstraintHelperOrientation(slot.Node) is null && slot.Control.Visible);

    private static void CancelConstraintDrag(ConstraintLinkPreview links)
    {
        if (links.Drag is not { } drag)
            return;
        links.Drag = null;
        if (!drag.Grip.IsDisposed)
            drag.Grip.Capture = false;
        if (!links.Canvas.IsDisposed)
            links.Canvas.Invalidate();
    }

    private VisualConstraintAnchor? FindConstraintTarget(ConstraintLinkPreview links, ConstraintDrag drag, Point pointer)
    {
        bool horizontal = IsHorizontalEdge(drag.Edge);
        int bestDistance = Scale(12) + 1;
        VisualConstraintAnchor? best = null;
        foreach (ConstraintSlot slot in links.Slots.Reverse())
        {
            if (slot.Node.Id == drag.Slot.Node.Id || !slot.Control.Visible || slot.Node.Constraints?.LayoutId is not { } target ||
                ConstraintHelperOrientation(slot.Node) is bool guide && guide != horizontal)
                continue;
            Include(slot.Control.Bounds, target);
        }
        Include(links.Canvas.ClientRectangle, null);
        return best;

        void Include(Rectangle bounds, string? target)
        {
            foreach (VisualConstraintEdge edge in ConstraintEdges)
            {
                if (IsHorizontalEdge(edge) != horizontal)
                    continue;
                Point nearest = EdgePoint(bounds, edge, pointer);
                int distance = Math.Abs(pointer.X - nearest.X) + Math.Abs(pointer.Y - nearest.Y);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = new(target, edge);
                }
            }
        }
    }

    private void PaintConstraintLinks(ConstraintLinkPreview links, Graphics graphics)
    {
        using var pen = new Pen(SelectionOutline, Scale(1)) { DashStyle = DashStyle.Dash };
        if (links.Slots.Any(slot => slot.Node.Id == selectedWidget?.Id) && selectedWidget?.ConstraintChain is { } chain)
        {
            var centers = new List<Point>();
            foreach (string reference in chain.References)
            {
                if (links.Slots.FirstOrDefault(slot => slot.Node.Constraints?.LayoutId == reference) is { } member)
                {
                    Rectangle bounds = member.Control.Bounds;
                    centers.Add(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
                }
            }
            if (centers.Count > 1)
                graphics.DrawLines(pen, centers.ToArray());
        }
        if (SelectedConstraintSlot(links) is { } slot && slot.Node.Constraints is { } anchors)
        {
            Draw(VisualConstraintEdge.Left, anchors.LeftTo);
            Draw(VisualConstraintEdge.Right, anchors.RightTo);
            Draw(VisualConstraintEdge.Top, anchors.TopTo);
            Draw(VisualConstraintEdge.Bottom, anchors.BottomTo);

            void Draw(VisualConstraintEdge edge, VisualConstraintAnchor? anchor)
            {
                if (anchor is null)
                    return;
                Rectangle? destination = anchor.Target is { } id
                    ? links.Slots.FirstOrDefault(item => item.Node.Constraints?.LayoutId == id)?.Control.Bounds
                    : links.Canvas.ClientRectangle;
                if (destination is Rectangle bounds)
                {
                    Point start = EdgePoint(slot.Control.Bounds, edge);
                    graphics.DrawLine(pen, start, EdgePoint(bounds, anchor.Edge, start));
                }
            }
        }
        if (links.Drag is { } drag)
            graphics.DrawLine(pen, EdgePoint(drag.Slot.Control.Bounds, drag.Edge), drag.Point);
    }

    private static bool IsHorizontalEdge(VisualConstraintEdge edge) => edge is VisualConstraintEdge.Left or VisualConstraintEdge.Right;

    private static VisualWidgetProperty ConstraintEdgeProperty(VisualConstraintEdge edge) => edge switch
    {
        VisualConstraintEdge.Left => VisualWidgetProperty.LeftTo,
        VisualConstraintEdge.Right => VisualWidgetProperty.RightTo,
        VisualConstraintEdge.Top => VisualWidgetProperty.TopTo,
        _ => VisualWidgetProperty.BottomTo,
    };

    private static Point EdgePoint(Rectangle bounds, VisualConstraintEdge edge, Point? near = null) => edge switch
    {
        VisualConstraintEdge.Left => new(bounds.Left, Math.Clamp(near?.Y ?? bounds.Top + bounds.Height / 2, bounds.Top, bounds.Bottom)),
        VisualConstraintEdge.Right => new(bounds.Right, Math.Clamp(near?.Y ?? bounds.Top + bounds.Height / 2, bounds.Top, bounds.Bottom)),
        VisualConstraintEdge.Top => new(Math.Clamp(near?.X ?? bounds.Left + bounds.Width / 2, bounds.Left, bounds.Right), bounds.Top),
        _ => new(Math.Clamp(near?.X ?? bounds.Left + bounds.Width / 2, bounds.Left, bounds.Right), bounds.Bottom),
    };

    private sealed class ConstraintLinkPreview(Panel canvas, ConstraintSlot[] slots)
    {
        internal Panel Canvas { get; } = canvas;
        internal ConstraintSlot[] Slots { get; } = slots;
        internal Dictionary<VisualConstraintEdge, ConstraintGrip> Grips { get; } = [];
        internal ConstraintDrag? Drag { get; set; }
    }

    private sealed class ConstraintGrip : Control
    {
        internal ConstraintGrip() => SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(SelectionOutline);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    private sealed record ConstraintDrag(ConstraintSlot Slot, VisualConstraintEdge Edge, ConstraintGrip Grip, Point Start, Point Point);
}
