using System.ComponentModel;
using ArcticC.Projects;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int ProjectTestLogLimit = 256_000;
    private CancellationTokenSource? testCancellation;

    private enum TestRunScope { All, Selected, Failed, Suite }

    private async Task RunProjectTestsAsync(TestRunScope scope = TestRunScope.All, string? suitePath = null)
    {
        if (!CanStartProgram || (workspaceProjectRoot ?? explorer.RootPath) is not { } root)
            return;

        string? suite = string.IsNullOrWhiteSpace(suitePath) ? null : suitePath;
        if (suite is not null)
            scope = TestRunScope.Suite;

        string[]? requested = scope switch
        {
            TestRunScope.Selected => SelectedTag<TestRow>(testList) is { } selected ? [selected.Path] : [],
            TestRunScope.Failed => testList.Items.Cast<ListViewItem>()
                .Select(item => item.Tag).OfType<TestRow>().Where(row => !row.Passed).Select(row => row.Path).ToArray(),
            _ => null,
        };
        if (requested is { Length: 0 })
            return;

        const string title = "Testi projekta";
        bool prepared = workspaceProjectRoot is null ? PrepareOpenWorkspaceInputs(root, title) :
            TryReadSelectedProjectTarget(title, out bool freestanding) && PrepareProjectInputsForDisk(root, title, freestanding);
        if (!prepared || !string.Equals(root, workspaceProjectRoot ?? explorer.RootPath, StringComparison.OrdinalIgnoreCase))
            return;

        using var cancellation = new CancellationTokenSource();
        testCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        if (scope != TestRunScope.All && operationProblems.RemoveAll(problem => problem.Source == TestProblemSource && problem.Span is null) != 0)
            RequestProblemRefresh();
        BeginTestResults(scope);
        SetRunControls();
        status.Text = "Iskanje testov …";

        int passed = 0;
        int failed = 0;
        int unavailable = 0;
        string summary = string.Empty;
        try
        {
            List<string> files = await Task.Run(() => FindTestsToRun(root, requested, suite, token), token);
            token.ThrowIfCancellationRequested();
            unavailable = requested is null ? 0 : requested.Length - files.Count;
            if (files.Count == 0)
            {
                summary = scope switch
                {
                    TestRunScope.Suite => $"V testni zbirki »{suite}« ni datotek *.test.arcticc.",
                    TestRunScope.All => "V mapi tests ni datotek *.test.arcticc.",
                    _ => "Izbrani testi niso dosegljivi. Prejšnji rezultati so ostali v seznamu.",
                };
                return;
            }

            foreach (string path in files)
            {
                token.ThrowIfCancellationRequested();
                status.Text = $"Preizkus {passed + failed + 1}/{files.Count} · {Path.GetFileName(path)}";
                IdeTestResult result;
                try { result = await IdeTestRunner.RunAsync(root, path, token); }
                catch (Exception exception) when (!token.IsCancellationRequested && IsTestRunError(exception))
                {
                    result = new IdeTestResult(false, string.Empty, null, exception.Message);
                }

                token.ThrowIfCancellationRequested();
                AddTestResult(path, result, replacingPrevious: scope != TestRunScope.All);
                if (result.Passed)
                    passed++;
                else
                    failed++;
            }

            string completion = scope switch
            {
                TestRunScope.All => "Preizkusi končani",
                TestRunScope.Suite => "Testna zbirka končana",
                _ => "Ponovitev končana",
            };
            summary = $"{completion} · uspešni {passed}, neuspešni {failed}";
            if (unavailable != 0)
                summary += $", nedosegljivi {unavailable}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            summary = $"Preizkusi ustavljeni · uspešni {passed}, neuspešni {failed}";
        }
        catch (Exception exception) when (IsTestRunError(exception))
        {
            summary = $"Preizkusov ni bilo mogoče dokončati. {exception.Message}";
            ReportOperationProblem(TestProblemSource, exception.Message);
        }
        finally
        {
            testCancellation = null;
            FinishTestResults(summary);
            status.Text = summary;
            SetRunControls();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private static List<string> FindTestsToRun(string root, string[]? requested, string? suitePath, CancellationToken token)
    {
        if (suitePath is not null)
        {
            try
            {
                return TestCommand.DiscoverExplicitTests(ResolveSuitePath(root, suitePath, token), token);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new IOException($"Testna zbirka »{suitePath}« ne obstaja.", exception);
            }
        }
        if (requested is null)
            return TestCommand.DiscoverProjectTests(root, token);

        // A previous result may come from an explicit profile outside the default tests folder.
        var files = new List<string>(requested.Length);
        foreach (string value in requested.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                string path = ResolveSuitePath(root, value, token);
                if (File.Exists(path))
                    files.AddRange(TestCommand.DiscoverExplicitTests(path, token));
            }
            catch (Exception exception) when (IsTestRunError(exception))
            {
                // Leave the previous result visible when its source is no longer reachable.
            }
        }
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    private static string ResolveSuitePath(string root, string value, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Path.IsPathRooted(value) && !Path.IsPathFullyQualified(value))
            throw new ArgumentException("Za testno zbirko izberi datoteko ali mapo znotraj projekta.");

        string path = Path.GetFullPath(value, root);
        if (!ProjectEntries.ContainsPath(root, path, isFolder: true))
            throw new ArgumentException("Za testno zbirko izberi datoteko ali mapo znotraj projekta.");

        string relative = Path.GetRelativePath(root, path);
        if (relative == ".")
            return path;

        string current = root;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            token.ThrowIfCancellationRequested();
            current = Path.Combine(current, part);
            const FileAttributes unsupported = FileAttributes.ReparsePoint | FileAttributes.Device;
            if ((File.GetAttributes(current) & unsupported) != 0)
                throw new IOException("Pot testne zbirke mora ostati v projektu brez povezav do drugih mest.");
        }
        return path;
    }

    private static bool IsTestRunError(Exception exception) =>
        IsFileError(exception) || exception is InvalidOperationException or Win32Exception or System.Security.SecurityException;
}
