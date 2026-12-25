using System.Security.Cryptography;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Compiler;

internal static partial class NativeCompiler
{
    private static void BuildIncremental(string gcc, string workspace, string runtime, string source,
        IReadOnlyList<Statement> program, bool debug, List<string> flags, List<string> link,
        CancellationToken cancellationToken, Action<string>? report)
    {
        IReadOnlyList<CEmitter.Unit> units = CEmitter.EmitUnits(program, source, debug);
        var objects = new List<string>();
        const string header = "runtime.h", unit = "unit.c", expanded = "unit.i";
        int reused = 0;
        string PathInBuild(string file) => Path.Combine(workspace, file);
        flags.Add("-DARCTICC_INCREMENTAL");
        NativeObjectCache? cache = NativeObjectCache.Open();
        string? identity = null;
        if (cache is not null)
        {
            try
            {
                identity = FingerprintCompiler(gcc, workspace, flags, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NativeCompilationException)
            {
                // A wrapper may compile successfully but not support GCC's tool queries.
            }
        }
        if (identity is null)
            report?.Invoke("Incremental cache unavailable. Rebuilding all objects.");
        string configuration = NativeObjectCache.Hash(gcc, string.Join('\0', flags));

        void CompileObject(string input, string name)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string obj = $"part{objects.Count}.o";
            objects.Add(obj);

            // Hash the *actual* input to cc1, including system headers, feature macros,
            // source locations and any dependency layout constants emitted by CEmitter.
            RunTool(gcc, workspace, "GCC", cancellationToken, [.. flags, "-E", input, "-o", expanded]);
            string? slot = null;
            byte[]? key = null;
            if (identity is not null)
            {
                // Keep one generation per build configuration. Different cross
                // compilers and runtime feature sets must not evict each other.
                string owner = name == "runtime" ? HashFile(PathInBuild(runtime)) : source;
                slot = NativeObjectCache.Hash(owner, name, configuration);
                key = SHA256.HashData(Encoding.UTF8.GetBytes(slot + identity + HashFile(PathInBuild(expanded))));
                if (cache!.Read(slot, key) is { } bytes)
                {
                    File.WriteAllBytes(PathInBuild(obj), bytes);
                    reused++;
                    report?.Invoke($"Reused object: {name}");
                    return;
                }
            }

            RunTool(gcc, workspace, "GCC", cancellationToken, [.. flags, "-c", expanded, "-o", obj]);
            if (key is not null)
                cache!.Store(slot!, key, PathInBuild(obj));
            report?.Invoke($"Compiled object: {name}");
        }

        try
        {
            using (var writer = new StreamWriter(PathInBuild(header), false, new UTF8Encoding(false)))
                WriteBundledSource(writer, RuntimeResource, "native runtime interface");
            CompileObject(runtime, "runtime");
            foreach (CEmitter.Unit part in units)
            {
                File.WriteAllText(PathInBuild(unit), "#define ARCTICC_MODULE_UNIT\n#include \"runtime.h\"\n" + part.Code);
                CompileObject(unit, part.Name);
            }
            // Never reuse a final executable. Link only this invocation's current object
            // list, preserving target-specific libraries and the normal validation path.
            RunTool(gcc, workspace, "GCC", cancellationToken, [.. flags, .. objects, .. link]);
            report?.Invoke($"Incremental: compiled {objects.Count - reused}, reused {reused}, linked {objects.Count}.");
        }
        finally
        {
            DeleteTemporaryFile(PathInBuild(header));
            DeleteTemporaryFile(PathInBuild(unit));
            DeleteTemporaryFile(PathInBuild(expanded));
            foreach (string obj in objects)
                DeleteTemporaryFile(PathInBuild(obj));
        }
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string? FingerprintCompiler(string gcc, string workspace, List<string> flags,
        CancellationToken cancellationToken)
    {
        string Query(string arg) => RunTool(gcc, workspace, "GCC", cancellationToken, [.. flags, arg]).Trim();
        List<string> parts = [
            typeof(NativeCompiler).Module.ModuleVersionId.ToString(),
            gcc, HashFile(gcc), Query("-dumpmachine"), Query("-dumpspecs"),
            Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH") ?? ""
        ];
        foreach (string tool in new[] { "cc1", "as" })
        {
            string name = Query($"-print-prog-name={tool}");
            if (!Path.IsPathFullyQualified(name))
            {
                if (name != tool && name != tool + ".exe")
                    return null;
                // RunTool prepends GCC's directory to PATH.
                if (OperatingSystem.IsWindows() && !name.EndsWith(".exe", StringComparison.Ordinal))
                    name += ".exe";
                string adjacent = Path.Combine(Path.GetDirectoryName(gcc)!, name);
                name = File.Exists(adjacent) ? adjacent : FindOnPath(name) ?? "";
            }
            if (!File.Exists(name))
                return null;
            parts.Add(name);
            parts.Add(HashFile(name));
        }
        return NativeObjectCache.Hash([.. parts]);
    }
}

// Build artifacts are never loaded from a checkout. This is a private per-user
// cache like the user's toolchain, not a transport for sharing untrusted binaries.
internal sealed class NativeObjectCache
{
    private const int MaxBytes = 64 * 1024 * 1024;
    private readonly string _directory;

    internal NativeObjectCache(string directory) => _directory = directory;

    internal static NativeObjectCache? Open()
    {
        string path = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathFullyQualified(path))
            return null;
        try
        {
            foreach (string name in new[] { "ArcticC", "incremental-v1" })
            {
                path = Path.Combine(path, name);
                if (OperatingSystem.IsWindows())
                    Directory.CreateDirectory(path);
                else
                {
                    Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    if ((File.GetUnixFileMode(path) & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
                        return null;
                }
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    return null;
            }
            return new NativeObjectCache(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string Hash(params string[] parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parts))));

    private static byte[] Checksum(byte[] key, byte[] payload)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(key);
        hash.AppendData(payload);
        return hash.GetHashAndReset();
    }

    internal byte[]? Read(string slot, byte[] key)
    {
        string path = Path.Combine(_directory, slot + ".cache");
        try
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            long count = file.Length - SHA256.HashSizeInBytes;
            if (count is <= 0 or > MaxBytes)
                return null;
            Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
            file.ReadExactly(expected);
            byte[] payload = new byte[count];
            file.ReadExactly(payload);
            return expected.SequenceEqual(Checksum(key, payload)) ? payload : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal void Store(string slot, byte[] key, string obj)
    {
        string temporary = Path.Combine(_directory, Path.GetRandomFileName());
        bool created = false;
        try
        {
            if (new FileInfo(obj).Length is <= 0 or > MaxBytes)
                return;
            byte[] payload = File.ReadAllBytes(obj);
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                file.Write(Checksum(key, payload));
                file.Write(payload);
            }
            File.Move(temporary, Path.Combine(_directory, slot + ".cache"), overwrite: true);
            created = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cache writes are best effort. The linker always uses the private workspace.
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
