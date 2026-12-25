using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class VisualDesignerSelectionTests
{
    private static VisualDesignerLayout Read(string xml) => VisualDesignerLayout.Parse(xml, "layout.arcticui");

    private const string Form = "<Form Title='Čas'>\r\n" +
        "  <TextBlock Text='Vrednost &gt; 0' />\r\n" +
        "  <!-- Opomba -->\r\n" +
        "  <StackPanel><Button Text='Dodaj' Click='Add' /></StackPanel>\r\n" +
        "  <Button Text='Nazaj' />\r\n" +
        "</Form>";

    [Fact]
    public void ReorderKeepsTheOriginalXmlAndReturnsTheNewPreorderIds()
    {
        var down = Read(Form).EditSelection([2, 1], VisualSelectionCommand.MoveDown);
        Assert.Equal([2, 3], down.Selection);
        var moved = Read(down.Source);
        Assert.Equal("Nazaj", moved.GetNode(1).Text);
        Assert.Equal("Vrednost > 0", moved.GetNode(2).Text);
        Assert.Equal("Add", Assert.Single(moved.GetNode(3).Children).Handler);
        var up = moved.EditSelection(down.Selection, VisualSelectionCommand.MoveUp);
        Assert.Equal(Form, up.Source);
        Assert.Equal([1, 2], up.Selection);
    }

    [Fact]
    public void NoncontiguousSelectionMovesAsSeparateRuns()
    {
        var layout = Read("<Window><StackPanel><Button Text='A'/><Button Text='B'/><Button Text='C'/><Button Text='D'/></StackPanel></Window>");
        var result = layout.EditSelection([5, 3], VisualSelectionCommand.MoveUp);
        Assert.Equal([2, 4], result.Selection);
        Assert.Equal("BADC", string.Concat(Read(result.Source).GetNode(1).Children.Select(child => child.Text)));
    }

    [Fact]
    public void DuplicatingASubtreeKeepsEventsAndDeletingTheCopiesRestoresBytes()
    {
        var result = Read(Form).EditSelection([2, 1], VisualSelectionCommand.Duplicate);
        Assert.Equal([4, 5], result.Selection);
        var copy = Read(result.Source);
        Assert.Equal("Add", copy.GetNode(6).Handler);
        Assert.Contains("  <TextBlock Text='Vrednost &gt; 0' />\r\n  <StackPanel>", result.Source);
        var original = copy.EditSelection(result.Selection, VisualSelectionCommand.Delete);
        Assert.Equal(Form, original.Source);
        Assert.Equal([0], original.Selection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GroupingCreatesANewPanelAroundContiguousChildrenAndKeepsComments(bool row)
    {
        var result = Read(Form).EditSelection([2, 1], row ? VisualSelectionCommand.GroupHorizontal : VisualSelectionCommand.GroupVertical);
        var group = Read(result.Source).GetNode(Assert.Single(result.Selection));
        Assert.Equal(VisualWidgetKind.StackPanel, group.Kind);
        Assert.Equal(row ? VisualOrientation.Horizontal : VisualOrientation.Vertical, group.Orientation);
        Assert.Equal(2, group.Children.Count);
        Assert.Equal("Add", group.Children[1].Children[0].Handler);
        Assert.Contains("<!-- Opomba -->", result.Source);
        Assert.DoesNotContain("\n", result.Source.Replace("\r\n", ""));
        var ungrouped = Read(result.Source).EditSelection(result.Selection, VisualSelectionCommand.Ungroup);
        Assert.Equal(Form, ungrouped.Source);
        Assert.Equal([1, 2], ungrouped.Selection);
    }

    [Fact]
    public void RejectsMixedParentsRepeatedNodesRootAndUnavailableActions()
    {
        var design = Read(Form);
        Assert.Empty(design.SelectionCommands([]));
        Assert.Empty(design.SelectionCommands([0]));
        Assert.Empty(design.SelectionCommands([1, 3]));
        Assert.Empty(design.SelectionCommands([2, 2]));
        Assert.Empty(design.SelectionCommands([99]));
        Assert.DoesNotContain(VisualSelectionCommand.MoveUp, design.SelectionCommands([1]));
        Assert.DoesNotContain(VisualSelectionCommand.MoveDown, design.SelectionCommands([4]));
        Assert.Throws<VisualMarkupException>(() => design.EditSelection([1, 4], VisualSelectionCommand.GroupVertical));
        Assert.Throws<VisualMarkupException>(() => design.EditSelection([3, 4], VisualSelectionCommand.Delete));
        Assert.Throws<VisualMarkupException>(() => design.EditSelection([1, 2], VisualSelectionCommand.AlignLeft));
        Assert.Empty(VisualDesignerLayout.Parse("<Window><Button Text='A'/></Window>", ProjectWorkspace.BootLayoutFileName).SelectionCommands([1]));
        Assert.DoesNotContain(VisualSelectionCommand.Duplicate, Read("<Window><TextBox /></Window>").SelectionCommands([1]));
        var styled = Read("<Form><StackPanel Background='#ffffff'><TextBox /></StackPanel></Form>");
        Assert.DoesNotContain(VisualSelectionCommand.Ungroup, styled.SelectionCommands([1]));
        Assert.DoesNotContain(VisualSelectionCommand.Duplicate, styled.SelectionCommands([1]));
    }

    private const string Constrained = """
        <Window><ConstraintLayout>
            <Button Text="A" LeftTo="parent.Left" LeftMargin="20" TopTo="parent.Top" TopMargin="7" Width="40" Height="20" />
            <Button Text='B > A' LayoutId='item' LeftTo='parent.Left' RightTo='parent.Right' HorizontalBias='90'
                TopTo='parent.Top' TopMargin='42' Width='40' Height='20' />
            <Button Text="C" LayoutId="item2" LeftTo="parent.Left" TopTo="parent.Top" TopMargin="78" Width="40" Height="20" />
        </ConstraintLayout></Window>
        """;

    [Fact]
    public void AlignUsesTheFirstSiblingAndFreshNamesAndLeavesTheOtherAxisIntact()
    {
        var result = Read(Constrained).EditSelection([4, 2, 3], VisualSelectionCommand.AlignLeft);
        Assert.Contains("Text='B > A' LayoutId='item'", result.Source);
        Assert.DoesNotContain("RightTo=", result.Source);
        Assert.DoesNotContain("HorizontalBias=", result.Source);
        var layout = Read(result.Source);
        Assert.Equal("item3", layout.GetNode(2).Constraints!.LayoutId);
        Assert.Equal(new VisualConstraintAnchor("item3", VisualConstraintEdge.Left), layout.GetNode(3).Constraints!.LeftTo);
        var rectangles = layout.GetNode(1).ConstraintLayout!.Arrange(320, 480, (_, _) => new(5, 5));
        Assert.All(rectangles, rect => Assert.Equal(20, rect.X));
        Assert.Equal([7, 42, 78], rectangles.Select(rect => rect.Y));
    }

    [Fact]
    public void HorizontalChainReflowsAndVerticalAlignmentRemainsIndependent()
    {
        var group = Read(Constrained).EditSelection([4, 3, 2], VisualSelectionCommand.DistributeHorizontal);
        var aligned = Read(group.Source).EditSelection(group.Selection, VisualSelectionCommand.AlignBottom);
        var layout = Read(aligned.Source);
        Assert.Equal([2, 3, 4], aligned.Selection);
        Assert.Equal(["item3", "item", "item2"], layout.GetNode(5).ConstraintChain!.References);
        foreach (int width in new[] { 320, 720 })
        {
            var boxes = layout.GetNode(1).ConstraintLayout!.Arrange(width, 140, (_, _) => new(5, 5));
            int gap = (width - 120) / 4;
            Assert.Equal([gap, gap * 2 + 40, gap * 3 + 80], boxes.Take(3).Select(box => box.X));
            Assert.All(boxes.Take(3), box => Assert.Equal(7, box.Y));
        }
        Assert.Throws<VisualMarkupException>(() => layout.EditSelection([2, 3], VisualSelectionCommand.AlignRight));
        Assert.Throws<VisualMarkupException>(() => layout.EditSelection([2, 3], VisualSelectionCommand.DistributeHorizontal));
    }

    [Fact]
    public void VerticalDistributionWorksForWidgetsWithoutAuthoredAttributes()
    {
        var ui = Read("<Form><ConstraintLayout><StackPanel /><StackPanel /></ConstraintLayout></Form>");
        var result = ui.EditSelection([2, 3], VisualSelectionCommand.DistributeVertical);
        Assert.Equal(VisualOrientation.Vertical, Read(result.Source).GetNode(4).ConstraintChain!.Orientation);
    }

    [Fact]
    public void CopiesOnlyRemapLinksBetweenSelectedPeers()
    {
        var ui = Read("""
            <Window><ConstraintLayout>
                <Guideline LayoutId='edge' Orientation='Vertical' Percent='15' />
                <Button Text='A' LayoutId='first' LeftTo='edge.Left'/>
                <Button Text='B' LayoutId='second' LeftTo='first.Right' Click='Open'/>
                <Barrier Edge='Right' LayoutId='end' References='first,second'/>
                <TextBlock LayoutId='firstCopy' Text='D' />
            </ConstraintLayout></Window>
            """);
        var result = ui.EditSelection([3, 4, 5], VisualSelectionCommand.Duplicate);
        var updated = Read(result.Source);
        Assert.Equal([6, 7, 8], result.Selection);
        Assert.Equal("firstCopy2", updated.GetNode(6).Constraints!.LayoutId);
        Assert.Equal("edge", updated.GetNode(6).Constraints!.LeftTo!.Target);
        Assert.Equal("firstCopy2", updated.GetNode(7).Constraints!.LeftTo!.Target);
        Assert.Equal("Open", updated.GetNode(7).Handler);
        Assert.Equal(["firstCopy2", "secondCopy"], updated.GetNode(8).ConstraintBarrier!.References);
        Assert.Throws<VisualMarkupException>(() => updated.EditSelection([3], VisualSelectionCommand.Delete));
    }

    [Fact]
    public void CopyPreservesTheLocalScopeOfNestedConstraints()
    {
        var ui = Read("""
            <Window><ConstraintLayout>
                <ConstraintLayout LayoutId='box'>
                    <Button Text='Nested' LayoutId='box'/>
                    <Button Text='Nested B' LeftTo='box.Right'/>
                </ConstraintLayout>
                <Button Text='Top' LeftTo='box.Right'/>
            </ConstraintLayout></Window>
            """);
        var result = ui.EditSelection([2, 5], VisualSelectionCommand.Duplicate);
        var after = Read(result.Source);
        Assert.Equal([6, 9], result.Selection);
        Assert.Equal("boxCopy", after.GetNode(6).Constraints!.LayoutId);
        Assert.Equal("box", after.GetNode(7).Constraints!.LayoutId);
        Assert.Equal("box", after.GetNode(8).Constraints!.LeftTo!.Target);
        Assert.Equal("boxCopy", after.GetNode(9).Constraints!.LeftTo!.Target);
    }

    [Fact]
    public void RightAlignmentFollowsTheFirstButtonOnResizeWithoutMovingOtherWidgets()
    {
        var ui = Read("""
            <Form><ConstraintLayout>
                <Button Text='Anchor' RightTo='parent.Right' RightMargin='12' Width='75'/>
                <Button Text='Other' LeftTo='parent.Left' LeftMargin='9' Width='52'/>
                <Button Text='Narrow' LeftTo='parent.Left' LeftMargin='3' Width='23'/>
            </ConstraintLayout></Form>
            """);
        var result = ui.EditSelection([4, 2], VisualSelectionCommand.AlignRight);
        var plan = Read(result.Source).GetNode(1).ConstraintLayout!;
        foreach (int width in new[] { 320, 600 })
        {
            var boxes = plan.Arrange(width, 120, (_, _) => new(5, 5));
            Assert.Equal(9, boxes[1].X);
            Assert.Equal(width - 12, boxes[0].X + boxes[0].Width);
            Assert.Equal(width - 12, boxes[2].X + boxes[2].Width);
        }
    }

    [Fact]
    public void InvalidConstraintSelectionLeavesTheSourceIntact()
    {
        const string xml = """
            <Window><ConstraintLayout>
                <Button Text='A' LeftTo='second.Right'/>
                <Button Text='B' LayoutId='second'/>
                <Button Text='C' Width='Match' LeftTo='parent.Left' RightTo='parent.Right'/>
            </ConstraintLayout></Window>
            """;
        var design = Read(xml);
        Assert.Throws<VisualMarkupException>(() => design.EditSelection([2, 3], VisualSelectionCommand.AlignLeft));
        Assert.Throws<VisualMarkupException>(() => design.EditSelection([2, 4], VisualSelectionCommand.AlignLeft));
        Assert.Equal(xml, design.SetForm(false));
    }
}
