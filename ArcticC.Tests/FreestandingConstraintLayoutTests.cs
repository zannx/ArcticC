using System.Buffers.Binary;
using ArcticC.Compiler;

namespace ArcticC.Tests;

public sealed class FreestandingConstraintLayoutTests
{
    private const string App = """
        <Form Title="Responsive" Width="560" Height="276">
          <ConstraintLayout Background="#122437" CornerRadius="10">
            <Button Text="Add" Click="Increment" Width="Match" Height="42" RightTo="parent.Right" RightMargin="10"
                    LeftTo="menu.Right" LeftMargin="8" BottomTo="parent.Bottom" BottomMargin="10"
                    CornerRadius="8" Background="#146459" />
            <Barrier LayoutId="menu" Edge="Right" References="guide,badge" Margin="4" />
            <Guideline LayoutId="guide" Orientation="Vertical" Percent="44" />
            <TextBlock LayoutId="badge" Text="Count: {counter}" Width="120" Height="30"
                       LeftTo="parent.Left" LeftMargin="10" TopTo="parent.Top" TopMargin="12" />
            <Button LayoutId="one" Text="One" Click="Increment" Width="Match" Height="26"
                    TopTo="parent.Top" TopMargin="46" LeftMargin="5" />
            <Button LayoutId="two" Text="Two" Click="Increment" Width="Match" Height="26"
                    TopTo="parent.Top" TopMargin="46" RightMargin="7" />
            <Chain Orientation="Horizontal" References="one,two" StartMargin="10" EndMargin="8" Weights="1,2" Gap="6" />
            <TextBlock LayoutId="upper" Text="Upper" RightTo="parent.Right" />
            <TextBlock LayoutId="lower" Text="Lower" RightTo="parent.Right" />
            <Chain Orientation="Vertical" Style="SpreadInside" References="upper,lower" StartMargin="80" EndMargin="30" />
          </ConstraintLayout>
        </Form>
        """;

    [Fact]
    public void StandaloneFormEmitsTheSameResolvedRectanglesForItsPainterAndButtonHitTest()
    {
        using var scratch = new LayoutFixture();
        FreestandingVisualLayout layout = FreestandingVisualLayout.Load(scratch.Write("layout.arcticui", App));
        string assembly = layout.Emit((name, _) => ($"fn_{name}", 1), name => $"fn_{name}");

        Assert.Contains("boot_constraint_rectangle_0:", assembly);
        Assert.Contains("boot_constraint_rectangle_1:", assembly);
        Assert.Contains("pushl (BOOT_LOAD_ADDRESS + (boot_constraint_rectangle_1 + 8 - multiboot_header))", assembly);
        Assert.Contains("cmpl (BOOT_LOAD_ADDRESS + (boot_constraint_rectangle_1 + 8 - multiboot_header)), %ecx", assembly);
        Assert.Contains("call boot_gui_update_begin", assembly);
        Assert.Contains("call fn_Increment", assembly);
        Assert.Contains("movl $3, %ecx", assembly); // Weighted boundary uses total weight.
        Assert.Contains("mull %ecx", assembly);
    }

    [Fact]
    public void RejectsUnsupportedNativeConstraintChildrenAndContexts()
    {
        using var scratch = new LayoutFixture();
        string unsupported = scratch.Write("unsupported.arcticui", """
            <Window><ConstraintLayout><TextBox /></ConstraintLayout></Window>
            """);
        string nested = scratch.Write("nested.arcticui", """
            <Window><StackPanel><ConstraintLayout /></StackPanel></Window>
            """);
        string boot = scratch.Write("boot.arcticui", """
            <Window><ConstraintLayout><TextBlock Text="Boot" /></ConstraintLayout></Window>
            """);
        string process = scratch.Write("process.arcticc", "");

        scratch.Write("process.arcticui", """
            <Form ProcessWindow="true"><ConstraintLayout><TextBlock Text="Label" /></ConstraintLayout></Form>
            """);

        Assert.Contains("TextBox is not available", Assert.Throws<NativeCompilationException>(
            () => FreestandingVisualLayout.Load(unsupported)).Message);
        Assert.Contains("only direct child", Assert.Throws<NativeCompilationException>(
            () => FreestandingVisualLayout.Load(nested)).Message);
        Assert.Contains("boot screen", Assert.Throws<NativeCompilationException>(
            () => FreestandingVisualLayout.LoadBootScreen(boot)).Message);
        Assert.Contains("packaged ProcessWindow", Assert.Throws<NativeCompilationException>(
            () => ProcessWindowLayout.LoadForSource(process)).Message);
    }

    [WithBootCompiler]
    public void DesktopApplicationWithResponsiveFormBuildsAsAMultibootImage()
    {
        using var scratch = new LayoutFixture();
        string source = scratch.Write("main.arcticc", "func Increment(value) { return value + 1; }");
        string layout = scratch.Write("layout.arcticui", """<Window Title="Settings" />""");
        string desktop = scratch.Write("desktop.arcticui", """
            <Window Role="Desktop">
              <StackPanel Role="Taskbar" Height="56"><Button Role="Start" Text="Start" Width="104" Height="38" /></StackPanel>
              <StackPanel Role="StartMenu"><Button Role="Settings" Text="Settings" /><Button Text="Open" Open="app.arcticui" /></StackPanel>
            </Window>
            """);
        scratch.Write("app.arcticui", App);
        string image = Path.Combine(scratch.Root, "responsive.bin");
        using var error = new StringWriter();
        int result = Program.Run(["compile", "--target", "freestanding", "--layout", layout,
            "--desktop-layout", desktop, source, "-o", image, "--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!],
            TextReader.Null, TextWriter.Null, error);

        Assert.True(result == 0, error.ToString());
        Assert.Equal(0x1BADB002u, BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(image)));
    }

    private sealed class LayoutFixture : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-constraint-native-");

        internal string Root => directory.FullName;

        internal string Write(string name, string content)
        {
            string path = Path.Combine(Root, name);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => directory.Delete(recursive: true);
    }

    private sealed class WithBootCompilerAttribute : FactAttribute
    {
        public WithBootCompilerAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")))
                Skip = "Set ARCTICC_TEST_GCC to a trusted GCC executable to run this test.";
        }
    }
}
