using System.Buffers.Binary;
using System.ComponentModel;
using System.Text.Json;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingDiskImageTests
{
    [Fact]
    public void DiskInitWritesAVersionedEmptyImageAndNeverOverwrites()
    {
        using var scratch = new ProjectDirectory();
        string path = Path.Combine(scratch.Path, "arctic.img");
        Assert.Equal(0, Run("disk", "init", path));

        byte[] image = File.ReadAllBytes(path);
        Assert.Equal(FreestandingDiskImage.ImageSize, image.Length);
        Assert.True(image.AsSpan().StartsWith("ARCTICFS"u8));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(8)));
        Assert.Equal(-1, image.AsSpan(12).IndexOfAnyExcept((byte)0));

        image[512] = 42;
        File.WriteAllBytes(path, image);
        Assert.Equal(2, Run("disk", "init", path));
        Assert.Equal(image, File.ReadAllBytes(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(scratch.Path)));
    }

    [Fact]
    public void OnlyAnOptedInProjectPreparesOneLocalRawDiskAndPreservesItOnReuse()
    {
        using var scratch = new ProjectDirectory();
        string manifest = Path.Combine(scratch.Path, ProjectManifest.ManifestFileName);
        File.WriteAllText(manifest, """{"target":"freestanding","dependencies":{}}""");
        Assert.Null(FreestandingDiskImage.Prepare(ProjectManifest.Load(manifest).StorageImagePath));
        Assert.Equal(manifest, Assert.Single(Directory.GetFiles(scratch.Path)));

        File.WriteAllText(manifest, """{"target":"freestanding","storage":"disk, č.img"}""");
        string? configured = ProjectManifest.Load(manifest).StorageImagePath;
        Assert.False(File.Exists(configured));
        var arguments = new List<string>();
        string image = Path.Combine(scratch.Path, "disk, č.img");
        using (FreestandingDiskImage storage = Assert.IsType<FreestandingDiskImage>(FreestandingDiskImage.Prepare(configured)))
        {
            Assert.Equal(image, storage.ImagePath);
            Assert.Throws<IOException>(() => FreestandingDiskImage.Prepare(configured));
            storage.AppendQemuArguments(arguments);
            byte[] initialized = File.ReadAllBytes(storage.ImagePath);
            Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(initialized.AsSpan(8)));
            for (int sector = 1; sector <= 64; sector++)
                Assert.Equal(0xB2AA7578u, BinaryPrimitives.ReadUInt32LittleEndian(initialized.AsSpan(sector * 512 + 12)));
            using FileStream disk = File.OpenWrite(storage.ImagePath);
            disk.Position = 512;
            disk.WriteByte(37);
        }
        using FreestandingDiskImage reopened = Assert.IsType<FreestandingDiskImage>(FreestandingDiskImage.Prepare(configured));
        Assert.Equal(37, File.ReadAllBytes(reopened.ImagePath)[512]);

        Assert.Equal(6, arguments.Count);
        Assert.Equal("-blockdev", arguments[0]);
        using JsonDocument file = JsonDocument.Parse(arguments[1]);
        Assert.Equal("file", file.RootElement.GetProperty("driver").GetString());
        Assert.Equal(image, file.RootElement.GetProperty("filename").GetString());
        Assert.Equal("-blockdev", arguments[2]);
        using JsonDocument raw = JsonDocument.Parse(arguments[3]);
        Assert.Equal("raw", raw.RootElement.GetProperty("driver").GetString());
        Assert.Equal(file.RootElement.GetProperty("node-name").GetString(), raw.RootElement.GetProperty("file").GetString());
        Assert.Equal("-device", arguments[4]);
        Assert.Equal("ide-hd,drive=arcticc-storage,bus=ide.0,unit=0", arguments[5]);
    }

    [Fact]
    public void AForeignImageIsRejectedWithoutReinitializingIt()
    {
        using var scratch = new ProjectDirectory();
        string path = Path.Combine(scratch.Path, "foreign.img");
        byte[] foreign = [1, 2, 3];
        File.WriteAllBytes(path, foreign);
        Assert.Throws<IOException>(() => FreestandingDiskImage.Prepare(path));
        Assert.Equal(foreign, File.ReadAllBytes(path));

        var wrongMagic = new byte[FreestandingDiskImage.ImageSize];
        File.WriteAllBytes(path, wrongMagic);
        Assert.Throws<IOException>(() => FreestandingDiskImage.Prepare(path));
        Assert.Equal(wrongMagic, File.ReadAllBytes(path));

        "ARCTICFS"u8.CopyTo(wrongMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(wrongMagic.AsSpan(8), 3);
        File.WriteAllBytes(path, wrongMagic);
        Assert.Throws<IOException>(() => FreestandingDiskImage.Prepare(path));
        Assert.Equal(wrongMagic, File.ReadAllBytes(path));
    }

    [Fact]
    public void TheIdeCanReopenAnUpgradedChecksummedImageWithoutReinitializingIt()
    {
        using var scratch = new ProjectDirectory();
        string path = Path.Combine(scratch.Path, "upgraded.img");
        Assert.Equal(0, Run("disk", "init", path));
        byte[] image = File.ReadAllBytes(path);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), 2);
        // CRC32 of a 512-byte zero record with its checksum field cleared.
        for (int sector = 1; sector <= 64; sector++)
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(sector * 512 + 12), 0xB2AA7578);
        File.WriteAllBytes(path, image);

        using (FreestandingDiskImage disk = Assert.IsType<FreestandingDiskImage>(FreestandingDiskImage.Prepare(path)))
            Assert.Equal(path, disk.ImagePath);

        Assert.Equal(image, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task FailedEmulatorLaunchReleasesItsStorageLease()
    {
        using var scratch = new ProjectDirectory();
        string invalidExecutable = Path.Combine(scratch.Path, "invalid.exe");
        string image = Path.Combine(scratch.Path, "arctic.img");
        string kernel = Path.Combine(scratch.Path, "kernel.bin");
        File.WriteAllText(invalidExecutable, "This is not an executable.");

        await Assert.ThrowsAsync<Win32Exception>(() => FreestandingQemuSession.StartAsync(
            invalidExecutable, kernel, scratch.Path, CancellationToken.None, image));

        using FreestandingDiskImage? reopened = FreestandingDiskImage.Prepare(image);
        Assert.Equal(image, reopened?.ImagePath);
    }

    [Theory]
    [InlineData("../outside.img")]
    [InlineData("inside/../../outside.img")]
    [InlineData("/absolute.img")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"C:\absolute.img")]
    [InlineData("disk.img:alternate")]
    [InlineData("NUL.img")]
    public void AManifestCannotAttachOutsideItsProjectOrNameADevice(string path)
    {
        using var scratch = new ProjectDirectory();
        string manifest = Path.Combine(scratch.Path, ProjectManifest.ManifestFileName);
        File.WriteAllText(manifest, $$"""{"target":"freestanding","storage":{{JsonSerializer.Serialize(path)}}}""");
        Assert.Throws<ProjectManifestException>(() => ProjectManifest.Load(manifest));
        Assert.Equal(manifest, Assert.Single(Directory.GetFiles(scratch.Path)));
    }

    private static int Run(params string[] args) => Program.Run(args, TextReader.Null, TextWriter.Null, TextWriter.Null);

    private sealed class ProjectDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-disk-tests-");
        internal string Path => root.FullName;
        public void Dispose() => root.Delete(recursive: true);
    }
}
