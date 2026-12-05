using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ArcticC.Ide;

internal sealed class VisualHostDialog : Form
{
    private static readonly HostAddress LoopbackAddress = new(IPAddress.Loopback, "Ta računalnik · 127.0.0.1");

    private readonly ComboBox addressInput = new()
    {
        AccessibleName = "Dostop do vizualne aplikacije",
        DropDownStyle = ComboBoxStyle.DropDownList,
        Dock = DockStyle.Fill,
        FlatStyle = FlatStyle.Flat,
        ForeColor = ProjectDialogStyle.Text,
        BackColor = ProjectDialogStyle.Surface,
        DisplayMember = nameof(HostAddress.Caption),
        Margin = Padding.Empty,
    };

    private readonly NumericUpDown portInput = new()
    {
        AccessibleName = "Vrata strežnika",
        Minimum = 1024,
        Maximum = 65535,
        Value = 8080,
        Width = 112,
        ForeColor = ProjectDialogStyle.Text,
        BackColor = ProjectDialogStyle.Surface,
        Margin = Padding.Empty,
    };

    private readonly CheckBox openBrowser = new()
    {
        Text = "Samodejno odpri v brskalniku", Checked = true, Dock = DockStyle.Fill,
        ForeColor = ProjectDialogStyle.Text, Margin = Padding.Empty,
    };

    internal VisualHostDialog(bool loopbackOnly = false)
    {
        ProjectDialogStyle.Apply(this);
        Text = "Zaženi vizualno aplikacijo";
        ClientSize = new Size(596, 352);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24),
            ColumnCount = 1,
            RowCount = 8,
        };
        layout.RowStyles.Add(new(SizeType.Absolute, 55));
        layout.RowStyles.Add(new(SizeType.Absolute, 25));
        layout.RowStyles.Add(new(SizeType.Absolute, 33));
        layout.RowStyles.Add(new(SizeType.Absolute, 44));
        layout.RowStyles.Add(new(SizeType.Absolute, 25));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 33));
        layout.RowStyles.Add(new(SizeType.Absolute, 40));

        layout.Controls.Add(ProjectDialogStyle.Heading("Zagon v brskalniku"), 0, 0);
        layout.Controls.Add(ProjectDialogStyle.Label("Dostop"), 0, 1);
        addressInput.Items.AddRange(loopbackOnly ? [LoopbackAddress] : FindHostAddresses());
        addressInput.Enabled = !loopbackOnly;
        var accessHint = ProjectDialogStyle.Label(string.Empty);
        addressInput.SelectedIndexChanged += (_, _) => accessHint.Text = SelectedAddress.Equals(IPAddress.Loopback)
            ? "Aplikacijo lahko odpreš v brskalniku na tem računalniku."
            : "Naprave v izbranem omrežju lahko odprejo aplikacijo in sprožijo dogodke.";
        addressInput.SelectedIndex = 0;
        layout.Controls.Add(addressInput, 0, 2);
        layout.Controls.Add(accessHint, 0, 3);
        layout.Controls.Add(ProjectDialogStyle.Label("Vrata"), 0, 4);
        layout.Controls.Add(portInput, 0, 5);
        layout.Controls.Add(openBrowser, 0, 6);

        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        Button cancel = ProjectDialogStyle.Button("Prekliči");
        cancel.Dock = DockStyle.Left;
        cancel.DialogResult = DialogResult.Cancel;
        Button start = ProjectDialogStyle.Button("Zaženi", primary: true);
        start.Dock = DockStyle.Right;
        start.DialogResult = DialogResult.OK;
        footer.Controls.Add(cancel);
        footer.Controls.Add(start);
        layout.Controls.Add(footer, 0, 7);
        Controls.Add(layout);

        AcceptButton = start;
        CancelButton = cancel;
        ActiveControl = loopbackOnly ? portInput : addressInput;
    }

    internal string Address => SelectedAddress.ToString();
    internal int Port => (int)portInput.Value;
    internal bool OpenBrowser => openBrowser.Checked;

    private IPAddress SelectedAddress => (addressInput.SelectedItem as HostAddress)?.Address ?? IPAddress.Loopback;

    private static HostAddress[] FindHostAddresses()
    {
        var choices = new List<HostAddress> { LoopbackAddress };
        var seen = new HashSet<IPAddress> { IPAddress.Loopback, IPAddress.Any };
        NetworkInterface[] adapters;
        try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return [.. choices]; }

        foreach (NetworkInterface adapter in adapters.Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
                     .OrderBy(adapter => adapter.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            UnicastIPAddressInformationCollection addresses;
            try { addresses = adapter.GetIPProperties().UnicastAddresses; }
            catch (NetworkInformationException) { continue; }

            foreach (IPAddress address in addresses.Select(item => item.Address))
            {
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) && seen.Add(address))
                    choices.Add(new HostAddress(address, $"Lokalno omrežje · {address} ({adapter.Name})"));
            }
        }

        return [.. choices];
    }

    private sealed record HostAddress(IPAddress Address, string Caption);
}
