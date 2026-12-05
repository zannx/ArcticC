using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class IdeOutputFilterTests
{
    [Fact]
    public void ClearingFilterRestoresOriginalTranscript()
    {
        const string original = "build finished\r\n[warning] first\r[warning] second\nprogram> ";
        Assert.Equal("[warning] first\r[warning] second\n", IdeOutputFilter.Apply(original, "[warning]").Text);
        Assert.Equal(original, IdeOutputFilter.Apply(original, "").Text);
    }

    [Fact]
    public void FilterIsLiteralAndCountsEachMatchingLineOnce()
    {
        const string transcript = "12:04 A.* a.*\n12:05 abc\n12:06 test [a]\n";
        IdeOutputFilterResult result = IdeOutputFilter.Apply(transcript, "a.*");
        Assert.Equal("12:04 A.* a.*\n", result.Text);
        Assert.Equal(1, result.MatchingLines);
        Assert.Equal("12:06 test [a]\n", IdeOutputFilter.Apply(transcript, "[a]").Text);
    }

    [Fact]
    public void LiveProjectionIncludesAnUnterminatedLineWhenItsLiteralArrives()
    {
        const string firstChunk = "waiting\r\nPrev";
        const string secondChunk = "EDENO";
        Assert.Equal("", IdeOutputFilter.Apply(firstChunk, "prevedeno").Text);
        Assert.Equal("PrevEDENO", IdeOutputFilter.Apply(firstChunk + secondChunk, "prevedeno").Text);
        Assert.Equal("PrevEDENO\r\n", IdeOutputFilter.Apply(firstChunk + secondChunk + "\r\nnew task", "prevedeno").Text);
    }

    [Fact]
    public void FilterHandlesSlovenianCaseAndPreservesOriginalLineEndings()
    {
        const string transcript = "črka\r\nCrka\rČRKA\nČrka brez zaključne vrstice";
        IdeOutputFilterResult result = IdeOutputFilter.Apply(transcript, "Črka");
        Assert.Equal("črka\r\nČRKA\nČrka brez zaključne vrstice", result.Text);
        Assert.Equal(3, result.MatchingLines);
        Assert.Equal(new IdeOutputFilterResult("", 0), IdeOutputFilter.Apply(transcript, "odsotno"));
    }
}
