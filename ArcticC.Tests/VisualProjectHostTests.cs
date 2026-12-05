using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class VisualProjectHostTests
{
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

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string handler, string input,
        string formToken, CancellationToken token, string handlerField = VisualMarkup.HandlerField)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [handlerField] = handler,
            ["input"] = input,
            ["token"] = formToken,
        });
        return await client.PostAsync("/event", form, token);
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
