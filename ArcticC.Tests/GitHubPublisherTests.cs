using ArcticC.Tooling;
using System.Text.Json;

namespace ArcticC.Tests;

public sealed class GitHubPublisherTests
{
    private const string Url = "https://github.com/alice/my-game";
    private const string Initial = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Updated = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string User = """{"login":"alice"}""";
    private const string Repo = """
        {"owner":{"login":"alice"},"name":"my-game","private":true,"is_template":false,"default_branch":"team/main","fork":false}
        """;
    private const string Head = """
        {"sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","parents":[],"files":[{"filename":"README.md","status":"added"}]}
        """;
    private const string Success = """
        {"data":{"createCommitOnBranch":{"commit":{"oid":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}}}
        """;
    private readonly Dictionary<string, byte[]> _files = new()
    {
        ["main.arcticc"] = "izpiši(\"Živjo, $input!\")\n"u8.ToArray(),
        [".github/workflows/arcticc.yml"] = "name: test\n"u8.ToArray(),
        ["README.md"] = "# New README"u8.ToArray(),
    };

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ConfirmedSnapshotIsOneAtomicCommit(bool isPublic, bool template)
    {
        var requests = new List<(string Method, string Endpoint, byte[]? Body)>();
        string Request(string method, string endpoint, byte[]? body)
        {
            requests.Add((method, endpoint, body));
            return endpoint switch
            {
                "user" => User,
                "user/repos" => JsonSerializer.Serialize(new
                {
                    owner = new { login = "alice" }, name = "my-game", @private = !isPublic,
                    is_template = template, default_branch = "team/main",
                }),
                "repos/alice/my-game/commits/team%2Fmain" => Head,
                "graphql" => Success,
                _ => throw new Exception($"Unexpected request to {endpoint}")
            };
        }

        Assert.Equal(Url, GitHubPublisher.Publish("alice", "my-game", isPublic, template, _files, Request));
        Assert.Equal(["GET user", "POST user/repos", "GET repos/alice/my-game/commits/team%2Fmain", "POST graphql"],
            requests.Select(r => $"{r.Method} {r.Endpoint}"));
        Assert.Null(requests[0].Body);
        Assert.Null(requests[2].Body);
        var create = JsonSerializer.Deserialize<JsonElement>(requests[1].Body!);
        Assert.Equal("my-game", create.GetProperty("name").GetString());
        Assert.Equal(!isPublic, create.GetProperty("private").GetBoolean());
        Assert.Equal(template, create.GetProperty("is_template").GetBoolean());
        Assert.True(create.GetProperty("auto_init").GetBoolean());
        var mutation = JsonSerializer.Deserialize<JsonElement>(requests[3].Body!);
        Assert.Contains("createCommitOnBranch(input: $input)", mutation.GetProperty("query").GetString());
        var input = mutation.GetProperty("variables").GetProperty("input");
        Assert.Equal("alice/my-game", input.GetProperty("branch").GetProperty("repositoryNameWithOwner").GetString());
        Assert.Equal("team/main", input.GetProperty("branch").GetProperty("branchName").GetString());
        Assert.Equal(Initial, input.GetProperty("expectedHeadOid").GetString());
        var additions = input.GetProperty("fileChanges").GetProperty("additions").EnumerateArray()
            .ToDictionary(file => file.GetProperty("path").GetString()!, file => file.GetProperty("contents").GetBytesFromBase64());
        Assert.Equal(_files.Count, additions.Count);
        foreach (var (path, bytes) in _files)
            Assert.Equal(bytes, additions[path]);
    }

    [Theory]
    [InlineData("""{"login":"bob"}""")]
    [InlineData("""{"login":"alice\ninjected"}""")]
    [InlineData("""{"error":"PRIVATE_RESPONSE"}""")]
    [InlineData("PRIVATE_RESPONSE")]
    public void RefuseToPublishUnderChangedOrInvalidLogin(string response)
    {
        var error = Assert.Throws<IOException>(() => GitHubPublisher.Publish("alice", "my-game", false, false,
            _files, (method, endpoint, _) =>
            {
                Assert.Equal("GET", method);
                Assert.Equal("user", endpoint);
                return response;
            }));
        Assert.DoesNotContain("PRIVATE_RESPONSE", error.ToString());
    }

    [Theory]
    [InlineData("alice", "someone-else")]
    [InlineData("my-game", "wrong-name")]
    [InlineData("\"private\":true", "\"private\":false")]
    [InlineData("\"is_template\":false", "\"is_template\":true")]
    [InlineData("\"fork\":false", "\"fork\":true")]
    [InlineData("team/main", "")]
    [InlineData("team/main", "../user")]
    [InlineData("default_branch", "missing")]
    public void UnexpectedRepositoryNeverReceivesFiles(string original, string replacement) =>
        RejectResponse(2, Repo.Replace(original, replacement));

    [Theory]
    [InlineData("[]", "[{}]")]
    [InlineData(Initial, "not-a-sha")]
    [InlineData("README.md", "main.arcticc")]
    [InlineData("added", "modified")]
    [InlineData("\"files\":[", "\"files\":[{},")]
    [InlineData("parents", "missing")]
    public void RejectChangedOrUnverifiedInitialCommit(string original, string replacement) =>
        RejectResponse(3, Head.Replace(original, replacement));

