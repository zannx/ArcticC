using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingGraphicsTests
{
    [WithBootTools]
    public Task DesignerCounterDrawsAndRespondsToClicksInDisklessQemu() =>
        RunGraphicsTestAsync("freestanding-visual-counter", async (monitor, process, serial, token) =>
        {
            Screen initial = await monitor.CaptureAsync(token);
            Assert.Equal((1024, 768), (initial.Width, initial.Height));
            AssertAntialiasedTitle(initial);

            // The sample's centered button is under the initial pointer at (512, 384).
            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI counter: 1", token);
            Screen first = await monitor.CaptureAsync(token);
            AssertCounterGlyphChanged(initial, first);

            // Real movement while the left button remains held must not invoke the handler again.
            await monitor.MovePointerAndBackAsync(first, token);
            await monitor.LeftButtonAsync(down: false, token);

            // Observe a guest update before the second press so the release can be processed.
            await monitor.MovePointerAndBackAsync(first, token);
            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI counter: 2", token);
            Screen second = await monitor.CaptureAsync(token);
            AssertCounterGlyphChanged(first, second);
            await monitor.LeftButtonAsync(down: false, token);
        }, "GUI counter:", ["GUI counter: 1", "GUI counter: 2"]);

    [WithBootTools]
    public Task DesignerTextBoxEditsAndSubmitsTextInDisklessQemu() =>
        RunGraphicsTestAsync("freestanding-visual-input", async (monitor, process, serial, token) =>
        {
            var fieldBorder = new ScreenArea(322, 342, 10, 42);
            var fieldText = new ScreenArea(332, 346, 171, 33);
            var resultText = new ScreenArea(299, 452, 426, 16);
            Screen initial = await monitor.CaptureAsync(token);

            // A key before focus must leave the field unchanged and absent from the submitted text.
            await monitor.PressKeyAsync("x", token);
            await monitor.MovePointerAsync(0, -21, token);
            Screen unfocused = await monitor.WaitForScreenAsync(AtField, token);
            Assert.False(unfocused.DiffersIn(initial, fieldText));

            await monitor.LeftButtonAsync(down: true, token);
            Screen focused = await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(unfocused, fieldBorder), token);
            await monitor.LeftButtonAsync(down: false, token);
            await monitor.KeysAsync(token, ("shift", true), ("h", true), ("h", false), ("shift", false));
            Screen capital = await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(focused, fieldText), token);
            await monitor.PressKeyAsync("i", token);
            Screen word = await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(capital, fieldText), token);
            await monitor.PressKeyAsync("x", token);
            await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(word, fieldText), token);
            await monitor.PressKeyAsync("backspace", token);
            await monitor.WaitForScreenAsync(screen => AtField(screen) && !screen.DiffersIn(word, fieldText), token);
            await monitor.KeysAsync(token, ("spc", true), ("spc", false), ("4", true), ("4", false));
            Screen edited = await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(word, fieldText), token);
            Assert.False(edited.DiffersIn(initial, resultText));

            await monitor.MovePointerAsync(0, 55, token);
            await monitor.WaitForScreenAsync(AtButton, token);
            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI result: Hi 4", token);
            Screen submitted = await monitor.WaitForScreenAsync(screen => screen.DiffersIn(initial, resultText), token);
            await monitor.LeftButtonAsync(down: false, token);

            // Further editing the field must leave the displayed result alone until another click.
            await monitor.MovePointerAsync(0, -55, token);
            Screen beforeRefocus = await monitor.WaitForScreenAsync(AtField, token);
            await monitor.LeftButtonAsync(down: true, token);
            Screen refocused = await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(beforeRefocus, fieldBorder), token);
            await monitor.LeftButtonAsync(down: false, token);
            await monitor.PressKeyAsync("z", token);
            Screen changed = await monitor.WaitForScreenAsync(screen => AtField(screen) && screen.DiffersIn(refocused, fieldText), token);
            Assert.False(changed.DiffersIn(submitted, resultText));

            await monitor.MovePointerAsync(0, 55, token);
            await monitor.WaitForScreenAsync(AtButton, token);
            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI result: Hi 4z", token);
            await monitor.WaitForScreenAsync(screen => screen.DiffersIn(submitted, resultText), token);
            await monitor.LeftButtonAsync(down: false, token);

            static bool AtField(Screen screen) => screen.HasCursor(512, 363);
            static bool AtButton(Screen screen) => screen.HasCursor(512, 418);
        }, "GUI result:", ["GUI result: Hi 4", "GUI result: Hi 4z"]);

    [WithBootTools]
    public Task ConstraintButtonReflowsAfterMaximizingAndClicksAtItsNewPosition() =>
        RunGraphicsTestAsync("freestanding-visual-constraints", async (monitor, process, serial, token) =>
        {
            const int buttonFill = 0xCB5B2D;
            const int panelFill = 0xE9EEF4;
            var normalButton = new ScreenArea(594, 438, 124, 42);
            var normalFill = new ScreenArea(normalButton.X + 9, normalButton.Y + 8, 6, 6);
            int mouseX = 512, mouseY = 384;
            Screen initial = await monitor.CaptureAsync(token);
            Assert.Equal((1024, 768), (initial.Width, initial.Height));
            Assert.True(initial.HasCursor(mouseX, mouseY));
            Assert.Equal(normalButton, initial.BoundsOf(buttonFill));
            Assert.All(initial.ColorsIn(normalFill), color => Assert.Equal(buttonFill, color));

            await MoveToAsync(620, 459);
            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI counter: 1", token);
            await monitor.LeftButtonAsync(down: false, token);

            await MoveToAsync(689, 274);
            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI form maximized", token);
            Screen maximized = await monitor.CaptureAsync(token);
            // The dock changes the client height. Check the fixture's right and bottom
            // anchors against the rendered panel, independently of the button's hit target.
            ScreenArea panel = maximized.BoundsOf(panelFill);
            Assert.Equal((20, maximized.Width - 40), (panel.X, panel.Width));
            var maximizedButton = new ScreenArea(panel.X + panel.Width - 14 - normalButton.Width,
                panel.Y + panel.Height - 12 - normalButton.Height, normalButton.Width, normalButton.Height);
            Assert.Equal(maximizedButton, maximized.BoundsOf(buttonFill));
            var maximizedFill = new ScreenArea(maximizedButton.X + 9, maximizedButton.Y + 8, 6, 6);
            Assert.DoesNotContain(buttonFill, initial.ColorsIn(maximizedFill));
            Assert.All(maximized.ColorsIn(normalFill), color => Assert.Equal(panelFill, color));
            Assert.All(maximized.ColorsIn(maximizedFill), color => Assert.Equal(buttonFill, color));
            await monitor.LeftButtonAsync(down: false, token);

            await MoveToAsync(620, 459);
            await monitor.LeftButtonAsync(down: true, token);
            await MoveToAsync(628, 459);
            await monitor.LeftButtonAsync(down: false, token);
            await MoveToAsync(maximizedButton.X + 26, maximizedButton.Y + maximizedButton.Height / 2);
            Assert.DoesNotContain("GUI counter: 2", ReadSerial(serial));

            await monitor.LeftButtonAsync(down: true, token);
            await WaitForSerialAsync(process, serial, "GUI counter: 2", token);
            await monitor.LeftButtonAsync(down: false, token);

            async Task MoveToAsync(int targetX, int targetY)
            {
                // Keep each delta inside one signed PS/2 packet and let the guest drain it.
                while ((mouseX, mouseY) != (targetX, targetY))
                {
                    int dx = Math.Clamp(targetX - mouseX, -64, 64);
                    int dy = Math.Clamp(targetY - mouseY, -64, 64);
                    mouseX += dx;
                    mouseY += dy;
                    await monitor.MovePointerAsync(dx, dy, token);
                    await monitor.WaitForScreenAsync(screen => screen.HasCursor(mouseX, mouseY), token);
                }
            }
        }, "GUI counter:", ["GUI counter: 1", "GUI counter: 2"]);

    private static async Task RunGraphicsTestAsync(string project,
        Func<QemuMonitor, Process, string, CancellationToken, Task> exercise, string serialPrefix, string[] expected)
    {
        string example = Path.Combine(AppContext.BaseDirectory, "Examples", project);
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        DirectoryInfo scratch = Directory.CreateTempSubdirectory("arcticc-graphics-test-");
        string image = Path.Combine(scratch.FullName, "visual.bin");
        string serial = Path.Combine(scratch.FullName, "serial.log");

        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            int exit = Program.Run([
                "compile", "--target", "freestanding", "--layout", Path.Combine(example, "layout.arcticui"),
                Path.Combine(example, "main.arcticc"), "-o", image, "--gcc", gcc,
            ], TextReader.Null, output, error);
            Assert.True(exit == 0, error.ToString());

            using var process = Process.Start(CreateDisklessStartInfo(qemu, image))!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            CancellationToken token = timeout.Token;
            Task<string> errors = process.StandardError.ReadToEndAsync();
            var monitor = new QemuMonitor(process, scratch.FullName);
            try
            {
                await monitor.ConnectAsync(token);
                await WaitForSerialAsync(process, serial, "GUI ready", token);
                await exercise(monitor, process, serial, token);
                await monitor.QuitAsync(token);
                await process.WaitForExitAsync(token);
                Assert.Equal(0, process.ExitCode);
                Assert.Equal(expected, ReadSerial(serial).ReplaceLineEndings("\n")
                    .Split('\n').Where(line => line.StartsWith(serialPrefix, StringComparison.Ordinal)));
            }
            catch (Exception exception) when (exception is OperationCanceledException or EndOfStreamException)
            {
                await StopAsync(process);
                throw new IOException($"Diskless QEMU test did not finish. Guest serial: {ReadSerial(serial)}\nQEMU: {await errors}", exception);
            }
            finally
            {
                await StopAsync(process);
                await errors;
            }
        }
        finally
        {
            foreach (FileInfo file in scratch.EnumerateFiles())
                file.Delete();
            scratch.Delete();
        }
    }

    private static ProcessStartInfo CreateDisklessStartInfo(string qemu, string image)
    {
        var start = new ProcessStartInfo(qemu)
        {
            WorkingDirectory = Path.GetDirectoryName(image)!,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };

        // The only guest image is the kernel. QMP and the serial log are host-side streams.
        foreach (string argument in new[]
        {
            "-machine", "pc,accel=tcg", "-m", "32M", "-smp", "1", "-no-user-config", "-nodefaults", "-device", FreestandingBootPreview.ReferenceDisplayDevice,
            "-display", "none", "-nic", "none", "-monitor", "none", "-qmp", "stdio", "-serial", "file:serial.log",
            "-no-reboot", "-kernel", image,
        })
            start.ArgumentList.Add(argument);
        return start;
    }

    private static async Task WaitForSerialAsync(Process process, string path, string marker, CancellationToken token)
    {
        while (true)
        {
            string serial = ReadSerial(path);
            if (serial.ReplaceLineEndings("\n").Contains(marker + "\n", StringComparison.Ordinal))
                return;
            if (process.HasExited)
                throw new EndOfStreamException($"QEMU stopped before printing '{marker}'.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), token);
        }
    }

    private static string ReadSerial(string path)
    {
        if (!File.Exists(path))
            return string.Empty;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static async Task StopAsync(Process process)
    {
        if (process.HasExited)
            return;

        try { process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process.HasExited) { }
        await process.WaitForExitAsync();
    }

    private static void AssertCounterGlyphChanged(Screen before, Screen after)
    {
        Assert.Equal((before.Width, before.Height), (after.Width, after.Height));
        int left = before.Width, top = before.Height, right = -1, bottom = -1;
        for (int y = 0; y < before.Height; y++)
        {
            for (int x = 0; x < before.Width; x++)
            {
                int offset = (y * before.Width + x) * 3;
                if (before.Pixels.AsSpan(offset, 3).SequenceEqual(after.Pixels.AsSpan(offset, 3)))
                    continue;

                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }
        Assert.True(right >= 0, "Click did not change the rendered counter.");
        // The centered 24 px caption uses 18 px cells and -2 px letter spacing.
        // Only the last digit may change, including the antialiased edge pixels.
        const int cellWidth = 18, advance = cellWidth - 2;
        int prefixWidth = "Stevec: ".Length * advance;
        int digitX = (before.Width - prefixWidth - cellWidth) / 2 + prefixWidth;
        Assert.InRange(left, digitX, digitX + cellWidth - 1);
        Assert.InRange(right, digitX, digitX + cellWidth - 1);
        Assert.InRange(top, 432, 455);
        Assert.InRange(bottom, 432, 455);
    }

    private static void AssertAntialiasedTitle(Screen screen)
    {
        const int background = 0xffffff;
        const int red = 0x18, green = 0x2b, blue = 0x3d;
        const int foreground = (red << 16) | (green << 8) | blue;
        var title = new ScreenArea(422, 300, 180, 24);
        HashSet<int> colors = screen.ColorsIn(title).ToHashSet();
        Assert.Contains(background, colors);
        Assert.Contains(foreground, colors);
        Assert.Contains(colors, IsBlendedEdge);

        static bool IsBlendedEdge(int color)
        {
            double backgroundWeight = (((color >> 16) & 0xff) - red) / (double)(0xff - red);
            if (backgroundWeight is <= 0 or >= 1)
                return false;

            double expectedGreen = green + backgroundWeight * (0xff - green);
            double expectedBlue = blue + backgroundWeight * (0xff - blue);
            return Math.Abs(((color >> 8) & 0xff) - expectedGreen) <= 1.5 &&
                Math.Abs((color & 0xff) - expectedBlue) <= 1.5;
        }
    }

    private readonly record struct ScreenArea(int X, int Y, int Width, int Height);

    private sealed record Screen(int Width, int Height, byte[] Pixels)
    {
        internal static Screen Read(string filename)
        {
            byte[] file = File.ReadAllBytes(filename);
            int end = 0;
            Assert.Equal("P6", ReadToken(file, ref end));
            int width = int.Parse(ReadToken(file, ref end), CultureInfo.InvariantCulture);
            int height = int.Parse(ReadToken(file, ref end), CultureInfo.InvariantCulture);
            Assert.Equal("255", ReadToken(file, ref end));
            Assert.Equal((byte)'\n', file[end++]);
            byte[] pixels = file[end..];
            Assert.Equal(checked(width * height * 3), pixels.Length);
            return new Screen(width, height, pixels);
        }

        private static string ReadToken(byte[] file, ref int end)
        {
            while (end < file.Length && char.IsWhiteSpace((char)file[end]))
                end++;
            int start = end;
            while (end < file.Length && !char.IsWhiteSpace((char)file[end]))
                end++;
            return Encoding.ASCII.GetString(file, start, end - start);
        }

        internal ScreenArea BoundsOf(int color)
        {
            int left = Width, top = Height, right = -1, bottom = -1;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    if (ColorAt(x, y) != color)
                        continue;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            }
            Assert.True(right >= 0, $"Expected fill #{color:X6} was not rendered.");
            return new ScreenArea(left, top, right - left + 1, bottom - top + 1);
        }

        internal IEnumerable<int> ColorsIn(ScreenArea area)
        {
            for (int y = area.Y; y < area.Y + area.Height; y++)
            {
                for (int x = area.X; x < area.X + area.Width; x++)
                    yield return ColorAt(x, y);
            }
        }

        internal bool DiffersIn(Screen other, ScreenArea area)
        {
            Assert.Equal((Width, Height), (other.Width, other.Height));
            for (int y = area.Y; y < area.Y + area.Height; y++)
            {
                int offset = (y * Width + area.X) * 3;
                int count = area.Width * 3;
                if (!Pixels.AsSpan(offset, count).SequenceEqual(other.Pixels.AsSpan(offset, count)))
                    return true;
            }
            return false;
        }

        internal bool HasCursor(int x, int y)
        {
            // The dark crosshair has a thin white outline and moves in both axes with the mouse.
            return ColorAt(x, y) == 0x172433 && ColorAt(x + 4, y) == 0x172433 && ColorAt(x, y + 4) == 0x172433 &&
                ColorAt(x + 4, y + 1) == 0xffffff && ColorAt(x + 1, y + 4) == 0xffffff;
        }

        private int ColorAt(int x, int y)
        {
            int offset = (y * Width + x) * 3;
            return (Pixels[offset] << 16) | (Pixels[offset + 1] << 8) | Pixels[offset + 2];
        }
    }

    private sealed class QemuMonitor(Process process, string directory)
    {
        internal async Task ConnectAsync(CancellationToken token)
        {
            using JsonDocument hello = await ReadAsync(token);
            Assert.True(hello.RootElement.TryGetProperty("QMP", out _), hello.RootElement.GetRawText());
            await ExecuteAsync("qmp_capabilities", null, token);
            JsonElement disks = await ExecuteAsync("query-block", null, token);
            Assert.Equal(0, disks.GetArrayLength());
        }

        internal Task LeftButtonAsync(bool down, CancellationToken token) => ExecuteAsync("input-send-event",
            new { events = new[] { new { type = "btn", data = new { button = "left", down } } } }, token);

        internal Task PressKeyAsync(string key, CancellationToken token) => KeysAsync(token, (key, true), (key, false));

        internal Task KeysAsync(CancellationToken token, params (string Key, bool Down)[] keys) => ExecuteAsync("input-send-event",
            new
            {
                events = keys.Select(key => new
                {
                    type = "key",
                    data = new { down = key.Down, key = new { type = "qcode", data = key.Key } },
                }).ToArray(),
            }, token);

        internal async Task MovePointerAndBackAsync(Screen baseline, CancellationToken token)
        {
            await MovePointerAsync(5, 0, token);
            await WaitForScreenAsync(screen => !baseline.Pixels.AsSpan().SequenceEqual(screen.Pixels), token);
            await MovePointerAsync(-5, 0, token);
            await WaitForScreenAsync(screen => baseline.Pixels.AsSpan().SequenceEqual(screen.Pixels), token);
        }

        internal Task MovePointerAsync(int dx, int dy, CancellationToken token) => ExecuteAsync("input-send-event",
            new
            {
                events = new[]
                {
                    new { type = "rel", data = new { axis = "x", value = dx } },
                    new { type = "rel", data = new { axis = "y", value = dy } },
                },
            }, token);

        internal async Task<Screen> WaitForScreenAsync(Func<Screen, bool> condition, CancellationToken token)
        {
            while (true)
            {
                Screen screen = await CaptureAsync(token);
                if (condition(screen))
                    return screen;
                await Task.Delay(TimeSpan.FromMilliseconds(40), token);
            }
        }

        internal async Task<Screen> CaptureAsync(CancellationToken token)
        {
            const string filename = "screen.ppm";
            await ExecuteAsync("screendump", new { filename }, token);
            return Screen.Read(Path.Combine(directory, filename));
        }

        internal Task QuitAsync(CancellationToken token) => SendAsync("quit", null, token);

        private async Task<JsonElement> ExecuteAsync(string command, object? arguments, CancellationToken token)
        {
            await SendAsync(command, arguments, token);
            while (true)
            {
                using JsonDocument result = await ReadAsync(token);
                JsonElement response = result.RootElement;
                if (response.TryGetProperty("event", out _))
                    continue;

                Assert.True(response.TryGetProperty("return", out JsonElement value), $"QMP {command}: {response.GetRawText()}");
                return value.Clone();
            }
        }

        private async Task SendAsync(string command, object? arguments, CancellationToken token)
        {
            string message = arguments is null ? JsonSerializer.Serialize(new { execute = command }) :
                JsonSerializer.Serialize(new { execute = command, arguments });
            await process.StandardInput.WriteLineAsync(message.AsMemory(), token);
            await process.StandardInput.FlushAsync(token);
        }

        private async Task<JsonDocument> ReadAsync(CancellationToken token)
        {
            string? line = await process.StandardOutput.ReadLineAsync(token);
            if (line is null)
                throw new EndOfStreamException("QEMU closed its QMP monitor.");
            return JsonDocument.Parse(line);
        }
    }

    private sealed class WithBootToolsAttribute : FactAttribute
    {
        public WithBootToolsAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")) ||
                !File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")))
                Skip = "Set ARCTICC_TEST_GCC and ARCTICC_TEST_QEMU to run the diskless graphics test.";
        }
    }
}
