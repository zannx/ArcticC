using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class VisualProjectHostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostedNamedFieldsKeepValuesSeparateAndRejectUnexpectedKeys(bool inspect)
    {
        string root = Directory.CreateTempSubdirectory("arcticc-form-").FullName;
        using var output = new ReadyOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Task? host = null;
        try
        {
            File.WriteAllText(Path.Combine(root, ProjectManifest.ManifestFileName), """{"dependencies":{}}""");
            File.WriteAllText(Path.Combine(root, ProjectWorkspace.LayoutFileName), """
                <Window>
                  <TextBox Name="input" Label="Name" />
                  <StackPanel>
                    <TextBox Field="city" Label="City" />
                    <TextBox Field="notes" Label="Notes" Multiline="true" />
                    <TextBox Field="token" Label="Ticket" />
                  </StackPanel>
                  <Button Text="Show" Click="Show" />
                  <Button Text="Legacy" Click="Legacy" />
                  <Button Text="Replace" Click="Change" ResultTarget="Input" />
                  <Button Text="Fail" Click="Fail" />
                </Window>
                """);
            File.WriteAllText(Path.Combine(root, ProjectWorkspace.MainFileName), """
                func Show(input, fields) {
                    local summary = input + "|" + fields["city"] + "|" + fields["token"] + "|" + fields["notes"];
                    fields["city"] = "handler copy";
                    return summary;
                }
                func Legacy(input) { return "Legacy " + input; }
                func Change(input, fields) { return fields["city"]; }
                func Fail(input, fields) { return 12; }
                """);
            host = VisualProjectHost.RunAsync(root, "127.0.0.1", 0, output, stop.Token);
            if (await Task.WhenAny(output.Address.Task, host).WaitAsync(stop.Token) == host)
                await host;
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
                { BaseAddress = new Uri(await output.Address.Task.WaitAsync(stop.Token)) };
            string home = inspect ? VisualLayoutInspector.PagePath : "/";
            string route = inspect ? VisualLayoutInspector.EventPath : "/event";
            string page = await client.GetStringAsync(home, stop.Token);
            string token = Regex.Match(page, "name=\"token\" value=\"([A-F0-9]+)\"").Groups[1].Value;
            Assert.NotEmpty(token);
            Assert.Contains("name=\"field.token\"", page);
            const string notes = "<b>Čaj</b>\n&";
            async Task<string> Post(string name, HttpStatusCode expected, string? extra = null)
            {
                var pairs = new List<KeyValuePair<string, string>>
                {
                    new("token", token), new(name == "Change" ? "inputHandler" : "handler", name),
                    new("input", "Eva"), new("field.city", "Bled"), new("field.notes", notes)
                };
                if (extra != null) pairs.Add(new(extra, "extra"));
                using var form = new FormUrlEncodedContent(pairs);
                using var response = await client.PostAsync(route, form, stop.Token);
                Assert.Equal(expected, response.StatusCode);
                return await response.Content.ReadAsStringAsync(stop.Token);
            }

            string shown = await Post("Show", HttpStatusCode.OK, "field.token");
            Assert.Contains("Eva|Bled|extra|" + notes, WebUtility.HtmlDecode(shown));
            Assert.DoesNotContain("<b>", shown);
            Assert.Contains("name=\"field.city\" value=\"Bled\"", shown);
            Assert.Contains("Eva|Bled||", await Post("Show", HttpStatusCode.OK));
            Assert.Contains("Legacy Eva", await Post("Legacy", HttpStatusCode.OK));
            string changed = await Post("Change", HttpStatusCode.OK);
            Assert.Contains("name=\"input\" value=\"Bled\"", changed);
            Assert.Contains(HtmlEncoder.Default.Encode(notes), changed);
            Assert.Contains("name=\"field.city\" value=\"Bled\"", await Post("Fail", HttpStatusCode.InternalServerError));
            await Post("Show", HttpStatusCode.BadRequest, "field.city");
            await Post("Show", HttpStatusCode.BadRequest, "field.unknown");
            Assert.DoesNotContain("Bled", await client.GetStringAsync(home, stop.Token));
            if (inspect)
            {
                string path = Path.Combine(root, ProjectWorkspace.LayoutFileName);
                File.WriteAllText(path, File.ReadAllText(path).Replace("Field=\"notes\"", "Field=\"comment\""));
                // A second tab submits the old form after the first has refreshed the layout.
                Assert.Contains("name=\"field.comment\"", await Post("Show", HttpStatusCode.Conflict));
                string conflict = await Post("Show", HttpStatusCode.Conflict);
                Assert.Contains("name=\"field.city\" value=\"Bled\"", conflict);
                Assert.DoesNotContain(HtmlEncoder.Default.Encode(notes), conflict);
            }
        }
        finally
        {
            await stop.CancelAsync();
            try { if (host is not null) await host; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { Directory.Delete(root, recursive: true); }
        }
    }

    [Fact]
    public void InspectorIsAvailableOnlyForLoopbackHostedProjects()
    {
        Assert.True(VisualProjectHost.AllowsInspector(IPAddress.Loopback, freestanding: false));
        Assert.False(VisualProjectHost.AllowsInspector(IPAddress.Loopback, freestanding: true));
        Assert.False(VisualProjectHost.AllowsInspector(IPAddress.Any, freestanding: false));
        Assert.False(VisualProjectHost.AllowsInspector(IPAddress.Parse("192.0.2.1"), freestanding: false));
    }

    [Fact]
    public async Task InspectorIsOptInAndPreservesTheHostedFormAction()
    {
        string root = Directory.CreateTempSubdirectory("arcticc-inspector-test-").FullName;
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        string layout = Path.Combine(root, ProjectWorkspace.LayoutFileName);
        string source = Path.Combine(root, ProjectWorkspace.MainFileName);
        using var output = new ReadyOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task? host = null;
        try
        {
            File.WriteAllText(manifest, """{"dependencies":{}}""");
            File.WriteAllText(layout, """
                <Window Title="ArcticC">
                  <StackPanel>
                    <TextBox Name="input" />
                    <Button Text="Pozdravi" Click="Pozdravi" />
                    <TextBlock Text="&lt;script&gt;" />
                  </StackPanel>
                </Window>
                """);
            File.WriteAllText(source, """
                func Pozdravi(input) { return "Živjo, " + input; }
                """);
            host = VisualProjectHost.RunAsync(root, "127.0.0.1", 0, output, stop.Token);
            if (await Task.WhenAny(output.Address.Task, host).WaitAsync(stop.Token) == host)
                await host;
            var address = new Uri(await output.Address.Task.WaitAsync(stop.Token));
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address };

            using HttpResponseMessage home = await client.GetAsync("/", stop.Token);
            home.EnsureSuccessStatusCode();
            string normal = await home.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains("action=\"/event\"", normal, StringComparison.Ordinal);
            Assert.DoesNotContain("data-arctic-widget", normal, StringComparison.Ordinal);
            Assert.DoesNotContain("script-src", Assert.Single(home.Headers.GetValues("Content-Security-Policy")),
                StringComparison.Ordinal);

            using HttpResponseMessage preview = await client.GetAsync(VisualLayoutInspector.PagePath, stop.Token);
            preview.EnsureSuccessStatusCode();
            string page = await preview.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains("id=\"arctic-layout-inspector\"", page, StringComparison.Ordinal);
            Assert.Contains("data-layout-inspector", page, StringComparison.Ordinal);
            Assert.Contains("action=\"/event?inspect=1\"", page, StringComparison.Ordinal);
            Assert.Contains("data-arctic-kind=\"Button\" data-arctic-label=\"Pozdravi\"", page, StringComparison.Ordinal);
            Assert.Contains("data-arctic-kind=\"TextBlock\" data-arctic-label=\"&lt;script&gt;\"", page, StringComparison.Ordinal);
            Assert.Contains("script-src 'self'", Assert.Single(preview.Headers.GetValues("Content-Security-Policy")),
                StringComparison.Ordinal);
            string token = Regex.Match(page, "name=\"token\" value=\"([A-F0-9]+)\"").Groups[1].Value;
            Assert.NotEmpty(token);

            using HttpResponseMessage script = await client.GetAsync(VisualLayoutInspector.ScriptPath, stop.Token);
            script.EnsureSuccessStatusCode();
            Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
            Assert.Contains("getBoundingClientRect", await script.Content.ReadAsStringAsync(stop.Token), StringComparison.Ordinal);

            using HttpResponseMessage answer = await PostAsync(client, "Pozdravi", "<script>", token, stop.Token,
                route: VisualLayoutInspector.EventPath);
            answer.EnsureSuccessStatusCode();
            string response = await answer.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains(HtmlEncoder.Default.Encode("Živjo, <script>"), response, StringComparison.Ordinal);
            Assert.Contains("name=\"input\" value=\"&lt;script&gt;\"", response, StringComparison.Ordinal);
            Assert.Contains("id=\"arctic-layout-inspector\"", response, StringComparison.Ordinal);

            using HttpResponseMessage missingToken = await PostAsync(client, "Pozdravi", "ime", "", stop.Token,
                route: VisualLayoutInspector.EventPath);
            Assert.Equal(HttpStatusCode.Forbidden, missingToken.StatusCode);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                if (host is not null)
                    await host;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                File.Delete(manifest);
                File.Delete(layout);
                File.Delete(source);
                Directory.Delete(root);
            }
        }
    }

    [Fact]
    public async Task InspectorReloadKeepsLastValidSnapshotAndRejectsAnOldForm()
    {
        string root = Directory.CreateTempSubdirectory("arcticc-inspector-reload-test-").FullName;
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        string layout = Path.Combine(root, ProjectWorkspace.LayoutFileName);
        string source = Path.Combine(root, ProjectWorkspace.MainFileName);
        string module = Path.Combine(root, "greeting.arcticc");
        using var output = new ReadyOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task? host = null;
        try
        {
            File.WriteAllText(manifest, """{"dependencies":{}}""");
            File.WriteAllText(layout, """
                <Window Title="Original">
                    <TextBox Name="input" />
                    <Button Text="Send" Click="Send" />
                </Window>
                """);
            File.WriteAllText(source, """
                import "greeting.arcticc";
                func Send(input) { return Greeting(input); }
                """);
            File.WriteAllText(module, """func Greeting(input) { return "ORIGINAL " + input; }""");
            host = VisualProjectHost.RunAsync(root, "127.0.0.1", 0, output, stop.Token);
            if (await Task.WhenAny(output.Address.Task, host).WaitAsync(stop.Token) == host)
                await host;
            var address = new Uri(await output.Address.Task.WaitAsync(stop.Token));
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address };

            string first = await client.GetStringAsync(VisualLayoutInspector.PagePath, stop.Token);
            string firstToken = ReadToken(first);
            Assert.NotEmpty(firstToken);
            var original = await ReadState();
            Assert.True(original.Version > 0);
            Assert.Null(original.Diagnostic);

            File.WriteAllText(module, """func Greeting(input) { return "NEW DEPENDENCY " + input; }""");
            using HttpResponseMessage pinned = await PostAsync(client, "Send", "draft", firstToken, stop.Token,
                route: VisualLayoutInspector.EventPath);
            pinned.EnsureSuccessStatusCode();
            Assert.Contains("ORIGINAL draft", await pinned.Content.ReadAsStringAsync(stop.Token), StringComparison.Ordinal);

            File.WriteAllText(layout, "<Window");
            var invalid = await WaitForState(state => state.Diagnostic is not null);
            Assert.Equal(original.Version, invalid.Version);
            Assert.Contains(ProjectWorkspace.LayoutFileName, invalid.Diagnostic, StringComparison.Ordinal);
            string retained = await client.GetStringAsync(VisualLayoutInspector.PagePath, stop.Token);
            Assert.Contains("<title>Original</title>", retained, StringComparison.Ordinal);
            Assert.Equal(firstToken, ReadToken(retained));

            File.WriteAllText(layout, """
                <Window Title="Changed layout">
                    <ConstraintLayout Height="200">
                        <TextBox Name="input" Width="180" LeftTo="parent.Left" TopTo="parent.Top" />
                        <Button Text="Send" Click="Send" LeftTo="parent.Left" TopTo="parent.Top" TopMargin="60" />
                    </ConstraintLayout>
                </Window>
                """);
            File.WriteAllText(source, """
                import "greeting.arcticc";
                func Send(input) { return "REVISED " + Greeting(input); }
                """);
            var revised = await WaitForState(state => state.Version > original.Version);
            Assert.Null(revised.Diagnostic);
            string updated = await client.GetStringAsync(VisualLayoutInspector.PagePath, stop.Token);
            Assert.Contains("<title>Changed layout</title>", updated, StringComparison.Ordinal);
            Assert.Contains(VisualLayoutInspector.ConstraintPath, updated, StringComparison.Ordinal);
            string nextToken = ReadToken(updated);
            Assert.NotEmpty(nextToken);
            Assert.NotEqual(firstToken, nextToken);
            using HttpResponseMessage layoutScript = await client.GetAsync(VisualLayoutInspector.ConstraintPath, stop.Token);
            layoutScript.EnsureSuccessStatusCode();

            using HttpResponseMessage stale = await PostAsync(client, "Send", "draft", firstToken, stop.Token,
                route: VisualLayoutInspector.EventPath);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            string conflict = await stale.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains("value=\"draft\"", conflict, StringComparison.Ordinal);
            Assert.DoesNotContain("REVISED NEW DEPENDENCY draft", conflict, StringComparison.Ordinal);
            using HttpResponseMessage updatedResult = await PostAsync(client, "Send", "draft", nextToken, stop.Token,
                route: VisualLayoutInspector.EventPath);
            updatedResult.EnsureSuccessStatusCode();
            Assert.Contains("REVISED NEW DEPENDENCY draft", await updatedResult.Content.ReadAsStringAsync(stop.Token),
                StringComparison.Ordinal);

            string normal = await client.GetStringAsync("/", stop.Token);
            Assert.Contains("<title>Original</title>", normal, StringComparison.Ordinal);
            Assert.DoesNotContain("data-layout-inspector", normal, StringComparison.Ordinal);
            Assert.NotEqual(nextToken, ReadToken(normal));

            async Task<(long Version, string? Diagnostic)> ReadState()
            {
                string body = await client.GetStringAsync(VisualLayoutInspector.StatePath, stop.Token);
                using var json = JsonDocument.Parse(body);
                return (json.RootElement.GetProperty("version").GetInt64(), json.RootElement.GetProperty("diagnostic").GetString());
            }

            async Task<(long Version, string? Diagnostic)> WaitForState(Func<(long Version, string? Diagnostic), bool> matches)
            {
                while (true)
                {
                    var state = await ReadState();
                    if (matches(state))
                        return state;
                    await Task.Delay(50, stop.Token);
                }
            }

            static string ReadToken(string page) => Regex.Match(page, "name=\"token\" value=\"([A-F0-9]+)\"").Groups[1].Value;
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                if (host is not null)
                    await host;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                File.Delete(manifest);
                File.Delete(layout);
                File.Delete(source);
                File.Delete(module);
                Directory.Delete(root);
            }
        }
    }

    [Theory]
    [InlineData("""{"dependencies":{}}""")]
    [InlineData("""{"target":"freestanding","dependencies":{}}""")]
    public async Task HtmlHostRequiresPixelPreviewForATerminal(string manifestSource)
    {
        string root = Directory.CreateTempSubdirectory("arcticc-terminal-host-test-").FullName;
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        string layout = Path.Combine(root, ProjectWorkspace.LayoutFileName);
        try
        {
            File.WriteAllText(manifest, manifestSource);
            File.WriteAllText(layout, "<Window Title='Terminal' Terminal='true' />");

            VisualMarkupException error = await Assert.ThrowsAsync<VisualMarkupException>(() =>
                VisualProjectHost.RunAsync(root, "127.0.0.1", 0, TextWriter.Null, CancellationToken.None));

            Assert.Contains("arcticc serve <project> --pixels", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(manifest);
            File.Delete(layout);
            Directory.Delete(root);
        }
    }

    [Fact]
    public async Task HostsMarkupAndInvokesOnlyTheDeclaredFormEvent()
    {
        string root = Directory.CreateTempSubdirectory("arcticc-visual-test-").FullName;
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        string layout = Path.Combine(root, ProjectWorkspace.LayoutFileName);
        string source = Path.Combine(root, ProjectWorkspace.MainFileName);
        string icon = Path.Combine(root, "open.png");
        const string embeddedIcon = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGMwaKj4DwAENAIo+UdVAgAAAABJRU5ErkJggg==";
        using var output = new ReadyOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task? host = null;
        try
        {
            File.WriteAllText(manifest, "{\"dependencies\":{}}");
            File.WriteAllBytes(icon, Convert.FromBase64String(embeddedIcon));
            File.WriteAllText(layout, """
                <Window Title="ArcticC">
                  <StackPanel>
                    <TextBox Name="input" Placeholder="Vnesi ime" />
                    <Button Text="Pozdravi" Click="Pozdravi" Image="open.png" CornerRadius="8" />
                  </StackPanel>
                </Window>
                """);
            File.WriteAllText(source, """
                func Pozdravi(input) { return "Živjo, " + input; }
                func Private(input) { return "skrito"; }
                """);
            host = VisualProjectHost.RunAsync(root, "127.0.0.1", 0, output, stop.Token);
            if (await Task.WhenAny(output.Address.Task, host).WaitAsync(stop.Token) == host)
                await host;
            var address = new Uri(await output.Address.Task.WaitAsync(stop.Token));
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address };

            using HttpResponseMessage home = await client.GetAsync("/", stop.Token);
            home.EnsureSuccessStatusCode();
            string start = await home.Content.ReadAsStringAsync(stop.Token);
            string token = Regex.Match(start, "name=\"token\" value=\"([A-F0-9]+)\"").Groups[1].Value;
            Assert.NotEmpty(token);
            Assert.Contains("Pozdravi", start, StringComparison.Ordinal);
            Assert.Contains(HtmlEncoder.Default.Encode("data:image/png;base64," + embeddedIcon), start, StringComparison.Ordinal);
            Assert.Contains("border-radius:8px;", start, StringComparison.Ordinal);
            Assert.Contains("img-src data:", Assert.Single(home.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);

            using HttpResponseMessage answer = await PostAsync(client, "Pozdravi", "<script>", token, stop.Token);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            string page = await answer.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains(HtmlEncoder.Default.Encode("Živjo, <script>"), page, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", page, StringComparison.Ordinal);

            using HttpResponseMessage missingToken = await PostAsync(client, "Pozdravi", "ime", "", stop.Token);
            Assert.Equal(HttpStatusCode.Forbidden, missingToken.StatusCode);
            using HttpResponseMessage privateHandler = await PostAsync(client, "Private", "ime", token, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, privateHandler.StatusCode);
            using HttpResponseMessage script = await client.GetAsync(VisualConstraintBrowser.ScriptPath, stop.Token);
            Assert.Equal(HttpStatusCode.NotFound, script.StatusCode);
            using HttpResponseMessage code = await client.GetAsync("/main.arcticc", stop.Token);
            Assert.Equal(HttpStatusCode.NotFound, code.StatusCode);

            using var unexpectedHost = new HttpRequestMessage(HttpMethod.Get, address);
            unexpectedHost.Headers.Host = $"example.invalid:{address.Port}";
            using HttpResponseMessage unknown = await client.SendAsync(unexpectedHost, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                if (host is not null)
                    await host;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                File.Delete(manifest);
                File.Delete(layout);
                File.Delete(source);
                File.Delete(icon);
                Directory.Delete(root);
            }
        }
    }

    [Fact]
    public async Task HostedInputResultUsesTheClickedButtonsDeclaredTarget()
    {
        string root = Directory.CreateTempSubdirectory("arcticc-visual-input-test-").FullName;
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        string layout = Path.Combine(root, ProjectWorkspace.LayoutFileName);
        string source = Path.Combine(root, ProjectWorkspace.MainFileName);
        using var output = new ReadyOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task? host = null;
        try
        {
            File.WriteAllText(manifest, "{\"dependencies\":{}}");
            File.WriteAllText(layout, """
                <Window>
                  <TextBox Multiline="true" />
                  <Button Text="Uredi" Click="ApplyText" ResultTarget="Input" />
                  <Button Text="Prikaži" Click="ApplyText" />
                  <Button Text="Ohrani" Click="KeepText" ResultTarget="Input" />
                </Window>
                """);
            File.WriteAllText(source, """
                func ApplyText(input) { return "Novo: " + input; }
                func KeepText(input) { return null; }
                """);
            host = VisualProjectHost.RunAsync(root, "127.0.0.1", 0, output, stop.Token);
            if (await Task.WhenAny(output.Address.Task, host).WaitAsync(stop.Token) == host)
                await host;
            var address = new Uri(await output.Address.Task.WaitAsync(stop.Token));
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address };

            string start = await client.GetStringAsync("/", stop.Token);
            string token = Regex.Match(start, "name=\"token\" value=\"([A-F0-9]+)\"").Groups[1].Value;
            Assert.NotEmpty(token);
            Assert.Contains("name=\"inputHandler\" value=\"ApplyText\"", start, StringComparison.Ordinal);
            Assert.Contains("name=\"handler\" value=\"ApplyText\"", start, StringComparison.Ordinal);

            const string input = "Besedilo\n</textarea>";
            string escapedInput = HtmlEncoder.Default.Encode(input);
            string escapedResult = HtmlEncoder.Default.Encode("Novo: " + input);
            using HttpResponseMessage changed = await PostAsync(client, "ApplyText", input, token, stop.Token,
                VisualMarkup.InputHandlerField);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            string changedPage = await changed.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains($"\n{escapedResult}</textarea>", changedPage, StringComparison.Ordinal);
            Assert.DoesNotContain("<output", changedPage, StringComparison.Ordinal);

            using HttpResponseMessage feedback = await PostAsync(client, "ApplyText", input, token, stop.Token);
            Assert.Equal(HttpStatusCode.OK, feedback.StatusCode);
            string feedbackPage = await feedback.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains($"\n{escapedInput}</textarea>", feedbackPage, StringComparison.Ordinal);
            Assert.Contains($"<output aria-live=\"polite\">{escapedResult}</output>", feedbackPage, StringComparison.Ordinal);

            using HttpResponseMessage kept = await PostAsync(client, "KeepText", input, token, stop.Token,
                VisualMarkup.InputHandlerField);
            Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
            string keptPage = await kept.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains($"\n{escapedInput}</textarea>", keptPage, StringComparison.Ordinal);
            Assert.DoesNotContain("<output", keptPage, StringComparison.Ordinal);

            using HttpResponseMessage wrongTarget = await PostAsync(client, "KeepText", input, token, stop.Token);
            Assert.Equal(HttpStatusCode.BadRequest, wrongTarget.StatusCode);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                if (host is not null)
                    await host;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                File.Delete(manifest);
                File.Delete(layout);
                File.Delete(source);
                Directory.Delete(root);
            }
        }
    }

    [Fact]
    public async Task HostedConstraintsServeValidatedPlanAndKeepNormalFormEvents()
    {
        string root = Directory.CreateTempSubdirectory("arcticc-visual-constraint-test-").FullName;
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        string layout = Path.Combine(root, ProjectWorkspace.LayoutFileName);
        string source = Path.Combine(root, ProjectWorkspace.MainFileName);
        using var output = new ReadyOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task? host = null;
        try
        {
            File.WriteAllText(manifest, """{"dependencies":{}}""");
            File.WriteAllText(layout, """
                <Window>
                  <ConstraintLayout Width="580" Height="248">
                    <Button LayoutId="save" LeftTo="entry.Right" RightTo="parent.Right" LeftMargin="12"
                            TopTo="parent.Top" Width="Match" Text="Shrani" Click="SaveText" ResultTarget="Input" />
                    <TextBox LayoutId="entry" LeftTo="parent.Left" TopTo="parent.Top" Width="120" Height="84" />
                    <Guideline LayoutId="middle" Orientation="Vertical" Percent="50" />
                    <Barrier LayoutId="rightEdge" Edge="Right" References="entry,middle" Margin="4" />
                  </ConstraintLayout>
                  <ConstraintLayout Height="60">
                    <Button LayoutId="a" Width="Match" TopTo="parent.Top" Text="Prvi" />
                    <Button LayoutId="b" Width="Match" TopTo="parent.Top" Text="Drugi" />
                    <Chain Orientation="Horizontal" References="a,b" Style="Packed" Gap="6" Weights="1,2" />
                  </ConstraintLayout>
                </Window>
                """);
            File.WriteAllText(source, """
                func SaveText(input) { return "Shranjeno: " + input; }
                """);
            host = VisualProjectHost.RunAsync(root, "127.0.0.1", 0, output, stop.Token);
            if (await Task.WhenAny(output.Address.Task, host).WaitAsync(stop.Token) == host)
                await host;
            var address = new Uri(await output.Address.Task.WaitAsync(stop.Token));
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address };

            using HttpResponseMessage home = await client.GetAsync("/", stop.Token);
            home.EnsureSuccessStatusCode();
            string csp = Assert.Single(home.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
            Assert.Contains("img-src data:", csp, StringComparison.Ordinal);
            Assert.DoesNotContain("connect-src", csp, StringComparison.Ordinal);
            string start = await home.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains("<script defer src=\"/constraint-layout.js\"></script>", start, StringComparison.Ordinal);
            Assert.Contains("<div class=\"constraint-slot\" aria-hidden=\"true\"></div>", start, StringComparison.Ordinal);
            string token = Regex.Match(start, "name=\"token\" value=\"([A-F0-9]+)\"").Groups[1].Value;
            MatchCollection plans = Regex.Matches(start, "data-constraint-layout=\"([^\"]*)\"");
            Assert.Equal(2, plans.Count);
            using JsonDocument plan = JsonDocument.Parse(WebUtility.HtmlDecode(plans[0].Groups[1].Value));
            JsonElement horizontal = plan.RootElement.GetProperty("horizontal");
            Assert.Equal(4, horizontal.GetArrayLength());
            Assert.Equal(1, horizontal[0].GetProperty("index").GetInt32());
            Assert.Equal(0, horizontal[2].GetProperty("index").GetInt32());
            Assert.Equal("match", horizontal[2].GetProperty("sizing").GetString());
            Assert.Equal(12, horizontal[2].GetProperty("nearMargin").GetInt32());
            Assert.True(horizontal[2].GetProperty("near").GetProperty("farEdge").GetBoolean());
            JsonElement barrier = horizontal[3].GetProperty("barrier");
            Assert.Equal(4, barrier.GetProperty("margin").GetInt32());
            Assert.Equal(2, barrier.GetProperty("targets").GetArrayLength());
            Assert.True(barrier.GetProperty("farEdge").GetBoolean());
            using JsonDocument chainPlan = JsonDocument.Parse(WebUtility.HtmlDecode(plans[1].Groups[1].Value));
            JsonElement[] row = chainPlan.RootElement.GetProperty("horizontal").EnumerateArray().ToArray();
            Assert.Equal(2, row.Count(step => step.GetProperty("suppliedByChain").GetBoolean()));
            JsonElement chain = Assert.Single(row, step => step.GetProperty("chain").ValueKind == JsonValueKind.Object)
                .GetProperty("chain");
            Assert.Equal("packed", chain.GetProperty("style").GetString());
            Assert.Equal(6, chain.GetProperty("gap").GetInt32());
            Assert.Equal(2, chain.GetProperty("members")[1].GetProperty("weight").GetInt32());

            using HttpResponseMessage script = await client.GetAsync(VisualConstraintBrowser.ScriptPath, stop.Token);
            script.EnsureSuccessStatusCode();
            Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
            Assert.Contains("ResizeObserver", await script.Content.ReadAsStringAsync(stop.Token), StringComparison.Ordinal);

            using HttpResponseMessage changed = await PostAsync(client, "SaveText", "osnutek", token, stop.Token,
                VisualMarkup.InputHandlerField);
            changed.EnsureSuccessStatusCode();
            string changedPage = await changed.Content.ReadAsStringAsync(stop.Token);
            Assert.Contains("name=\"input\" value=\"Shranjeno: osnutek\"", changedPage, StringComparison.Ordinal);
            Assert.Contains("data-constraint-layout=", changedPage, StringComparison.Ordinal);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                if (host is not null)
                    await host;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                File.Delete(manifest);
                File.Delete(layout);
                File.Delete(source);
                Directory.Delete(root);
            }
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string handler, string input,
        string formToken, CancellationToken token, string handlerField = VisualMarkup.HandlerField, string route = "/event")
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [handlerField] = handler,
            ["input"] = input,
            ["token"] = formToken,
        });
        return await client.PostAsync(route, form, token);
    }

    private sealed class ReadyOutput : StringWriter
    {
        internal TaskCompletionSource<string> Address { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void WriteLine(string? value)
        {
            if (value is not null && value.StartsWith("http://", StringComparison.Ordinal))
                Address.TrySetResult(value);
            base.WriteLine(value);
        }
    }
}
