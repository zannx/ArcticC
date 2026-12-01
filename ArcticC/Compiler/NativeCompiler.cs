using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Compiler;

internal sealed class NativeCompilationException(string message) : Exception(message);

internal enum CompilationTarget
{
    Native,
    Freestanding,
}

internal static class NativeCompiler
{
    private const string RuntimeResource = "ArcticC.Compiler.NativeRuntime.c";
    private const string CollectionsResource = "ArcticC.Compiler.NativeCollections.c";
    private const string FileSystemResource = "ArcticC.Compiler.NativeFileSystem.c";
    private const string MemoryResource = "ArcticC.Compiler.NativeMemory.c";
    private const string BootObject = "kernel.o";
    private static readonly TimeSpan CompilerTimeout = TimeSpan.FromSeconds(60);

    internal static string Compile(
        string sourcePath, string? outputPath, string? gccPath, CompilationTarget target)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            throw new NativeCompilationException("Native compilation is supported on Windows and Linux.");

        string source = Path.GetFullPath(sourcePath);
        bool freestanding = target == CompilationTarget.Freestanding;
        string output = ResolveOutput(source, outputPath, freestanding);
        if (File.Exists(output) || Directory.Exists(output))
            throw ExistingOutput(output);

        string outputDirectory = Path.GetDirectoryName(output)!;
        if (!Directory.Exists(outputDirectory))
            throw new NativeCompilationException($"The output directory does not exist: '{outputDirectory}'.");

