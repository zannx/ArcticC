namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private TaskCompletionSource<string>? sourceDebugInput;
    private bool selectingDebugSource;

    private void SelectDebugSource(EditorDocument document)
    {
        selectingDebugSource = true;
        try { SelectDocumentTab(document); }
        finally { selectingDebugSource = false; }
    }

    private async Task RunSourceDebugAsync(string source, string directory, IReadOnlyList<string> arguments,
        CancellationToken token)
    {
        await using var session = new SourceDebugSession(text => QueueOutput(OutputChannel.Debug, text), token);
        await session.LaunchAsync(source, directory, arguments);
        foreach (var document in OpenDocuments.ToArray())
        {
            if (document.FilePath is not { } path || document.IsDirty || document.Breakpoints.Count == 0)
                continue;
            var rejected = await session.SetBreakpointsAsync(path, [.. document.Breakpoints.Order()]);
            foreach (int line in rejected)
                ReportInvalidBreakpoint(path, line);
        }

        string command = "configurationDone";
        while (true)
        {
            MarkDebugRunning();
            var stop = await session.ResumeAsync(command);
            while (stop is SourceDebugSession.Input)
            {
                sourceDebugInput = new(TaskCreationOptions.RunContinuationsAsynchronously);
                SetRunControls();
                SetDebugStatus("Program čaka na vnos");
                consoleInput.Focus();
                string line = await sourceDebugInput.Task.WaitAsync(token);
                sourceDebugInput = null;
                MarkDebugRunning();
                stop = await session.ResumeAsync("evaluate", line);
            }
            if (stop is SourceDebugSession.Exit exit)
            {
                SetDebugStatus(exit.Code == 0 ? "Program je končan" : $"Program je končan · {exit.Code}");
                return;
            }

            debugInferiorRunning = false;
            ShowSourcePause((SourceDebugSession.Pause)stop);
            while (true)
            {
                DebugRequest request = await NextDebugRequestAsync(token);
                if (request.Action is DebugAction.Continue or DebugAction.Step)
                {
                    command = request.Action == DebugAction.Step ? "next" : "continue";
                    break;
                }
                if (request.Action == DebugAction.Breakpoint && documentPath is { } path && !activeDocument.IsDirty)
                {
                    var updated = new HashSet<int>(breakpoints);
                    if (!updated.Add(request.Line)) updated.Remove(request.Line);
                    var rejected = await session.SetBreakpointsAsync(path, [.. updated.Order()]);
                    if (rejected.Contains(request.Line))
                        ReportInvalidBreakpoint(path, request.Line);
                    else
                        ToggleBreakpointMarker(request.Line);
                }
            }
        }
    }

    private void ReportInvalidBreakpoint(string path, int line) =>
        QueueOutput(OutputChannel.Debug, $"{Path.GetFileName(path)}:{line} · Vrstica nima izvedljivega stavka.{Environment.NewLine}");

    private void ShowSourcePause(SourceDebugSession.Pause pause)
    {
        var document = FindOpenDocument(pause.Path);
        if (document is { IsDirty: false } && document != activeDocument)
            SelectDebugSource(document);
        ShowExecutionLine(document == activeDocument && !document.IsDirty ? pause.Line : null);
        SetDebugStatus($"Ustavljeno · {Path.GetFileName(pause.Path)}:{pause.Line}");
        debugDetails.Text = pause.Stack;
        debugVariables.BeginUpdate();
        try
        {
            debugVariables.Items.Clear();
            foreach (var item in pause.Variables)
                debugVariables.Items.Add(new ListViewItem([item.Name, item.Value, item.Type]));
        }
        finally { debugVariables.EndUpdate(); }
    }
}
