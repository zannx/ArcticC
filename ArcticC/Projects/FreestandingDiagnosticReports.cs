using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArcticC.Compiler;

namespace ArcticC.Projects;

internal enum FreestandingDiagnosticOutcome { GuestFault, TimedOut, EmulatorExited, Cancelled, GuestReady }
internal enum FreestandingDiagnosticLevel { Info, Warn, Error }

internal sealed record FreestandingDiagnosticLog(uint GuestTicks, FreestandingDiagnosticLevel Level, string Category, string Message);
internal sealed record FreestandingDiagnosticFault(int Vector, uint ErrorCode, uint InstructionPointer, uint StackPointer, uint Flags);
internal sealed record FreestandingDiagnosticEvidence(FreestandingDiagnosticOutcome Outcome, string Detail,
    IReadOnlyList<FreestandingDiagnosticLog> Logs, FreestandingDiagnosticFault? Fault = null, int? ExitCode = null,
    int? ProcessId = null, DateTimeOffset? StartTimeUtc = null, DateTimeOffset? ExitTimeUtc = null,
    IReadOnlyList<string>? LaunchArguments = null, bool SerialTruncated = false,
    [property: JsonIgnore] ReadOnlyMemory<byte> RawSerial = default);
internal sealed record FreestandingDiagnosticReport(string ReportPath, string ImageSha256, string SymbolSha256,
    uint EntryAddress, FreestandingDiagnosticEvidence Evidence, string ManifestSha256);
internal sealed record FreestandingDiagnosticLocation(string Path, string ArchivedPath, string Text, string Sha256, int Line, string? Function);

