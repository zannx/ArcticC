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
    ["getting-started"] = "First steps", ["course"] = "Academy", ["education"] = "Classroom",
    ["release-2.1"] = "ArcticC 2.1.0", ["ide-source-debug"] = "Source debugging",
    ["windows-restrictions"] = "Safe runs on Windows", ["linux-restrictions"] = "Safe runs on Linux",
    ["release-2.0"] = "ArcticC 2.0 compiler",
    ["challenges"] = "Challenges", ["sdk"] = "SDK", ["designer"] = "Desktop designer",
    ["release-1.6"] = "ArcticC 1.6", ["refactoring"] = "Module editing", ["incremental"] = "Incremental builds",
    ["release-1.5"] = "ArcticC 1.5", ["web-export"] = "WebAssembly & websites", ["sqlite"] = "SQLite", ["relay-cup"] = "Relay Cup",
    ["community"] = "Community", ["registry"] = "Library registry",
    ["ecosystem"] = "Project statistics", ["templates"] = "Project templates", ["github"] = "Publish to GitHub",
    ["packages"] = "Packages", ["language-reference"] = "Language", ["standard-library"] = "Standard library",
    ["types"] = "Types", ["concurrency"] = "Concurrency", ["lsp"] = "Editor tools",
    ["linux-targets"] = "Linux targets", ["optimizations"] = "Optimization", ["compatibility"] = "Compatibility"
};
string Page(string name) => name == "getting-started" ? "docs.html" : $"docs-{name}.html";
string Link(string url)
{
    const string playground = "https://arcticc-playground.clean-gecko-7746.chatgpt.site/";
    if (url.StartsWith(playground, StringComparison.Ordinal)) return "./" + url[playground.Length..];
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

// Self-contained print copies work in a classroom without a local web server.
foreach (var language in new[] { "en", "sl" })
foreach (var role in new[] { "worksheet", "teacher" })
{
    string name = $"{role}-{language}";
    string source = File.ReadAllText($"community/education/{name}.md");
    string title = WebUtility.HtmlEncode(source.Split('\n')[0].TrimStart('#', ' ').TrimEnd());
    string html = $$"""
        <!doctype html>
        <html lang="{{language}}">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{title}}</title>
        <style>
        body { max-width: 800px; margin: auto; padding: 2rem; color: #122335; background: white; font: 16px/1.5 system-ui, sans-serif }
        h1 { font-size: 1.6em; padding-bottom: .4em; border-bottom: 3px solid #19766f }
        h2 { font-size: 1.35em; color: #12534d }
        h3 { font-size: 1.12em }
        table { width: 100%; border-collapse: collapse }
        th, td { padding: .5em; border: 1px solid #789; text-align: left }
        th { background: #e6f4f4 }
        code { font-size: .95em }
        @page { size: A4; margin: 15mm }
        @media print {
            body { font: 10.5pt/1.34 Arial, sans-serif; padding: 0 }
            h1, h2, h3 { break-after: avoid }
            tr, li, p, table { break-inside: avoid }
            h2[id^="b-"], h2[id^="c-"] { break-before: page; margin-top: 0 }
            hr { display: none }
        }
        </style>
        </head>
        <body>{{Markdown.ToHtml(source, pipeline)}}</body>
        </html>
        """;
    File.WriteAllText(Path.Combine(output, name + ".html"), html.ReplaceLineEndings("\n"));
}
