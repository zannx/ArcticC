# Exercise the real dialog with a local transport double. No visible window, gh login or network.
param([Parameter(Mandatory = $true)][string] $IdePath)
$ErrorActionPreference = 'Stop'
$ide = [IO.Path]::ChangeExtension((Resolve-Path -LiteralPath $IdePath).Path, '.dll')
if ([IO.Path]::GetFileName($ide) -ne 'ArcticC.Ide.dll' -or !(Test-Path -LiteralPath $ide)) {
    throw 'Pass the path to the built ArcticC.Ide.exe or ArcticC.Ide.dll.'
}
$scratch = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('arcticc-ide-github-' + [Guid]::NewGuid().ToString('N')))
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
using System.Text;
using System.Text.Json;

static class Probe
{
    static void Check(bool ok, string error)
    {
        if (!ok) throw new Exception(error);
    }

    [STAThread]
    static void Main(string[] args)
    {
        Environment.SetEnvironmentVariable("PATH", Environment.SystemDirectory);
        string root = Directory.CreateDirectory(Path.Combine(args[1], "project")).FullName;
        File.WriteAllText(Path.Combine(root, "arcticc.json"), "{}");
        string source = Path.Combine(root, "main.arcticc");
        File.WriteAllText(source, "print(42);");
        File.WriteAllText(Path.Combine(root, "optional.arcticc"), "print(100);");
        File.WriteAllText(Path.Combine(root, ".env"), "excluded");
        int calls = 0, posts = 0;
        string login = "alice";
        Func<string, string, byte[], string> transport = (method, endpoint, body) =>
        {
            calls++;
            if (method == "POST") posts++;
            if (endpoint == "user") return JsonSerializer.Serialize(new { login });
            if (endpoint == "user/repos")
            {
                var create = JsonSerializer.Deserialize<JsonElement>(body);
                Check(create.GetProperty("private").GetBoolean(), "Expected a private repository");
                return """{"owner":{"login":"alice"},"name":"project","private":true,"is_template":false,"default_branch":"main"}""";
            }
            if (endpoint == "repos/alice/project/commits/main")
                return """{"sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","parents":[],"files":[{"filename":"README.md","status":"added"}]}""";
            if (endpoint == "graphql")
            {
                var changes = JsonSerializer.Deserialize<JsonElement>(body).GetProperty("variables")
                    .GetProperty("input").GetProperty("fileChanges").GetProperty("additions");
                var items = changes.EnumerateArray().ToDictionary(x => x.GetProperty("path").GetString(),
                    x => Encoding.UTF8.GetString(x.GetProperty("contents").GetBytesFromBase64()));
                Check(items.Count == 2 && items["main.arcticc"] == "print(42);" && items["arcticc.json"] == "{}",
                    "Unexpected upload contents");
                return """{"data":{"createCommitOnBranch":{"commit":{"oid":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}}}""";
            }
            throw new Exception("Unexpected request");
        };

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = Assembly.LoadFrom(args[0]).GetType("ArcticC.Ide.GitHubPublishDialog", true);
        var editorType = type.Assembly.GetType("ArcticC.Ide.EditorForm", true);
        using var editor = (Form)Activator.CreateInstance(editorType, flags, null, [null, null], null);
        _ = editor.Handle;
        var canPublish = editorType.GetProperty("CanPublishProject", flags);
        Check(!(bool)canPublish.GetValue(editor), "No project open");
        Check((bool)editorType.GetMethod("OpenPath", flags).Invoke(editor, [source]), "Open project source");
        Check((bool)canPublish.GetValue(editor), "Active project in the command palette");
        var explorer = editorType.GetField("explorer", flags).GetValue(editor);
        var available = (Func<bool>)explorer.GetType().GetProperty("PublishProjectAvailable", flags).GetValue(explorer);
        Check(available(), "Project root context menu");
        var constructor = type.GetConstructors(flags).Single();
        var request = transport.Method.CreateDelegate(constructor.GetParameters()[1].ParameterType, transport.Target);
        using var form = (Form)constructor.Invoke([root, request]);
        _ = form.Handle;

        T Field<T>(string name) => (T)type.GetField(name, flags).GetValue(form);
        void Run(string method)
        {
            var task = (Task)type.GetMethod(method, flags).Invoke(form, null);
            var clock = Stopwatch.StartNew();
            while (!task.IsCompleted && clock.ElapsedMilliseconds < 10000)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Check(task.IsCompleted, "Dialog timeout");
            task.GetAwaiter().GetResult();
        }
        Run("LoadSnapshotAsync");
        var files = Field<CheckedListBox>("files");
        var input = Field<TextBox>("confirmation");
        var publish = Field<Button>("publish");
        var visible = Field<CheckBox>("makePublic");
        var topic = Field<CheckBox>("addTopic");
        Check(!topic.Enabled && !topic.Checked, "Private repositories cannot set a public topic");
        Check(!visible.Checked && files.Items.Count == 3 && files.CheckedItems.Count == 0, "Unsafe defaults");
        files.SelectedIndex = files.Items.IndexOf("main.arcticc");
        Check(Field<TextBox>("preview").Text == "print(42);", "Review text");
        files.SetItemChecked(files.SelectedIndex, true);
        Run("VerifyAsync");
        Check(calls == 0, "Invalid selection must remain offline");
        files.SetItemChecked(files.Items.IndexOf("arcticc.json"), true);
        Check(calls == 0 && !publish.Enabled, "Opening a preview cannot contact GitHub");
        Run("VerifyAsync");
        input.Text = "alice/wrong";
        Run("PublishAsync");
        Check(posts == 0 && !publish.Enabled, "Invalid confirmation");
        input.Text = "alice/project";
        Check(publish.Enabled, "Exact confirmation");
        visible.Checked = true;
        Check(!publish.Enabled && input.Text == "", "Audience change");
        Check(topic.Enabled && !topic.Checked, "Topic requires opt-in");
        Run("VerifyAsync");
        input.Text = "alice/project";
        topic.Checked = true;
        Check(!publish.Enabled && input.Text == "", "Topic change");
        visible.Checked = false;
        Check(!topic.Enabled && !topic.Checked, "Clear topic for private projects");

        Run("VerifyAsync");
        input.Text = "alice/project";
        files.SetItemChecked(files.Items.IndexOf("optional.arcticc"), true);
        Check(!publish.Enabled && input.Text == "", "Selection change");
        files.SetItemChecked(files.Items.IndexOf("optional.arcticc"), false);
        Run("VerifyAsync");
        input.Text = "alice/project";
        login = "bob";
        Run("PublishAsync");
        Check(posts == 0 && !publish.Enabled, "Account identity changed");

        login = "alice";
        Run("VerifyAsync");
        input.Text = "alice/project";
        File.WriteAllText(source, "changed");
        Run("PublishAsync");
        Run("PublishAsync");
        Check(posts == 2 && !publish.Enabled && input.Text == "https://github.com/alice/project", "Publish once");
        Console.WriteLine("PASS GitHub project preview, private defaults, confirmation, account recheck and atomic upload with fake transport.");
    }
}
'@)
    dotnet build (Join-Path $scratch.FullName 'Probe.csproj') -c Release --nologo
    if ($LASTEXITCODE) { throw 'Could not build the IDE GitHub probe.' }
    dotnet (Join-Path $scratch.FullName 'bin/Release/net10.0-windows/Probe.dll') $ide $scratch.FullName
    if ($LASTEXITCODE) { throw "IDE GitHub probe failed with exit code $LASTEXITCODE." }
}
finally {
    if ($scratch.Parent.FullName -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and
        $scratch.Name -match '^arcticc-ide-github-[0-9a-f]{32}$') {
        $scratch.Delete($true)
    }
}
