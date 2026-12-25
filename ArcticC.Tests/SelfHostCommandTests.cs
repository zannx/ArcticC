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
        Assert.Contains("--backend auto|self|gcc", output.ToString());
    }

    [Theory]
    [InlineData("--backend", "unknown")]
    [InlineData("--backend", "gcc", "--backend", "auto")]
    [InlineData("--debug", "--backend", "self", "--debug")]
    [InlineData("--incremental", "--backend", "self", "--incremental")]
    [InlineData("--backend", "self", "--gcc", "absent")]
    [InlineData("--backend", "self", "--target", "freestanding")]
    [InlineData("--backend", "self", "--arch", "arm64")]
    [InlineData("--verbose", "--verbose")]
    public void RejectsConflictingOptionsBeforeRunningACompiler(params string[] args)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-options-");
        try
        {
            string source = Path.Combine(directory.FullName, "main.arcticc");
            string destination = Path.Combine(directory.FullName, args.Contains("freestanding") ? "out.bin" : "out.exe");
            File.WriteAllText(source, "print(42);");
            using var error = new StringWriter();
            int code = Program.Run(["compile", source, "-o", destination, .. args],
                TextReader.Null, TextWriter.Null, error);
            Assert.Equal(2, code);
            Assert.Contains(args[0], error.ToString());
            Assert.False(File.Exists(destination));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task UsesOnlyTheInstalledCompilerAndPreservesBinaryOutput()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64
            || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
            return;

        string target = OperatingSystem.IsWindows() ? "windows-x64" : "linux-x64";
        string name = OperatingSystem.IsWindows() ? "arcticc.exe" : "arcticc";
        var assembly = typeof(Program).Assembly;
        bool bundled = assembly.GetManifestResourceNames().Contains("ArcticC.SelfHost." + target)
            || File.Exists(Path.Combine(AppContext.BaseDirectory, "native", name));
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
            var auto = await Invoke(directory, "", "compile", "č š.arcticc", "--verbose", "--output", "default.exe");
            Assert.Equal(0, auto.Code);
            Assert.Contains("Backend: self", Encoding.UTF8.GetString(auto.Output));
            Assert.Equal(stream.Output, File.ReadAllBytes(Path.Combine(directory.FullName, "default.exe")));
            var conflict = await Invoke(directory, "", "compile", "č š.arcticc", "-o", "default.exe");
            Assert.Equal(2, conflict.Code);
            Assert.Equal(stream.Output, File.ReadAllBytes(Path.Combine(directory.FullName, "default.exe")));
            File.WriteAllText(Path.Combine(directory.FullName, "main.arcticc"), "\nprint(true + 1);");
            var invalid = await Invoke(directory, "", "compile", "main.arcticc", "--backend", "self", "-o", "invalid");
            Assert.Equal(1, invalid.Code);
            Assert.Contains(":2:1:", invalid.Error);
            Assert.False(File.Exists(Path.Combine(directory.FullName, "invalid")));

            if (assembly.GetManifestResourceNames().Contains("ArcticC.Lower." + target))
            {
                // The smaller compiler expects one inferred type per parameter.
                // A polymorphic call must still work when GCC is forbidden.
                File.WriteAllText(Path.Combine(directory.FullName, "dynamic.arcticc"),
                    "func identity(x) { return x; } print(identity(true), identity(7 / 2));");
                var hosted = await Invoke(directory, "", "compile", "--backend", "self", "--verbose",
                    "dynamic.arcticc", "-o", "dynamic.exe");
                Assert.Equal(0, hosted.Code);
                Assert.Empty(hosted.Error);
                Assert.Contains("Backend: self (hosted)", Encoding.UTF8.GetString(hosted.Output));
                string path = Path.Combine(directory.FullName, "dynamic.exe");
                byte[] executable = File.ReadAllBytes(path);
                Assert.True(executable.AsSpan().EndsWith("ACBC0001"u8));
                var second = await Invoke(directory, "", "compile", "dynamic.arcticc", "-o", "dynamic.exe");
                Assert.Equal(2, second.Code);
                Assert.Equal(executable, File.ReadAllBytes(path));
                using var process = Process.Start(new ProcessStartInfo(path)
                {
                    WorkingDirectory = directory.FullName,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                })!;
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(0, process.ExitCode);
                Assert.Equal("true,3.5", await process.StandardOutput.ReadToEndAsync());
            }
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
