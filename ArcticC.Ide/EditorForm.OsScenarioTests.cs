using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const string OsScenarioCommand = "Zaženi preizkuse OS";
    private const string OsScenarioHint = "Zaženi zaporedne scenarije QEMU in shrani poročilo";
    private readonly IdeIconButton osScenarioButton = MakeCommandButton(IdeIcon.Tests);
    private (string Root, string Directory)? lastOsScenarioReport;

    private async Task RunOsScenarioTestsAsync()
    {
        if (!CanStartProgram || !workspaceIsFreestanding || workspaceProjectRoot is not { } root ||
            !PrepareProjectInputsForDisk(root, OsScenarioCommand, requiredFreestanding: true))
            return;

        if (!File.Exists(Path.Combine(root, FreestandingScenarioRunner.ManifestFileName)))
        {
            MessageBox.Show(this, $"Projekt potrebuje datoteko {FreestandingScenarioRunner.ManifestFileName} z zaporedjem scenarijev.",
                OsScenarioCommand, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var picker = new FolderBrowserDialog
        {
            Description = "Izberi mapo za poročilo preizkusov OS", UseDescriptionForTitle = true,
            InitialDirectory = root, SelectedPath = root, ShowNewFolderButton = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;

        using var cancellation = new CancellationTokenSource();
        testCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        string destination = picker.SelectedPath;
        ClearProgramOutput(OutputChannel.Tests);
        SetRunControls();
        status.Text = "Pripravljam zaporedne preizkuse ArcticC OS …";
        outputTimer.Start();
        try
        {
            FreestandingScenarioRunResult result = await Task.Run(() => FreestandingScenarioRunner.RunAsync(root, destination, token,
                row => PostPreviewCallback(() =>
                {
                    if (!ReferenceEquals(testCancellation, cancellation))
                        return;
                    status.Text = $"Preizkus OS · {row.Verdict.ToString().ToUpperInvariant()} · {row.Name}";
                })));

            lastOsScenarioReport = (root, result.DirectoryPath);
            foreach (FreestandingScenarioCaseResult row in result.Cases)
            {
                string verdict = row.Verdict.ToString().ToUpperInvariant();
                QueueOutput(OutputChannel.Tests, $"{verdict} · {row.Name}{Environment.NewLine}");
                if (row.Failure is not null)
                    QueueOutput(OutputChannel.Tests, row.Failure + Environment.NewLine);
            }
            if (result.ImageSha256 is { } hash)
                QueueOutput(OutputChannel.Tests, $"Slika OS SHA-256 {hash}{Environment.NewLine}");
            QueueOutput(OutputChannel.Tests, $"Poročilo preizkusov OS · {result.ReportPath}{Environment.NewLine}");
            int passed = result.Cases.Count(row => row.Verdict == FreestandingScenarioVerdict.Pass);
            int failed = result.Cases.Count(row => row.Verdict == FreestandingScenarioVerdict.Fail);
            int skipped = result.Cases.Count - passed - failed;
            string completion = result.Cancelled ? "Preizkusi OS ustavljeni" :
                result.Failure is null ? "Preizkusi OS končani" : "Preizkusi OS niso uspeli";
            status.Text = $"{completion} · uspešni {passed}, neuspešni {failed}, preskočeni {skipped}";
            QueueOutput(OutputChannel.Tests, status.Text + Environment.NewLine);
            if (result.Failure is { } error && !result.Cancelled)
            {
                QueueOutput(OutputChannel.Tests, error + Environment.NewLine);
                ReportOperationProblem(TestProblemSource, error);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            status.Text = "Preizkusi OS ustavljeni";
        }
        catch (Exception exception) when (IsTestRunError(exception) ||
            exception is JsonException or NativeCompilationException or ProjectManifestException or TimeoutException)
        {
            ReportToolProblem(TestProblemSource, OutputChannel.Tests, exception);
            status.Text = "Preizkusi OS niso uspeli.";
        }
        finally
        {
            testCancellation = null;
            outputTimer.Stop();
            FlushOutput();
            SetRunControls();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private string? OsScenarioReportFolder => lastOsScenarioReport is { } report &&
        string.Equals(report.Root, workspaceProjectRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(report.Directory)
        ? report.Directory : null;

    private void OpenOsScenarioReportFolder()
    {
        if (OsScenarioReportFolder is not { } directory)
            return;
        try { Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true })?.Dispose(); }
        catch (Exception exception) when (IsFileError(exception) || exception is Win32Exception or InvalidOperationException)
        {
            ReportToolProblem(TestProblemSource, OutputChannel.Tests, exception);
        }
    }
}
