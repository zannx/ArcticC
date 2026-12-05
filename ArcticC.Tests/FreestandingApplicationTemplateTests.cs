using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ArcticC.Tests;

public sealed class FreestandingApplicationTemplateTests
{
    [Fact]
    public void CreatesAnEditableApplicationPairAndRegistersItInControlPanel()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        string desktop = project.StartupSourcePath!;
        string entryPath = ProjectWorkspace.SourceFilePath(project.RootPath);
        const string title = "Moja beležka";

        var application = FreestandingApplicationTemplate.Create(project.RootPath, title);

        string appDirectory = Path.Combine(project.RootPath, "ui", "apps", "moja-belezka");
        Assert.Equal(Path.Combine(appDirectory, "moja-belezka.arcticui"), application.LayoutPath);
        Assert.Equal(Path.Combine(appDirectory, "moja-belezka.arcticc"), application.SourcePath);
        VisualMarkup layout = VisualMarkup.Load(application.LayoutPath);
        Assert.Equal(VisualWidgetKind.Form, layout.Root.Kind);
        Assert.Equal(title, layout.Root.Text);
        string handler = Assert.Single(layout.Handlers);
        Assert.Contains(Descendants(layout.Root), node => node.Kind == VisualWidgetKind.Button && node.Handler == handler);
        string source = File.ReadAllText(application.SourcePath);
        FunctionStatement function = Assert.Single(Parser.Parse(Lexer.Tokenize(source, application.SourcePath))
            .OfType<FunctionStatement>(), node => node.Name == handler);
        Assert.Single(function.Parameters);
        string entrySource = File.ReadAllText(entryPath);
        Assert.Contains("import \"../ui/apps/moja-belezka/moja-belezka.arcticc\";", entrySource, StringComparison.Ordinal);
        Assert.Equal(application.SourcePath, VisualEventSource.FreestandingSourcePath(
            application.LayoutPath, entryPath, entrySource, handler));

