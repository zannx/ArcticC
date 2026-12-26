using System.IO.Compression;
using System.Text;
using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal static class ExportCommand
{
    internal const int SourceLimit = 32_768;
    private const int KitLimit = 48 * 1024 * 1024;
    private static readonly string[] KitVersions = ["2.2.1", "2.2.0", "2.1.0", "2.0.0", "1.6.0"];
    private const string Usage = "Usage: arcticc export wasm|html|browser <source.arcticc> -o <output> [--runtime <browser-kit.zip>]";

    internal static int Run(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
    {
        if (args.Length is not (4 or 6) || args[0] is not ("wasm" or "html" or "browser") ||
            args[2] is not ("-o" or "--output") ||
            (args.Length == 6 && (args[0] != "browser" || args[4] != "--runtime")))
        {
            error.WriteLine(Usage);
            return 2;
        }
        try
        {
            string path = Path.GetFullPath(args[1]);
            string target = Path.GetFullPath(args[3]);
            if (File.Exists(target) || Directory.Exists(target)) throw new IOException("Output already exists.");
            string source = File.ReadAllText(path, new UTF8Encoding(false, true));
            byte[] data = args[0] switch
            {
                "wasm" => WasmCompiler.Compile(Parser.Parse(Lexer.Tokenize(source))),
                "html" => Page(source, path, error),
                _ => Browser(source, ReadKit(args.Length == 6 ? args[5] : null))
            };
            // Never replace an existing file, even if it appeared during compilation.
            using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) stream.Write(data);
            output.WriteLine($"Exported {args[0]} to {target} ({data.Length} bytes).");
            return 0;
        }
        catch (LanguageException ex)
        {
            error.WriteLine($"{args[1]}:{ex.Span.Line}:{ex.Span.Column}: {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            error.WriteLine($"Export failed: {ex.Message}");
            return 2;
        }
    }

    private static byte[] Page(string source, string path, TextWriter error)
    {
        using var rendered = new StringWriter();
        new Interpreter(rendered, TextReader.Null, error, []).Execute(Parser.Parse(Lexer.Tokenize(source)), path);
        string page = rendered.ToString();
        if (!page.AsSpan().TrimStart().StartsWith("<!doctype html>", StringComparison.OrdinalIgnoreCase))
            throw new LanguageException(new(1, 1), "Print an HTML document starting with <!doctype html>.");
        return Encoding.UTF8.GetBytes(page);
    }

    private static byte[] ReadKit(string? path)
    {
        path ??= new[] { Path.Combine(AppContext.BaseDirectory, "browser-kit.zip"),
                         Path.Combine("playground", "dist", "browser-kit.zip") }.FirstOrDefault(File.Exists);
        if (path == null)
            throw new IOException("Provide --runtime <browser-kit.zip> from the matching Playground build.");
        if (new FileInfo(path).Length > KitLimit) throw new InvalidDataException("Browser kit is too large.");
        return File.ReadAllBytes(path);
    }

    // One format for CLI and Playground downloads. Append in memory and never
    // unpack files from a user-supplied runtime onto the host filesystem.
    internal static byte[] Browser(string source, byte[] kit)
    {
        if (source.Length > SourceLimit) throw new LanguageException(new(1, 1), "Limit source to 32,768 characters.");
        var program = Parser.Parse(Lexer.Tokenize(source));
        foreach (var import in program.OfType<ImportStatement>())
            if (!ModuleLoader.BrowserImport(import.Path))
                throw new LanguageException(import.Span, $"Import '{import.Path}' is unavailable in a browser app.");
        SemanticCheck.ValidateTypes(ModuleLoader.Expand(program, null), freestanding: false, default);
        if (kit.Length > KitLimit) throw new InvalidDataException("Browser kit is too large.");
        using var buffer = new MemoryStream(kit.Length + source.Length + 512);
        buffer.Write(kit);
        buffer.Position = 0;
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in archive.Entries)
            {
                string name = entry.FullName;
                if (name.Contains('\\') || name.Contains(':') || name.Split('/').Any(s => s is "" or "." or "..") ||
                    !names.Add(name) || entry.Length > KitLimit - total ||
                    ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                    throw new InvalidDataException("Invalid browser kit entry.");
                total += entry.Length;
            }
            if (names.Contains("main.arcticc") || archive.GetEntry("index.html") == null || archive.GetEntry("worker.js") == null ||
                archive.GetEntry("_framework/dotnet.js") == null || archive.GetEntry("source.zip") == null ||
                !KitVersions.Any(version => archive.GetEntry($"ArcticC-{version}.txt") != null))
                throw new InvalidDataException($"Expected an ArcticC browser kit for one of these versions: {string.Join(", ", KitVersions)}.");
            var main = archive.CreateEntry("main.arcticc", CompressionLevel.NoCompression);
            main.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var stream = main.Open();
            stream.Write(Encoding.UTF8.GetBytes(source));
        }
        return buffer.ToArray();
    }
}
