using System.Globalization;
using System.Security;
using ArcticC.Projects;

namespace ArcticC.Tooling;

internal static class TestCommand
{
    private const int Success = 0;
    private const int TestFailure = 1;
    private const int UsageOrIoError = 2;
    private const string Usage = "Usage: arcticc test [file|directory]";
    private const string TestFileSuffix = ".test.arcticc";

    internal static int Run(
        ReadOnlySpan<string> arguments,
        TextWriter output,
        TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (arguments.Length > 1 ||
            (arguments.Length == 1 && string.IsNullOrWhiteSpace(arguments[0])))
        {
            return WriteUsageError(error, Usage);
        }

        List<string> files;
        try
        {
            files = arguments.Length == 0
                ? DiscoverDefaultTests()
                : DiscoverExplicitTests(arguments[0]);
        }
        catch (ProjectManifestException exception)
        {
            string path = exception.FilePath ?? Path.Combine(Directory.GetCurrentDirectory(), "arcticc.json");
            WritePathError(error, path, exception.Message);
            return UsageOrIoError;
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            error.WriteLine($"arcticc: error: {exception.Message}");
            return UsageOrIoError;
        }

        if (files.Count == 0)
        {
            error.WriteLine("arcticc: error: No test files were found.");
            return UsageOrIoError;
        }

        int passed = 0;
        int failed = 0;
        bool hadIoError = false;

        foreach (string file in files)
        {
            using var capturedOutput = new StringWriter(CultureInfo.InvariantCulture);
            using var capturedError = new StringWriter(CultureInfo.InvariantCulture);
            int result = Program.Run(
                ["run", file],
                TextReader.Null,
                capturedOutput,
                capturedError);

            if (result == Success)
            {
                passed++;
                output.WriteLine($"PASS {file}");
                continue;
            }

            failed++;
            hadIoError |= result == UsageOrIoError;
            output.WriteLine($"FAIL {file}");
            WriteCaptured(error, file, "stdout", capturedOutput.ToString());
            WriteCaptured(error, file, "stderr", capturedError.ToString());
        }

        output.WriteLine($"Tests: {passed} passed, {failed} failed, {files.Count} total.");
        return hadIoError ? UsageOrIoError : failed == 0 ? Success : TestFailure;
    }

    private static List<string> DiscoverDefaultTests()
    {
        string start = Directory.GetCurrentDirectory();
        string? manifestPath = ProjectManifest.FindNearest(start);
        string projectDirectory = manifestPath is null
            ? start
            : ProjectManifest.Load(manifestPath).DirectoryPath;
        return DiscoverProjectTests(projectDirectory);
    }

    internal static List<string> DiscoverProjectTests(string projectDirectory, CancellationToken cancellationToken = default) =>
        DiscoverDirectory(Path.Combine(projectDirectory, "tests"), cancellationToken);

    internal static List<string> DiscoverExplicitTests(string argument, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Path.GetFullPath(argument);
        if (File.Exists(path))
        {
            if (!Path.GetExtension(path).Equals(".arcticc", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"The test file must have an .arcticc extension: '{path}'.");
            }

            return [path];
        }

        if (Directory.Exists(path))
            return DiscoverDirectory(path, cancellationToken);

        throw new FileNotFoundException($"The test path does not exist: '{path}'.", path);
    }

    private static List<string> DiscoverDirectory(string root, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = new List<string>();
        if (!Directory.Exists(root))
            return files;

        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string directory = pending.Pop();
            foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;

                if (entry is DirectoryInfo child)
                {
                    if (!PackageId.IsCacheDirectory(child.FullName))
                        pending.Push(child.FullName);
                }
                else if (entry is FileInfo file &&
                         file.Name.EndsWith(TestFileSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(file.FullName);
                }
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    private static void WriteCaptured(
        TextWriter error,
        string file,
        string streamName,
        string contents)
    {
        if (contents.Length == 0)
            return;

        error.WriteLine($"--- {streamName}: {file} ---");
        error.Write(contents);
        if (contents[^1] != '\n')
            error.WriteLine();
    }

    private static int WriteUsageError(TextWriter error, string message)
    {
        error.WriteLine($"arcticc: error: {message}");
        return UsageOrIoError;
    }

    private static void WritePathError(TextWriter error, string path, string message) =>
        error.WriteLine($"{path}:1:1: error: {message}");

    private static bool IsPathException(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or SecurityException;
}
