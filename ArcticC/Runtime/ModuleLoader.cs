using System.Security;
using System.Text;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

internal static class ModuleLoader
{
    private const int MaxModuleDepth = 64;
    private const string StandardPrefix = "std:";
    private const string DependencyPrefix = "dep:";
    private const string LibraryResourcePrefix = "ArcticC.Library.";
    private const string LibraryResourceExtension = ".arcticc";

    private static readonly Dictionary<string, string> StandardModules = typeof(ModuleLoader)
        .Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(LibraryResourcePrefix, StringComparison.Ordinal) &&
            name.EndsWith(LibraryResourceExtension, StringComparison.Ordinal))
        .ToDictionary(name => StandardPrefix +
            name[LibraryResourcePrefix.Length..^LibraryResourceExtension.Length], StringComparer.Ordinal);

    private static readonly StringComparer ModuleKeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal static bool BrowserImport(string path) => path is
        "std:math" or "std:collections" or "std:io" or "std:test" or "std:string" or
        "std:regex-engine" or "std:regex-pattern" or "std:json" or "std:csv" or "std:diff" or
        "std:game" or "std:ui" or "std:page" or "std:board";

    internal static IReadOnlyList<Statement> Expand(
        IReadOnlyList<Statement> program,
        string? entryPath,
        Func<ImportStatement, bool>? keepImport = null,
        Action<string>? observeFile = null,
        Func<string, IReadOnlyList<Statement>>? readSourceModule = null,
        CancellationToken cancellationToken = default,
        Func<string, ProjectManifest>? readManifest = null,
        Func<string, bool>? manifestExists = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        return new Expansion(entryPath, keepImport, observeFile, readSourceModule, cancellationToken, readManifest, manifestExists)
            .ExpandEntry(program);
    }

    internal static bool UsesExplicitExports(IReadOnlyList<Statement> statements) =>
        statements.Any(statement => statement is FunctionStatement { IsExported: true }
            or TypeStatement { IsExported: true });

    internal static IReadOnlyList<Statement> ReadImport(ImportStatement import, string? entryPath) =>
        new Expansion(entryPath).ReadImport(import);

    internal static string? ResolveImportFile(ImportStatement import, string? entryPath) =>
        new Expansion(entryPath).ResolveImportFile(import);

    private sealed class Expansion
    {
        private readonly string _currentDirectory = SafeExecutionPolicy.ProjectRoot ?? Path.GetFullPath(Directory.GetCurrentDirectory());
        private readonly string? _entryPath;
        private readonly Func<ImportStatement, bool>? _keepImport;
        private readonly Action<string>? _observeFile;
        private readonly Func<string, IReadOnlyList<Statement>>? _readSourceModule;
        private readonly CancellationToken _cancellationToken;
        private readonly Func<string, ProjectManifest>? _readManifest;
        private readonly Func<string, bool>? _manifestExists;
        private readonly Dictionary<string, ModuleContents> _modules = new(ModuleKeyComparer);
        private readonly Dictionary<string, string?> _nearestManifests = new(ModuleKeyComparer);
        private readonly Dictionary<string, ProjectManifest> _manifests = new(ModuleKeyComparer);
        private readonly HashSet<string> _active = new(ModuleKeyComparer);
        private readonly List<ModuleContext> _stack = new();

        public Expansion(string? entryPath, Func<ImportStatement, bool>? keepImport = null,
            Action<string>? observeFile = null, Func<string, IReadOnlyList<Statement>>? readSourceModule = null,
            CancellationToken cancellationToken = default, Func<string, ProjectManifest>? readManifest = null,
            Func<string, bool>? manifestExists = null)
        {
            _entryPath = entryPath;
            _keepImport = keepImport;
            _observeFile = observeFile;
            _readSourceModule = readSourceModule;
            _cancellationToken = cancellationToken;
            _readManifest = readManifest;
            _manifestExists = manifestExists;
        }

        public IReadOnlyList<Statement> ReadImport(ImportStatement import)
        {
            ModuleContext module = ResolveImport(import, CreateEntryContext());
            return ParseModule(module, import);
        }

        public string? ResolveImportFile(ImportStatement import)
        {
            ModuleContext module = ResolveImport(import, CreateEntryContext());
            return module.IsBundled ? null : module.DisplayName;
        }

        public IReadOnlyList<Statement> ExpandEntry(IReadOnlyList<Statement> program)
        {
            if (!program.Any(statement => statement is ImportStatement))
                return program;

            ModuleContext entry = CreateEntryContext();
            var scope = new ImportScope(program.Count);
            if (entry.Key is null)
            {
                ExpandStatements(program, entry, depth: 0, scope);
                return scope.Statements.AsReadOnly();
            }

            Push(entry);
            try
            {
                ExpandStatements(program, entry, depth: 0, scope);
                return scope.Statements.AsReadOnly();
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
            ImportScope scope)
        {
            foreach (Statement statement in statements)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                if (statement is ImportStatement import && _keepImport?.Invoke(import) != true)
                {
                    ExpandImport(import, importer, depth, scope);
                }
                else
                {
                    scope.Statements.Add(statement);
                }
            }
        }

        private void ExpandImport(
            ImportStatement import,
            ModuleContext importer,
            int depth,
            ImportScope scope)
        {
            ModuleContext module = ResolveImport(import, importer);
            if (!module.IsBundled)
                _observeFile?.Invoke(module.DisplayName);
            string key = module.Key!;
            if (_active.Contains(key))
                throw CircularImport(import, module);

            if (import.Alias is null)
            {
                if (scope.InlineImports.Contains(key))
                    return;
            }
            else if (_modules.TryGetValue(key, out ModuleContents? cached))
            {
                scope.Statements.Add(cached.CreateImport(import.Alias, import.Span));
                return;
            }

            if (depth >= MaxModuleDepth)
            {
                throw new LanguageException(
                    import.Span,
                    $"Maximum import depth of {MaxModuleDepth} exceeded while importing '{import.Path}'.");
            }

            Push(module);
            try
            {
                IReadOnlyList<Statement> parsed = ParseModule(module, import);
                bool hasExplicitExports = UsesExplicitExports(parsed);
                if (import.Alias is null)
                {
                    if (hasExplicitExports)
                        throw new LanguageException(import.Span, $"Module '{import.Path}' requires an alias (use 'as').");

                    ExpandStatements(parsed, module, depth + 1, scope);
                    scope.InlineImports.Add(key);
                }
                else
                {
                    var moduleScope = new ImportScope(parsed.Count);
                    ExpandStatements(parsed, module, depth + 1, moduleScope);
                    var contents = new ModuleContents(key, moduleScope.Statements.AsReadOnly(), hasExplicitExports);
                    _modules.Add(key, contents);
                    scope.Statements.Add(contents.CreateImport(import.Alias, import.Span));
                }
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
                string fullPath = ResolveFile(_entryPath, _currentDirectory, new SourceSpan(1, 1) { FilePath = _entryPath });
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
            if (OperatingSystem.IsBrowser() && !BrowserImport(requested))
            {
                // Only a project worker supplies a virtual reader. Never enter
                // the host file or package resolvers for browser programs.
                if (_readSourceModule is null || requested.StartsWith('/') ||
                    requested.IndexOfAny([':', '\\', '\0']) >= 0 ||
                    !requested.EndsWith(".arcticc", StringComparison.Ordinal))
                    throw new LanguageException(import.Span, $"Import '{requested}' is unavailable in the browser playground.");
            }
            if (string.IsNullOrWhiteSpace(requested))
                throw new LanguageException(import.Span, "Import path cannot be empty.");

            if (requested.StartsWith(StandardPrefix, StringComparison.Ordinal))
            {
                if (!StandardModules.ContainsKey(requested))
                {
                    throw new LanguageException(
                        import.Span,
                        $"Unknown standard-library module '{requested}'.");
                }

                return new ModuleContext(
                    Key: $"library:{requested}",
                    DisplayName: requested,
                    BaseDirectory: _currentDirectory,
                    IsBundled: true);
            }

            if (importer.IsBundled)
            {
                throw new LanguageException(
                    import.Span,
                    $"Bundled module '{importer.DisplayName}' cannot import local path '{requested}'.");
            }

            if (requested.StartsWith(DependencyPrefix, StringComparison.Ordinal))
                return ResolveDependencyImport(import, importer, requested[DependencyPrefix.Length..]);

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

                string fullPath = ResolveFile(requested, importer.BaseDirectory, import.Span);
                return CreateFileContext(fullPath);
            }
            catch (Exception exception) when (IsPathException(exception))
            {
                throw new LanguageException(
                    import.Span,
                    $"Invalid import path '{requested}': {exception.Message}");
            }
        }

        private static string ResolveFile(string path, string baseDirectory, SourceSpan span) =>
            SafeExecutionPolicy.ProjectRoot is null ? Path.GetFullPath(path, baseDirectory)
                : SafeExecutionPolicy.ResolvePath(path, span, baseDirectory: baseDirectory);

        private string? FindManifest(string directory, SourceSpan span)
        {
            if (SafeExecutionPolicy.ProjectRoot is not string root)
                return ProjectManifest.FindNearest(directory, _manifestExists);

            while (true)
            {
                string candidate = SafeExecutionPolicy.ResolvePath(Path.Combine(directory, ProjectManifest.ManifestFileName), span);
                if (_manifestExists?.Invoke(candidate) ?? SafeExecutionPolicy.IsFile(candidate))
                    return candidate;
                if (directory == root)
                    return null;
                directory = Path.GetDirectoryName(directory)!;
            }
        }

        private ModuleContext ResolveDependencyImport(
            ImportStatement import,
            ModuleContext importer,
            string dependencyName)
        {
            if (dependencyName.Length == 0)
            {
                throw new LanguageException(
                    import.Span,
                    "Dependency import name cannot be empty.");
            }

            try
            {
                if (!_nearestManifests.TryGetValue(
                    importer.BaseDirectory,
                    out string? manifestPath))
                {
                    manifestPath = FindManifest(importer.BaseDirectory, import.Span);
                    _nearestManifests.Add(importer.BaseDirectory, manifestPath);
                }

                if (manifestPath is null)
                {
                    throw new LanguageException(
                        import.Span,
                        $"Could not resolve dependency '{dependencyName}': no 'arcticc.json' " +
                        $"was found in '{importer.BaseDirectory}' or an ancestor directory.");
                }

                _observeFile?.Invoke(manifestPath);
                if (!_manifests.TryGetValue(manifestPath, out ProjectManifest? manifest))
                {
                    manifest = _readManifest?.Invoke(manifestPath) ?? (SafeExecutionPolicy.ProjectRoot is null
                        ? ProjectManifest.Load(manifestPath)
                        : ProjectManifest.Parse(SafeExecutionPolicy.ReadBytes(manifestPath, import.Span, source: true), manifestPath));
                    _manifests.Add(manifestPath, manifest);
                }

                if (!manifest.Dependencies.TryGetValue(
                    dependencyName,
                    out string? dependencyPath))
                {
                    throw new LanguageException(
                        import.Span,
                        $"Dependency '{dependencyName}' is not defined in project manifest " +
                        $"'{manifestPath}'.");
                }

                return CreateFileContext(SafeExecutionPolicy.ResolvePath(dependencyPath, import.Span));
            }
            catch (ProjectManifestException exception)
            {
                throw new LanguageException(import.Span, exception.Message);
            }
            catch (Exception exception) when (IsReadException(exception))
            {
                throw new LanguageException(import.Span, $"Could not resolve dependency '{dependencyName}': {exception.Message}");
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

        private IReadOnlyList<Statement> ParseModule(ModuleContext module, ImportStatement import)
        {
            if (module.IsBundled || _readSourceModule is null)
                return Parser.Parse(Lexer.Tokenize(ReadModuleSource(module, import), module.DisplayName));

            try { return _readSourceModule(module.DisplayName); }
            catch (Exception exception) when (IsReadException(exception))
            {
                throw new LanguageException(import.Span, $"Could not import '{import.Path}': {exception.Message}");
            }
        }

        private static string ReadModuleSource(ModuleContext module, ImportStatement import)
        {
            try
            {
                if (!module.IsBundled)
                    return SafeExecutionPolicy.ReadSource(module.DisplayName, import.Span);

                Stream? stream = typeof(ModuleLoader).Assembly
                    .GetManifestResourceStream(StandardModules[module.DisplayName]);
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

    private sealed record ModuleContents(
        string Key,
        IReadOnlyList<Statement> Statements,
        bool HasExplicitExports)
    {
        public ModuleStatement CreateImport(string alias, SourceSpan span) =>
            new(Key, alias, Statements, span) { HasExplicitExports = HasExplicitExports };
    }

    private sealed class ImportScope(int capacity)
    {
        internal List<Statement> Statements { get; } = new(capacity);
        internal HashSet<string> InlineImports { get; } = new(ModuleKeyComparer);
    }
}
