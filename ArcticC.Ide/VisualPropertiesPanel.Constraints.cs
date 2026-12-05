using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualPropertiesPanel
{
    private readonly Label constraintNotice = MakeLabel(string.Empty, Color.FromArgb(247, 211, 134));
    private readonly Label constraintBounds = MakeConstraintReadout("Izračunane meje gradnika", ProjectDialogStyle.Text);
    private readonly Label constraintParent = MakeConstraintReadout("Nadrejeni gradnik", ProjectDialogStyle.Muted);

    private static Label MakeConstraintReadout(string name, Color color)
    {
        Label readout = MakeLabel(string.Empty, color);
        readout.AccessibleName = name;
        readout.Margin = new Padding(0, 0, 0, 3);
        readout.Visible = false;
        return readout;
    }

    internal void ShowCalculatedBounds(VisualConstraintRectangle? bounds, VisualDesignNode? parent = null,
        VisualConstraintSize? parentSize = null)
    {
        if (bounds is not { } box)
        {
            constraintBounds.Visible = constraintParent.Visible = false;
            return;
        }

        constraintBounds.Text = FormattableString.Invariant($"X {box.X} · Y {box.Y} · {box.Width} × {box.Height} px");
        constraintBounds.Visible = true;
        constraintParent.Visible = parent is not null;
        if (parent is null)
            return;

        string kind = parent.Kind.ToString();
        string? identity = parent.Constraints?.LayoutId;
        if (identity is null && (parent.Kind is VisualWidgetKind.Form or VisualWidgetKind.Window) && !string.IsNullOrWhiteSpace(parent.Text))
            identity = parent.Text;
        string description = identity is null ? kind : $"{kind} · {identity}";
        if (parentSize is { } size)
            description += FormattableString.Invariant($" · {size.Width} × {size.Height} px");
        constraintParent.Text = $"Nadrejeni · {description}";
    }

    private Control CreateConstraintFields()
    {
        var editor = Rows();
        Add(VisualWidgetProperty.LayoutId, "ID postavitve", "npr. shrani");
        Add(VisualWidgetProperty.ConstraintWidth, "Širina postavitve", "Content, Match ali velikost v px");
        Add(VisualWidgetProperty.ConstraintHeight, "Višina postavitve", "Content, Match ali velikost v px");
        Add(VisualWidgetProperty.LeftTo, "Leva povezava", "parent.Left ali ID.Right");
        Add(VisualWidgetProperty.RightTo, "Desna povezava", "parent.Right ali ID.Left");
        Add(VisualWidgetProperty.TopTo, "Zgornja povezava", "parent.Top ali ID.Bottom");
        Add(VisualWidgetProperty.BottomTo, "Spodnja povezava", "parent.Bottom ali ID.Top");
        Add(VisualWidgetProperty.LeftMargin, "Levi odmik (px)");
        Add(VisualWidgetProperty.RightMargin, "Desni odmik (px)");
        Add(VisualWidgetProperty.TopMargin, "Zgornji odmik (px)");
        Add(VisualWidgetProperty.BottomMargin, "Spodnji odmik (px)");
        Add(VisualWidgetProperty.HorizontalBias, "Vodoravna pristranskost (%)");
        Add(VisualWidgetProperty.VerticalBias, "Navpična pristranskost (%)");
        Add(VisualWidgetProperty.GuideOrientation, "Usmeritev vodila", "Horizontal ali Vertical");
        Add(VisualWidgetProperty.GuidePosition, "Položaj vodila", "Offset:24, EndOffset:24 ali Percent:50");
        Add(VisualWidgetProperty.BarrierEdge, "Rob pregrade", "Left, Right, Top ali Bottom");
        Add(VisualWidgetProperty.BarrierReferences, "Sklici pregrade", "npr. shrani,prekliči");
        Add(VisualWidgetProperty.BarrierMargin, "Odmik pregrade (px)");
        Add(VisualWidgetProperty.ChainStyle, "Razporeditev verige", "Spread, SpreadInside ali Packed");
        Add(VisualWidgetProperty.ChainReferences, "Člani verige", "npr. shrani,prekliči");
        Add(VisualWidgetProperty.ChainGap, "Razmik verige (px)");
        Add(VisualWidgetProperty.ChainBias, "Težišče verige (%)");
        return editor;

        void Add(VisualWidgetProperty property, string caption, string? hint = null)
        {
            AddRow(editor, CreateField(property, caption));
            if (hint is not null)
            {
                inputs[^1].Input.PlaceholderText = hint;
                inputs[^1].Input.AccessibleDescription = hint;
            }
        }
    }

    private void ShowConstraints(VisualDesignNode? node, VisualDesignNode? parent)
    {
        var issues = new List<string>();
        if (node?.Kind == VisualWidgetKind.Chain)
            issues.Add("Usmeritev, uteži in končni točki verige uredi v zavihku XML.");
        if (node?.ConstraintLayout is { Warnings.Count: > 0 } own)
            issues.Add($"Nevezane omejitve v skupini: {own.Warnings.Count}.");
        if (node is not null && parent?.ConstraintLayout is { } constraint)
        {
            int index = 0;
            while (index < parent.Children.Count && parent.Children[index].Id != node.Id)
                index++;
            foreach (VisualConstraintIssue issue in constraint.Warnings.Where(issue => issue.Index == index))
                issues.Add(issue.Message);
        }
        constraintNotice.Text = string.Join(Environment.NewLine, issues);
        constraintNotice.Visible = issues.Count != 0;
    }

    private static string? ReadConstraintValue(VisualDesignNode node, VisualWidgetProperty property)
    {
        return property switch
        {
            VisualWidgetProperty.GuideOrientation => node.ConstraintGuide?.Orientation.ToString(),
            VisualWidgetProperty.GuidePosition => node.ConstraintGuide is { } guide
                ? FormattableString.Invariant($"{guide.PositionKind}:{guide.Position}") : null,
            VisualWidgetProperty.BarrierEdge => node.ConstraintBarrier?.Edge.ToString(),
            VisualWidgetProperty.BarrierReferences => node.ConstraintBarrier is { } barrier ? string.Join(',', barrier.References) : null,
            VisualWidgetProperty.BarrierMargin => Number(node.ConstraintBarrier?.Margin),
            VisualWidgetProperty.ChainStyle => node.ConstraintChain?.Style.ToString(),
            VisualWidgetProperty.ChainReferences => node.ConstraintChain is { } chain ? string.Join(',', chain.References) : null,
            VisualWidgetProperty.ChainGap => Number(node.ConstraintChain?.Gap),
            VisualWidgetProperty.ChainBias => Number(node.ConstraintChain?.Bias),
            _ => node.Constraints is { } constraints ? ReadAnchorValue(constraints, node, property) : null,
        };
    }

    private static string? ReadAnchorValue(VisualConstraints metadata, VisualDesignNode node, VisualWidgetProperty property) =>
        property switch
        {
            VisualWidgetProperty.LayoutId => metadata.LayoutId,
            VisualWidgetProperty.ConstraintWidth => metadata.MatchWidth ? "Match" : Number(node.Width) ?? "Content",
            VisualWidgetProperty.ConstraintHeight => metadata.MatchHeight ? "Match" : Number(node.Height) ?? "Content",
            VisualWidgetProperty.LeftTo => FormatConstraintAnchor(metadata.LeftTo),
            VisualWidgetProperty.RightTo => FormatConstraintAnchor(metadata.RightTo),
            VisualWidgetProperty.TopTo => FormatConstraintAnchor(metadata.TopTo),
            VisualWidgetProperty.BottomTo => FormatConstraintAnchor(metadata.BottomTo),
            VisualWidgetProperty.LeftMargin => Number(metadata.LeftMargin),
            VisualWidgetProperty.RightMargin => Number(metadata.RightMargin),
            VisualWidgetProperty.TopMargin => Number(metadata.TopMargin),
            VisualWidgetProperty.BottomMargin => Number(metadata.BottomMargin),
            VisualWidgetProperty.HorizontalBias => Number(metadata.HorizontalBias),
            VisualWidgetProperty.VerticalBias => Number(metadata.VerticalBias),
            _ => null,
        };

    private static string? FormatConstraintAnchor(VisualConstraintAnchor? anchor) => anchor is null ? null : $"{anchor.Target ?? "parent"}.{anchor.Edge}";
    private static string? Number(int? value) => value?.ToString(CultureInfo.InvariantCulture);
}
