using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class VisualDesignerLayoutTests
{
    private const string LayoutPath = "layout.arcticui";

    [Fact]
    public void DesignerInsertsAConstrainedWidgetAndEditsAnchorAndSizing()
    {
        var empty = VisualDesignerLayout.Parse("<Window><ConstraintLayout /></Window>", LayoutPath);
        var added = VisualDesignerLayout.Parse(empty.Insert(1, 0, VisualWidgetKind.Button), LayoutPath);
        VisualDesignNode button = added.GetNode(2);
        Assert.Equal(new VisualConstraintAnchor(null, VisualConstraintEdge.Left), button.Constraints!.LeftTo);
        Assert.Equal(12, button.Constraints.TopMargin);

        var anchored = VisualDesignerLayout.Parse(added.UpdateProperty(2, VisualWidgetProperty.RightTo, "parent.Right"), LayoutPath);
        var updated = VisualDesignerLayout.Parse(anchored.UpdateProperty(2, VisualWidgetProperty.ConstraintWidth, "Match"), LayoutPath);
        Assert.True(updated.GetNode(2).Constraints!.MatchWidth);
        var plan = Assert.IsType<VisualConstraintLayout>(updated.GetNode(1).ConstraintLayout);
        Assert.Equal(308, Assert.Single(plan.Arrange(320, 240, (_, _) => new(70, 32))).Width);
    }

    [Fact]
    public void DesignerRenamesLayoutIdAcrossAnchorsBarriersAndChainsAtomically()
    {
        const string source = """
            <Window><ConstraintLayout>
                <TextBlock LayoutId='reference' Text='Referenca' LeftTo='parent.Left' TopTo='parent.Top' />
                <Button LayoutId='first' Text='Prvi' Width='60' Height='25' TopTo='parent.Top' />
                <Button LayoutId='second' Text='Drugi' Width='60' Height='25' TopTo='parent.Top' />
                <!-- Keep this formatting and comment. -->
                <Chain Orientation='Horizontal' References='first,second' StartTo='reference.Right' />
                <Barrier LayoutId='after' Edge='Right' References='first,second' />
                <TextBlock Text='Rezultat' LeftTo='first.Right' TopTo='first.Bottom' />
            </ConstraintLayout></Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, LayoutPath);
        Assert.Throws<VisualMarkupException>(() => layout.UpdateConstraintProperty(3, "LayoutId", null));

        string renamed = layout.UpdateProperty(3, VisualWidgetProperty.LayoutId, "primary");
        Assert.Contains("LayoutId='primary'", renamed, StringComparison.Ordinal);
        Assert.Contains("<!-- Keep this formatting and comment. -->", renamed, StringComparison.Ordinal);
        Assert.Contains("<Chain Orientation='Horizontal' References='primary,second' StartTo='reference.Right' />", renamed, StringComparison.Ordinal);
        Assert.Contains("<Barrier LayoutId='after' Edge='Right' References='primary,second' />", renamed, StringComparison.Ordinal);
        Assert.Contains("LeftTo='primary.Right' TopTo='primary.Bottom'", renamed, StringComparison.Ordinal);

        var updated = VisualDesignerLayout.Parse(renamed, LayoutPath);
        Assert.Contains("StartTo='origin.Right'", updated.UpdateConstraintProperty(2, "LayoutId", "origin"), StringComparison.Ordinal);
    }

    [Fact]
    public void DesignerChangesGuidePositionModeWithoutLeavingBothAttributes()
    {
        const string source = """
            <Window><ConstraintLayout>
                <Guideline LayoutId='guide' Orientation='Vertical' Percent='40' />
            </ConstraintLayout></Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, LayoutPath);
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(2, VisualWidgetProperty.GuidePosition, "Percent:140"));

        string updated = layout.UpdateProperty(2, VisualWidgetProperty.GuidePosition, "EndOffset:24");
        Assert.DoesNotContain("Percent=", updated, StringComparison.Ordinal);
        Assert.Contains("LayoutId='guide' Orientation='Vertical' EndOffset=\"24\"", updated, StringComparison.Ordinal);
        var parsed = VisualDesignerLayout.Parse(updated, LayoutPath);
        Assert.Equal(new VisualConstraintGuide(VisualOrientation.Vertical, VisualGuidePositionKind.EndOffset, 24),
            parsed.GetNode(2).ConstraintGuide);
    }

    [Fact]
    public void DesignerUpdatesWallpaperCanvasWithoutRescalingLayerCoordinates()
    {
        const string path = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop" WallpaperCanvasWidth="640" WallpaperFit="Stretch">
                <WallpaperLayer Image="art.svg" ZIndex="3" X="37" Y="61" Width="120" Height="200" />
            </Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, path);
        var width = VisualDesignerLayout.Parse(layout.UpdateProperty(0, VisualWidgetProperty.WallpaperCanvasWidth, "1672"), path);
        var height = VisualDesignerLayout.Parse(width.UpdateProperty(0, VisualWidgetProperty.WallpaperCanvasHeight, "941"), path);
        var cover = VisualDesignerLayout.Parse(height.UpdateProperty(0, VisualWidgetProperty.WallpaperFit, "Cover"), path);
        Assert.Equal(1672, cover.Root.WallpaperCanvasWidth);
        Assert.Equal(941, cover.Root.WallpaperCanvasHeight);
        Assert.True(cover.Root.WallpaperCover);
        Assert.Equal(layout.Root.WallpaperLayers, cover.Root.WallpaperLayers);

        var reset = VisualDesignerLayout.Parse(cover.UpdateProperty(0, VisualWidgetProperty.WallpaperCanvasWidth, null), path);
        Assert.Equal(1024, reset.Root.WallpaperCanvasWidth);
        Assert.Equal(941, reset.Root.WallpaperCanvasHeight);
        Assert.True(reset.Root.WallpaperCover);
    }

    [Fact]
    public void DesignerEditsWallpaperLayersWithoutMovingOtherMarkup()
    {
        const string source = """
            <Window Role="Desktop">
              <!-- an authored comment -->
              <WallpaperLayer Image="one.png" ZIndex="0" X="0" Y="0" Width="100" Height="100"></WallpaperLayer>
              <TextBlock Text="Pozdrav" />
              <WallpaperLayer Image="two.svg" ZIndex="4" X="10" Y="20" Width="40" Height="60" />
            </Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, "desktop.arcticui");
        var replacement = new VisualWallpaperLayer("wallpaper/first.svg", 1, 2, -3, 400, 500);
        string updated = layout.UpdateWallpaperLayer(0, replacement);
        var parsed = VisualDesignerLayout.Parse(updated, "desktop.arcticui");
        Assert.Equal(replacement, parsed.Root.WallpaperLayers[0]);
        Assert.Contains("<!-- an authored comment -->", updated, StringComparison.Ordinal);
        Assert.DoesNotContain("</WallpaperLayer>", updated, StringComparison.Ordinal);
        Assert.Contains("<TextBlock Text=\"Živjo\" />", parsed.UpdateProperty(1, VisualWidgetProperty.Text, "Živjo"), StringComparison.Ordinal);

        var third = new VisualWallpaperLayer("three.png", 9, 0, 0, 128, 64);
        var appended = VisualDesignerLayout.Parse(parsed.UpdateWallpaperLayer(2, third), "desktop.arcticui");
        Assert.Equal(third, appended.Root.WallpaperLayers[2]);
        string removed = appended.UpdateWallpaperLayer(1, null);
        Assert.DoesNotContain("two.svg", removed, StringComparison.Ordinal);
        Assert.Equal(new[] { replacement, third }, VisualDesignerLayout.Parse(removed, "desktop.arcticui").Root.WallpaperLayers);
    }

    [Fact]
    public void DesignerPreservesWallpaperAnimationWhenEditingFollowingWidgets()
    {
        const string path = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop">
              <WallpaperAnimation Image="comet.svg" X="100" Y="0" ToX="0" ToY="100"
                                  Width="30" Height="20" IntervalSeconds="300" DurationMs="1600"></WallpaperAnimation>
              <TextBlock Text="Pozdrav" />
            </Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, path);
        VisualDesignNode label = Assert.Single(layout.Root.Children);

        string updated = layout.UpdateProperty(label.Id, VisualWidgetProperty.Text, "Živjo");
        var parsed = VisualDesignerLayout.Parse(updated, path);

        Assert.NotNull(parsed.Root.WallpaperAnimation);
        Assert.Equal(layout.Root.WallpaperAnimation, parsed.Root.WallpaperAnimation);
        Assert.Equal("Živjo", Assert.Single(parsed.Root.Children).Text);
    }

    [Fact]
    public void DesignerAddsWallpaperToAnEmptyDesktopWindow()
    {
        var layout = VisualDesignerLayout.Parse("<Window Role='Desktop' />", "desktop.arcticui");
        var layer = new VisualWallpaperLayer("sky.svg", 0, 0, 0, 1024, 768);
        var updated = VisualDesignerLayout.Parse(layout.UpdateWallpaperLayer(0, layer), "desktop.arcticui");
        Assert.Equal(layer, Assert.Single(updated.Root.WallpaperLayers));
        Assert.Empty(updated.Root.Children);
    }

    [Fact]
    public void DesignerRoundTripsLetterSpacingAndRestoresInheritanceWhenCleared()
    {
        const string source = """
            <Window LetterSpacing="-2">
              <StackPanel><TextBlock Text="Besedilo" /></StackPanel>
            </Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, LayoutPath);
        VisualDesignNode text = layout.Root.Children[0].Children[0];
        Assert.Null(layout.GetInheritedLetterSpacing(layout.Root.Id));
        Assert.Equal(-2, layout.GetInheritedLetterSpacing(text.Id));

        string saved = layout.UpdateProperty(text.Id, VisualWidgetProperty.LetterSpacing, "0");
        var explicitZero = VisualDesignerLayout.Parse(saved, LayoutPath);
        Assert.Equal(0, explicitZero.GetNode(text.Id).LetterSpacing);
        Assert.Equal(-2, explicitZero.GetInheritedLetterSpacing(text.Id));
        Assert.Equal(source, explicitZero.UpdateProperty(text.Id, VisualWidgetProperty.LetterSpacing, null));

        string changedParent = layout.UpdateProperty(layout.Root.Children[0].Id, VisualWidgetProperty.LetterSpacing, "8");
        Assert.Equal(8, VisualDesignerLayout.Parse(changedParent, LayoutPath).GetInheritedLetterSpacing(text.Id));
        string zeroParent = layout.UpdateProperty(layout.Root.Children[0].Id, VisualWidgetProperty.LetterSpacing, "0");
        Assert.Equal(0, VisualDesignerLayout.Parse(zeroParent, LayoutPath).GetInheritedLetterSpacing(text.Id));
    }

    [Fact]
    public void DesignerTogglesTerminalOnAnEmptyWindowWithoutChangingItsAppearanceProperties()
    {
        const string source = "<Window Title='Terminal' Foreground='#F0FAFF' />";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        string enabled = layout.UpdateProperty(0, VisualWidgetProperty.Terminal, "true");
        var terminal = VisualDesignerLayout.Parse(enabled, LayoutPath);

        Assert.True(terminal.Root.Terminal);
        Assert.Equal("#F0FAFF", terminal.Root.Foreground);
        Assert.Equal(source, terminal.UpdateProperty(0, VisualWidgetProperty.Terminal, null));
        Assert.Throws<VisualMarkupException>(() => terminal.Insert(0, 0, VisualWidgetKind.TextBox));
        var terminalForm = VisualDesignerLayout.Parse(terminal.SetForm(enabled: true), LayoutPath);
        Assert.Equal(VisualWidgetKind.Form, terminalForm.Root.Kind);
        Assert.True(terminalForm.Root.Terminal);
        Assert.Equal(enabled, terminalForm.SetForm(enabled: false));
        Assert.Equal("<Form Title='Terminal' Foreground='#F0FAFF' Terminal=\"false\" />",
            VisualDesignerLayout.Parse(layout.UpdateProperty(0, VisualWidgetProperty.Terminal, "false"), LayoutPath).SetForm(enabled: true));
    }

    [Fact]
    public void DesktopContextMenuCanBeToggledWithoutChangingOtherMarkup()
    {
        const string source = "<Window Role='Desktop' Title='Namizje'><TextBlock Text='Pozdrav' /></Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, "desktop.arcticui");
        Assert.False(layout.Root.ContextMenu);

        string enabled = layout.UpdateProperty(0, VisualWidgetProperty.ContextMenu, "true");
        var saved = VisualDesignerLayout.Parse(enabled, "desktop.arcticui");

        Assert.True(saved.Root.ContextMenu);
        Assert.Contains("ContextMenu=\"true\"", enabled, StringComparison.Ordinal);
        Assert.Equal(source, saved.UpdateProperty(0, VisualWidgetProperty.ContextMenu, null));
        Assert.False(VisualDesignerLayout.Parse(saved.UpdateProperty(0, VisualWidgetProperty.ContextMenu, "false"), "desktop.arcticui").Root.ContextMenu);
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(0, VisualWidgetProperty.ContextMenu, "True"));
        Assert.Throws<VisualMarkupException>(() => VisualDesignerLayout.Parse("<Window ContextMenu='true' />", LayoutPath));
    }

    [Fact]
    public void DesktopShortcutsAreVisibleByDefaultAndCanBeHidden()
    {
        const string desktopPath = "desktop.arcticui";
        const string source = "<Window Role='Desktop' />";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, desktopPath);
        Assert.True(layout.Root.ShowShortcuts);

        string hidden = layout.UpdateProperty(0, VisualWidgetProperty.ShowShortcuts, "false");
        VisualDesignerLayout hiddenLayout = VisualDesignerLayout.Parse(hidden, desktopPath);
        Assert.False(hiddenLayout.Root.ShowShortcuts);
        Assert.Equal(source, hiddenLayout.UpdateProperty(0, VisualWidgetProperty.ShowShortcuts, null));
        Assert.Throws<VisualMarkupException>(() => VisualDesignerLayout.Parse("<Window ShowShortcuts='false' />", LayoutPath));
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(0, VisualWidgetProperty.ShowShortcuts, "False"));
    }

    [Fact]
    public void DesignerRoundTripsFileDialogModesWhileKeepingTheAppropriateHandler()
    {
        const string source = """
            <Window Workspace="true">
              <TabStrip Labels="Prvi|Drugi" SaveDocument="SaveNote" />
              <TextBox DocumentPath="true" />
              <TextBox Multiline="true" />
              <Button Text="Odpri" />
              <Button Text="Shrani kot" />
            </Window>
            """;
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int open = layout.Root.Children[3].Id;
        int saveAs = layout.Root.Children[4].Id;

        string picker = layout.UpdateProperty(open, VisualWidgetProperty.FileDialog, "Open");
        string linked = VisualDesignerLayout.Parse(picker, LayoutPath).BindButton(open, "ReadNote");
        string both = VisualDesignerLayout.Parse(linked, LayoutPath).UpdateProperty(saveAs, VisualWidgetProperty.FileDialog, "SaveAs");
        var saved = VisualDesignerLayout.Parse(both, LayoutPath);

        Assert.Equal(VisualFileDialog.Open, saved.GetNode(open).FileDialog);
        Assert.Equal("ReadNote", saved.GetNode(open).Handler);
        Assert.Equal(VisualFileDialog.SaveAs, saved.GetNode(saveAs).FileDialog);
        Assert.Null(saved.GetNode(saveAs).Handler);
        Assert.Equal("SaveNote", saved.ManagedSaveHandler);
        Assert.Equal(linked, saved.UpdateProperty(saveAs, VisualWidgetProperty.FileDialog, null));
        Assert.Throws<VisualMarkupException>(() => saved.BindButton(saveAs, "SaveNote"));
    }

    [Fact]
    public void DesignerUpdatesRadiusButtonImageAndSaveCallbackIndependently()
    {
        const string source = """
            <Window Workspace="true">
              <TabStrip Labels="Prvi|Drugi" />
              <TextBox Multiline="true" />
              <Button Text="Shrani" Click="SaveNote" />
            </Window>
            """;
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int tabs = layout.Root.Children[0].Id;
        int button = layout.Root.Children[2].Id;

        string rounded = layout.UpdateProperty(button, VisualWidgetProperty.CornerRadius, "12");
        string withImage = VisualDesignerLayout.Parse(rounded, LayoutPath)
            .UpdateProperty(button, VisualWidgetProperty.ButtonImage, "assets/save.png");
        string managed = VisualDesignerLayout.Parse(withImage, LayoutPath)
            .UpdateProperty(tabs, VisualWidgetProperty.SaveDocument, "SaveNote");
        var saved = VisualDesignerLayout.Parse(managed, LayoutPath);

        Assert.Equal(12, saved.GetNode(button).CornerRadius);
        Assert.Equal("assets/save.png", saved.GetNode(button).ButtonImage);
        Assert.Equal("SaveNote", saved.ManagedSaveHandler);
        Assert.Equal("SaveNote", Assert.Single(saved.Handlers));
        Assert.Contains("<TextBox Multiline=\"true\" />", managed, StringComparison.Ordinal);
        Assert.Equal(withImage, saved.UpdateProperty(tabs, VisualWidgetProperty.SaveDocument, null));
        Assert.Equal(rounded, VisualDesignerLayout.Parse(withImage, LayoutPath)
            .UpdateProperty(button, VisualWidgetProperty.ButtonImage, null));
    }

    [Theory]
    [InlineData("<Window Workspace='true'><TextBox Name='input' Multiline='true' /></Window>")]
    [InlineData("<Form><TextBox Name='input' Multiline='true' /></Form>")]
    public void DesignerInsertsDocumentTabStripAndPathFieldWithoutReplacingTheEditor(string source)
    {
        var design = VisualDesignerLayout.Parse(source, LayoutPath);
        string insertedTabs = design.Insert(0, 0, VisualWidgetKind.TabStrip);
        var withTabs = VisualDesignerLayout.Parse(insertedTabs, LayoutPath);
        string namedTabs = withTabs.UpdateProperty(withTabs.Root.Children[0].Id, VisualWidgetProperty.TabLabels, "Prvi|Drugi");
        var renamed = VisualDesignerLayout.Parse(namedTabs, LayoutPath);
        string insertedPath = renamed.Insert(0, 1, VisualWidgetKind.TextBox, documentPath: true);
        var final = VisualDesignerLayout.Parse(insertedPath, LayoutPath);

        Assert.True(final.HasDocumentTabs);
        Assert.Equal(["Prvi", "Drugi"], final.Root.Children[0].TabLabels);
        Assert.True(final.Root.Children[1].DocumentPath);
        Assert.True(final.Root.Children[2].Multiline);
        Assert.False(final.Root.Children[2].DocumentPath);
        Assert.Contains("Name='input'", insertedPath, StringComparison.Ordinal);
    }

    [Fact]
    public void DesignerConvertsNotesBetweenFormAndWorkspaceWithoutLosingDocumentControls()
    {
        const string source = """
            <Window Title="Zapiski" Workspace="true">
              <TabStrip SaveDocument="SaveNote" Labels="Prvi|Drugi" />
              <TextBox DocumentPath="true" />
              <TextBox Multiline="true" />
              <Button Text="Odpri" FileDialog="Open" Click="ReadNote" />
            </Window>
            """;
        var workspace = VisualDesignerLayout.Parse(source, "notes.arcticui");
        var form = VisualDesignerLayout.Parse(workspace.SetForm(enabled: true), "notes.arcticui");
        Assert.Equal(VisualWidgetKind.Form, form.Root.Kind);
        Assert.False(form.Root.Workspace);
        Assert.True(form.HasDocumentTabs);
        Assert.Equal("SaveNote", form.ManagedSaveHandler);
        Assert.Equal(VisualFileDialog.Open, form.Root.Children[3].FileDialog);

        string restored = form.SetForm(enabled: false);
        Assert.Equal(source, restored);
    }

    [Fact]
    public void DesignerCanInsertFileExplorerInsideAForm()
    {
        var form = VisualDesignerLayout.Parse("<Form Title='Datoteke' />", "files.arcticui");
        string inserted = form.Insert(0, 0, VisualWidgetKind.FileExplorer);
        var layout = VisualDesignerLayout.Parse(inserted, "files.arcticui");

        Assert.Equal(VisualWidgetKind.Form, layout.Root.Kind);
        Assert.Equal(VisualWidgetKind.FileExplorer, Assert.Single(layout.Root.Children).Kind);
    }

    [Fact]
    public void WorkspaceOptionsRoundTripWithoutChangingOtherMarkup()
    {
        const string source = "<Window Title='Zapiski'>\n  <Button Text='Odpri' Click='Open' />\n  <TextBox Label='Vsebina' />\n</Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int button = layout.Root.Children[0].Id;
        int field = layout.Root.Children[1].Id;
        Assert.False(layout.Root.Workspace);
        Assert.False(layout.GetNode(field).Multiline);
        Assert.False(layout.GetNode(button).ResultTargetInput);

        string workspace = layout.UpdateProperty(0, VisualWidgetProperty.Workspace, "true");
        string multiline = VisualDesignerLayout.Parse(workspace, LayoutPath).UpdateProperty(field, VisualWidgetProperty.Multiline, "true");
        string routed = VisualDesignerLayout.Parse(multiline, LayoutPath).UpdateProperty(button, VisualWidgetProperty.ResultTarget, "Input");
        var saved = VisualDesignerLayout.Parse(routed, LayoutPath);

        Assert.True(saved.Root.Workspace);
        Assert.True(saved.GetNode(field).Multiline);
        Assert.True(saved.GetNode(button).ResultTargetInput);
        Assert.Contains("Title='Zapiski'", routed, StringComparison.Ordinal);
        Assert.Contains("Click='Open'", routed, StringComparison.Ordinal);
        string form = saved.SetForm(enabled: true);
        Assert.DoesNotContain("Workspace", form, StringComparison.Ordinal);
        Assert.True(VisualDesignerLayout.Parse(form, LayoutPath).GetNode(field).Multiline);
    }

    [Fact]
    public void InsertKeepsCommentsNewlinesAndAttributesOutsideTheInsertion()
    {
        string source = "<?xml version='1.0'?>\r\n<Window Title='Hello &gt; welcome'>\r\n" +
            "  <StackPanel>\r\n    <!-- keep -->\r\n    <TextBlock Text='Počasi' />\r\n  </StackPanel>\r\n</Window>\r\n";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int containerId = layout.Root.Children[0].Id;

        string updated = layout.Insert(containerId, 0, VisualWidgetKind.Button);

        Assert.Equal(source.Replace("    <TextBlock", "    <Button Text=\"Gumb\" />\r\n    <TextBlock", StringComparison.Ordinal), updated);
        Assert.Equal(VisualWidgetKind.TextBlock, Assert.Single(layout.GetNode(containerId).Children).Kind);
        VisualDesignerLayout result = VisualDesignerLayout.Parse(updated, LayoutPath);
        Assert.Equal(VisualWidgetKind.Button, result.GetNode(containerId).Children[0].Kind);
        Assert.Empty(result.Handlers);
    }

    [Theory]
    [InlineData("<Window Title='Z > A' />")]
    [InlineData("<Window><StackPanel /></Window>")]
    public void InsertExpandsAnEmptySelfClosingContainer(string source)
    {
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int target = layout.Root.Children.FirstOrDefault()?.Id ?? layout.Root.Id;

        string updated = layout.Insert(target, 0, VisualWidgetKind.TextBlock);

        VisualDesignerLayout result = VisualDesignerLayout.Parse(updated, LayoutPath);
        Assert.Equal("Besedilo", Assert.Single(result.GetNode(target).Children).Text);
    }

    [Fact]
    public void AppendDoesNotMistakeCommentForClosingTag()
    {
        const string source = "<Window>\n\t<!-- </Window> -->\n\t<StackPanel />\n</Window>";

        string updated = VisualDesignerLayout.Parse(source, LayoutPath).Insert(0, 1, VisualWidgetKind.Button);

        Assert.Equal(source.Replace("\n</Window>", "\n\t<Button Text=\"Gumb\" />\n</Window>", StringComparison.Ordinal), updated);
    }

    [Fact]
    public void TextBoxInputForegroundCanBeEditedWithoutChangingItsLabel()
    {
        const string source = """<Window><TextBox Foreground="#FFFFFF" Background="#FAF3E4" /></Window>""";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        VisualDesignNode field = Assert.Single(layout.Root.Children);

        string updated = layout.UpdateProperty(field.Id, VisualWidgetProperty.InputForeground, "#123456");
        VisualDesignerLayout reloaded = VisualDesignerLayout.Parse(updated, LayoutPath);
        Assert.Equal("#FFFFFF", reloaded.GetNode(field.Id).Foreground);
        Assert.Equal(0x123456, VisualMarkup.ResolveInputForeground(reloaded.GetNode(field.Id)));

        string cleared = reloaded.UpdateProperty(field.Id, VisualWidgetProperty.InputForeground, null);
        Assert.Equal(0, VisualMarkup.ResolveInputForeground(VisualDesignerLayout.Parse(cleared, LayoutPath).GetNode(field.Id)));
    }

    [Fact]
    public void DesignerKeepsHorizontalOrientationWhenInsertingASecondAction()
    {
        const string source = """<Window><StackPanel><Button Text="Shrani" /></StackPanel></Window>""";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int groupId = Assert.Single(layout.Root.Children).Id;
        string horizontal = layout.UpdateProperty(groupId, VisualWidgetProperty.Orientation, "Horizontal");
        VisualDesignerLayout row = VisualDesignerLayout.Parse(horizontal, LayoutPath);
        string inserted = row.Insert(groupId, 1, VisualWidgetKind.Button);
        VisualDesignNode current = VisualDesignerLayout.Parse(inserted, LayoutPath).GetNode(groupId);

        Assert.Equal(VisualOrientation.Horizontal, current.Orientation);
        Assert.Equal(["Shrani", "Gumb"], current.Children.Select(child => child.Text));
    }

    [Fact]
    public void StartMenuButtonCanChooseAndClearItsApplicationLayout()
    {
        const string path = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop">
              <StackPanel Role="StartMenu"><Button Text="Diagnostika" /></StackPanel>
            </Window>
            """;
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, path);
        VisualDesignNode button = Assert.Single(Assert.Single(layout.Root.Children).Children);
        Assert.True(button.IsStartMenuLauncher);

        string updated = layout.UpdateProperty(button.Id, VisualWidgetProperty.OpenLayout, "apps/diagnostics.arcticui");
        VisualDesignerLayout result = VisualDesignerLayout.Parse(updated, path);
        Assert.Equal("apps/diagnostics.arcticui", result.GetNode(button.Id).OpenLayout);
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(button.Id, VisualWidgetProperty.OpenLayout, "../other.arcticui"));

        string cleared = result.UpdateProperty(button.Id, VisualWidgetProperty.OpenLayout, null);
        Assert.Null(VisualDesignerLayout.Parse(cleared, path).GetNode(button.Id).OpenLayout);
    }

    [Fact]
    public void TaskbarButtonCanChooseThenClearItsLauncherAndIcon()
    {
        const string path = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop">
              <StackPanel Role="Taskbar"><Button Text="Arhiv" /></StackPanel>
            </Window>
            """;
        var layout = VisualDesignerLayout.Parse(source, path);
        int id = Assert.Single(Assert.Single(layout.Root.Children).Children).Id;

        var target = VisualDesignerLayout.Parse(layout.UpdateProperty(id, VisualWidgetProperty.OpenLayout, "apps/arhiv.arcticui"), path);
        var pin = VisualDesignerLayout.Parse(target.UpdateProperty(id, VisualWidgetProperty.ButtonImage, "icons/arhiv.png"), path);
        Assert.True(pin.GetNode(id).IsTaskbarLauncher);
        Assert.False(pin.GetNode(id).ShowButtonImageCaption);
        Assert.Equal("icons/arhiv.png", pin.GetNode(id).ButtonImage);

        var cleared = VisualDesignerLayout.Parse(pin.UpdateProperty(id, VisualWidgetProperty.OpenLayout, null), path);
        Assert.False(cleared.GetNode(id).IsTaskbarLauncher);
        Assert.Equal(source, cleared.UpdateProperty(id, VisualWidgetProperty.ButtonImage, null));
    }

    [Fact]
    public void OrdinaryNestedButtonCanChooseAndClearItsApplicationLayout()
    {
        const string source = "<Window><StackPanel><StackPanel><Button Text='Zaslon' /></StackPanel></StackPanel></Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        VisualDesignNode button = layout.Root.Children[0].Children[0].Children[0];
        Assert.True(button.CanOpenLayout);
        Assert.Null(button.OpenLayout);

        string updated = layout.UpdateProperty(button.Id, VisualWidgetProperty.OpenLayout, "nastavitve/zaslon.arcticui");
        VisualDesignerLayout result = VisualDesignerLayout.Parse(updated, LayoutPath);
        Assert.Equal("nastavitve/zaslon.arcticui", result.GetNode(button.Id).OpenLayout);
        Assert.Throws<VisualMarkupException>(() => result.BindButton(button.Id, "UrediZaslon"));
        Assert.Equal(source, result.UpdateProperty(button.Id, VisualWidgetProperty.OpenLayout, null));
    }

    [Fact]
    public void ClockCanOnlyBeAddedToTheTaskbarAndItsFormatUpdatesTheMarkup()
    {
        const string desktopPath = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop">
              <StackPanel Role="Taskbar"><Button Role="Start" Text="Start" /></StackPanel>
            </Window>
            """;
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, desktopPath);
        int taskbarId = Assert.Single(layout.Root.Children).Id;
        Assert.Throws<VisualMarkupException>(() => layout.Insert(0, 0, VisualWidgetKind.Clock));

        string inserted = layout.Insert(taskbarId, 0, VisualWidgetKind.Clock);
        layout = VisualDesignerLayout.Parse(inserted, desktopPath);
        VisualDesignNode clock = layout.GetNode(taskbarId).Children[1];
        Assert.Equal(VisualWidgetKind.Clock, clock.Kind);
        Assert.Equal("dd.MM.yyyy", clock.ClockDateFormat);
        Assert.Throws<VisualMarkupException>(() => layout.Insert(taskbarId, 0, VisualWidgetKind.Clock));

        string updated = layout.UpdateProperty(clock.Id, VisualWidgetProperty.ClockFormat, "HH:mm:ss");

        Assert.Equal(inserted.Replace("Format=\"HH:mm\"", "Format=\"HH:mm:ss\"", StringComparison.Ordinal), updated);
        Assert.Equal("HH:mm:ss", VisualDesignerLayout.Parse(updated, desktopPath).GetNode(clock.Id).ClockFormat);
    }

    [Fact]
    public void ClockDateFormatCanBeChangedOrClearedIndependentlyOfTime()
    {
        const string path = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop">
              <StackPanel Role="Taskbar"><Clock Format='HH:mm:ss' DateFormat='dd.MM.yyyy' /></StackPanel>
            </Window>
            """;
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, path);
        int clockId = Assert.Single(Assert.Single(layout.Root.Children).Children).Id;

        string updated = layout.UpdateProperty(clockId, VisualWidgetProperty.ClockDateFormat, "yyyy-MM-dd");
        Assert.Equal(source.Replace("DateFormat='dd.MM.yyyy'", "DateFormat='yyyy-MM-dd'", StringComparison.Ordinal), updated);

        string cleared = VisualDesignerLayout.Parse(updated, path).UpdateProperty(clockId, VisualWidgetProperty.ClockDateFormat, null);
        VisualDesignNode clock = VisualDesignerLayout.Parse(cleared, path).GetNode(clockId);
        Assert.DoesNotContain("DateFormat", cleared, StringComparison.Ordinal);
        Assert.Null(clock.ClockDateFormat);
        Assert.Equal("HH:mm:ss", clock.ClockFormat);
    }

    [Fact]
    public void AddsCalendarToSelfClosingClockAndChangesItsAccent()
    {
        const string path = "desktop.arcticui";
        const string source = """
            <Window Role="Desktop">
              <StackPanel Role="Taskbar"><Clock DateFormat='dd.MM.yyyy' /></StackPanel>
            </Window>
            """;
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, path);
        VisualDesignNode taskbar = Assert.Single(layout.Root.Children);
        VisualDesignNode clock = Assert.Single(taskbar.Children);
        Assert.Throws<VisualMarkupException>(() => layout.Insert(taskbar.Id, 0, VisualWidgetKind.Calendar));

        string inserted = layout.Insert(clock.Id, 0, VisualWidgetKind.Calendar);
        layout = VisualDesignerLayout.Parse(inserted, path);
        VisualDesignNode calendar = Assert.Single(layout.GetNode(clock.Id).Children);
        string updated = layout.UpdateProperty(calendar.Id, VisualWidgetProperty.Accent, "#279488");

        Assert.Contains("<Calendar Accent=\"#279488\" />", updated, StringComparison.Ordinal);
        Assert.Equal("dd.MM.yyyy", layout.GetNode(clock.Id).ClockDateFormat);
        Assert.Throws<VisualMarkupException>(() => layout.Insert(clock.Id, 1, VisualWidgetKind.Calendar));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void EditingBootWidgetsPreservesTheMotionPath(string newline)
    {
        const string bootPath = "boot.arcticui";
        const string template = """
            <Window AnimationImage="assets/star.png">
              <MotionPath>
                <Point X="100" Y="350" />
                <Point X="460" Y="150" DurationMs="800" Easing="EaseIn" />
              </MotionPath>
              <TextBlock Text="Loading" />
            </Window>
            """;
        string source = template.ReplaceLineEndings(newline);
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, bootPath);
        int captionId = Assert.Single(layout.Root.Children).Id;

        string updated = layout.UpdateProperty(captionId, VisualWidgetProperty.Text, "Starting");
        string inserted = VisualDesignerLayout.Parse(updated, bootPath).Insert(0, 0, VisualWidgetKind.TextBlock);

        Assert.Equal(source.Replace("  <TextBlock Text=\"Loading\" />", $"  <TextBlock Text=\"Besedilo\" />{newline}  <TextBlock Text=\"Starting\" />",
            StringComparison.Ordinal), inserted);
        VisualDesignerLayout result = VisualDesignerLayout.Parse(inserted, bootPath);
        Assert.Equal(new VisualMotionPoint(460, 150, 800, VisualMotionEasing.EaseIn), result.Root.MotionPath[1]);
    }

    [Fact]
    public void BindButtonOnlyChangesTheSelectedButtonAndKeepsExistingAttributeFormatting()
    {
        const string source = "<Window>\n" +
            "  <TextBlock Text='Klik' />\n  <Button Text='R > L' />\n  <Button Text='Drug' Click = 'stari' />\n</Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);

        string bound = layout.BindButton(layout.Root.Children[1].Id, "Prvi");
        Assert.Equal(source.Replace("Text='R > L'", "Text='R > L' Click=\"Prvi\"", StringComparison.Ordinal), bound);
        Assert.Equal(["stari"], layout.Handlers);

        VisualDesignerLayout reloaded = VisualDesignerLayout.Parse(bound, LayoutPath);
        int other = reloaded.Root.Children[2].Id;
        Assert.Equal(bound, reloaded.BindButton(other, "stari"));
        string rebound = reloaded.BindButton(other, "Novi");
        Assert.Equal(bound.Replace("Click = 'stari'", "Click = 'Novi'", StringComparison.Ordinal), rebound);
        Assert.Equal(["Novi", "Prvi"], VisualDesignerLayout.Parse(rebound, LayoutPath).Handlers.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void InvalidDesignerActionsLeaveTheCurrentSnapshotUsable()
    {
        const string source = "<Window><TextBox /></Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int textbox = Assert.Single(layout.Root.Children).Id;

        Assert.Throws<VisualMarkupException>(() => layout.Insert(0, 1, VisualWidgetKind.TextBox));
        Assert.Throws<VisualMarkupException>(() => layout.Insert(textbox, 0, VisualWidgetKind.Button));
        Assert.Throws<VisualMarkupException>(() => layout.BindButton(textbox, "OnClick"));
        Assert.Throws<VisualMarkupException>(() => layout.GetNode(999));
        Assert.Throws<VisualMarkupException>(() => VisualDesignerLayout.Parse("<Window><TextBox />", LayoutPath));

        Assert.Equal("<Window><TextBox /><Button Text=\"Gumb\" /></Window>", layout.Insert(0, 1, VisualWidgetKind.Button));
    }

    [Fact]
    public void UpdateTextPreservesQuotedAttributeFormattingAndSurroundingMarkup()
    {
        const string source = "<Window>\r\n  <!-- keep -->\r\n  <Button Text = 'Klik &amp; pojdi' Click=\"Odpri\" />\r\n</Window>";
        const string caption = "Živjo & <ime> 'test'\nNova vrstica";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int button = Assert.Single(layout.Root.Children).Id;

        Assert.Same(source, layout.UpdateProperty(button, VisualWidgetProperty.Text, "Klik & pojdi"));
        string updated = layout.UpdateProperty(button, VisualWidgetProperty.Text, caption);

        Assert.Equal(source.Replace("Klik &amp; pojdi", "Živjo &amp; &lt;ime&gt; &apos;test&apos;&#xA;Nova vrstica",
            StringComparison.Ordinal), updated);
        Assert.Equal(caption, VisualDesignerLayout.Parse(updated, LayoutPath).GetNode(button).Text);
        Assert.Equal("Klik & pojdi", layout.GetNode(button).Text);
    }

    [Fact]
    public void UpdatePropertyMapsWindowAndTextBoxTextToTheirOwnAttributes()
    {
        const string source = "<Window><TextBox Placeholder=\"Ime\" /></Window>";
        string titled = VisualDesignerLayout.Parse(source, LayoutPath).UpdateProperty(0, VisualWidgetProperty.Text, "Pozdrav");
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(titled, LayoutPath);
        int textbox = Assert.Single(layout.Root.Children).Id;

        string labeled = layout.UpdateProperty(textbox, VisualWidgetProperty.Text, "Tvoje ime");
        string reset = VisualDesignerLayout.Parse(labeled, LayoutPath).UpdateProperty(textbox, VisualWidgetProperty.Placeholder, null);

        Assert.Equal("<Window Title=\"Pozdrav\"><TextBox Label=\"Tvoje ime\" /></Window>", reset);
        Assert.Same(reset, VisualDesignerLayout.Parse(reset, LayoutPath).UpdateProperty(textbox, VisualWidgetProperty.Placeholder, null));
    }

    [Fact]
    public void UpdateStyleAddsChangesAndRemovesAttributesOnTheSelectedNode()
    {
        const string source = "<Window>\r\n  <StackPanel Width='100'\r\n    Height = \"60\">" +
            "<Button Text='Klik' /></StackPanel>\r\n</Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int panel = Assert.Single(layout.Root.Children).Id;

        string resized = layout.UpdateProperty(panel, VisualWidgetProperty.Width, "230");
        string reset = VisualDesignerLayout.Parse(resized, LayoutPath).UpdateProperty(panel, VisualWidgetProperty.Height, null);
        string colored = VisualDesignerLayout.Parse(reset, LayoutPath).UpdateProperty(panel, VisualWidgetProperty.Background, "#BB22AA");
        VisualDesignNode node = VisualDesignerLayout.Parse(colored, LayoutPath).GetNode(panel);

        Assert.Equal("<Window>\r\n  <StackPanel Width='230' Background=\"#BB22AA\">" +
            "<Button Text='Klik' /></StackPanel>\r\n</Window>", colored);
        Assert.Equal(230, node.Width);
        Assert.Null(node.Height);
        Assert.Equal("#BB22AA", node.Background);
    }

    [Fact]
    public void UpdatePropertyRejectsInvalidStylesAndUnsupportedWidgetProperties()
    {
        const string source = "<Window><StackPanel /><Button Text='Klik' /></Window>";
        VisualDesignerLayout layout = VisualDesignerLayout.Parse(source, LayoutPath);
        int panel = layout.Root.Children[0].Id;
        int button = layout.Root.Children[1].Id;

        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(panel, VisualWidgetProperty.Text, "Panel"));
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(button, VisualWidgetProperty.Placeholder, "Primer"));
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(button, VisualWidgetProperty.Text, null));
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(button, VisualWidgetProperty.Foreground, "red;display:none"));
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(button, VisualWidgetProperty.FontSize, "999"));
        Assert.Throws<VisualMarkupException>(() => layout.UpdateProperty(999, VisualWidgetProperty.Width, "200"));
        Assert.Same(source, layout.UpdateProperty(button, VisualWidgetProperty.Width, null));
    }
}
