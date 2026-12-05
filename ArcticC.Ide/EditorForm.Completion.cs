using ArcticC.Tooling;
using UiTimer = System.Windows.Forms.Timer;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly UiTimer moduleHintsTimer = new() { Interval = 90 };
    private readonly ListBox moduleMembers = new()
    {
        BackColor = PanelColor,
        ForeColor = TextColor,
        BorderStyle = BorderStyle.FixedSingle,
        DrawMode = DrawMode.OwnerDrawFixed,
        IntegralHeight = false,
        ItemHeight = 24,
        TabStop = false,
        Visible = false,
        AccessibleName = "Predlogi članov modula",
    };
    private readonly Label moduleSignature = new()
    {
        BackColor = PanelColor,
        ForeColor = Accent,
        BorderStyle = BorderStyle.FixedSingle,
        Padding = new Padding(8, 0, 8, 0),
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
        Visible = false,
        AccessibleName = "Podpis klica modula",
    };

    private CancellationTokenSource? moduleHintsWork;
    private EditorModuleHints? displayedModuleHints;
    private bool moduleTextChanged;
    private bool requestModuleMembers;
    private bool requestLocalMembers;

    private void InitializeModuleHints()
    {
        var codeFont = new Font("Consolas", 12f);
        moduleMembers.Font = codeFont;
        moduleMembers.ItemHeight = codeFont.Height + 7;
        moduleMembers.DisplayMember = nameof(EditorCompletionItem.Name);
        moduleSignature.Font = codeFont;
        Disposed += (_, _) => codeFont.Dispose();
        moduleMembers.DrawItem += DrawModuleMember;
        moduleMembers.MouseClick += (_, args) =>
        {
            int index = moduleMembers.IndexFromPoint(args.Location);
            if (index >= 0 && args.Button == MouseButtons.Left)
                AcceptModuleMember(index);
        };
        moduleHintsTimer.Tick += async (_, _) => await RefreshModuleHints();
        Resize += (_, _) => HideModuleHints();
        Deactivate += (_, _) => HideModuleHints();
        Controls.Add(moduleMembers);
        Controls.Add(moduleSignature);
    }

    private void AttachEditorModuleHints(SyntaxEditor target)
    {
        target.LostFocus += (_, _) =>
        {
            if (IsHandleCreated && !Disposing && !IsDisposed && ReferenceEquals(activeDocument?.Editor, target))
            {
                BeginInvoke(() =>
                {
                    if (!Disposing && !IsDisposed && ReferenceEquals(activeDocument?.Editor, target) &&
                        !target.Focused && !moduleMembers.ContainsFocus)
                        HideModuleHints();
                });
            }
        };
        void HideCurrentHints(object? sender, EventArgs args)
        {
            if (ReferenceEquals(activeDocument?.Editor, target))
                HideModuleHints();
        }
        target.HScroll += HideCurrentHints;
        target.VScroll += HideCurrentHints;
    }

    private void ScheduleModuleHints(bool textChanged = false)
    {
        if (activeDocument is not { IsVisualLayout: false, Editor: { Focused: true, SelectionLength: 0 } })
        {
            HideModuleHints();
            return;
        }

        moduleTextChanged |= textChanged;
        moduleHintsWork?.Cancel();
        moduleHintsTimer.Stop();
        moduleHintsTimer.Start();
    }

    private async Task RefreshModuleHints()
    {
        moduleHintsTimer.Stop();
        if (activeDocument is not { } document ||
            document.Editor is not { Focused: true, SelectionLength: 0 } target)
        {
            HideModuleHints();
            return;
        }

        string source = target.Text;
        int caret = target.SelectionStart;
        string? path = document.FilePath;
        bool includeMembers = requestModuleMembers || moduleMembers.Visible ||
            (moduleTextChanged && caret > 0 && caret <= source.Length && source[caret - 1] == '.');
        bool includeLocals = requestLocalMembers && HasArcticSource(document);
        moduleTextChanged = false;
        requestModuleMembers = includeMembers;

        using var work = new CancellationTokenSource();
        moduleHintsWork?.Cancel();
        moduleHintsWork = work;
        try
        {
            EditorCompletionResult result = await Task.Run(() =>
            {
                ModuleCompletionResult module = ModuleCompletion.Query(source, caret, path, includeMembers);
                if (includeLocals && module.Members.Count == 0)
                {
                    LocalCompletionResult local = LocalCompletion.Query(source, caret, path,
                        ReadFreestandingTarget(FindDocumentProjectRoot(path)), work.Token);
                    if (local.Items.Count != 0)
                    {
                        return new EditorCompletionResult(local.ReplacementStart, local.ReplacementLength,
                            local.Items.Select(FromLocal).ToArray(), Signature: null, IsLocal: true);
                    }
                }

                return new EditorCompletionResult(module.ReplacementStart, module.ReplacementLength,
                    module.Members.Select(item => new EditorCompletionItem(item.Name, item.CallSignature, item.IsType ? "tip" : "func", item.IsType)).ToArray(),
                    module.Signature, IsLocal: false);
            }, work.Token);
            if (work.IsCancellationRequested || IsDisposed || !ReferenceEquals(activeDocument, document) ||
                !target.Focused || target.SelectionLength != 0 || target.SelectionStart != caret ||
                document.FilePath != path || target.Text != source)
                return;

            ShowModuleHints(new EditorModuleHints(target, source, caret, result));
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(moduleHintsWork, work))
                moduleHintsWork = null;
        }
    }

    private void ShowModuleHints(EditorModuleHints hints)
    {
        displayedModuleHints = hints;
        var result = hints.Result;
        if (result.Members.Count > 0)
        {
            string? selected = (moduleMembers.SelectedItem as EditorCompletionItem)?.Name;
            moduleMembers.AccessibleName = result.IsLocal ? "Predlogi lokalnih simbolov" : "Predlogi članov modula";
            moduleSignature.Hide();
            moduleMembers.BeginUpdate();
            try
            {
                moduleMembers.Items.Clear();
                int selectedIndex = 0;
                foreach (EditorCompletionItem declaration in result.Members)
                {
                    int index = moduleMembers.Items.Add(declaration);
                    if (declaration.Name == selected)
                        selectedIndex = index;
                }
                moduleMembers.SelectedIndex = selectedIndex;
            }
            finally
            {
                moduleMembers.EndUpdate();
            }

            int height = Math.Min(8, result.Members.Count) * moduleMembers.ItemHeight + 2;
            PlaceModulePopup(moduleMembers, width: 376, height);
            return;
        }

        requestModuleMembers = false;
        requestLocalMembers = false;
        moduleMembers.Hide();
        if (result.Signature is not { } signature)
        {
            moduleSignature.Hide();
            return;
        }

        moduleSignature.Text = signature;
        int width = TextRenderer.MeasureText(signature, moduleSignature.Font).Width + 18;
        PlaceModulePopup(moduleSignature, width, height: moduleSignature.Font.Height + 12);
    }

    private void PlaceModulePopup(Control popup, int width, int height)
    {
        Point anchor = PointToClient(editor.PointToScreen(editor.GetPositionFromCharIndex(editor.SelectionStart)));
        width = Math.Min(width, Math.Max(1, ClientSize.Width - 16));
        int x = Math.Clamp(anchor.X, 8, Math.Max(8, ClientSize.Width - width - 8));
        int y = anchor.Y + editor.Font.Height + 5;
        if (y + height > ClientSize.Height - 8)
            y = Math.Max(8, anchor.Y - height - 4);
        popup.Bounds = new Rectangle(x, y, width, height);
        popup.BringToFront();
        popup.Show();
    }

    private void DrawModuleMember(object? sender, DrawItemEventArgs args)
    {
        if (args.Index < 0 || moduleMembers.Items[args.Index] is not EditorCompletionItem declaration)
            return;

        bool selected = (args.State & DrawItemState.Selected) != 0;
        using (var background = new SolidBrush(selected ? Border : PanelColor))
            args.Graphics.FillRectangle(background, args.Bounds);

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        int kindWidth = displayedModuleHints?.Result.IsLocal == true ? 122 : 50;
        var signature = new Rectangle(args.Bounds.X + 7, args.Bounds.Y,
            Math.Max(1, args.Bounds.Width - kindWidth - 19), args.Bounds.Height);
        var kind = new Rectangle(args.Bounds.Right - kindWidth - 7, args.Bounds.Y, kindWidth, args.Bounds.Height);
        TextRenderer.DrawText(args.Graphics, declaration.DisplayText, moduleMembers.Font, signature, TextColor, flags);
        TextRenderer.DrawText(args.Graphics, declaration.Kind, moduleMembers.Font,
            kind, declaration.Emphasize ? Accent : MutedText, flags | TextFormatFlags.Right);
    }

    private bool ProcessModuleHintsKey(Keys keys)
    {
        if (activeDocument is null)
            return false;

        if (editor.Focused && !IsDocumentLocked && keys == (Keys.Control | Keys.Space))
        {
            requestModuleMembers = true;
            requestLocalMembers = true;
            ScheduleModuleHints();
            return true;
        }

        if (!editor.Focused && !moduleMembers.ContainsFocus)
            return false;

        if (keys == Keys.Escape && (moduleMembers.Visible || moduleSignature.Visible || requestModuleMembers))
        {
            HideModuleHints();
            editor.Focus();
            return true;
        }

        if (!moduleMembers.Visible || moduleMembers.Items.Count == 0)
            return false;

        switch (keys)
        {
            case Keys.Up:
            case Keys.Down:
                int step = keys == Keys.Up ? -1 : 1;
                int count = moduleMembers.Items.Count;
                moduleMembers.SelectedIndex = (moduleMembers.SelectedIndex + step + count) % count;
                return true;
            case Keys.Enter:
            case Keys.Tab:
                return AcceptModuleMember(moduleMembers.SelectedIndex);
            default:
                return false;
        }
    }

    private bool AcceptModuleMember(int index)
    {
        if (displayedModuleHints is not { } hints || index < 0 || index >= hints.Result.Members.Count ||
            !ReferenceEquals(hints.Editor, activeDocument?.Editor) ||
            hints.Caret != editor.SelectionStart || editor.SelectionLength != 0 || hints.Source != editor.Text)
            return false;

        EditorCompletionItem declaration = hints.Result.Members[index];
        HideModuleHints();
        editor.Focus();
        editor.Select(hints.Result.ReplacementStart, hints.Result.ReplacementLength);
        editor.SelectedText = declaration.Name;
        return true;
    }

    private void HideModuleHints()
    {
        moduleHintsTimer.Stop();
        moduleHintsWork?.Cancel();
        displayedModuleHints = null;
        requestModuleMembers = false;
        requestLocalMembers = false;
        moduleTextChanged = false;
        moduleMembers.Hide();
        moduleSignature.Hide();
    }

    private static EditorCompletionItem FromLocal(LocalCompletionItem item) => new(item.Name, item.DisplayText, item.Kind switch
    {
        LocalCompletionKind.Function => "func",
        LocalCompletionKind.Type => "tip",
        LocalCompletionKind.Parameter => "parameter",
        _ => "spremenljivka",
    }, item.Kind is LocalCompletionKind.Type or LocalCompletionKind.Parameter);

    private sealed record EditorCompletionItem(string Name, string DisplayText, string Kind, bool Emphasize);
    private sealed record EditorCompletionResult(int ReplacementStart, int ReplacementLength,
        IReadOnlyList<EditorCompletionItem> Members, string? Signature, bool IsLocal);
    private sealed record EditorModuleHints(SyntaxEditor Editor, string Source, int Caret, EditorCompletionResult Result);
}
