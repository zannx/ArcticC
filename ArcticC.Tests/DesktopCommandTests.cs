using ArcticC.Runtime;
using ArcticC.Tooling;
using static ArcticC.Tooling.DesktopNative;

namespace ArcticC.Tests;

public sealed class DesktopCommandTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-desktop-");
    private string Entry => Path.Combine(root.FullName, "main.arcticc");
    public void Dispose() => root.Delete(true);

    private const string Source = """
        import "std:desktop" as ui;
        local visits = 0;
        func desktop(action, fields) {
            local text = "Ready";
            if (action == "exit") {
                return ui.close();
            }
            if (action == "save") {
                visits = visits + 1;
                text = $"{visits} " + fields["name"] + " " + fields["urgent"] + " " + fields["index"];
            }
            return ui.window("Čas", [
                ui.label(text), ui.input("name", "Task", "A"),
                ui.checkbox("urgent", "Priority"), ui.listbox("index", "Queue", ["A","B"]),
                ui.button("save", "Save"), ui.button("later", "Later", false), ui.button("exit", "Close")
            ]);
        }
        """;

    [Fact]
    public void ReplaySendsOnlyValidActionsWithDefaultsAndKeepsGlobalState()
    {
        File.WriteAllText(Entry, Source);
        const string events = """
            {"click":"save","fields":{"name":"Žiga","urgent":"true","index":"1"}}
            {"click":"save"}
            {"click":"exit"}
            """;
        var output = new StringWriter();
        var error = new StringWriter();
        int result = Program.Run(["desktop", root.FullName, "--headless"], new StringReader(events), output, error);
        Assert.True(result == 0, error.ToString());
        string[] lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.Equal("Ready", DesktopView.Parse(lines[0])!.Controls[0].Text);
        Assert.Equal("1 Žiga true 1", DesktopView.Parse(lines[1])!.Controls[0].Text);
        Assert.Equal("2 A false -1", DesktopView.Parse(lines[2])!.Controls[0].Text);
        Assert.Equal("null", lines[3]);
    }

    [Theory]
    [InlineData("""{"click":"later"}""")]
    [InlineData("""{"click":"missing"}""")]
    [InlineData("""{"click":"save","fields":{"other":"x"}}""")]
    [InlineData("""{"click":"save","field":{"name":"x"}}""")]
    [InlineData("""{"click":"save","fields":{"urgent":"yes"}}""")]
    [InlineData("""{"click":"save","fields":{"index":"2"}}""")]
    [InlineData("""{"click":"save","fields":{"index":0}}""")]
    [InlineData("""{"click":"save","fields":{"name":"x\u0000y"}}""")]
    [InlineData("""{"click":"save","click":"exit"}""")]
    [InlineData("""{"click":"save","fields":{"name":"\uD800"}}""")]
    [InlineData("bad json")]
    public void InvalidReplayDoesNotReachHandler(string line)
    {
        File.WriteAllText(Entry, Source);
        var error = new StringWriter();
        Assert.Equal(2, Program.Run(["desktop", Entry, "--headless"], new StringReader(line), TextWriter.Null, error));
        Assert.NotEmpty(error.ToString());
    }

    [Theory]
    [InlineData("""ui.button("go","Go"), ui.input("go","Name")""")]
    [InlineData("""ui.checkbox("", "Flag")""")]
    [InlineData("""ui.listbox("choices","Choices",[],0)""")]
    [InlineData("""ui.listbox("choices","Choices",[3])""")]
    [InlineData("""ui.button("go","Go",1)""")]
    [InlineData("""ui.input("name","Name",false)""")]
    [InlineData("""ui.input("name","Name","long",3)""")]
    [InlineData("")]
    public void RejectsInvalidLayouts(string widgets)
    {
        File.WriteAllText(Entry, $$"""
            import "std:desktop" as ui;
            func desktop(action, fields) { return ui.window("View", [{{widgets}}]); }
            """);
        var error = new StringWriter();
        Assert.Equal(2, Program.Run(["desktop", Entry, "--headless"], TextReader.Null, TextWriter.Null, error));
        Assert.NotEmpty(error.ToString());
    }

    [Fact]
    public void HostIsNotAvailableToRestrictedPrograms()
    {
        File.WriteAllText(Entry, Source);
        var error = new StringWriter();
        Assert.Equal(2, Program.Run(["desktop", Entry, "--safe"], TextReader.Null, TextWriter.Null, error));
        using var scope = SafeExecutionPolicy.Enter(root.FullName, false, false);
        Assert.Equal(2, Program.Run(["desktop", Entry, "--headless"], TextReader.Null, TextWriter.Null, error));
        Assert.Contains("trusted local execution", error.ToString());
    }

    [Fact]
    public void MissingHandlerOrInvalidResultGivesActionableError()
    {
        File.WriteAllText(Entry, "func desktop(one) { return one; }");
        var error = new StringWriter();
        Assert.Equal(2, Program.Run(["desktop", Entry, "--headless"], TextReader.Null, TextWriter.Null, error));
        Assert.Contains("desktop(action, fields)", error.ToString());
        File.WriteAllText(Entry, "func desktop(action, fields) { return 1; }");
        Assert.Equal(1, Program.Run(["desktop", Entry, "--headless"], TextReader.Null, TextWriter.Null, error));
        Assert.Contains("must return a string", error.ToString());
    }

    [Fact]
    public void WindowsControlsSendRealClicksAndReadUnicodeWithoutDisplayingWindow()
    {
        if (!OperatingSystem.IsWindows()) return;
        File.WriteAllText(Entry, Source);
        var session = new DesktopSession(Entry);
        using var window = new DesktopWindow(session);
        Assert.False(IsWindowVisible(window.Handle));
        Assert.True(SetWindowTextW(window.Control("name"), "Čaj"));
        SendMessageW(window.Control("urgent"), BM_CLICK, 0, 0);
        Assert.Equal(1, (int)SendMessageW(window.Control("index"), LB_SETCURSEL, 1, 0));
        SendMessageW(window.Control("save"), BM_CLICK, 0, 0);
        window.ProcessPending();
        Assert.Equal("1 Čaj true 1", session.View!.Controls[0].Text);
        Assert.False(IsWindowVisible(window.Handle));
        SendMessageW(window.Control("exit"), BM_CLICK, 0, 0);
        window.ProcessPending();
        Assert.Null(session.View);
    }
}
