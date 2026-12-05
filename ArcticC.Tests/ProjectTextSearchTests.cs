using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class ProjectTextSearchTests
{
    [Fact]
    public void RegexPreviewsCapturesWithEditorOffsetsAndKeepsUnselectedMatches()
    {
        string source = ProjectTextSearch.CanonicalSource("ž🌍\r\nSI-42\r\nsi-7\r\n");
        var search = new ProjectTextSearch("^SI-(\\d+)$", matchCase: false, useRegex: true, replacement: "$1/$$/$0");

        ProjectTextMatch[] matches = search.Find(source, CancellationToken.None).ToArray();

        Assert.Equal(2, matches.Length);
        Assert.Equal((4, 2, 1, "42/$/SI-42"), (matches[0].Offset, matches[0].Line, matches[0].Column, matches[0].Replacement));
        Assert.Equal("7/$/si-7", matches[1].ReplacementPreview);
        Assert.Equal("ž🌍\n42/$/SI-42\nsi-7\n", ProjectTextSearch.Apply(source,
            [new(matches[0].Offset, matches[0].Text, matches[0].Replacement!)], maximumLength: 100));
    }

    [Fact]
    public void EmptyAndLiteralReplacementsAndMultilineInsertionsAreSupported()
    {
        var literal = new ProjectTextSearch("x.y", matchCase: true, useRegex: false, replacement: string.Empty);
        ProjectTextMatch hit = Assert.Single(literal.Find("xay x.y", CancellationToken.None));
        Assert.Equal("xay ", ProjectTextSearch.Apply("xay x.y", [new(hit.Offset, hit.Text, hit.Replacement!)], maximumLength: 100));

        var insertion = new ProjectTextSearch("^", matchCase: true, useRegex: true, replacement: "#");
        var edits = insertion.Find("one\ntwo", CancellationToken.None).Select(match => new ProjectTextEdit(match.Offset, match.Text, "#"));
        Assert.Equal("#one\n#two", ProjectTextSearch.Apply("one\ntwo", edits, maximumLength: 100));
    }

    [Fact]
    public void InvalidPatternsStaleOffsetsAndBrokenUnicodeAreRejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => new ProjectTextSearch("[", matchCase: true, useRegex: true, replacement: null));
        Assert.Throws<ArgumentException>(() => ProjectTextSearch.Apply("a", [new(0, "b", "x")], maximumLength: 100));
        Assert.Throws<ArgumentException>(() => ProjectTextSearch.Apply("a", [new(0, "a", "xx")], maximumLength: 1));
        var splitSurrogate = new ProjectTextSearch("(.)(.)", matchCase: true, useRegex: true, replacement: "$1");
        Assert.Throws<ArgumentException>(() => splitSurrogate.Find("🌍", CancellationToken.None).ToArray());
    }
}
