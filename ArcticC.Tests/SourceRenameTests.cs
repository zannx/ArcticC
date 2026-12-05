using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class SourceRenameTests
{
    [Fact]
    public void PlansUnicodeNestedRenameAndPreservesRuntimeOutputAndSourceFile()
    {
        const string marked = """
            #jezik sl
            func Zunanji() {
                func Po|vej(n) {
                    če (n == 0) { vrni 1; }
                    vrni Povej(n - 1) + 1;
                }
                func Drug() {
                    func Povej() { vrni 5; }
                    vrni Povej();
                }
                ° Povej() °
                izpisi("Povej(): ");
                vrni Povej(2) + Drug();
            }
            izpisi(Zunanji());
            """;
        DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-rename-tests-");
        try
        {
            string path = Path.Combine(directory.FullName, "test.arcticc");
            string original = marked.Replace("|", "", StringComparison.Ordinal).ReplaceLineEndings("\r\n");
            File.WriteAllText(path, original);

            SourceRenamePlan plan = RequirePlan(marked.ReplaceLineEndings("\r\n"), path, "SeštejNaprej");
            Assert.Equal(original, plan.SourceText);
            Assert.Equal("Povej", plan.OriginalName);
            Assert.Equal("SeštejNaprej", plan.NewName);
            Assert.Equal(path, plan.Definition.Span.FilePath);
            Assert.Equal("Povej", original.Substring(plan.Edits[0].Offset, plan.Edits[0].Length));
            Assert.Equal(new[] { 3, 5, 13 }, plan.Edits.Select(edit => edit.Span.Line));
            Assert.Throws<NotSupportedException>(() => ((IList<SourceRenameEdit>)plan.Edits)[0] = plan.Edits[0]);

            string changed = Apply(plan);
            Assert.Contains("func SeštejNaprej(n)", changed);
            Assert.Contains("func Povej()", changed);
            Assert.Contains("° Povej() °", changed);
            Assert.Contains("\"Povej(): \"", changed);
            Assert.Equal("Povej(): 8", Run(original));
            Assert.Equal(Run(original), Run(changed));
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void PermitsUntitledTopLevelButRejectsTheSameCallableInASavedDocument()
    {
        const string source = "func Ol|d() { return 7; } print(Old());";
        SourceRenamePlan plan = RequirePlan(source, null, "Next");

        Assert.Null(plan.Definition.Span.FilePath);
        Assert.Equal(2, plan.Edits.Count);
        Assert.Equal("7", Run(Apply(plan)));
        AssertRejected(source, "Next", "imports or Designer events", TemporaryPath());
    }

    [Fact]
    public void CanSelectACallInsteadOfTheDeclaration()
    {
        SourceRenamePlan plan = RequirePlan("func owner() { func step() {} st|ep(); } owner();",
            TemporaryPath(), "Next");

        Assert.Equal("step", plan.OriginalName);
        Assert.Equal("func owner() { func Next() {} Next(); } owner();", Apply(plan));
    }

    [Theory]
    [InlineData("""
        func Next() { return 1; }
        func Owner() { func Ol|d() { return 2; } return Next() + Old(); }
        """, "Next")]
    [InlineData("""
        func Owner() { func Ol|d() {} print("existing output"); Old(); }
        """, "print")]
    [InlineData("""
        func Owner() { func Ol|d() {} MaybeMissing(); Old(); }
        """, "MaybeMissing")]
    [InlineData("""
        func Owner() {
            func Ol|d() { return 1; }
            func Nested() { func Next() { return 2; } return Old(); }
            return Nested();
        }
        """, "Next")]
    public void RejectsRenamesThatEvolveAnyExistingCallBinding(string source, string newName) =>
        AssertRejected(source, newName, "change which declaration a call uses", TemporaryPath());

    [Fact]
    public void IgnoresMemberCallsAndVariableNamesInTheirSeparateNamespaces()
    {
        const string source = """
            func Owner(New) {
                func Ol|d() { return New; }
                value = New.Any();
                return New + Old();
            }
            """;
        SourceRenamePlan plan = RequirePlan(source, TemporaryPath(), "New");

        Assert.Equal(2, plan.Edits.Count);
        Assert.Contains("value = New.Any();", Apply(plan));
        Assert.Contains("return New + New();", Apply(plan));
    }

    [Theory]
    [InlineData("func Ol|d() {} func Next() {}", "Next", "declared multiple times")]
    [InlineData("func Ol|d() {} type Next { x; }", "Next", "declared multiple times")]
    [InlineData("func Ol|d() {} func Old() {}", "New", "declared multiple times")]
    [InlineData("func Ol|d() {} Old(); func Later() {}", "Next", "before executable statements")]
    [InlineData("func Owner() { func Ol|d() {} Other(); func New() {} }", "Next", "before executable statements")]
    [InlineData("func Owner() { if (true) { func Ol|d() {} } Old(); }", "Next", "conditional control flow")]
    [InlineData("import \"./module.arcticc\"; func Ol|d() {}", "Next", "without imports")]
    [InlineData("export func Ol|d() {}", "Next", "uniquely resolved")]
    [InlineData("func Ol|d() {} unfinished =", "Next", "complete, valid")]
    [InlineData("func Old() {} print(\"Ol|d()\");", "New", "Select a function")]
    [InlineData("func Old() {} value = Ol|d;", "New", "uniquely resolved")]
    [InlineData("type Po|int {x;}", "Position", "uniquely resolved")]
    public void RejectsDeclarationsThatCannotBeProvenFileLocalAndUnambiguous(string source, string newName, string reason) =>
        AssertRejected(source, newName, reason);

    [Theory]
    [InlineData("while")]
    [InlineData("func")]
    [InlineData("bad name")]
    [InlineData("9Wrong")]
    [InlineData("izpisi")]
    [InlineData("vrni")]
    public void RejectsInvalidIdentifiersInTheOriginalDialect(string newName) =>
        AssertRejected("#jezik sl\nfunc Ol|d() { vrni 1; }", newName, "identifier in this ArcticC language dialect");

    [Fact]
    public void UsesTheActualDialectAndRejectsAnUnchangedName()
    {
        Assert.Contains("func vrni", Apply(RequirePlan("func Ol|d() {}", null, "vrni")));
        AssertRejected("func Ol|d() {}", "Old", "identical");
    }

    [Fact]
    public void RejectsFreestandingAndObservesCancellation()
    {
        SourceRenameResult result = Plan("func Ol|d() {}", null, "Next", freestanding: true);
        Assert.Null(result.Plan);
        Assert.Contains("hosted", result.RejectionReason);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => SourceNavigation.PlanRename("func Old() {}", null, 6, "Next",
            freestanding: false, cancellation.Token));
    }

    private static SourceRenamePlan RequirePlan(string input, string? path, string name)
    {
        SourceRenameResult result = Plan(input, path, name);
        Assert.True(result.Plan is not null, result.RejectionReason);
        Assert.Null(result.RejectionReason);
        return result.Plan;
    }

    private static void AssertRejected(string input, string name, string reason, string? path = null)
    {
        SourceRenameResult result = Plan(input, path, name);
        Assert.Null(result.Plan);
        Assert.Contains(reason, result.RejectionReason);
    }

    private static SourceRenameResult Plan(string input, string? path, string name, bool freestanding = false)
    {
        int position = input.IndexOf('|');
        Assert.True(position >= 0);
        return SourceNavigation.PlanRename(input.Remove(position, 1), path, position, name,
            freestanding, CancellationToken.None);
    }

    private static string TemporaryPath() => Path.Combine(Path.GetTempPath(), "arcticc-rename-local.arcticc");

    private static string Apply(SourceRenamePlan plan)
    {
        string changed = plan.SourceText;
        foreach (SourceRenameEdit edit in plan.Edits.Reverse())
            changed = changed.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Replacement);
        return changed;
    }

    private static string Run(string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int result = Program.Run(["run", "-"], input, output, error);
        Assert.True(result == 0, error.ToString());
        return output.ToString();
    }
}
