using System.Text;
using System.Xml;

namespace ArcticC.Projects;

internal enum VisualSelectionCommand
{
    MoveUp, MoveDown, Duplicate, Delete, GroupHorizontal, GroupVertical, Ungroup,
    AlignLeft, AlignRight, AlignTop, AlignBottom, DistributeHorizontal, DistributeVertical,
}

internal sealed record VisualSelectionEdit(string Source, int[] Selection);

internal sealed partial class VisualDesignerLayout
{
    private sealed record Siblings(VisualDesignNode Parent, int[] Indices);

    private Siblings? SelectedSiblings(IReadOnlyCollection<int> selection)
    {
        if (selection.Count == 0 || Root.Role != VisualWidgetRole.None || Root.Terminal ||
            string.Equals(Path.GetFileName(path), ProjectWorkspace.BootLayoutFileName, StringComparison.OrdinalIgnoreCase) ||
            GetParent(selection.First()) is not { Kind: VisualWidgetKind.Window or VisualWidgetKind.Form or
                VisualWidgetKind.StackPanel or VisualWidgetKind.ConstraintLayout } parent)
            return null;

        var ids = selection.ToHashSet();
        int[] indices = Enumerable.Range(0, parent.Children.Count).Where(i => ids.Contains(parent.Children[i].Id)).ToArray();
        return indices.Length == selection.Count ? new(parent, indices) : null;
    }

    private static bool Supports(Siblings siblings, VisualSelectionCommand command)
    {
        var (parent, indices) = siblings;
        bool constraints = parent.Kind == VisualWidgetKind.ConstraintLayout;
        return command switch
        {
            VisualSelectionCommand.MoveUp => indices[0] > 0,
            VisualSelectionCommand.MoveDown => indices[^1] + 1 < parent.Children.Count,
            VisualSelectionCommand.Delete => true,
            VisualSelectionCommand.GroupHorizontal or VisualSelectionCommand.GroupVertical =>
                !constraints && indices[^1] - indices[0] + 1 == indices.Length,
            VisualSelectionCommand.Ungroup => !constraints && indices.Length == 1 && parent.Children[indices[0]] is
                { Kind: VisualWidgetKind.StackPanel, Children.Count: > 0, Width: null, Height: null, Foreground: null,
                    Background: null, FontSize: null, LetterSpacing: null, CornerRadius: null },
            VisualSelectionCommand.Duplicate => indices.All(i =>
                parent.Children[i].Kind != VisualWidgetKind.Chain && CanCopy(parent.Children[i])),
            VisualSelectionCommand.AlignLeft or VisualSelectionCommand.AlignRight or VisualSelectionCommand.AlignTop or
            VisualSelectionCommand.AlignBottom or VisualSelectionCommand.DistributeHorizontal or VisualSelectionCommand.DistributeVertical =>
                constraints && indices.Length >= 2 && indices.All(i => parent.Children[i].Kind is not
                    (VisualWidgetKind.Guideline or VisualWidgetKind.Barrier or VisualWidgetKind.Chain)),
            _ => false,
        };
    }

    private static bool CanCopy(VisualDesignNode node) =>
        node.Kind != VisualWidgetKind.TabStrip && (node.Kind != VisualWidgetKind.TextBox || node.Field is not null) &&
        node.Children.All(CanCopy);

    internal IEnumerable<VisualSelectionCommand> SelectionCommands(IReadOnlyCollection<int> selection) =>
        SelectedSiblings(selection) is { } siblings
            ? Enum.GetValues<VisualSelectionCommand>().Where(command => Supports(siblings, command)) : [];

