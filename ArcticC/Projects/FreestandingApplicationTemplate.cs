using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Projects;

internal sealed record FreestandingApplicationFiles(string LayoutPath, string SourcePath, IReadOnlyList<string> UpdatedProjectPaths);

internal static class FreestandingApplicationTemplate
{
    internal const int MaximumTitleLength = 32;

    internal static IReadOnlyList<string> GetEditableFiles(string projectRoot)
    {
        try
        {
            var project = ReadProject(projectRoot);
            IReadOnlyList<string> launchers = FreestandingApplicationLauncher.GetEditableFiles(project.Desktop);
            foreach (string path in launchers)
                CheckLocalPath(project.Root, path);
            return [project.Entry, .. launchers];
        }
        catch (Exception exception) when (IsCreationError(exception))
        {
            throw new ProjectManifestException(exception.Message, projectRoot, exception);
        }
    }

    internal static FreestandingApplicationFiles Create(string projectRoot, string title)
    {
        try
        {
            var project = ReadProject(projectRoot);
            string lockKey = OperatingSystem.IsWindows() ? project.Root.ToUpperInvariant() : project.Root;
            using var creationLock = new Mutex(false, "ArcticC.NewOsApp." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lockKey))));
            try
            {
                if (!creationLock.WaitOne(0))
                    throw new IOException("V tem projektu že poteka ustvarjanje aplikacije.");
            }
            catch (AbandonedMutexException)
            {
                // A previous IDE closed while holding the lock. Read the files again under the lock.
            }

            try
            {
                return CreateApplication(project.Root, project.Entry, project.Desktop, title.Trim());
            }
            finally
            {
                creationLock.ReleaseMutex();
            }
        }
        catch (Exception exception) when (IsCreationError(exception))
        {
            throw new ProjectManifestException(exception.Message, projectRoot, exception);
        }
    }

    private static (string Root, string Entry, string Desktop) ReadProject(string projectRoot)
    {
        ProjectWorkspace project = ProjectWorkspace.Open(projectRoot);
        if (!project.IsFreestanding || ProjectWorkspace.FindSourcePath(project.RootPath) is not { } entry ||
            ProjectWorkspace.FindVisualFile(project.RootPath, ProjectWorkspace.DesktopLayoutFileName) is not { } desktop)
            throw new ProjectManifestException("Za ustvarjanje OS aplikacije odpri freestanding projekt z namizjem in datoteko main.arcticc.");
        CheckLocalPath(project.RootPath, entry);
        CheckLocalPath(project.RootPath, desktop);
        return (Path.TrimEndingDirectorySeparator(project.RootPath), entry, desktop);
    }

    private static FreestandingApplicationFiles CreateApplication(string root, string entry, string desktop, string title)
    {
        string stem = GetStem(title);
        string applications = Path.Combine(root, ProjectWorkspace.VisualDirectoryName, "apps");
        string directory = Path.Combine(applications, stem);
        CheckLocalPath(root, directory);
        if (Directory.Exists(directory) || File.Exists(directory))
            throw new IOException($"Aplikacija z mapo '{stem}' že obstaja.");

        string layoutPath = Path.Combine(directory, stem + ProjectWorkspace.LayoutExtension);
        string sourcePath = Path.Combine(directory, stem + ".arcticc");
        string entrySource = File.ReadAllText(entry);
        IReadOnlyList<Token> tokens = Lexer.Tokenize(entrySource, entry);
        IReadOnlyList<Statement> program = Parser.Parse(tokens);
        string handler = ChooseHandlerName(program, entry, "OsApp_" + stem.Replace('-', '_') + "_Klik");
        string import = Path.GetRelativePath(Path.GetDirectoryName(entry)!, sourcePath).Replace('\\', '/');
        if (!import.StartsWith("../", StringComparison.Ordinal))
            import = "./" + import;
        bool slovenian = tokens[0].Kind == TokenKind.LanguageDirective;
        string updatedEntry = AddImport(entrySource, import, slovenian);

        string layout = $$"""
            <Form {{new XAttribute("Title", title)}} Width="640" Background="#122437" Foreground="#E5F0F6">
                <TextBlock Text="Klikov: {counter}" FontSize="24" />
                <Button Text="Povečaj števec" Click="{{handler}}" Width="280" Height="44"
                        FontSize="16" Background="#245267" CornerRadius="8" />
            </Form>
            """ + "\n";
        string source = $$"""
            func {{handler}}(vrednost) {
                return vrednost + 1;
            }
            """ + "\n";
        _ = VisualMarkup.Parse(layout, layoutPath);
        _ = Parser.Parse(Lexer.Tokenize(updatedEntry, entry));

        ApplicationFileEdit[] edits = [new(entry, entrySource, updatedEntry),
            .. FreestandingApplicationLauncher.Plan(desktop, layoutPath, title)];
        foreach (ApplicationFileEdit edit in edits)
            CheckLocalPath(root, edit.Path);
        Publish(root, directory, layoutPath, layout, sourcePath, source, edits);
        return new FreestandingApplicationFiles(layoutPath, sourcePath, edits.Select(edit => edit.Path).ToArray());
    }

    private static string GetStem(string title)
    {
        if (title.Length is 0 or > MaximumTitleLength || title.Any(char.IsControl))
            throw new ArgumentException($"Vnesi ime aplikacije z največ {MaximumTitleLength} znaki.");

        var stem = new StringBuilder(title.Length);
        bool separator = false;
        foreach (char character in title.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                if (separator && stem.Length > 0)
                    stem.Append('-');
                stem.Append(char.ToLowerInvariant(character));
                separator = false;
            }
            else if (char.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                separator = true;
            }
        }
        string name = stem.ToString();
        if (!ProjectEntries.IsValidName(name))
            throw new ArgumentException("Iz imena aplikacije ni mogoče ustvariti veljavnega imena mape. Uporabi na primer 'Moja aplikacija'.");
        return name;
    }

    private static string ChooseHandlerName(IReadOnlyList<Statement> program, string entry, string baseName)
    {
        IReadOnlyList<Statement> scope = FreestandingModules.Expand(program, entry);
        var used = new HashSet<string>(StringComparer.Ordinal);
        FreestandingEmitter.CollectGlobalAssignments(scope, name => used.Add(name));
        foreach (Statement statement in scope)
        {
            string? name = statement switch
            {
                FunctionStatement function => function.Name,
                TypeStatement type => type.Name,
                ModuleStatement module => module.Alias,
                ImportStatement import => FreestandingEmitter.TargetLibraryAlias(import),
                _ => null,
            };
            if (name is not null)
                used.Add(name);
        }

        string handler = baseName;
        for (int suffix = 2; used.Contains(handler); suffix++)
            handler = baseName + suffix.ToString(CultureInfo.InvariantCulture);
        return handler;
    }

    private static string AddImport(string source, string import, bool slovenian)
    {
        int first = source.AsSpan().IndexOfAny('\r', '\n');
        string newline = first < 0 ? Environment.NewLine : source[first] == '\n' ? "\n" :
            first + 1 < source.Length && source[first + 1] == '\n' ? "\r\n" : "\r";
        string separator = source.Length == 0 || source[^1] is '\r' or '\n' ? string.Empty : newline;
        return source + separator + (slovenian ? "uvozi" : "import") + $" \"{import}\";" + newline;
    }

    private static void CheckLocalPath(string root, string path)
    {
        if (!ProjectEntries.ContainsPath(root, path, isFolder: true))
            throw new IOException("Pot aplikacije mora biti znotraj projekta.");
        for (string current = path; !ProjectEntries.ContainsPath(root, current, isFolder: false); current = Path.GetDirectoryName(current)!)
        {
            if (File.Exists(current) || Directory.Exists(current) || new FileInfo(current).LinkTarget is not null)
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Pot aplikacije ne sme voditi prek povezave: {current}");
            }
        }
    }

    private static void Publish(string root, string directory, string layoutPath, string layout, string sourcePath,
        string source, IReadOnlyList<ApplicationFileEdit> edits)
    {
        string staging = Path.Combine(root, ".arcticc-os-app-" + Guid.NewGuid().ToString("N"));
        string pendingApp = Path.Combine(staging, "app");
        var installedEdits = new List<(ApplicationFileEdit Edit, string? Backup)>();
        var createdDirectories = new List<string>();
        bool publishedApp = false;
        bool preserveBackups = false;
        try
        {
            Directory.CreateDirectory(pendingApp);
            File.WriteAllText(Path.Combine(pendingApp, Path.GetFileName(layoutPath)), layout);
            File.WriteAllText(Path.Combine(pendingApp, Path.GetFileName(sourcePath)), source);
            for (int i = 0; i < edits.Count; i++)
            {
                ApplicationFileEdit edit = edits[i];
                File.WriteAllText(Path.Combine(staging, i + ".new"), edit.Updated,
                    edit.Original is null ? new UTF8Encoding(false) : ReadProjectFileEncoding(edit.Path));
            }

            EnsureDirectory(Path.GetDirectoryName(directory)!);
            Directory.Move(pendingApp, directory);
            publishedApp = true;
            for (int i = 0; i < edits.Count; i++)
            {
                ApplicationFileEdit edit = edits[i];
                string pending = Path.Combine(staging, i + ".new");
                string? backup = null;
                if (edit.Original is null)
                {
                    File.Move(pending, edit.Path, overwrite: false);
                }
                else
                {
                    if (File.ReadAllText(edit.Path) != edit.Original)
                        throw new IOException($"Med ustvarjanjem aplikacije se je spremenila datoteka '{Path.GetFileName(edit.Path)}'.");
                    backup = Path.Combine(staging, i + ".backup");
                    File.Replace(pending, edit.Path, backup);
                }
                installedEdits.Add((edit, backup));
            }
        }
        catch (Exception original)
        {
            try
            {
                foreach ((ApplicationFileEdit edit, string? backup) in installedEdits.AsEnumerable().Reverse())
                {
                    if (File.ReadAllText(edit.Path) != edit.Updated)
                        throw new IOException($"Med obnovitvijo se je spremenila datoteka '{Path.GetFileName(edit.Path)}'.");
                    if (backup is null)
                        File.Delete(edit.Path);
                    else
                        File.Move(backup, edit.Path, overwrite: true);
                }
                if (publishedApp)
                {
                    if (File.ReadAllText(layoutPath) != layout || File.ReadAllText(sourcePath) != source)
                        throw new IOException("Med obnovitvijo sta se spremenili datoteki nove aplikacije.");
                    File.Delete(layoutPath);
                    File.Delete(sourcePath);
                    Directory.Delete(directory);
                }
                foreach (string parent in createdDirectories.AsEnumerable().Reverse())
                    Directory.Delete(parent);
            }
            catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
            {
                preserveBackups = true;
                throw new IOException($"Obnovitev projekta ni uspela. Obnovitvene datoteke: {staging}. {rollback.Message}", original);
            }
            throw;
        }
        finally
        {
            if (!preserveBackups && Directory.Exists(staging))
            {
                try { Directory.Delete(staging, recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }

        void EnsureDirectory(string parent)
        {
            if (Directory.Exists(parent))
                return;
            EnsureDirectory(Path.GetDirectoryName(parent)!);
            Directory.CreateDirectory(parent);
            createdDirectories.Add(parent);
        }
    }

    private static Encoding ReadProjectFileEncoding(string path)
    {
        using FileStream stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4];
        ReadOnlySpan<byte> prefix = header[..stream.ReadAtLeast(header, header.Length, false)];
        if (prefix.StartsWith(Encoding.UTF32.Preamble))
            return Encoding.UTF32;
        if (prefix.StartsWith(new byte[] { 0, 0, 254, 255 }))
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        if (prefix.StartsWith(Encoding.Unicode.Preamble))
            return Encoding.Unicode;
        if (prefix.StartsWith(Encoding.BigEndianUnicode.Preamble))
            return Encoding.BigEndianUnicode;
        return new UTF8Encoding(prefix.StartsWith(Encoding.UTF8.Preamble));
    }

    private static bool IsCreationError(Exception exception) => exception is IOException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or LanguageException or VisualMarkupException or NativeCompilationException;
}
