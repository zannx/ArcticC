using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class VisualMarkupTests : IDisposable
{
    private const string WallpaperAnimation = """
        <WallpaperAnimation Image="wallpaper\comet.svg" X="1360" Y="36" ToX="850" ToY="251"
                            Width="112" Height="48" IntervalSeconds="300" DurationMs="1600" />
        """;
    private readonly string directory = Directory.CreateTempSubdirectory("arcticc-markup-").FullName;

    [Fact]
    public void ReadsWallpaperCanvasDimensionsAndPreservesLegacyDefaults()
    {
        VisualDesignNode defaults = VisualMarkup.Parse("<Window Role='Desktop' />", "desktop.arcticui").Root;
        Assert.Equal(1024, defaults.WallpaperCanvasWidth);
        Assert.Equal(768, defaults.WallpaperCanvasHeight);
        Assert.False(defaults.WallpaperCover);

        VisualDesignNode authored = VisualMarkup.Parse("""
            <Window Role="Desktop" WallpaperCanvasWidth="1672" WallpaperCanvasHeight="941" WallpaperFit="Cover">
                <WallpaperLayer Image="sky.svg" ZIndex="0" X="0" Y="0" Width="1672" Height="941" />
            </Window>
            """, "desktop.arcticui").Root;
        Assert.Equal(1672, authored.WallpaperCanvasWidth);
        Assert.Equal(941, authored.WallpaperCanvasHeight);
        Assert.True(authored.WallpaperCover);
        Assert.Equal(new VisualWallpaperLayer("sky.svg", 0, 0, 0, 1672, 941), Assert.Single(authored.WallpaperLayers));

        VisualDesignNode tall = VisualMarkup.Parse("""
            <Window Role="Desktop" WallpaperCanvasWidth="1" WallpaperCanvasHeight="2048" WallpaperFit="Stretch">
                <WallpaperLayer Image="sky.svg" ZIndex="0" X="0" Y="0" Width="1" Height="2048" />
            </Window>
            """, "desktop.arcticui").Root;
        Assert.False(tall.WallpaperCover);
        Assert.Equal(2048, Assert.Single(tall.WallpaperLayers).Height);
    }

    [Fact]
    public void DefaultsToCoverOnlyForAnUnlayeredPngBackground()
    {
        Assert.True(VisualMarkup.Parse("<Window Role='Desktop' BackgroundImage='desktop.PNG' />", "desktop.arcticui").Root.WallpaperCover);
        Assert.False(VisualMarkup.Parse("<Window Role='Desktop' BackgroundImage='desktop.PNG' WallpaperFit='Stretch' />",
            "desktop.arcticui").Root.WallpaperCover);
        Assert.False(VisualMarkup.Parse("<Window Role='Desktop' BackgroundImage='desktop.svg' />", "desktop.arcticui").Root.WallpaperCover);
        Assert.False(VisualMarkup.Parse("""
            <Window Role="Desktop" BackgroundImage="desktop.PNG">
              <WallpaperLayer Image="overlay.svg" ZIndex="0" X="0" Y="0" Width="256" Height="160" />
            </Window>
            """, "desktop.arcticui").Root.WallpaperCover);
    }

    [Theory]
    [InlineData("<Window WallpaperCanvasWidth='1200' />", "only supported on a Desktop Window")]
    [InlineData("<Window WallpaperCanvasHeight='941' />", "only supported on a Desktop Window")]
    [InlineData("<Window WallpaperFit='Cover' />", "only supported on a Desktop Window")]
    [InlineData("<Window Role='Desktop' WallpaperCanvasWidth='0' />", "1 to 2048")]
    [InlineData("<Window Role='Desktop' WallpaperCanvasHeight='2049' />", "1 to 2048")]
    [InlineData("<Window Role='Desktop' WallpaperFit='Contain' />", "'Stretch' or 'Cover'")]
    public void RejectsUnsupportedWallpaperCanvasOptions(string source, string diagnostic)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "desktop.arcticui"));
        Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsWallpaperLayersInDeclarationOrderWithoutMakingThemWidgets()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Role="Desktop" BackgroundImage="wallpaper/underlay.svg">
              <WallpaperLayer Image="wallpaper\ice.png" ZIndex="9" X="-12" Y="4" Width="2048" Height="1536" />
              <TextBlock Text="Namizje" />
              <WallpaperLayer Image="wallpaper/bear.SVG" ZIndex="-3" X="1" Y="-2" Width="128" Height="64" />
            </Window>
            """, "desktop.arcticui");

        Assert.Equal("wallpaper/underlay.svg", markup.Root.BackgroundImage);
        Assert.Equal(new VisualWallpaperLayer("wallpaper/ice.png", 9, -12, 4, 2048, 1536), markup.Root.WallpaperLayers[0]);
        Assert.Equal(new VisualWallpaperLayer("wallpaper/bear.SVG", -3, 1, -2, 128, 64), markup.Root.WallpaperLayers[1]);
        Assert.Equal(1, Assert.Single(markup.Root.Children).Id);
    }

    [Theory]
    [InlineData("<Window><WallpaperLayer Image='a.png' ZIndex='0' X='0' Y='0' Width='10' Height='10' /></Window>", "only supported directly")]
    [InlineData("<Window Role='Desktop'><WallpaperLayer Image='../a.svg' ZIndex='0' X='0' Y='0' Width='10' Height='10' /></Window>", "relative PNG or SVG")]
    [InlineData("<Window Role='Desktop'><WallpaperLayer Image='a.svg' ZIndex='-32769' X='0' Y='0' Width='10' Height='10' /></Window>", "-32768 to 32767")]
    [InlineData("<Window Role='Desktop'><WallpaperLayer Image='a.svg' ZIndex='0' X='-4097' Y='0' Width='10' Height='10' /></Window>", "-4096 to 4096")]
    [InlineData("<Window Role='Desktop'><WallpaperLayer Image='a.svg' ZIndex='0' X='0' Y='0' Width='0' Height='10' /></Window>", "1 to 2048")]
    [InlineData("<Window Role='Desktop'><WallpaperLayer Image='a.svg' ZIndex='0' X='0' Y='0' Width='10' /></Window>", "requires the 'Height' attribute")]
    public void RejectsUnsupportedWallpaperLayerValues(string source, string diagnostic)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "desktop.arcticui"));
        Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsWallpaperAnimationInCanvasCoordinatesWithoutAddingAWidget()
    {
        VisualDesignNode desktop = VisualMarkup.Parse($"""
            <Window Role="Desktop" WallpaperCanvasWidth="1672" WallpaperCanvasHeight="941" WallpaperFit="Cover">
              <WallpaperLayer Image="sky.svg" ZIndex="0" X="0" Y="0" Width="1672" Height="941" />
              {WallpaperAnimation}
              <TextBlock Text="Namizje" />
            </Window>
            """, "desktop.arcticui").Root;

        Assert.Equal(new VisualWallpaperAnimation("wallpaper/comet.svg", 1360, 36, 850, 251, 112, 48, 300, 1600),
            desktop.WallpaperAnimation);
        Assert.Single(desktop.WallpaperLayers);
        Assert.Equal(1, Assert.Single(desktop.Children).Id);
    }

    [Theory]
    [InlineData("wallpaper\\comet.svg", "../comet.svg", "relative PNG or SVG")]
    [InlineData("Width=\"112\"", "Width=\"193\"", "1 to 192")]
    [InlineData("ToX=\"850\"", "ToX=\"4097\"", "-4096 to 4096")]
    [InlineData("IntervalSeconds=\"300\"", "IntervalSeconds=\"0\"", "1 to 86400")]
    [InlineData("DurationMs=\"1600\"", "DurationMs=\"10001\"", "1 to 10000")]
    [InlineData("IntervalSeconds=\"300\"", "IntervalSeconds=\"1\"", "longer than its interval")]
    [InlineData("DurationMs=\"1600\"", "", "requires the 'DurationMs' attribute")]
    public void RejectsUnsupportedWallpaperAnimationValues(string original, string replacement, string diagnostic)
    {
        string animation = WallpaperAnimation.Replace(original, replacement, StringComparison.Ordinal);
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() =>
            VisualMarkup.Parse($"<Window Role='Desktop'>{animation}</Window>", "desktop.arcticui"));
        Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Window>", "</Window>", false, "only supported directly")]
    [InlineData("<Window Role='Desktop'><StackPanel>", "</StackPanel></Window>", false, "only supported directly")]
    [InlineData("<Window Role='Desktop'>", "</Window>", true, "at most one")]
    public void RejectsWallpaperAnimationOutsideSingleDirectDesktopChild(string parent, string closing, bool duplicate, string diagnostic)
    {
        string source = parent + WallpaperAnimation + (duplicate ? WallpaperAnimation : string.Empty) + closing;
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "desktop.arcticui"));
        Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvesOnlyRegularLayoutRelativeWallpaperAssets()
    {
        string name = Path.Combine(directory, "art.svg");
        File.WriteAllText(name, "<svg />");
        Directory.CreateDirectory(Path.Combine(directory, "directory.png"));

        Assert.True(VisualMarkup.TryResolveWallpaperImagePath(directory, "art.svg", out string? fullPath));
        Assert.Equal(name, fullPath);
        Assert.False(VisualMarkup.TryResolveButtonImagePath(directory, "art.svg", out _));
        Assert.False(VisualMarkup.TryResolveWallpaperImagePath(directory, "directory.png", out _));
        Assert.False(VisualMarkup.TryResolveWallpaperImagePath(directory, name, out _));
        Assert.False(VisualMarkup.TryResolveWallpaperImagePath(directory, "../art.svg", out _));
    }

    [Fact]
    public void RendersLetterSpacingWithInheritedAndExplicitValues()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Form Title="Naslov" LetterSpacing="-3">
              <StackPanel LetterSpacing="8">
                <TextBlock Text="Besedilo" />
                <TextBox Label="Vnos" LetterSpacing="-1" />
                <Button Text="Gumb" LetterSpacing="0" />
              </StackPanel>
            </Form>
            """, "layout.arcticui");
        VisualDesignNode panel = Assert.Single(markup.Root.Children);
        Assert.Equal(-3, markup.Root.LetterSpacing);
        Assert.Equal(8, panel.LetterSpacing);
        Assert.Null(panel.Children[0].LetterSpacing);
        Assert.Equal(-1, panel.Children[1].LetterSpacing);
        Assert.Equal(0, panel.Children[2].LetterSpacing);

        string html = markup.Render();
        Assert.Contains("<main class=\"arctic-form\" style=\"letter-spacing:-3px;\"><header><h1>Naslov</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"stack\" style=\"letter-spacing:8px;\"><p>Besedilo</p>", html, StringComparison.Ordinal);
        Assert.Contains("<label style=\"letter-spacing:-1px;\">Vnos", html, StringComparison.Ordinal);
        Assert.Contains("<button type=\"button\" disabled style=\"letter-spacing:0px;\">Gumb</button>", html, StringComparison.Ordinal);
        Assert.Contains("letter-spacing: inherit;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("letter-spacing:0px;", VisualMarkup.Parse("<Window />", "layout.arcticui").Render(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-4")]
    [InlineData("9")]
    [InlineData("1.5")]
    [InlineData("")]
    public void RejectsOutOfRangeAndNonIntegerLetterSpacing(string value)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() =>
            VisualMarkup.Parse($"<Window LetterSpacing='{value}' />", "layout.arcticui"));

        Assert.Contains("LetterSpacing must be a whole number from -3 to 8 in pixels", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Window Title='Terminal' Terminal='true' />", true)]
    [InlineData("<Form Title='Terminal' Terminal='true' />", true)]
    [InlineData("<Window Terminal='false'><TextBlock Text='Pozdrav' /></Window>", false)]
    [InlineData("<Window />", false)]
    public void ReadsTerminalAsAnOptInWindowMode(string source, bool terminal)
    {
        VisualMarkup markup = VisualMarkup.Parse(source, "layout.arcticui");

        Assert.Equal(terminal, markup.Root.Terminal);
        Assert.False(markup.HasTextBox);
    }

    [Theory]
    [InlineData("<Window Terminal='True' />", "layout.arcticui", "must be 'true' or 'false'")]
    [InlineData("<Window Terminal='true'><TextBox /></Window>", "layout.arcticui", "cannot contain child elements")]
    [InlineData("<Window Role='Desktop' Terminal='true' />", "desktop.arcticui", "only supported on an application Window")]
    [InlineData("<Window Terminal='true' />", "boot.arcticui", "only supported on an application Window")]
    [InlineData("<Form Terminal='true'><TextBox /></Form>", "layout.arcticui", "cannot contain child elements")]
    public void RejectsUnsupportedTerminalMarkup(string source, string path, string diagnostic)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, path));

        Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Window", " Workspace=\"true\"")]
    [InlineData("Form", "")]
    public void DocumentPickerButtonsResolveLayoutRequirementsRegardlessOfOrder(string element, string attributes)
    {
        VisualMarkup markup = VisualMarkup.Parse($"""
            <{element}{attributes}>
              <StackPanel>
                <Button Text="Odpri" FileDialog="Open" Click="ReadNote" />
                <Button Text="Shrani kot" FileDialog="SaveAs" />
              </StackPanel>
              <TextBox DocumentPath="true" />
              <TabStrip Labels="Prvi|Drugi" SaveDocument="SaveNote" />
              <TextBox Multiline="true" />
            </{element}>
            """, "notes.arcticui");
        VisualDesignNode open = markup.Root.Children[0].Children[0];
        VisualDesignNode saveAs = markup.Root.Children[0].Children[1];

        Assert.True(markup.HasDocumentTabs);
        Assert.Equal(VisualFileDialog.Open, open.FileDialog);
        Assert.Equal("ReadNote", open.Handler);
        Assert.True(open.ResultTargetInput);
        Assert.Equal(VisualFileDialog.SaveAs, saveAs.FileDialog);
        Assert.Null(saveAs.Handler);
        Assert.False(saveAs.ResultTargetInput);
        Assert.Equal(VisualFileDialog.None, markup.Root.Children[3].FileDialog);
        Assert.Contains("<button type=\"button\" disabled>Odpri</button>", markup.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public void UnboundOpenCanBeEditedBeforeLinkingClickFunction()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Workspace="true">
              <TabStrip Labels="Prvi|Drugi" SaveDocument="SaveNote" />
              <TextBox DocumentPath="true" />
              <TextBox />
              <Button Text="Odpri" FileDialog="Open" ResultTarget="Input" />
            </Window>
            """, "notes.arcticui");
        VisualDesignNode open = markup.Root.Children[^1];

        Assert.Equal(VisualFileDialog.Open, open.FileDialog);
        Assert.Null(open.Handler);
        Assert.True(open.ResultTargetInput);
    }

    [Theory]
    [InlineData("<Window><Button Text='Odpri' FileDialog='Open' /></Window>", "requires a TabStrip with SaveDocument and a DocumentPath TextBox")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B' SaveDocument='Save'/><TextBox/><Button Text='Odpri' FileDialog='Open'/></Window>", "requires a TabStrip with SaveDocument and a DocumentPath TextBox")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B'/><TextBox/><TextBox DocumentPath='true'/><Button Text='Odpri' FileDialog='Open'/></Window>", "requires a TabStrip with SaveDocument and a DocumentPath TextBox")]
    [InlineData("<Window><Button Text='Odpri' FileDialog='open' /></Window>", "must be 'Open' or 'SaveAs'")]
    [InlineData("<Window><Button Text='Odpri' FileDialog='Open' ResultTarget='Result' /></Window>", "only supports ResultTarget='Input'")]
    [InlineData("<Window><Button Text='Shrani' FileDialog='SaveAs' Click='Save' /></Window>", "cannot have Click or ResultTarget")]
    [InlineData("<Window><Button Text='Shrani' FileDialog='SaveAs' ResultTarget='Input' /></Window>", "cannot have Click or ResultTarget")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Button Role='Start' Text='Odpri' FileDialog='Open'/></StackPanel></Window>", "only supported on application Buttons")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='StartMenu'><Button Text='Notes' Open='notes.arcticui' FileDialog='Open'/></StackPanel></Window>", "only supported on application Buttons")]
    public void RejectsUnsupportedFileDialogOptions(string source, string diagnostic)
    {
        VisualMarkupException exception = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "notes.arcticui"));

        Assert.Contains(diagnostic, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsRoundedStylesAndUsesAccessibleImageButtonWithTextFallback()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Image="assets/boot.png" CornerRadius="128">
              <StackPanel CornerRadius="0">
                <TextBox CornerRadius="8" />
                <Button Text="Shrani &amp; zapri" Image="assets/save.png" Click="Save" CornerRadius="12" />
              </StackPanel>
            </Window>
            """, "layout.arcticui");
        VisualDesignNode panel = Assert.Single(markup.Root.Children);
        VisualDesignNode button = panel.Children[1];

        Assert.Equal(128, markup.Root.CornerRadius);
        Assert.Equal("assets/boot.png", markup.Root.Image);
        Assert.Null(markup.Root.ButtonImage);
        Assert.Equal(0, panel.CornerRadius);
        Assert.Equal("assets/save.png", button.ButtonImage);
        Assert.Null(button.Image);

        string fallback = markup.Render();
        Assert.Contains(">Shrani &amp; zapri</button>", fallback, StringComparison.Ordinal);
        Assert.DoesNotContain("<img ", fallback, StringComparison.Ordinal);

        string html = markup.Render(buttonImageSource: name =>
        {
            Assert.Equal("assets/save.png", name);
            return "/assets/button.png?key=\"&value=2";
        });
        Assert.Contains("aria-label=\"Shrani &amp; zapri\" title=\"Shrani &amp; zapri\"", html, StringComparison.Ordinal);
        Assert.Contains("style=\"border-radius:12px;\"><img src=\"/assets/button.png?key=&quot;&amp;value=2\" alt=\"\"></button>", html, StringComparison.Ordinal);
        Assert.Contains("border-radius:8px;", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Shrani &amp; zapri</button>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Window CornerRadius='-1' />", "CornerRadius")]
    [InlineData("<Window><Button Text='Shrani' CornerRadius='129' /></Window>", "CornerRadius")]
    [InlineData("<Window><Button Text='Shrani' Image='../secret.png' /></Window>", "relative PNG")]
    [InlineData("<Window><Button Text='Shrani' Image='assets/save.svg' /></Window>", "relative PNG")]
    [InlineData("<Window><Button Text='Shrani' Image='NUL.png' /></Window>", "relative PNG")]
    [InlineData("<Window><Button Text='Shrani' SaveDocument='Save' /></Window>", "SaveDocument")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B' SaveDocument='bad name'/><TextBox /></Window>", "must name one ArcticC function")]
    public void RejectsInvalidRadiusImageAndDocumentSaveMarkup(string source, string diagnostic)
    {
        VisualMarkupException exception = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "layout.arcticui"));

        Assert.Contains(diagnostic, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvesRegularButtonImageWithinLayoutDirectory()
    {
        string assets = Directory.CreateDirectory(Path.Combine(directory, "assets")).FullName;
        string icon = Path.Combine(assets, "save.PNG");
        File.WriteAllBytes(icon, []);
        Directory.CreateDirectory(Path.Combine(assets, "directory.png"));

        Assert.True(VisualMarkup.TryResolveButtonImagePath(directory, "assets\\save.PNG", out string? fullPath));
        Assert.Equal(icon, fullPath);
        Assert.False(VisualMarkup.TryResolveButtonImagePath(directory, "assets/directory.png", out _));
        Assert.False(VisualMarkup.TryResolveButtonImagePath(directory, "assets/save.PNG/child.png", out _));
        Assert.False(VisualMarkup.TryResolveButtonImagePath(directory, "assets/../save.PNG", out _));
    }

    [Fact]
    public void ManagedDocumentTabsRetainSeparateSaveHandlerAndDisplayInertPreviewActions()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Workspace="true">
              <TabStrip Labels="Prvi|Drugi" SaveDocument="SaveNote" />
              <TextBox Multiline="true" />
            </Window>
            """, "notes.arcticui");

        Assert.Equal("SaveNote", markup.Root.Children[0].SaveDocument);
        Assert.Empty(markup.Handlers);
        string html = markup.Render();
        Assert.Contains("Prvi <span aria-hidden=\"true\">×</span>", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Nov zavihek\" disabled>+</button>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentTabsKeepPathAndEditorFieldsDistinctRegardlessOfOrder()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Workspace="true">
              <TextBox DocumentPath="true" Name="path" />
              <StackPanel><Button Text="Odpri" Click="Open" ResultTarget="Input" /></StackPanel>
              <TabStrip Labels="Beležka | Osnutek | Tretji" Height="42" />
              <TextBox Name="input" Multiline="true" />
            </Window>
            """, "notes.arcticui");

        Assert.True(markup.HasDocumentTabs);
        Assert.True(markup.HasTextBox);
        Assert.True(markup.Root.Children[0].DocumentPath);
        Assert.True(Assert.Single(markup.Root.Children[1].Children).ResultTargetInput);
        Assert.Equal(VisualWidgetKind.TabStrip, markup.Root.Children[2].Kind);
        Assert.Equal(["Beležka", "Osnutek", "Tretji"], markup.Root.Children[2].TabLabels);
        Assert.False(markup.Root.Children[3].DocumentPath);

        string html = markup.Render();
        Assert.Contains("role=\"tablist\"", html, StringComparison.Ordinal);
        Assert.Contains("role=\"tab\" aria-selected=\"true\" disabled>", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"text\" disabled", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("name=\"input\"", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData("<Window Workspace='true'><TabStrip Labels='Ena||Dve'/><TextBox /></Window>", "two to six distinct")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='Ena| Ena '/><TextBox /></Window>", "two to six distinct")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B|C|D|E|F|G'/><TextBox /></Window>", "two to six distinct")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B'/><TabStrip Labels='X|Y'/><TextBox /></Window>", "one TabStrip")]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B'/><TextBox DocumentPath='true' /></Window>", "requires an editor TextBox")]
    [InlineData("<Form><TabStrip Labels='A|B'/><TextBox DocumentPath='true' /></Form>", "requires an editor TextBox")]
    [InlineData("<Window Workspace='true'><TextBox DocumentPath='true' /><TextBox /></Window>", "requires a TabStrip")]
    [InlineData("<Window Workspace='true'><TextBox DocumentPath='true' Multiline='true'/><TabStrip Labels='A|B'/><TextBox /></Window>", "must be single-line")]
    [InlineData("<Window Workspace='true'><TextBox DocumentPath='true'/><TextBox DocumentPath='true'/><TabStrip Labels='A|B'/><TextBox /></Window>", "one DocumentPath TextBox")]
    [InlineData("<Window><TabStrip Labels='A|B'/><TextBox /></Window>", "Workspace='true'")]
    [InlineData("<Window Role='Desktop'><TabStrip Labels='A|B'/></Window>", "application Window")]
    public void RejectsInvalidDocumentTabArrangements(string source, string message)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "notes.arcticui"));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Window Workspace='true'><TabStrip Labels='A|B'/><TextBox /></Window>")]
    [InlineData("<Form><TabStrip Labels='A|B'/><TextBox /></Form>")]
    public void BootLayoutCannotContainDocumentTabs(string layout)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(layout, "boot.arcticui"));

        Assert.Contains("TabStrip is only supported", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsWorkspaceMultilineInputAndResultRoutingOnTheirOwnElements()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Workspace="true">
              <StackPanel Orientation="Horizontal"><Button Text="Odpri" Click="Open" ResultTarget="Input" /></StackPanel>
              <TextBox Multiline="true" />
              <Button Text="Shrani" Click="Save" ResultTarget="Result" />
            </Window>
            """, "notes.arcticui");

        Assert.True(markup.Root.Workspace);
        Assert.Equal(VisualOrientation.Horizontal, markup.Root.Children[0].Orientation);
        Assert.True(Assert.Single(markup.Root.Children[0].Children).ResultTargetInput);
        Assert.True(markup.Root.Children[1].Multiline);
        Assert.False(markup.Root.Children[2].ResultTargetInput);
    }

    [Theory]
    [InlineData("<Window Workspace='yes' />", "Workspace must be 'true' or 'false'")]
    [InlineData("<Window Role='Desktop' Workspace='true' />", "Workspace is only supported")]
    [InlineData("<Form Workspace='true' />", "Workspace")]
    [InlineData("<Window><TextBox Multiline='yes' /></Window>", "Multiline must be 'true' or 'false'")]
    [InlineData("<Window><Button Text='Odpri' ResultTarget='Input' /></Window>", "requires a TextBox")]
    [InlineData("<Window><Button Text='Odpri' ResultTarget='Content' /></Window>", "ResultTarget must be")]
    public void RejectsInvalidWorkspaceOptions(string source, string message)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "notes.arcticui"));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void HostedWorkspaceRendersMultilineTextUsingAnEscapedTextarea()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Workspace="true"><TextBox Multiline="true" Placeholder="Besedilo &amp; zapiski" /></Window>
            """, "notes.arcticui");
        string html = markup.Render(input: "\n</textarea><script>alert(1)</script>");

        Assert.Contains("<body class=\"workspace-preview\">", html, StringComparison.Ordinal);
        Assert.Contains("<textarea name=\"input\" rows=\"8\" placeholder=\"Besedilo &amp; zapiski\"", html, StringComparison.Ordinal);
        Assert.Contains("&lt;/textarea&gt;&lt;script&gt;alert(1)&lt;/script&gt;</textarea>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ClockDefaultsToHoursAndMinutes()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Role="Desktop"><StackPanel Role="Taskbar"><Clock /></StackPanel></Window>
            """, "desktop.arcticui");

        VisualDesignNode clock = Assert.Single(Assert.Single(markup.Root.Children).Children);
        Assert.Equal("HH:mm", clock.ClockFormat);
        Assert.Null(clock.ClockDateFormat);
    }

    [Theory]
    [InlineData("dd.MM.yyyy")]
    [InlineData("dd/MM/yyyy")]
    [InlineData("yyyy-MM-dd")]
    public void RetainsSelectedClockDateFormat(string format)
    {
        VisualMarkup markup = VisualMarkup.Parse($"""
            <Window Role="Desktop"><StackPanel Role="Taskbar"><Clock DateFormat="{format}" /></StackPanel></Window>
            """, "desktop.arcticui");

        Assert.Equal(format, Assert.Single(Assert.Single(markup.Root.Children).Children).ClockDateFormat);
    }

    [Fact]
    public void ClockCalendarAcceptsItsOwnSizeFontAndColors()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Role="Desktop">
              <StackPanel Role="Taskbar">
                <Clock><Calendar Width="324" Height="260" FontSize="16" Background="#172C42" Foreground="#E3EEF6" Accent="#279488" /></Clock>
              </StackPanel>
            </Window>
            """, "desktop.arcticui");
        VisualDesignNode clock = Assert.Single(Assert.Single(markup.Root.Children).Children);
        VisualDesignNode calendar = Assert.Single(clock.Children);

        Assert.Equal(VisualWidgetKind.Calendar, calendar.Kind);
        Assert.Equal(324, calendar.Width);
        Assert.Equal(260, calendar.Height);
        Assert.Equal(16, calendar.FontSize);
        Assert.Equal("#172C42", calendar.Background);
        Assert.Equal("#E3EEF6", calendar.Foreground);
        Assert.Equal("#279488", calendar.Accent);
    }

    [Theory]
    [InlineData("<Window><Clock /></Window>", "directly in the desktop Taskbar")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><StackPanel><Clock /></StackPanel></StackPanel></Window>",
        "directly in the desktop Taskbar")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock /><Clock /></StackPanel></Window>", "supports one Clock")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock Align='Left' /></StackPanel></Window>", "must be 'Right'")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock Format='hh:mm' /></StackPanel></Window>", "Clock Format")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock DateFormat='' /></StackPanel></Window>", "Clock DateFormat")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock DateFormat='MM/dd/yy' /></StackPanel></Window>", "Clock DateFormat")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Calendar /></StackPanel></Window>", "Unsupported visual widget 'Calendar'")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock><Calendar /><Calendar /></Clock></StackPanel></Window>",
        "supports one Calendar")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Clock><Button Text='Button' /></Clock></StackPanel></Window>",
        "can only contain a Calendar")]
    public void RejectsInvalidTaskbarClocks(string source, string message)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "desktop.arcticui"));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../other.arcticui")]
    [InlineData("/outside.arcticui")]
    [InlineData("C:/outside.arcticui")]
    [InlineData("code.arcticc")]
    public void RejectsApplicationLaunchersOutsideTheProject(string path)
    {
        const string template = """
            <Window Role="Desktop"><StackPanel Role="StartMenu"><Button Text="App" Open="PATH" /></StackPanel></Window>
            """;
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() =>
            VisualMarkup.Parse(template.Replace("PATH", path, StringComparison.Ordinal), "desktop.arcticui"));

        Assert.Contains("relative path to an .arcticui file", error.Message);
    }

    [Fact]
    public void SettingsButtonCannotOpenAnApplicationLayout()
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse("""
            <Window Role="Desktop"><StackPanel Role="StartMenu">
              <Button Role="Settings" Text="Settings" Open="app.arcticui" />
            </StackPanel></Window>
            """, "desktop.arcticui"));

        Assert.Contains("custom Buttons directly in the desktop StartMenu", error.Message);
    }

    [Theory]
    [InlineData("Window")]
    [InlineData("Form")]
    public void NestedApplicationLauncherHasAnIconCaptionAndRendersAsAnInertButton(string root)
    {
        VisualMarkup markup = VisualMarkup.Parse($"""
            <{root}><StackPanel><StackPanel>
              <Button Text="Zaslon" Image="icons/display.png" Open="apps\zaslon.arcticui" />
            </StackPanel></StackPanel></{root}>
            """, "nastavitve.arcticui");

        VisualDesignNode button = markup.Root.Children[0].Children[0].Children[0];
        Assert.False(button.IsStartMenuLauncher);
        Assert.Equal("apps/zaslon.arcticui", button.OpenLayout);
        Assert.True(button.ShowButtonImageCaption);
        Assert.Empty(markup.Handlers);
        Assert.Contains("<button type=\"button\" disabled class=\"image-button image-launcher\"", markup.Render(buttonImageSource: _ => "icon.png"));
        Assert.Contains("<span>Zaslon</span>", markup.Render(buttonImageSource: _ => "icon.png"));
    }

    [Fact]
    public void TaskbarPinsUseIconWithoutVisibleCaptionAndKeepTheAccessibleLabel()
    {
        VisualMarkup markup = VisualMarkup.Parse("""
            <Window Role="Desktop">
              <StackPanel Role="Taskbar">
                <Button Role="Start" Text="Start" />
                <Button Text="Datoteke" Image="icons/files.png" Open="apps\datoteke.arcticui" Width="44" />
                <Button Text="Drugi gumb" />
              </StackPanel>
            </Window>
            """, "desktop.arcticui");
        IReadOnlyList<VisualDesignNode> buttons = Assert.Single(markup.Root.Children).Children;

        Assert.False(buttons[0].CanOpenLayout);
        Assert.True(buttons[1].IsTaskbarLauncher);
        Assert.True(buttons[1].CanOpenLayout);
        Assert.False(buttons[1].ShowButtonImageCaption);
        Assert.Equal("apps/datoteke.arcticui", buttons[1].OpenLayout);
        Assert.False(buttons[2].IsTaskbarLauncher);
        Assert.True(buttons[2].CanOpenLayout);

        string html = markup.Render(buttonImageSource: _ => "icon.png");
        Assert.Contains("class=\"image-button\" aria-label=\"Datoteke\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<span>Datoteke</span>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Window><StackPanel><Button Text='App' Open='app.arcticui' Click='Handle' /></StackPanel></Window>", "app.arcticui", "Click or ResultTarget")]
    [InlineData("<Window><Button Text='App' Open='app.arcticui' FileDialog='Open' /></Window>", "app.arcticui", "cannot also have FileDialog")]
    [InlineData("<Window ProcessWindow='true'><Button Text='App' Open='app.arcticui' /></Window>", "app.arcticui", "unavailable in a ProcessWindow")]
    [InlineData("<Window><Button Text='App' Open='app.arcticui' /></Window>", "boot.arcticui", "custom Buttons directly in the desktop StartMenu")]
    [InlineData("<Window Role='Desktop'><StackPanel><Button Text='App' Open='app.arcticui' /></StackPanel></Window>", "desktop.arcticui", "custom Buttons directly in the desktop StartMenu")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><StackPanel><Button Text='App' Open='app.arcticui' /></StackPanel></StackPanel></Window>", "desktop.arcticui", "StartMenu or Taskbar")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Button Role='Start' Text='Start' Open='app.arcticui' /></StackPanel></Window>", "desktop.arcticui", "StartMenu or Taskbar")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Button Text='App' Open='app.arcticui' /></StackPanel></Window>", "boot.arcticui", "StartMenu or Taskbar")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar'><Button Text='App' Open='app.arcticui' Click='Handle' /></StackPanel></Window>", "desktop.arcticui", "Click or ResultTarget")]
    public void RejectsOpenWhereNavigationIsUnsupported(string source, string path, string message)
    {
        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, path));

        Assert.Contains(message, error.Message);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" Orientation='Vertical'", false)]
    [InlineData(" Orientation='Horizontal'", true)]
    public void StackPanelsCanRenderTheirChildrenAsAHorizontalRow(string attribute, bool horizontal)
    {
        VisualMarkup markup = VisualMarkup.Parse($"<Window><StackPanel{attribute}><Button Text='Shrani' /></StackPanel></Window>",
            "layout.arcticui");

        Assert.Equal(horizontal ? VisualOrientation.Horizontal : VisualOrientation.Vertical,
            Assert.Single(markup.Root.Children).Orientation);
        Assert.Contains(horizontal ? "<div class=\"stack stack-horizontal\">" : "<div class=\"stack\">", markup.Render());
    }

    [Theory]
    [InlineData("<Window><StackPanel Orientation='Diagonal' /></Window>")]
    [InlineData("<Window><Button Text='Odpri' Orientation='Horizontal' /></Window>")]
    [InlineData("<Window Role='Desktop'><StackPanel Role='Taskbar' Orientation='Vertical' /></Window>")]
    public void RejectsUnsupportedStackPanelOrientation(string source)
    {
        Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse(source, "layout.arcticui"));
    }

    [Fact]
    public void RendersWidgetsThroughOneFormAndPublishesOnlyDeclaredHandlers()
    {
        string path = Write("view.axml", """
            <Window Title="Pozdrav &amp; odziv">
              <StackPanel>
                <TextBlock Text="Vnesi svoje ime." />
                <TextBox Name="input" Label="Ime" Placeholder="Tvoje ime" />
                <Button Text="Pozdravi" Click="pozdravi" />
                <Button Text="Počisti" Click="pocisti" />
              </StackPanel>
            </Window>
            """);

        VisualMarkup markup = VisualMarkup.Load(path);
        string html = markup.Render(message: "Rezultat", input: "Peter", formToken: "abc123");

        Assert.Equal(["pocisti", "pozdravi"], markup.Handlers.Order(StringComparer.Ordinal));
        Assert.Contains("<h1>Pozdrav &amp; odziv</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<form action=\"/event\" method=\"post\">", html, StringComparison.Ordinal);
        Assert.Contains("name=\"token\" value=\"abc123\"", html, StringComparison.Ordinal);
        Assert.Contains("<label>Ime<input type=\"text\" name=\"input\" value=\"Peter\" placeholder=\"Tvoje ime\"", html, StringComparison.Ordinal);
        Assert.Contains("<button type=\"submit\" name=\"handler\" value=\"pozdravi\">Pozdravi</button>", html, StringComparison.Ordinal);
        Assert.Contains("<output aria-live=\"polite\">Rezultat</output>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void EscapesXmlContentAndDynamicValuesInHtmlTextAndAttributes()
    {
        VisualMarkup markup = VisualMarkup.Load(Write("view.axml", """
            <Window Title="&lt;/title&gt;&lt;script&gt;">
              <TextBlock Text="&lt;img&gt;" />
              <TextBox Placeholder="&quot; autofocus=&quot;" />
              <Button Text="&lt;b&gt;Send&lt;/b&gt;" Click="send" />
            </Window>
            """));

        string html = markup.Render("<script>", "\" onfocus=\"bad", "tok\"en");

        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<img>", html, StringComparison.Ordinal);
        Assert.Contains("<p>&lt;img&gt;</p>", html, StringComparison.Ordinal);
        Assert.Contains("placeholder=\"&quot; autofocus=&quot;\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"&quot; onfocus=&quot;bad\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"token\" value=\"tok&quot;en\"", html, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;Send&lt;/b&gt;", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RendersAnUnboundButtonWithoutPublishingAnEvent()
    {
        string path = Write("view.axml", """
            <Window><Button Text="Osnutek" /></Window>
            """);

        VisualMarkup markup = VisualMarkup.Load(path);

        Assert.Empty(markup.Handlers);
        Assert.Contains("<button type=\"button\" disabled>Osnutek</button>", markup.Render(), StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"handler\"", markup.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public void RendersValidatedDesignerSizesAndColorsOnEachWidget()
    {
        string path = Write("view.axml", """
            <Window Title="Primer" Width="720" Background="#eef0f2" FontSize="26">
              <StackPanel Height="160" Foreground="#123abc">
                <TextBlock Text="Besedilo" FontSize="18" />
                <TextBox Label="Ime" Placeholder="Ana" Width="180" Height="42" FontSize="20"
                         Foreground="#123456" InputForeground="#563412" Background="#abcdef" />
                <Button Text="Zaženi" Click="run" Width="120" Height="44" Background="#005a79" />
              </StackPanel>
            </Window>
            """);

        VisualMarkup markup = VisualMarkup.Load(path);
        string html = markup.Render();
        VisualDesignNode panel = Assert.Single(markup.Root.Children);

        Assert.Equal(720, markup.Root.Width);
        Assert.Equal("#EEF0F2", markup.Root.Background);
        Assert.Equal(160, panel.Height);
        Assert.Equal("#123ABC", panel.Foreground);
        Assert.Equal(20, panel.Children[1].FontSize);
        Assert.Equal("run", Assert.Single(markup.Handlers));
        Assert.Contains("<main style=\"box-sizing:border-box;width:720px;max-width:100%;font-size:26px;background-color:#EEF0F2;\">",
            html, StringComparison.Ordinal);
        Assert.Contains("<h1 style=\"font-size:26px;\">Primer</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"stack\" style=\"box-sizing:border-box;height:160px;min-height:0;color:#123ABC;\">", html, StringComparison.Ordinal);
        Assert.Contains("<p style=\"font-size:18px;\">Besedilo</p>", html, StringComparison.Ordinal);
        Assert.Contains("<label style=\"font-size:20px;color:#123456;\">Ime<input", html, StringComparison.Ordinal);
        Assert.Contains("placeholder=\"Ana\" style=\"box-sizing:border-box;width:180px;max-width:100%;height:42px;min-height:0;font-size:20px;color:#563412;background-color:#ABCDEF;\"",
            html, StringComparison.Ordinal);
        Assert.Contains("value=\"run\" style=\"box-sizing:border-box;width:120px;max-width:100%;height:44px;min-height:0;background-color:#005A79;\"",
            html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("#FFFFFF", 0x000000)]
    [InlineData("#FAF3E4", 0x000000)]
    [InlineData("#122437", 0xFFFFFF)]
    public void TextBoxInputChoosesAContrastColorIndependentlyOfItsLabel(string background, int expected)
    {
        VisualMarkup markup = VisualMarkup.Parse($"""
            <Window><TextBox Label="Vnos" Foreground="#FFFFFF" Background="{background}" /></Window>
            """, "layout.arcticui");
        VisualDesignNode field = Assert.Single(markup.Root.Children);

        Assert.Equal("#FFFFFF", field.Foreground);
        Assert.Equal(expected, VisualMarkup.ResolveInputForeground(field));
        Assert.Contains(FormattableString.Invariant($"color:#{expected:X6};background-color:{background};"), markup.Render());
    }

    [Theory]
    [InlineData("<TextBox InputForeground='white' />")]
    [InlineData("<Button Text='Pritisni' InputForeground='#000000' />")]
    public void RejectsInvalidInputForegroundAttributes(string child)
    {
        Assert.Throws<VisualMarkupException>(() => VisualMarkup.Parse($"<Window>{child}</Window>", "layout.arcticui"));
    }

    [Theory]
    [InlineData("Width", "0")]
    [InlineData("Width", "1601")]
    [InlineData("Height", "50%")]
    [InlineData("Height", "12.5")]
    [InlineData("FontSize", "7")]
    [InlineData("FontSize", "129")]
    [InlineData("Foreground", "#e12")]
    [InlineData("Background", "#112233;position:fixed")]
    [InlineData("Background", "&quot; onclick=&quot;bad")]
    public void RejectsUnsupportedSizeOrColorValues(string property, string value)
    {
        string path = Write("view.axml", $"<Window><Button Text=\"Osnutek\" {property}=\"{value}\" /></Window>");

        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Load(path));

        Assert.Contains($"{path}:1:", error.Message, StringComparison.Ordinal);
        Assert.Contains(property, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Panel />", "Window")]
    [InlineData("<Window><Image /></Window>", "Unsupported visual widget")]
    [InlineData("<Window><Button Text=\"Run\" Click=\"module.run\" /></Window>", "one ArcticC function")]
    [InlineData("<Window><Button Text=\"Run\" Click=\"\" /></Window>", "one ArcticC function")]
    [InlineData("<Window><Button /></Window>", "requires a Text attribute")]
    [InlineData("<Window><TextBox Name=\"other\" /></Window>", "Name must be 'input'")]
    [InlineData("<Window><TextBox /><TextBox /></Window>", "one TextBox")]
    [InlineData("<Window><TextBlock Text=\"Text\">Unexpected</TextBlock></Window>", "Use attributes")]
    [InlineData("<Window><TextBlock Text=\"Text\"><TextBox /></TextBlock></Window>", "cannot contain child elements")]
    [InlineData("<Window><StackPanel onclick=\"alert(1)\" /></Window>", "unsupported")]
    public void RejectsUnsupportedMarkupWithSourceLocation(string markup, string reason)
    {
        string path = Write("view.axml", markup);

        VisualMarkupException error = Assert.Throws<VisualMarkupException>(() => VisualMarkup.Load(path));

        Assert.Contains($"{path}:1:", error.Message, StringComparison.Ordinal);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsDtdsAndBoundsSizeAndDepth()
    {
        string dtd = Write("dtd.axml", """
            <!DOCTYPE Window [<!ENTITY text SYSTEM 'file:///unreadable.txt'>]>
            <Window Title="&text;" />
            """);
        string large = Write("large.axml", $"<Window Title=\"{new string('a', 70 * 1024)}\" />");
        string nested = string.Concat(Enumerable.Repeat("<StackPanel>", 30)) + string.Concat(Enumerable.Repeat("</StackPanel>", 30));
        string deep = Write("deep.axml", $"<Window>{nested}</Window>");

        Assert.Throws<VisualMarkupException>(() => VisualMarkup.Load(dtd));
        Assert.Throws<VisualMarkupException>(() => VisualMarkup.Load(large));
        Assert.Contains("nested levels", Assert.Throws<VisualMarkupException>(() => VisualMarkup.Load(deep)).Message, StringComparison.Ordinal);
    }

    private string Write(string name, string markup)
    {
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, markup);
        return path;
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
