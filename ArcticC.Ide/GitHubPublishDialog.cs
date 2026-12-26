using ArcticC.Tooling;
using static ArcticC.Ide.ProjectDialogStyle;

namespace ArcticC.Ide;

internal sealed class GitHubPublishDialog : Form
{
    private readonly string root;
    private readonly GitHubPublisher.Request request;
    private readonly TextBox repository = Input("Ime novega repozitorija");
    private readonly CheckBox makePublic = new()
    {
        Text = "Javni dostop za vse", AutoSize = true, Anchor = AnchorStyles.Left,
    };
    private readonly CheckBox addTopic = new()
    {
        Text = "Dodaj temo arcticc", AutoSize = true, Anchor = AnchorStyles.Left,
        AccessibleDescription = "Za lažje iskanje javnega projekta na GitHubu.",
    };
    private readonly CheckedListBox files = new()
    {
        AccessibleName = "Datoteke za objavo", Dock = DockStyle.Fill,
        BackColor = Surface, ForeColor = ProjectDialogStyle.Text, IntegralHeight = false,
        HorizontalScrollbar = true, BorderStyle = BorderStyle.None, CheckOnClick = false,
    };
    private readonly TextBox preview = Input("Predogled izbrane datoteke");
    private readonly Label summary = ProjectDialogStyle.Label("");
    private readonly Label notice = Message("");
    private readonly Label confirmationLabel = ProjectDialogStyle.Label("Potrdi z vnosom računa in imena");
    private readonly TextBox confirmation = Input("Potrditev cilja na GitHubu");
    private readonly Button verify = Button("Preveri račun");
    private readonly Button publish = Button("Ustvari in objavi", primary: true);
    private readonly Button close = Button("Zapri");
    private readonly CancellationTokenSource loading = new();
    private GitHubProjectSnapshot? snapshot;
    private string? account;
    private bool busy;
    private bool publishing;

    internal string? PublishedUrl { get; private set; }

