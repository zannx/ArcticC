using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualPropertiesPanel
{
    private const string WallpaperFileFilter = "Slike (PNG, SVG, JPEG, BMP)|*.png;*.svg;*.jpg;*.jpeg;*.bmp";
    private readonly TableLayoutPanel wallpaperLayersPanel = Rows();
    private readonly ComboBox wallpaperFit = MakePicker("Prileganje ozadja");
    private readonly ListBox wallpaperLayerList = new()
    {
        AccessibleName = "Plasti ozadja",
        Dock = DockStyle.Top,
        Height = 84,
        IntegralHeight = false,
        HorizontalScrollbar = true,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = ProjectDialogStyle.Canvas,
        ForeColor = ProjectDialogStyle.Text,
    };
    private readonly NumericUpDown layerX = LayerNumber("X (px)", -VisualMarkup.MaxWallpaperXy, VisualMarkup.MaxWallpaperXy);
    private readonly NumericUpDown layerY = LayerNumber("Y (px)", -VisualMarkup.MaxWallpaperXy, VisualMarkup.MaxWallpaperXy);
    private readonly NumericUpDown layerWidth = LayerNumber("Širina (px)", 1, VisualMarkup.MaxWallpaperLayerWidth);
    private readonly NumericUpDown layerHeight = LayerNumber("Višina (px)", 1, VisualMarkup.MaxWallpaperLayerHeight);
    private readonly NumericUpDown layerOrder = LayerNumber("Z-indeks", VisualMarkup.MinWallpaperZIndex, VisualMarkup.MaxWallpaperZIndex);
    private readonly Button addWallpaperLayer = ProjectDialogStyle.Button("Dodaj sliko", width: 90);
    private readonly Button replaceWallpaperLayer = ProjectDialogStyle.Button("Zamenjaj", width: 82);
    private readonly Button removeWallpaperLayer = ProjectDialogStyle.Button("Odstrani", width: 78);
    private readonly Button applyWallpaperLayer = ProjectDialogStyle.Button("Uporabi", width: 80);
    private IReadOnlyList<VisualWallpaperLayer> displayedWallpaperLayers = [];

    internal event Func<int, VisualWallpaperLayer?, bool>? WallpaperLayerChanged;

    private void AddWallpaperLayerEditor()
    {
        wallpaperLayersPanel.Visible = false;
        wallpaperLayersPanel.Margin = new Padding(0, 0, 0, 8);
        var canvas = Rows();
        canvas.ColumnCount = 2;
        canvas.ColumnStyles.Clear();
        canvas.ColumnStyles.Add(new(SizeType.Percent, 50));
        canvas.ColumnStyles.Add(new(SizeType.Percent, 50));
        Control width = CreateField(VisualWidgetProperty.WallpaperCanvasWidth, "Širina platna (px)");
        width.Margin = new Padding(0, 0, 6, 8);
        canvas.Controls.Add(width, 0, 0);
        canvas.Controls.Add(CreateField(VisualWidgetProperty.WallpaperCanvasHeight, "Višina platna (px)"), 1, 0);
        AddRow(wallpaperLayersPanel, canvas);
        AddRow(wallpaperLayersPanel, MakeLabel(wallpaperFit.AccessibleName!, ProjectDialogStyle.Muted));
        wallpaperFit.Items.AddRange(["Raztegni", "Zapolni z obrezom"]);
        wallpaperFit.SelectionChangeCommitted += (_, _) => SelectWallpaperFit();
        AddRow(wallpaperLayersPanel, wallpaperFit);
        AddRow(wallpaperLayersPanel, MakeLabel("Plasti ozadja", ProjectDialogStyle.Muted));
        AddRow(wallpaperLayersPanel, wallpaperLayerList);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        actions.Controls.AddRange([addWallpaperLayer, replaceWallpaperLayer, removeWallpaperLayer]);
        AddRow(wallpaperLayersPanel, actions);

        var position = Rows();
        position.ColumnCount = 2;
        position.ColumnStyles.Clear();
        position.ColumnStyles.Add(new(SizeType.Percent, 50));
        position.ColumnStyles.Add(new(SizeType.Percent, 50));
        AddNumber(layerX, 0, 0);
        AddNumber(layerY, 1, 0);
        AddNumber(layerWidth, 0, 1);
        AddNumber(layerHeight, 1, 1);
        AddNumber(layerOrder, 0, 2);
        applyWallpaperLayer.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        position.Controls.Add(applyWallpaperLayer, 1, 2);
        AddRow(wallpaperLayersPanel, position);
        AddRow(fields, wallpaperLayersPanel);

        addWallpaperLayer.Click += (_, _) => ChooseLayerImage(replace: false);
        replaceWallpaperLayer.Click += (_, _) => ChooseLayerImage(replace: true);
        removeWallpaperLayer.Click += (_, _) =>
        {
            int index = wallpaperLayerList.SelectedIndex;
            if (index >= 0)
                WallpaperLayerChanged?.Invoke(index, null);
        };
        applyWallpaperLayer.Click += (_, _) => ApplyWallpaperLayer();
        wallpaperLayerList.SelectedIndexChanged += (_, _) => ShowSelectedWallpaperLayer();

        void AddNumber(NumericUpDown input, int column, int row)
        {
            var field = Rows();
            field.Margin = new Padding(0, 0, column == 0 ? 6 : 0, 4);
            AddRow(field, MakeLabel(input.AccessibleName!, ProjectDialogStyle.Muted));
            AddRow(field, input);
            position.Controls.Add(field, column, row);
            input.KeyDown += (_, args) =>
            {
                if (args.KeyCode != Keys.Enter)
                    return;
                args.SuppressKeyPress = true;
                ApplyWallpaperLayer();
            };
        }
    }

    private void SelectWallpaperFit()
    {
        if (loading || widget is not { Role: VisualWidgetRole.Desktop } desktop || wallpaperFit.SelectedIndex < 0)
            return;

        bool cover = wallpaperFit.SelectedIndex == 1;
        if (cover != desktop.WallpaperCover && !ApplySelection(desktop, VisualWidgetProperty.WallpaperFit, cover ? "Cover" : "Stretch"))
            wallpaperFit.SelectedIndex = desktop.WallpaperCover ? 1 : 0;
    }

    private void ShowWallpaperLayerEditor(VisualDesignNode? desktop)
    {
        wallpaperLayersPanel.Visible = desktop is not null;
        if (desktop is null)
            return;

        wallpaperFit.SelectedIndex = desktop.WallpaperCover ? 1 : 0;
        int previous = wallpaperLayerList.SelectedIndex;
        if (!displayedWallpaperLayers.SequenceEqual(desktop.WallpaperLayers))
        {
            displayedWallpaperLayers = desktop.WallpaperLayers;
            wallpaperLayerList.BeginUpdate();
            try
            {
                wallpaperLayerList.Items.Clear();
                foreach (VisualWallpaperLayer layer in displayedWallpaperLayers)
                    wallpaperLayerList.Items.Add(FormattableString.Invariant($"{layer.Image}   ·   Z {layer.ZIndex}"));
                if (displayedWallpaperLayers.Count > 0)
                    wallpaperLayerList.SelectedIndex = Math.Clamp(previous, 0, displayedWallpaperLayers.Count - 1);
            }
            finally { wallpaperLayerList.EndUpdate(); }
        }
        ShowSelectedWallpaperLayer();
    }

    private void ShowSelectedWallpaperLayer()
    {
        addWallpaperLayer.Enabled = layoutDirectory is not null && displayedWallpaperLayers.Count < VisualMarkup.MaxWallpaperLayers;
        int index = wallpaperLayerList.SelectedIndex;
        bool selected = index >= 0 && index < displayedWallpaperLayers.Count;
        replaceWallpaperLayer.Enabled = selected && layoutDirectory is not null;
        applyWallpaperLayer.Enabled = removeWallpaperLayer.Enabled = selected;
        layerX.Enabled = layerY.Enabled = layerWidth.Enabled = layerHeight.Enabled = layerOrder.Enabled = selected;
        if (!selected)
            return;

        VisualWallpaperLayer layer = displayedWallpaperLayers[index];
        layerX.Value = layer.X;
        layerY.Value = layer.Y;
        layerWidth.Value = layer.Width;
        layerHeight.Value = layer.Height;
        layerOrder.Value = layer.ZIndex;
    }

    private void ApplyWallpaperLayer()
    {
        int index = wallpaperLayerList.SelectedIndex;
        if (loading || index < 0 || index >= displayedWallpaperLayers.Count)
            return;

        VisualWallpaperLayer old = displayedWallpaperLayers[index];
        VisualWallpaperLayer edited = EditedLayer(old.Image);
        if (edited != old)
            WallpaperLayerChanged?.Invoke(index, edited);
    }

    private VisualWallpaperLayer EditedLayer(string image) => new(image, (int)layerOrder.Value,
        (int)layerX.Value, (int)layerY.Value, (int)layerWidth.Value, (int)layerHeight.Value);

    private void ChooseLayerImage(bool replace)
    {
        if (!CommitPendingEdit() || layoutDirectory is not { } directory || widget is not { Role: VisualWidgetRole.Desktop } desktop)
            return;

        using var picker = new OpenFileDialog
        {
            Title = replace ? "Zamenjaj sliko plasti" : "Dodaj plast ozadja",
            Filter = WallpaperFileFilter,
            InitialDirectory = directory,
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            (string image, string? importedPath) = DesktopWallpaper.Select(directory, picker.FileName);
            int index = replace ? wallpaperLayerList.SelectedIndex : displayedWallpaperLayers.Count;
            VisualWallpaperLayer layer = replace ? EditedLayer(image) : new VisualWallpaperLayer(
                image, Math.Min(VisualMarkup.MaxWallpaperZIndex, 1 + displayedWallpaperLayers.Select(item => item.ZIndex).DefaultIfEmpty(-1).Max()),
                0, 0, desktop.WallpaperCanvasWidth, desktop.WallpaperCanvasHeight);
            if (WallpaperLayerChanged?.Invoke(index, layer) == true)
                wallpaperLayerList.SelectedIndex = index;
            else if (importedPath is not null)
                DesktopWallpaper.RemoveUnappliedImport(importedPath);
        }
        catch (Exception exception) when (DesktopWallpaper.IsImageError(exception))
        {
            ShowError($"Slike plasti ni bilo mogoče uporabiti. {exception.Message}");
        }
    }

    private static NumericUpDown LayerNumber(string label, int min, int max) => new()
    {
        AccessibleName = label,
        Minimum = min,
        Maximum = max,
        Dock = DockStyle.Top,
        Margin = Padding.Empty,
        BackColor = ProjectDialogStyle.Canvas,
        ForeColor = ProjectDialogStyle.Text,
    };
}
