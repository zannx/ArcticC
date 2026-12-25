using ArcticC.Projects;
using ArcticC.Tooling;
using System.Drawing.Drawing2D;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private async void ShowDependencyGraph()
    {
        if (IsDocumentLocked)
            return;
        string? path = workspaceProjectRoot is { } root ? ProjectWorkspace.FindSourcePath(root) : null;
        path ??= activeDocument is { FilePath: { } file } && HasArcticSource(activeDocument) ? file : null;
        if (path == null)
        {
            status.Text = "Odpri projekt ali shrani datoteko .arcticc.";
            return;
        }

        var buffers = CaptureOpenSourceBuffers();
        try
        {
            ModuleGraph graph = await Task.Run(() => ModuleGraph.Read(path, buffers));
            if (IsDisposed || Disposing || IsDocumentLocked || !OpenSourceBuffersMatch(buffers))
                return;
            using var dialog = new ModuleGraphDialog(graph);
            if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedFile is { } target)
                OpenPath(target);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            if (!IsDisposed && !Disposing)
                ShowFileError("Grafa ni bilo mogoče pripraviti.", ex);
        }
    }
}

internal sealed class ModuleGraphDialog : Form
{
    internal string? SelectedFile { get; private set; }

    internal ModuleGraphDialog(ModuleGraph graph)
    {
        ProjectDialogStyle.Apply(this);
        Text = "Graf odvisnosti";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimumSize = new Size(530, 275);
        Padding = new Padding(12);
        var title = ProjectDialogStyle.Heading($"Moduli ({graph.Nodes.Count})    ·    Uvozi ({graph.Edges.Count})");
        title.Dock = DockStyle.Top;
        title.Height = 44;
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(0, 10, 0, 10) };
        var open = ProjectDialogStyle.Button("Odpri datoteko", primary: true, width: 155);
        open.Dock = DockStyle.Right;
        open.Enabled = false;
        var hint = ProjectDialogStyle.Label("");
        hint.Dock = DockStyle.Fill;
        hint.AutoEllipsis = true;
        footer.Controls.Add(hint);
        footer.Controls.Add(open);
        var invalid = graph.Issues.Select(issue => issue.Node).ToHashSet();
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = ProjectDialogStyle.Surface };
        var grid = graph.Layout();
        var board = new DrawingPanel
        {
            Size = new Size(310 * grid.Max(p => p.Column) + 278, 94 * (1 + grid.Max(p => p.Row)) + 15)
        };
        ClientSize = new Size(Math.Clamp(board.Width + 48, 660, 1050), Math.Clamp(board.Height + 158, 264, 580));
        var counts = grid.ToLookup(p => p.Column).ToDictionary(group => group.Key, group => group.Count());
        int maxRows = counts.Values.Max();
        var nodes = new Button[graph.Nodes.Count];
        var tips = new ToolTip();
        Disposed += (_, _) => tips.Dispose();
        int selected = -1;
        var issuesByNode = graph.Issues.ToLookup(i => i.Node);
        var outgoing = graph.Edges.ToLookup(e => e.From);
        var incoming = graph.Edges.ToLookup(e => e.To);
        void OpenSelected()
        {
            if (selected < 0 || graph.Nodes[selected].File is not { } file || !File.Exists(file)) return;
            SelectedFile = file;
            DialogResult = DialogResult.OK;
        }
        open.Click += (_, _) => OpenSelected();
        string Describe(int id)
        {
            var issues = issuesByNode[id].Select(i => $"Vrstica {i.Line} · {i.Message}");
            var uses = outgoing[id].Select(e =>
                $"{e.Line} → {graph.Nodes[e.To].Name}" + (e.Alias == null ? "" : $" ({e.Alias})"));
            var users = incoming[id].Select(e => $"← {graph.Nodes[e.From].Name} · {e.Line}");
            return string.Join("    ", issues.Concat(uses).Concat(users));
        }
        foreach (var node in graph.Nodes)
        {
            int id = node.Id;
            var problem = invalid.Contains(id) || node.Kind == "unresolved";
            string kind = node.Kind switch
            {
                "entry" => "ZAČETEK", "standard" => "KNJIŽNICA", "unresolved" => "MANJKA", _ => "MODUL"
            };
            var button = new NodeButton
            {
                Location = new Point(24 + grid[id].Column * 310,
                    24 + grid[id].Row * 94 + (maxRows - counts[grid[id].Column]) * 47),
                Size = new Size(230, 60), Padding = new Padding(8, 2, 8, 2),
                FlatStyle = FlatStyle.Flat, BackColor = ProjectDialogStyle.Canvas,
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false,
                ForeColor = problem ? Color.LightSalmon : id == 0 ? Color.Aquamarine : ProjectDialogStyle.Text,
                Text = kind + Environment.NewLine + node.Name, AccessibleName = node.Name,
                Cursor = Cursors.Hand, TabIndex = id
            };
            string detail = Describe(id);
            tips.SetToolTip(button, node.Name + Environment.NewLine + detail);
            void SelectNode()
            {
                if (selected >= 0)
                    nodes[selected].BackColor = ProjectDialogStyle.Canvas;
                selected = id;
                button.BackColor = ProjectDialogStyle.Selection;
                open.Enabled = File.Exists(node.File);
                hint.Text = node.Name + "    " + detail;
                hint.ForeColor = button.ForeColor;
                board.Invalidate();
            }
            button.Enter += (_, _) => SelectNode();
            button.Click += (_, _) => SelectNode();
            button.DoubleClick += (_, _) => OpenSelected();
            nodes[id] = button;
            board.Controls.Add(button);
        }
        board.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var edge in graph.Edges)
            {
                Rectangle a = nodes[edge.From].Bounds, b = nodes[edge.To].Bounds;
                bool focus = edge.From == selected || edge.To == selected;
                using var arrow = new AdjustableArrowCap(4, 5);
                using var pen = new Pen(edge.Cycle ? Color.Salmon : focus ? Color.Aquamarine : Color.SteelBlue, focus ? 2 : 1.5f)
                    { CustomEndCap = arrow };
                int y = a.Top + a.Height / 2, v = b.Top + b.Height / 2;
                if (edge.Cycle)
                    e.Graphics.DrawLines(pen, new Point[] { new(a.Right, y), new(a.Right + 12, y),
                        new(a.Right + 12, a.Bottom + 10), new(b.Left - 15, a.Bottom + 10), new(b.Left - 15, v), new(b.Left, v) });
                else
                    e.Graphics.DrawBezier(pen, a.Right, y, a.Right + 44, y, b.Left - 44, v, b.Left, v);
            }
        };
        viewport.Controls.Add(board);
        Controls.Add(viewport);
        Controls.Add(footer);
        Controls.Add(title);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelected(); }
        };
        Shown += (_, _) => nodes[graph.Issues.FirstOrDefault()?.Node ?? 0].Focus();
    }

    private sealed class NodeButton : Button
    {
        internal NodeButton() => SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);
    }

    private sealed class DrawingPanel : Panel
    {
        internal DrawingPanel() => DoubleBuffered = true;
    }
}