internal static class FreestandingDiagnosticReports
{
    private const int SchemaVersion = 1;
    private const int MaximumReportBytes = 8 * 1024 * 1024;
    private const int MaximumBootImageBytes = 64 * 1024 * 1024;
    private const int MaximumSymbolBytes = 64 * 1024 * 1024;
    private const int MaximumSerialBytes = 1024 * 1024;
    private const int MaximumSourceBytes = 4 * 1024 * 1024;
    private const int MaximumTotalSourceBytes = 32 * 1024 * 1024;
    private const int MaximumSources = 1024;
    private const string ReportName = "report.json";
    private const string ImageName = "kernel.bin";
    private const string SymbolsName = "kernel.symbols.elf";
    private const string SerialName = "serial.log";
    private static readonly JsonSerializerOptions ReportJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 12,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    internal static async Task<FreestandingDiagnosticReport> SaveAsync(string directory, FreestandingDebugPreview build,
        FreestandingDiagnosticEvidence evidence, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ValidateEvidence(evidence);
        VerifySerialEvidence(evidence, evidence.RawSerial.Span);
        string parent = ValidateDirectory(directory);
        if (build.Sources.Count is < 1 or > MaximumSources || build.Sources.Sum(source => (long)source.Bytes.Length) > MaximumTotalSourceBytes)
            throw Invalid("The debug build has an invalid number or size of source files.");

        var sourceEntries = build.Sources.Select(source => new ReportSource(source.Path, source.Sha256)).ToArray();
        var document = new ReportDocument(SchemaVersion, build.ImageSha256, build.SymbolSha256, build.EntryAddress,
            evidence.RawSerial.IsEmpty ? null : Sha256(evidence.RawSerial.Span), evidence, sourceEntries);
        ValidateDocument(document);
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(document, ReportJson);
        if (manifest.Length > MaximumReportBytes)
            throw Invalid("The diagnostics report exceeds the supported size.");

        string bundle = Path.Combine(parent, FormattableString.Invariant($"arcticc-diagnostic-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"));
        Directory.CreateDirectory(bundle);
        var created = new List<string>();
        try
        {
            string imagePath = Path.Combine(bundle, ImageName);
            string symbolPath = Path.Combine(bundle, SymbolsName);
            await CopyArtifactAsync(build.ImagePath, imagePath, MaximumBootImageBytes, created, token).ConfigureAwait(false);
            await CopyArtifactAsync(build.SymbolPath, symbolPath, MaximumSymbolBytes, created, token).ConfigureAwait(false);
            VerifyBuild(imagePath, symbolPath, document, token);

            for (int index = 0; index < build.Sources.Count; index++)
            {
                var source = build.Sources[index];
                CheckDigest(source.Bytes.Span, source.Sha256, "The archived source does not match the compiled source.");
                if (!string.Equals(DecodeSource(source.Bytes), source.Text, StringComparison.Ordinal))
                    throw Invalid("The archived source text does not match the compiler input.");
                await WriteNewAsync(Path.Combine(bundle, SourceName(index)), source.Bytes, created, token).ConfigureAwait(false);
            }
            if (!evidence.RawSerial.IsEmpty)
                await WriteNewAsync(Path.Combine(bundle, SerialName), evidence.RawSerial, created, token).ConfigureAwait(false);

            string reportPath = Path.Combine(bundle, ReportName);
            await WriteNewAsync(reportPath, manifest, created, token).ConfigureAwait(false);
            return ToReport(reportPath, document, evidence.RawSerial, Sha256(manifest));
        }
        catch
        {
            foreach (string file in created)
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            try { Directory.Delete(bundle); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    internal static async Task<FreestandingDiagnosticReport> OpenAsync(string reportPath, CancellationToken token = default) =>
        (await LoadAsync(reportPath, token).ConfigureAwait(false)).Report;

    internal static async Task<FreestandingDiagnosticLocation> ResolveAsync(FreestandingDiagnosticReport report,
        CancellationToken token = default, string? addr2linePath = null)
    {
        var archive = await LoadAsync(report.ReportPath, token).ConfigureAwait(false);
        if (!string.Equals(archive.Report.ManifestSha256, report.ManifestSha256, StringComparison.Ordinal))
            throw Invalid("The diagnostics report changed after it was opened.");
        if (archive.Report.Evidence.Fault is not { } fault)
            throw new InvalidOperationException("The selected report does not contain a guest exception address.");
        if (!archive.Image.LoadSegments.Any(segment => segment.Executable && fault.InstructionPointer >= segment.VirtualAddress &&
            (ulong)fault.InstructionPointer < (ulong)segment.VirtualAddress + segment.FileSize))
            throw Invalid("The guest exception address is outside the verified kernel image.");

        string folder = Path.GetDirectoryName(archive.Report.ReportPath)!;
        string symbols = Path.Combine(folder, SymbolsName);
        await using var symbolReader = OpenBoundedFile(symbols, MaximumSymbolBytes);
        if (!string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(symbolReader, token).ConfigureAwait(false)),
                archive.Report.SymbolSha256, StringComparison.Ordinal))
            throw Invalid("The kernel symbols changed after the report was opened.");

        var position = await FreestandingDiagnosticSymbolizer.ResolveAsync(symbols, fault.InstructionPointer, token, addr2linePath)
            .ConfigureAwait(false);
        int index = Array.FindIndex(archive.Sources, entry => SameSourcePath(entry.Path, position.Path));
        if (index < 0)
            throw Invalid("The exception address does not match a source file recorded in this build.");

        ReportSource source = archive.Sources[index];
        string archivedPath = Path.Combine(folder, SourceName(index));
        byte[] bytes = await ReadBytesAsync(archivedPath, MaximumSourceBytes, token).ConfigureAwait(false);
        CheckDigest(bytes, source.Sha256, "The archived source does not match the compiled source.");
        string text = DecodeSource(bytes);
        if (!HasSourceLine(text, position.Line))
            throw Invalid("The symbol line is outside the verified source file.");
        return new(source.Path, archivedPath, text, source.Sha256, position.Line, position.Function);
    }

    private static async Task<OpenedReport> LoadAsync(string reportPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path = Path.GetFullPath(reportPath);
        if (!string.Equals(Path.GetFileName(path), ReportName, StringComparison.OrdinalIgnoreCase))
            throw Invalid("Select report.json in an ArcticC diagnostics folder.");
        string folder = ValidateDirectory(Path.GetDirectoryName(path)!);
        byte[] manifest = await ReadBytesAsync(path, MaximumReportBytes, token).ConfigureAwait(false);
        ReportDocument document;
        try { document = JsonSerializer.Deserialize<ReportDocument>(manifest, ReportJson) ?? throw Invalid("The report is empty."); }
        catch (JsonException exception) { throw Invalid("The report has invalid JSON or metadata.", exception); }
        ValidateDocument(document);

        BootImageInspection image = VerifyBuild(Path.Combine(folder, ImageName), Path.Combine(folder, SymbolsName), document, token);
        long sourceBytes = 0;
        for (int index = 0; index < document.Sources.Length; index++)
        {
            string sourcePath = Path.Combine(folder, SourceName(index));
            int limit = (int)Math.Min(MaximumSourceBytes, MaximumTotalSourceBytes - sourceBytes);
            byte[] source = await ReadBytesAsync(sourcePath, limit, token).ConfigureAwait(false);
            CheckDigest(source, document.Sources[index].Sha256, "An archived source does not match its compiled digest.");
            sourceBytes += source.Length;
        }
        byte[] serial = [];
        if (document.SerialSha256 is { } serialSha256)
        {
            serial = await ReadBytesAsync(Path.Combine(folder, SerialName), MaximumSerialBytes, token).ConfigureAwait(false);
            CheckDigest(serial, serialSha256, "The raw serial evidence does not match the report.");
        }
        VerifySerialEvidence(document.Evidence, serial);
        return new(ToReport(path, document, serial, Sha256(manifest)), image, document.Sources);
    }

    private static void VerifySerialEvidence(FreestandingDiagnosticEvidence evidence, ReadOnlySpan<byte> raw)
    {
        var parsed = new FreestandingDiagnosticSerial();
        parsed.Observe(raw);
        if (!parsed.Logs.SequenceEqual(evidence.Logs) ||
            evidence.Outcome != FreestandingDiagnosticOutcome.Cancelled && parsed.Fault != evidence.Fault ||
            evidence.Outcome == FreestandingDiagnosticOutcome.GuestReady && !parsed.GuestReady)
            throw Invalid("The structured guest evidence does not match the raw serial capture.");
    }

    private static BootImageInspection VerifyBuild(string imagePath, string symbolPath, ReportDocument document, CancellationToken token)
    {
        using var imageReader = OpenBoundedFile(imagePath, MaximumBootImageBytes);
        using var symbolReader = OpenBoundedFile(symbolPath, MaximumSymbolBytes);
        BootImageInspection image = BootImageInspector.Inspect(imagePath, token);
        if (image.Format != BootImageFormat.Multiboot || image.EntryAddress != document.EntryAddress ||
            !string.Equals(image.Sha256, document.ImageSha256, StringComparison.Ordinal) || image.LoadSegments.Count != 1)
            throw Invalid("The boot image does not match the diagnostics build.");

        if (!string.Equals(Convert.ToHexString(SHA256.HashData(symbolReader)), document.SymbolSha256, StringComparison.Ordinal))
            throw Invalid("The kernel symbols do not match the diagnostics build.");

        var verified = new FreestandingDebugBuild(symbolPath);
        try { verified.VerifyArtifacts(imagePath, symbolPath, image.LoadSegments[0].VirtualAddress, image.EntryAddress); }
        catch (NativeCompilationException exception) { throw Invalid("The kernel image and symbols do not belong to the same build.", exception); }
        if (!string.Equals(verified.ImageSha256, document.ImageSha256, StringComparison.Ordinal) ||
            !string.Equals(verified.SymbolSha256, document.SymbolSha256, StringComparison.Ordinal))
            throw Invalid("The kernel image and symbols changed during verification.");
        return image;
    }

    private static void ValidateDocument(ReportDocument document)
    {
        if (document.SchemaVersion != SchemaVersion || !IsDigest(document.ImageSha256) || !IsDigest(document.SymbolSha256) ||
            (document.SerialSha256 is not null && !IsDigest(document.SerialSha256)) ||
            document.Sources is not { Length: >= 1 and <= MaximumSources } || document.Evidence is null)
            throw Invalid("The diagnostics report version or build identity is invalid.");

        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (ReportSource? source in document.Sources)
        {
            if (source is null || !IsDigest(source.Sha256) || !IsSourcePath(source.Path) || !paths.Add(SourceKey(source.Path)))
                throw Invalid("The report has an invalid or duplicate source entry.");
        }
        ValidateEvidence(document.Evidence);
    }

    private static void ValidateEvidence(FreestandingDiagnosticEvidence evidence)
    {
        if (!Enum.IsDefined(evidence.Outcome) || evidence.Detail is not { Length: > 0 and <= 4096 } ||
            evidence.Logs is not { Count: <= 2048 } || evidence.RawSerial.Length > MaximumSerialBytes ||
            (evidence.Fault is not null) != (evidence.Outcome == FreestandingDiagnosticOutcome.GuestFault) ||
            evidence.Fault is { Vector: < 0 or > 31 } || evidence.ProcessId is <= 0 ||
            evidence.StartTimeUtc > evidence.ExitTimeUtc ||
            evidence.LaunchArguments is { Count: > 128 })
            throw Invalid("The report contains invalid diagnostic evidence.");

        foreach (FreestandingDiagnosticLog? entry in evidence.Logs)
        {
            if (entry is null || !Enum.IsDefined(entry.Level) || entry.Category is not { Length: <= 1024 } ||
                entry.Message is not { Length: <= 8192 })
                throw Invalid("The report contains an invalid structured log entry.");
        }
        if (evidence.LaunchArguments?.Any(argument => argument is not { Length: <= 16384 } || argument.Contains('\0')) == true)
            throw Invalid("The report contains invalid emulator arguments.");
    }

    private static bool IsSourcePath(string? path)
    {
        if (path is not { Length: > 0 and <= 4096 } || path.Any(char.IsControl) ||
            !path.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase))
            return false;
        string normalized = path.Replace('\\', '/');
        int rootLength = normalized.StartsWith("//", StringComparison.Ordinal) ? 2 :
            normalized.StartsWith('/') ? 1 :
            normalized.Length >= 3 && char.IsAsciiLetter(normalized[0]) && normalized[1..3] == ":/" ? 3 : 0;
        return rootLength > 0 && normalized[rootLength..].Split('/').All(part => part.Length > 0 && part is not ("." or ".."));
    }

