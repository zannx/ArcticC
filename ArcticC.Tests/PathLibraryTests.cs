namespace ArcticC.Tests;

public sealed class PathLibraryTests
{
    internal const string PortableSource = """
        import "std:path" as path;

        separator = args()[0];
        assert(path.normalize("") == ".");
        assert(path.normalize("./one//../two/") == "two");
        assert(path.normalize("../one/../../two") == ".." + separator + ".." + separator + "two");
        assert(path.join("one/two/", "../Ž.txt") == "one" + separator + "Ž.txt");
        assert(path.directoryName("Ž.txt") == ".");
        assert(path.directoryName("one//two/Ž.txt") == "one" + separator + separator + "two");
        assert(path.fileName("one/Ž.txt/") == "Ž.txt");
        assert(path.extension("one/Ž.tar.gz") == ".gz");
        assert(path.extension(".gitignore") == "");
        assert(path.extension("one/Ž.") == "");
        assert(not path.isAbsolute("one/two"));
        assert(path.relative("one/two", "one/three/Ž.txt") == ".." + separator + "three" + separator + "Ž.txt");
        assert(path.relative("one/./two", "one/two/") == ".");
        print("path ok");
        """;

    [Fact]
    public void HostedPathHandlesRelativePathsAndUnicode()
    {
        var result = Run(PortableSource);

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("path ok", result.Output);
    }

    [Fact]
    public void HostedPathsDistinguishPlatformRoots()
    {
        string source = OperatingSystem.IsWindows() ? """
            import "std:path" as path;

            assert(path.isAbsolute("C:/"));
            assert(not path.isAbsolute("C:relative"));
            assert(not path.isAbsolute("/current-drive"));
            assert(path.isAbsolute("//host/share"));
            assert(path.normalize("//host/share//../Ž") == "\\\\host\\share\\Ž");
            assert(path.fileName("//host/share/") == "");
            assert(path.directoryName("//host/share/Ž") == "\\\\host\\share");
            assert(path.join("C:", "child") == "C:child");
            assert(path.join("C:/one", "D:/two") == "D:\\two");
            assert(path.relative("C:/z", "D:/z/") == "D:\\z");
            assert(path.relative("C:/ONE", "c:/one/Ž") == "Ž");
            """ : """
            import "std:path" as path;

            assert(path.isAbsolute("/project"));
            assert(not path.isAbsolute("C:/project"));
            assert(path.normalize("///project//../Ž/") == "/Ž");
            assert(path.fileName("/\\") == "\\");
            assert(path.directoryName("/Ž") == "/");
            assert(path.join("/one", "/two") == "/two");
            assert(path.relative("/ONE", "/one/Ž") == "../one/Ž");
            """;
        var result = Run(source);

        Assert.True(result.ExitCode == 0, result.Error);
    }

    [Fact]
    public void HostedPathRejectsEmbeddedNull()
    {
        var result = Run("""
            import "std:path" as path;
            print(path.normalize("folder\0child"));
            """);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Path cannot contain NUL", result.Error, StringComparison.Ordinal);
    }

    private static (int ExitCode, string Output, string Error) Run(string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["run", "-", "--", Path.DirectorySeparatorChar.ToString()], input, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }
}
