using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingDiagnosticReportTests
{
    [KernelToolsFact]
    public async Task ReopensRelocatedReportAndResolvesTheExactArchivedImportedSource()
    {
        using var root = new TestDirectory();
        FreestandingDebugPreview build = BuildProject(root.Path);
        var source = Assert.Single(build.Sources, item => Path.GetFileName(item.Path) == "fault.arcticc");
        uint address = await SymbolAddressAsync(build.SymbolPath);
        FreestandingDiagnosticEvidence evidence = FaultEvidence(address);
        File.Delete(source.Path); // Save with only the compiler's exact original bytes available.

        FreestandingDiagnosticReport saved = await FreestandingDiagnosticReports.SaveAsync(root.Path, build, evidence);
        string relocated = Directory.CreateDirectory(Path.Combine(root.Path, "copied report with spaces")).FullName;
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(saved.ReportPath)!))
            File.Copy(file, Path.Combine(relocated, Path.GetFileName(file)));
        File.Delete(build.SymbolPath);
        File.Delete(build.ImagePath);
        FreestandingDiagnosticReport reopened = await FreestandingDiagnosticReports.OpenAsync(Path.Combine(relocated, "report.json"));

        Assert.Equal(saved.ManifestSha256, reopened.ManifestSha256);
        Assert.Equal(build.ImageSha256, reopened.ImageSha256);
        Assert.Equal(build.SymbolSha256, reopened.SymbolSha256);
        Assert.Equal(evidence.RawSerial.ToArray(), reopened.Evidence.RawSerial.ToArray());
        Assert.Equal(evidence.Logs.ToArray(), reopened.Evidence.Logs.ToArray());
        Assert.Equal(evidence.Fault, reopened.Evidence.Fault);
        Assert.Equal(new[] { "-m", "32M", "-smp", "1" }, reopened.Evidence.LaunchArguments);

        FreestandingDiagnosticLocation location = await FreestandingDiagnosticReports.ResolveAsync(reopened,
            addr2linePath: ToolFromGcc("addr2line"));
        Assert.Equal(2, location.Line);
        Assert.Equal(source.Path, location.Path);
        Assert.Equal(source.Text, location.Text);
        Assert.Equal(source.Sha256, location.Sha256);
        Assert.Contains("ReportTarget", location.Function, StringComparison.Ordinal);
        Assert.Equal(source.Bytes.ToArray(), File.ReadAllBytes(location.ArchivedPath));
        Assert.Equal(relocated, Path.GetDirectoryName(location.ArchivedPath));
    }

    [KernelToolsFact]
    public async Task OpensNonFaultReportsAndRechecksArtifactsWhenResolving()
    {
        using var root = new TestDirectory();
        FreestandingDebugPreview build = BuildProject(root.Path);
        var timeout = new FreestandingDiagnosticEvidence(FreestandingDiagnosticOutcome.TimedOut, "The guest timed out.", []);
        FreestandingDiagnosticReport timedOut = await FreestandingDiagnosticReports.SaveAsync(root.Path, build, timeout);
        FreestandingDiagnosticReport read = await FreestandingDiagnosticReports.OpenAsync(timedOut.ReportPath);
        Assert.Equal(FreestandingDiagnosticOutcome.TimedOut, read.Evidence.Outcome);
        Assert.Empty(read.Evidence.RawSerial.ToArray());
        await Assert.ThrowsAsync<InvalidOperationException>(() => FreestandingDiagnosticReports.ResolveAsync(read));

        FreestandingDiagnosticReport fault = await FreestandingDiagnosticReports.SaveAsync(root.Path, build, FaultEvidence(0));
        var outside = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.ResolveAsync(fault));
        Assert.Contains("outside the verified kernel", outside.Message);

        string source = Path.Combine(Path.GetDirectoryName(fault.ReportPath)!, "source-0002.arcticc");
        await File.AppendAllTextAsync(source, "\n// invalid replacement");
        var changed = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.ResolveAsync(fault));
        Assert.Contains("archived source", changed.Message);
    }

    [KernelToolsFact]
    public async Task RejectsCorruptedArtifactsAndSymbolsFromADifferentBuildEvenWhenRehashed()
    {
        using var root = new TestDirectory();
        FreestandingDebugPreview build = BuildProject(root.Path);

        foreach (string artifact in new[] { "kernel.bin", "kernel.symbols.elf", "serial.log", "source-0002.arcticc" })
        {
            FreestandingDiagnosticReport saved = await FreestandingDiagnosticReports.SaveAsync(root.Path, build, FaultEvidence(0));
            string path = Path.Combine(Path.GetDirectoryName(saved.ReportPath)!, artifact);
            byte[] data = await File.ReadAllBytesAsync(path);
            data[^1] ^= 0x7f;
            await File.WriteAllBytesAsync(path, data);
            await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.OpenAsync(saved.ReportPath));
        }

        FreestandingDebugPreview other = BuildProject(Directory.CreateDirectory(Path.Combine(root.Path, "other build")).FullName, 43);
        FreestandingDiagnosticReport mismatched = await FreestandingDiagnosticReports.SaveAsync(root.Path, build, FaultEvidence(0));
        string otherSymbols = Path.Combine(Path.GetDirectoryName(mismatched.ReportPath)!, "kernel.symbols.elf");
        File.Copy(other.SymbolPath, otherSymbols, overwrite: true);
        JsonNode altered = JsonNode.Parse(await File.ReadAllTextAsync(mismatched.ReportPath))!;
        altered["symbolSha256"] = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(otherSymbols)));
        await File.WriteAllTextAsync(mismatched.ReportPath, altered.ToJsonString());

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.OpenAsync(mismatched.ReportPath));
        Assert.Contains("same build", error.Message);
    }

    [KernelToolsFact]
    public async Task RejectsEditedFaultRegistersEvenWhenTheNewAddressIsInsideTheVerifiedBuild()
    {
        using var root = new TestDirectory();
        FreestandingDebugPreview build = BuildProject(root.Path);
        uint address = build.EntryAddress;
        uint editedAddress = checked(address + 1);
        Assert.Contains(BootImageInspector.Inspect(build.ImagePath).LoadSegments, segment =>
            segment.Executable && editedAddress >= segment.VirtualAddress &&
            (ulong)editedAddress < (ulong)segment.VirtualAddress + segment.FileSize);
        FreestandingDiagnosticReport saved = await FreestandingDiagnosticReports.SaveAsync(root.Path, build, FaultEvidence(address));
        JsonNode altered = JsonNode.Parse(await File.ReadAllTextAsync(saved.ReportPath))!;
        altered["evidence"]!["fault"]!["instructionPointer"] = editedAddress;
        await File.WriteAllTextAsync(saved.ReportPath, altered.ToJsonString());

        var mismatch = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.OpenAsync(saved.ReportPath));
        Assert.Contains("raw serial capture", mismatch.Message);
    }

    [Fact]
    public async Task RejectsTraversalAndDuplicateOrMissingReportMetadataBeforeOpeningArtifacts()
    {
        using var root = new TestDirectory();
        string reportPath = Path.Combine(root.Path, "report.json");
        string digest = new('A', 64);
        string withTraversal = $$"""
            {"schemaVersion":1,"imageSha256":"{{digest}}","symbolSha256":"{{digest}}","entryAddress":1048576,
             "serialSha256":null,"evidence":{"outcome":"TimedOut","detail":"timeout","logs":[]},
             "sources":[{"path":"../escape.arcticc","sha256":"{{digest}}"}]}
            """;
        await File.WriteAllTextAsync(reportPath, withTraversal);
        var traversal = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.OpenAsync(reportPath));
        Assert.Contains("invalid or duplicate source entry", traversal.Message);

        await File.WriteAllTextAsync(reportPath, withTraversal.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1"));
        var duplicate = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.OpenAsync(reportPath));
        Assert.Contains("invalid JSON or metadata", duplicate.Message);

        await File.WriteAllTextAsync(reportPath, withTraversal.Replace("\"entryAddress\":1048576,", ""));
        var missing = await Assert.ThrowsAsync<InvalidDataException>(() => FreestandingDiagnosticReports.OpenAsync(reportPath));
        Assert.Contains("invalid JSON or metadata", missing.Message);
    }

    private static FreestandingDiagnosticEvidence FaultEvidence(uint address)
    {
        const string category = "jedro";
        const string message = "Napačna pot č";
        string raw = FormattableString.Invariant(
            $"ACLOG1 2 ERROR {Convert.ToHexString(Encoding.UTF8.GetBytes(category))} {Convert.ToHexString(Encoding.UTF8.GetBytes(message))}\nACFAULT1 6 00000000 {address:X8} 00001234 00000200\n");
        return new(FreestandingDiagnosticOutcome.GuestFault, "#UD", [new(2, FreestandingDiagnosticLevel.Error, category, message)],
            new(6, 0, address, 0x1234, 0x200), ExitCode: 0, ProcessId: 123,
            StartTimeUtc: DateTimeOffset.UnixEpoch, ExitTimeUtc: DateTimeOffset.UnixEpoch.AddSeconds(1),
            LaunchArguments: ["-m", "32M", "-smp", "1"], RawSerial: Encoding.ASCII.GetBytes(raw));
    }

    private static FreestandingDebugPreview BuildProject(string root, int result = 42)
    {
        File.WriteAllText(Path.Combine(root, "arcticc.json"), """{"target":"freestanding","dependencies":{}}""");
        File.WriteAllText(Path.Combine(root, "main.arcticc"), """
            import "fault.arcticc" as faults;
            print(faults.ReportTarget());
            """);
        File.WriteAllText(Path.Combine(root, "fault.arcticc"), $$"""
            ° imported source with non-ASCII č °
            export func ReportTarget() {
                return {{result}};
            }
            """, Encoding.Unicode);
        string output = Directory.CreateDirectory(Path.Combine(root, "compiler output")).FullName;
        return FreestandingProjectImage.BuildDebugPreview(root, output, CancellationToken.None,
            Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC"));
    }

    private static async Task<uint> SymbolAddressAsync(string path)
    {
        var start = new ProcessStartInfo(ToolFromGcc("nm"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        Assert.Equal(0, process.ExitCode);
        string[] symbol = Assert.Single((await stdout).Split('\n'),
            line => line.Contains(" T arcticc_", StringComparison.Ordinal) &&
                line.TrimEnd().EndsWith("ReportTarget", StringComparison.Ordinal)).Split(' ');
        return uint.Parse(symbol[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    }

    private static string ToolFromGcc(string name) =>
        Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")) ?? "",
            OperatingSystem.IsWindows() ? name + ".exe" : name);

    private sealed class KernelToolsFactAttribute : FactAttribute
    {
        public KernelToolsFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")) ||
                !File.Exists(ToolFromGcc("nm")) || !File.Exists(ToolFromGcc("addr2line")))
                Skip = "Set ARCTICC_TEST_GCC to a GCC with nm and addr2line beside it.";
        }
    }

    private sealed class TestDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-report-test-");
        internal string Path => root.FullName;
        public void Dispose() => root.Delete(recursive: true);
    }
}