    internal GitHubPublishDialog(string root, GitHubPublisher.Request request)
    {
        this.root = root;
        this.request = request;
        ProjectDialogStyle.Apply(this);
        Text = "Objavi projekt na GitHubu";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(920, 615);
        MinimumSize = new Size(765, 545);
        MaximizeBox = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2, RowCount = 8,
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 38));
        layout.ColumnStyles.Add(new(SizeType.Percent, 62));
        foreach (int height in new[] { 38, 34, 36, 0, 38, 64, 35, 38 })
            layout.RowStyles.Add(height == 0 ? new(SizeType.Percent, 100) : new(SizeType.Absolute, height));
        void Row(Control control, int index)
        {
            layout.Controls.Add(control, 0, index);
            layout.SetColumnSpan(control, 2);
        }

        Label path = ProjectDialogStyle.Label($"Projekt · {root}");
        path.AutoEllipsis = true;
        path.UseMnemonic = false;
        Row(path, 0);
        layout.Controls.Add(ProjectDialogStyle.Label("Ime novega repozitorija"), 0, 1);
        layout.Controls.Add(repository, 1, 1);
        repository.MaxLength = 80;
        repository.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        repository.PlaceholderText = "npr. moj-projekt";
        layout.Controls.Add(ProjectDialogStyle.Label("Označi datoteke za objavo"), 0, 2);
        layout.Controls.Add(ProjectDialogStyle.Label("Preglej vsebino in preveri, da ne vsebuje gesel ali ključev."), 1, 2);
        layout.Controls.Add(files, 0, 3);
        preview.Multiline = true;
        preview.WordWrap = false;
        preview.ScrollBars = ScrollBars.Both;
        preview.ReadOnly = true;
        preview.Dock = DockStyle.Fill;
        var previewFont = new Font("Consolas", 10);
        preview.Font = previewFont;
        preview.Disposed += (_, _) => previewFont.Dispose();
        preview.MaxLength = 0;
        layout.Controls.Add(preview, 1, 3);
        layout.Controls.Add(makePublic, 0, 4);
        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        details.ColumnStyles.Add(new(SizeType.Percent, 100));
        details.ColumnStyles.Add(new(SizeType.AutoSize));
        details.Controls.Add(summary, 0, 0);
        details.Controls.Add(addTopic, 1, 0);
        layout.Controls.Add(details, 1, 4);
        notice.UseMnemonic = false;
        Row(notice, 5);
        layout.Controls.Add(confirmationLabel, 0, 6);
        confirmation.PlaceholderText = "račun/ime-repozitorija";
        layout.Controls.Add(confirmation, 1, 6);
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new(SizeType.Absolute, 164));
        actions.ColumnStyles.Add(new(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 115));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 185));
        actions.Controls.Add(verify, 0, 0);
        actions.Controls.Add(close, 2, 0);
        publish.Margin = new Padding(8, 0, 0, 0);
        actions.Controls.Add(publish, 3, 0);
        Row(actions, 7);
        Controls.Add(layout);

        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        files.SelectedIndexChanged += (_, _) =>
        {
            if (snapshot is not null && files.SelectedItem is string file)
            {
                preview.Text = snapshot.Preview(file);
                preview.SelectionStart = 0;
                preview.ScrollToCaret();
            }
        };
        files.ItemCheck += (_, args) => ResetReview(args);
        repository.TextChanged += (_, _) => ResetReview();
        makePublic.CheckedChanged += (_, _) =>
        {
            if (!makePublic.Checked)
                addTopic.Checked = false;
            ResetReview();
        };
        addTopic.CheckedChanged += (_, _) => ResetReview();
        confirmation.TextChanged += (_, _) => UpdateControls();
        verify.Click += async (_, _) => await VerifyAsync();
        publish.Click += async (_, _) => await PublishAsync();
        Shown += async (_, _) => await LoadSnapshotAsync();
        FormClosing += (_, e) =>
        {
            // A POST may already have reached GitHub. Do not promise to undo it.
            if (publishing && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = true;
            else
                loading.Cancel();
        };
        Disposed += (_, _) => loading.Dispose();
        UpdateControls();
    }

    private async Task LoadSnapshotAsync()
    {
        Notice("Pripravljam lokalni predogled …");
        var token = loading.Token;
        try
        {
            var result = await Task.Run(() => GitHubProjectSnapshot.Capture(root, token), token);
            if (token.IsCancellationRequested)
                return;
            snapshot = result;
            files.Items.AddRange(snapshot.Paths.Cast<object>().ToArray());
            files.SelectedIndex = 0;
            ResetReview();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsProjectError(ex) || ex is InvalidDataException)
        {
            if (!token.IsCancellationRequested)
                Notice(ex.Message, error: true);
        }
    }

    private void ResetReview(ItemCheckEventArgs? pending = null)
    {
        if (snapshot is null || busy || PublishedUrl is not null)
            return;
        account = null;
        confirmation.Clear();
        var selected = files.CheckedItems.Cast<string>().ToHashSet(StringComparer.Ordinal);
        // ItemCheck fires before CheckedItems reflects the new state.
        if (pending is not null && files.Items[pending.Index] is string file)
        {
            if (pending.NewValue == CheckState.Checked)
                selected.Add(file);
            else
                selected.Remove(file);
        }
        summary.Text = $"{(makePublic.Checked ? "JAVNO" : "Zasebno")}  ·  {selected.Count} od {files.Items.Count}  ·  {selected.Sum(snapshot.Size):N0} B";
        string info = "Lokalni pregled brez povezave. Označi arcticc.json in izvorne datoteke.";
        if (snapshot.IgnoredCount != 0)
            info += $" Izločeno po .gitignore · {snapshot.IgnoredCount}";
        if (snapshot.Blocked.Count != 0)
            info += $"\nIzločeno zaradi morebitnih ključev ({snapshot.Blocked.Count}) · {snapshot.Blocked[0]}";
        Notice(info, error: snapshot.Blocked.Count != 0);
        UpdateControls();
    }

    private void UpdateControls()
    {
        bool editing = !busy && snapshot is not null && PublishedUrl is null;
        repository.Enabled = makePublic.Enabled = files.Enabled = editing;
        addTopic.Enabled = editing && makePublic.Checked;
        verify.Enabled = editing;
        confirmation.Enabled = PublishedUrl is not null || editing && account is not null;
        publish.Enabled = editing && account is not null && confirmation.Text == $"{account}/{repository.Text}";
        close.Enabled = !publishing;
    }

    private void Notice(string value, bool error = false)
    {
        notice.ForeColor = error ? Color.LightSalmon : Muted;
        notice.Text = value;
    }

    private async Task VerifyAsync()
    {
        if (busy || snapshot is null || PublishedUrl is not null)
            return;
        account = null;
        confirmation.Clear();
        if (!GitHubPublisher.IsValidName(repository.Text))
        {
            Notice("Ime naj vsebuje od 1 do 80 črk A–Z, a–z, števk, - ali _. Začni s črko ali števko.", error: true);
            return;
        }
        busy = true;
        UpdateControls();
        try
        {
            snapshot.ValidateSelection(files.CheckedItems.Cast<string>());
            Notice("Preverjam račun z GitHub CLI …");
            string login = await Task.Run(() => GitHubPublisher.Login(request));
            if (loading.IsCancellationRequested)
                return;
            account = login;
            Notice($"GitHub bo ustvaril {(makePublic.Checked ? "JAVNI" : "zasebni")} repozitorij z README. Za objavo označenih datotek vpiši\n{login}/{repository.Text}");
        }
        catch (InvalidDataException ex) { Notice(ex.Message, error: true); }
        catch (IOException)
        {
            if (!loading.IsCancellationRequested)
                Notice("Računa ni mogoče preveriti. Namesti GitHub CLI, zaženi gh auth login za github.com in poskusi znova.", error: true);
        }
        finally
        {
            busy = false;
            if (!loading.IsCancellationRequested)
            {
                UpdateControls();
                if (account is not null)
                    confirmation.Focus();
            }
        }
    }

    private async Task PublishAsync()
    {
        if (busy || snapshot is null || PublishedUrl is not null || account is not { } login ||
            confirmation.Text != $"{login}/{repository.Text}")
            return;

        string name = repository.Text;
        bool isPublic = makePublic.Checked;
        bool includeTopic = isPublic && addTopic.Checked;
        busy = publishing = true;
        UpdateControls();
        Notice("Ustvarjam repozitorij in objavljam izbrane datoteke …");
        try
        {
            var selected = snapshot.SelectFiles(files.CheckedItems.Cast<string>());
            var result = await Task.Run(() => GitHubPublisher.PublishProject(login, name, isPublic, false,
                selected, request, includeTopic));
            PublishedUrl = result.Url;
            if (!loading.IsCancellationRequested)
            {
                if (includeTopic && !result.TopicAdded)
                    Notice("Projekt je objavljen. Teme arcticc ni bilo mogoče potrditi. Preveri jo na GitHubu.", error: true);
                else
                    Notice("Projekt je objavljen. Kopiraj povezavo iz spodnjega polja.");
                confirmationLabel.Text = "Povezava do repozitorija";
                confirmation.ReadOnly = true;
                confirmation.Text = PublishedUrl;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            if (!loading.IsCancellationRequested)
            {
                confirmation.Clear();
                Notice(ex.Message, error: true);
            }
        }
        finally
        {
            account = null;
            busy = publishing = false;
            if (!loading.IsCancellationRequested)
            {
                UpdateControls();
                if (PublishedUrl is not null)
                {
                    confirmation.Focus();
                    confirmation.SelectAll();
                }
            }
        }
    }
}
