using System.Buffers.Binary;
using ArcticC.Compiler;

namespace ArcticC.Tests;

public sealed class ProcessPackageTests
{
    [Fact]
    public void PackageMetadataIsChecksummedWithoutReducingTheLegacyCodeLimit()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] legacy = ProcessPackage.Create(new byte[4096]);
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(legacy.AsSpan(8)));
            File.WriteAllBytes(path, legacy);
            Assert.Equal(legacy, ProcessPackage.Read(path));

            var metadata = new ProcessPackageMetadata("Števec", "1.0-beta", 1);
            byte[] package = ProcessPackage.Create([0x90, 0xC3], metadata);
            Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(8)));
            Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(12)));
            File.WriteAllBytes(path, package);
            Assert.Equal(package, ProcessPackage.Read(path));

            package[^1] = (byte)'x';
            File.WriteAllBytes(path, package);
            Assert.Throws<NativeCompilationException>(() => ProcessPackage.Read(path));
            Assert.Throws<NativeCompilationException>(() => ProcessPackage.Create(new byte[4096], metadata));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("stevec-1", true)]
    [InlineData("./stevec", false)]
    [InlineData("../apps", false)]
    [InlineData("STE VEC", false)]
    [InlineData("_stevec", false)]
    [InlineData("", false)]
    public void InstallIdStaysWithinASingleGuestPathComponent(string id, bool expected) =>
        Assert.Equal(expected, ProcessPackage.IsInstallId(id));
}
