using System.Text;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingDiagnosticSerialTests
{
    [Fact]
    public void ReadsCompleteBoundedFramesWithoutTurningLogTextIntoAnException()
    {
        var parser = new FreestandingDiagnosticSerial();
        string text = "Živjo\nACFAULT1 6 00000000 00100020 00200000 00000202";
        string encoded = Convert.ToHexString(Encoding.UTF8.GetBytes(text));
        string first = $"unrelated guest output\r\nACLOG1 4294967295 WARN 70726f6265 {encoded}\r";

        parser.Observe(Encoding.UTF8.GetBytes(first));
        Assert.Empty(parser.Logs);
        parser.Observe(Encoding.UTF8.GetBytes(first + "\nACFAULT1 6 00000000 00100020 "));
        FreestandingDiagnosticLog log = Assert.Single(parser.Logs);
        Assert.Equal(uint.MaxValue, log.GuestTicks);
        Assert.Equal(FreestandingDiagnosticLevel.Warn, log.Level);
        Assert.Equal("probe", log.Category);
        Assert.Equal(text, log.Message);
        Assert.Null(parser.Fault);

        byte[] completed = Encoding.UTF8.GetBytes(first + "\nACFAULT1 6 00000000 00100020 00200000 00000202\n");
        parser.Observe(completed);
        parser.Observe(completed);
        Assert.Single(parser.Logs);
        Assert.Equal(new FreestandingDiagnosticFault(6, 0, 0x00100020, 0x00200000, 0x202), parser.Fault);
    }

    [Fact]
    public void IgnoresMalformedFramesAndRequiresExactReadyLine()
    {
        var parser = new FreestandingDiagnosticSerial();
        const string invalid = "ACLOG1 3 WARN ff -\nACLOG1 3 OTHER 61 62\nACLOG1 -1 INFO 61 62\n" +
            "ACFAULT1 32 00000000 00100020 00200000 00000202\nACFAULT1 6 0 00100020 00200000 00000202\n" +
            "seen GUI ready\nGUI ready extra\n";
        parser.Observe(Encoding.UTF8.GetBytes(invalid));
        Assert.Empty(parser.Logs);
        Assert.Null(parser.Fault);
        Assert.False(parser.GuestReady);

        parser.Observe(Encoding.UTF8.GetBytes(invalid + "ACLOG1 4 INFO - -\nGUI ready\r\n"));
        var log = Assert.Single(parser.Logs);
        Assert.Empty(log.Category);
        Assert.Empty(log.Message);
        Assert.True(parser.GuestReady);
    }
}
