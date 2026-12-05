using System.Security;
using UiTimer = System.Windows.Forms.Timer;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int RecoveryInterval = 750;
    private readonly UiTimer recoveryTimer = new() { Interval = RecoveryInterval };
    private readonly Dictionary<EditorDocument, Guid> recoveryIds = [];
    private readonly HashSet<EditorDocument> changedDrafts = [];
    private readonly HashSet<Guid> removedDrafts = [];
    private IdeRecoveryStore? recoveryStore;
    private bool recoveryStorageWarning;

    private void TrackRecoveryChange(EditorDocument document)
    {
        if (!document.IsDirty || Disposing || IsDisposed)
            return;

        changedDrafts.Add(document);
        recoveryTimer.Start();
    }

    private void FlushRecoveryChanges()
    {
        recoveryTimer.Stop();
        foreach (EditorDocument document in changedDrafts.ToArray())
        {
            if (!document.IsDirty)
                ForgetRecovery(document);
            else
                WriteRecovery(document);
        }

        foreach (Guid id in removedDrafts.ToArray())
            RemoveRecovery(id);

        bool pending = changedDrafts.Count > 0 || removedDrafts.Count > 0;
        recoveryTimer.Interval = pending ? 5000 : RecoveryInterval;
        if (pending)
            recoveryTimer.Start();
    }

    private bool WriteRecovery(EditorDocument document)
    {
        if (!recoveryIds.TryGetValue(document, out Guid id))
        {
            id = Guid.NewGuid();
            recoveryIds.Add(document, id);
        }

        (string? baseline, bool missing) = GetRecoveryBaseline(document);
        var draft = new IdeRecoverySnapshot(id, document.FilePath, document.Editor.Text, baseline,
            document.Editor.SelectionStart, document.Editor.SelectionLength, document.DisplayName, document.IsVisualLayout,
            FileWasMissing: missing, Newline: document.Newline);
        if (!UseRecoveryStore(store => store.Save(draft)))
            return false;

        changedDrafts.Remove(document);
        return true;
    }

    private void ForgetRecovery(EditorDocument document)
    {
        changedDrafts.Remove(document);
        if (recoveryIds.Remove(document, out Guid id))
            RemoveRecovery(id);
    }

    private void RemoveRecovery(Guid id)
    {
        if (UseRecoveryStore(store => store.Remove(id)))
            removedDrafts.Remove(id);
        else
        {
            removedDrafts.Add(id);
            recoveryTimer.Start();
        }
    }

    private void ShowRecovery(bool automatic = false)
    {
        if (IsDocumentLocked)
            return;

        IReadOnlyList<IdeRecoveryCandidate> candidates = [];
        if (!UseRecoveryStore(store => candidates = store.FindAbandoned()))
            return;

        if (candidates.Count == 0)
        {
            if (!automatic)
                status.Text = "Ni prejšnjih osnutkov za obnovitev.";
            return;
        }

        using var dialog = new IdeRecoveryDialog(candidates);
        switch (dialog.ShowDialog(this))
        {
            case DialogResult.OK:
                foreach (IdeRecoveryCandidate candidate in dialog.CheckedDrafts)
                    RestoreDraft(candidate);
                break;
            case DialogResult.No:
                foreach (IdeRecoveryCandidate candidate in dialog.CheckedDrafts)
                    UseRecoveryStore(store => store.RemoveAbandoned(candidate));
                break;
        }
    }

    private void RestoreDraft(IdeRecoveryCandidate candidate)
    {
        IdeRecoverySnapshot draft = candidate.Snapshot;
        string? path = draft.FilePath;
        string title = draft.Name ?? (path is not null ? Path.GetFileName(path) : "Brez naslova");
        EditorDocument? document = path is null ? null : FindOpenDocument(path);
        if (document is not null && (!CommitVisualProperties(document) || document.IsDirty))
        {
            // A second snapshot of the same path must have its own tab and save destination.
            document = null;
            path = null;
            title += " (obnovljena kopija)";
        }

        if (document is null)
        {
            EditorDocument? starter = documentTabs.TabPages.Count == 1 &&
                activeDocument is { IsInitial: true, IsDirty: false, FilePath: null } ? activeDocument : null;
            document = AddDocument(draft.Text, path, restoredName: title, forceVisualLayout: draft.IsVisualLayout);
            if (starter is not null)
                RemoveDocument(starter);
        }
        else
        {
            document.Editor.ApplySourceEdit(draft.Text);
            SelectDocumentTab(document);
            RefreshVisualDesigner(document);
        }

        // The disk may have changed since this draft was created. Keep the original fingerprint.
        SetRecoveryBaseline(document, draft.Baseline, draft.FileWasMissing);
        if (draft.Newline is "\n" or "\r\n" or "\r")
            document.SetSavedNewline(draft.Newline);
        document.IsDirty = true;
        UpdateDocumentLabel(document);
        int start = Math.Clamp(draft.SelectionStart, 0, document.Editor.TextLength);
        int length = Math.Clamp(draft.SelectionLength, 0, document.Editor.TextLength - start);
        document.Editor.Select(start, length);
        document.Editor.ScrollToCaret();

        TrackRecoveryChange(document);
        if (WriteRecovery(document))
        {
            UseRecoveryStore(store => store.RemoveAbandoned(candidate));
            status.Text = $"Obnovljeno · {document.DisplayName}";
        }
    }

    private bool UseRecoveryStore(Action<IdeRecoveryStore> operation)
    {
        try
        {
            operation(recoveryStore ??= new IdeRecoveryStore());
            recoveryStorageWarning = false;
            return true;
        }
        catch (Exception exception) when (IsFileError(exception) || exception is SecurityException)
        {
            if (!recoveryStorageWarning)
            {
                status.Text = "Samodejna obnovitev ni na voljo. Shrani delo v datoteko.";
                recoveryStorageWarning = true;
            }
            return false;
        }
    }

    private void FinishRecovery(FormClosedEventArgs args)
    {
        if (args.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
            return;

        recoveryTimer.Stop();
        changedDrafts.Clear();
        foreach (Guid id in recoveryIds.Values.Concat(removedDrafts).Distinct().ToArray())
            RemoveRecovery(id);
        recoveryIds.Clear();
        recoveryTimer.Stop();
    }
}