        string text = File.ReadAllText(source);
        IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize(text, source));
        string loweredCode = freestanding
            ? FreestandingEmitter.Emit(program)
            : CEmitter.Emit(ModuleLoader.Expand(program, source), source);
        string gcc = ResolveGcc(gccPath);
        string workspace = Directory.CreateTempSubdirectory("arcticc-native-").FullName;
        string inputName = freestanding ? "kernel.s" : "program.c";
        string inputPath = Path.Combine(workspace, inputName);
        string binaryName = freestanding ? "kernel.bin" : (OperatingSystem.IsWindows() ? "program.exe" : "program");
        string binaryPath = Path.Combine(workspace, binaryName);
        try
        {
            string gccTarget = RunTool(gcc, workspace, "GCC", "-dumpmachine").Trim();
            string expectedTarget = OperatingSystem.IsWindows() ? "mingw" : "linux";
            if (!gccTarget.Contains(expectedTarget, StringComparison.OrdinalIgnoreCase))
                throw new NativeCompilationException($"GCC target '{gccTarget}' cannot produce an executable on this platform.");
            if (freestanding && !IsX86Gcc(gccTarget))
                throw new NativeCompilationException($"Freestanding compilation requires x86 GCC, but the selected target is '{gccTarget}'.");

            WriteCompilerInput(inputPath, loweredCode, freestanding);

            if (freestanding)
                BuildBootImage(gcc, workspace, inputName, binaryName, binaryPath);
            else
            {
                if (OperatingSystem.IsWindows())
                {
                    RunTool(
                        gcc, workspace, "GCC", "-std=c11", "-O2", "-static", "-municode",
                        inputName, "-o", binaryName, "-lm");
                }
                else
                {
                    RunTool(
                        gcc, workspace, "GCC", "-std=c11", "-O2", "-static",
                        inputName, "-o", binaryName, "-lm");
                }
                VerifyExecutable(binaryPath);
            }

            Publish(binaryPath, output, outputDirectory, executable: !freestanding);
            return output;
        }
        finally
        {
            DeleteTemporaryFile(inputPath);
            DeleteTemporaryFile(binaryPath);
            if (freestanding)
                DeleteTemporaryFile(Path.Combine(workspace, BootObject));
            // GCC may have left other files after a failure. Never delete those recursively.
            try { Directory.Delete(workspace); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void WriteCompilerInput(string path, string code, bool freestanding)
    {
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew), new UTF8Encoding(false));
        if (!freestanding)
        {
            WriteBundledSource(output, RuntimeResource, "native runtime");
            WriteBundledSource(output, CollectionsResource, "native collections runtime");
            WriteBundledSource(output, FileSystemResource, "native filesystem runtime");
            WriteBundledSource(output, MemoryResource, "native memory runtime");
        }

        output.Write(code);
    }

    private static void WriteBundledSource(StreamWriter output, string resourceName, string description)
    {
        using Stream resource = typeof(NativeCompiler).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new NativeCompilationException($"The bundled {description} is missing.");
        using var source = new StreamReader(resource, Encoding.UTF8);
        output.WriteLine(source.ReadToEnd());
    }

    private static void BuildBootImage(
        string gcc, string workspace, string inputName, string outputName, string imagePath)
    {
        string reportedObjcopy = RunTool(gcc, workspace, "GCC", "-m32", "-print-prog-name=objcopy").Trim();
        string gccDirectory = Path.GetDirectoryName(gcc)!;
        string name = OperatingSystem.IsWindows() ? "objcopy.exe" : "objcopy";
        string alongside = Path.Combine(gccDirectory, name);
        string? reportedPath = string.IsNullOrEmpty(reportedObjcopy) ? null : Path.GetFullPath(reportedObjcopy, gccDirectory);
        string? objcopy = File.Exists(alongside) ? alongside
            : File.Exists(reportedPath) ? reportedPath
            : FindOnPath(name);
        if (objcopy is null)
            throw new NativeCompilationException("GNU objcopy was not found. Install the binutils that accompany the selected GCC.");

        RunTool(gcc, workspace, "GCC", "-m32", "-x", "assembler", "-c", inputName, "-o", BootObject);
        RunTool(objcopy, workspace, "objcopy", "-j", ".text", "-O", "binary", BootObject, outputName);
        VerifyBootImage(imagePath);
    }

    private static bool IsX86Gcc(string gccTarget)
    {
        string architecture = gccTarget.Split('-', 2)[0].ToLowerInvariant();
        return architecture is "x86_64" or "i386" or "i486" or "i586" or "i686";
    }

    private static string ResolveOutput(string source, string? outputPath, bool freestanding)
    {
        string? extension = freestanding ? ".bin" : (OperatingSystem.IsWindows() ? ".exe" : null);
        string output = outputPath is null
            ? Path.ChangeExtension(source, extension)
            : Path.GetFullPath(outputPath);

        if (OperatingSystem.IsWindows())
        {
            string filename = Path.GetFileName(output);
            if (output.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                output.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                IsWindowsDeviceName(filename))
                throw new NativeCompilationException("The output must name a regular Windows file.");
        }

        if (extension is not null && !Path.GetExtension(output).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new NativeCompilationException($"The output filename must have a {extension} extension for this target.");

        return output;
    }

    private static bool IsWindowsDeviceName(string filename)
    {
        string name = filename.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" ||
            (name.Length == 4 &&
             (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) &&
             "123456789¹²³".Contains(name[3]));
    }

    private static string ResolveGcc(string? gccPath)
    {
        if (gccPath is not null)
        {
            string compiler = Path.GetFullPath(gccPath);
            if (!File.Exists(compiler))
                throw new NativeCompilationException($"GCC was not found at '{compiler}'.");
            return compiler;
        }

        bool windows = OperatingSystem.IsWindows();
        string name = windows ? "gcc.exe" : "gcc";
        if (FindOnPath(name) is { } fromPath)
            return fromPath;

        if (windows)
        {
            string drive = Path.GetPathRoot(Environment.SystemDirectory)!;
            foreach (string toolchain in new[] { "ucrt64", "mingw64" })
            {
                string compiler = Path.Combine(drive, "msys64", toolchain, "bin", name);
                if (File.Exists(compiler))
                    return compiler;
            }
        }

        throw new NativeCompilationException("GCC was not found. Put a trusted GCC toolchain on PATH or specify its executable with --gcc.");
    }

    private static string? FindOnPath(string name)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = entry.Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;

            string candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string RunTool(string executable, string workspace, string toolName, params string[] args)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workspace,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);

        start.Environment["PATH"] = Path.GetDirectoryName(executable) + Path.PathSeparator + start.Environment["PATH"];
        start.Environment["TMP"] = workspace;
        start.Environment["TEMP"] = workspace;
        start.Environment["TMPDIR"] = workspace;
        foreach (string key in new[] { "GCC_EXEC_PREFIX", "COMPILER_PATH", "LIBRARY_PATH", "CPATH", "C_INCLUDE_PATH" })
            start.Environment.Remove(key);

        using Process process = Process.Start(start)
            ?? throw new NativeCompilationException($"Could not start {toolName}.");
        using var timeout = new CancellationTokenSource(CompilerTimeout);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            Task.WhenAll(stdout, stderr).WaitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            throw new NativeCompilationException($"{toolName} timed out.");
        }

        if (process.ExitCode != 0)
        {
            string diagnostic = stderr.Result.Trim();
            if (diagnostic.Length == 0)
                diagnostic = stdout.Result.Trim();
            throw new NativeCompilationException($"{toolName} failed (exit code {process.ExitCode}).{Environment.NewLine}{diagnostic}".TrimEnd());
        }

        return stdout.Result;
    }

    private static void VerifyExecutable(string binary)
    {
        using var file = File.OpenRead(binary);
        byte[] expected = OperatingSystem.IsWindows() ? "MZ"u8.ToArray() : [0x7f, (byte)'E', (byte)'L', (byte)'F'];
        Span<byte> actual = stackalloc byte[expected.Length];
        if (file.ReadAtLeast(actual, actual.Length, throwOnEndOfStream: false) != expected.Length ||
            !actual.SequenceEqual(expected))
            throw new NativeCompilationException("GCC did not produce the expected native executable.");
    }

    private static void VerifyBootImage(string image)
    {
        using FileStream file = File.OpenRead(image);
        Span<byte> header = stackalloc byte[32];
        if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length)
            throw new NativeCompilationException("The freestanding boot image is missing its Multiboot header.");

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        uint checksum = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        uint headerAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
        uint loadAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
        uint entryAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[28..]);
        if (magic != 0x1BADB002 || flags != 0x10000 || unchecked(magic + flags + checksum) != 0 ||
            headerAddress != 0x100000 || loadAddress != headerAddress ||
            entryAddress < loadAddress + header.Length || entryAddress - loadAddress >= file.Length)
            throw new NativeCompilationException("The freestanding boot image has an invalid Multiboot header.");
    }

    private static void Publish(string binary, string output, string directory, bool executable)
    {
        // Stage beside the target so moving the finished file never crosses volumes.
        string staging = Path.Combine(directory, $".arcticc-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var copy = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using FileStream original = File.OpenRead(binary);
                original.CopyTo(copy);
            }

            if (executable && !OperatingSystem.IsWindows())
                File.SetUnixFileMode(staging, File.GetUnixFileMode(binary));

            try { File.Move(staging, output, overwrite: false); }
            catch (IOException) when (File.Exists(output) || Directory.Exists(output))
            {
                throw ExistingOutput(output);
            }
            created = false;
        }
        finally
        {
            if (created)
                DeleteTemporaryFile(staging);
        }
    }

    private static NativeCompilationException ExistingOutput(string output) =>
        new($"The output already exists: '{output}'. Choose a new filename; existing files are never overwritten.");

    private static void DeleteTemporaryFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
