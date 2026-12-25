using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class LocalCompletionTests
{
    [Theory]
    [InlineData("#jezik sl\nizpi|")]
    [InlineData("izpis|i(1);")]
    [InlineData("izpiš|")]
    public void PrefersAccentedOutputSpelling(string source)
    {
        var item = Assert.Single(Query(source).Items);
        Assert.Equal("izpiši", item.Name);
        Assert.Equal(LocalCompletionKind.Function, item.Kind);
        Assert.Empty(Query("mod.izp|").Items);
        Assert.Empty(Query("print(\"izpis|\");").Items);
    }

    [Fact]
    public void ReplacesTheEntireIdentifierAndOffersTheFunctionSignature()
    {
        const string marked = "func Add(amount, rate) { return amount + rate; }\nresult = Ad|wrong(1, 2);";
        LocalCompletionResult result = Query(marked);

        Assert.Equal("Ad", result.Prefix);
        Assert.Equal(marked.IndexOf("Ad|wrong", StringComparison.Ordinal), result.ReplacementStart);
        Assert.Equal("Adwrong".Length, result.ReplacementLength);
        LocalCompletionItem item = Assert.Single(result.Items);
        Assert.Equal("Add", item.Name);
        Assert.Equal(LocalCompletionKind.Function, item.Kind);
        Assert.Equal("Add(amount, rate)", item.DisplayText);
    }

    [Fact]
    public void DisplaysLiteralDefaultsWithoutChangingParameterNames()
    {
        const string marked = """
            func Show(value, label = "A\nB", sep = '\t', offset = -1.5, visible = true, end = null) {}
            Sho|
            """;
        var item = Assert.Single(Query(marked).Items);
        Assert.Equal("""Show(value, label = "A\nB", sep = '\t', offset = -1.5, visible = true, end = null)""",
            item.DisplayText);
        Assert.Equal(new[] { "value", "label", "sep", "offset", "visible", "end" }, item.Parameters);
    }

    [Fact]
    public void ShowsOnlySourceNamesAcrossNestedElementLoops()
    {
        const string start = "local rows = [[1]]; for (row : rows) { for (item : row) { local amount = item; ";
        Assert.Equal(new[] { "amount", "item", "row", "rows" }, Query(start + "|").Items.Select(item => item.Name));
        Assert.Equal(new[] { "row", "rows" }, Query(start + "} |").Items.Select(item => item.Name));
        Assert.Equal("rows", Assert.Single(Query(start + "} } |").Items).Name);
    }

    [Fact]
    public void ExplicitLocalsShadowParametersAndExpireWhileOrdinaryAssignmentsSurvive()
    {
        const string start = "func Run(value) { { local value = 2; local temporary = 0; visible = 3; ";
        Assert.Equal(LocalCompletionKind.Variable, Assert.Single(Query(start + "val|").Items).Kind);
        Assert.Equal(LocalCompletionKind.Parameter, Assert.Single(Query(start + "} val|").Items).Kind);
        Assert.Empty(Query(start + "} temp|").Items);
        Assert.Equal("visible", Assert.Single(Query(start + "} vis|").Items).Name);

        const string loop = "for (local index = 0; index < 3; index = index + 1) { ";
        Assert.Equal("index", Assert.Single(Query(loop + "ind|").Items).Name);
        Assert.Empty(Query(loop + "} ind|").Items);
    }

    [Fact]
    public void HandlesSlovenianLocalsInsideInterpolationExpressions()
    {
        const string start = "#jezik sl\nlokalno števec = 2;\n";
        Assert.Equal("števec", Assert.Single(Query(start + "izpisi($\"{šte|}\");").Items).Name);
        Assert.Empty(Query(start + "izpisi($\"šte|").Items);
        Assert.Empty(Query(start + "lokalno šte|").Items);
    }

    [Fact]
    public void IncludesHostedConstructorsButNotFreestandingTypes()
    {
        const string marked = "type Stran { dolzina; visina; }\nStr|";
        LocalCompletionItem item = Assert.Single(Query(marked).Items);
        Assert.Equal(LocalCompletionKind.Type, item.Kind);
        Assert.Equal("Stran(dolzina, visina)", item.DisplayText);
        Assert.Empty(Query(marked, freestanding: true).Items);
    }

    [Fact]
    public void IncludesOnlyKnownNamesFromTheActiveFunctionAndItsLexicalParents()
    {
        const string marked = """
            globalValue = 1;
            func Sibling(hidden) {
                secret = hidden;
            }
            func Outer(staro) {
                outerValue = staro + 1;
                func Inner(vnos) {
                    own = vnos;
                    |
                    future = 2;
                }
            }
            """;
        LocalCompletionResult result = Query(marked);

        Assert.Equal("", result.Prefix);
        Assert.Equal(0, result.ReplacementLength);
        Assert.Equal(new[]
        {
            ("vnos", LocalCompletionKind.Parameter), ("own", LocalCompletionKind.Variable),
            ("staro", LocalCompletionKind.Parameter), ("outerValue", LocalCompletionKind.Variable),
            ("Inner", LocalCompletionKind.Function), ("globalValue", LocalCompletionKind.Variable),
            ("Outer", LocalCompletionKind.Function), ("Sibling", LocalCompletionKind.Function),
        }, result.Items.Select(item => (item.Name, item.Kind)));
        Assert.DoesNotContain(result.Items, item => item.Name is "secret" or "future" or "hidden");
    }

    [Fact]
    public void ShadowedNamesUseTheClosestBindingAndKeepTheTwoNamespacesSeparate()
    {
        const string marked = """
            value = 2;
            func Value(first, second) {}
            func Outer(value) {
                func Value(closest) {}
                value = 3;
                |
            }
            """;
        IReadOnlyList<LocalCompletionItem> items = Query(marked).Items;

        Assert.Equal(LocalCompletionKind.Parameter, Assert.Single(items, item => item.Name == "value").Kind);
        Assert.Equal("Value(closest)", Assert.Single(items, item => item.Name == "Value").DisplayText);

        LocalCompletionItem callable = Assert.Single(Query("func same(a) {} same = 4; sa|me(4);").Items);
        Assert.Equal(LocalCompletionKind.Function, callable.Kind);
    }

    [Fact]
    public void RecoversParametersAndAssignmentsWithAnIncompleteFunctionOrCall()
    {
        const string marked = """
            #jezik sl
            func Delo(vrednost, števec) {
                vrednosti = vrednost;
                če (res) {
                    vmes = števec;
                    izpisi(vre|
            """;
        LocalCompletionResult result = Query(marked);

        Assert.Equal("vre", result.Prefix);
        Assert.Equal(new[] { "vrednost", "vrednosti" }, result.Items.Select(item => item.Name));
        Assert.Equal(LocalCompletionKind.Parameter, result.Items[0].Kind);
    }

    [Fact]
    public void SuggestsBranchAssignmentsOnlyOnTheActiveExecutionPath()
    {
        const string beginning = "func Run(input) { if (input) { branchValue = 1; ";
        LocalCompletionItem item = Assert.Single(Query(beginning + "return br|").Items);
        Assert.Equal("branchValue", item.Name);
        Assert.Empty(Query(beginning + "} return br|").Items);
        Assert.Empty(Query(beginning + "} else { return br|").Items);
    }

    [Fact]
    public void IncludesTheForInitializerAndOnlyTheActiveLoopBody()
    {
        const string beginning = "func Run() { for (index=0; index<2; index=index+1) { valueInLoop = 1; ";
        Assert.Equal("index", Assert.Single(Query(beginning + "ind|").Items).Name);
        Assert.Equal("valueInLoop", Assert.Single(Query(beginning + "val|").Items).Name);
        Assert.Equal("index", Assert.Single(Query(beginning + "} ind|").Items).Name);
        Assert.Empty(Query(beginning + "} val|").Items);
    }

    [Fact]
    public void DoesNotLeakNamesBetweenSwitchArms()
    {
        const string beginning = "func Run(input) { switch (input) { case 1: caseValue = 1; ";
        Assert.Equal("caseValue", Assert.Single(Query(beginning + "cas|").Items).Name);
        Assert.Empty(Query(beginning + "break; default: cas|").Items);
    }

    [Theory]
    [InlineData("func Prior() {}\nmath.Pr|")]
    [InlineData("func Prior() {}\nmath. |")]
    [InlineData("func Prior() {}\n° Pr|")]
    [InlineData("func Prior() {}\nprint(\"Pr|\")")]
    [InlineData("func Prior() {}\nprint(\"Pr|")]
    [InlineData("func Prior() {}\nfunc Pr|")]
    [InlineData("func Prior() {}\nfunc Current(Pr|")]
    [InlineData("func Prior() {}\ntype Current { Pr|")]
    [InlineData("func Prior() {}\nimport \"std:math\" as Pr|")]
    [InlineData("func Prior() {}\nprint(]Pr|")]
    [InlineData("func Prior() {}\nfunc Current(input) { invalid = ; Pr|")]
    public void DoesNotSuggestInMemberAccessLiteralsDeclarationsOrAmbiguousContexts(string marked) =>
        Assert.Empty(Query(marked).Items);

    [Fact]
    public void ReportsNoConflictingCallableFromTheSameScope()
    {
        Assert.Empty(Query("func Outer() {} func Run() { func Outer() {} func Outer() {} Ou|").Items);
        Assert.Equal("Outer", Assert.Single(Query("func Outer() {} func Run() { if (true) { func Other() {} } Ou|").Items).Name);
    }

    [Fact]
    public void HonorsTheFreestandingFunctionScopeAndCancellation()
    {
        Assert.Equal("Top", Assert.Single(Query("func Top() {} func Run() { To|", freestanding: true).Items).Name);
        Assert.Empty(Query("func Top() {} func Run() { func Nested() { To|", freestanding: true).Items);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => LocalCompletion.Query("output", 1, null, false, cancellation.Token));
    }

    private static LocalCompletionResult Query(string marked, bool freestanding = false)
    {
        int position = marked.IndexOf('|');
        Assert.True(position >= 0);
        return LocalCompletion.Query(marked.Remove(position, 1), position, null, freestanding);
    }
}
