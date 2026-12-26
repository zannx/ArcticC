// Static site generator. Markdig is a build tool, never a browser or CLI dependency.
using System.Net;
using System.Text;
using System.Text.Json;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

if (args.Length != 1 && !(args.Length == 2 && args[1] == "--standalone"))
    throw new ArgumentException("Expected an output directory and optionally --standalone");
bool standalone = args.Length == 2;
string output = Path.GetFullPath(args[0]);
if (standalone && Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    throw new IOException("Please choose an empty directory for the standalone handbook.");
Directory.CreateDirectory(output);
const string playground = "https://arcticc-playground.clean-gecko-7746.chatgpt.site/";
string template = File.ReadAllText("playground/manual/page.html");
if (standalone)
{
    foreach (var asset in new[] { "mark.svg", "night.svg", "style.css", "learn.css", "manual.css", "manual.js" })
        File.Copy($"playground/site/{asset}", Path.Combine(output, asset));
    File.Copy("LICENSE", Path.Combine(output, "LICENSE.txt"));
    File.Copy("playground/manual/index.html", Path.Combine(output, "index.html"));
}

template = template.Replace("{{home}}", standalone ? "index.html" : "./")
    .Replace("{{playground}}", standalone ? playground : "./")
    .Replace("{{online}}", standalone ? playground : "")
    .Replace("{{docs}}", standalone ? "index.html" : "handbook/index.html")
    .Replace("{{downloads}}", standalone
        ? """<a href="https://github.com/zannx/ArcticC/releases/latest">Downloads ↗</a>"""
        : """<a href="handbook.zip" download>Offline ZIP ↓</a>""");
var pipeline = new MarkdownPipelineBuilder().UsePipeTables()
    .UseAutoIdentifiers(AutoIdentifierOptions.GitHub).DisableHtml().Build();
var topics = new Dictionary<string, string>
{
    ["getting-started"] = "First steps", ["course"] = "Academy", ["education"] = "Classroom",
    ["release-2.2"] = "ArcticC 2.2.0", ["distribution"] = "Install ArcticC", ["desktop"] = "Desktop controls",
    ["benchmarks"] = "Performance lab", ["sola"] = "Program za šole",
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
    if (url.StartsWith(playground, StringComparison.Ordinal)) return standalone ? url : "./" + url[playground.Length..];
    if (url == "../playground/site/course.js") return standalone ? playground + "course.js" : "course.js";
    const string starters = "../Examples/starters/";
    if (!standalone && url.StartsWith(starters, StringComparison.Ordinal)) return "starters/" + url[starters.Length..] + ".txt";
    if (url.StartsWith('#') || url.StartsWith("https://") || url.StartsWith("http://")) return url;
    string file = url.Split('#')[0];
    if (file.EndsWith(".md") && topics.ContainsKey(file[..^3]))
        return Page(file[..^3]) + url[file.Length..];
    return new Uri(new Uri("https://github.com/zannx/ArcticC/blob/master/docs/"), url).AbsoluteUri;
}

var sections = new List<object>();
foreach (var (name, title) in topics)
{
    var markdown = File.ReadAllText($"docs/{name}.md");
    var document = Markdown.Parse(markdown, pipeline);
    foreach (var link in document.Descendants<LinkInline>())
        if (link.Url is { } url) link.Url = Link(url);
    var contents = new StringBuilder();
    var headings = document.Descendants<HeadingBlock>().Where(h => h.Level <= 3).ToArray();
    for (int i = 0; i < headings.Length; ++i)
    {
        var heading = headings[i];
        var label = string.Concat(heading.Inline!.Descendants().Select(x => x switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content.ToString(),
            _ => ""
        }));
        var id = heading.TryGetAttributes()?.Id;
        if (string.IsNullOrEmpty(id)) continue;
        var end = i + 1 == headings.Length ? markdown.Length : headings[i + 1].Span.Start;
        var body = markdown[(heading.Span.End + 1)..end].Trim();
        sections.Add(new { title, label, href = Page(name) + "#" + id, body });
        if (heading.Level == 2)
            contents.Append($"<a href=\"#{WebUtility.HtmlEncode(id)}\">{WebUtility.HtmlEncode(label)}</a>");
    }
    var sidebar = new StringBuilder();
    foreach (var (topic, text) in topics)
    {
        string active = topic == name ? " aria-current=\"page\"" : "";
        sidebar.Append($"<a href=\"{Page(topic)}\"{active}>{WebUtility.HtmlEncode(text)}</a>");
    }
    var html = template.Replace("{{language}}", name == "sola" ? "sl" : "en")
        .Replace("{{title}}", title).Replace("{{topics}}", sidebar.ToString())
        .Replace("{{contents}}", contents.ToString()).Replace("{{article}}", document.ToHtml(pipeline));
    File.WriteAllText(Path.Combine(output, Page(name)), html);
}
var index = JsonSerializer.Serialize(sections);
File.WriteAllText(Path.Combine(output, "topics.js"), "window.arcticTopics = " + index + ";\n");
if (standalone) return;
File.WriteAllText(Path.Combine(output, "topics.json"), index);

// Self-contained print copies work in a classroom without a local web server.
foreach (var name in new[] { "worksheet-en", "teacher-en", "worksheet-sl", "teacher-sl", "program-sl" })
{
    string language = name[^2..];
    string source = File.ReadAllText(name == "program-sl" ? "docs/sola.md" : $"community/education/{name}.md");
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
