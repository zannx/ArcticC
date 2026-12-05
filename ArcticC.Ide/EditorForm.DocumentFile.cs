using System.Security.Cryptography;
using System.Text;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private static readonly Encoding DocumentUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private readonly Dictionary<EditorDocument, DiskDocumentStamp> documentDiskBaselines = [];

    private sealed record DiskDocumentStamp(string? Hash, Encoding? Encoding)
    {
        internal static DiskDocumentStamp Missing { get; } = new(null, null);
    }

    private sealed record DiskDocumentContents(string Source, DiskDocumentStamp Stamp);

    private (string? Hash, bool Missing) GetRecoveryBaseline(EditorDocument document) =>
        documentDiskBaselines.TryGetValue(document, out DiskDocumentStamp? stamp)
            ? (stamp.Hash, stamp.Hash is null)
            : (null, false);

    private void SetRecoveryBaseline(EditorDocument document, string? baseline, bool missing)
    {
        if (document.FilePath is null || baseline is null && !missing)
            documentDiskBaselines.Remove(document);
        else
            documentDiskBaselines[document] = baseline is null ? DiskDocumentStamp.Missing : new DiskDocumentStamp(baseline, null);
    }

    private static FileStream? TryOpenDocumentFile(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static DiskDocumentStamp ReadDiskStamp(FileStream? file)
    {
        if (file is null)
            return DiskDocumentStamp.Missing;

        Span<byte> byteOrder = stackalloc byte[4];
        int length = file.ReadAtLeast(byteOrder, byteOrder.Length, throwOnEndOfStream: false);
        ReadOnlySpan<byte> prefix = byteOrder[..length];
        Encoding encoding = prefix.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 }) ? Encoding.UTF32 :
            prefix.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF }) ? new UTF32Encoding(bigEndian: true, byteOrderMark: true) :
            prefix.StartsWith(new byte[] { 0xFF, 0xFE }) ? Encoding.Unicode :
            prefix.StartsWith(new byte[] { 0xFE, 0xFF }) ? Encoding.BigEndianUnicode :
            prefix.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? Encoding.UTF8 : DocumentUtf8;
        file.Position = 0;
        return new DiskDocumentStamp(Convert.ToHexString(SHA256.HashData(file)), encoding);
    }

    private static DiskDocumentStamp ReadDiskStamp(string path)
    {
        using FileStream? file = TryOpenDocumentFile(path);
        return ReadDiskStamp(file);
    }

    private static DiskDocumentContents? ReadOptionalDiskDocument(string path)
    {
        using FileStream? file = TryOpenDocumentFile(path);
        if (file is null)
            return null;

        DiskDocumentStamp stamp = ReadDiskStamp(file);
        file.Position = 0;
        using var reader = new StreamReader(file, stamp.Encoding!, detectEncodingFromByteOrderMarks: false);
        return new DiskDocumentContents(reader.ReadToEnd(), stamp);
    }

    private static DiskDocumentContents ReadDiskDocument(string path) => ReadOptionalDiskDocument(path) ??
        throw new FileNotFoundException("Datoteke ni več na disku.", path);

    private void ReloadDocumentFromDisk(EditorDocument document, string path)
    {
        DiskDocumentContents contents = ReadDiskDocument(path);
        int selection = Math.Min(document.Editor.SelectionStart, contents.Source.Length);
        int length = Math.Min(document.Editor.SelectionLength, contents.Source.Length - selection);
        document.AdoptLineEndings(contents.Source);
        document.Editor.ApplySourceEdit(contents.Source);
        document.Editor.Select(selection, length);
        documentDiskBaselines[document] = contents.Stamp;
        CompleteDocumentSave(document, path, "Znova naloženo");
    }

    private bool ResolveDocumentConflict(EditorDocument document, string path, DiskDocumentStamp onDisk)
    {
        using var dialog = new Form
        {
            Text = "Datoteka se je spremenila na disku",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false,
            ClientSize = new Size(640, 205),
        };
        ProjectDialogStyle.Apply(dialog);
        dialog.StartPosition = FormStartPosition.CenterParent;

        string reason = onDisk.Hash is null ? "Datoteke na disku ni več." : "Vsebina datoteke na disku je drugačna od različice v zavihku.";
        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            Margin = Padding.Empty,
        };
        for (int i = 0; i < actions.ColumnCount; i++)
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / actions.ColumnCount));

        AddAction("Znova naloži", DialogResult.Retry, 0, onDisk.Hash is not null);
        AddAction("Shrani kopijo…", DialogResult.Yes, 1, enabled: true);
        Button keep = AddAction("Obdrži urejanje", DialogResult.Cancel, 2, enabled: true);
        dialog.AcceptButton = keep;
        dialog.CancelButton = keep;

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18) };
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        body.Controls.Add(ProjectDialogStyle.Label(reason), 0, 0);
        Label filename = ProjectDialogStyle.Label(path);
        filename.AutoEllipsis = true;
        body.Controls.Add(filename, 0, 1);
        body.Controls.Add(ProjectDialogStyle.Label(onDisk.Hash is null
            ? "Zavihek lahko ohraniš ali shraniš njegovo vsebino kot novo datoteko."
            : "Ponovno nalaganje zavrže spremembe v zavihku. Kopija ohrani obe različici."), 0, 2);
        body.Controls.Add(actions, 0, 3);
        dialog.Controls.Add(body);

        switch (dialog.ShowDialog(this))
        {
            case DialogResult.Retry:
                ReloadDocumentFromDisk(document, path);
                return true;
            case DialogResult.Yes:
                return SaveDocumentAs(document, copyOf: path);
            default:
                return false;
        }

        Button AddAction(string label, DialogResult response, int column, bool enabled)
        {
            Button button = ProjectDialogStyle.Button(label, primary: response == DialogResult.Cancel);
            button.AccessibleName = label;
            button.Margin = new Padding(column == 0 ? 0 : 7, 0, 0, 0);
            button.DialogResult = response;
            button.Enabled = enabled;
            actions.Controls.Add(button, column, 0);
            return button;
        }
    }

    private static bool TryPublishDocument(string path, string source, DiskDocumentStamp expected,
        Encoding encoding, out DiskDocumentStamp current)
    {
        string directory = Path.GetDirectoryName(path)!;
        string identifier = Guid.NewGuid().ToString("N");
        string temporary = Path.Combine(directory, $".arcticc-{identifier}.tmp");
        string backup = Path.Combine(directory, $"arcticc-prejsnja-{identifier}.bak");
        bool temporaryCreated = false;
        bool deleteBackup = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporaryCreated = true;
                using (var writer = new StreamWriter(stream, encoding, leaveOpen: true))
                    writer.Write(source);
                stream.Flush(flushToDisk: true);
            }
            DiskDocumentStamp staged = ReadDiskStamp(temporary);
            using FileStream? existing = TryOpenDocumentFile(path);
            current = ReadDiskStamp(existing);
            if (expected.Hash != current.Hash)
                return false;

            if (existing is null)
            {
                try { File.Move(temporary, path, overwrite: false); }
                catch (IOException) when (File.Exists(path))
                {
                    current = ReadDiskStamp(path);
                    return false;
                }
            }
            else
            {
                // Holding the source handle blocks in-place writes. An atomic replacement from
                // another application can still race us, so verify the displaced bytes.
                try
                {
                    File.Replace(temporary, path, backup);
                    if (ReadDiskStamp(backup).Hash != expected.Hash)
                        throw new IOException("Med shranjevanjem je druga aplikacija zamenjala datoteko.");
                    deleteBackup = true;
                }
                catch (Exception exception) when (IsFileError(exception) && File.Exists(backup))
                {
                    throw new IOException($"Prejšnja različica je ohranjena v datoteki:\n{backup}", exception);
                }
            }

            current = staged;
            return true;
        }
        finally
        {
            if (temporaryCreated)
                DeleteDocumentScratchFile(temporary);
            if (deleteBackup)
                DeleteDocumentScratchFile(backup);
        }
    }

    private static void DeleteDocumentScratchFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (IsFileError(exception)) { }
    }
}
