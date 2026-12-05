using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class LineDiffTests
{
    internal const string LibrarySource = """
        import "std:diff" as diff;

        changes = diff.lines("Uvod\r\nStaro 🌍\rKonec", "Uvod\nNovo č\nKonec\n");
        assert(len(changes) == 5);
        assert(changes[0].kind == "equal" and changes[0].text == "Uvod");
        assert(changes[1].kind == "remove" and changes[1].oldLine == 2 and changes[1].newLine == null);
        assert(changes[1].text == "Staro 🌍");
        assert(changes[2].kind == "add" and changes[2].oldLine == null and changes[2].newLine == 2);
        assert(changes[2].text == "Novo č");
        assert(changes[3].kind == "equal" and changes[3].oldLine == 3 and changes[3].newLine == 3);
        assert(changes[4].kind == "add" and changes[4].newLine == 4 and changes[4].text == "");
        assert(len(diff.lines("", "")) == 0);
        print("diff ok");
        """;

    [Fact]
    public void ReportsEqualRemovedAndAddedRowsWithOneBasedLineNumbers()
    {
        LineDiffRow[] expected =
        [
            new("equal", 1, 1, "Uvod"),
            new("remove", 2, null, "Staro 🌍"),
            new("add", null, 2, "Novo č"),
            new("equal", 3, 3, "Konec"),
            new("add", null, 4, ""),
        ];

        Assert.Equal(expected, LineDiff.Compare("Uvod\r\nStaro 🌍\rKonec", "Uvod\nNovo č\nKonec\n"));
        Assert.Empty(LineDiff.Compare("", ""));
    }

    [Fact]
    public void ResolvesAmbiguousLineOrderByRemovingFirst()
    {
        LineDiffRow[] expected =
        [
            new("equal", 1, 1, "a"),
            new("remove", 2, null, "b"),
            new("equal", 3, 2, "c"),
            new("add", null, 3, "b"),
            new("equal", 4, 4, "d"),
        ];

        Assert.Equal(expected, LineDiff.Compare("a\nb\nc\nd", "a\nc\nb\nd"));
    }

    [Fact]
    public void LargeChangedMiddleKeepsStableEdges()
    {
        string before = "header\n" + string.Join('\n', Enumerable.Range(0, 1000).Select(i => i == 500 ? "shared" : "before")) + "\nfooter";
        string after = "header\n" + string.Join('\n', Enumerable.Range(0, 1000).Select(i => i == 500 ? "shared" : "after")) + "\nfooter";

        IReadOnlyList<LineDiffRow> rows = LineDiff.Compare(before, after);

        Assert.Equal(2002, rows.Count);
        Assert.Equal(new LineDiffRow("equal", 1, 1, "header"), rows[0]);
        Assert.Equal(new LineDiffRow("remove", 1001, null, "before"), rows[1000]);
        Assert.Equal(new LineDiffRow("add", null, 2, "after"), rows[1001]);
        Assert.Equal(new LineDiffRow("equal", 1002, 1002, "footer"), rows[^1]);
    }

    [Fact]
    public void RejectsUnboundedOrInvalidInputAndHonorsCancellation()
    {
        Assert.Throws<ArgumentException>(() => LineDiff.Compare(new string('\n', 50_000), ""));
        Assert.Throws<ArgumentException>(() => LineDiff.Compare(new string('č', 2 * 1024 * 1024 + 1), ""));
        Assert.Throws<ArgumentException>(() => LineDiff.Compare("\ud800", ""));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => LineDiff.Compare("before", "after", cancellation.Token));
    }

    [Fact]
    public void RunsThroughTheStandardLibrary()
    {
        using var input = new StringReader(LibrarySource);
        using var output = new StringWriter();
        using var error = new StringWriter();

        int result = Program.Run(["run", "-"], input, output, error);

        Assert.True(result == 0, error.ToString());
        Assert.Equal("diff ok", output.ToString());
    }
}