    private static string SourceKey(string path)
    {
        string key = path.Replace('\\', '/');
        return key.StartsWith("//", StringComparison.Ordinal) || key.Length >= 2 && key[1] == ':' ? key.ToUpperInvariant() : key;
    }

    private static bool SameSourcePath(string left, string right) =>
        string.Equals(SourceKey(left), SourceKey(right), StringComparison.Ordinal);

    private static bool HasSourceLine(string text, int line)
    {
        if (line < 1)
            return false;
        using var reader = new StringReader(text);
        for (int current = 1; current <= line; current++)
        {
            if (reader.ReadLine() is null)
                return false;
        }
        return true;
    }

    private static FreestandingDiagnosticReport ToReport(string path, ReportDocument document, ReadOnlyMemory<byte> serial,
        string manifestSha256)
    {
        FreestandingDiagnosticEvidence evidence = document.Evidence with
        {
            Logs = Array.AsReadOnly(document.Evidence.Logs.ToArray()),
            LaunchArguments = document.Evidence.LaunchArguments is { } args ? Array.AsReadOnly(args.ToArray()) : null,
            RawSerial = serial,
        };
        return new(path, document.ImageSha256, document.SymbolSha256, document.EntryAddress, evidence, manifestSha256);
    }

    private static string DecodeSource(ReadOnlyMemory<byte> data)
    {
        if (!MemoryMarshal.TryGetArray(data, out ArraySegment<byte> array) || array.Array is null)
            array = new(data.ToArray());
        using var reader = new StreamReader(new MemoryStream(array.Array!, array.Offset, array.Count, writable: false),
            Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static async Task CopyArtifactAsync(string input, string output, int limit, List<string> created, CancellationToken token)
    {
        await using var source = OpenBoundedFile(input, limit);
        await using var target = OpenNew(output, created);
        await source.CopyToAsync(target, token).ConfigureAwait(false);
        if (target.Length > limit)
            throw Invalid("A debug build artifact exceeds the supported size.");
    }

    private static async Task WriteNewAsync(string path, ReadOnlyMemory<byte> data, List<string> created, CancellationToken token)
    {
        await using var stream = OpenNew(path, created);
        await stream.WriteAsync(data, token).ConfigureAwait(false);
    }

    private static FileStream OpenNew(string path, List<string> created)
    {
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        created.Add(path);
        return stream;
    }

    private static async Task<byte[]> ReadBytesAsync(string path, int limit, CancellationToken token)
    {
        await using var file = OpenBoundedFile(path, limit);
        var bytes = new byte[(int)file.Length];
        await file.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return bytes;
    }

    private static FileStream OpenBoundedFile(string path, int limit)
    {
        CheckLocalPath(path);
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
            new FileInfo(path).Length > limit)
            throw Invalid("A diagnostics artifact is too large or is not a regular local file.");
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
        if (file.Length <= limit)
            return file;
        file.Dispose();
        throw Invalid("A diagnostics artifact exceeds the supported size.");
    }

    private static string ValidateDirectory(string path)
    {
        string fullPath = Path.GetFullPath(path);
        CheckLocalPath(fullPath);
        for (var directory = new DirectoryInfo(fullPath); directory is not null; directory = directory.Parent)
        {
            if ((directory.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != FileAttributes.Directory)
                throw Invalid("The diagnostics folder must be a regular local directory.");
        }
        return fullPath;
    }

    private static void CheckLocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || OperatingSystem.IsWindows() &&
            (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path.IndexOf(':', 2) >= 0))
            throw Invalid("Use a regular local path for diagnostics.");
    }

    private static string SourceName(int index) => FormattableString.Invariant($"source-{index + 1:D4}.arcticc");
    private static bool IsDigest(string? digest) => digest is { Length: 64 } && digest.All(ch => ch is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static void CheckDigest(ReadOnlySpan<byte> bytes, string digest, string message)
    {
        if (!string.Equals(Sha256(bytes), digest, StringComparison.Ordinal))
            throw Invalid(message);
    }

    private static InvalidDataException Invalid(string message, Exception? inner = null) => new(message, inner);
    private sealed record ReportSource(string Path, string Sha256);
    private sealed record ReportDocument(int SchemaVersion, string ImageSha256, string SymbolSha256, uint EntryAddress,
        string? SerialSha256, FreestandingDiagnosticEvidence Evidence, ReportSource[] Sources);
    private sealed record OpenedReport(FreestandingDiagnosticReport Report, BootImageInspection Image, ReportSource[] Sources);
}
