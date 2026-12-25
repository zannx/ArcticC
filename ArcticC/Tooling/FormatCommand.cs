using System.Security;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal static class FormatCommand
{
    private const string Usage = "Usage: arcticc fmt [--check] <file|directory>";

    private static readonly Encoding Utf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
    private static readonly Encoding[] EncodingsWithPreambles =
    [
        new UTF32Encoding(false, true, true),
        new UTF32Encoding(true, true, true),
        new UTF8Encoding(true, true),
        new UnicodeEncoding(false, true, true),
        new UnicodeEncoding(true, true, true),
    ];

    internal static int Run(ReadOnlySpan<string> arguments, TextWriter output, TextWriter error)
    {
        string? path = null;
        bool check = false;
        foreach (string argument in arguments)
        {
            if (argument == "--check" && !check)
                check = true;
            else if (path is null && !string.IsNullOrWhiteSpace(argument) && !argument.StartsWith('-'))
                path = argument;
            else
                return ReportError(error, Usage);
        }

        if (path is null)
            return ReportError(error, Usage);

        string activePath = path;
        try
        {
            var edits = new List<Edit>();
            foreach (string file in FindSources(path))
            {
                activePath = file;
                byte[] bytes = File.ReadAllBytes(file);
                Encoding encoding = DetectEncoding(bytes);
                string original = encoding.GetString(bytes.AsSpan(encoding.Preamble.Length));
                string formatted = SourceFormatter.Format(original, file);
                if (!string.Equals(original, formatted, StringComparison.Ordinal))
                    edits.Add(new Edit(file, formatted, encoding, SHA256.HashData(bytes)));
            }

            foreach (Edit edit in edits)
            {
                activePath = edit.Path;
                if (check)
                {
                    output.WriteLine($"Would format {edit.Path}");
                }
                else
                {
                    ReplaceFile(edit);
                    output.WriteLine($"Formatted {edit.Path}");
                }
            }
            return check && edits.Count > 0 ? 1 : 0;
        }
        catch (LanguageException exception)
        {
            Program.WriteLanguageDiagnostic(error, activePath, exception);
            return 1;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return ReportError(error, $"{activePath}: {exception.Message}");
        }
    }

    private static IEnumerable<string> FindSources(string requestedPath)
    {
        string path = Path.GetFullPath(requestedPath);
        if (File.Exists(path))
        {
            if (!Path.GetExtension(path).Equals(".arcticc", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A source file must have an .arcticc extension.");
            return [new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path];
        }

        if (!Directory.Exists(path))
            throw new FileNotFoundException("The source path does not exist.", path);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        return Enumerate(path).Order(StringComparer.Ordinal);

        IEnumerable<string> Enumerate(string directory)
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.arcticc", options))
                yield return file;
            foreach (string child in Directory.EnumerateDirectories(directory, "*", options))
            {
                if (PackageId.IsCacheDirectory(child))
                    continue;
                foreach (string file in Enumerate(child))
                    yield return file;
            }
        }
    }

    private static Encoding DetectEncoding(ReadOnlySpan<byte> bytes)
    {
        foreach (Encoding encoding in EncodingsWithPreambles)
        {
            if (bytes.StartsWith(encoding.Preamble))
                return encoding;
        }
        return Utf8;
    }

    private static void ReplaceFile(Edit edit)
    {
        string directory = Path.GetDirectoryName(edit.Path)!;
        string temporary = Path.Combine(directory, $".arcticc-fmt-{Guid.NewGuid():N}.tmp");
        bool ownsTemporary = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                stream.Write(edit.Encoding.Preamble);
                stream.Write(edit.Encoding.GetBytes(edit.Source));
            }

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(edit.Path));

            byte[] currentHash = SHA256.HashData(File.ReadAllBytes(edit.Path));
            if (!currentHash.AsSpan().SequenceEqual(edit.OriginalHash))
                throw new IOException("The source changed during formatting. Run the formatter again.");
            File.Move(temporary, edit.Path, overwrite: true);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
            {
                try { File.Delete(temporary); }
                catch (Exception exception) when (IsFileError(exception)) { }
            }
        }
    }

    private static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or SecurityException;

    private static int ReportError(TextWriter error, string message)
    {
        error.WriteLine($"arcticc: error: {message}");
        return 2;
    }

    private sealed record Edit(string Path, string Source, Encoding Encoding, byte[] OriginalHash);
}
