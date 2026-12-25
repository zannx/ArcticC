using System.Diagnostics;
using ArcticC.Compiler;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    [Fact]
    public void FreestandingNeverIgnoresAnExplicitMissingCompiler()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("main.arcticc", "print(42);");
        string missing = Path.Combine(scratch.Path, "missing-gcc");
        Assert.Contains("GCC was not found", Assert.Throws<NativeCompilationException>(() =>
            NativeCompiler.Compile(source, null, missing, CompilationTarget.Freestanding)).Message);
        Assert.Throws<NativeCompilationException>(() => NativeCompiler.CompileProcessPackage(source, gccPath: missing));
        Assert.Single(Directory.GetFiles(scratch.Path));
    }

    [WithTestGcc]
    public async Task FreestandingBinutilsAndExplicitGccProduceTheSameImageAndPackage()
    {
        using var scratch = new ScratchDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string source = scratch.Write("main.arcticc", """print("system");""");
        string app = scratch.Write("test.arcticc", """print("inside the app");""");
        string layout = scratch.Write("layout.arcticui", """<Window Terminal="true" />""");
        scratch.Write("arcticc.json", """{"target":"freestanding","applications":{"example":"test.arcticc"}}""");

        // Test the trusted tool directory in a child so other tests retain their PATH.
        async Task<string> Build(params string[] args)
        {
            var start = CreateNativeStartInfo("dotnet", scratch.Path, redirectStandardInput: false);
            start.Environment["PATH"] = Path.GetDirectoryName(gcc) + Path.PathSeparator + start.Environment["PATH"];
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach (string arg in args)
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
                Assert.True(process.ExitCode == 0, await error);
                return await output;
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
        }

        string auto = await Build("compile", source, "--target", "freestanding", "--verbose", "-o", "auto.bin");
        string forced = await Build("compile", source, "--target", "freestanding", "--backend", "gcc", "--verbose", "-o", "forced.bin");
        Assert.Contains("Backend: binutils", auto);
        Assert.Contains("Backend: gcc", forced);
        Assert.Equal(File.ReadAllBytes(Path.Combine(scratch.Path, "forced.bin")), File.ReadAllBytes(Path.Combine(scratch.Path, "auto.bin")));

        await Build("app", "build", app, "-o", "auto.acapp");
        string reference = NativeCompiler.CompileProcessPackage(app, gccPath: gcc);
        Assert.Equal(File.ReadAllBytes(reference), File.ReadAllBytes(Path.Combine(scratch.Path, "auto.acapp")));

        await Build("image", scratch.Path, "-o", "project.bin");
        string image = NativeCompiler.Compile(source, Path.Combine(scratch.Path, "reference.bin"), gcc,
            CompilationTarget.Freestanding, layoutPath: layout, slovenianKeyboard: true,
            processApplications: new Dictionary<string, string> { ["example"] = app });
        Assert.Equal(File.ReadAllBytes(image), File.ReadAllBytes(Path.Combine(scratch.Path, "project.bin")));
    }
}
