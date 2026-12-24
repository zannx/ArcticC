using System.Xml.Linq;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class ProjectWorkspaceTests
{
    [Fact]
    public void SystemTemplateCreatesEditableBootDesktopAndBackendFiles()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace created = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        string ui = Path.Combine(created.RootPath, "ui");
        string apps = Path.Combine(ui, "apps");
        string src = Path.Combine(created.RootPath, "src");
        string desktop = Path.Combine(ui, ProjectWorkspace.DesktopLayoutFileName);
        string entryPath = Path.Combine(src, "main.arcticc");
        string entrySource = File.ReadAllText(entryPath);

        Assert.True(created.IsFreestanding);
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", File.ReadAllText(Path.Combine(created.RootPath, "LICENSE")), StringComparison.Ordinal);
        Assert.Contains("GPL-2.0-only", File.ReadAllText(Path.Combine(created.RootPath, "LICENSING.md")), StringComparison.Ordinal);
        Assert.True(ProjectWorkspace.Open(created.ManifestPath).IsFreestanding);
        Assert.Equal(desktop, created.StartupSourcePath);
        Assert.Equal(desktop, ProjectWorkspace.Open(created.RootPath).StartupSourcePath);
        VisualDesignNode desktopRoot = VisualMarkup.Load(desktop).Root;
        Assert.Equal(VisualWidgetRole.Desktop, desktopRoot.Role);
        VisualDesignNode taskbar = Assert.Single(desktopRoot.Children, node => node.Role == VisualWidgetRole.Taskbar);
        const string controlPanel = "nadzorna-plosca.arcticui";
        const string browser = "apps/brskalnik/brskalnik.arcticui";
        const string wifi = "apps/wifi/wifi.arcticui";
        // The network-enabled template imports its Wi-Fi backend in main.arcticc.
        // Select the package contract before inspecting the generated launchers.
        bool networkTemplate = entrySource.Contains("import \"../ui/apps/wifi/wifi.arcticc\";", StringComparison.Ordinal);
        Assert.Equal(networkTemplate, File.Exists(Path.Combine(ui, browser)));
        Assert.Equal(networkTemplate, File.Exists(Path.Combine(ui, wifi)));
        string[] baseApps = ["apps/datoteke/datoteke.arcticui", "apps/belezka/belezka.arcticui", "layout.arcticui", controlPanel];
        string[] expectedPins = networkTemplate ? [.. baseApps, browser, wifi] : baseApps;
        VisualDesignNode[] pinned = taskbar.Children.Where(node => node.IsTaskbarLauncher).ToArray();
        Assert.Equal(expectedPins, pinned.Select(node => node.OpenLayout));
        Assert.True(desktopRoot.ShowShortcuts);
        Assert.Equal(6, desktopRoot.WallpaperLayers.Count);
        foreach (VisualWallpaperLayer layer in desktopRoot.WallpaperLayers)
            Assert.True(VisualMarkup.TryResolveWallpaperImagePath(ui, layer.Image, out _));
        var animation = Assert.IsType<VisualWallpaperAnimation>(desktopRoot.WallpaperAnimation);
        Assert.Equal(300, animation.IntervalSeconds);
        Assert.True(VisualMarkup.TryResolveWallpaperImagePath(ui, animation.Image, out string? sprite));
        Assert.Contains(sprite, FreestandingVisualLayout.GetDesktopWallpaperImagePaths(desktop));
        VisualDesignNode start = Assert.Single(desktopRoot.Children, node => node.Role == VisualWidgetRole.StartMenu);
        string[] expectedStart = networkTemplate ? [controlPanel, browser] : [controlPanel];
        Assert.Equal(expectedStart, start.Children.Select(node => node.OpenLayout));
        foreach (VisualDesignNode launcher in pinned.Concat(start.Children))
        {
            Assert.True(VisualMarkup.TryResolveButtonImagePath(ui, Assert.IsType<string>(launcher.ButtonImage), out _));
            Assert.True(VisualMarkup.TryResolveApplicationLayoutPath(ui, launcher.OpenLayout!, out string? application));
            Assert.Equal(VisualWidgetKind.Form, VisualMarkup.Load(application).Root.Kind);
        }
        if (networkTemplate)
        {
            string wifiLayout = Path.GetFullPath(wifi, ui);
            Assert.Contains("WifiPovezi", VisualMarkup.Load(wifiLayout).Handlers);
            Assert.Equal(Path.ChangeExtension(wifiLayout, ".arcticc"),
                VisualEventSource.FreestandingSourcePath(wifiLayout, entryPath, entrySource, "WifiPovezi"));
            Assert.Single(XDocument.Load(Path.Combine(ui, browser)).Descendants("BrowserPage"));
            Assert.Single(XDocument.Load(wifiLayout).Descendants("WifiNetworks"));
        }
        string panel = Path.Combine(ui, controlPanel);
        VisualDesignNode panelRoot = VisualMarkup.Load(panel).Root;
        Assert.Equal(VisualWidgetKind.Form, panelRoot.Kind);
        VisualDesignNode[] launchers = FindLaunchers(panelRoot).ToArray();
        Assert.Equal(17, launchers.Length);
        Assert.Equal(launchers.Length, launchers.Select(item => item.OpenLayout).Distinct().Count());
        var launcherImages = new HashSet<string>(StringComparer.Ordinal);
        foreach (VisualDesignNode launcher in launchers)
        {
            string image = Assert.IsType<string>(launcher.ButtonImage);
            Assert.True(launcher.ShowButtonImageCaption);
            Assert.True(launcherImages.Add(image));
            Assert.True(VisualMarkup.TryResolveButtonImagePath(ui, image, out _));
            Assert.True(VisualMarkup.TryResolveApplicationLayoutPath(ui, launcher.OpenLayout!, out string? application));
            Assert.Equal(VisualWidgetKind.Form, VisualMarkup.Load(application).Root.Kind);
        }
        Assert.Equal("SistemPripravljen", VisualMarkup.Load(Path.Combine(ui, "boot.arcticui")).Root.OnReady);
        VisualMarkup terminal = VisualMarkup.Load(Path.Combine(ui, "layout.arcticui"));
        Assert.True(terminal.Root.Terminal);
        Assert.Empty(terminal.Handlers);
        string processLayout = Path.Combine(apps, "stevec-okno", "stevec-okno.arcticui");
        string processSource = Path.ChangeExtension(processLayout, ".arcticc");
        VisualDesignNode processWindow = VisualMarkup.Load(processLayout).Root;
        Assert.Equal(VisualWidgetKind.Form, processWindow.Kind);
        Assert.True(processWindow.ProcessWindow);
        Assert.Equal(processLayout, ProcessWindowLayout.SidecarPath(processSource));
        Assert.Equal(processSource, ProjectWorkspace.FindProcessSourcePath(processLayout));
        Assert.Contains("ZazeniMeritev", VisualMarkup.Load(Path.Combine(apps, "diagnostika", "diagnostika.arcticui")).Handlers);
        string notesLayout = Path.Combine(apps, "belezka", "belezka.arcticui");
        VisualMarkup notes = VisualMarkup.Load(notesLayout);
        Assert.Equal(VisualWidgetKind.Form, notes.Root.Kind);
        Assert.True(notes.HasDocumentTabs);
        Assert.Contains("ShraniBelezko", notes.Handlers);
        string notesCode = Path.ChangeExtension(notesLayout, ".arcticc");
        Assert.Equal(notesCode, VisualEventSource.FreestandingSourcePath(notesLayout, entryPath, entrySource, "ShraniBelezko"));
        Assert.Contains("func ShraniBelezko(", File.ReadAllText(notesCode), StringComparison.Ordinal);
        foreach (VisualDesignNode button in notes.Root.Children.SelectMany(FindImageButtons))
            Assert.True(VisualMarkup.TryResolveButtonImagePath(Path.GetDirectoryName(notesLayout)!, button.ButtonImage!, out _));
        string filesDirectory = Path.Combine(apps, "datoteke");
        string filesLayout = Path.Combine(filesDirectory, "datoteke.arcticui");
        VisualDesignNode files = VisualMarkup.Load(filesLayout).Root;
        Assert.Equal(VisualWidgetKind.Form, files.Kind);
        const string fileTools = "upravljanje-datotek.arcticui";
        if (networkTemplate)
        {
            VisualDesignNode constraints = Assert.Single(files.Children, node => node.Kind == VisualWidgetKind.ConstraintLayout);
            Assert.Single(constraints.Children, node => node.Kind == VisualWidgetKind.FileExplorer);
            XElement explorer = Assert.Single(XDocument.Load(filesLayout).Descendants("FileExplorer"));
            Assert.True((bool?)explorer.Attribute("Responsive"));
            Assert.Single(explorer.Elements("ExplorerTree"));
            Assert.Single(explorer.Elements("ExplorerList"));
            Assert.Single(explorer.Elements("ExplorerButton"), button => (string?)button.Attribute("Action") == "Cut");
            Assert.Single(explorer.Elements("ExplorerButton"), button => (string?)button.Attribute("Action") == "Paste");
        }
        else
        {
            Assert.Single(files.Children, node => node.Kind == VisualWidgetKind.FileExplorer);
            Assert.Equal(fileTools, Assert.Single(files.Children, node => node.Kind == VisualWidgetKind.Button).OpenLayout);
        }
        string toolsLayout = Path.Combine(filesDirectory, fileTools);
        Assert.Contains("PremakniDatoteko", VisualMarkup.Load(toolsLayout).Handlers);
        Assert.Equal(Path.ChangeExtension(toolsLayout, ".arcticc"),
            VisualEventSource.FreestandingSourcePath(toolsLayout, entryPath, entrySource, "PremakniDatoteko"));
        string disk = Path.Combine(created.RootPath, "system.img");
        ProjectManifest manifest = ProjectManifest.Load(created.ManifestPath);
        Assert.Equal(disk, manifest.StorageImagePath);
        Assert.Equal(Path.Combine(src, "pozdrav.arcticc"), manifest.Applications["pozdrav"]);
        Assert.Equal(Path.Combine(src, "stevec.arcticc"), manifest.Applications["stevec"]);
        Assert.False(File.Exists(disk));
        Assert.Contains("import \"./sistem.arcticc\" as sistem;", entrySource, StringComparison.Ordinal);
        Assert.Contains("export func zabeleziZagon()",
            File.ReadAllText(Path.Combine(src, "sistem.arcticc")), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(created.RootPath, "*.arcticc"));
        Assert.Empty(Directory.GetFiles(created.RootPath, "*.arcticui"));
        Assert.Single(Directory.GetFileSystemEntries(scratch.Path));

        static IEnumerable<VisualDesignNode> FindLaunchers(VisualDesignNode node) => node.OpenLayout is not null
            ? [node] : node.Children.SelectMany(FindLaunchers);

        static IEnumerable<VisualDesignNode> FindImageButtons(VisualDesignNode node) => node.ButtonImage is not null
            ? [node] : node.Children.SelectMany(FindImageButtons);
    }

    [Fact]
    public void SystemTemplateWallpaperPreservesTheOriginalPhotoAtFullAndNativeResolution()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        string ui = Path.Combine(project.RootPath, "ui");
        string desktop = Path.Combine(ui, ProjectWorkspace.DesktopLayoutFileName);
        string photo = Path.Combine(ui, "antarktika.png");
        VisualDesignNode root = VisualMarkup.Load(desktop).Root;

        BootPng original = BootPng.Load(photo);
        BootPng composition = Assert.IsType<BootPng>(FreestandingVisualLayout.LoadDesktopWallpaperPreview(desktop, root));
        Assert.Equal((original.Width, original.Height), (composition.Width, composition.Height));
        Assert.True(original.Pixels.AsSpan().SequenceEqual(composition.Pixels));

        var legacy = FreestandingVisualLayout.DesktopWallpaper.Load(photo, 0x0F2433);
        string main = Path.Combine(ui, ProjectWorkspace.LayoutFileName);
        var layered = Assert.IsType<FreestandingVisualLayout.DesktopWallpaper>(FreestandingVisualLayout.LoadDesktop(desktop, main).WallpaperImage);
        Assert.Equal((legacy.Width, legacy.Height, legacy.Stretch), (layered.Width, layered.Height, layered.Stretch));
        Assert.True(legacy.Pixels.AsSpan().SequenceEqual(layered.Pixels));
    }

    [Fact]
    public void VisualTemplateCreatesLayoutAndEventSource()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Vizualni projekt", ProjectTemplate.VisualApplication);
        string layout = Path.Combine(project.RootPath, ProjectWorkspace.LayoutFileName);

        Assert.Equal(layout, project.StartupSourcePath);
        Assert.Equal(layout, ProjectWorkspace.Open(project.ManifestPath).StartupSourcePath);
        Assert.Contains("SayHello", VisualMarkup.Load(layout).Handlers);
        Assert.Contains("func SayHello(input)", File.ReadAllText(Path.Combine(project.RootPath, ProjectWorkspace.MainFileName)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void CreatedConsoleProjectReopensFromFolderOrManifestAndItsStarterRuns()
    {
        using var scratch = new ScratchDirectory();
        string destination = Path.Combine(scratch.Path, "Moj projekt Ž");
        ProjectWorkspace created = ProjectWorkspace.Create(scratch.Path, "Moj projekt Ž", ProjectTemplate.ConsoleApplication);

        Assert.Equal("Moj projekt Ž", created.Name);
        Assert.Equal(destination, created.RootPath);
        Assert.Equal(Path.Combine(destination, "main.arcticc"), created.StartupSourcePath);
        Assert.Equal(created.RootPath, ProjectWorkspace.Open(created.ManifestPath).RootPath);
        Assert.Equal(created.StartupSourcePath, ProjectWorkspace.Open(destination).StartupSourcePath);
        Assert.Empty(ProjectManifest.Load(created.ManifestPath).Dependencies);
        Assert.Single(Directory.GetFileSystemEntries(scratch.Path));

        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["run", created.StartupSourcePath!], TextReader.Null, output, error));
        Assert.Equal("Živjo iz ArcticC!\n", output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void CreatedEmptyProjectContainsOnlyItsManifestAndReopensWithoutAnEntry()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace created = ProjectWorkspace.Create(scratch.Path, "Prazen projekt", ProjectTemplate.Empty);

        Assert.Equal(created.ManifestPath, Assert.Single(Directory.GetFileSystemEntries(created.RootPath)));
        Assert.Empty(ProjectManifest.Load(created.ManifestPath).Dependencies);
        Assert.Null(created.StartupSourcePath);
        Assert.Null(ProjectWorkspace.Open(created.ManifestPath).StartupSourcePath);
        Assert.Null(ProjectWorkspace.Open(created.RootPath).StartupSourcePath);
        Assert.Single(Directory.GetFileSystemEntries(scratch.Path));
    }

    [Fact]
    public void OpeningChoosesRootMainBeforeNestedMainAndAllowsProjectsWithoutAnEntry()
    {
        using var scratch = new ScratchDirectory();
        string manifest = Path.Combine(scratch.Path, ProjectManifest.ManifestFileName);
        File.WriteAllText(manifest, "{}");
        Assert.Null(ProjectWorkspace.Open(manifest).StartupSourcePath);

        string source = Directory.CreateDirectory(Path.Combine(scratch.Path, "src")).FullName;
        string nested = Path.Combine(source, "main.arcticc");
        File.WriteAllText(nested, "");
        Assert.Equal(nested, ProjectWorkspace.Open(manifest).StartupSourcePath);

        string main = Path.Combine(scratch.Path, "main.arcticc");
        File.WriteAllText(main, "");
        Assert.Equal(main, ProjectWorkspace.Open(manifest).StartupSourcePath);
    }

    [Fact]
    public void CreatingOverAnExistingProjectLeavesItsFilesIntact()
    {
        using var scratch = new ScratchDirectory();
        string destination = Directory.CreateDirectory(Path.Combine(scratch.Path, "Obstoječi")).FullName;
        string source = Path.Combine(destination, "main.arcticc");
        File.WriteAllText(source, "ohrani");

        Assert.Throws<ProjectManifestException>(() =>
            ProjectWorkspace.Create(scratch.Path, "Obstoječi", ProjectTemplate.ConsoleApplication));
        Assert.Equal("ohrani", File.ReadAllText(source));
        Assert.Single(Directory.GetFileSystemEntries(destination));
        Assert.Single(Directory.GetFileSystemEntries(scratch.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("one/two")]
    [InlineData("one\\two")]
    [InlineData("projekt.")]
    [InlineData("projekt ")]
    [InlineData("LPT¹.txt")]
    [InlineData("NUL")]
    public void UnsafeWindowsProjectNamesDoNotCreateFiles(string name)
    {
        using var scratch = new ScratchDirectory();
        Assert.Throws<ProjectManifestException>(() => ProjectWorkspace.Create(scratch.Path, name, ProjectTemplate.Empty));
        Assert.Empty(Directory.GetFileSystemEntries(scratch.Path));
    }

    [Fact]
    public void OpeningAMalformedManifestFailsBeforeSelectingAnEntry()
    {
        using var scratch = new ScratchDirectory();
        string manifest = Path.Combine(scratch.Path, ProjectManifest.ManifestFileName);
        File.WriteAllText(manifest, "{");

        ProjectManifestException failure = Assert.Throws<ProjectManifestException>(
            () => ProjectWorkspace.Open(scratch.Path));
        Assert.Equal(manifest, failure.FilePath);
    }

    [Theory]
    [InlineData("pomoč", "pomoč.arcticc")]
    [InlineData("helper.test", "helper.test.arcticc")]
    [InlineData("helper.ARCTICC", "helper.ARCTICC")]
    public void ExplorerCreatesEmptySourcesInTheChosenFolder(string name, string fileName)
    {
        using var scratch = new ScratchDirectory();
        string folder = ProjectEntries.CreateFolder(scratch.Path, "Moja koda");
        Assert.Equal(Path.Combine(scratch.Path, "Moja koda"), folder);

        string file = ProjectEntries.CreateSourceFile(folder, name);
        Assert.Equal(Path.Combine(folder, fileName), file);
        Assert.Equal(string.Empty, File.ReadAllText(file));
        Assert.Equal(file, Assert.Single(Directory.GetFileSystemEntries(folder)));
        Assert.Equal(folder, Assert.Single(Directory.GetFileSystemEntries(scratch.Path)));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../other")]
    [InlineData("inner\\other")]
    [InlineData("C:other")]
    [InlineData("NUL.txt")]
    [InlineData("COM¹")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    [InlineData("  ")]
    public void ExplorerRejectsInvalidChildNames(string name)
    {
        using var scratch = new ScratchDirectory();
        Assert.Throws<ArgumentException>(() => ProjectEntries.CreateSourceFile(scratch.Path, name));
        Assert.Throws<ArgumentException>(() => ProjectEntries.CreateFolder(scratch.Path, name));
        Assert.Empty(Directory.GetFileSystemEntries(scratch.Path));
    }

    [Fact]
    public void ExplorerLeavesExistingEntriesIntactAndRequiresAParentFolder()
    {
        using var scratch = new ScratchDirectory();
        string file = Path.Combine(scratch.Path, "helper.arcticc");
        File.WriteAllText(file, "obstoječa koda");
        string folder = Directory.CreateDirectory(Path.Combine(scratch.Path, "modules.arcticc")).FullName;

        Assert.Throws<IOException>(() => ProjectEntries.CreateSourceFile(scratch.Path, "helper"));
        Assert.Throws<IOException>(() => ProjectEntries.CreateFolder(scratch.Path, "helper.arcticc"));
        Assert.Throws<IOException>(() => ProjectEntries.CreateSourceFile(scratch.Path, "modules"));
        Assert.Throws<IOException>(() => ProjectEntries.CreateFolder(scratch.Path, "modules.arcticc"));
        Assert.Throws<ArgumentException>(() => ProjectEntries.CreateSourceFile(scratch.Path, ".arcticc"));
        string missing = Path.Combine(scratch.Path, "missing");
        Assert.Throws<DirectoryNotFoundException>(() => ProjectEntries.CreateFolder(missing, "inner"));
        Assert.Throws<DirectoryNotFoundException>(() => ProjectEntries.CreateSourceFile(missing, "helper"));

        Assert.Equal("obstoječa koda", File.ReadAllText(file));
        Assert.Empty(Directory.GetFileSystemEntries(folder));
        Assert.Equal(2, Directory.GetFileSystemEntries(scratch.Path).Length);
    }

    [Fact]
    public void ExplorerRenamesSourceAndFolderWithoutChangingContents()
    {
        using var scratch = new ScratchDirectory();
        string oldFolder = ProjectEntries.CreateFolder(scratch.Path, "src");
        string oldFile = ProjectEntries.CreateSourceFile(oldFolder, "main");
        File.WriteAllText(oldFile, "izpisi(42);");

        string file = ProjectEntries.Rename(oldFile, "new.test", isFolder: false);
        Assert.Equal(Path.Combine(oldFolder, "new.test.arcticc"), file);
        Assert.False(File.Exists(oldFile));
        Assert.Equal(file, ProjectEntries.Rename(file, "new.test", isFolder: false));

        string folder = ProjectEntries.Rename(oldFolder, "source", isFolder: true);
        Assert.Equal(Path.Combine(scratch.Path, "source"), folder);
        Assert.False(Directory.Exists(oldFolder));
        Assert.Equal("izpisi(42);", File.ReadAllText(Path.Combine(folder, "new.test.arcticc")));
    }

    [Fact]
    public void ExplorerRenamesOnlyCaseOnDisk()
    {
        using var scratch = new ScratchDirectory();
        string folder = ProjectEntries.CreateFolder(scratch.Path, "src");
        string source = ProjectEntries.CreateSourceFile(folder, "main");

        string renamedSource = ProjectEntries.Rename(source, "Main.ARCTICC", isFolder: false);
        Assert.Equal(Path.Combine(folder, "Main.ARCTICC"), renamedSource);
        Assert.Equal(renamedSource, Assert.Single(Directory.GetFiles(folder)));

        string renamedFolder = ProjectEntries.Rename(folder, "Src", isFolder: true);
        Assert.Equal(Path.Combine(scratch.Path, "Src"), renamedFolder);
        Assert.Equal(renamedFolder, Assert.Single(Directory.GetDirectories(scratch.Path)));
    }

    [Fact]
    public void ExplorerRenameRejectsInvalidNamesAndExistingTargets()
    {
        using var scratch = new ScratchDirectory();
        string source = ProjectEntries.CreateSourceFile(scratch.Path, "main");
        string existingFile = ProjectEntries.CreateSourceFile(scratch.Path, "helper");
        string existingFolder = ProjectEntries.CreateFolder(scratch.Path, "folder.arcticc");
        File.WriteAllText(source, "original");
        File.WriteAllText(existingFile, "other");

        Assert.Throws<ArgumentException>(() => ProjectEntries.Rename(source, "../moved", isFolder: false));
        Assert.Throws<ArgumentException>(() => ProjectEntries.Rename(existingFolder, "NUL", isFolder: true));
        Assert.Throws<IOException>(() => ProjectEntries.Rename(source, "folder", isFolder: false));
        Assert.Throws<IOException>(() => ProjectEntries.Rename(source, "helper", isFolder: false));
        Assert.Throws<IOException>(() => ProjectEntries.Rename(existingFolder, "helper.arcticc", isFolder: true));
        Assert.Throws<IOException>(() => ProjectEntries.Rename(existingFolder, "new", isFolder: false));
        Assert.ThrowsAny<IOException>(() =>
            ProjectEntries.Rename(Path.Combine(scratch.Path, "missing.arcticc"), "missing", isFolder: false));

        Assert.Equal("original", File.ReadAllText(source));
        Assert.Equal("other", File.ReadAllText(existingFile));
        Assert.Empty(Directory.GetFileSystemEntries(existingFolder));
        Assert.Equal(3, Directory.GetFileSystemEntries(scratch.Path).Length);
    }

    [Fact]
    public void ExplorerPathMatchingIncludesDescendantsAndExcludesSimilarSiblingNames()
    {
        using var scratch = new ScratchDirectory();
        string folder = Path.Combine(scratch.Path, "src");
        string source = Path.Combine(folder, "main.arcticc");

        Assert.True(ProjectEntries.ContainsPath(folder, folder, isFolder: true));
        Assert.True(ProjectEntries.ContainsPath(folder, source, isFolder: true));
        Assert.False(ProjectEntries.ContainsPath(folder, scratch.Path, isFolder: true));
        Assert.False(ProjectEntries.ContainsPath(folder, Path.Combine(scratch.Path, "src-copy", "main.arcticc"), isFolder: true));
        Assert.True(ProjectEntries.ContainsPath(source, source, isFolder: false));
        Assert.False(ProjectEntries.ContainsPath(source, source + ".backup", isFolder: false));
    }

    [Fact]
    public void ExplorerMakesUniqueCopiesInTheSourceFolderAndLeavesSameFolderCutsInPlace()
    {
        using var scratch = new ScratchDirectory();
        string file = ProjectEntries.CreateSourceFile(scratch.Path, "helper.test");
        File.WriteAllText(file, "original");

        string first = ProjectEntries.Transfer(file, scratch.Path, isFolder: false, move: false);
        string second = ProjectEntries.Transfer(file, scratch.Path, isFolder: false, move: false);
        Assert.Equal(Path.Combine(scratch.Path, "helper.test - kopija.arcticc"), first);
        Assert.Equal(Path.Combine(scratch.Path, "helper.test - kopija (2).arcticc"), second);
        Assert.Equal("original", File.ReadAllText(file));
        Assert.Equal("original", File.ReadAllText(first));
        Assert.Equal("original", File.ReadAllText(second));

        string folder = ProjectEntries.CreateFolder(scratch.Path, "with.dot");
        string copy = ProjectEntries.Transfer(folder, scratch.Path, isFolder: true, move: false);
        Assert.Equal(Path.Combine(scratch.Path, "with.dot - kopija"), copy);
        Assert.Equal(file, ProjectEntries.Transfer(file, scratch.Path, isFolder: false, move: true));
        Assert.Equal(folder, ProjectEntries.Transfer(folder, scratch.Path, isFolder: true, move: true));
        Assert.Equal(5, Directory.GetFileSystemEntries(scratch.Path).Length);
    }

    [Fact]
    public void ExplorerCopiesTheEntireTreeAndMovesBothFoldersAndFiles()
    {
        using var scratch = new ScratchDirectory();
        string source = ProjectEntries.CreateFolder(scratch.Path, "source");
        string inner = ProjectEntries.CreateFolder(source, "podmapa");
        string first = ProjectEntries.CreateFolder(scratch.Path, "first");
        string second = ProjectEntries.CreateFolder(scratch.Path, "second");
        ProjectEntries.CreateFolder(inner, "empty");
        File.WriteAllText(Path.Combine(inner, "data.txt"), "not ArcticC code");
        File.WriteAllText(Path.Combine(source, "helper.arcticc"), "izpisi(42);");

        string copy = ProjectEntries.Transfer(source, first, isFolder: true, move: false);
        Assert.Equal(Path.Combine(first, "source"), copy);
        Assert.True(Directory.Exists(source));
        Assert.True(Directory.Exists(Path.Combine(copy, "podmapa", "empty")));
        Assert.Equal("not ArcticC code", File.ReadAllText(Path.Combine(copy, "podmapa", "data.txt")));

        string movedFolder = ProjectEntries.Transfer(source, second, isFolder: true, move: true);
        Assert.Equal(Path.Combine(second, "source"), movedFolder);
        Assert.False(Directory.Exists(source));
        string file = Path.Combine(movedFolder, "helper.arcticc");
        string movedFile = ProjectEntries.Transfer(file, first, isFolder: false, move: true);
        Assert.Equal(Path.Combine(first, "helper.arcticc"), movedFile);
        Assert.False(File.Exists(file));
        Assert.Equal("izpisi(42);", File.ReadAllText(movedFile));
        Assert.Equal("izpisi(42);", File.ReadAllText(Path.Combine(copy, "helper.arcticc")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplorerTransferRejectsCollisionsAndDescendantDestinations(bool move)
    {
        using var scratch = new ScratchDirectory();
        string source = ProjectEntries.CreateFolder(scratch.Path, "source");
        string inner = ProjectEntries.CreateFolder(source, "inner");
        string target = ProjectEntries.CreateFolder(scratch.Path, "target");
        string collidingFolder = ProjectEntries.CreateFolder(target, "source");
        string file = ProjectEntries.CreateSourceFile(source, "main");
        string collidingFile = ProjectEntries.CreateSourceFile(target, "main");
        File.WriteAllText(file, "source");
        File.WriteAllText(collidingFile, "target");

        Assert.Throws<IOException>(() => ProjectEntries.Transfer(source, source, isFolder: true, move));
        Assert.Throws<IOException>(() => ProjectEntries.Transfer(source, inner, isFolder: true, move));
        Assert.Throws<IOException>(() => ProjectEntries.Transfer(source, target, isFolder: true, move));
        Assert.Throws<IOException>(() => ProjectEntries.Transfer(file, target, isFolder: false, move));
        Assert.Equal("source", File.ReadAllText(file));
        Assert.Equal("target", File.ReadAllText(collidingFile));
        Assert.Empty(Directory.GetFileSystemEntries(inner));
        Assert.Empty(Directory.GetFileSystemEntries(collidingFolder));
        Assert.Equal(2, Directory.GetFileSystemEntries(target).Length);
    }

    [Fact]
    public void ExplorerDiscardsUnpublishedCopiesContainingSymbolicLinks()
    {
        if (OperatingSystem.IsWindows())
            return; // Windows hosts may require additional privileges to create the test link.

        using var scratch = new ScratchDirectory();
        string source = ProjectEntries.CreateFolder(scratch.Path, "source");
        string nested = ProjectEntries.CreateFolder(source, "nested");
        string target = ProjectEntries.CreateFolder(scratch.Path, "target");
        string data = Path.Combine(scratch.Path, "data.txt");
        string link = Path.Combine(nested, "data.txt");
        File.WriteAllText(data, "linked outside the source");
        File.WriteAllText(Path.Combine(source, "data.txt"), "ordinary file");
        File.CreateSymbolicLink(link, data);

        Assert.Throws<IOException>(() => ProjectEntries.Transfer(source, target, isFolder: true, move: false));
        Assert.Throws<IOException>(() => ProjectEntries.Transfer(source, target, isFolder: true, move: true));
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal(data, File.ResolveLinkTarget(link, returnFinalTarget: false)?.FullName);
        Assert.Equal("linked outside the source", File.ReadAllText(data));
    }

    private sealed class ScratchDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-workspace-test-");

        internal string Path => directory.FullName;

        public void Dispose() => directory.Delete(recursive: true);
    }
}
