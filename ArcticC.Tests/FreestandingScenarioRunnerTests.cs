using System.Text;
using System.Text.Json;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingScenarioRunnerTests
{
    [Theory]
    [InlineData("""{"storage":true,"storage":false,"cases":[]}""", "duplicate property")]
    [InlineData("""{"executable":"arbitrary","cases":[]}""", "Unexpected")]
    [InlineData("""{"storage":"existing-disk.img","cases":[]}""", "must be a boolean")]
    [InlineData("""{"cases":[]}""", "must be an array")]
    [InlineData("""{"cases":[{"name":"Boot","restartBefore":true,"expectSerial":["GUI ready"]}]}""", "first case")]
    [InlineData("""{"cases":[{"name":"Boot","inputs":[{"click":[1024,10]}],"expectSerial":["GUI ready"]}]}""", "inside the guest framebuffer")]
    [InlineData("""{"cases":[{"name":"Boot","inputs":[{"keys":["F12"]}],"expectSerial":["GUI ready"]}]}""", "unsupported guest key")]
    [InlineData("""{"cases":[{"name":"Boot","inputs":[{"keys":["Enter"],"click":[4,4]}],"expectSerial":["GUI ready"]}]}""", "exactly one")]
    [InlineData("""{"cases":[{"name":"Boot","expectSerial":["incomplete\nline"]}]}""", "one complete")]
    [InlineData("""{"cases":[{"name":"Boot","expectSerial":["GUI ready"]},{"name":"boot","expectSerial":["other"]}]}""", "unique")]
    public async Task InvalidPlanCreatesNoEvidenceDirectory(string manifest, string error)
    {
        using var directories = new TestDirectories();
        File.WriteAllText(directories.Manifest, manifest);

        InvalidDataException failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            FreestandingScenarioRunner.RunAsync(directories.Project.FullName, directories.Evidence.FullName, CancellationToken.None));

        Assert.Contains(error, failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(directories.Evidence.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task SetupFailurePersistsEvidenceMetadataWithEveryCaseSkipped()
    {
        using var directories = new TestDirectories();
        const string manifest = """
            {"storage":true,"cases":[{"name":"Boot","expectSerial":["GUI ready"]},
            {"name":"Enter text","inputs":[{"keys":["č","Enter"]}],"expectSerial":["typed č"]},
            {"name":"Reboot","restartBefore":true,"expectSerial":["GUI ready"]}]}
            """;
        File.WriteAllText(directories.Manifest, manifest, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        // The fixture omits arcticc.json. It cannot reach a QEMU start even with a real QEMU installed.
        FreestandingScenarioRunResult result = await FreestandingScenarioRunner.RunAsync(directories.Project.FullName,
            directories.Evidence.FullName, CancellationToken.None);

        Assert.Null(result.ImageSha256);
        Assert.False(result.Cancelled);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure));
        Assert.Equal(3, result.Cases.Count);
        Assert.All(result.Cases, row =>
        {
            Assert.Equal(FreestandingScenarioVerdict.Skipped, row.Verdict);
            Assert.Null(row.SerialPath);
            Assert.Null(row.ScreenshotPath);
        });
        Assert.Single(Directory.EnumerateFiles(result.DirectoryPath));
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(result.ReportPath));
        JsonElement report = document.RootElement;
        Assert.Equal(1, report.GetProperty("schemaVersion").GetInt32());
        Assert.True(report.GetProperty("storage").GetBoolean());
        Assert.Equal(0, report.GetProperty("boots").GetArrayLength());
        Assert.Equal("SKIPPED", report.GetProperty("cases")[1].GetProperty("verdict").GetString());
    }

    [Fact]
    public async Task CancellationBeforeRunLeavesTheEvidenceFolderEmpty()
    {
        using var directories = new TestDirectories();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FreestandingScenarioRunner.RunAsync(
            directories.Project.FullName, directories.Evidence.FullName, cancellation.Token));

        Assert.Empty(directories.Evidence.EnumerateFileSystemInfos());
    }

    private sealed class TestDirectories : IDisposable
    {
        internal DirectoryInfo Project { get; } = Directory.CreateTempSubdirectory("arcticc-os-scenario-manifest-");
        internal DirectoryInfo Evidence { get; } = Directory.CreateTempSubdirectory("arcticc-os-scenario-evidence-");
        internal string Manifest => Path.Combine(Project.FullName, FreestandingScenarioRunner.ManifestFileName);

        public void Dispose()
        {
            foreach (DirectoryInfo run in Evidence.EnumerateDirectories())
                FreestandingBootPreview.DeleteWorkspace(run);
            FreestandingBootPreview.DeleteWorkspace(Evidence);
            FreestandingBootPreview.DeleteWorkspace(Project);
        }
    }
}
