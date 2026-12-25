using System.Security;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private object? CallStandardLibrary(string operation, object?[] args, SourceSpan span)
    {
        int separator = operation.IndexOf('.');
        string module = separator > 0 ? operation[..separator] : string.Empty;
        return module switch
        {
            "json" or "xml" or "csv" or "yaml" => CallStandardData(operation, args, span),
            "net" or "http" => CallStandardNetwork(operation, args, span),
            "sqlite" when !OperatingSystem.IsBrowser() => CallStandardSqlite(operation, args, span),
            "time" or "crypto" => CallStandardTimeCrypto(operation, args, span),
            "fs" when operation == "fs.glob" => CallStandardGlob(args, span),
            "fs" => CallStandardFileSystem(operation, args, span),
            "path" => CallStandardPath(operation, args, span),
            "string" => CallStandardString(operation, args, span),
            "diff" => CallStandardDiff(operation, args, span),
            _ => CallStandardCore(operation, args, span),
        };
    }

    private object? CallStandardCore(string operation, object?[] args, SourceSpan span)
    {
        switch (operation)
        {
            case "io.writeError":
                StandardArity(operation, args, 1, span);
                error.Write(StandardString(args[0], operation, span));
                return null;
            case "io.flush":
                StandardArity(operation, args, 0, span);
                output.Flush();
                error.Flush();
                return null;
            case "test.require":
                StandardArity(operation, args, 2, span);
                if (args[0] is not bool condition)
                    throw new LanguageException(span, "test.require requires a boolean condition.");
                string message = StandardString(args[1], operation, span);
                if (!condition)
                    throw new LanguageException(span, $"Assertion failed: {message}");
                return null;
            case "async.after":
                StandardArity(operation, args, 1, span);
                return (decimal)Environment.TickCount64 + StandardInteger(args[0], operation, 0, 60_000, span);
            case "async.remaining":
                StandardArity(operation, args, 1, span);
                decimal now = Environment.TickCount64;
                if (args[0] is not decimal deadline || deadline < 0 ||
                    deadline > now + 60_000 || decimal.Truncate(deadline) != deadline)
                    throw new LanguageException(span, "Invalid timer.");
                return Math.Max(0, deadline - now);
            default:
                throw new LanguageException(span, $"Unknown standard library operation '{operation}'.");
        }
    }

    private static object? CallStandardFileSystem(string operation, object?[] args, SourceSpan span)
    {
        if (operation == "fs.currentDirectory")
        {
            StandardArity(operation, args, 0, span);
            return SafeExecutionPolicy.ProjectRoot ?? Directory.GetCurrentDirectory();
        }

        StandardArity(operation, args, 1, span);
        string path = StandardString(args[0], operation, span);
        if (path.Length == 0 || path.Contains('\0'))
            throw new LanguageException(span, "A file or directory path must be nonempty and contain no NUL.");
        path = SafeExecutionPolicy.ResolvePath(path, span, write: operation == "fs.makeDirectory");

        try
        {
            switch (operation)
            {
                case "fs.isFile":
                    return SafeExecutionPolicy.IsFile(path);
                case "fs.isDirectory":
                    return SafeExecutionPolicy.IsDirectory(path);
                case "fs.makeDirectory":
                    string fullPath = Path.GetFullPath(path);
                    if (SafeExecutionPolicy.IsDirectory(fullPath))
                        return true;
                    if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(fullPath)) is not string parent ||
                        !SafeExecutionPolicy.IsDirectory(parent))
                        return false;
                    SafeExecutionPolicy.ReserveWrite(0, span);
                    if (SafeExecutionPolicy.Linux is { } project) return project.MakeDirectory(fullPath);
                    Directory.CreateDirectory(fullPath);
                    return true;
                case "fs.entries":
                    var entries = SafeExecutionPolicy.Entries(path);
                    if (SafeExecutionPolicy.ProjectRoot is not null)
                        entries = entries.Take(GlobMaximumMatches + 1);
                    object?[] names = entries.Select(entry => (object?)Path.GetFileName(entry)).ToArray();
                    if (SafeExecutionPolicy.ProjectRoot is not null && names.Length > GlobMaximumMatches)
                        throw new LanguageException(span, $"Safe mode limits directory listings to {GlobMaximumMatches} entries.");
                    return new ArrayValue(names);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException)
        {
            if (operation == "fs.makeDirectory")
                return false;
            throw new LanguageException(span, $"Could not list directory '{path}'.");
        }
        throw new LanguageException(span, $"Unknown standard library operation '{operation}'.");
    }

    private static void StandardArity(string operation, object?[] args, int expected, SourceSpan span)
    {
        if (args.Length != expected)
            throw new LanguageException(span, $"'{operation}' expects {expected} argument(s), got {args.Length}.");
    }

    private static string StandardString(object? value, string operation, SourceSpan span)
    {
        return value is string text
            ? text
            : throw new LanguageException(span, $"'{operation}' requires a string argument.");
    }

    private static int StandardInteger(object? value, string operation, int min, int max, SourceSpan span)
    {
        if (value is not decimal integer || integer < min || integer > max || decimal.Truncate(integer) != integer)
            throw new LanguageException(span, $"'{operation}' requires a whole number from {min} to {max}.");
        return (int)integer;
    }
}
