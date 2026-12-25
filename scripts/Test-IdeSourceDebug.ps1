# Exercise the real key handlers, inspector and stdio worker without showing
# a window or sending keyboard input to the user's desktop.
param([Parameter(Mandatory = $true)][string] $IdePath, [string] $NativeToolchainDirectory)
$ErrorActionPreference = 'Stop'
$ide = (Resolve-Path -LiteralPath $IdePath).Path
if ([IO.Path]::GetExtension($ide) -eq '.exe') { $ide = [IO.Path]::ChangeExtension($ide, '.dll') }
if ([IO.Path]::GetFileName($ide) -ne 'ArcticC.Ide.dll' -or !(Test-Path -LiteralPath $ide)) {
    throw 'Pass the path to the built ArcticC.Ide.exe or ArcticC.Ide.dll.'
}
if ($NativeToolchainDirectory) {
    $NativeToolchainDirectory = (Resolve-Path -LiteralPath $NativeToolchainDirectory).Path
    foreach ($tool in @('gcc.exe', 'gdb.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $NativeToolchainDirectory $tool))) { throw "Missing $tool." }
    }
}

$scratch = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('arcticc-ide-source-' + [Guid]::NewGuid().ToString('N')))
try {
    [IO.File]::WriteAllText((Join-Path $scratch.FullName 'Probe.csproj'), @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <NuGetAudit>false</NuGetAudit>
    <RestoreSources>$(MSBuildProjectDirectory)</RestoreSources>
  </PropertyGroup>
</Project>
'@)
    [IO.File]::WriteAllText((Join-Path $scratch.FullName 'Probe.cs'), @'
using System.Diagnostics;
using System.Reflection;

static class Probe
{
    [STAThread]
    static void Main(string[] args)
    {
        using var timeout = new System.Threading.Timer(_ => Environment.Exit(2), null, 60000, Timeout.Infinite);
        Directory.SetCurrentDirectory(args[1]);
        Environment.SetEnvironmentVariable("PATH", args[1]);
        Environment.SetEnvironmentVariable("ARCTICC_GDB", Path.Combine(args[1], "missing.exe"));
        var type = Assembly.LoadFrom(args[0]).GetType("ArcticC.Ide.EditorForm", true);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        using var form = (Form)Activator.CreateInstance(type, flags, null, [null, null], null);
        _ = form.Handle;

        object Call(string name, params object[] values) => type.GetMethod(name, flags).Invoke(form, values);
        T Field<T>(string name) => (T)type.GetField(name, flags).GetValue(form);
        T Property<T>(string name) => (T)type.GetProperty(name, flags).GetValue(form);
        // A hidden RichTextBox can cache its previous document. Read the
        // selected output channel directly, including any debugger messages.
        string Output()
        {
            var history = Field<System.Collections.IDictionary>("outputHistory");
            object active = history[Field<object>("visibleOutputChannel")];
            return active?.GetType().GetProperty("Text", flags).GetValue(active).ToString() ?? "";
        }
        void Key(Keys keys) => Call("ProcessDebugKey", keys);
        void Check(bool ok, string description)
        {
            if (!ok) throw new Exception(description + " / " + Field<Label>("debugStatus").Text +
                " / " + Output());
        }
        void Wait(Func<bool> ready, string description)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.ElapsedMilliseconds < 20000)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Check(ready(), description);
        }
        bool Paused(int line) => Property<bool>("IsDebugPaused") && Field<int?>("executionLine") == line;
        bool Variable(string name, string value) => Field<ListView>("debugVariables").Items.Cast<ListViewItem>()
            .Any(item => item.Text == name && item.SubItems[1].Text == value && item.SubItems[2].Text == "number");
        void Open(string file, string source)
        {
            File.WriteAllText(file, source);
            Check((bool)Call("OpenPath", Path.GetFullPath(file)), "Open source");
        }
        Open("test file.arcticc", """
            func twice(x) {
                result = x * 2;
                return result;
            }
            answer = twice(21);
            print(answer);
            print(readLine());
            """);
        var editor = Property<TextBoxBase>("editor");
        editor.Select(editor.GetFirstCharIndexFromLine(1), 0);
        Key(Keys.F9);
        Key(Keys.F6);
        Wait(() => Paused(2), "F6 did not stop at the breakpoint");
        Check(Variable("x", "21"), "Parameter");
        Check(Field<TextBox>("debugDetails").Text.Contains("twice"), "Call stack");
        Check(Field<ComboBox>("debugViews").Items.Count == 2, "Inspector views");
        Key(Keys.F9);
        Wait(() => Paused(2) && Property<HashSet<int>>("breakpoints").Count == 0, "Remove breakpoint while paused");
        Key(Keys.F10);
        Wait(() => Paused(3), "F10");
        Check(Variable("result", "42"), "Local variable");
        Key(Keys.F6);
        var input = Field<TextBox>("consoleInput");
        Wait(() => input.Enabled, "ReadLine prompt");
        input.Text = "\u017Divjo";
        ((Task)Call("SendDebugInputAsync")).GetAwaiter().GetResult();
        Wait(() => !Property<bool>("IsDebugging"), "Finish");
        Check(Output().Trim() == "42\u017Divjo", "Unicode I/O");

        Open("loop.arcticc", "while (true) { x = 1; }");
        Key(Keys.F6);
        Wait(() => Paused(1), "Entry stop without breakpoints");
        Key(Keys.F6);
        Wait(() => Field<bool>("debugInferiorRunning"), "Continue");
        Call("StopProgram");
        Wait(() => !Property<bool>("IsDebugging"), "Stop infinite loop");
        Check(!Property<TextBoxBase>("editor").ReadOnly, "Editor stayed locked");
        Console.WriteLine("PASS Source debugging without GCC/GDB, F6/F9/F10, inspection, Unicode I/O and Stop.");

        Directory.CreateDirectory("sample");
        File.WriteAllText("sample/arcticc.json", """{"dependencies":{}}""");
        File.WriteAllText("sample/main.arcticc", """
            import "helper.arcticc" as helper;
            print(helper.value());
            """);
        Open("sample/helper.arcticc", """
            export func value() {
                local x = 7;
                return x;
            }
            """);
        editor = Property<TextBoxBase>("editor");
        editor.Select(editor.GetFirstCharIndexFromLine(1), 0);
        Key(Keys.F9);
        Key(Keys.F6);
        Wait(() => Paused(2), "Imported breakpoint");
        Check(Property<string>("documentPath").EndsWith("helper.arcticc"), "Show imported source");
        Key(Keys.F10);
        Wait(() => Paused(3), "Step in module");
        Check(Variable("x", "7"), "Module variable");
        Key(Keys.F6);
        Wait(() => !Property<bool>("IsDebugging"), "Finish project");
        Check(Output().Trim() == "7", "Project output");
        Console.WriteLine("PASS Project entry, breakpoint in an open module, step and return.");

        editor.Select(editor.GetFirstCharIndexFromLine(1), 0);
        Key(Keys.F9);
        Check(Property<HashSet<int>>("breakpoints").Count == 0, "Remove module breakpoint");
        Directory.CreateDirectory("sample/work");
        File.WriteAllText("sample/work/marker", "profile");
        File.WriteAllText("sample/custom.arcticc", """
            import "std:fs" as fs;
            result = fs.readText("marker");
            print(result.text);
            print(args()[0]);
            print(readLine());
            """);
        // Configure the project in memory only. Do not write to the user's settings.
        var profiles = type.GetField("runProfiles", flags);
        var original = profiles.GetValue(form);
        profiles.SetValue(form, System.Text.Json.JsonSerializer.Deserialize("""
            {"Selected":"probe","Profiles":[{"Name":"probe","Entry":"custom.arcticc","WorkingDirectory":"work","Arguments":[" arg"]}]}
            """, profiles.FieldType));
        Key(Keys.F6);
        Wait(() => Property<bool>("IsDebugPaused"), "Profile startup");
        Check(Property<string>("documentPath").EndsWith("custom.arcticc"), "Profile entry");
        Key(Keys.F6);
        Wait(() => input.Enabled, "Profile input");
        Check(Output() == "profile arg", "Profile working directory or argument");
        Call("StopProgram");
        Wait(() => !Property<bool>("IsDebugging"), "Cancel console input");
        profiles.SetValue(form, original);
        Console.WriteLine("PASS Interpreter profile entry, working directory, arguments and Stop during readLine.");

        // GDB is deliberately unavailable. This command must select the native
        // inspector, report the missing tools and unlock the window again.
        Key(Keys.Control | Keys.F6);
        Wait(() => !Property<bool>("IsDebugging"), "Explicit native debug");
        Check(Field<ComboBox>("debugViews").Items.Count == 5, "Native inspector unavailable");
        Check(Field<System.Collections.IList>("operationProblems").Count > 0 && Output().Length > 0, "Missing native tool diagnostic");
        Console.WriteLine("PASS Ctrl+F6 selected native debugging and reported the unavailable toolchain.");

        if (args.Length > 2)
        {
            Environment.SetEnvironmentVariable("PATH", args[2] + ";" + Environment.SystemDirectory);
            Environment.SetEnvironmentVariable("ARCTICC_GDB", Path.Combine(args[2], "gdb.exe"));
            Key(Keys.Control | Keys.F6);
            Wait(() => Property<bool>("IsDebugPaused") || !Property<bool>("IsDebugging"), "Waiting for GDB");
            Check(Property<bool>("IsDebugPaused"), "GDB did not pause");
            Key(Keys.F6);
            Wait(() => !Property<bool>("IsDebugging"), "Continue GDB");
            Check(Output().Trim() == "7", "GDB output");
            Console.WriteLine("PASS Ctrl+F6 started native GDB and F6 continued after a source session.");
        }
    }
}
'@)
    dotnet build (Join-Path $scratch.FullName 'Probe.csproj') -c Release --nologo
    if ($LASTEXITCODE) { throw 'Could not build the IDE debug probe.' }
    $probeArgs = @($ide, $scratch.FullName)
    if ($NativeToolchainDirectory) { $probeArgs += $NativeToolchainDirectory }
    dotnet (Join-Path $scratch.FullName 'bin/Release/net10.0-windows/Probe.dll') @probeArgs
    if ($LASTEXITCODE) { throw "IDE debug probe failed with exit code $LASTEXITCODE." }
}
finally {
    $scratch.Delete($true)
}
