using ArcticC.Projects;

namespace ArcticC.Ide;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--editor-debug-worker"])
            return ArcticC.Tooling.DebugAdapter.Run(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.Error);
        if (args.Length > 0 && args[0] == "--kernel-gdb-bridge")
            return args.Length == 3 ? FreestandingKernelDebugTransport.RunGdbWorkerAsync(args[1], args[2]).GetAwaiter().GetResult() : 2;
        if (args.Length > 0 && args[0] == "--safe-editor-worker")
            return args.Length == 3 ? EditorRun.RunWorker(args[2], [], args[1]) : 2;
        if (args.Length > 0 && args[0] == "--editor-worker")
        {
            int separator = Array.IndexOf(args, "--", 1);
            int optionCount = separator < 0 ? args.Length : separator;
            return optionCount <= 2
                ? EditorRun.RunWorker(optionCount == 2 ? args[1] : null, separator < 0 ? [] : args[(separator + 1)..])
                : 2;
        }
        if (args.Length > 0 && args[0] == "--visual-worker")
            return EditorRun.RunVisualWorker(args);
        if (args.Length > 0 && args[0] == "--test-worker")
            return args.Length == 2 ? IdeTestRunner.RunWorker(args[1]) : 2;

        ApplicationConfiguration.Initialize();
        if (args.Length > 1)
        {
            MessageBox.Show("Navedi pot do projekta ali ene datoteke ArcticC.", "ArcticC IDE");
            return 2;
        }

        string? sourcePath = args.ElementAtOrDefault(0);
        ProjectWorkspace? project = null;
        if (sourcePath is null)
        {
            using var start = new ProjectStartForm();
            if (start.ShowDialog() != DialogResult.OK)
                return 0;
            project = start.SelectedProject;
        }
        else if (Directory.Exists(sourcePath) || string.Equals(Path.GetFileName(sourcePath),
            ProjectManifest.ManifestFileName, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                project = ProjectWorkspace.Open(sourcePath);
                sourcePath = null;
            }
            catch (ProjectManifestException exception)
            {
                MessageBox.Show(exception.Message, "Odpri projekt", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }

        using var editor = new EditorForm(sourcePath, project);
        Application.Run(editor);
        return 0;
    }
}
