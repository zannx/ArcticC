using System.Security;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

internal static class ModuleLoader
{
    private const int MaxModuleDepth = 64;
    private const string StandardPrefix = "std:";
    private const string MathAlias = "std:math";
    private const string MathResourceName = "ArcticC.Library.math.arcticc";

    private static readonly StringComparer ModuleKeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal static IReadOnlyList<Statement> Expand(
        IReadOnlyList<Statement> program,
        string? entryPath)
    {
        ArgumentNullException.ThrowIfNull(program);
        return new Expansion(entryPath).ExpandEntry(program);
    }

    private sealed class Expansion
    {
        private readonly string _currentDirectory = Path.GetFullPath(Directory.GetCurrentDirectory());
        private readonly string? _entryPath;
        private readonly HashSet<string> _expanded = new(ModuleKeyComparer);
        private readonly HashSet<string> _active = new(ModuleKeyComparer);
        private readonly List<ModuleContext> _stack = new();

        public Expansion(string? entryPath)
        {
            _entryPath = entryPath;
        }

        public IReadOnlyList<Statement> ExpandEntry(IReadOnlyList<Statement> program)
        {
            if (!program.Any(statement => statement is ImportStatement))
                return program;

            ModuleContext entry = CreateEntryContext();
            var result = new List<Statement>(program.Count);
            if (entry.Key is null)
            {
                ExpandStatements(program, entry, depth: 0, result);
                return result.AsReadOnly();
            }

            Push(entry);
            try
            {
                ExpandStatements(program, entry, depth: 0, result);
                _expanded.Add(entry.Key);
                return result.AsReadOnly();
            }
            finally
            {
                Pop(entry);
            }
        }

        private void ExpandStatements(
            IReadOnlyList<Statement> statements,
            ModuleContext importer,
            int depth,
            List<Statement> result)
        {
            foreach (Statement statement in statements)
            {
                if (statement is ImportStatement import)
                {
                    ExpandImport(import, importer, depth, result);
                }
                else
                {
                    result.Add(statement);
                }
            }
        }

        private void ExpandImport(
            ImportStatement import,
            ModuleContext importer,
            int depth,
            List<Statement> result)
        {
            ModuleContext module = ResolveImport(import, importer);
            if (_expanded.Contains(module.Key!))
                return;

            if (_active.Contains(module.Key!))
                throw CircularImport(import, module);

            if (depth >= MaxModuleDepth)
            {
                throw new LanguageException(
                    import.Span,
                    $"Maximum import depth of {MaxModuleDepth} exceeded while importing '{import.Path}'.");
            }

            Push(module);
            try
            {
                string source = ReadModuleSource(module, import);
                IReadOnlyList<Token> tokens = Lexer.Tokenize(source, module.DisplayName);
                IReadOnlyList<Statement> parsed = Parser.Parse(tokens);
                ExpandStatements(parsed, module, depth + 1, result);

                // A failed parse or nested expansion must not mark the module as loaded.
                _expanded.Add(module.Key!);
            }
            finally
            {
                Pop(module);
            }
        }

        private ModuleContext CreateEntryContext()
        {
            if (_entryPath is null)
            {
                return new ModuleContext(
                    Key: null,
                    DisplayName: "<input>",
                    BaseDirectory: _currentDirectory,
                    IsBundled: false);
            }

            try
            {
                string fullPath = Path.GetFullPath(_entryPath, _currentDirectory);
                return CreateFileContext(fullPath);
            }
            catch (Exception exception) when (IsPathException(exception))
            {
                var span = new SourceSpan(1, 1) { FilePath = _entryPath };
                throw new LanguageException(
                    span,
                    $"Invalid entry module path '{_entryPath}': {exception.Message}");
            }
        }

        private ModuleContext ResolveImport(ImportStatement import, ModuleContext importer)
        {
            string requested = import.Path;
            if (string.IsNullOrWhiteSpace(requested))
                throw new LanguageException(import.Span, "Import path cannot be empty.");

            if (requested.StartsWith(StandardPrefix, StringComparison.Ordinal))
            {
                if (!string.Equals(requested, MathAlias, StringComparison.Ordinal))
                {
                    throw new LanguageException(
                        import.Span,
                        $"Unknown standard-library module '{requested}'.");
                }

                return new ModuleContext(
                    Key: $"library:{MathAlias}",
                    DisplayName: MathAlias,
                    BaseDirectory: _currentDirectory,
                    IsBundled: true);
            }

            if (importer.IsBundled)
            {
                throw new LanguageException(
                    import.Span,
                    $"Bundled module '{importer.DisplayName}' cannot import local path '{requested}'.");
            }

            try
            {
                if (!string.Equals(
                    Path.GetExtension(requested),
                    ".arcticc",
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new LanguageException(
                        import.Span,
                        $"Local import '{requested}' must use the '.arcticc' extension.");
                }

                string fullPath = Path.GetFullPath(requested, importer.BaseDirectory);
                return CreateFileContext(fullPath);
            }
            catch (Exception exception) when (IsPathException(exception))
            {
                throw new LanguageException(
                    import.Span,
                    $"Invalid import path '{requested}': {exception.Message}");
            }
        }

        private ModuleContext CreateFileContext(string fullPath)
        {
            string baseDirectory = Path.GetDirectoryName(fullPath) ?? _currentDirectory;
            return new ModuleContext(
                Key: $"file:{fullPath}",
                DisplayName: fullPath,
                BaseDirectory: baseDirectory,
                IsBundled: false);
        }

        private static string ReadModuleSource(ModuleContext module, ImportStatement import)
        {
            try
            {
                if (!module.IsBundled)
                    return File.ReadAllText(module.DisplayName);

                Stream? stream = typeof(ModuleLoader).Assembly
                    .GetManifestResourceStream(MathResourceName);
                if (stream is null)
                {
                    throw new LanguageException(
                        import.Span,
                        $"Bundled module '{module.DisplayName}' is unavailable.");
                }

                using (stream)
                using (var reader = new StreamReader(
                    stream,
                    Encoding.UTF8,
                    detectEncodingFromByteOrderMarks: true))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (LanguageException)
            {
                throw;
            }
            catch (Exception exception) when (IsReadException(exception))
            {
                throw new LanguageException(
                    import.Span,
                    $"Could not import '{import.Path}': {exception.Message}");
            }
        }

        private LanguageException CircularImport(ImportStatement import, ModuleContext repeated)
        {
            int cycleStart = _stack.FindIndex(module =>
                ModuleKeyComparer.Equals(module.Key, repeated.Key));
            IEnumerable<string> cycle = _stack
                .Skip(Math.Max(0, cycleStart))
                .Select(module => module.DisplayName)
                .Append(repeated.DisplayName);

            return new LanguageException(
                import.Span,
                $"Circular import detected: {string.Join(" -> ", cycle)}.");
        }

        private void Push(ModuleContext module)
        {
            _stack.Add(module);
            _active.Add(module.Key!);
        }

        private void Pop(ModuleContext module)
        {
            _active.Remove(module.Key!);
            _stack.RemoveAt(_stack.Count - 1);
        }

        private static bool IsPathException(Exception exception)
        {
            return exception is ArgumentException
                or NotSupportedException
                or PathTooLongException
                or SecurityException;
        }

        private static bool IsReadException(Exception exception)
        {
            return IsPathException(exception)
                || exception is IOException
                or UnauthorizedAccessException;
        }
    }

    private sealed record ModuleContext(
        string? Key,
        string DisplayName,
        string BaseDirectory,
        bool IsBundled);
}