    // Plan one atomic change against the displayed revision. Widget ids are preorder indices
    // and may shift when entire subtrees move. Re-resolve the selection after validation.
    internal VisualSelectionEdit EditSelection(IReadOnlyCollection<int> selection, VisualSelectionCommand command)
    {
        if (SelectedSiblings(selection) is not { } siblings || !Supports(siblings, command))
            throw new VisualMarkupException("Ukaz zahteva ustrezen izbor gradnikov v isti skupini.");

        var (parent, indices) = siblings;
        var children = parent.Children;
        ElementPosition[] positions = FindElementPositions();
        var edits = new List<(int Start, int End, string Text)>();
        int[] next = indices;

        (int Start, int End) Range(int index)
        {
            ElementPosition element = positions[children[index].Id];
            return (element.Start, FindOpeningEnd(element.CloseStart < 0 ? element.Start : element.CloseStart) + 1);
        }

        string Element(int index)
        {
            var (start, end) = Range(index);
            return source[start..end];
        }

        void Change(int index, string xml)
        {
            var (start, end) = Range(index);
            edits.Add((start, end, xml));
        }

        switch (command)
        {
            case VisualSelectionCommand.MoveUp:
            case VisualSelectionCommand.MoveDown:
                int delta = command == VisualSelectionCommand.MoveUp ? -1 : 1;
                int[] order = Enumerable.Range(0, children.Count).ToArray();
                foreach (int i in delta < 0 ? indices : indices.Reverse())
                    (order[i], order[i + delta]) = (order[i + delta], order[i]);
                for (int i = 0; i < order.Length; i++)
                    if (order[i] != i)
                        Change(i, Element(order[i]));
                next = indices.Select(i => i + delta).ToArray();
                break;

            case VisualSelectionCommand.Delete:
                foreach (int i in indices)
                {
                    var (start, end) = Range(i);
                    (start, end) = RemovalRange(start, end);
                    edits.Add((start, end, ""));
                }
                next = [];
                break;

            case VisualSelectionCommand.GroupHorizontal:
            case VisualSelectionCommand.GroupVertical:
                string direction = command == VisualSelectionCommand.GroupHorizontal ? "Horizontal" : "Vertical";
                int first = Range(indices[0]).Start;
                int last = Range(indices[^1]).End;
                string indent = LineIndent(first) is { } prefix ? newline + prefix : "";
                edits.Add((first, first, $"<StackPanel Orientation=\"{direction}\">" + indent));
                edits.Add((last, last, indent + "</StackPanel>"));
                next = [indices[0]];
                break;

            case VisualSelectionCommand.Ungroup:
                VisualDesignNode panel = children[indices[0]];
                ElementPosition wrapper = positions[panel.Id];
                var open = RemovalRange(wrapper.Start, FindOpeningEnd(wrapper.Start) + 1);
                var close = RemovalRange(wrapper.CloseStart, FindOpeningEnd(wrapper.CloseStart) + 1);
                edits.Add((open.Start, open.End, ""));
                edits.Add((close.Start, close.End, ""));
                next = Enumerable.Range(indices[0], panel.Children.Count).ToArray();
                break;

            case VisualSelectionCommand.Duplicate:
                var names = SiblingNames(children);
                var fields = FieldNames.ToHashSet(StringComparer.Ordinal);
                var copies = indices.Select(i => children[i].Constraints?.LayoutId).OfType<string>()
                    .ToDictionary(name => name, name => NextName(names, name + "Copy"), StringComparer.Ordinal);
                int tail = Range(indices[^1]).End;
                var duplicates = new StringBuilder();
                foreach (int i in indices)
                {
                    if (LineIndent(Range(i).Start) is { } space)
                        duplicates.Append(newline).Append(space);
                    string xml = CopyElement(children[i], Element(i), copies);
                    duplicates.Append(fields.Count == 0 ? xml : CopyFields(xml, fields));
                }
                edits.Add((tail, tail, duplicates.ToString()));
                next = Enumerable.Range(indices[^1] + 1, indices.Length).ToArray();
                break;

            default:
                ArrangeSelection(siblings, command, Element, Change, addition =>
                {
                    int closing = positions[parent.Id].CloseStart;
                    int start = Range(indices[0]).Start;
                    int at = closing - (LineIndent(closing)?.Length ?? 0);
                    edits.Add((at, at, LineIndent(start) is { } space ? space + addition + newline : addition));
                });
                break;
        }

        var result = new StringBuilder();
        int cursor = 0;
        foreach (var (start, end, text) in edits.OrderBy(edit => edit.Start))
        {
            result.Append(source, cursor, start - cursor).Append(text);
            cursor = end;
        }
        string updated = result.Append(source.AsSpan(cursor)).ToString();
        VisualDesignNode updatedParent = Parse(updated, path).GetNode(parent.Id);
        return new(updated, next.Length == 0 ? [parent.Id] : next.Select(i => updatedParent.Children[i].Id).ToArray());
    }

    private static HashSet<string> SiblingNames(IReadOnlyList<VisualDesignNode> children) =>
        children.Select(child => child.Constraints?.LayoutId).OfType<string>().ToHashSet(StringComparer.Ordinal);

    private static string NextName(HashSet<string> used, string stem)
    {
        string name = stem;
        for (int n = 2; !used.Add(name); n++)
            name = FormattableString.Invariant($"{stem}{n}");
        return name;
    }

