using ArcticC.Projects;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ArcticC.Tooling;

internal static class GitHubIgnore
{
    // Use Git's own pattern matching without loading a project's .git/config,
    // index, hooks or filters. This also works for an unversioned folder.
    internal static HashSet<string> Check(string root, IReadOnlySet<string> paths, CancellationToken token)
    {
        string git = FindGit(root, Environment.GetEnvironmentVariable("PATH") ?? "");
        var scratch = Directory.CreateTempSubdirectory("arcticc-ignore-");
        try
        {
            scratch.CreateSubdirectory("refs");
            scratch.CreateSubdirectory("objects");
            File.WriteAllText(Path.Combine(scratch.FullName, "HEAD"), "ref: refs/heads/main\n");
            var start = new ProcessStartInfo(git)
            {
                WorkingDirectory = scratch.FullName,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false, true),
                CreateNoWindow = true,
            };
            foreach (string key in start.Environment.Keys.Where(k =>
                         k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(scratch.FullName, "global-config");
            start.Environment["HOME"] = start.Environment["XDG_CONFIG_HOME"] = scratch.FullName;
            string ignoreCase = OperatingSystem.IsWindows() ? "true" : "false";
            foreach (string arg in new[] { "--no-pager", "--no-optional-locks", "--git-dir=" + scratch.FullName,
                         "--work-tree=" + root, "-c", "core.ignoreCase=" + ignoreCase, "check-ignore",
                         "--no-index", "--stdin", "-z" })
                start.ArgumentList.Add(arg);

            using var process = Process.Start(start) ?? throw new IOException();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
                var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
                byte[] names = Encoding.UTF8.GetBytes(string.Join('\0', paths) + '\0');
                process.StandardInput.BaseStream.WriteAsync(names, deadline.Token).AsTask()
                    .WaitAsync(deadline.Token).GetAwaiter().GetResult();
                process.StandardInput.Close();
                Task.WhenAll(stdout, stderr, process.WaitForExitAsync(deadline.Token))
                    .WaitAsync(deadline.Token).GetAwaiter().GetResult();

                // Git returns 1 for no ignored files. A warning (e.g. unreadable
                // rules) is not sufficient evidence to offer files for publishing.
                var ignored = stdout.Result.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                    .ToHashSet(StringComparer.Ordinal);
                if (process.ExitCode != (ignored.Count == 0 ? 1 : 0) || stderr.Result.Length != 0 ||
                    !ignored.IsSubsetOf(paths))
                    throw new IOException();
                return ignored;
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or
            OperationCanceledException or DecoderFallbackException)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("Git ni mogel preveriti pravil .gitignore. Predogled je ustavljen.");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    internal static string FindGit(string root, string path)
    {
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = entry.Trim('"');
            if (!Path.IsPathFullyQualified(dir)) continue;
            dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            if (ProjectEntries.ContainsPath(root, dir, isFolder: true) ||
                dir.Equals(Environment.CurrentDirectory, StringComparison.OrdinalIgnoreCase))
                continue;
            string candidate = Path.Combine(dir, OperatingSystem.IsWindows() ? "git.exe" : "git");
            if (File.Exists(candidate))
                return candidate;
        }
        throw new IOException("Projekt uporablja .gitignore. Namesti Git, dodaj ga v PATH in ponovno odpri IDE.");
    }
}
