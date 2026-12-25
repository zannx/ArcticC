using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class VisualNamedFieldTests
{
    private static VisualDesignerLayout Read(string xml) => VisualDesignerLayout.Parse(xml, "layout.arcticui");

    [Fact]
    public void InsertRenameDuplicateAndDeleteUseFormWideKeysAndPreserveBindings()
    {
        var design = Read("<Form><TextBox/><StackPanel/><Button Click='Show' Text='Show'/></Form>");
        design = Read(design.Insert(2, 0, VisualWidgetKind.TextBox, namedField: true));
        design = Read(design.Insert(0, 2, VisualWidgetKind.TextBox, namedField: true));
        Assert.Equal(["field", "field2"], design.FieldNames);
        design = Read(design.UpdateProperty(3, VisualWidgetProperty.Field, "priimek"));
        Assert.Throws<VisualMarkupException>(() => design.UpdateProperty(4, VisualWidgetProperty.Field, "priimek"));
        Assert.Throws<VisualMarkupException>(() => design.UpdateProperty(3, VisualWidgetProperty.Field, ""));
        Assert.Equal(["priimek", "field2"], design.FieldNames);
        var copied = design.EditSelection([2, 4], VisualSelectionCommand.Duplicate);
        Assert.Equal([5, 7], copied.Selection);
        var updated = Read(copied.Source);
        Assert.Equal(["priimek", "field2", "priimekCopy", "field2Copy"], updated.FieldNames);
        Assert.Equal("Show", updated.GetNode(8).Handler);
        var removed = Read(updated.EditSelection(copied.Selection, VisualSelectionCommand.Delete).Source);
        Assert.Equal(design.FieldNames, removed.FieldNames);
    }

    [Fact]
    public void DuplicatedFieldsAndConstraintIdsAreRenamedIndependently()
    {
        var design = Read("""
            <Window><TextBox Field="cityCopy"/>
              <ConstraintLayout Height="180">
                <TextBox Field='city' LayoutId='town' Label='Mesto &gt; kraj'
                         LeftTo='parent.Left' TopTo='parent.Top'/>
              </ConstraintLayout>
            </Window>
            """);
        var copy = design.EditSelection([3], VisualSelectionCommand.Duplicate);
        var node = Read(copy.Source).GetNode(Assert.Single(copy.Selection));
        Assert.Equal("cityCopy2", node.Field);
        Assert.Equal("townCopy", node.Constraints?.LayoutId);
        Assert.Contains("Field='cityCopy2' LayoutId='townCopy' Label='Mesto &gt; kraj'", copy.Source);
    }

    [Theory]
    [InlineData("<Window><TextBox Field='' /></Window>")]
    [InlineData("<Window><TextBox Field='full name'/></Window>")]
    [InlineData("<Window><TextBox Field='input'/></Window>")]
    [InlineData("<Window><TextBox Field='city' Name='input'/></Window>")]
    [InlineData("<Window><TextBox Field='city' DocumentPath='true'/></Window>")]
    [InlineData("<Window><TextBox Field='city'/><StackPanel><TextBox Field='city'/></StackPanel></Window>")]
    [InlineData("<Form><TabStrip Labels='A|B'/><TextBox/><TextBox Field='city'/></Form>")]
    [InlineData("<Form ProcessWindow='true'><TextBox Field='city'/></Form>")]
    [InlineData("<Form><TextBox Field='city'/><Button Text='Edit' Click='Edit' ResultTarget='Input'/></Form>")]
    public void InvalidOrAmbiguousFieldsAreRejected(string xml) =>
        Assert.Throws<VisualMarkupException>(() => Read(xml));

    [Fact]
    public void FreestandingTargetCannotSilentlyAliasHostedFields()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "<Window><TextBox Field='city'/></Window>");
            var problem = Assert.Throws<NativeCompilationException>(() => FreestandingVisualLayout.Load(path));
            Assert.Contains("hosted", problem.Message);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("#jezik sl\n")]
    public void GeneratedBindingReadsTheFirstFieldAndOldHandlersRemainUsable(string prefix)
    {
        var layout = Read("<Window><TextBox Field='mesto'/></Window>");
        string path = Path.GetFullPath("main.arcticc");
        VisualEventEdit edit = VisualEventSource.Prepare(prefix, path, null, layout.Handlers, fieldNames: layout.FieldNames);
        var program = Parser.Parse(Lexer.Tokenize(edit.Source, path));
        var handler = Assert.Single(program.OfType<FunctionStatement>());
        Assert.Equal(["input", "fields"], handler.Parameters);
        Assert.Equal("Žan Kranj", Interpreter.InvokeVisualHandler(program, path, handler, "Žan",
            CancellationToken.None, new Dictionary<string, string> { ["mesto"] = "Kranj" }));
        Assert.Equal(edit.Source, VisualEventSource.Prepare(edit.Source, path, edit.Name, layout.Handlers,
            fieldNames: layout.FieldNames).Source);
        const string old = "func Show(input) { return input; }";
        Assert.Equal(old, VisualEventSource.Prepare(old, path, "Show", layout.Handlers, fieldNames: layout.FieldNames).Source);
    }
}
