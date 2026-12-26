using ArcticC.Projects;
using System.Globalization;
using System.Text;

namespace ArcticC.Tooling;

internal static class GitHubCommand
{
    private const string Usage = "Usage: arcticc github <name> (--playground | --file <path.arcticc> | --starter <modular|game|desktop|microcontroller> [--template]) [--public] [--dry-run]";
    private const int MaxCharacters = 32768;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static void ValidateSource(byte[] bytes)
    {
        string code;
        try { code = Utf8.GetString(bytes); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Expected UTF-8 source code."); }
        if (code.Length > MaxCharacters || string.IsNullOrWhiteSpace(code.TrimStart('\uFEFF')) || code.Contains('\0'))
            throw new InvalidDataException("Expected non-empty source code of at most 32768 characters without NUL.");
    }

    private static byte[] ReadSource(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxCharacters * 4)
            throw new InvalidDataException("Source file too large.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        ValidateSource(bytes);
        return bytes;
    }

    // Display the snapshot without interpreting pasted terminal escapes or direction controls.
    internal static string DisplaySource(byte[] bytes)
    {
        var preview = new StringBuilder();
        foreach (Rune rune in Utf8.GetString(bytes).Replace("\r\n", "\n").EnumerateRunes())
        {
            if (rune.Value == '\n')
                preview.AppendLine();
            else if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                     or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                preview.Append($"\\u{{{rune.Value:X}}}");
            else
                preview.Append(rune.ToString());
        }
        return preview.ToString();
    }

    private static void Preview(byte[] bytes, TextWriter output)
    {
        output.WriteLine("--- main.arcticc ---");
        output.WriteLine(DisplaySource(bytes));
        output.WriteLine("--- end of main.arcticc ---");
    }

    internal static int Run(string[] args, TextReader input, TextWriter output, TextWriter error) =>
        Run(args, input, output, error, GitHubPublisher.Login, GitHubPublisher.Publish);

    internal static int Run(string[] args, TextReader input, TextWriter output, TextWriter error,
        Func<string> login, Func<string, string, bool, bool, IReadOnlyDictionary<string, byte[]>, string> publish)
    {
        int Fail(string message)
        {
            error.WriteLine($"arcticc: {message}");
            return 2;
        }

        if (args is ["--help" or "-h"])
        {
            output.WriteLine(Usage);
            output.WriteLine("Create a new private repository on github.com. Sign in with gh auth login first.");
            output.WriteLine("  --playground  Receive one program over loopback with a temporary pairing code.");
            output.WriteLine("  --file        Send only this file, renamed main.arcticc.");
            output.WriteLine("  --starter     Use a built-in project with tests, MIT license and a GitHub Actions workflow.");
            output.WriteLine("  --template    Make a starter reusable with Use this template.");
            output.WriteLine("  --public      Make the new repository visible to everyone.");
            output.WriteLine("  --dry-run     Review locally without contacting GitHub.");
            return 0;
        }
        if (args.Length < 2 || !GitHubPublisher.IsValidName(args[0]))
            return Fail(Usage);

        string name = args[0];
        string? path = null;
        ProjectTemplate? starter = null;
        bool playground = false, isPublic = false, template = false, dryRun = false;
        for (int i = 1; i < args.Length; i++)
        {
            bool sourceSet = playground || path is not null || starter is not null;
            switch (args[i])
            {
                case "--public" when !isPublic: isPublic = true; break;
                case "--template" when !template: template = true; break;
                case "--dry-run" when !dryRun: dryRun = true; break;
                case "--playground" when !sourceSet: playground = true; break;
                case "--starter" when !sourceSet && i + 1 < args.Length:
                    starter = NewCommand.Starter(args[++i]);
                    if (starter is null) return Fail(Usage);
                    break;
                case "--file" when !sourceSet && i + 1 < args.Length:
                    path = args[++i];
                    if (path.StartsWith('-') || !path.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase))
                        return Fail(Usage);
                    break;
                default: return Fail(Usage);
            }
        }
        if (starter is null && (template || (!playground && path is null))) return Fail(Usage);

        try
        {
            string owner = dryRun ? "<your-account>" : login();
            string target = $"{owner}/{name}";
            output.WriteLine($"New repository: github.com/{target} ({(isPublic ? "PUBLIC" : "private")}{(template ? ", template" : "")})");
            output.WriteLine("GitHub will initialize the new repository with a README.");
            var files = starter.HasValue
                ? ProjectWorkspace.ReadGitHubStarter(starter.Value)
                : new Dictionary<string, byte[]> {
                    ["main.arcticc"] = playground
                        ? PlaygroundTransfer.ReceiveAsync(name, isPublic, output, CancellationToken.None).GetAwaiter().GetResult()
                        : ReadSource(path!)
                };
            foreach (var (file, bytes) in files)
                output.WriteLine($"  {file} ({bytes.Length} bytes)");
            if (!starter.HasValue) Preview(files["main.arcticc"], output);
            else output.WriteLine("Includes an Actions workflow. Your GitHub login needs workflow write access.");
            if (dryRun)
            {
                output.WriteLine("Dry run complete. Nothing sent to GitHub.");
                return 0;
            }

            output.WriteLine($"Review for secrets before creating this {(isPublic ? "PUBLIC" : "private")} repository.");
            output.Write($"Type {target} to create it or press Enter to cancel: ");
            output.Flush();
            if (!string.Equals(input.ReadLine(), target, StringComparison.Ordinal))
            {
                output.WriteLine("Cancelled. No repository created.");
                return 1;
            }
            output.WriteLine(publish(owner, name, isPublic, template, files));
            return 0;
        }
        catch (OperationCanceledException) { return Fail("Pairing ended. Run the command again for a new code."); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Net.Sockets.SocketException)
        {
            return Fail(ex.Message);
        }
    }
}
