using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingDiskSnapshotTests
{
    [Fact]
    public void ReadsAnIndependentSnapshotAndWritesOnlyTheDebugCopy()
    {
        using var scratch = new Workspace();
        string source = FreestandingDiskImage.Initialize(scratch.Path("original.img"));
        string output = scratch.Path("debug.img");
        byte[] expected = File.ReadAllBytes(source);
        byte[] snapshot = FreestandingDiskImage.ReadDetachedSnapshot(source);
        Assert.Equal(expected, snapshot);

        using var copy = FreestandingDiskImage.PrepareDebugCopy(source, output);
        Assert.NotNull(copy);
        Assert.Equal(output, copy.ImagePath);
        Assert.Equal(expected, File.ReadAllBytes(output));
        snapshot[0] = 0;
        using (var stream = File.OpenWrite(output))
        {
            stream.Position = FreestandingDiskImage.ImageSize - 1;
            stream.WriteByte(3);
        }
        Assert.Equal(expected, File.ReadAllBytes(source));
        Assert.Throws<IOException>(() => FreestandingDiskImage.PrepareDebugCopy(source, source));
        Assert.Throws<IOException>(() => FreestandingDiskImage.PrepareDebugCopy(source, output));
    }

    [Fact]
    public void MissingProjectDiskCreatesOnlyAFreshChecksummedDebugDisk()
    {
        using var scratch = new Workspace();
        string source = scratch.Path("unused.img");
        string output = scratch.Path("scratch.img");
        using var copy = FreestandingDiskImage.PrepareDebugCopy(source, output);
        Assert.NotNull(copy);
        Assert.False(File.Exists(source));
        var catalog = FreestandingDiskCatalog.Parse(FreestandingDiskImage.ReadDetachedSnapshot(output));
        Assert.Equal(2u, catalog.Version);
        Assert.Empty(catalog.Entries);
    }

    [Fact]
    public void RejectsAnImageInUseAndReadsItWhenTheWriterCloses()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var scratch = new Workspace();
        string source = FreestandingDiskImage.Initialize(scratch.Path("active.img"));
        using (var writer = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            IOException error = Assert.Throws<IOException>(() => FreestandingDiskImage.ReadDetachedSnapshot(source));
            Assert.Contains("in use", error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(FreestandingDiskImage.ImageSize, FreestandingDiskImage.ReadDetachedSnapshot(source).Length);
    }

    private sealed class Workspace : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-disk-snapshot-");

        internal string Path(string name) => System.IO.Path.Combine(directory.FullName, name);

        public void Dispose() => directory.Delete(recursive: true);
    }
}
