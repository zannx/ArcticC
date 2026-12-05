using System.Globalization;

namespace ArcticC.Ide;

internal sealed record IdeQuickItem(string Name, string Detail, IdeIcon Icon, Action Execute,
    string? Shortcut = null, bool Enabled = true);

internal sealed class IdeQuickPicker : Form
{
    private readonly TextBox query;
    private readonly ListBox results = new();
    private readonly Label emptyHint = ProjectDialogStyle.Label("");
    private readonly Dictionary<(IdeIcon Icon, bool Enabled), Bitmap> icons = new();
    private IReadOnlyList<IdeQuickItem> items;
    private bool loading;
    private string? emptyMessage;

    internal IdeQuickItem? SelectedItem { get; private set; }

    internal IdeQuickPicker(string title, string placeholder, IReadOnlyList<IdeQuickItem> items, bool loading = false)
    {
        this.items = items;
        this.loading = loading;
        ProjectDialogStyle.Apply(this);
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(620, 400);
        MinimumSize = new Size(380, 240);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        query = ProjectDialogStyle.Input(placeholder);
        query.PlaceholderText = placeholder;
        query.Margin = new Padding(0, 0, 0, 8);
        query.TextChanged += (_, _) => RefreshResults();
        content.Controls.Add(query, 0, 0);

        results.AccessibleName = title;
        results.DisplayMember = nameof(IdeQuickItem.Name);
        results.Dock = DockStyle.Fill;
        results.Margin = Padding.Empty;
        results.BackColor = ProjectDialogStyle.Surface;
        results.ForeColor = ProjectDialogStyle.Text;
        results.BorderStyle = BorderStyle.None;
        results.DrawMode = DrawMode.OwnerDrawFixed;
        results.IntegralHeight = false;
        results.DrawItem += DrawResult;
        results.KeyDown += (_, e) =>
        {
            if (e.KeyData != Keys.Enter)
                return;
            AcceptResult();
            e.SuppressKeyPress = true;
        };
        results.MouseDoubleClick += (_, e) =>
        {
            if (results.IndexFromPoint(e.Location) != ListBox.NoMatches)
                AcceptResult();
        };

        var resultArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        emptyHint.TextAlign = ContentAlignment.MiddleCenter;
        emptyHint.BackColor = ProjectDialogStyle.Surface;
        resultArea.Controls.Add(results);
        resultArea.Controls.Add(emptyHint);
        content.Controls.Add(resultArea, 0, 1);

        Label keys = ProjectDialogStyle.Label("↑ ↓  Izberi     Enter  Potrdi     Esc  Zapri");
        keys.AutoSize = true;
        keys.Margin = new Padding(0, 8, 0, 0);
        content.Controls.Add(keys, 0, 2);
        Controls.Add(content);

        RefreshResults();
        Shown += (_, _) =>
        {
            results.ItemHeight = LogicalToDeviceUnits(42);
            query.Focus();
        };
    }

    internal void SetItems(IReadOnlyList<IdeQuickItem> newItems, string? emptyMessage = null)
    {
        items = newItems;
        this.emptyMessage = emptyMessage;
        loading = false;
        RefreshResults();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        switch (keys)
        {
            case Keys.Escape:
                DialogResult = DialogResult.Cancel;
                return true;
            case Keys.Enter:
                AcceptResult();
                return true;
            case Keys.Up or Keys.Down when query.Focused:
                if (results.Items.Count != 0)
                    results.SelectedIndex = Math.Clamp(results.SelectedIndex + (keys == Keys.Down ? 1 : -1), 0, results.Items.Count - 1);
                return true;
            default:
                return base.ProcessCmdKey(ref message, keys);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        DisposeIcons();
        results.ItemHeight = LogicalToDeviceUnits(42);
        results.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            DisposeIcons();
        base.Dispose(disposing);
    }

    private void DisposeIcons()
    {
        foreach (Bitmap icon in icons.Values)
            icon.Dispose();
        icons.Clear();
    }

    private void RefreshResults()
    {
        IdeQuickItem? previous = results.SelectedItem as IdeQuickItem;
        string[] words = query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        IdeQuickItem[] matches = items.Where(item => words.All(word =>
            Contains(item.Name, word) || Contains(item.Detail, word) || Contains(item.Shortcut, word))).ToArray();

        results.BeginUpdate();
        try
        {
            results.Items.Clear();
            results.Items.AddRange(matches);
            int index = previous is null ? -1 : Array.IndexOf(matches, previous);
            if (index < 0)
                index = Array.FindIndex(matches, item => item.Enabled);
            results.SelectedIndex = index < 0 && matches.Length > 0 ? 0 : index;
        }
        finally
        {
            results.EndUpdate();
        }

        emptyHint.Visible = matches.Length == 0;
        if (matches.Length == 0)
        {
            emptyHint.Text = loading ? "Iščem datoteke …" : items.Count == 0 && emptyMessage is not null ? emptyMessage : "Ni zadetkov.";
            emptyHint.BringToFront();
        }
    }

    private static bool Contains(string? value, string word) => value is not null &&
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(value, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void AcceptResult()
    {
        if (results.SelectedItem is not IdeQuickItem { Enabled: true } item)
            return;
        SelectedItem = item;
        DialogResult = DialogResult.OK;
    }

    private void DrawResult(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= results.Items.Count || results.Items[e.Index] is not IdeQuickItem item)
            return;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color foreground = item.Enabled ? ProjectDialogStyle.Text : ProjectDialogStyle.Muted;
        using var background = new SolidBrush(selected ? ProjectDialogStyle.Selection : ProjectDialogStyle.Surface);
        e.Graphics.FillRectangle(background, e.Bounds);

        if (!icons.TryGetValue((item.Icon, item.Enabled), out Bitmap? image))
        {
            image = IdeIconButton.CreateImage(item.Icon, LogicalToDeviceUnits(18), foreground);
            icons.Add((item.Icon, item.Enabled), image);
        }

        int padding = LogicalToDeviceUnits(10);
        int left = e.Bounds.Left + padding;
        e.Graphics.DrawImageUnscaled(image, left, e.Bounds.Top + (e.Bounds.Height - image.Height) / 2);
        left += image.Width + padding;
        int right = e.Bounds.Right - padding;
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        int rowHeight = e.Bounds.Height / 2;

        if (item.Shortcut is not null)
        {
            const TextFormatFlags shortcutFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            int width = TextRenderer.MeasureText(e.Graphics, item.Shortcut, Font,
                new Size(int.MaxValue, int.MaxValue), shortcutFlags).Width + padding;
            TextRenderer.DrawText(e.Graphics, item.Shortcut, Font,
                new Rectangle(right - width, e.Bounds.Top, width, e.Bounds.Height), ProjectDialogStyle.Muted,
                shortcutFlags | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            right -= width + padding;
        }

        int textWidth = Math.Max(0, right - left);
        TextRenderer.DrawText(e.Graphics, item.Name, Font,
            new Rectangle(left, e.Bounds.Top, textWidth, item.Detail.Length == 0 ? e.Bounds.Height : rowHeight), foreground, flags);
        if (item.Detail.Length > 0)
            TextRenderer.DrawText(e.Graphics, item.Detail, Font,
                new Rectangle(left, e.Bounds.Top + rowHeight - 2, textWidth, rowHeight), ProjectDialogStyle.Muted, flags);

        e.DrawFocusRectangle();
    }
}
