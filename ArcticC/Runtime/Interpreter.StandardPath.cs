using System.Security;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private enum StandardPathKind { Relative, DriveRelative, CurrentDriveRoot, Absolute }

    private readonly record struct StandardPathRoot(int Length, StandardPathKind Kind)
    {
        internal bool IsRooted => Kind is StandardPathKind.CurrentDriveRoot or StandardPathKind.Absolute;
    }

    private static object CallStandardPath(string operation, object?[] args, SourceSpan span)
    {
        StandardArity(operation, args, operation is "path.join" or "path.relative" ? 2 : 1, span);
        string path = ReadStandardPath(args[0], operation, span);
        return operation switch
        {
            "path.join" => JoinStandardPaths(path, ReadStandardPath(args[1], operation, span), span),
            "path.normalize" => NormalizeStandardPath(path, span),
            "path.relative" => RelativeStandardPath(path, ReadStandardPath(args[1], operation, span), span),
            "path.directoryName" or "path.fileName" or "path.extension" => StandardPathComponent(operation, path, span),
            "path.isAbsolute" => ReadStandardPathRoot(path, span).Kind == StandardPathKind.Absolute,
            _ => throw new LanguageException(span, $"Unknown standard library operation '{operation}'."),
        };
    }

    private static string ReadStandardPath(object? value, string operation, SourceSpan span)
    {
        string path = StandardString(value, operation, span);
        if (path.Contains('\0'))
            throw new LanguageException(span, "Path cannot contain NUL.");

        try
        {
            _ = StrictUtf8.GetByteCount(path);
        }
        catch (EncoderFallbackException)
        {
            throw new LanguageException(span, "Path must be valid Unicode.");
        }

        return OperatingSystem.IsWindows() ? path.Replace('/', '\\') : path;
    }

    private static StandardPathRoot ReadStandardPathRoot(string path, SourceSpan span)
    {
        if (path.Length == 0)
            return default;

        char separator = Path.DirectorySeparatorChar;
        if (!OperatingSystem.IsWindows())
            return path[0] == separator ? new(1, StandardPathKind.Absolute) : default;

        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
        {
            return path.Length >= 3 && path[2] == separator
                ? new(3, StandardPathKind.Absolute) : new(2, StandardPathKind.DriveRelative);
        }

        if (path[0] != separator)
            return default;
        if (path.Length < 2 || path[1] != separator)
            return new(1, StandardPathKind.CurrentDriveRoot);

        int serverEnd = path.IndexOf(separator, 2);
        if (serverEnd <= 2 || serverEnd == path.Length - 1 || path[serverEnd + 1] == separator)
            throw new LanguageException(span, "A UNC path requires a server and share.");
        if (path.AsSpan(2, serverEnd - 2) is "." or "?")
            throw new LanguageException(span, "Windows device paths are unavailable in std:path.");

        int shareEnd = path.IndexOf(separator, serverEnd + 1);
        return new(shareEnd < 0 ? path.Length : shareEnd, StandardPathKind.Absolute);
    }

    private static string JoinStandardPaths(string basePath, string part, SourceSpan span)
    {
        if (part.Length == 0)
            return NormalizeStandardPath(basePath, span);
        StandardPathRoot root = ReadStandardPathRoot(basePath, span);
        if (basePath.Length == 0 || ReadStandardPathRoot(part, span).Kind != StandardPathKind.Relative)
            return NormalizeStandardPath(part, span);

        char separator = Path.DirectorySeparatorChar;
        bool appendSeparator = basePath[^1] != separator &&
            (root.Kind != StandardPathKind.DriveRelative || basePath.Length != root.Length);
        return NormalizeStandardPath(appendSeparator ? basePath + separator + part : basePath + part, span);
    }

    private static string NormalizeStandardPath(string path, SourceSpan span)
    {
        StandardPathRoot root = ReadStandardPathRoot(path, span);
        char separator = Path.DirectorySeparatorChar;
        var segments = new List<string>();

        foreach (string part in StandardPathSegments(path, root.Length))
        {
            if (part == ".")
                continue;
            if (part == "..")
            {
                if (segments.Count != 0 && segments[^1] != "..")
                {
                    segments.RemoveAt(segments.Count - 1);
                    continue;
                }
                if (root.IsRooted)
                    continue;
            }
            segments.Add(part);
        }

        if (segments.Count == 0)
            return root.Length == 0 ? "." : path[..root.Length];

        string prefix = path[..root.Length];
        if (root.Kind == StandardPathKind.Absolute && prefix[^1] != separator)
            prefix += separator;
        return prefix + string.Join(separator, segments);
    }

    private static string RelativeStandardPath(string basePath, string path, SourceSpan span)
    {
        string from = FullStandardPath(basePath, span);
        string to = FullStandardPath(path, span);
        StandardPathRoot fromRoot = ReadStandardPathRoot(from, span);
        StandardPathRoot toRoot = ReadStandardPathRoot(to, span);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!from.AsSpan(0, fromRoot.Length).Equals(to.AsSpan(0, toRoot.Length), comparison))
            return to;

        string[] fromSegments = StandardPathSegments(from, fromRoot.Length);
        string[] toSegments = StandardPathSegments(to, toRoot.Length);
        int common = 0;
        while (common < Math.Min(fromSegments.Length, toSegments.Length) &&
            string.Equals(fromSegments[common], toSegments[common], comparison))
            common++;

        if (common == fromSegments.Length && common == toSegments.Length)
            return ".";
        return string.Join(Path.DirectorySeparatorChar,
            Enumerable.Repeat("..", fromSegments.Length - common).Concat(toSegments.Skip(common)));
    }

    private static string FullStandardPath(string path, SourceSpan span)
    {
        if (ReadStandardPathRoot(path, span).Kind == StandardPathKind.Absolute)
            return NormalizeStandardPath(path, span);
        try
        {
            string relative = path.Length == 0 ? "." : path;
            string absolute = SafeExecutionPolicy.ProjectRoot is string root
                ? Path.GetFullPath(relative, root)
                : Path.GetFullPath(relative);
            return NormalizeStandardPath(absolute, span);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or NotSupportedException
            or UnauthorizedAccessException or SecurityException)
        {
            throw new LanguageException(span, "Could not resolve path against the working directory.");
        }
    }

    private static string[] StandardPathSegments(string path, int rootLength) =>
        path[rootLength..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

    private static string StandardPathComponent(string operation, string path, SourceSpan span)
    {
        int rootLength = ReadStandardPathRoot(path, span).Length;
        char separator = Path.DirectorySeparatorChar;
        int end = path.Length;
        while (end > rootLength && path[end - 1] == separator)
            end--;
        int start = end;
        while (start > rootLength && path[start - 1] != separator)
            start--;

        if (operation == "path.fileName")
            return path[start..end];
        if (operation == "path.extension")
        {
            int dot = path.AsSpan(start, end - start).LastIndexOf('.');
            return dot > 0 && dot < end - start - 1 ? path[(start + dot)..end] : string.Empty;
        }

        while (start > rootLength && path[start - 1] == separator)
            start--;
        return start == 0 ? "." : path[..start];
    }
}
