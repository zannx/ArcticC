namespace ArcticC.Projects;

internal enum VisualConstraintEdge { Left, Right, Top, Bottom }
internal enum VisualConstraintSizing { Content, Fixed, Match }
internal enum VisualGuidePositionKind { Offset, EndOffset, Percent }
internal enum VisualConstraintChainStyle { Spread, SpreadInside, Packed }

internal sealed record VisualConstraintAnchor(string? Target, VisualConstraintEdge Edge);
internal sealed record VisualConstraintGuide(VisualOrientation Orientation, VisualGuidePositionKind PositionKind, int Position)
{
    internal bool PlacesHorizontalCoordinate => Orientation == VisualOrientation.Vertical;
}
internal sealed record VisualConstraintBarrier(VisualConstraintEdge Edge, IReadOnlyList<string> References, int Margin)
{
    internal bool PlacesHorizontalCoordinate => Edge is VisualConstraintEdge.Left or VisualConstraintEdge.Right;
}
internal sealed record VisualConstraintChain(VisualOrientation Orientation, IReadOnlyList<string> References,
    VisualConstraintAnchor Near, VisualConstraintAnchor Far, int NearMargin, int FarMargin, int Bias,
    VisualConstraintChainStyle Style, int Gap, IReadOnlyList<int>? Weights);

internal sealed record VisualConstraints
{
    internal string? LayoutId { get; init; }
    internal VisualConstraintAnchor? LeftTo { get; init; }
    internal VisualConstraintAnchor? RightTo { get; init; }
    internal VisualConstraintAnchor? TopTo { get; init; }
    internal VisualConstraintAnchor? BottomTo { get; init; }
    internal int LeftMargin { get; init; }
    internal int RightMargin { get; init; }
    internal int TopMargin { get; init; }
    internal int BottomMargin { get; init; }
    internal int HorizontalBias { get; init; } = 50;
    internal int VerticalBias { get; init; } = 50;
    internal bool MatchWidth { get; init; }
    internal bool MatchHeight { get; init; }
}

internal readonly record struct VisualConstraintSize(int Width, int Height);
internal readonly record struct VisualConstraintRectangle(int X, int Y, int Width, int Height);
internal readonly record struct VisualConstraintTarget(int Index, bool FarEdge)
{
    internal const int Parent = -1;
}

internal sealed record VisualConstraintStep(int Index, VisualConstraintTarget? Near, VisualConstraintTarget? Far,
    int NearMargin, int FarMargin, int Bias, VisualConstraintSizing Sizing, int Size)
{
    internal VisualConstraintBarrierStep? Barrier { get; init; }
    internal VisualConstraintChainStep? Chain { get; init; }
    internal bool SuppliedByChain { get; init; }
}

internal sealed record VisualConstraintBarrierStep(IReadOnlyList<VisualConstraintTarget> Targets, bool FarEdge, int Margin);
internal sealed record VisualConstraintChainStep(VisualConstraintChainStyle Style, int Gap, IReadOnlyList<VisualConstraintChainMember> Members);
internal sealed record VisualConstraintChainMember(int Index, VisualConstraintSizing Sizing, int Size, int Weight, int NearMargin, int FarMargin);

internal sealed record VisualConstraintIssue(int Index, string Attribute, string Message);

internal sealed class InvalidVisualConstraintException(VisualConstraintIssue issue) : Exception(issue.Message)
{
    internal VisualConstraintIssue Issue { get; } = issue;
}

internal sealed class VisualConstraintLayout
{
    private readonly IReadOnlyList<VisualDesignNode> children;

    private VisualConstraintLayout(IReadOnlyList<VisualDesignNode> children, List<VisualConstraintStep> horizontal,
        List<VisualConstraintStep> vertical, List<VisualConstraintIssue> warnings)
    {
        this.children = children;
        Horizontal = horizontal.AsReadOnly();
        Vertical = vertical.AsReadOnly();
        Warnings = warnings.AsReadOnly();
    }

    internal IReadOnlyList<VisualConstraintStep> Horizontal { get; }
    internal IReadOnlyList<VisualConstraintStep> Vertical { get; }
    internal IReadOnlyList<VisualConstraintIssue> Warnings { get; }

