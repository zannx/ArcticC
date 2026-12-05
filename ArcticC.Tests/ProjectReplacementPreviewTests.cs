using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class ProjectReplacementPreviewTests
{
    [Fact]
    public void SameLineEditsStayTogetherAndOtherLinesCanBeAppliedIndependently()
    {
        const string source = "one 11 and 12\nkeep\nsecond 21\n";
        ProjectTextEdit[] edits = [new(4, "11", "A"), new(11, "12", "B"), new(26, "21", "C")];

        IReadOnlyList<ProjectReplacementBlock> blocks = Build(source, edits, null, out bool limited);

        Assert.False(limited);
        Assert.Equal(2, blocks.Count);
        Assert.Equal((0, 2, 1, 1), (blocks[0].FirstEdit, blocks[0].EditCount, blocks[0].FirstLine, blocks[0].LastLine));
        Assert.Equal([new("remove", 1, null, "one 11 and 12"), new("add", null, 1, "one A and B")], blocks[0].Rows);
        ProjectReplacementBlock selected = blocks[1];
        Assert.Equal("one 11 and 12\nkeep\nsecond C\n", ProjectTextSearch.Apply(source,
            edits.Skip(selected.FirstEdit).Take(selected.EditCount), maximumLength: 100));
    }

    [Fact]
    public void MultilineEditsStayAtomicAndRemovalOfLineTextLeavesABlankLine()
    {
        const string source = "alpha\nbeta\nlast\n";
        ProjectTextEdit[] edits = [new(5, "\n", " "), new(6, "beta", "beta2"), new(11, "last", "")];

        IReadOnlyList<ProjectReplacementBlock> blocks = Build(source, edits, null, out bool limited);

        Assert.False(limited);
        Assert.Equal((1, 2, 2), (blocks[0].FirstLine, blocks[0].LastLine, blocks[0].EditCount));
        Assert.Contains(new LineDiffRow("add", null, 1, "alpha beta2"), blocks[0].Rows);
        Assert.Equal([new("remove", 3, null, "last"), new("add", null, 2, "")], blocks[1].Rows);
    }

    [Fact]
    public void TruncatedSearchKeepsOnlyCompleteLineBlocks()
    {
        const string source = "id=11\nid=21,22";
        ProjectTextEdit[] edits = [new(3, "11", "X"), new(9, "21", "Y")];

        IReadOnlyList<ProjectReplacementBlock> blocks = Build(source, edits, 12, out bool limited);

        Assert.True(limited);
        Assert.Equal(1, Assert.Single(blocks).FirstLine);
    }

    [Fact]
    public void ShowsANewBlankLineAtTheEndOfAnEditedBlock()
    {
        IReadOnlyList<ProjectReplacementBlock> blocks = Build("a\nb", [new(0, "a", "a\n")], null, out bool limited);

        Assert.False(limited);
        Assert.Equal([new("equal", 1, 1, "a"), new("add", null, 2, "")], Assert.Single(blocks).Rows);
    }

    private static IReadOnlyList<ProjectReplacementBlock> Build(string source, IReadOnlyList<ProjectTextEdit> edits,
        int? firstOmittedOffset, out bool limited) => ProjectReplacementPreview.Build(source, edits, firstOmittedOffset,
            maximumLength: 4096, maximumRetainedCharacters: 4096, CancellationToken.None, out limited);
}
