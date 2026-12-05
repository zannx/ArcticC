using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingWindowSerialTests
{
    [Fact]
    public void DisklessPreviewKeepsOnlyTheFirstSerialPortOnStandardIo()
    {
        FreestandingWindowSerial serial = FreestandingWindowSerial.Create(useStorage: false);
        var arguments = new List<string> { "-nodefaults" };
        serial.AppendArguments(arguments);

        Assert.Null(serial.ConsolePipe);
        Assert.Null(serial.InstallerPipe);
        Assert.Null(serial.DisplayPipe);
        Assert.Equal(["-nodefaults", "-serial", "stdio"], arguments);
    }

    [Fact]
    public void ControlledDisklessPreviewUsesOneDuplexPipeAndLeavesStdioToQmp()
    {
        FreestandingWindowSerial serial = FreestandingWindowSerial.Create(useStorage: false, useQmp: true);
        string console = Assert.IsType<string>(serial.ConsolePipe);
        Assert.Null(serial.InstallerPipe);
        Assert.Null(serial.DisplayPipe);

        var arguments = new List<string> { "-qmp", "stdio" };
        serial.AppendArguments(arguments);
        Assert.Equal(["-qmp", "stdio", "-chardev", $"pipe,id=arcticc-serial,path={console}", "-serial", "chardev:arcticc-serial"],
            arguments);
    }

    [Fact]
    public void StoragePreviewRoutesConsoleInstallerAndDisplayInThatSerialOrder()
    {
        FreestandingWindowSerial serial = FreestandingWindowSerial.Create(useStorage: true);
        string[] pipes =
        [
            Assert.IsType<string>(serial.ConsolePipe),
            Assert.IsType<string>(serial.InstallerPipe),
            Assert.IsType<string>(serial.DisplayPipe),
        ];
        Assert.Equal(3, pipes.Distinct(StringComparer.Ordinal).Count());
        Assert.All(pipes, pipe =>
        {
            Assert.Matches("^[a-z0-9-]+-[a-f0-9]{32}$", pipe);
            Assert.True(Guid.TryParseExact(pipe[(pipe.LastIndexOf('-') + 1)..], "N", out Guid identifier));
            Assert.NotEqual(Guid.Empty, identifier);
        });

        var arguments = new List<string>();
        serial.AppendArguments(arguments);
        Assert.Equal(12, arguments.Count);
        var pipeByCharacterDevice = new Dictionary<string, string>(StringComparer.Ordinal);
        var orderedSerialDevices = new List<string>();
        for (int i = 0; i < arguments.Count; i += 2)
        {
            string value = arguments[i + 1];
            switch (arguments[i])
            {
                case "-chardev":
                    string[] options = value.Split(',');
                    Assert.Equal(3, options.Length);
                    Assert.Equal("pipe", options[0]);
                    Assert.StartsWith("id=", options[1], StringComparison.Ordinal);
                    Assert.StartsWith("path=", options[2], StringComparison.Ordinal);
                    pipeByCharacterDevice.Add(options[1][3..], options[2][5..]);
                    break;
                case "-serial":
                    Assert.StartsWith("chardev:", value, StringComparison.Ordinal);
                    orderedSerialDevices.Add(value["chardev:".Length..]);
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected QEMU serial argument '{arguments[i]}'.");
            }
        }

        Assert.Equal(3, pipeByCharacterDevice.Count);
        Assert.Equal(pipes, orderedSerialDevices.Select(id => pipeByCharacterDevice[id]));
    }

    [Theory]
    [InlineData(1024, 768, "\u001eV04000300")]
    [InlineData(1488, 1068, "\u001eV05D0042C")]
    [InlineData(2560, 1600, "\u001eV0A000640")]
    public void TheDisplayCommandUsesTenAsciiBytesWithUppercaseHex(int width, int height, string frame)
    {
        string actual = FreestandingWindowSerial.EncodeDisplayCommand(width, height);

        Assert.Equal(frame, actual);
        Assert.Equal(10, actual.Length);
        Assert.All(actual, character => Assert.True(char.IsAscii(character)));
    }

    [Theory]
    [InlineData(0, 768)]
    [InlineData(-1, 768)]
    [InlineData(1024, 0)]
    [InlineData(1024, -1)]
    [InlineData(65536, 768)]
    [InlineData(1024, 65536)]
    public void ValuesOutsideTheWireRangeAreRejected(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FreestandingWindowSerial.EncodeDisplayCommand(width, height));
}
