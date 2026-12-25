using System.Globalization;
using System.Xml;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualPropertiesPanel : UserControl
{
    private const string NoClockDate = "Brez datuma";
    private readonly Label selection = MakeLabel("Klikni gradnik na predogledu.", ProjectDialogStyle.Muted);
    private readonly Label error = MakeLabel(string.Empty, Color.FromArgb(255, 171, 177));
    private readonly Label motionHint = MakeLabel("Pot animacije (MotionPath) uredi v zavihku XML.", ProjectDialogStyle.Muted);
    private readonly TableLayoutPanel fields = Rows();
    private readonly List<PropertyField> inputs = [];
    private readonly List<PropertyField> pendingBlur = [];
    private readonly System.Windows.Forms.Timer blurTimer = new() { Interval = 200 };
    private readonly ToolTip propertyHints = new() { InitialDelay = 700, ReshowDelay = 350 };
    private readonly TableLayoutPanel clockFormatRow = Rows();
    private readonly ComboBox clockFormat = MakePicker("Oblika zapisa ure");
    private readonly ComboBox clockDateFormat = MakePicker("Oblika zapisa datuma");
    private readonly TableLayoutPanel panelDirectionRow = Rows();
    private readonly ComboBox panelDirection = MakePicker("Usmeritev");
    private readonly CheckBox multiline = MakeOption("Večvrstični vnos");
    private readonly CheckBox canvasReadOnly = MakeOption("Samo prikaz slike");
    private readonly CheckBox workspace = MakeOption("Zapolni delovno površino");
    private readonly CheckBox terminal = MakeOption("Terminal");
    private readonly CheckBox contextMenu = MakeOption("Meni na desni klik");
    private readonly CheckBox showShortcuts = MakeOption("Pokaži bližnjice na namizju");
    private readonly TableLayoutPanel resultTargetRow = Rows();
    private readonly ComboBox resultTarget = MakePicker("Kam gre rezultat dogodka");
    private readonly TableLayoutPanel fileDialogRow = Rows();
    private readonly ComboBox fileDialog = MakePicker("Pogovorno okno za datoteko");
    private VisualDesignNode? widget;
    private PropertyField? committingField;
    private bool bootLayout;
    private string? layoutDirectory;
    private bool loading;

    internal VisualPropertiesPanel()
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AccessibleName = "Lastnosti gradnika";
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BackColor = ProjectDialogStyle.Surface;
        ForeColor = ProjectDialogStyle.Text;

        var layout = Rows();
        layout.AutoSize = false;
        layout.Dock = DockStyle.Fill;
        layout.Padding = new Padding(12, 8, 12, 0);
        Label title = MakeLabel("Lastnosti", ProjectDialogStyle.Text);
        var titleFont = new Font(Font, FontStyle.Bold);
        title.Font = titleFont;
        title.Disposed += (_, _) => titleFont.Dispose();
        title.Margin = new Padding(0, 0, 0, 5);
        AddRow(layout, title);
        selection.Margin = new Padding(0, 0, 0, 8);
        AddRow(layout, selection);
        AddRow(layout, constraintBounds);
        AddRow(layout, constraintParent);
        error.Margin = new Padding(0, 0, 0, 8);
        error.AccessibleRole = AccessibleRole.Alert;
        error.Visible = false;
        AddRow(layout, error);

        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        fields.Dock = DockStyle.Top;
        fields.Padding = new Padding(0, 0, 3, 10);
        viewport.Controls.Add(fields);
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(viewport, 0, layout.RowCount++);
        Controls.Add(layout);

        AddRow(fields, CreateField(VisualWidgetProperty.Text, "Besedilo"));
        AddRow(fields, CreateField(VisualWidgetProperty.Field, "Ime polja v kodi"));
        AddRow(fields, CreateField(VisualWidgetProperty.Placeholder, "Namig v polju"));
        AddRow(fields, CreateField(VisualWidgetProperty.TabLabels, "Imena zavihkov"));
        AddRow(fields, CreateField(VisualWidgetProperty.SaveDocument, "Funkcija za shranjevanje dokumenta"));
        multiline.CheckedChanged += (_, _) => SelectLayoutOption(multiline, VisualWidgetProperty.Multiline);
        canvasReadOnly.CheckedChanged += (_, _) => SelectLayoutOption(canvasReadOnly, VisualWidgetProperty.CanvasReadOnly);
        workspace.CheckedChanged += (_, _) => SelectLayoutOption(workspace, VisualWidgetProperty.Workspace);
        terminal.CheckedChanged += (_, _) => SelectLayoutOption(terminal, VisualWidgetProperty.Terminal);
        contextMenu.CheckedChanged += (_, _) => SelectLayoutOption(contextMenu, VisualWidgetProperty.ContextMenu);
        showShortcuts.CheckedChanged += (_, _) => SelectLayoutOption(showShortcuts, VisualWidgetProperty.ShowShortcuts);
        AddRow(fields, multiline);
        AddRow(fields, canvasReadOnly);
        AddRow(fields, workspace);
        AddRow(fields, terminal);
        AddRow(fields, contextMenu);
        AddRow(fields, showShortcuts);
        clockFormatRow.Visible = false;
        AddClockPicker(clockFormat, VisualWidgetProperty.ClockFormat,
            [VisualMarkup.ClockHourMinuteFormat, VisualMarkup.ClockHourMinuteSecondFormat]);
        AddClockPicker(clockDateFormat, VisualWidgetProperty.ClockDateFormat,
            [NoClockDate, VisualMarkup.ClockDayMonthYearDottedFormat, VisualMarkup.ClockDayMonthYearSlashedFormat, VisualMarkup.ClockYearMonthDayFormat]);
        AddRow(fields, clockFormatRow);
        panelDirectionRow.Margin = new Padding(0, 0, 0, 8);
        panelDirectionRow.Visible = false;
        Label directionCaption = MakeLabel(panelDirection.AccessibleName!, ProjectDialogStyle.Muted);
        directionCaption.Margin = new Padding(0, 0, 0, 3);
        AddRow(panelDirectionRow, directionCaption);
        panelDirection.Items.AddRange(["Navpično", "Vodoravno"]);
        panelDirection.SelectionChangeCommitted += SelectPanelDirection;
        AddRow(panelDirectionRow, panelDirection);
        AddRow(fields, panelDirectionRow);

        var dimensions = Rows();
        dimensions.ColumnCount = 2;
        dimensions.ColumnStyles.Clear();
        dimensions.ColumnStyles.Add(new(SizeType.Percent, 50));
        dimensions.ColumnStyles.Add(new(SizeType.Percent, 50));
        dimensions.RowStyles.Add(new(SizeType.AutoSize));
        Control width = CreateField(VisualWidgetProperty.Width, "Širina (px)");
        width.Margin = new Padding(0, 0, 6, 8);
        dimensions.Controls.Add(width, 0, 0);
        dimensions.Controls.Add(CreateField(VisualWidgetProperty.Height, "Višina (px)"), 1, 0);
        AddRow(fields, dimensions);
        AddRow(fields, constraintNotice);
        AddRow(fields, CreateConstraintFields());

        AddRow(fields, CreateField(VisualWidgetProperty.FontSize, "Velikost pisave (px)"));
        AddRow(fields, CreateField(VisualWidgetProperty.LetterSpacing, "Razmik med črkami (px)"));
        AddRow(fields, CreateField(VisualWidgetProperty.CornerRadius, "Polmer robov (px)"));
        AddColor(VisualWidgetProperty.Foreground, "Barva besedila");
        AddColor(VisualWidgetProperty.InputForeground, "Barva vnosa");
        AddColor(VisualWidgetProperty.Background, "Barva ozadja");
        AddRow(fields, CreateField(VisualWidgetProperty.BackgroundImage, "Slika ozadja", "Izberi ali uvozi sliko ozadja"));
        AddWallpaperLayerEditor();
        AddColor(VisualWidgetProperty.TitleBarBackground, "Ozadje naslovne vrstice");
        AddColor(VisualWidgetProperty.TitleBarForeground, "Barva naslova");
        AddColor(VisualWidgetProperty.ControlBackground, "Ozadje gumbov okna");
        AddColor(VisualWidgetProperty.ControlForeground, "Barva simbolov gumbov");
        AddColor(VisualWidgetProperty.CloseBackground, "Ozadje gumba Zapri");
        AddRow(fields, CreateField(VisualWidgetProperty.Image, "Slika ozadja (.png)", "Izberi sliko PNG iz projekta"));
        AddRow(fields, CreateField(VisualWidgetProperty.ButtonImage, "Slika gumba (.png)", "Izberi sliko gumba PNG"));
        AddRow(fields, CreateField(VisualWidgetProperty.Animation, "Mapa s sličicami PNG", "Izberi mapo animacije v projektu"));
        AddRow(fields, CreateField(VisualWidgetProperty.AnimationImage, "Slika animacije (.png)", "Izberi sliko animacije PNG iz projekta"));
        motionHint.Margin = new Padding(0, 0, 0, 8);
        motionHint.Visible = false;
        AddRow(fields, motionHint);
        AddRow(fields, CreateField(VisualWidgetProperty.AnimationX, "Položaj animacije X (px)"));
        AddRow(fields, CreateField(VisualWidgetProperty.AnimationY, "Položaj animacije Y (px)"));
        AddRow(fields, CreateField(VisualWidgetProperty.FrameDurationMs, "Trajanje sličice (ms)"));
        AddColor(VisualWidgetProperty.Accent, "Barva animacije");
        fileDialogRow.Margin = new Padding(0, 0, 0, 8);
        Label fileDialogCaption = MakeLabel(fileDialog.AccessibleName!, ProjectDialogStyle.Muted);
        fileDialogCaption.Margin = new Padding(0, 0, 0, 3);
        AddRow(fileDialogRow, fileDialogCaption);
        fileDialog.Items.AddRange(["Brez dialoga", "Odpri", "Shrani kot"]);
        fileDialog.SelectionChangeCommitted += (_, _) => SelectFileDialog();
        AddRow(fileDialogRow, fileDialog);
        AddRow(fields, fileDialogRow);
        AddRow(fields, CreateField(VisualWidgetProperty.Click, "Funkcija ob kliku"));
        resultTargetRow.Margin = new Padding(0, 0, 0, 8);
        Label targetCaption = MakeLabel(resultTarget.AccessibleName!, ProjectDialogStyle.Muted);
        targetCaption.Margin = new Padding(0, 0, 0, 3);
        AddRow(resultTargetRow, targetCaption);
        resultTarget.Items.AddRange(["Prikaz rezultata", "Vnosno polje"]);
        resultTarget.SelectionChangeCommitted += (_, _) => SelectResultTarget();
        AddRow(resultTargetRow, resultTarget);
        AddRow(fields, resultTargetRow);
        AddRow(fields, CreateField(VisualWidgetProperty.OpenLayout, "Odpri postavitev (.arcticui)", "Izberi postavitev aplikacije"));
        AddRow(fields, CreateField(VisualWidgetProperty.OnMinimize, "Funkcija ob pomanjšanju"));
        AddRow(fields, CreateField(VisualWidgetProperty.OnMaximize, "Funkcija ob povečanju"));
        AddRow(fields, CreateField(VisualWidgetProperty.OnRestore, "Funkcija ob obnovitvi"));
        AddRow(fields, CreateField(VisualWidgetProperty.OnClose, "Funkcija ob zapiranju"));
        AddRow(fields, CreateField(VisualWidgetProperty.OnShown, "Funkcija ob prikazu zagona"));
        AddRow(fields, CreateField(VisualWidgetProperty.OnReady, "Funkcija ob koncu zagona"));
        fields.Visible = false;

        ClientSizeChanged += (_, _) =>
        {
            int width = Math.Max(1, ClientSize.Width - LogicalToDeviceUnits(24));
            selection.MaximumSize = error.MaximumSize = new Size(width, 0);
            constraintBounds.MaximumSize = constraintParent.MaximumSize = selection.MaximumSize;
            motionHint.MaximumSize = new Size(Math.Max(1, width - LogicalToDeviceUnits(20)), 0);
            constraintNotice.MaximumSize = motionHint.MaximumSize;
        };
        blurTimer.Tick += (_, _) =>
        {
            PropertyField[] queued = pendingBlur.ToArray();
            ClearPendingBlur();
            foreach (PropertyField field in queued)
                Commit(field);
        };

        void AddColor(VisualWidgetProperty property, string caption) =>
            AddRow(fields, CreateField(property, caption, $"Izberi · {caption}"));
    }

    internal event Action<int, VisualWidgetProperty, string?>? PropertyChanged;

    internal bool HasTextFocus => clockFormat.Focused || clockDateFormat.Focused || resultTarget.Focused ||
        wallpaperLayersPanel.ContainsFocus || inputs.Any(item => item.Input.Focused);

    internal bool CommitPendingEdit()
    {
        ClearPendingBlur();
        foreach (PropertyField field in inputs)
        {
            if (Commit(field))
                continue;

            field.Input.Focus();
            return false;
        }
        return true;
    }

    internal void ShowWidget(VisualDesignNode? node, bool isBootLayout = false, string? directory = null,
        bool hasInput = false, bool hasDocumentPicker = false, bool supportsTerminal = false, int? inheritedLetterSpacing = null,
        VisualDesignNode? constraintParent = null)
    {
        bool differentWidget = widget?.Id != node?.Id || widget?.Kind != node?.Kind || widget?.Role != node?.Role ||
            bootLayout != isBootLayout;
        bootLayout = isBootLayout;
        layoutDirectory = directory;
        widget = node;
        loading = true;
        fields.SuspendLayout();
        try
        {
            if (differentWidget)
            {
                ClearPendingBlur();
                ShowError(null);
            }
            selection.Text = node?.Role switch
            {
                VisualWidgetRole.Desktop => "Namizje",
                VisualWidgetRole.Taskbar => "Opravilna vrstica",
                VisualWidgetRole.StartMenu => "Meni Start",
                VisualWidgetRole.Start => "Gumb Start",
                VisualWidgetRole.Settings => "Gumb za nastavitve",
                _ => node?.Kind switch
                {
                    VisualWidgetKind.Form => "Obrazec",
                    VisualWidgetKind.Clock => "Ura",
                    VisualWidgetKind.Calendar => "Koledar",
                    VisualWidgetKind.TabStrip => "Zavihki dokumentov",
                    VisualWidgetKind.PixelCanvas => "Platno",
                    VisualWidgetKind.InstalledApps => "Nameščene aplikacije",
                    VisualWidgetKind.FileExplorer => "Raziskovalec datotek",
                    VisualWidgetKind.TextBox when node.DocumentPath => "Pot dokumenta",
                    VisualWidgetKind.TextBox when node.Field is not null => "Poimenovano polje",
                    _ => node?.Kind.ToString() ?? "Klikni gradnik na predogledu.",
                },
            };
            fields.Visible = node is not null;
            ShowConstraints(node, constraintParent);
            motionHint.Visible = node is not null && Supports(node, VisualWidgetProperty.AnimationImage);
            clockFormatRow.Visible = node?.Kind == VisualWidgetKind.Clock;
            if (node?.Kind == VisualWidgetKind.Clock)
            {
                clockFormat.SelectedItem = node.ClockFormat;
                clockDateFormat.SelectedItem = node.ClockDateFormat ?? NoClockDate;
            }
            bool isStackPanel = node is { Kind: VisualWidgetKind.StackPanel, Role: VisualWidgetRole.None };
            panelDirectionRow.Visible = isStackPanel;
            if (isStackPanel)
                panelDirection.SelectedIndex = node!.Orientation == VisualOrientation.Horizontal ? 1 : 0;
            multiline.Visible = node is { Kind: VisualWidgetKind.TextBox, DocumentPath: false };
            multiline.Checked = node?.Multiline == true;
            canvasReadOnly.Visible = node?.Kind == VisualWidgetKind.PixelCanvas;
            canvasReadOnly.Checked = node?.CanvasReadOnly == true;
            bool isApplicationWindow = !bootLayout && node is { Id: 0, Kind: VisualWidgetKind.Window, Role: VisualWidgetRole.None };
            workspace.Visible = isApplicationWindow;
            workspace.Checked = node?.Workspace == true;
            terminal.Visible = supportsTerminal && !bootLayout && node is { Id: 0, Role: VisualWidgetRole.None, ProcessWindow: false,
                Kind: VisualWidgetKind.Window or VisualWidgetKind.Form };
            terminal.Checked = node?.Terminal == true;
            bool isDesktopWindow = node is { Id: 0, Kind: VisualWidgetKind.Window, Role: VisualWidgetRole.Desktop };
            ShowWallpaperLayerEditor(isDesktopWindow ? node : null);
            contextMenu.Visible = isDesktopWindow;
            contextMenu.Checked = node?.ContextMenu == true;
            showShortcuts.Visible = isDesktopWindow;
            showShortcuts.Checked = node?.ShowShortcuts ?? true;
            bool isApplicationButton = node is
                { Kind: VisualWidgetKind.Button, Role: VisualWidgetRole.None, IsStartMenuLauncher: false, OpenLayout: null };
            fileDialogRow.Visible = hasDocumentPicker && isApplicationButton;
            fileDialog.SelectedIndex = (int)(node?.FileDialog ?? VisualFileDialog.None);
            resultTargetRow.Visible = hasInput && isApplicationButton && node?.FileDialog == VisualFileDialog.None;
            resultTarget.SelectedIndex = node?.ResultTargetInput == true ? 1 : 0;
            if (node is null)
                return;

            foreach (PropertyField field in inputs)
            {
                field.Container.Visible = Supports(node, field.Property);
                if (field.Property == VisualWidgetProperty.Text)
                {
                    string label = node.Kind switch
                    {
                        VisualWidgetKind.Window or VisualWidgetKind.Form => "Naslov",
                        VisualWidgetKind.TextBox => "Oznaka polja",
                        _ => "Besedilo",
                    };
                    field.Label.Text = field.Input.AccessibleName = label;
                }
                else if (field.Property == VisualWidgetProperty.Accent)
                {
                    string label = node.Kind == VisualWidgetKind.Calendar ? "Barva današnjega dne" : "Barva animacije";
                    field.Label.Text = field.Input.AccessibleName = label;
                    if (field.Picker is { } accentPicker)
                        accentPicker.AccessibleName = $"Izberi · {label}";
                }
                else if (field.Property == VisualWidgetProperty.Foreground)
                {
                    string label = node.Kind == VisualWidgetKind.TextBox ? "Barva oznake" : "Barva besedila";
                    field.Label.Text = field.Input.AccessibleName = label;
                    if (field.Picker is { } foregroundPicker)
                        foregroundPicker.AccessibleName = $"Izberi · {label}";
                }

                if (field.Property == VisualWidgetProperty.LetterSpacing)
                {
                    string? inherited = inheritedLetterSpacing?.ToString(CultureInfo.InvariantCulture);
                    field.Input.PlaceholderText = inherited is null ? "Privzeto" : $"Podedovano ({inherited} px)";
                    field.Input.AccessibleDescription = inherited is null
                        ? "Prazno polje uporabi privzeti razmik. Vnesi od -3 do 8 px."
                        : $"Prazno polje podeduje razmik {inherited} px. Vnesi od -3 do 8 px.";
                }

                string value = GetValue(node, field.Property);
                bool hasDraft = field.Input.Text != field.BoundValue;
                if (differentWidget || !hasDraft || ReferenceEquals(field, committingField))
                    SetInput(field.Input, value);
                field.BoundValue = value;
                if (field.Reset is { } reset)
                    reset.Enabled = value.Length != 0;
                if (field.Picker is { } picker)
                {
                    if (IsColor(field.Property))
                        UpdateSwatch(picker, field.Input.Text);
                    else
                        picker.Enabled = layoutDirectory is not null;
                }
            }
        }
        finally
        {
            fields.ResumeLayout();
            loading = false;
        }
    }

    internal void ShowError(string? message)
    {
        error.Text = message ?? string.Empty;
        error.Visible = !string.IsNullOrEmpty(message);
    }

    private void AddClockPicker(ComboBox picker, VisualWidgetProperty property, string[] options)
    {
        var row = Rows();
        row.Margin = new Padding(0, 0, 0, 8);
        Label caption = MakeLabel(picker.AccessibleName!, ProjectDialogStyle.Muted);
        caption.Margin = new Padding(0, 0, 0, 3);
        AddRow(row, caption);
        picker.Items.AddRange(options);
        picker.SelectionChangeCommitted += (_, _) => SelectClockFormat(picker, property);
        AddRow(row, picker);
        AddRow(clockFormatRow, row);
    }

    private void SelectClockFormat(ComboBox picker, VisualWidgetProperty property)
    {
        if (loading || widget is not { Kind: VisualWidgetKind.Clock } target || picker.SelectedItem is not string selection)
            return;

        string? value = selection == NoClockDate ? null : selection;
        string? current = property == VisualWidgetProperty.ClockDateFormat ? target.ClockDateFormat : target.ClockFormat;
        if (current == value)
            return;

        if (CommitPendingEdit())
        {
            ShowError(null);
            PropertyChanged?.Invoke(target.Id, property, value);
            if (error.Text.Length == 0)
                return;
        }

        picker.SelectedItem = current ?? NoClockDate;
    }

    private void SelectPanelDirection(object? sender, EventArgs args)
    {
        if (loading || widget is not { Kind: VisualWidgetKind.StackPanel, Role: VisualWidgetRole.None } target ||
            panelDirection.SelectedIndex < 0)
            return;

        VisualOrientation direction = panelDirection.SelectedIndex == 1 ? VisualOrientation.Horizontal : VisualOrientation.Vertical;
        if (target.Orientation == direction)
            return;

        if (CommitPendingEdit())
        {
            ShowError(null);
            PropertyChanged?.Invoke(target.Id, VisualWidgetProperty.Orientation, direction.ToString());
            if (error.Text.Length == 0)
                return;
        }

        panelDirection.SelectedIndex = target.Orientation == VisualOrientation.Horizontal ? 1 : 0;
    }

    private void SelectLayoutOption(CheckBox option, VisualWidgetProperty property)
    {
        if (loading || widget is not { } target)
            return;

        bool value = option.Checked;
        bool current = property switch
        {
            VisualWidgetProperty.Multiline => target.Multiline,
            VisualWidgetProperty.CanvasReadOnly => target.CanvasReadOnly,
            VisualWidgetProperty.ContextMenu => target.ContextMenu,
            VisualWidgetProperty.ShowShortcuts => target.ShowShortcuts,
            VisualWidgetProperty.Terminal => target.Terminal,
            _ => target.Workspace,
        };
        string? text = property == VisualWidgetProperty.ShowShortcuts ? (value ? null : "false") : (value ? "true" : null);
        if (current == value || ApplySelection(target, property, text))
            return;

        loading = true;
        option.Checked = current;
        loading = false;
    }

    private void SelectResultTarget()
    {
        if (loading || widget is not { Kind: VisualWidgetKind.Button } target || resultTarget.SelectedIndex < 0)
            return;

        bool input = resultTarget.SelectedIndex == 1;
        if (input != target.ResultTargetInput && !ApplySelection(target, VisualWidgetProperty.ResultTarget, input ? "Input" : null))
            resultTarget.SelectedIndex = target.ResultTargetInput ? 1 : 0;
    }

    private void SelectFileDialog()
    {
        if (loading || widget is not { Kind: VisualWidgetKind.Button } target || fileDialog.SelectedIndex < 0)
            return;

        var dialog = (VisualFileDialog)fileDialog.SelectedIndex;
        if (dialog != target.FileDialog && !ApplySelection(target, VisualWidgetProperty.FileDialog,
                dialog == VisualFileDialog.None ? null : dialog.ToString()))
            fileDialog.SelectedIndex = (int)target.FileDialog;
    }

    private bool ApplySelection(VisualDesignNode target, VisualWidgetProperty property, string? value)
    {
        if (!CommitPendingEdit())
            return false;

        ShowError(null);
        PropertyChanged?.Invoke(target.Id, property, value);
        return error.Text.Length == 0;
    }

    private static CheckBox MakeOption(string caption) => new()
    {
        Text = caption,
        AccessibleName = caption,
        AutoSize = true,
        Dock = DockStyle.Top,
        ForeColor = ProjectDialogStyle.Text,
        Margin = new Padding(0, 0, 0, 8),
    };

    private static ComboBox MakePicker(string caption) => new()
    {
        AccessibleName = caption,
        Dock = DockStyle.Top,
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = ProjectDialogStyle.Canvas,
        ForeColor = ProjectDialogStyle.Text,
        Margin = Padding.Empty,
    };

    private Control CreateField(VisualWidgetProperty property, string caption, string? pickerCaption = null)
    {
        var container = Rows();
        container.Margin = new Padding(0, 0, 0, 8);
        Label label = MakeLabel(caption, ProjectDialogStyle.Muted);
        label.Margin = new Padding(0, 0, 0, 3);
        var input = new PropertyInput
        {
            AccessibleName = caption,
            Dock = DockStyle.Top,
            Width = 48,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = ProjectDialogStyle.Canvas,
            ForeColor = ProjectDialogStyle.Text,
            PlaceholderText = FieldPlaceholder(property),
            Margin = Padding.Empty,
        };

        AddRow(container, label);
        Button? picker = null;
        Button? reset = null;
        if (pickerCaption is not null)
        {
            bool isDesktopWallpaper = property == VisualWidgetProperty.BackgroundImage;
            bool isColor = IsColor(property);
            var pickerRow = Rows();
            pickerRow.ColumnCount = isDesktopWallpaper ? 3 : 2;
            pickerRow.ColumnStyles.Clear();
            pickerRow.ColumnStyles.Add(new(SizeType.Percent, 100));
            pickerRow.ColumnStyles.Add(new(SizeType.Absolute, 31));
            pickerRow.RowStyles.Add(new(SizeType.AutoSize));
            picker = ProjectDialogStyle.Button("", width: 27, icon: isColor ? IdeIcon.ColorPicker : IdeIcon.OpenFile);
            picker.AccessibleName = pickerCaption;
            picker.AccessibleDescription = isDesktopWallpaper ? "Izbere sliko v projektu ali uvozi lokalno sliko." :
                isColor ? "Odpre izbirnik barv." : "Odpre izbirnik v projektu.";
            propertyHints.SetToolTip(picker, pickerCaption);
            picker.Margin = new Padding(4, 0, 0, 0);
            picker.Height = input.PreferredHeight;
            pickerRow.Controls.Add(input, 0, 0);
            pickerRow.Controls.Add(picker, 1, 0);
            if (isDesktopWallpaper)
            {
                pickerRow.ColumnStyles.Add(new(SizeType.Absolute, 31));
                reset = ProjectDialogStyle.Button("", width: 27, icon: IdeIcon.Close);
                reset.AccessibleName = "Odstrani sliko ozadja";
                reset.AccessibleDescription = "Namizje znova uporabi nastavljeno barvo ozadja.";
                propertyHints.SetToolTip(reset, reset.AccessibleName);
                reset.Margin = new Padding(4, 0, 0, 0);
                reset.Height = input.PreferredHeight;
                pickerRow.Controls.Add(reset, 2, 0);
            }
            AddRow(container, pickerRow);
        }
        else
        {
            AddRow(container, input);
        }

        var field = new PropertyField(property, container, label, input, picker, reset);
        inputs.Add(field);
        input.LostFocus += (_, _) =>
        {
            if (loading || input.Text == field.BoundValue)
                return;
            if (!pendingBlur.Contains(field))
                pendingBlur.Add(field);
            // Let the mouse action that changed focus finish before a property refresh rebuilds the preview.
            blurTimer.Stop();
            blurTimer.Start();
        };
        input.KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Enter)
            {
                args.SuppressKeyPress = true;
                Commit(field);
            }
            else if (args.KeyCode == Keys.Escape)
            {
                args.SuppressKeyPress = true;
                SetInput(input, field.BoundValue);
                ShowError(null);
            }
        };
        if (picker is not null)
        {
            if (IsColor(property))
            {
                picker.Click += (_, _) => ChooseColor(field);
                input.TextChanged += (_, _) => UpdateSwatch(picker, input.Text);
            }
            else if (property == VisualWidgetProperty.OpenLayout)
                picker.Click += (_, _) => ChooseApplicationLayout(field);
            else if (property == VisualWidgetProperty.BackgroundImage)
                picker.Click += (_, _) => ChooseDesktopWallpaper(field);
            else
                picker.Click += (_, _) => ChooseMedia(field);
        }
        if (reset is not null)
            reset.Click += (_, _) =>
            {
                field.Input.Text = string.Empty;
                Commit(field);
            };
        return container;
    }

    private static string FieldPlaceholder(VisualWidgetProperty property) => property switch
    {
        VisualWidgetProperty.TabLabels => "Beležka|Osnutek|Tretji",
        VisualWidgetProperty.Image => "assets/boot.png",
        VisualWidgetProperty.BackgroundImage => "ozadje-namizja.png",
        VisualWidgetProperty.ButtonImage => "assets/ikona.png",
        VisualWidgetProperty.Animation => "assets/frames",
        VisualWidgetProperty.AnimationImage => "assets/sprite.png",
        VisualWidgetProperty.AnimationX or VisualWidgetProperty.AnimationY => "Sredina",
        VisualWidgetProperty.FrameDurationMs => "Privzeto 100",
        VisualWidgetProperty.Width or VisualWidgetProperty.Height or VisualWidgetProperty.FontSize => "Privzeto",
        VisualWidgetProperty.CornerRadius => "0–128",
        _ when IsColor(property) => "#RRGGBB",
        _ when IsEvent(property) => "Ime funkcije",
        _ => string.Empty,
    };

    private bool Commit(PropertyField field)
    {
        if (loading || committingField is not null || widget is not { } target || !Supports(target, field.Property) ||
            field.Input.Text == field.BoundValue)
            return true;

        if (!TryReadValue(field.Property, target.Kind, field.Input.Text, out string? value, out string? message))
        {
            ShowError(message);
            return false;
        }
        if (field.Property == VisualWidgetProperty.BackgroundImage && value is not null &&
            layoutDirectory is { } directory && !VisualMarkup.TryResolveWallpaperImagePath(directory, value, out _))
        {
            ShowError("Slike PNG ali SVG ni bilo mogoče najti v mapi postavitve ali njeni podmapi.");
            return false;
        }

        ShowError(null);
        if (string.Equals(value ?? string.Empty, field.BoundValue, StringComparison.Ordinal))
        {
            SetInput(field.Input, field.BoundValue);
            return true;
        }

        committingField = field;
        try
        {
            PropertyChanged?.Invoke(target.Id, field.Property, value);
        }
        finally
        {
            committingField = null;
        }
        if (error.Text.Length > 0 && target.MotionPath.Count > 0 && value is null &&
            field.Property is (VisualWidgetProperty.Animation or VisualWidgetProperty.AnimationImage))
        {
            // Restore the required source so the invalid empty field does not block the XML tab.
            SetInput(field.Input, field.BoundValue);
            return true;
        }
        return error.Text.Length == 0;
    }

    private void ClearPendingBlur()
    {
        blurTimer.Stop();
        pendingBlur.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            blurTimer.Dispose();
            propertyHints.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ChooseColor(PropertyField field)
    {
        using var picker = new ColorDialog { FullOpen = true };
        if (TryReadColor(field.Input.Text.Trim(), out Color existing))
            picker.Color = existing;
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;

        Color color = picker.Color;
        field.Input.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        Commit(field);
    }

    private void ChooseMedia(PropertyField field)
    {
        if (layoutDirectory is not { } directory)
            return;

        bool buttonImage = field.Property == VisualWidgetProperty.ButtonImage;
        bool image = buttonImage || field.Property is VisualWidgetProperty.Image or VisualWidgetProperty.AnimationImage;
        string? selected;
        if (image)
        {
            using var picker = new OpenFileDialog
            {
                Title = field.Property switch
                {
                    VisualWidgetProperty.ButtonImage => "Izberi sliko gumba",
                    VisualWidgetProperty.Image => "Izberi sliko ozadja",
                    _ => "Izberi sliko animacije",
                },
                Filter = "Slike PNG (*.png)|*.png",
                InitialDirectory = directory,
                RestoreDirectory = true,
            };
            selected = picker.ShowDialog(this) == DialogResult.OK ? picker.FileName : null;
        }
        else
        {
            using var picker = new FolderBrowserDialog
            {
                Description = "Izberi mapo s sličicami PNG v projektu",
                UseDescriptionForTitle = true,
                SelectedPath = directory,
                ShowNewFolderButton = false,
            };
            selected = picker.ShowDialog(this) == DialogResult.OK ? picker.SelectedPath : null;
        }

        if (selected is null)
            return;
        string relative = Path.GetRelativePath(directory, selected).Replace('\\', '/');
        if (buttonImage && !VisualMarkup.TryResolveButtonImagePath(directory, relative, out _))
        {
            ShowError("Izberi sliko PNG v mapi postavitve ali njeni podmapi.");
            return;
        }
        if (!buttonImage && !VisualMarkup.IsBootMediaPath(relative, image))
        {
            ShowError(image ? "Izberi sliko PNG znotraj mape projekta." : "Izberi podmapo projekta.");
            return;
        }
        field.Input.Text = relative;
        Commit(field);
    }

    private void ChooseDesktopWallpaper(PropertyField field)
    {
        if (layoutDirectory is not { } directory)
            return;

        using var picker = new OpenFileDialog
        {
            Title = "Izberi sliko ozadja namizja",
            Filter = WallpaperFileFilter,
            InitialDirectory = directory,
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            (string relative, string? importedPath) = DesktopWallpaper.Select(directory, picker.FileName);
            field.Input.Text = relative;
            if (!Commit(field))
            {
                if (importedPath is not null)
                    DesktopWallpaper.RemoveUnappliedImport(importedPath);
                SetInput(field.Input, field.BoundValue);
            }
        }
        catch (Exception exception) when (DesktopWallpaper.IsImageError(exception))
        {
            ShowError($"Slike ozadja ni bilo mogoče uporabiti. {exception.Message}");
        }
    }

    private void ChooseApplicationLayout(PropertyField field)
    {
        if (layoutDirectory is not { } directory)
            return;

        using var picker = new OpenFileDialog
        {
            Title = "Izberi postavitev aplikacije",
            Filter = "Postavitve ArcticC (*.arcticui)|*.arcticui",
            InitialDirectory = directory,
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;

        string relative = Path.GetRelativePath(directory, picker.FileName).Replace('\\', '/');
        if (!VisualMarkup.TryResolveApplicationLayoutPath(directory, relative, out _))
        {
            ShowError("Izberi običajno datoteko .arcticui v mapi trenutne postavitve ali njeni podmapi.");
            return;
        }

        field.Input.Text = relative;
        Commit(field);
    }

    private bool Supports(VisualDesignNode node, VisualWidgetProperty property) => property switch
    {
        _ when node.Kind == VisualWidgetKind.Guideline => property is VisualWidgetProperty.LayoutId or
            VisualWidgetProperty.GuideOrientation or VisualWidgetProperty.GuidePosition,
        _ when node.Kind == VisualWidgetKind.Barrier => property is VisualWidgetProperty.LayoutId or
            VisualWidgetProperty.BarrierEdge or VisualWidgetProperty.BarrierReferences or VisualWidgetProperty.BarrierMargin,
        _ when node.Kind == VisualWidgetKind.Chain => property is VisualWidgetProperty.ChainStyle or
            VisualWidgetProperty.ChainReferences or VisualWidgetProperty.ChainGap or VisualWidgetProperty.ChainBias,
        _ when VisualDesignerLayout.ConstraintPropertyAttribute(property) is not null => node.Constraints is not null,
        VisualWidgetProperty.Width or VisualWidgetProperty.Height when node.Constraints is not null => false,
        _ when node.Kind == VisualWidgetKind.PixelCanvas => property is VisualWidgetProperty.Width or VisualWidgetProperty.Height,
        _ when node.Kind is VisualWidgetKind.InstalledApps or VisualWidgetKind.FileExplorer => property is VisualWidgetProperty.Width or VisualWidgetProperty.Height
            or VisualWidgetProperty.Foreground or VisualWidgetProperty.Background or VisualWidgetProperty.LetterSpacing,
        VisualWidgetProperty.Text => node.Kind is not (VisualWidgetKind.StackPanel or VisualWidgetKind.ConstraintLayout or
            VisualWidgetKind.Clock or VisualWidgetKind.Calendar or VisualWidgetKind.TabStrip),
        VisualWidgetProperty.Placeholder => node.Kind == VisualWidgetKind.TextBox,
        VisualWidgetProperty.Field => node.Field is not null,
        VisualWidgetProperty.TabLabels or VisualWidgetProperty.SaveDocument => node.Kind == VisualWidgetKind.TabStrip,
        VisualWidgetProperty.CornerRadius => VisualMarkup.SupportsCornerRadius(node.Kind),
        VisualWidgetProperty.InputForeground => node.Kind == VisualWidgetKind.TextBox,
        VisualWidgetProperty.Width => node.Role is not (VisualWidgetRole.Desktop or VisualWidgetRole.Taskbar),
        VisualWidgetProperty.Height => node.Role != VisualWidgetRole.Desktop,
        VisualWidgetProperty.Click => node.Kind == VisualWidgetKind.Button && node.FileDialog != VisualFileDialog.SaveAs &&
            (node.OpenLayout is null || node.IsStartMenuLauncher),
        VisualWidgetProperty.ButtonImage => node.Kind == VisualWidgetKind.Button,
        VisualWidgetProperty.BackgroundImage or VisualWidgetProperty.WallpaperCanvasWidth or VisualWidgetProperty.WallpaperCanvasHeight or
            VisualWidgetProperty.WallpaperFit => node is { Id: 0, Kind: VisualWidgetKind.Window, Role: VisualWidgetRole.Desktop },
        VisualWidgetProperty.OpenLayout => node.CanOpenLayout && node.FileDialog == VisualFileDialog.None,
        VisualWidgetProperty.TitleBarBackground or VisualWidgetProperty.TitleBarForeground or
            VisualWidgetProperty.ControlBackground or VisualWidgetProperty.ControlForeground or VisualWidgetProperty.CloseBackground or
            VisualWidgetProperty.OnMinimize or VisualWidgetProperty.OnMaximize or VisualWidgetProperty.OnRestore or
            VisualWidgetProperty.OnClose => node.Kind == VisualWidgetKind.Form,
        VisualWidgetProperty.Accent => node.Kind == VisualWidgetKind.Calendar || bootLayout && node.Id == 0 && node.Kind == VisualWidgetKind.Window,
        VisualWidgetProperty.OnShown or VisualWidgetProperty.OnReady or
            VisualWidgetProperty.Image or VisualWidgetProperty.Animation or VisualWidgetProperty.AnimationImage =>
            bootLayout && node.Id == 0 && node.Kind == VisualWidgetKind.Window,
        VisualWidgetProperty.AnimationX or VisualWidgetProperty.AnimationY =>
            bootLayout && node.Id == 0 && node.Kind == VisualWidgetKind.Window && node.MotionPath.Count == 0 &&
            (node.Animation is not null || node.AnimationImage is not null),
        VisualWidgetProperty.FrameDurationMs =>
            bootLayout && node.Id == 0 && node.Kind == VisualWidgetKind.Window && node.Animation is not null,
        _ => true,
    };

    private static string GetValue(VisualDesignNode node, VisualWidgetProperty property) => (property switch
    {
        VisualWidgetProperty.Text => node.Text,
        VisualWidgetProperty.Placeholder => node.Placeholder,
        VisualWidgetProperty.Field => node.Field,
        VisualWidgetProperty.TabLabels => string.Join('|', node.TabLabels),
        VisualWidgetProperty.SaveDocument => node.SaveDocument,
        VisualWidgetProperty.Width => node.Width?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.Height => node.Height?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.FontSize => node.FontSize?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.LetterSpacing => node.LetterSpacing?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.CornerRadius => node.CornerRadius?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.Foreground => node.Foreground,
        VisualWidgetProperty.InputForeground => node.InputForeground,
        VisualWidgetProperty.Background => node.Background,
        VisualWidgetProperty.BackgroundImage => node.BackgroundImage,
        VisualWidgetProperty.WallpaperCanvasWidth => node.WallpaperCanvasWidth.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.WallpaperCanvasHeight => node.WallpaperCanvasHeight.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.TitleBarBackground => node.TitleBarBackground,
        VisualWidgetProperty.TitleBarForeground => node.TitleBarForeground,
        VisualWidgetProperty.ControlBackground => node.ControlBackground,
        VisualWidgetProperty.ControlForeground => node.ControlForeground,
        VisualWidgetProperty.CloseBackground => node.CloseBackground,
        VisualWidgetProperty.Accent => node.Accent,
        VisualWidgetProperty.Image => node.Image,
        VisualWidgetProperty.ButtonImage => node.ButtonImage,
        VisualWidgetProperty.Animation => node.Animation,
        VisualWidgetProperty.AnimationImage => node.AnimationImage,
        VisualWidgetProperty.AnimationX => node.AnimationX?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.AnimationY => node.AnimationY?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.FrameDurationMs => node.FrameDurationMs?.ToString(CultureInfo.InvariantCulture),
        VisualWidgetProperty.Click => node.Handler,
        VisualWidgetProperty.OpenLayout => node.OpenLayout,
        VisualWidgetProperty.OnMinimize => node.OnMinimize,
        VisualWidgetProperty.OnMaximize => node.OnMaximize,
        VisualWidgetProperty.OnRestore => node.OnRestore,
        VisualWidgetProperty.OnClose => node.OnClose,
        VisualWidgetProperty.OnShown => node.OnShown,
        VisualWidgetProperty.OnReady => node.OnReady,
        _ when VisualDesignerLayout.ConstraintPropertyAttribute(property) is not null => ReadConstraintValue(node, property),
        _ => null,
    }) ?? string.Empty;

    private static bool TryReadValue(VisualWidgetProperty property, VisualWidgetKind kind, string input,
        out string? value, out string? message)
    {
        value = input;
        message = null;
        if (VisualDesignerLayout.ConstraintPropertyAttribute(property) is not null)
        {
            value = input.Trim();
            if (value.Length == 0)
                value = null;
            try { if (value is not null) XmlConvert.VerifyXmlChars(value); }
            catch (XmlException) { message = "Vrednost vsebuje znak, ki ga XML ne podpira."; }
            return message is null;
        }
        if (property == VisualWidgetProperty.TabLabels)
        {
            if (!VisualMarkup.TryParseTabLabels(input, out string[] labels))
            {
                message = "Vnesi 2 do 6 različnih imen, ločenih z |.";
                return false;
            }
            value = string.Join('|', labels);
            try { XmlConvert.VerifyXmlChars(value); }
            catch (XmlException) { message = "Ime vsebuje znak, ki ga XML ne podpira."; }
            return message is null;
        }
        if (property is VisualWidgetProperty.Text or VisualWidgetProperty.Placeholder)
        {
            if (property == VisualWidgetProperty.Text && kind == VisualWidgetKind.Button && string.IsNullOrWhiteSpace(input))
                message = "Vnesi besedilo gumba.";
            else
            {
                try { XmlConvert.VerifyXmlChars(input); }
                catch (XmlException) { message = "Besedilo vsebuje znak, ki ga XML ne podpira."; }
            }
            if (property == VisualWidgetProperty.Placeholder && input.Length == 0)
                value = null;
            return message is null;
        }

        string normalized = input.Trim();
        if (property == VisualWidgetProperty.Field)
        {
            if (!VisualMarkup.IsIdentifier(normalized) || normalized == "input")
            {
                message = "Vnesi veljavno ime polja. Ime input pripada glavnemu vnosu.";
                return false;
            }
            value = normalized;
            return true;
        }
        if (normalized.Length == 0)
        {
            value = null;
            return true;
        }
        if (IsColor(property))
        {
            if (!TryReadColor(normalized, out _))
            {
                message = "Vnesi barvo v obliki #RRGGBB.";
                return false;
            }
            value = normalized.ToUpperInvariant();
            return true;
        }
        if (IsEvent(property))
        {
            if (!VisualMarkup.IsIdentifier(normalized))
            {
                message = "Vnesi veljavno ime funkcije ArcticC.";
                return false;
            }
            value = normalized;
            return true;
        }

        if (property is VisualWidgetProperty.ButtonImage or VisualWidgetProperty.BackgroundImage)
        {
            bool wallpaper = property == VisualWidgetProperty.BackgroundImage;
            value = wallpaper ? normalized.Replace('\\', '/') : normalized;
            if (wallpaper ? VisualMarkup.IsWallpaperImagePath(normalized) : VisualMarkup.IsButtonImagePath(normalized))
                return true;
            message = wallpaper ? "Vnesi relativno pot do slike PNG ali SVG v mapi postavitve ali njeni podmapi." :
                "Vnesi relativno pot do slike PNG v mapi postavitve ali njeni podmapi.";
            return false;
        }
        if (property is VisualWidgetProperty.Image or VisualWidgetProperty.Animation or VisualWidgetProperty.AnimationImage)
        {
            bool image = property is VisualWidgetProperty.Image or VisualWidgetProperty.AnimationImage;
            if (!VisualMarkup.IsBootMediaPath(normalized, image))
            {
                message = image ? "Vnesi relativno pot do slike PNG v projektu." : "Vnesi relativno pot do podmape projekta.";
                return false;
            }
            value = normalized;
            return true;
        }

        (int min, int max) = property switch
        {
            VisualWidgetProperty.FontSize => (VisualMarkup.MinFontSize, VisualMarkup.MaxFontSize),
            VisualWidgetProperty.LetterSpacing => (VisualMarkup.MinLetterSpacing, VisualMarkup.MaxLetterSpacing),
            VisualWidgetProperty.CornerRadius => (0, VisualMarkup.MaxCornerRadius),
            VisualWidgetProperty.AnimationX => (0, VisualMarkup.MaxBootAnimationX),
            VisualWidgetProperty.AnimationY => (0, VisualMarkup.MaxBootAnimationY),
            VisualWidgetProperty.FrameDurationMs => (VisualMarkup.MinBootFrameMs, VisualMarkup.MaxBootFrameMs),
            VisualWidgetProperty.WallpaperCanvasWidth or VisualWidgetProperty.WallpaperCanvasHeight =>
                (1, VisualMarkup.MaxWallpaperCanvasDimension),
            _ => (1, VisualMarkup.MaxWidgetSize),
        };
        NumberStyles styles = min < 0 ? NumberStyles.AllowLeadingSign : NumberStyles.None;
        if (!int.TryParse(normalized, styles, CultureInfo.InvariantCulture, out int number) || number < min || number > max)
        {
            message = $"Vnesi celo število od {min} do {max}.";
            return false;
        }
        value = number.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    private static bool IsColor(VisualWidgetProperty property) => property is
        VisualWidgetProperty.Foreground or VisualWidgetProperty.InputForeground or VisualWidgetProperty.Background or VisualWidgetProperty.Accent or
        VisualWidgetProperty.TitleBarBackground or VisualWidgetProperty.TitleBarForeground or VisualWidgetProperty.ControlBackground or
        VisualWidgetProperty.ControlForeground or VisualWidgetProperty.CloseBackground;

    private static bool IsEvent(VisualWidgetProperty property) => property is
        VisualWidgetProperty.Click or VisualWidgetProperty.SaveDocument or VisualWidgetProperty.OnMinimize or VisualWidgetProperty.OnMaximize or
        VisualWidgetProperty.OnRestore or VisualWidgetProperty.OnClose or VisualWidgetProperty.OnShown or VisualWidgetProperty.OnReady;

    private static bool TryReadColor(string value, out Color color)
    {
        color = default;
        if (value.Length != 7 || value[0] != '#' ||
            !int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
            return false;
        color = Color.FromArgb(rgb >> 16, (rgb >> 8) & 255, rgb & 255);
        return true;
    }

    private static void UpdateSwatch(Button button, string value)
    {
        if (TryReadColor(value.Trim(), out Color color))
        {
            button.BackColor = color;
            int brightness = color.R * 299 + color.G * 587 + color.B * 114;
            button.ForeColor = brightness >= 145_000 ? Color.Black : Color.White;
        }
        else
        {
            button.BackColor = ProjectDialogStyle.Selection;
            button.ForeColor = ProjectDialogStyle.Text;
        }
    }

    private static void SetInput(TextBox input, string value)
    {
        if (input.Text == value)
            return;
        int caret = input.SelectionStart;
        int length = input.SelectionLength;
        input.Text = value;
        int start = Math.Min(caret, value.Length);
        input.Select(start, Math.Min(length, value.Length - start));
    }

    private static TableLayoutPanel Rows()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Margin = Padding.Empty,
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        return layout;
    }

    private static void AddRow(TableLayoutPanel layout, Control control)
    {
        int index = layout.RowCount++;
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(control, 0, index);
    }

    private static Label MakeLabel(string text, Color color) => new()
    {
        Text = text,
        ForeColor = color,
        UseMnemonic = false,
        Dock = DockStyle.Top,
        AutoSize = true,
        Margin = Padding.Empty,
    };

    private sealed record PropertyField(VisualWidgetProperty Property, Control Container, Label Label, TextBox Input,
        Button? Picker, Button? Reset)
    {
        internal string BoundValue { get; set; } = string.Empty;
    }

    private sealed class PropertyInput : TextBox
    {
        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Escape || base.IsInputKey(keyData);
    }
}
