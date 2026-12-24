using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class ModuleCompletionTests
{
    private const string ImportArithmetic = "import \"./racun.arcticc\" as racun;\r\n";

    [Fact]
    public void ListsOnlyPublicFunctionsAndTypesAfterAModuleAlias()
    {
        using var module = new ArithmeticModule();
        const string source = ImportArithmetic + "racun.";

        ModuleCompletionResult result = QueryAtEnd(source, module.DocumentPath);

        Assert.Equal(source.Length, result.ReplacementStart);
        Assert.Equal(0, result.ReplacementLength);
        Assert.Collection(result.Members,
            type =>
            {
                Assert.Equal("Cena", type.Name);
                Assert.True(type.IsType);
                Assert.Equal("Cena(znesek, valuta)", type.CallSignature);
            },
            function =>
            {
                Assert.Equal("sestej", function.Name);
                Assert.False(function.IsType);
                Assert.Equal("sestej(a, b)", function.CallSignature);
            });
    }

    [Fact]
    public void ShowsOptionalArgumentsInSignaturesAndPreservesInsertionNames()
    {
        const string signature = """sestej(a, b = 2, enota = "EUR", aktivno = false)""";
        using var module = new ArithmeticModule();
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(module.DocumentPath)!, "racun.arcticc"),
            $"export func {signature} {{ return a + b; }}");

        var member = Assert.Single(QueryAtEnd(ImportArithmetic + "racun.ses", module.DocumentPath).Members);
        Assert.Equal(new[] { "a", "b", "enota", "aktivno" }, member.Parameters);
        Assert.Equal(signature, member.CallSignature);
        Assert.Equal($"export func {signature}", member.DeclarationText);
        Assert.Equal($"racun.{signature}", QueryAtEnd(ImportArithmetic + "racun.sestej(1, ", module.DocumentPath).Signature);
    }

    [Fact]
    public void CompletesModuleCallsInInterpolationExpressionsOnly()
    {
        const string start = "import \"std:json\" as json;\n";
        Assert.Equal("tryParse", Assert.Single(QueryAtEnd(start + "print($\"{json.try").Members).Name);
        Assert.Null(QueryAtEnd(start + "json.tryParse($\"text").Signature);
        Assert.Null(QueryAtEnd(start + "json.tryParse($\"{1}text").Signature);
    }

    [Fact]
    public void FiltersByThePrefixAndReplacesTheEntireMemberToken()
    {
        using var module = new ArithmeticModule();
        const string source = ImportArithmetic + "racun.sesnapaka();";
        int memberStart = source.IndexOf("sesnapaka", StringComparison.Ordinal);

        ModuleCompletionResult result = ModuleCompletion.Query(
            source, memberStart + "ses".Length, module.DocumentPath, includeMembers: true);

        Assert.Equal(memberStart, result.ReplacementStart);
        Assert.Equal("sesnapaka".Length, result.ReplacementLength);
        Assert.Equal("sestej", Assert.Single(result.Members).Name);
    }

    [Fact]
    public void ShowsTheActiveModuleCallSignatureUntilTheCallCloses()
    {
        using var module = new ArithmeticModule();

        ModuleCompletionResult inner = QueryAtEnd(
            ImportArithmetic + "racun.sestej(racun.Cena(", module.DocumentPath, includeMembers: false);
        ModuleCompletionResult outer = QueryAtEnd(
            ImportArithmetic + "racun.sestej(racun.Cena(1, \"EUR\").znesek, ", module.DocumentPath, includeMembers: false);
        ModuleCompletionResult closed = QueryAtEnd(
            ImportArithmetic + "racun.sestej(1, 2)", module.DocumentPath, includeMembers: false);

        Assert.Equal("racun.Cena(znesek, valuta)", inner.Signature);
        Assert.Equal("racun.sestej(a, b)", outer.Signature);
        Assert.Null(closed.Signature);
        Assert.Empty(inner.Members);
    }

    [Theory]
    [InlineData("import \"std:math\" as mat;\n° mat.")]
    [InlineData("import \"std:math\" as mat;\nizpisi(\"mat.")]
    [InlineData("° import \"std:math\" as mat; °\nmat.")]
    public void IgnoresMemberAccessAndImportsInsideCommentsOrStrings(string source)
    {
        ModuleCompletionResult result = QueryAtEnd(source);

        Assert.Empty(result.Members);
        Assert.Null(result.Signature);
    }

    [Fact]
    public void ResolvesBundledModulesFromSlovenianImports()
    {
        const string source = "#jezik sl\nuvozi \"std:math\" kot mat;\nmat.cla";

        ModuleCompletionResult result = QueryAtEnd(source);

        Assert.Equal("clamp", Assert.Single(result.Members).Name);
    }

    private static ModuleCompletionResult QueryAtEnd(string source, string? sourcePath = null, bool includeMembers = true) =>
        ModuleCompletion.Query(source, source.Length, sourcePath, includeMembers);

    private sealed class ArithmeticModule : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("arcticc-completion-tests-");

        internal ArithmeticModule()
        {
            File.WriteAllText(Path.Combine(_directory.FullName, "racun.arcticc"), """
                import "missing.arcticc" as missing;
                izpisi("wrong");
                export type Cena { znesek; valuta; }
                type InternalValue { value; }
                func helper() { return 1; }
                export func sestej(a, b) { return a + b; }
                """);
        }

        internal string DocumentPath => Path.Combine(_directory.FullName, "main.arcticc");

        public void Dispose() => _directory.Delete(recursive: true);
    }
}