    internal static VisualConstraintLayout Compile(IReadOnlyList<VisualDesignNode> children)
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < children.Count; index++)
        {
            if (children[index].Constraints?.LayoutId is { } name && !names.TryAdd(name, index))
                throw Invalid(index, "LayoutId", $"LayoutId '{name}' is already used in this ConstraintLayout.");
        }

        var warnings = new List<VisualConstraintIssue>();
        var horizontal = CompileAxis(children, names, horizontal: true, warnings);
        var vertical = CompileAxis(children, names, horizontal: false, warnings);
        return new VisualConstraintLayout(children, horizontal, vertical, warnings);
    }

    internal VisualConstraintRectangle[] Arrange(int width, int height, Func<VisualDesignNode, int?, VisualConstraintSize> measure)
    {
        Interval[] horizontal = ArrangeAxis(width, Horizontal, index => measure(children[index], null).Width);
        Interval[] vertical = ArrangeAxis(height, Vertical, index => measure(children[index], horizontal[index].Size).Height);
        var boxes = new VisualConstraintRectangle[children.Count];
        for (int index = 0; index < boxes.Length; index++)
            boxes[index] = new(horizontal[index].Start, vertical[index].Start, horizontal[index].Size, vertical[index].Size);
        return boxes;
    }

    private static List<VisualConstraintStep> CompileAxis(IReadOnlyList<VisualDesignNode> children,
        Dictionary<string, int> names, bool horizontal, List<VisualConstraintIssue> warnings)
    {
        string axis = horizontal ? "horizontal" : "vertical";
        string nearAttribute = horizontal ? "LeftTo" : "TopTo";
        string farAttribute = horizontal ? "RightTo" : "BottomTo";
        var dependents = new List<int>?[children.Count];
        var incoming = new int[children.Count];
        var pending = new VisualConstraintStep[children.Count];
        var ready = new Queue<int>();
        int[] chainOfMember = new int[children.Count];
        Array.Fill(chainOfMember, -1);
        var chains = CompileChains(children, names, horizontal, chainOfMember);

        for (int index = 0; index < children.Count; index++)
        {
            VisualDesignNode node = children[index];
            int owner = chainOfMember[index];
            if (owner >= 0)
            {
                pending[index] = EmptyStep(index) with { SuppliedByChain = true };
                (dependents[owner] ??= []).Add(index);
                incoming[index]++;
                continue;
            }
            if (node.ConstraintChain is { } chain)
            {
                pending[index] = EmptyStep(index);
                if (chains[index] is { } group)
                {
                    pending[index] = pending[index] with
                    {
                        Near = ResolveAnchor(chain.Near, "StartTo"),
                        Far = ResolveAnchor(chain.Far, "EndTo"),
                        NearMargin = chain.NearMargin,
                        FarMargin = chain.FarMargin,
                        Bias = chain.Bias,
                        Chain = group,
                    };
                }
                if (incoming[index] == 0)
                    ready.Enqueue(index);
                continue;
            }
            if (node.ConstraintGuide is { } guide)
            {
                pending[index] = CompileGuide(index, guide, horizontal);
                ready.Enqueue(index);
                continue;
            }
            if (node.ConstraintBarrier is { } barrier)
            {
                pending[index] = EmptyStep(index);
                if (barrier.PlacesHorizontalCoordinate == horizontal)
                {
                    bool farEdge = IsFarEdge(barrier.Edge);
                    VisualConstraintTarget[] targets = barrier.References
                        .Select(name => ResolveSibling(name, farEdge, "References")).ToArray();
                    pending[index] = pending[index] with { Barrier = new(Array.AsReadOnly(targets), farEdge, barrier.Margin) };
                }
                if (incoming[index] == 0)
                    ready.Enqueue(index);
                continue;
            }
            VisualConstraints anchors = node.Constraints ?? new VisualConstraints();
            VisualConstraintTarget? near = ResolveAnchor(horizontal ? anchors.LeftTo : anchors.TopTo, nearAttribute);
            VisualConstraintTarget? far = ResolveAnchor(horizontal ? anchors.RightTo : anchors.BottomTo, farAttribute);
            int? fixedSize = horizontal ? node.Width : node.Height;
            bool match = horizontal ? anchors.MatchWidth : anchors.MatchHeight;
            if (match && (near is null || far is null))
                warnings.Add(new(index, horizontal ? "Width" : "Height", $"Match needs two {axis} anchors. Content size will be used until both are connected."));
            else if (near is null && far is null)
                warnings.Add(new(index, nearAttribute, $"This widget has no {axis} anchor. It will start at the parent's near edge."));

            var sizing = match && near is not null && far is not null ? VisualConstraintSizing.Match :
                fixedSize.HasValue ? VisualConstraintSizing.Fixed : VisualConstraintSizing.Content;
            pending[index] = new(index, near, far, horizontal ? anchors.LeftMargin : anchors.TopMargin,
                horizontal ? anchors.RightMargin : anchors.BottomMargin, horizontal ? anchors.HorizontalBias : anchors.VerticalBias,
                sizing, fixedSize.GetValueOrDefault());
            if (incoming[index] == 0)
                ready.Enqueue(index);

            VisualConstraintTarget? ResolveAnchor(VisualConstraintAnchor? anchor, string attribute)
            {
                if (anchor is null)
                    return null;
                if (horizontal != (anchor.Edge is VisualConstraintEdge.Left or VisualConstraintEdge.Right))
                    throw Invalid(index, attribute, $"{attribute} must target a {axis} edge.");
                bool farEdge = IsFarEdge(anchor.Edge);
                return anchor.Target is { } name ? ResolveSibling(name, farEdge, attribute) : new(VisualConstraintTarget.Parent, farEdge);
            }

            VisualConstraintTarget ResolveSibling(string name, bool farEdge, string attribute)
            {
                if (!names.TryGetValue(name, out int target))
                    throw Invalid(index, attribute, $"{attribute} refers to unknown sibling '{name}'.");
                if (target == index)
                    throw Invalid(index, attribute, $"{attribute} cannot refer to this widget's own edge.");
                VisualDesignNode sibling = children[target];
                if ((sibling.ConstraintGuide?.PlacesHorizontalCoordinate ?? sibling.ConstraintBarrier?.PlacesHorizontalCoordinate) is { } placesHorizontal &&
                    placesHorizontal != horizontal)
                    throw Invalid(index, attribute, $"{sibling.Kind} '{name}' does not set a {axis} position.");
                (dependents[target] ??= []).Add(index);
                incoming[index]++;
                return new(target, farEdge);
            }
        }

        var ordered = new List<VisualConstraintStep>(children.Count);
        while (ready.TryDequeue(out int index))
        {
            ordered.Add(pending[index]);
            foreach (int dependent in dependents[index] ?? [])
                if (--incoming[dependent] == 0)
                    ready.Enqueue(dependent);
        }
        if (ordered.Count != pending.Length)
            throw Invalid(Array.FindIndex(incoming, count => count > 0), nearAttribute, $"The {axis} constraints contain a cycle.");

        return ordered;
    }

    private static VisualConstraintChainStep?[] CompileChains(IReadOnlyList<VisualDesignNode> children,
        Dictionary<string, int> names, bool horizontal, int[] chainOfMember)
    {
        var groups = new VisualConstraintChainStep?[children.Count];
        for (int index = 0; index < children.Count; index++)
        {
            if (children[index].ConstraintChain is not { } chain || (chain.Orientation == VisualOrientation.Horizontal) != horizontal)
                continue;

            var members = new List<VisualConstraintChainMember>(chain.References.Count);
            for (int reference = 0; reference < chain.References.Count; reference++)
            {
                string name = chain.References[reference];
                if (!names.TryGetValue(name, out int memberIndex))
                    throw Invalid(index, "References", $"Chain refers to unknown sibling '{name}'.");
                VisualDesignNode member = children[memberIndex];
                if (member.Kind is VisualWidgetKind.Barrier or VisualWidgetKind.Guideline)
                    throw Invalid(index, "References", $"Chain member '{name}' must be a visible widget.");
                if (chainOfMember[memberIndex] >= 0)
                    throw Invalid(index, "References", $"'{name}' already belongs to a chain on this axis.");

                VisualConstraints constraints = member.Constraints!;
                if (horizontal ? constraints.LeftTo is not null || constraints.RightTo is not null :
                    constraints.TopTo is not null || constraints.BottomTo is not null)
                    throw Invalid(index, "References", $"Chain member '{name}' must leave its anchors on this axis to the chain.");

                int? fixedSize = horizontal ? member.Width : member.Height;
                bool match = horizontal ? constraints.MatchWidth : constraints.MatchHeight;
                VisualConstraintSizing sizing = match ? VisualConstraintSizing.Match :
                    fixedSize.HasValue ? VisualConstraintSizing.Fixed : VisualConstraintSizing.Content;
                members.Add(new(memberIndex, sizing, fixedSize.GetValueOrDefault(), chain.Weights?[reference] ?? 1,
                    horizontal ? constraints.LeftMargin : constraints.TopMargin, horizontal ? constraints.RightMargin : constraints.BottomMargin));
                chainOfMember[memberIndex] = index;
            }
            groups[index] = new(chain.Style, chain.Gap, members.AsReadOnly());
        }
        return groups;
    }

    private static VisualConstraintStep CompileGuide(int index, VisualConstraintGuide guide, bool horizontal)
    {
        VisualConstraintStep empty = EmptyStep(index);
        if (guide.PlacesHorizontalCoordinate != horizontal)
            return empty;

        var parentNear = new VisualConstraintTarget(VisualConstraintTarget.Parent, FarEdge: false);
        var parentFar = new VisualConstraintTarget(VisualConstraintTarget.Parent, FarEdge: true);
        return guide.PositionKind switch
        {
            VisualGuidePositionKind.Offset => empty with { Near = parentNear, NearMargin = guide.Position },
            VisualGuidePositionKind.EndOffset => empty with { Far = parentFar, FarMargin = guide.Position },
            _ => empty with { Near = parentNear, Far = parentFar, Bias = guide.Position },
        };
    }

    private static VisualConstraintStep EmptyStep(int index) => new(index, null, null, 0, 0, 50, VisualConstraintSizing.Fixed, 0);

    private static bool IsFarEdge(VisualConstraintEdge edge) => edge is VisualConstraintEdge.Right or VisualConstraintEdge.Bottom;

    private static Interval[] ArrangeAxis(int extent, IReadOnlyList<VisualConstraintStep> plan, Func<int, int> measure)
    {
        var result = new Interval[plan.Count];
        var parent = new Interval(0, Math.Max(0, extent));
        foreach (VisualConstraintStep step in plan)
        {
            if (step.SuppliedByChain)
                continue;
            if (step.Barrier is { } barrier)
            {
                int position = barrier.FarEdge ? barrier.Targets.Max(Coordinate) + barrier.Margin :
                    barrier.Targets.Min(Coordinate) - barrier.Margin;
                result[step.Index] = new(position, 0);
                continue;
            }
            int? near = step.Near is { } nearEdge ? Coordinate(nearEdge) + step.NearMargin : null;
            int? far = step.Far is { } farEdge ? Coordinate(farEdge) - step.FarMargin : null;
            int available = near.HasValue && far.HasValue ? Math.Max(0, far.Value - near.Value) : 0;
            if (step.Chain is { } chain)
            {
                ArrangeChain(chain, near!.Value, available, step.Bias, result, measure);
                continue;
            }
            int size = step.Sizing switch
            {
                VisualConstraintSizing.Match => available,
                VisualConstraintSizing.Fixed => step.Size,
                _ => Math.Max(0, measure(step.Index)),
            };
            int start = near.HasValue && far.HasValue ? near.Value + (int)((long)Math.Max(0, available - size) * step.Bias / 100) :
                near ?? (far.HasValue ? far.Value - size : 0);
            result[step.Index] = new(start, size);
        }
        return result;

        int Coordinate(VisualConstraintTarget target)
        {
            Interval bounds = target.Index == VisualConstraintTarget.Parent ? parent : result[target.Index];
            return target.FarEdge ? bounds.Start + bounds.Size : bounds.Start;
        }
    }

    private static void ArrangeChain(VisualConstraintChainStep chain, int start, int available, int bias,
        Interval[] result, Func<int, int> measure)
    {
        int count = chain.Members.Count;
        int occupied = chain.Gap * (count - 1);
        int totalWeight = 0;
        var sizes = new int[count];
        for (int index = 0; index < count; index++)
        {
            VisualConstraintChainMember member = chain.Members[index];
            if (member.Sizing == VisualConstraintSizing.Match)
                totalWeight += member.Weight;
            else
                sizes[index] = member.Sizing == VisualConstraintSizing.Fixed ? member.Size : Math.Max(0, measure(member.Index));
            occupied += sizes[index] + member.NearMargin + member.FarMargin;
        }

        int free = Math.Max(0, available - occupied);
        if (totalWeight > 0)
        {
            int previous = 0;
            int weight = 0;
            for (int index = 0; index < count; index++)
            {
                VisualConstraintChainMember member = chain.Members[index];
                if (member.Sizing != VisualConstraintSizing.Match)
                    continue;
                weight += member.Weight;
                int boundary = Scale(free, weight, totalWeight);
                sizes[index] = boundary - previous;
                previous = boundary;
            }
            free = 0;
        }

        for (int index = 0; index < count; index++)
        {
            VisualConstraintChainMember member = chain.Members[index];
            int offset = chain.Style switch
            {
                VisualConstraintChainStyle.Packed => Scale(free, bias, 100),
                VisualConstraintChainStyle.SpreadInside => Scale(free, index, count - 1),
                _ => Scale(free, index + 1, count + 1),
            };
            start += member.NearMargin;
            result[member.Index] = new(start + offset, sizes[index]);
            start += sizes[index] + member.FarMargin + chain.Gap;
        }

        static int Scale(int value, int numerator, int denominator) => (int)((long)value * numerator / denominator);
    }

    private static InvalidVisualConstraintException Invalid(int index, string attribute, string message) => new(new(index, attribute, message));

    private readonly record struct Interval(int Start, int Size);
}