    // Field keys belong to the whole form, including controls nested in copied groups.
    private static string CopyFields(string xml, HashSet<string> fields)
    {
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, VisualMarkup.CreateReaderSettings());
        int[] lines = FindLineStarts(xml);
        var result = new StringBuilder();
        int cursor = 0;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Name != "TextBox" || !reader.MoveToAttribute("Field"))
                continue;
            var info = (IXmlLineInfo)reader;
            int start = lines[info.LineNumber - 1] + info.LinePosition - 1;
            int open = xml.IndexOf(reader.QuoteChar, start);
            result.Append(xml, cursor, open + 1 - cursor).Append(NextName(fields, reader.Value + "Copy"));
            cursor = xml.IndexOf(reader.QuoteChar, open + 1);
            reader.MoveToElement();
        }
        return result.Append(xml.AsSpan(cursor)).ToString();
    }

    private static string CopyElement(VisualDesignNode node, string xml, Dictionary<string, string> copies)
    {
        // LayoutId values are local to the nearest ConstraintLayout. Only remap
        // links between copied siblings, leaving nested scopes and handlers intact.
        if (node.Constraints is not { } anchors)
            return xml;

        var changes = new Dictionary<string, string?>();
        if (anchors.LayoutId is { } name)
            changes["LayoutId"] = copies[name];
        CopyAnchor("LeftTo", anchors.LeftTo);
        CopyAnchor("RightTo", anchors.RightTo);
        CopyAnchor("TopTo", anchors.TopTo);
        CopyAnchor("BottomTo", anchors.BottomTo);
        if (node.ConstraintBarrier is { } barrier)
            changes["References"] = string.Join(',', barrier.References.Select(target => copies.GetValueOrDefault(target, target)));
        return RewriteAttributes(xml, changes);

        void CopyAnchor(string key, VisualConstraintAnchor? anchor)
        {
            if (anchor?.Target is { } target && copies.TryGetValue(target, out string? copy))
                changes[key] = $"{copy}.{anchor.Edge}";
        }
    }

    private static void ArrangeSelection(Siblings siblings, VisualSelectionCommand command, Func<int, string> element,
        Action<int, string> change, Action<string> append)
    {
        var (parent, indices) = siblings;
        bool horizontal = command is VisualSelectionCommand.AlignLeft or VisualSelectionCommand.AlignRight
            or VisualSelectionCommand.DistributeHorizontal;
        bool distribute = command is VisualSelectionCommand.DistributeHorizontal or VisualSelectionCommand.DistributeVertical;
        string edge = horizontal ? (command == VisualSelectionCommand.AlignRight ? "Right" : "Left")
            : (command == VisualSelectionCommand.AlignBottom ? "Bottom" : "Top");
        string near = horizontal ? "Left" : "Top", far = horizontal ? "Right" : "Bottom";
        string axis = horizontal ? "Horizontal" : "Vertical";
        var used = SiblingNames(parent.Children);
        var members = new List<string>();
        foreach (int i in indices)
        {
            VisualConstraints anchors = parent.Children[i].Constraints!;
            var changes = new Dictionary<string, string?>();
            if (distribute || i == indices[0])
            {
                if (anchors.LayoutId is not { } name)
                    changes["LayoutId"] = name = NextName(used, "item");
                members.Add(name);
            }
            if (distribute || i != indices[0])
            {
                if (!distribute && (horizontal ? anchors.MatchWidth : anchors.MatchHeight))
                    throw new VisualMarkupException("Za poravnavo nastavi velikost gradnika na vsebino ali stalno vrednost.");
                changes[near + "Margin"] = changes[far + "Margin"] = changes[axis + "Bias"] = null;
                changes[near + "To"] = changes[far + "To"] = null;
                if (!distribute)
                    changes[edge + "To"] = $"{members[0]}.{edge}";
            }
            if (changes.Count > 0)
                change(i, RewriteAttributes(element(i), changes));
        }
        if (distribute)
            append($"<Chain Orientation=\"{axis}\" References=\"{string.Join(',', members)}\" Style=\"Spread\" />");
    }

    // Only the opening tag changes. Preserve comments, quoted '>' characters and
    // all untouched attributes exactly, even inside a nested ConstraintLayout.
    private static string RewriteAttributes(string xml, Dictionary<string, string?> changes)
    {
        if (changes.Count == 0)
            return xml;

        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, VisualMarkup.CreateReaderSettings());
        reader.MoveToContent();
        int[] lines = FindLineStarts(xml);
        int cursor = reader.Name.Length + 1;
        var result = new StringBuilder().Append(xml, 0, cursor);
        while (reader.MoveToNextAttribute())
        {
            var info = (IXmlLineInfo)reader;
            int start = lines[info.LineNumber - 1] + info.LinePosition - 1;
            int open = xml.IndexOf(reader.QuoteChar, start);
            int close = xml.IndexOf(reader.QuoteChar, open + 1);
            if (changes.Remove(reader.Name, out string? value))
            {
                int gap = start;
                while (char.IsWhiteSpace(xml[gap - 1]))
                    gap--;
                result.Append(xml, cursor, gap - cursor);
                if (value is not null)
                    result.Append(xml, gap, open + 1 - gap).Append(EscapeAttribute(value, reader.QuoteChar)).Append(reader.QuoteChar);
            }
            else
                result.Append(xml, cursor, close + 1 - cursor);
            cursor = close + 1;
        }
        foreach (var (name, value) in changes)
            if (value is not null)
                result.Append(' ').Append(name).Append("=\"").Append(EscapeAttribute(value, '"')).Append('"');
        return result.Append(xml.AsSpan(cursor)).ToString();
    }
}
