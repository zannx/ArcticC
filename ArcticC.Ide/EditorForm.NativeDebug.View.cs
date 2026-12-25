using System.Globalization;
using System.Text;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private enum DebugView { Variables, Memory, Registers, Stack, Disassembly }
    private bool sourceDebugView;

    private readonly IdeIconButton debugButton = MakeCommandButton(IdeIcon.Debug);
    private readonly IdeIconButton debugStepButton = MakeCommandButton(IdeIcon.Step);
    private readonly IdeIconButton debugCloseButton = MakeCommandButton(IdeIcon.Close);
    private readonly IdeIconButton readMemoryButton = MakeCommandButton(IdeIcon.Search);
    private readonly IdeIconButton variableMemoryButton = MakeCommandButton(IdeIcon.Memory);
    private readonly ColumnStyle debugColumn = new(SizeType.Absolute, 0);
    private readonly Label debugStatus = MakeLabel(string.Empty);
    private readonly ComboBox debugViews = new()
    {
        Dock = DockStyle.Fill,
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = PanelColor,
        ForeColor = TextColor,
        AccessibleName = "Prikaz razhroščevanja",
    };
    private readonly ListView debugVariables = new()
    {
        Dock = DockStyle.Fill,
        FullRowSelect = true,
        View = View.Details,
        MultiSelect = false,
        BackColor = Color.FromArgb(14, 21, 32),
        ForeColor = TextColor,
        BorderStyle = BorderStyle.None,
        AccessibleName = "Spremenljivke",
    };
    private readonly TextBox memoryAddress = new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.FromArgb(14, 21, 32),
        ForeColor = TextColor,
        BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "Naslov 0x…",
        AccessibleName = "Šestnajstiški naslov",
    };
    private readonly TextBox debugDetails = MakeDebugTextBox("Podrobnosti izvajanja");
    private readonly TextBox debugMemory = MakeDebugTextBox("Bajti pomnilnika");
    private Control debugPane = null!;
    private TableLayoutPanel editorWorkspace = null!;
    private Control variablesPane = null!;
    private Control memoryPane = null!;

    private Control CreateEditorWorkspace()
    {
        editorWorkspace = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            ColumnCount = 2,
            RowCount = 1,
        };
        editorWorkspace.ColumnStyles.Add(new(SizeType.Percent, 100));
        editorWorkspace.ColumnStyles.Add(debugColumn);
        editorWorkspace.RowStyles.Add(new(SizeType.Percent, 100));
        editorWorkspace.Controls.Add(CreateEditorPane(), 0, 0);
        debugPane = CreateDebugInspector();
        editorWorkspace.Controls.Add(debugPane, 1, 0);
        debugPane.Hide();
        editorWorkspace.ClientSizeChanged += (_, _) =>
        {
            if (debugPane.Visible)
                ResizeDebugView();
        };
        return editorWorkspace;
    }

    private Control CreateDebugInspector()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = PanelColor,
            Padding = new(8),
            ColumnCount = 1,
            RowCount = 4,
        };
        panel.RowStyles.Add(new(SizeType.Absolute, 38));
        panel.RowStyles.Add(new(SizeType.Absolute, 30));
        panel.RowStyles.Add(new(SizeType.Absolute, 32));
        panel.RowStyles.Add(new(SizeType.Percent, 100));

        var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var title = MakeLabel("Razhroščevanje", TextColor);
        title.Font = new Font(Font, FontStyle.Bold);
        debugCloseButton.Dock = DockStyle.Right;
        debugCloseButton.Width = 32;
        debugCloseButton.Click += (_, _) => HideDebugView();
        debugStepButton.Dock = DockStyle.Right;
        debugStepButton.Click += (_, _) => debugCommand?.TrySetResult(new(DebugAction.Step));
        header.Controls.Add(title);
        header.Controls.Add(WrapCommandButton(debugStepButton, "Naslednji stavek", "Izvedi naslednji stavek (F10)"));
        header.Controls.Add(WrapCommandButton(debugCloseButton, "Skrij razhroščevalnik", "Skrij razhroščevalnik"));
        panel.Controls.Add(header, 0, 0);
        debugStatus.AccessibleName = "Stanje razhroščevanja";
        panel.Controls.Add(debugStatus, 0, 1);
        panel.Controls.Add(debugViews, 0, 2);

        var views = new Panel { Dock = DockStyle.Fill };
        variablesPane = CreateVariableView();
        memoryPane = CreateMemoryView();
        views.Controls.Add(variablesPane);
        views.Controls.Add(memoryPane);
        views.Controls.Add(debugDetails);
        panel.Controls.Add(views, 0, 3);

        debugViews.SelectedIndexChanged += (_, _) => ShowSelectedDebugView();
        ResetDebugView();
        return panel;
    }

    private Control CreateVariableView()
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        debugVariables.Columns.Add("Ime", 79);
        debugVariables.Columns.Add("Vrednost", 118);
        debugVariables.Columns.Add("Naslov", 132);
        debugVariables.SelectedIndexChanged += (_, _) => UpdateDebugControls();
        debugVariables.DoubleClick += (_, _) => OpenVariableMemory();
        variableMemoryButton.Dock = DockStyle.Bottom;
        variableMemoryButton.Height = 30;
        variableMemoryButton.Click += (_, _) => OpenVariableMemory();
        panel.Controls.Add(debugVariables);
        panel.Controls.Add(WrapCommandButton(variableMemoryButton, "Poglej pomnilnik", "Poglej pomnilnik izbrane spremenljivke"));
        return panel;
    }

    private Control CreateMemoryView()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
        };
        panel.ColumnStyles.Add(new(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new(SizeType.Absolute, 45));
        panel.RowStyles.Add(new(SizeType.Absolute, 34));
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        readMemoryButton.Dock = DockStyle.Fill;
        readMemoryButton.Click += (_, _) => RequestMemoryRead();
        memoryAddress.KeyDown += (_, args) =>
        {
            if (args.KeyCode != Keys.Enter)
                return;
            args.SuppressKeyPress = true;
            RequestMemoryRead();
        };
        panel.Controls.Add(memoryAddress, 0, 0);
        panel.Controls.Add(WrapCommandButton(readMemoryButton, "Preberi pomnilnik", "Preberi pomnilnik na vpisanem naslovu (Enter)"), 1, 0);
        panel.Controls.Add(debugMemory, 0, 1);
        panel.SetColumnSpan(debugMemory, 2);
        return panel;
    }

    private static TextBox MakeDebugTextBox(string accessibleName) => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        WordWrap = false,
        ReadOnly = true,
        BackColor = Color.FromArgb(14, 21, 32),
        ForeColor = TextColor,
        BorderStyle = BorderStyle.None,
        Font = new Font("Consolas", 10),
        ScrollBars = ScrollBars.Both,
        AccessibleName = accessibleName,
    };

    private void UpdateDebugControls()
    {
        bool paused = IsDebugPaused;
        bool debugging = IsDebugging;
        debugButton.Icon = debugging ? IdeIcon.Continue : IdeIcon.Debug;
        if (debugging)
            SetCommandHint(debugButton, "Nadaljuj izvajanje", "Nadaljuj izvajanje (F6)");
        else
            SetCommandHint(debugButton, "Razhrošči program", runProfiles.Active?.Target switch
            {
                ProjectRunTarget.NativeDebug => "Razhrošči z GDB (F6)",
                ProjectRunTarget.KernelDebug => "Razhrošči jedro z GDB (F6)",
                _ => "Razhrošči izvorno kodo (F6)"
            });
        debugButton.Enabled = debugging ? paused : CanStartProgram && CanRunProject &&
            (!workspaceIsFreestanding || runProfiles.Active?.Target == ProjectRunTarget.KernelDebug);
        debugStepButton.Enabled = paused;
        debugCloseButton.Enabled = !debugging;
        debugViews.Enabled = paused;
        readMemoryButton.Enabled = paused && !sourceDebugView;
        variableMemoryButton.Enabled = paused && !sourceDebugView && debugVariables.SelectedItems.Count > 0;
        editor.ReadOnly = debugging;
        newButton.Enabled = openButton.Enabled = saveButton.Enabled = !IsDocumentLocked;
    }

    private void ShowDebugView()
    {
        ResizeDebugView();
        debugPane.Show();
    }

    private void ResizeDebugView()
    {
        debugColumn.Width = Math.Min(LogicalToDeviceUnits(364), Math.Max(LogicalToDeviceUnits(180),
            editorWorkspace.ClientSize.Width - LogicalToDeviceUnits(230)));
    }

    private void HideDebugView()
    {
        debugPane.Hide();
        debugColumn.Width = 0;
    }

    private void ResetDebugView(bool sourceDebug = false)
    {
        sourceDebugView = sourceDebug;
        debugViews.Items.Clear();
        debugViews.Items.AddRange(sourceDebug ? ["Spremenljivke", "Sklad klicev"] :
            ["Spremenljivke", "Pomnilnik", "Registri", "Sklad klicev", "Strojna navodila"]);
        debugVariables.Columns[2].Text = sourceDebug ? "Tip" : "Naslov";
        variableMemoryButton.Parent!.Visible = !sourceDebug;
        debugVariables.Items.Clear();
        debugDetails.Clear();
        debugMemory.Clear();
        memoryAddress.Clear();
        debugViews.SelectedIndex = (int)DebugView.Variables;
    }

    private void SetDebugStatus(string text)
    {
        debugStatus.Text = text;
        status.Text = text;
    }

    private void ShowSelectedDebugView()
    {
        if (sourceDebugView)
        {
            variablesPane.Visible = debugViews.SelectedIndex == 0;
            debugDetails.Visible = debugViews.SelectedIndex == 1;
            memoryPane.Visible = false;
            return;
        }
        DebugView view = (DebugView)debugViews.SelectedIndex;
        variablesPane.Visible = view == DebugView.Variables;
        memoryPane.Visible = view == DebugView.Memory;
        debugDetails.Visible = view is DebugView.Registers or DebugView.Stack or DebugView.Disassembly;
        if (debugDetails.Visible)
        {
            debugDetails.Clear();
            debugCommand?.TrySetResult(new(DebugAction.Details, View: view));
        }
    }

    private void DisplayDebugVariables(IReadOnlyList<NativeDebugVariable> variables)
    {
        debugVariables.BeginUpdate();
        try
        {
            foreach (NativeDebugVariable variable in variables)
            {
                var item = new ListViewItem([variable.Name, variable.Value, $"0x{variable.Address:X}"])
                {
                    Tag = variable.Address,
                };
                debugVariables.Items.Add(item);
            }
        }
        finally
        {
            debugVariables.EndUpdate();
        }
    }

    private void OpenVariableMemory()
    {
        if (!IsDebugPaused || debugVariables.SelectedItems.Count == 0 ||
            debugVariables.SelectedItems[0].Tag is not ulong address)
            return;

        memoryAddress.Text = $"0x{address:X}";
        debugViews.SelectedIndex = (int)DebugView.Memory;
        RequestMemoryRead();
    }

    private void RequestMemoryRead()
    {
        if (!IsDebugPaused)
            return;

        ReadOnlySpan<char> input = memoryAddress.Text.AsSpan().Trim();
        if (input.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            input = input[2..];
        if (!ulong.TryParse(input, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong address) ||
            address > ulong.MaxValue - 63)
        {
            debugMemory.Text = "Vnesi veljaven šestnajstiški naslov, na primer 0x1234.";
            return;
        }
        debugCommand?.TrySetResult(new(DebugAction.Memory, Address: address));
    }

    private void DisplayDebugMemory(ulong address, byte[] bytes)
    {
        var dump = new StringBuilder();
        const int rowSize = 4;
        for (int offset = 0; offset < bytes.Length; offset += rowSize)
        {
            dump.Append($"{address + (ulong)offset:X16}  ");
            ReadOnlySpan<byte> row = bytes.AsSpan(offset, Math.Min(rowSize, bytes.Length - offset));
            foreach (byte value in row)
                dump.Append($"{value:X2} ");
            dump.Append(' ', (rowSize - row.Length) * 3);
            dump.Append(' ');
            foreach (byte value in row)
                dump.Append(value is >= 32 and < 127 ? (char)value : '.');
            dump.AppendLine();
        }
        debugMemory.Text = dump.ToString();
    }
}
