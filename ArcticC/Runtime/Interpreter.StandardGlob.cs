using System.Security;
using System.Text;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private const int GlobMaximumEntries = 100_000;
    private const int GlobMaximumMatches = 10_000;
    private const int GlobMaximumRelativeBytes = 4_096;
    private const int GlobMaximumResultBytes = 16 * 1024 * 1024;

    private ArrayValue CallStandardGlob(object?[] args, SourceSpan span)
    {
        const string operation = "fs.glob";
        StandardArity(operation, args, 2, span);
        string root = SafeExecutionPolicy.ResolvePath(StandardString(args[0], operation, span), span);
        string pattern = StandardString(args[1], operation, span);
        ProjectGlob glob;
        try
        {
            glob = ProjectGlob.Parse(pattern, OperatingSystem.IsWindows());
        }
        catch (ArgumentException exception)
        {
            throw new LanguageException(span, exception.Message);
        }

        string fullRoot;
        try
        {
            fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (fullRoot.Length == 0 ||
                (SafeExecutionPolicy.Attributes(fullRoot) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            {
                throw GlobRootError(span);
            }
        }
        catch (Exception exception) when (IsGlobFileError(exception))
        {
            throw GlobRootError(span);
        }

        var matches = new List<string>();
        int entries = 0;
        int resultBytes = 0;
        Scan(fullRoot, string.Empty, depth: 0);
        matches.Sort(CompareGlobPaths);
        return new ArrayValue(matches.Cast<object?>().ToArray());

        void Scan(string directory, string relative, int depth)
        {
            try
            {
                if (depth > 0 && (SafeExecutionPolicy.Attributes(directory) & FileAttributes.ReparsePoint) != 0)
                    return;
                foreach (string entry in SafeExecutionPolicy.Entries(directory))
                {
                    executionCancellation.ThrowIfCancellationRequested();
                    if (++entries > GlobMaximumEntries)
                        throw GlobLimitError(span);

                    FileAttributes attributes;
                    try
                    {
                        attributes = SafeExecutionPolicy.Attributes(entry);
                    }
                    catch (Exception exception) when (IsGlobFileError(exception))
                    {
                        continue;
                    }

                    if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                        continue;
                    string child = relative.Length == 0 ? Path.GetFileName(entry) : relative + "/" + Path.GetFileName(entry);
                    int childBytes = StrictUtf8.GetByteCount(child);
                    if (childBytes > GlobMaximumRelativeBytes)
                        throw GlobLimitError(span);

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (glob.CanMatchDescendant(child))
                        {
                            if (depth + 1 == ProjectGlob.MaximumDepth)
                                throw GlobLimitError(span);
                            Scan(entry, child, depth + 1);
                        }
                    }
                    else if (glob.IsMatch(child))
                    {
                        resultBytes += childBytes;
                        if (matches.Count == GlobMaximumMatches || resultBytes > GlobMaximumResultBytes)
                            throw GlobLimitError(span);
                        matches.Add(child);
                    }
                }
            }
            catch (Exception exception) when (IsGlobFileError(exception))
            {
                if (depth == 0)
                    throw GlobRootError(span);
            }
        }
    }

    // UTF-8 byte sorting has the same order as scalar values. Compare scalar values
    // here so interpreter and native executables also agree on non-BMP filenames.
    private static int CompareGlobPaths(string left, string right)
    {
        StringRuneEnumerator first = left.EnumerateRunes();
        StringRuneEnumerator second = right.EnumerateRunes();
        while (first.MoveNext())
        {
            if (!second.MoveNext())
                return 1;
            int difference = first.Current.Value.CompareTo(second.Current.Value);
            if (difference != 0)
                return difference;
        }
        return second.MoveNext() ? -1 : 0;
    }

    private static bool IsGlobFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;

    private static LanguageException GlobRootError(SourceSpan span) =>
        new(span, "Glob root must be a readable directory without a symbolic link.");

    private static LanguageException GlobLimitError(SourceSpan span) =>
        new(span, "Glob exceeded its directory traversal or result limit.");
}
