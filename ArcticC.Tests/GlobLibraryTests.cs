using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class GlobLibraryTests
{
    [Theory]
    [InlineData("**/*.arcticc", "main.arcticc", true)]
    [InlineData("**/*.arcticc", "src/ui/main.arcticc", true)]
    [InlineData("src/*.arcticc", "src/ui/main.arcticc", false)]
    [InlineData("**/src/**/app?.arcticc", "src/ui/app🌍.arcticc", true)]
    [InlineData("src\\**\\*.arcticui", "src/ui/main.arcticui", true)]
    [InlineData("**/img?.png", "imgč🌍.png", false)]
    [InlineData("*.ARCTICC", "main.arcticc", false)]
    public void MatchesWildcardsWithinSegmentsAndAcrossDirectories(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, ProjectGlob.Parse(pattern, ignoreCase: false).IsMatch(path));
    }

    [Fact]
    public void DescendantChecksAllowOnlyDirectoriesThatCanContainMatches()
    {
        ProjectGlob glob = ProjectGlob.Parse("src/**/*.ARCTICC", ignoreCase: true);

        Assert.True(glob.CanMatchDescendant("src"));
        Assert.True(glob.CanMatchDescendant("src/ui"));
        Assert.False(glob.CanMatchDescendant("tests"));
        Assert.False(ProjectGlob.Parse("*.arcticc", ignoreCase: true).CanMatchDescendant("ui"));
        Assert.True(glob.IsMatch("src/ui/main.arcticc"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../*.arcticc")]
    [InlineData("src/./file")]
    [InlineData("src/**.arcticc")]
    [InlineData("src//*.arcticc")]
    [InlineData("/src/*.arcticc")]
    [InlineData("C:\\src\\*.arcticc")]
    public void RejectsPatternsOutsideTheRelativeGlobSyntax(string pattern)
    {
        Assert.Throws<ArgumentException>(() => ProjectGlob.Parse(pattern, ignoreCase: false));
    }

    [Fact]
    public void FileGlobReturnsSortedProjectRelativeFiles()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-glob-");
        try
        {
            string sourceDirectory = Directory.CreateDirectory(Path.Combine(directory.FullName, "src", "ui")).FullName;
            string buildDirectory = Directory.CreateDirectory(Path.Combine(directory.FullName, "build")).FullName;
            File.WriteAllText(Path.Combine(directory.FullName, "main.arcticc"), "");
            File.WriteAllText(Path.Combine(sourceDirectory, "č.arcticc"), "");
            File.WriteAllText(Path.Combine(sourceDirectory, "🌍.arcticc"), "");
            File.WriteAllText(Path.Combine(sourceDirectory, "ui.arcticui"), "");
            File.WriteAllText(Path.Combine(buildDirectory, "other.arcticc"), "");

            using var input = new StringReader("""
                import "std:fs" as fs;
                root = args()[0];
                actual = fs.glob(root, "**/*.arcticc");
                assert(len(actual) == 4);
                assert(actual[0] == "build/other.arcticc");
                assert(actual[1] == "main.arcticc");
                assert(actual[2] == "src/ui/č.arcticc");
                assert(actual[3] == "src/ui/🌍.arcticc");
                scoped = fs.glob(root, "src/**/?.arcticc");
                assert(len(scoped) == 2);
                assert(len(fs.glob(root, "*.arcticc")) == 1);
                assert(len(fs.glob(root, "src/*.arcticc")) == 0);
                """);
            using var error = new StringWriter();
            int exit = Program.Run(["run", "-", "--", directory.FullName], input, TextWriter.Null, error);
            Assert.True(exit == 0, error.ToString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
