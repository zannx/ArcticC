// Static site generator. Markdig is a build tool, never a browser or CLI dependency.
using System.Net;
using System.Text;
using System.Text.Json;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

string output = Path.GetFullPath(args.Single());
string template = File.ReadAllText("playground/manual/page.html");
var pipeline = new MarkdownPipelineBuilder().UsePipeTables()
    .UseAutoIdentifiers(AutoIdentifierOptions.GitHub).DisableHtml().Build();
var topics = new Dictionary<string, string>
{
    ["getting-started"] = "First steps", ["course"] = "Beginner course", ["templates"] = "Project templates",
    ["packages"] = "Packages", ["language-reference"] = "Language", ["standard-library"] = "Standard library",
    ["types"] = "Types", ["concurrency"] = "Concurrency", ["lsp"] = "Editor tools",
    ["linux-targets"] = "Linux targets", ["optimizations"] = "Optimization", ["compatibility"] = "Compatibility"
};
string Page(string name) => name == "getting-started" ? "docs.html" : $"docs-{name}.html";
string Link(string url)
{
    const string playground = "https://arcticc-playground.clean-gecko-7746.chatgpt.site/";
    if (url.StartsWith(playground + "?lesson=", StringComparison.Ordinal)) return "./" + url[playground.Length..];
    if (url == "../playground/site/course.js") return "course.js";
    const string starters = "../Examples/starters/";
    if (url.StartsWith(starters, StringComparison.Ordinal)) return "starters/" + url[starters.Length..] + ".txt";
    if (url.StartsWith('#') || url.StartsWith("https://") || url.StartsWith("http://")) return url;
    string file = url.Split('#')[0];
    if (file.EndsWith(".md") && topics.ContainsKey(file[..^3]))
        return Page(file[..^3]) + url[file.Length..];
    return new Uri(new Uri("https://github.com/zannx/ArcticC/blob/master/docs/"), url).AbsoluteUri;
}

var sections = new List<object>();
foreach (var (name, title) in topics)
{
    var document = Markdown.Parse(File.ReadAllText($"docs/{name}.md"), pipeline);
    foreach (var link in document.Descendants<LinkInline>())
        if (link.Url is { } url) link.Url = Link(url);
    var contents = new StringBuilder();
    foreach (var heading in document.Descendants<HeadingBlock>().Where(h => h.Level is 2 or 3))
    {
        var label = string.Concat(heading.Inline!.Descendants().Select(x => x switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content.ToString(),
            _ => ""
        }));
        var id = heading.TryGetAttributes()?.Id;
        if (string.IsNullOrEmpty(id)) continue;
        sections.Add(new { title, label, href = Page(name) + "#" + id });
        if (heading.Level == 2)
            contents.Append($"<a href=\"#{WebUtility.HtmlEncode(id)}\">{WebUtility.HtmlEncode(label)}</a>");
    }
    var sidebar = new StringBuilder();
    foreach (var (topic, text) in topics)
    {
        string active = topic == name ? " aria-current=\"page\"" : "";
        sidebar.Append($"<a href=\"{Page(topic)}\"{active}>{WebUtility.HtmlEncode(text)}</a>");
    }
    var html = template.Replace("{{title}}", title).Replace("{{topics}}", sidebar.ToString())
        .Replace("{{contents}}", contents.ToString()).Replace("{{article}}", document.ToHtml(pipeline));
    File.WriteAllText(Path.Combine(output, Page(name)), html);
}
File.WriteAllText(Path.Combine(output, "topics.json"), JsonSerializer.Serialize(sections));
