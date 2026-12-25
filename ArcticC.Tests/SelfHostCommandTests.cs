using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcticC.Tests;

public sealed class SelfHostCommandTests
{
    [Fact]
    public void HelpIncludesBothNativeCommandForms()
    {
        using var output = new StringWriter();
        Assert.Equal(0, Program.Run(["--help"], TextReader.Null, output, TextWriter.Null));
        Assert.Contains("arcticc selfhost --help", output.ToString());
        Assert.Contains("arcticc compile --backend self", output.ToString());
    }

    [Fact]
    public async Task UsesOnlyTheInstalledCompilerAndPreservesBinaryOutput()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64
            || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
            return;

        string target = OperatingSystem.IsWindows() ? "windows-x64" : "linux-x64";
        string name = OperatingSystem.IsWindows() ? "arcticc2.exe" : "arcticc2";
        var assembly = typeof(Program).Assembly;
        bool bundled = assembly.GetManifestResourceNames().Contains("ArcticC.SelfHost." + target)
            || File.Exists(Path.Combine(AppContext.BaseDirectory, name));
        DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-native-test-");
        try
        {
            // A file of the right name in the current project must have no effect.
            File.WriteAllText(Path.Combine(directory.FullName, name), "not an executable");
            var help = await Invoke(directory, "", "selfhost", "--help");
            if (!bundled)
            {
                Assert.Equal(2, help.Code);
                Assert.Contains("no bundled self-hosted compiler", help.Error);
                Assert.Empty(help.Output);
                return;
            }

            Assert.Equal(0, help.Code);
            Assert.Contains("--emit-ir", Encoding.UTF8.GetString(help.Output));
            var check = await Invoke(directory, "print(true + 1);", "selfhost", "--check");
            Assert.Equal(1, check.Code);
            Assert.Empty(check.Output);
            Assert.Contains("type mismatch", check.Error);

            const string source = "print(42);";
            var stream = await Invoke(directory, source, "selfhost");
            Assert.Equal(0, stream.Code);
            Assert.Empty(stream.Error);
            Assert.True(stream.Output.Length > 512);
            File.WriteAllText(Path.Combine(directory.FullName, "č š.arcticc"), source);
            var file = await Invoke(directory, "", "compile", "--backend", "self", "č š.arcticc", "-o", "new file");
            Assert.Equal(0, file.Code);
            Assert.Empty(file.Output);
            Assert.Equal(stream.Output, File.ReadAllBytes(Path.Combine(directory.FullName, "new file")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task<(int Code, byte[] Output, string Error)> Invoke(
        DirectoryInfo workingDirectory, string input, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory.FullName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { typeof(Program).Assembly.Location },
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        await copy;
        return (process.ExitCode, output.ToArray(), await errors);
    }
}