        string panel = LauncherTarget(desktop, "Nadzorna plošča");
        string applications = LauncherTarget(panel, "Moje aplikacije");
        Assert.Equal(application.LayoutPath, LauncherTarget(applications, title));
        Assert.Contains(application.LayoutPath, FreestandingVisualLayout.GetApplicationLayoutPaths(desktop));
        Assert.Contains(panel, application.UpdatedProjectPaths);
        IReadOnlyList<string> editable = FreestandingApplicationTemplate.GetEditableFiles(project.RootPath);
        Assert.Contains(desktop, editable);
        Assert.Contains(panel, editable);
        Assert.Contains(applications, editable);
        Assert.Contains(panel, editable);
        Assert.Contains(entryPath, editable);
    }

    [Fact]
    public void LockedControlPanelRollsBackTheApplicationPairAndProjectChangesOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        string panel = LauncherTarget(project.StartupSourcePath!, "Nadzorna plošča");
        string entryPath = ProjectWorkspace.SourceFilePath(project.RootPath);
        byte[] entry = File.ReadAllBytes(entryPath);
        byte[] originalPanel = File.ReadAllBytes(panel);
        string[] entries = ProjectEntries(project.RootPath);

        using var lockedPanel = File.Open(panel, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Throws<ProjectManifestException>(() => FreestandingApplicationTemplate.Create(project.RootPath, "Moj števec"));

        Assert.Equal(entries, ProjectEntries(project.RootPath));
        Assert.Equal(entry, File.ReadAllBytes(entryPath));
        Assert.Equal(originalPanel, File.ReadAllBytes(panel));
    }

    [Fact]
    public void DuplicateSlugAndOccupiedAppFolderPreserveProjectEdits()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        var application = FreestandingApplicationTemplate.Create(project.RootPath, "Moja beležka");
        string desktop = project.StartupSourcePath!;
        string panel = LauncherTarget(desktop, "Nadzorna plošča");
        string applications = LauncherTarget(panel, "Moje aplikacije");
        string entryPath = ProjectWorkspace.SourceFilePath(project.RootPath);
        File.AppendAllText(application.SourcePath, "\n° Moja sprememba °\n");
        File.AppendAllText(application.LayoutPath, "\n<!-- Moj obrazec -->\n");
        File.AppendAllText(entryPath, "\n° Moj zagonski vir °\n");
        File.AppendAllText(applications, "\n<!-- Moj meni -->\n");
        string occupied = Path.Combine(project.RootPath, "ui", "apps", "ze-zasedeno", "opomba.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(occupied)!);
        File.WriteAllText(occupied, "Ohrani to datoteko.");
        string[] entries = ProjectEntries(project.RootPath);
        var files = new[] { panel, applications, entryPath, application.LayoutPath, application.SourcePath, occupied }
            .ToDictionary(path => path, File.ReadAllBytes);

        Assert.Throws<ProjectManifestException>(() => FreestandingApplicationTemplate.Create(project.RootPath, "MOJA BELEZKA"));
        Assert.Throws<ProjectManifestException>(() => FreestandingApplicationTemplate.Create(project.RootPath, "Že zasedeno"));

        Assert.Equal(entries, ProjectEntries(project.RootPath));
        foreach (var (path, contents) in files)
            Assert.Equal(contents, File.ReadAllBytes(path));
        Assert.Equal(application.LayoutPath, LauncherTarget(applications, "Moja beležka"));
    }

    [Fact]
    public void AddsApplicationMenuToLegacyDesktopWithoutControlPanel()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("arcticc.json", """{"target":"freestanding","dependencies":{}}""");
        string entryPath = scratch.Write("main.arcticc", "izpisi(42);\n");
        string desktop = scratch.Write("desktop.arcticui", """
            <Window Role="Desktop" Title="Namizje">
                <StackPanel Role="Taskbar"><Button Role="Start" Text="Start" /></StackPanel>
                <StackPanel Role="StartMenu"><Button Text="Orodje" Open="orodje.arcticui" /></StackPanel>
            </Window>
            """);
        string tool = scratch.Write("orodje.arcticui", """<Form Title="Orodje"><TextBlock Text="Orodje" /></Form>""");
        const string title = "Ura & števec";

        var application = FreestandingApplicationTemplate.Create(scratch.Path, title);

        string menu = LauncherTarget(desktop, "Moje aplikacije");
        Assert.Equal(application.LayoutPath, LauncherTarget(menu, title));
        Assert.Equal(title, VisualMarkup.Load(application.LayoutPath).Root.Text);
        Assert.Equal(tool, LauncherTarget(desktop, "Orodje"));
        Assert.StartsWith("izpisi(42);\n", File.ReadAllText(entryPath), StringComparison.Ordinal);
        Assert.Contains(desktop, application.UpdatedProjectPaths);
        Assert.Contains(desktop, FreestandingApplicationTemplate.GetEditableFiles(scratch.Path));
    }

    [Fact]
    public void AddsAnotherLauncherPageAndPreservesTheEntryFileEncoding()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        string entryPath = ProjectWorkspace.SourceFilePath(project.RootPath);
        string entrySource = File.ReadAllText(entryPath);
        File.WriteAllText(entryPath, entrySource, Encoding.Unicode);
        for (int index = 1; index <= 10; index++)
            FreestandingApplicationTemplate.Create(project.RootPath, $"Orodje {index}");
        var application = FreestandingApplicationTemplate.Create(project.RootPath, "Enajsto orodje");

        string panel = LauncherTarget(project.StartupSourcePath!, "Nadzorna plošča");
        string firstPage = LauncherTarget(panel, "Moje aplikacije");
        string nextPage = LauncherTarget(firstPage, "Naslednja stran");
        Assert.Equal(application.LayoutPath, LauncherTarget(nextPage, "Enajsto orodje"));
        Assert.Contains(application.LayoutPath, FreestandingVisualLayout.GetApplicationLayoutPaths(project.StartupSourcePath!));
        Assert.True(File.ReadAllBytes(entryPath).AsSpan().StartsWith(Encoding.Unicode.Preamble));
        Assert.StartsWith(entrySource, File.ReadAllText(entryPath), StringComparison.Ordinal);
    }

    [WithBootCompiler]
    public void TwoGeneratedApplicationBackendsCanLinkIntoTheSameBootImage()
    {
        using var scratch = new ScratchDirectory();
        ProjectWorkspace project = ProjectWorkspace.Create(scratch.Path, "Moj OS", ProjectTemplate.FreestandingSystem);
        var first = FreestandingApplicationTemplate.Create(project.RootPath, "Moja beležka");
        File.AppendAllText(first.SourcePath, "\n° Moja sprememba °\n");
        byte[] editedSource = File.ReadAllBytes(first.SourcePath);
        var second = FreestandingApplicationTemplate.Create(project.RootPath, "Drugo orodje");
        string image = Path.Combine(scratch.Path, "arctic-os.bin");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        using var error = new StringWriter();

        int exitCode = Program.Run(["image", project.RootPath, "-o", image, "--gcc", gcc],
            TextReader.Null, TextWriter.Null, error);

        Assert.True(exitCode == 0, error.ToString());
        Assert.Equal(0x1BADB002u, ReadUInt32LittleEndian(File.ReadAllBytes(image)));
        Assert.Equal(editedSource, File.ReadAllBytes(first.SourcePath));
        string panel = LauncherTarget(project.StartupSourcePath!, "Nadzorna plošča");
        string menu = LauncherTarget(panel, "Moje aplikacije");
        Assert.Equal(first.LayoutPath, LauncherTarget(menu, "Moja beležka"));
        Assert.Equal(second.LayoutPath, LauncherTarget(menu, "Drugo orodje"));
    }

    private static string LauncherTarget(string parent, string title)
    {
        VisualDesignNode root = VisualMarkup.Load(parent).Root;
        IEnumerable<VisualDesignNode> launchers = Descendants(root);
        if (root.Role == VisualWidgetRole.Desktop)
            launchers = launchers.Where(node => node.IsStartMenuLauncher);
        VisualDesignNode launcher = Assert.Single(launchers,
            node => node.Text == title && node.OpenLayout is not null);
        Assert.True(VisualMarkup.TryResolveApplicationLayoutPath(Path.GetDirectoryName(parent)!, launcher.OpenLayout!, out string? target));
        return Assert.IsType<string>(target);
    }

    private static IEnumerable<VisualDesignNode> Descendants(VisualDesignNode root) =>
        root.Children.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static string[] ProjectEntries(string projectRoot) =>
        Directory.GetFileSystemEntries(projectRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();

    private sealed class ScratchDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-application-template-tests-");

        internal string Path => root.FullName;

        internal string Write(string name, string content)
        {
            string path = System.IO.Path.Combine(Path, name);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => root.Delete(recursive: true);
    }

    private sealed class WithBootCompilerAttribute : FactAttribute
    {
        public WithBootCompilerAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")))
                Skip = "Set ARCTICC_TEST_GCC to a trusted GCC executable to run this test.";
        }
    }
}