    [Fact]
    public void RejectUnconfirmedCommitAndGraphQlErrorsEvenWithData()
    {
        RejectResponse(4, Success.Replace(Updated, Initial));
        RejectResponse(4, Success.Replace(Updated, "malformed"));
        RejectResponse(4, Success.Replace("\"data\":", "\"errors\":[{\"message\":\"PRIVATE_RESPONSE\"}],\"data\":"));
        RejectResponse(4, """{"data":{"createCommitOnBranch":null}}""");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ApiErrorsAreSanitizedAndNeverRetryOrDelete(int step)
    {
        RejectResponse(step, "PRIVATE_RESPONSE");
        RejectResponse(step, null);
    }

    private void RejectResponse(int step, string? response)
    {
        int count = 0;
        var error = Assert.Throws<IOException>(() => GitHubPublisher.Publish("alice", "my-game", false, false,
            _files, (_, _, _) =>
            {
                count++;
                if (count == step)
                    return response ?? throw new IOException("PRIVATE_RESPONSE");
                return count switch { 1 => User, 2 => Repo, 3 => Head, _ => throw new Exception("Unexpected API call") };
            }));
        Assert.Equal(step, count);
        Assert.Contains(Url, error.Message);
        Assert.DoesNotContain("PRIVATE_RESPONSE", error.ToString());
    }

    [Fact]
    public void OptionalPublicTopicPreservesExistingTopicsAndTheSuccessfulCommit()
    {
        string current = """
            {"id":41,"full_name":"alice/my-game","private":false,"visibility":"public","topics":["demo"]}
            """;
        bool isPublic = true, fail = false;
        var metadata = new List<string>();
        string Request(string method, string endpoint, byte[]? body)
        {
            switch (endpoint)
            {
                case "user": return User;
                case "user/repos": return JsonSerializer.Serialize(new
                {
                    id = 41, owner = new { login = "alice" }, name = "my-game", @private = !isPublic,
                    is_template = false, default_branch = "main",
                });
                case "repos/alice/my-game/commits/main": return Head;
                case "graphql": return Success;
                case "repos/alice/my-game":
                    metadata.Add(method);
                    return current;
                case "repos/alice/my-game/topics":
                    metadata.Add(method);
                    Assert.Equal("""{"names":["demo","arcticc"]}""", System.Text.Encoding.UTF8.GetString(body!));
                    if (fail) throw new IOException("PRIVATE_RESPONSE");
                    return """{"names":["arcticc","demo"]}""";
                default: throw new Exception("Unexpected API call");
            }
        }
        (string, bool) Upload(bool addTopic) =>
            GitHubPublisher.PublishProject("alice", "my-game", isPublic, false, _files, Request, addTopic);
        Assert.Equal((Url, false), Upload(false));
        isPublic = false;
        Assert.Equal((Url, false), Upload(true));
        Assert.Empty(metadata);
        isPublic = true;
        Assert.Equal((Url, true), Upload(true));
        Assert.Equal(["GET", "PUT"], metadata);
        fail = true;
        Assert.Equal((Url, false), Upload(true));
        metadata.Clear();
        current = current.Replace("41", "42");
        Assert.Equal((Url, false), Upload(true));
        Assert.Equal(["GET"], metadata);
    }

    [Fact]
    public void InvalidPathsAreRejectedBeforeGitHubAccess()
    {
        string NoRequest(string method, string endpoint, byte[]? body) => throw new Exception("Unexpected API call");
        Assert.Throws<IOException>(() => GitHubPublisher.Publish("alice", "../bob", false, false, _files, NoRequest));
        _files["../file"] = [42];
        Assert.Throws<IOException>(() => GitHubPublisher.Publish("alice", "my-game", false, false, _files, NoRequest));
    }

    [Fact]
    public void OnlyUseAbsoluteGhOutsideTheCurrentDirectoryAndSendJsonOverStdin()
    {
        var root = Directory.CreateTempSubdirectory("arcticc gh ");
        try
        {
            string bin = root.CreateSubdirectory("bin").FullName;
            string name = OperatingSystem.IsWindows() ? "gh.exe" : "gh";
            string executable = Path.Combine(bin, name);
            File.WriteAllBytes(Path.Combine(root.FullName, name), []);
            File.WriteAllBytes(executable, []);
            string unsafePath = string.Join(Path.PathSeparator, ".", "bin", Path.Combine(root.FullName, "."));
            Assert.Throws<IOException>(() => GitHubPublisher.FindGh(unsafePath, root.FullName));
            Assert.Equal(executable, GitHubPublisher.FindGh(unsafePath + Path.PathSeparator + bin, root.FullName));
            var post = GitHubPublisher.StartInfo(executable, "POST", "graphql");
            Assert.Equal(executable, post.FileName);
            Assert.Equal(bin, post.WorkingDirectory);
            Assert.False(post.UseShellExecute);
            Assert.True(post.RedirectStandardInput && post.RedirectStandardOutput && post.RedirectStandardError);
            Assert.Equal(["api", "--hostname", "github.com", "--method", "POST", "graphql", "--input", "-"], post.ArgumentList);
            Assert.Equal("1", post.Environment["GH_PROMPT_DISABLED"]);
            Assert.False(post.Environment.ContainsKey("GH_DEBUG"));
            Assert.Contains("--input", GitHubPublisher.StartInfo(executable, "PUT", "repos/alice/my-game/topics").ArgumentList);
            Assert.DoesNotContain("--input", GitHubPublisher.StartInfo(executable, "GET", "user").ArgumentList);
        }
        finally { root.Delete(recursive: true); }
    }
}
