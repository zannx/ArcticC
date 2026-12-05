namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal bool HasManagedTabs => ManagedSaveDocument is not null;
        internal Bounds? ManagedStripBounds { get; set; }
        internal string ManagedOpenLabel => Label("managed_open", Id);
        internal string ManagedDirtyLabel => Label("managed_dirty", Id);
        internal string ManagedPendingLabel => Label("managed_pending", Id);
        internal string ManagedFailedLabel => Label("managed_failed", Id);
        internal string ManagedRedrawStripLabel => Label("managed_redraw_strip", Id);
        internal string ManagedRedrawModalLabel => Label("managed_redraw_modal", Id);
        internal string ManagedMarkDirtyLabel => Label("managed_mark_dirty", Id);
        internal string ManagedMarkCleanLabel => Label("managed_mark_clean", Id);
        internal string ManagedSaveCurrentLabel => Label("managed_save_current", Id);
        internal string ManagedRequestCloseLabel => Label("managed_request_close", Id);
        internal string ManagedConfirmSaveLabel => Label("managed_confirm_save", Id);
        internal string ManagedDiscardLabel => Label("managed_discard", Id);
        internal string ManagedCancelLabel => Label("managed_cancel", Id);
        internal string ManagedNewLabel => Label("managed_new", Id);
        internal string ManagedCloseLabel => Label("managed_close", Id);
        internal string ManagedResetLabel => Label("managed_reset", Id);

        private static string? FindManagedSaveDocument(Widget widget)
        {
            if (widget.SaveDocument is { } callback)
                return callback;
            foreach (Widget child in widget.Children)
            {
                if (FindManagedSaveDocument(child) is { } found)
                    return found;
            }
            return null;
        }
    }

    private sealed partial class AssemblyOutput
    {
        private const int ManagedPlusWidth = 42;
        private const int ManagedCloseWidth = 30;
        private const int ManagedDialogWidth = 464;
        private const int ManagedDialogHeight = 176;
        private const string ManagedOpenedMessage = "GUI document tab opened: ";
        private const string ManagedClosedMessage = "GUI document tab closed: ";
        private const string ManagedRequestedMessage = "GUI document tab close requested: ";
        private const string ManagedCancelledMessage = "GUI document tab close cancelled: ";
        private const string ManagedSavedMessage = "GUI document saved: ";
        private const string ManagedFailedMessage = "GUI document save failed: ";
        private const string ManagedSavedFeedback = "Shranjeno.";
        private const string ManagedFailedFeedback = "Shranjevanje ni uspelo. Preveri pot.";

        private void DrawManagedTabs(ApplicationView view, Widget widget, int x, int y)
        {
            view.ManagedStripBounds = new Bounds(x, y, widget.Width, widget.Height);
            int background = widget.Background ?? InactiveTabColor;
            DrawRoundedRectangle(x, y, widget.Width, widget.Height, background, widget.CornerRadius);
            int space = widget.Width - ManagedPlusWidth;
            for (int index = 0; index < view.Tabs.Count; index++)
            {
                int left = x + index * space / view.Tabs.Count;
                int right = x + (index + 1) * space / view.Tabs.Count;
                var button = new Bounds(left, y, right - left, widget.Height);
                view.TabBounds.Add(button);

                int position = index + 1;
                string missing = TabControlLabel(view, position, "managed_missing");
                string chosen = TabControlLabel(view, position, "managed_chosen");
                string caption = TabControlLabel(view, position, "managed_caption");
                string icon = TabControlLabel(view, position, "managed_icon");
                string noDot = TabControlLabel(view, position, "managed_no_dot");
                string next = TabControlLabel(view, position, "managed_draw_next");
                EmitFindManagedTab(view, index);
                Line("    testl %eax, %eax");
                Format($"    jz {missing}");
                Line("    movl %eax, %ebx");
                Format($"    cmpl {Address(view.TabIndexLabel)}, %ebx");
                Format($"    je {chosen}");
                DrawRoundedRectangle(left, y, button.Width - 2, button.Height, InactiveTabColor, widget.CornerRadius);
                Format($"    jmp {caption}");
                Line($"{chosen}:");
                DrawRoundedRectangle(left, y, button.Width - 2, button.Height, ActiveTabColor, widget.CornerRadius);
                DrawRectangle(left + 8, y + button.Height - 5, button.Width - 18, 3, TabAccentColor);
                Line($"{caption}:");
                int textY = y + (button.Height - CellHeight * widget.Scale) / 2;
                if (view.HasFileDialogs)
                {
                    string unnamed = TabControlLabel(view, position, "managed_unnamed");
                    Format($"    movl {Address(view.PathStateTableLabel)} - 4(,%ebx,4), %eax");
                    Line("    call boot_gui_edit_context_file_name");
                    Line("    testl %eax, %eax");
                    Format($"    jz {unnamed}");
                    int columns = TextColumns(button.Width - ManagedCloseWidth - 14, widget.Scale, widget.LetterSpacing);
                    Push(columns, widget.LetterSpacing, widget.Scale, widget.Foreground);
                    Line("    pushl %eax");
                    Push(textY, left + 14);
                    Line("    call boot_gui_text_columns");
                    Line("    addl $28, %esp");
                    Format($"    jmp {icon}");
                    Line($"{unnamed}:");
                }
                for (int tab = 1; tab <= view.Tabs.Count; tab++)
                {
                    string skip = TabControlLabel(view, position, $"managed_skip_{tab}");
                    Format($"    cmpl ${tab}, %ebx");
                    Format($"    jne {skip}");
                    DrawText(view.Tabs[tab - 1], textY, widget.Foreground, widget.Scale,
                        FormattableString.Invariant($"${left + 14}"), widget.LetterSpacing);
                    Format($"    jmp {icon}");
                    Line($"{skip}:");
                }
                Line($"{icon}:");
                Line("    leal -1(%ebx), %eax");
                Format($"    btl %eax, {Address(view.ManagedDirtyLabel)}");
                Format($"    jnc {noDot}");
                DrawRectangle(left + 5, y + (button.Height - 5) / 2, 5, 5, TabAccentColor);
                Line($"{noDot}:");
                DrawText("x", textY, widget.Foreground, widget.Scale,
                    FormattableString.Invariant($"${right - (ManagedCloseWidth + CellWidth * widget.Scale) / 2}"));
                Format($"    jmp {next}");
                Line($"{missing}:");
                if (index != 0)
                {
                    EmitFindManagedTab(view, index - 1);
                    Line("    testl %eax, %eax");
                    Format($"    jz {next}");
                }
                DrawRoundedRectangle(left, y, ManagedPlusWidth - 2, widget.Height, ActiveTabColor, widget.CornerRadius);
                DrawText("+", textY, widget.Foreground, widget.Scale,
                    FormattableString.Invariant($"${left + (ManagedPlusWidth - CellWidth * widget.Scale) / 2}"));
                Line($"{next}:");
            }
        }

        private void EmitManagedTabStripHitTests(ApplicationView view)
        {
            foreach ((Bounds bounds, int index) in view.TabBounds.Select((bounds, index) => (bounds, index)))
            {
                int position = index + 1;
                string next = TabControlLabel(view, position, "managed_hit_next");
                string plus = TabControlLabel(view, position, "managed_hit_plus");
                string activate = TabControlLabel(view, position, "managed_hit_activate");
                EmitHitTest(bounds, next, view.Anchor);
                EmitFindManagedTabKeepingPointer(view, index);
                Line("    testl %ecx, %ecx");
                Format($"    jz {plus}");
                Line("    pushl %ecx");
                EmitHitTest(bounds with { X = bounds.X + bounds.Width - ManagedCloseWidth, Width = ManagedCloseWidth },
                    activate, view.Anchor);
                Line("    popl %eax");
                Format($"    call {view.ManagedRequestCloseLabel}");
                Line("    jmp boot_view_press_complete");
                Line($"{activate}:");
                Line("    popl %eax");
                Format($"    movl %eax, {Address(view.TabIndexLabel)}");
                Format($"    jmp {TabControlLabel(view, 0, "activate")}");
                Line($"{plus}:");
                if (index != 0)
                {
                    EmitFindManagedTabKeepingPointer(view, index - 1);
                    Line("    testl %ecx, %ecx");
                    Format($"    jz {next}");
                }
                EmitHitTest(bounds with { Width = ManagedPlusWidth }, next, view.Anchor);
                Format($"    call {view.ManagedNewLabel}");
                Line("    jmp boot_view_press_complete");
                Line($"{next}:");
            }
        }

        private void EmitFindManagedTab(ApplicationView view, int index)
        {
            Format($"    movl ${index}, %eax");
            Format($"    movl {Address(view.ManagedOpenLabel)}, %edx");
            Line("    call boot_application_managed_find_tab");
        }

        private void EmitFindManagedTabKeepingPointer(ApplicationView view, int index)
        {
            Line("    pushl %eax");
            Line("    pushl %edx");
            EmitFindManagedTab(view, index);
            Line("    movl %eax, %ecx");
            Line("    popl %edx");
            Line("    popl %eax");
        }

        private static Bounds ManagedModal(ApplicationView view) =>
            new((ScreenWidth - ManagedDialogWidth) / 2,
                Math.Max(16, view.Bounds.Y + (view.Bounds.Height - ManagedDialogHeight) / 2),
                ManagedDialogWidth, ManagedDialogHeight);

        private static ScreenAnchor ManagedModalAnchor(ApplicationView view) =>
            view.IsManagedWindow ? ScreenAnchor.Center : view.Anchor;

        private static Bounds ManagedModalButton(ApplicationView view, int index)
        {
            Bounds dialog = ManagedModal(view);
            return new Bounds(dialog.X + 32 + index * 138, dialog.Y + 116, 124, 38);
        }

        private void DrawManagedTabModal(ApplicationView view)
        {
            string failed = TabControlLabel(view, 0, "managed_modal_error");
            string buttons = TabControlLabel(view, 0, "managed_modal_buttons");
            string done = TabControlLabel(view, 0, "managed_modal_draw_done");
            Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
            Format($"    je {done}");
            (string? x, string? y) = AnchorOrigin(ManagedModalAnchor(view));
            SetOrigin(x, y);
            Bounds dialog = ManagedModal(view);
            DrawRoundedRectangle(dialog.X, dialog.Y, dialog.Width, dialog.Height, 0x617A9E, radius: 14);
            DrawRoundedRectangle(dialog.X + 2, dialog.Y + 2, dialog.Width - 4, dialog.Height - 4, 0xF9FBFF, radius: 12);
            DrawText("Shrani spremembe?", dialog.Y + 24, 0x20344E, 3,
                FormattableString.Invariant($"${dialog.X + 25}"));
            Format($"    cmpl $0, {Address(view.ManagedFailedLabel)}");
            Format($"    jne {failed}");
            DrawText("Dokument se bo zaprl.", dialog.Y + 67, 0x3A4960, 2,
                FormattableString.Invariant($"${dialog.X + 25}"));
            Format($"    jmp {buttons}");
            Line($"{failed}:");
            DrawText("Napaka pri shranjevanju.", dialog.Y + 67, 0x9E3A3A, 2,
                FormattableString.Invariant($"${dialog.X + 25}"));
            DrawText("Prekliči in preveri pot.", dialog.Y + 88, 0x3A4960, 2,
                FormattableString.Invariant($"${dialog.X + 25}"));
            Line($"{buttons}:");
            DrawManagedDialogButton(view, 0, "action-save", "Shrani spremembe", 0x315A9E, 0xFFFFFF);
            DrawManagedDialogButton(view, 1, "action-remove", "Zavrzi spremembe", 0xF2E6E7, 0x702D39);
            DrawManagedDialogButton(view, 2, "action-cancel", "Prekliči", 0xE5ECF6, 0x20344E);
            Line($"{done}:");
        }

        private void DrawManagedDialogButton(ApplicationView view, int index, string icon, string hint, int background, int foreground)
        {
            Bounds button = ManagedModalButton(view, index);
            DrawRoundedRectangle(button.X, button.Y, button.Width, button.Height, background, radius: 8);
            DrawSystemIcon(button, icon, foreground);
            iconHints.Add(new IconHint(button, hint, ManagedModalAnchor(view), HintScope.Confirm, view));
        }

        private void EmitManagedTabModalHitTests()
        {
            foreach (ApplicationView view in applicationViews)
            {
                if (!view.HasManagedTabs)
                    continue;

                string next = TabControlLabel(view, 0, "managed_modal_hit_next");
                string discard = TabControlLabel(view, 0, "managed_modal_hit_discard");
                string cancel = TabControlLabel(view, 0, "managed_modal_hit_cancel");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
                Format($"    je {next}");
                ScreenAnchor anchor = ManagedModalAnchor(view);
                EmitHitTest(ManagedModalButton(view, 0), discard, anchor);
                Format($"    call {view.ManagedConfirmSaveLabel}");
                Line("    jmp boot_view_press_complete");
                Line($"{discard}:");
                EmitHitTest(ManagedModalButton(view, 1), cancel, anchor);
                Format($"    call {view.ManagedDiscardLabel}");
                Line("    jmp boot_view_press_complete");
                Line($"{cancel}:");
                EmitHitTest(ManagedModalButton(view, 2), "boot_view_press_complete", anchor);
                Format($"    call {view.ManagedCancelLabel}");
                Line("    jmp boot_view_press_complete");
                Line($"{next}:");
            }
        }

        private void EmitManagedTabModalKeys()
        {
            foreach (ApplicationView view in applicationViews)
            {
                if (!view.HasManagedTabs)
                    continue;

                string next = TabControlLabel(view, 0, "managed_modal_key_next");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {next}");
                Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
                Format($"    je {next}");
                Line("    cmpl $27, %edx");
                Line("    jne boot_view_key_complete");
                Format($"    call {view.ManagedCancelLabel}");
                Line("    jmp boot_view_key_complete");
                Line($"{next}:");
            }
        }
    }
}
