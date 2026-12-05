using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class ArcticFsBrowserDialog : Form
{
    private const string OpenTitle = "Odpri sliko ArcticFS";
    private const string ExportTitle = "Izvozi datoteko ArcticFS";
    private readonly string initialDirectory;
    private readonly CancellationTokenSource close = new();
    private readonly ImageList icons = new() { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
    private readonly List<Bitmap> glyphs = [];
    private readonly Button openImage = ProjectDialogStyle.Button("Odpri sliko", icon: IdeIcon.OpenFile, width: 137);
    private readonly Button export = ProjectDialogStyle.Button("Izvozi datoteko", icon: IdeIcon.Download, width: 166);
    private readonly TextBox volume = ReadOnlyText("Podatki o sliki ArcticFS");
    private readonly TextBox details = ReadOnlyText("Podatki o zapisu ArcticFS");
    private readonly Label exportStatus = ProjectDialogStyle.Label("");
    private readonly TreeView tree = new()
    {
        AccessibleName = "Katalog ArcticFS",
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 5, 0),
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
        BorderStyle = BorderStyle.FixedSingle,
        HideSelection = false,
        ShowNodeToolTips = true,
    };
    private FreestandingDiskCatalog? catalog;
    private string? imagePath;
    private bool exporting;
    private bool resourcesDisposed;

    internal ArcticFsBrowserDialog(string initialDirectory, string? initialImage)
    {
        this.initialDirectory = initialDirectory;
        ProjectDialogStyle.Apply(this);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Text = "Brskalnik ArcticFS";
        ClientSize = new Size(865, 520);
        MinimumSize = new Size(635, 405);
        MaximizeBox = true;

        foreach (IdeIcon icon in new[] { IdeIcon.NewFolder, IdeIcon.OpenFile, IdeIcon.Package, IdeIcon.Copy })
        {
            Bitmap image = IdeIconButton.CreateImage(icon, icons.ImageSize.Width, ProjectDialogStyle.Text);
            glyphs.Add(image);
            icons.Images.Add(image);
        }
        tree.ImageList = icons;
        tree.AfterSelect += (_, _) => RefreshSelection();
        openImage.Click += async (_, _) => await PickImageAsync();
        export.Click += async (_, _) => await ExportAsync();

        Button dismiss = ProjectDialogStyle.Button("Zapri", icon: IdeIcon.Close, width: 105);
        dismiss.DialogResult = DialogResult.Cancel;
        CancelButton = dismiss;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, 40));
        root.RowStyles.Add(new(SizeType.Absolute, 103));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, 40));

        var commands = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        commands.ColumnStyles.Add(new(SizeType.Absolute, openImage.Width + 6));
        commands.ColumnStyles.Add(new(SizeType.Absolute, export.Width + 6));
        commands.ColumnStyles.Add(new(SizeType.Percent, 100));
        openImage.Margin = export.Margin = new Padding(0, 0, 6, 6);
        commands.Controls.Add(openImage, 0, 0);
        commands.Controls.Add(export, 1, 0);
        root.Controls.Add(commands, 0, 0);
        volume.Margin = new Padding(0, 0, 0, 6);
        volume.Text = "Odpri odklopljeno sliko navideznega diska ArcticFS.";
        root.Controls.Add(volume, 0, 1);

        var contents = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        contents.ColumnStyles.Add(new(SizeType.Percent, 50));
        contents.ColumnStyles.Add(new(SizeType.Percent, 50));
        details.Margin = new Padding(5, 0, 0, 0);
        contents.Controls.Add(tree, 0, 0);
        contents.Controls.Add(details, 1, 0);
        root.Controls.Add(contents, 0, 2);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new(SizeType.Absolute, dismiss.Width));
        dismiss.Margin = new Padding(0, 6, 0, 0);
        exportStatus.AccessibleName = "Stanje izvoza ArcticFS";
        exportStatus.AccessibleRole = AccessibleRole.StatusBar;
        exportStatus.AutoEllipsis = true;
        footer.Controls.Add(exportStatus, 0, 0);
        footer.Controls.Add(dismiss, 1, 0);
        root.Controls.Add(footer, 0, 3);
        Controls.Add(root);
        RefreshSelection();

        Shown += async (_, _) =>
        {
            openImage.Focus();
            if (initialImage is not null)
                await LoadSnapshotAsync(initialImage);
        };
    }

    private async Task PickImageAsync()
    {
        using var picker = new OpenFileDialog
        {
            Title = OpenTitle,
            InitialDirectory = ImageDirectory,
            Filter = "Slike navideznih diskov (*.img)|*.img|Vse datoteke (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            await LoadSnapshotAsync(picker.FileName);
    }

    private async Task LoadSnapshotAsync(string path)
    {
        CancellationToken token = close.Token;
        imagePath = path;
        catalog = null;
        openImage.Enabled = false;
        tree.Nodes.Clear();
        exportStatus.Text = "";
        volume.Text = $"Berem sliko …{Environment.NewLine}{path}";
        RefreshSelection();
        try
        {
            FreestandingDiskCatalog result = await Task.Run(
                () => FreestandingDiskCatalog.Parse(FreestandingDiskImage.ReadDetachedSnapshot(path)), token);
            if (!token.IsCancellationRequested)
            {
                catalog = result;
                volume.Text = $"{path}{Environment.NewLine}ArcticFS v{result.Version} · 1 MiB · {result.Entries.Count} zapisov{Environment.NewLine}SHA-256 {result.Sha256}";
                FillTree(result);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is InvalidDataException || ProjectDialogStyle.IsProjectError(exception))
        {
            if (!token.IsCancellationRequested)
            {
                string heading = exception is InvalidDataException ? "Katalog ArcticFS ni veljaven" : "Slike ArcticFS ni bilo mogoče prebrati";
                volume.Text = $"{heading}{Environment.NewLine}{path}{Environment.NewLine}{exception.Message}";
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                openImage.Enabled = true;
                RefreshSelection();
            }
        }
    }

    private void FillTree(FreestandingDiskCatalog result)
    {
        tree.BeginUpdate();
        try
        {
            var root = new TreeNode("/") { ImageIndex = 0, SelectedImageIndex = 0 };
            tree.Nodes.Add(root);
            var byPath = new Dictionary<string, TreeNode>(StringComparer.Ordinal) { ["/"] = root };
            foreach (FreestandingDiskCatalogEntry entry in result.Entries)
            {
                int separator = entry.Path.LastIndexOf('/');
                int icon = entry.Kind switch
                {
                    FreestandingDiskEntryKind.Directory => 0,
                    FreestandingDiskEntryKind.TextFile => 1,
                    FreestandingDiskEntryKind.BinaryFile => 2,
                    _ => 3,
                };
                var node = new TreeNode(entry.Path[(separator + 1)..])
                {
                    Tag = entry, ToolTipText = entry.Path, ImageIndex = icon, SelectedImageIndex = icon,
                };
                byPath[separator == 0 ? "/" : entry.Path[..separator]].Nodes.Add(node);
                byPath.Add(entry.Path, node);
            }
            root.Expand();
            tree.SelectedNode = root;
        }
        finally
        {
            tree.EndUpdate();
        }
    }

    private FreestandingDiskCatalogEntry? SelectedEntry => tree.SelectedNode?.Tag as FreestandingDiskCatalogEntry;
    private string ImageDirectory => Path.GetDirectoryName(imagePath) ?? initialDirectory;

    private void RefreshSelection()
    {
        FreestandingDiskCatalogEntry? entry = SelectedEntry;
        export.Enabled = catalog is not null && !exporting && IsFile(entry);
        if (entry is null)
        {
            details.Text = catalog is null ? "" : "Izberi zapis v katalogu.";
            return;
        }

        string kind = entry.Kind switch
        {
            FreestandingDiskEntryKind.Directory => "Mapa",
            FreestandingDiskEntryKind.TextFile => "Besedilna datoteka",
            FreestandingDiskEntryKind.BinaryFile => "Binarna datoteka",
            _ => "Simbolna povezava",
        };
        var lines = new List<string> { entry.Path, kind, $"Kataloški zapis {entry.Slot}" };
        if (IsFile(entry))
            lines.Add($"{entry.ByteLength} B");
        if (entry.IsCompressed)
            lines.Add("Stisnjena z RLE");
        if (entry.IsReadOnly)
            lines.Add("Samo za branje v gostu");
        if (entry.LinkTarget is { } target)
            lines.Add($"Cilj v gostu · {target}");
        details.Lines = [.. lines];
    }

    private async Task ExportAsync()
    {
        if (catalog is not { } snapshot || SelectedEntry is not { } entry || !IsFile(entry) || exporting)
            return;

        string name = entry.Path[(entry.Path.LastIndexOf('/') + 1)..];
        if (!ProjectEntries.IsValidName(name))
            name = entry.Kind == FreestandingDiskEntryKind.BinaryFile ? "arcticfs-export.bin" : "arcticfs-export.txt";
        using var picker = new SaveFileDialog
        {
            Title = ExportTitle, InitialDirectory = ImageDirectory, FileName = name,
            Filter = "Vse datoteke (*.*)|*.*", AddExtension = false, OverwritePrompt = false,
            CheckPathExists = true, RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;

        string destination = picker.FileName;
        CancellationToken token = close.Token;
        exporting = true;
        openImage.Enabled = false;
        exportStatus.Text = "Izvažam datoteko …";
        RefreshSelection();
        try
        {
            byte[] data = snapshot.ReadFile(entry.Path);
            await Task.Run(() => SaveExport(destination, data, token), token);
            if (!token.IsCancellationRequested)
                exportStatus.Text = $"Izvoženo · {destination}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception))
        {
            if (!token.IsCancellationRequested)
                exportStatus.Text = $"Izvoz ni uspel · {destination}. {exception.Message}";
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                exporting = false;
                openImage.Enabled = true;
                RefreshSelection();
            }
        }
    }

    private static void SaveExport(string destination, byte[] bytes, CancellationToken token)
    {
        string path = Path.GetFullPath(destination);
        string root = Path.GetPathRoot(path)!;
        if (root.Length != 3 || root[1] != ':' || !char.IsAsciiLetter(root[0]) ||
            new DriveInfo(root).DriveType == DriveType.Network || !ProjectEntries.IsValidName(Path.GetFileName(path)))
            throw new IOException("Izberi ime običajne datoteke v lokalni mapi.");

        string stage = Path.Combine(Path.GetDirectoryName(path)!, $".arcticfs-export-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                output.Write(bytes);
            }
            token.ThrowIfCancellationRequested();
            File.Move(stage, path, overwrite: false);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(stage); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static bool IsFile(FreestandingDiskCatalogEntry? entry) =>
        entry?.Kind is FreestandingDiskEntryKind.TextFile or FreestandingDiskEntryKind.BinaryFile;

    private static TextBox ReadOnlyText(string name) => new()
    {
        AccessibleName = name, Dock = DockStyle.Fill, ReadOnly = true, Multiline = true,
        BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text,
        BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.Vertical, Margin = Padding.Empty,
    };

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        close.Cancel();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            close.Cancel();
            close.Dispose();
            tree.ImageList = null;
            icons.Dispose();
            foreach (Bitmap glyph in glyphs)
                glyph.Dispose();
        }
        base.Dispose(disposing);
    }
}
