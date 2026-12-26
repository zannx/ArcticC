using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArcticC.Tooling;

internal static class GitHubPublisher
{
    internal delegate string Request(string method, string endpoint, byte[]? body);

    internal static bool IsValidName(string name) =>
        Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,79}\z");

    private const string Mutation = """
        mutation PublishArcticC($input: CreateCommitOnBranchInput!) {
          createCommitOnBranch(input: $input) { commit { oid } }
        }
        """;

    internal static string Login() => Login(Invoke);

    internal static string Login(Request request)
    {
        try
        {
            var user = JsonSerializer.Deserialize<JsonElement>(request("GET", "user", null));
            string login = user.GetProperty("login").GetString() ?? "";
            if (Regex.IsMatch(login, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z"))
                return login;
        }
        catch (Exception ex) when (IsRequestError(ex)) { }
        throw new IOException("Cannot verify the GitHub account. Install GitHub CLI (gh) on PATH and run gh auth login for github.com.");
    }

    internal static string Publish(string login, string name, bool isPublic, bool asTemplate,
        IReadOnlyDictionary<string, byte[]> files) =>
        Publish(login, name, isPublic, asTemplate, files, Invoke);

    internal static string Publish(string login, string name, bool isPublic, bool asTemplate,
        IReadOnlyDictionary<string, byte[]> files, Request request) =>
        PublishProject(login, name, isPublic, asTemplate, files, request, addTopic: false).Url;

    internal static (string Url, bool TopicAdded) PublishProject(string login, string name, bool isPublic,
        bool asTemplate, IReadOnlyDictionary<string, byte[]> files, Request request, bool addTopic)
    {
        if (!IsValidName(name) || files.Count == 0 ||
            files.Keys.Any(path => path.Contains('\\') || path.Any(char.IsControl) ||
                path.Split('/').Any(part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase))))
            throw new IOException("Invalid GitHub repository name or project files.");

        // Confirmation may have been open while the active gh account changed.
        if (Login(request) != login)
            throw new IOException("The GitHub account changed. Review the destination again.");

        string target = $"{login}/{name}";
        string url = $"https://github.com/{target}";
        string failure = "Could not confirm creation of a new repository. Check the name and GitHub permissions.";
        try
        {
            var create = JsonSerializer.SerializeToUtf8Bytes(new
            {
                name, @private = !isPublic, auto_init = true, is_template = asTemplate
            });
            var repo = JsonSerializer.Deserialize<JsonElement>(request("POST", "user/repos", create));
            failure = "Could not verify the new repository and its initial README. No project files were sent.";
            if (repo.GetProperty("owner").GetProperty("login").GetString() != login ||
                repo.GetProperty("name").GetString() != name ||
                repo.GetProperty("private").GetBoolean() != !isPublic ||
                repo.GetProperty("is_template").GetBoolean() != asTemplate ||
                (repo.TryGetProperty("fork", out var fork) && fork.GetBoolean()))
                throw new InvalidDataException();

            string branch = repo.GetProperty("default_branch").GetString() ?? "";
            if (string.IsNullOrWhiteSpace(branch) || branch.Any(char.IsControl) ||
                branch.Split('/').Any(part => part is "" or "." or ".."))
                throw new InvalidDataException();

            var head = JsonSerializer.Deserialize<JsonElement>(request("GET",
                $"repos/{target}/commits/{Uri.EscapeDataString(branch)}", null));
            string sha = head.GetProperty("sha").GetString() ?? "";
            var changed = head.GetProperty("files");
            if (!ValidOid(sha) || head.GetProperty("parents").GetArrayLength() != 0 ||
                changed.GetArrayLength() != 1 || changed[0].GetProperty("filename").GetString() != "README.md" ||
                changed[0].GetProperty("status").GetString() != "added")
                throw new InvalidDataException();

            // GitHub checks the expected head and applies the complete snapshot in one commit.
            var input = new
            {
                branch = new { repositoryNameWithOwner = target, branchName = branch },
                expectedHeadOid = sha,
                message = new { headline = "Add ArcticC project" },
                fileChanges = new
                {
                    additions = files.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => new { path = pair.Key, contents = Convert.ToBase64String(pair.Value) })
                }
            };
            var body = JsonSerializer.SerializeToUtf8Bytes(new { query = Mutation, variables = new { input } });
            failure = "Could not confirm the project commit. Check the branch and GitHub permissions.";
            var result = JsonSerializer.Deserialize<JsonElement>(request("POST", "graphql", body));
            if (result.TryGetProperty("errors", out var errors) && errors.GetArrayLength() != 0)
                throw new InvalidDataException();
            string oid = result.GetProperty("data").GetProperty("createCommitOnBranch")
                .GetProperty("commit").GetProperty("oid").GetString() ?? "";
            if (!ValidOid(oid) || oid.Equals(sha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            bool topicAdded = isPublic && addTopic && TryAddTopic(repo, target, request);
            return (url, topicAdded);
        }
        catch (Exception ex) when (IsRequestError(ex))
        {
            // Neither gh's response nor exception details may be safe to print.
            throw new IOException($"{failure} Inspect {url} before retrying.");
        }
    }

    // Topics are a separate optional write. Never make a successful commit
    // look like a failed upload or suggest creating the same repository again.
    private static bool TryAddTopic(JsonElement created, string target, Request request)
    {
        try
        {
            long id = created.GetProperty("id").GetInt64();
            string path = $"repos/{target}";
            var repo = JsonSerializer.Deserialize<JsonElement>(request("GET", path, null));
            if (id <= 0 || repo.GetProperty("id").GetInt64() != id ||
                repo.GetProperty("full_name").GetString() != target ||
                repo.GetProperty("private").GetBoolean() ||
                repo.GetProperty("visibility").GetString() != "public")
                return false;
            // GitHub's PUT replaces the full list. Preserve any topics already set.
            var names = repo.GetProperty("topics").EnumerateArray().Select(topic => topic.GetString()).ToList();
            if (names.Contains("arcticc"))
                return true;
            if (names.Any(string.IsNullOrWhiteSpace))
                return false;
            names.Add("arcticc");
            var body = JsonSerializer.SerializeToUtf8Bytes(new { names });
            var answer = JsonSerializer.Deserialize<JsonElement>(request("PUT", path + "/topics", body));
            return answer.GetProperty("names").EnumerateArray().Any(topic => topic.ValueEquals("arcticc"));
        }
        catch (Exception ex) when (IsRequestError(ex) || ex is FormatException)
        {
            return false;
        }
    }

    private static bool ValidOid(string value) =>
        value.Length == 40 && value.All(char.IsAsciiHexDigit) && value.Any(c => c != '0');

    private static bool IsRequestError(Exception ex) =>
        ex is IOException or InvalidDataException or Win32Exception or UnauthorizedAccessException
            or JsonException or KeyNotFoundException or InvalidOperationException or OperationCanceledException
            or ArgumentException or NotSupportedException;

    internal static string FindGh(string path, string currentDirectory)
    {
        string current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = entry.Trim('"');
            if (!Path.IsPathFullyQualified(dir)) continue;
            dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            if (dir.Equals(current, StringComparison.OrdinalIgnoreCase)) continue;
            string candidate = Path.Combine(dir, OperatingSystem.IsWindows() ? "gh.exe" : "gh");
            if (File.Exists(candidate)) return candidate;
        }
        throw new IOException("GitHub CLI (gh) was not found on PATH.");
    }

    internal static ProcessStartInfo StartInfo(string executable, string method, string endpoint)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string arg in new[] { "api", "--hostname", "github.com", "--method", method, endpoint })
            start.ArgumentList.Add(arg);
        if (method is "POST" or "PUT")
        {
            start.ArgumentList.Add("--input");
            start.ArgumentList.Add("-");
        }
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        start.Environment.Remove("GH_DEBUG");
        return start;
    }

    internal static string Invoke(string method, string endpoint, byte[]? body)
    {
        string gh = FindGh(Environment.GetEnvironmentVariable("PATH") ?? "", Environment.CurrentDirectory);
        using var process = Process.Start(StartInfo(gh, method, endpoint))
            ?? throw new IOException("Cannot start GitHub CLI.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var token = deadline.Token;
            var stdout = process.StandardOutput.ReadToEndAsync(token);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            if (body is not null)
                process.StandardInput.BaseStream.WriteAsync(body, token).AsTask().WaitAsync(token).GetAwaiter().GetResult();
            process.StandardInput.Close();
            Task.WhenAll(stdout, stderr, process.WaitForExitAsync(token)).WaitAsync(token).GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new IOException("GitHub CLI request failed.");
            return stdout.Result;
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (IsRequestError(ex)) { }
            throw;
        }
    }
}
