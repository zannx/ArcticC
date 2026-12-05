using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class VisualConstraintLayoutTests
{
    [Fact]
    public void MarkupInspectionReportsWarningsAtTheirXmlLocation()
    {
        const string xml = """
            <Window>
              <ConstraintLayout>
                <Button Text="Preview" Width="Match" LeftTo="parent.Left" />
              </ConstraintLayout>
            </Window>
            """;
        var markup = VisualMarkup.Parse(xml, "layout.arcticui");
        Assert.Collection(markup.LayoutWarnings,
            width => { Assert.Equal(3, width.Line); Assert.Equal(28, width.Column); Assert.Contains("Match needs two", width.Message); },
            vertical => { Assert.Equal(3, vertical.Line); Assert.Equal(6, vertical.Column); Assert.Contains("vertical anchor", vertical.Message); });
    }

    [Theory]
    [InlineData(320, 200, 198, 288, 164)]
    [InlineData(560, 280, 378, 528, 244)]
    public void ReflowsSiblingAnchorsBiasAndStretchAtDifferentSizes(int width, int height, int buttonX, int bannerWidth, int bannerY)
    {
        const string xml = """
            <Window>
              <ConstraintLayout>
                <Button LayoutId="save" Text="Save" Click="save" Width="80" Height="24"
                        LeftTo="sidebar.Right" RightTo="parent.Right" LeftMargin="12" RightMargin="16" HorizontalBias="75"
                        TopTo="sidebar.Bottom" TopMargin="4" />
                <TextBlock LayoutId="sidebar" Text="Folders" Width="100" Height="30"
                           LeftTo="parent.Left" LeftMargin="8" TopTo="parent.Top" TopMargin="6" />
                <TextBlock Text="Ready" Width="Match" Height="24"
                           LeftTo="parent.Left" RightTo="parent.Right" LeftMargin="16" RightMargin="16"
                           BottomTo="parent.Bottom" BottomMargin="12" />
              </ConstraintLayout>
            </Window>
            """;

        VisualMarkup markup = VisualMarkup.Parse(xml, "layout.arcticui");
        VisualConstraintLayout plan = Assert.IsType<VisualConstraintLayout>(Assert.Single(markup.Root.Children).ConstraintLayout);
        VisualConstraintRectangle[] boxes = plan.Arrange(width, height, (_, _) => throw new InvalidOperationException("Fixed and match dimensions do not need measurement."));

        Assert.Equal(new VisualConstraintRectangle(buttonX, 40, 80, 24), boxes[0]);
        Assert.Equal(new VisualConstraintRectangle(8, 6, 100, 30), boxes[1]);
        Assert.Equal(new VisualConstraintRectangle(16, bannerY, bannerWidth, 24), boxes[2]);
        Assert.Empty(plan.Warnings);
        Assert.Contains("save", markup.Handlers);
    }

    [Fact]
    public void ContentHeightUsesResolvedWidthAndAxesResolveIndependently()
    {
        const string xml = """
            <Window><ConstraintLayout>
              <TextBlock LayoutId="body" Text="First" Width="Match" Height="Content"
                LeftTo="parent.Left" RightTo="aside.Left" RightMargin="6" TopTo="parent.Top" />
              <TextBlock LayoutId="aside" Text="Second" Width="40" Height="25"
                RightTo="parent.Right" TopTo="body.Bottom" />
            </ConstraintLayout></Window>
            """;
        VisualConstraintLayout plan = GetPlan(xml);

        VisualConstraintRectangle[] boxes = plan.Arrange(180, 90, (_, assignedWidth) =>
        {
            Assert.Equal(134, assignedWidth);
            return new(200, 39);
        });

        Assert.Equal(new VisualConstraintRectangle(0, 0, 134, 39), boxes[0]);
        Assert.Equal(new VisualConstraintRectangle(140, 39, 40, 25), boxes[1]);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void IncompleteConstraintsWarnAndRemainEditable()
    {
        VisualConstraintLayout plan = GetPlan("""
            <Window><ConstraintLayout><Button Text="Preview" Width="Match" LeftTo="parent.Left" LeftMargin="9" /></ConstraintLayout></Window>
            """);

        Assert.Collection(plan.Warnings, warning => Assert.Equal("Width", warning.Attribute),
            warning => Assert.Equal("TopTo", warning.Attribute));
        Assert.Equal(new VisualConstraintRectangle(9, 0, 70, 32), Assert.Single(plan.Arrange(100, 70, (_, _) => new(70, 32))));
    }

    [Fact]
    public void VeryNarrowViewportKeepsStretchNonNegative()
    {
        VisualConstraintLayout plan = GetPlan("""
            <Window><ConstraintLayout><TextBlock Text="Title" Width="Match" Height="12"
              LeftTo="parent.Left" LeftMargin="12" RightTo="parent.Right" RightMargin="12" TopTo="parent.Top" />
            </ConstraintLayout></Window>
            """);

        Assert.Equal(new VisualConstraintRectangle(12, 0, 0, 12), Assert.Single(plan.Arrange(6, 30, (_, _) => default)));
    }

    [Theory]
    [InlineData(319, 240, 127)]
    [InlineData(560, 320, 224)]
    public void GuidelinesUseViewportPercentageAndPixelOffsets(int width, int height, int lineX)
    {
        const string xml = """
            <Window><ConstraintLayout>
              <Button Text="Next" Width="50" Height="20" LeftTo="column.Right" TopTo="heading.Top" />
              <TextBlock Text="Footer" Width="40" Height="10" LeftTo="parent.Left" BottomTo="footer.Bottom" />
              <Guideline LayoutId="column" Orientation="Vertical" Percent="40" />
              <Guideline LayoutId="heading" Orientation="Horizontal" Offset="24" />
              <Guideline LayoutId="footer" Orientation="Horizontal" EndOffset="34" />
            </ConstraintLayout></Window>
            """;
        VisualConstraintLayout plan = GetPlan(xml);
        VisualConstraintRectangle[] boxes = plan.Arrange(width, height, (_, _) => default);

        Assert.Equal(new VisualConstraintRectangle(lineX, 24, 50, 20), boxes[0]);
        Assert.Equal(new VisualConstraintRectangle(0, height - 44, 40, 10), boxes[1]);
        Assert.Equal(new VisualConstraintRectangle(lineX, 0, 0, 0), boxes[2]);
        Assert.Equal(new VisualConstraintRectangle(0, 24, 0, 0), boxes[3]);
        Assert.Equal(new VisualConstraintRectangle(0, height - 34, 0, 0), boxes[4]);
        Assert.Empty(plan.Warnings);
    }

    [Theory]
    [InlineData(160, 103)]
    [InlineData(320, 168)]
    public void BarriersFollowTheFarthestReferencedEdgeAtEveryWidth(int width, int actionX)
    {
        const string xml = """
            <Window><ConstraintLayout>
              <Button Text="Next" Width="32" Height="20" LeftTo="after.Right" TopTo="parent.Top" />
              <Barrier LayoutId="after" Edge="Right" References="fixedLabel, movingLabel" Margin="8" />
              <Barrier LayoutId="before" Edge="Left" References="fixedLabel,movingLabel" Margin="3" />
              <TextBlock LayoutId="fixedLabel" Text="Fixed" Width="84" Height="20" LeftTo="parent.Left" LeftMargin="11" TopTo="parent.Top" />
              <TextBlock LayoutId="movingLabel" Text="Centered" Width="40" Height="20" LeftTo="parent.Left" RightTo="parent.Right"
                RightMargin="40" TopTo="parent.Top" />
            </ConstraintLayout></Window>
            """;
        VisualConstraintLayout plan = GetPlan(xml);
        VisualConstraintRectangle[] boxes = plan.Arrange(width, 70, (_, _) => default);

        Assert.Equal(actionX, boxes[0].X);
        Assert.Equal(new VisualConstraintRectangle(actionX, 0, 0, 0), boxes[1]);
        Assert.Equal(new VisualConstraintRectangle(8, 0, 0, 0), boxes[2]);
        Assert.Empty(plan.Warnings);
    }

    [Theory]
    [InlineData("Spread", 40, 130, 220)]
    [InlineData("SpreadInside", 0, 130, 260)]
    [InlineData("Packed", 40, 90, 140)]
    public void ChainsDistributeFixedWidgetsInAuthoredReferenceOrder(string style, int firstX, int secondX, int lastX)
    {
        string xml = $$"""
            <Window><ConstraintLayout>
              <TextBlock Text="Last" LayoutId="last" Width="40" Height="20" TopTo="parent.Top" />
              <TextBlock Text="First" LayoutId="first" Width="40" Height="20" TopTo="parent.Top" />
              <TextBlock Text="Second" LayoutId="second" Width="40" Height="20" TopTo="parent.Top" />
              <Chain Orientation="Horizontal" References="first,second,last" Style="{{style}}" Gap="10" Bias="25" />
              <Button Text="Next" Width="36" Height="22" LeftTo="second.Right" TopTo="second.Bottom" />
            </ConstraintLayout></Window>
            """;
        VisualConstraintLayout plan = GetPlan(xml);
        VisualConstraintRectangle[] boxes = plan.Arrange(300, 70, (_, _) => default);

        Assert.Equal(lastX, boxes[0].X);
        Assert.Equal(firstX, boxes[1].X);
        Assert.Equal(secondX, boxes[2].X);
        Assert.Equal(new VisualConstraintRectangle(secondX + 40, 20, 36, 22), boxes[4]);
        Assert.Empty(plan.Warnings);
    }

    [Theory]
    [InlineData(311, 56, 168)]
    [InlineData(312, 56, 169)]
    public void WeightedChainSpendsAllRemainingSpaceWithoutRoundingGaps(int width, int secondWidth, int thirdWidth)
    {
        const string xml = """
            <Window><ConstraintLayout>
              <TextBlock Text="Fixed" LayoutId="a" Width="40" Height="20" LeftMargin="2" RightMargin="3" TopTo="parent.Top" />
              <Chain Orientation="Horizontal" References="a,b,c" StartMargin="11" EndMargin="10" Gap="8" Weights="1,1,3" />
              <TextBlock Text="One" LayoutId="b" Width="Match" Height="20" LeftMargin="1" TopTo="parent.Top" />
              <TextBlock Text="Three" LayoutId="c" Width="Match" Height="20" RightMargin="4" TopTo="parent.Top" />
            </ConstraintLayout></Window>
            """;
        VisualConstraintLayout plan = GetPlan(xml);
        VisualConstraintRectangle[] boxes = plan.Arrange(width, 70, (_, _) => default);

        Assert.Equal(new VisualConstraintRectangle(13, 0, 40, 20), boxes[0]);
        Assert.Equal(new VisualConstraintRectangle(65, 0, secondWidth, 20), boxes[2]);
        Assert.Equal(new VisualConstraintRectangle(129, 0, thirdWidth, 20), boxes[3]);
        Assert.Empty(plan.Warnings);
    }

    [Theory]
    [InlineData("<TextBlock Text='T' LeftTo='missing.Left'/>", "unknown sibling 'missing'")]
    [InlineData("<TextBlock Text='T' LeftTo='parent.Top'/>", "must target a horizontal edge")]
    [InlineData("<TextBlock Text='T' LayoutId='self' LeftTo='self.Right'/>", "own edge")]
    [InlineData("<TextBlock Text='A' LayoutId='a' LeftTo='b.Right'/><TextBlock Text='B' LayoutId='b' RightTo='a.Left'/>", "constraints contain a cycle")]
    [InlineData("<TextBlock Text='A' LayoutId='a'/><TextBlock Text='B' LayoutId='a'/>", "already used")]
    [InlineData("<TextBlock Text='A' LayoutId='parent'/>", "identifier other than 'parent'")]
    [InlineData("<Guideline LayoutId='guide' Orientation='Vertical' Percent='25' Offset='12'/>", "requires exactly one")]
    [InlineData("<Guideline LayoutId='guide' Orientation='Vertical' Percent='25'/><TextBlock Text='A' TopTo='guide.Top'/>", "does not set a vertical position")]
    [InlineData("<Barrier LayoutId='bar' Edge='Left' References='foo'/>", "unknown sibling 'foo'")]
    [InlineData("<Barrier LayoutId='bar' Edge='Left' References='a,a'/>", "must list distinct sibling")]
    [InlineData("<Barrier LayoutId='bar' Edge='Left' References='a'/><TextBlock LayoutId='a' Text='A' LeftTo='bar.Right'/>", "constraints contain a cycle")]
    [InlineData("<Chain Orientation='Vertical' References='a,b' Weights='1'/>", "weight for each member")]
    [InlineData("<Chain Orientation='Vertical' References='a,b'/>", "unknown sibling 'a'")]
    [InlineData("<Chain Orientation='Horizontal' References='a,b'/><TextBlock LayoutId='a' Text='A' LeftTo='parent.Left'/><TextBlock LayoutId='b' Text='B'/>", "leave its anchors on this axis")]
    [InlineData("<Chain Orientation='Horizontal' References='a,b' StartTo='a.Right'/><TextBlock LayoutId='a' Text='A'/><TextBlock LayoutId='b' Text='B'/>", "constraints contain a cycle")]
    public void InvalidConstraintReportsLayoutLocation(string children, string message)
    {
        string xml = $"<Window>\n<ConstraintLayout>\n{children}\n</ConstraintLayout>\n</Window>";
        var exception = Assert.Throws<VisualMarkupException>(() => GetPlan(xml));
        Assert.Contains("layout.arcticui:3:", exception.Message);
        Assert.Contains(message, exception.Message);
    }

    [Fact]
    public void AnchorsAreScopedToDirectConstraintSiblings()
    {
        const string inLegacyPanel = "<Window><StackPanel><Button Text='Click' LeftTo='parent.Left'/></StackPanel></Window>";
        const string crossPanel = """
            <Window>
              <ConstraintLayout><TextBlock Text="Outer" LayoutId="outside"/></ConstraintLayout>
              <ConstraintLayout><TextBlock Text="Inner" LeftTo="outside.Right"/></ConstraintLayout>
            </Window>
            """;
        Assert.Contains("unsupported", Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(inLegacyPanel, "layout.arcticui")).Message);
        Assert.Contains("unknown sibling", Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(crossPanel, "layout.arcticui")).Message);
    }

    private static VisualConstraintLayout GetPlan(string xml) =>
        Assert.IsType<VisualConstraintLayout>(Assert.Single(VisualMarkup.Parse(xml, "layout.arcticui").Root.Children).ConstraintLayout);
}
