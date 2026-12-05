namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal bool HasDocumentTabs => Tabs.Count != 0;
        internal bool HasPathState => HasFileDialogs || PathField is not null;
        internal FieldPlacement? PathField { get; set; }
        internal List<Bounds> TabBounds { get; } = [];
        internal string TabIndexLabel => Label("tab_index", Id);
        internal string EditingPathLabel => Label("editing_path", Id);
        internal string DocumentContextLabel => Label("document_context", Id);
        internal string PathContextLabel => Label("path_context", Id);
        internal string SelectedContextLabel => Label("selected_context", Id);
        internal string DrawPathFieldLabel => Label("draw_path", Id);
        internal string RedrawPathFieldLabel => Label("redraw_path", Id);
        internal string RawDrawFieldLabel => Label("draw_document_raw", Id);
        internal string RawDrawPathFieldLabel => Label("draw_path_raw", Id);
        internal string DocumentStateTableLabel => Label("document_states", Id);
        internal string PathStateTableLabel => Label("path_states", Id);

        internal string TabStateLabel(int tab, bool path) => FormattableString.Invariant(
            $"boot_application_{Id}_tab_{tab}_{(path ? "path" : "document")}");

        private static IReadOnlyList<string> FindTabLabels(Widget widget)
        {
            if (widget.TabLabels is { Count: > 0 } labels)
                return labels;
            foreach (Widget child in widget.Children)
            {
                if (FindTabLabels(child) is { Count: > 0 } found)
                    return found;
            }
            return [];
        }
    }

    private sealed partial class AssemblyOutput
    {
        private const int ActiveTabColor = 0xE4EDFF;
        private const int TabAccentColor = 0x4569B9;
        private const int InactiveTabColor = 0xF5F7FB;

        private void DrawApplicationTabs(Widget widget, int x, int y)
        {
            if (drawingApplication is not { HasDocumentTabs: true } view)
                throw new NativeCompilationException("A TabStrip requires a document workspace application.");
            if (view.HasManagedTabs)
            {
                DrawManagedTabs(view, widget, x, y);
                return;
            }

            if (widget.Background is int background)
                DrawRoundedRectangle(x, y, widget.Width, widget.Height, background, widget.CornerRadius);
            for (int index = 0; index < view.Tabs.Count; index++)
            {
                int left = x + index * widget.Width / view.Tabs.Count;
                int right = x + (index + 1) * widget.Width / view.Tabs.Count;
                var button = new Bounds(left, y, right - left, widget.Height);
                view.TabBounds.Add(button);

                int tab = index + 1;
                string active = TabControlLabel(view, tab, "active");
                string caption = TabControlLabel(view, tab, "caption");
                Format($"    cmpl ${tab}, {Address(view.TabIndexLabel)}");
                Format($"    je {active}");
                DrawRoundedRectangle(left, y, button.Width - 2, button.Height, InactiveTabColor, widget.CornerRadius);
                Format($"    jmp {caption}");
                Line($"{active}:");
                DrawRoundedRectangle(left, y, button.Width - 2, button.Height, ActiveTabColor, widget.CornerRadius);
                DrawRectangle(left, y + button.Height - 3, button.Width - 2, 3, TabAccentColor);
                Line($"{caption}:");
                string text = view.Tabs[index];
                int textX = left + (button.Width - TextWidth(text.Length, widget.Scale, widget.LetterSpacing)) / 2;
                int textY = y + (button.Height - CellHeight * widget.Scale) / 2;
                DrawText(text, textY, widget.Foreground, widget.Scale, FormattableString.Invariant($"${textX}"), widget.LetterSpacing);
            }
        }

        private void DrawTabbedApplicationField(ApplicationView view, FieldPlacement placement)
        {
            if (placement.Field.DocumentPath)
            {
                view.PathField = view.HasFileDialogs
                    ? placement with { Field = placement.Field with { ReadOnly = true } }
                    : placement;
                Format($"    call {view.DrawPathFieldLabel}");
            }
            else
            {
                view.InputField = placement;
                Format($"    call {view.DrawFieldLabel}");
            }
        }

        private void EmitPinContext(string target)
        {
            Line("    call boot_gui_edit_get_context");
            Line("    pushl %eax");
            Format($"    call {target}");
            Line("    call boot_gui_edit_use_context");
        }

        private void EmitUnpinContext()
        {
            Line("    popl %eax");
            Line("    call boot_gui_edit_use_context");
        }

        private void EmitPinDocumentValue(ApplicationView view)
        {
            Line("    pushl %eax");
            Format($"    call {view.DocumentContextLabel}");
            Line("    call boot_gui_edit_use_context");
            Line("    popl %eax");
        }

        private void EmitRestoreSelectedContext(ApplicationView view)
        {
            Format($"    call {view.SelectedContextLabel}");
            Line("    call boot_gui_edit_use_context");
        }

        private void EmitTabbedSubmit(ApplicationView view, string handler, int arity)
        {
            Format($"    call {view.DocumentContextLabel}");
            Line("    call boot_gui_edit_use_context");
            Line("    call boot_gui_edit_submit");
            Line("    pushl %eax");
            if (arity == 1)
            {
                EmitRestoreSelectedContext(view);
                Line("    pushl $BOOT_TEXT");
                Format($"    call {handler}");
                Line("    addl $8, %esp");
                return;
            }

            if (!view.HasPathState)
                Format($"    movl ${Address("boot_application_empty_text")}, %eax");
            else
            {
                Format($"    call {view.PathContextLabel}");
                Line("    call boot_gui_edit_use_context");
                Line("    movl (%esp), %eax");
                Line("    call boot_gui_edit_submit_reserved");
            }
            Line("    pushl %eax");
            EmitRestoreSelectedContext(view);

            // Reverse argument order. The two saved snapshot pointers are
            // still on the stack, underneath the six tagged argument words.
            Format($"    pushl {Address(view.TabIndexLabel)}");
            Line("    pushl $BOOT_INT");
            Line("    pushl 8(%esp)");
            Line("    pushl $BOOT_TEXT");
            Line("    pushl 20(%esp)");
            Line("    pushl $BOOT_TEXT");
            Format($"    call {handler}");
            Line("    addl $32, %esp");
        }

        private void EmitTabbedHitTests(ApplicationView view)
        {
            if (view.HasManagedTabs)
                EmitManagedTabStripHitTests(view);
            else
            {
                foreach ((Bounds bounds, int index) in view.TabBounds.Select((bounds, index) => (bounds, index)))
                {
                    int tab = index + 1;
                    string next = TabControlLabel(view, tab, "next");
                    EmitHitTest(bounds, next, view.Anchor);
                    Format($"    movl ${tab}, {Address(view.TabIndexLabel)}");
                    Format($"    jmp {TabControlLabel(view, 0, "activate")}");
                    Line($"{next}:");
                }
            }

            if (view.InputField is not { } document)
                throw new NativeCompilationException($"{view.Screen.Route}: A TabStrip needs one document TextBox.");
            string outsideDocument = TabControlLabel(view, 0, "outside_document");
            EmitHitTest(document.Bounds, outsideDocument, view.Anchor);
            Format($"    jmp {TabControlLabel(view, 0, "focus_document")}");
            Line($"{outsideDocument}:");

            if (view.PathField is { } path && !view.HasFileDialogs)
            {
                string outsidePath = TabControlLabel(view, 0, "outside_path");
                EmitHitTest(path.Bounds, outsidePath, view.Anchor);
                Format($"    jmp {TabControlLabel(view, 0, "focus_path")}");
                Line($"{outsidePath}:");
            }

            string done = TabControlLabel(view, 0, "outside_done");
            Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
            Format($"    je {done}");
            Format($"    movl $0, {Address("boot_gui_edit_focused")}");
            Line("    pushl %eax");
            Line("    pushl %edx");
            Format($"    call {TabControlLabel(view, 0, "redraw_selected")}");
            Line("    popl %edx");
            Line("    popl %eax");
            Line($"{done}:");
        }

        private void EmitTabbedPathKeys(ApplicationView view)
        {
            if (view.PathField is null || view.HasFileDialogs)
                return;

            string document = TabControlLabel(view, 0, "document_key");
            Format($"    cmpl $0, {Address(view.EditingPathLabel)}");
            Format($"    je {document}");
            Line("    movl %edx, %eax");
            Line("    call boot_gui_edit_key");
            Line("    testl %eax, %eax");
            Line("    jz boot_view_key_complete");
            Format($"    call {view.RedrawPathFieldLabel}");
            Line("    jmp boot_view_key_complete");
            Line($"{document}:");
        }

        private void EmitApplicationTabActions(ApplicationView view)
        {
            if (view.InputField is not { } document || view.TabBounds.Count != view.Tabs.Count)
                throw new NativeCompilationException($"{view.Screen.Route}: A document workspace needs a TabStrip and one document TextBox.");

            Line($"{TabControlLabel(view, 0, "activate")}:");
            Format($"    movl $0, {Address(view.EditingPathLabel)}");
            Format($"    call {view.DocumentContextLabel}");
            Line("    call boot_gui_edit_select_context");
            Format($"    movl $1, {Address("boot_gui_edit_focused")}");
            EmitEditorSessionPersist(view);
            // Both the field and the result caption change with the selected
            // tab, so repaint the view as one clipped region.
            EmitRegionUpdate(view.Bounds, anchor: view.Anchor);
            Serial("boot_application_tab_message", "GUI document tab: ");
            Format($"    movl {Address(view.TabIndexLabel)}, %eax");
            Line("    call boot_write_int");
            Line("    movb $10, %al");
            Line("    call boot_write_byte");
            Line("    jmp boot_view_press_complete");

            string focusEntered = TabControlLabel(view, 0, "focus_entered");
            Line($"{TabControlLabel(view, 0, "focus_document")}:");
            if (view.HasEditorCommands && document.Field.Multiline)
            {
                FocusEditorDocument(view);
                Format($"    movl ${view.Id}, {Address("boot_gui_document_pointer_capture")}");
                EmitEditorDocumentPointer(view, document, extend: false);
                EmitEditorDocumentRedraw(view, document);
                Line("    jmp boot_view_press_complete");
            }
            else
            {
                Format($"    movl $0, {Address(view.EditingPathLabel)}");
                if (view.PathField is not null)
                    Format($"    jmp {focusEntered}");
            }
            if (view.PathField is not null)
            {
                Line($"{TabControlLabel(view, 0, "focus_path")}:");
                Format($"    movl $1, {Address(view.EditingPathLabel)}");
                Line($"{focusEntered}:");
            }
            Format($"    call {view.SelectedContextLabel}");
            Line("    call boot_gui_edit_select_context");
            Format($"    movl $1, {Address("boot_gui_edit_focused")}");
            Format($"    call {view.RedrawFieldLabel}");
            if (view.PathField is not null)
                Format($"    call {view.RedrawPathFieldLabel}");
            Line("    jmp boot_view_press_complete");

            Line($"{TabControlLabel(view, 0, "redraw_selected")}:");
            if (view.PathField is not null)
            {
                Format($"    cmpl $0, {Address(view.EditingPathLabel)}");
                Format($"    jne {view.RedrawPathFieldLabel}");
            }
            Format($"    jmp {view.RedrawFieldLabel}");

            EmitTabContextSelectors(view);
            EmitTabbedFieldPainter(document, view.DrawFieldLabel, view.RawDrawFieldLabel, view.RedrawFieldLabel,
                view.DocumentContextLabel, view.Anchor);
            if (view.PathField is { } path)
                EmitTabbedFieldPainter(path, view.DrawPathFieldLabel, view.RawDrawPathFieldLabel, view.RedrawPathFieldLabel,
                    view.PathContextLabel, view.Anchor);
            if (view.HasManagedTabs)
                EmitManagedTabActions(view);
        }

        private bool HasEditorPointerSelection => applicationViews.Any(view => view.HasEditorCommands);

        private void EmitEditorDocumentPointerRelease()
        {
            if (HasEditorPointerSelection)
                Format($"    movl $0, {Address("boot_gui_document_pointer_capture")}");
        }

        private void EmitEditorDocumentPointerMotion()
        {
            foreach (ApplicationView view in applicationViews.Where(candidate => candidate.HasEditorCommands))
            {
                if (view.InputField is not { Field.Multiline: true } document)
                    continue;

                string next = TabControlLabel(view, 0, "pointer_next");
                string cancel = TabControlLabel(view, 0, "pointer_cancel");
                Format($"    cmpl ${view.Id}, {Address("boot_gui_document_pointer_capture")}");
                Format($"    jne {next}");
                Format($"    cmpl ${view.Id}, {Address("boot_application_active")}");
                Format($"    jne {cancel}");
                Format($"    cmpl $0, {Address("boot_gui_edit_focused")}");
                Format($"    je {cancel}");
                Format($"    cmpl $0, {Address(view.ManagedPendingLabel)}");
                Format($"    jne {cancel}");
                Format($"    cmpl $0, {Address(view.EditorMenuLabel)}");
                Format($"    jne {cancel}");
                Format($"    cmpl $0, {Address("boot_file_picker_mode")}");
                Format($"    jne {cancel}");
                Format($"    cmpl $0, {Address("boot_gui_notepad_dialog_active")}");
                Format($"    jne {cancel}");
                EmitEditorDocumentPointer(view, document, extend: true);
                Line("    testl %eax, %eax");
                Line("    jz .Lview_pointer_move_complete");
                EmitEditorDocumentRedraw(view, document);
                Line("    jmp .Lview_pointer_move_complete");
                Line($"{cancel}:");
                EmitEditorDocumentPointerRelease();
                Line($"{next}:");
            }
        }

        private void EmitEditorDocumentPointer(ApplicationView view, FieldPlacement document, bool extend)
        {
            int rows = (document.Bounds.Height - 2 * document.Field.Inset) / (document.Scale * CellHeight);
            (string? xOrigin, string? yOrigin) = AnchorOrigin(view.Anchor);
            EmitLoadWindowPointer();
            if (xOrigin is not null)
                Format($"    subl {Address(xOrigin)}, %eax");
            if (yOrigin is not null)
                Format($"    subl {Address(yOrigin)}, %edx");
            Format($"    subl ${document.Bounds.X + document.Field.Inset}, %eax");
            Format($"    subl ${document.Bounds.Y + document.Field.Inset}, %edx");
            Push(document.Field.LetterSpacing, rows, document.Field.Columns, document.Scale, extend ? 1 : 0);
            Line("    pushl %edx");
            Line("    pushl %eax");
            Line("    call boot_gui_document_pointer");
            Line("    addl $28, %esp");
        }

        private void EmitTabContextSelectors(ApplicationView view)
        {
            Line($"{view.SelectedContextLabel}:");
            if (view.PathField is not null)
            {
                Format($"    cmpl $0, {Address(view.EditingPathLabel)}");
                Format($"    jne {view.PathContextLabel}");
            }
            EmitSelector(view.DocumentContextLabel, view.DocumentStateTableLabel);
            if (view.HasPathState)
                EmitSelector(view.PathContextLabel, view.PathStateTableLabel);

            void EmitSelector(string label, string table)
            {
                Line($"{label}:");
                Format($"    movl {Address(view.TabIndexLabel)}, %eax");
                Format($"    movl {Address(table)} - 4(,%eax,4), %eax");
                Line("    ret");
            }
        }

        private void EmitTabbedFieldPainter(FieldPlacement field, string painter, string rawPainter, string redraw,
            string context, ScreenAnchor anchor)
        {
            Line($"{painter}:");
            EmitPinContext(context);
            Format($"    call {rawPainter}");
            EmitUnpinContext();
            Line("    ret");
            EmitFieldPainter(field, rawPainter);
            EmitRedrawField(field, redraw, painter, anchor);
        }

        private void EmitApplicationTabsData(ApplicationView view)
        {
            Line(".balign 4");
            Line($"{view.TabIndexLabel}:");
            Line("    .long 1");
            Line($"{view.EditingPathLabel}:");
            Line("    .long 0");
            EmitContextTable(view.DocumentStateTableLabel, isPath: false);
            if (view.HasPathState)
                EmitContextTable(view.PathStateTableLabel, isPath: true);
            for (int tab = 1; tab <= view.Tabs.Count; tab++)
            {
                EmitApplicationEditState(view.TabStateLabel(tab, path: false));
                if (view.HasPathState)
                    EmitApplicationEditState(view.TabStateLabel(tab, path: true));
            }
            if (view.HasManagedTabs)
                EmitManagedTabData(view);
            if (view.HasEditorCommands)
                EmitEditorMenuData(view);
            EmitEditorSessionData(view);

            void EmitContextTable(string label, bool isPath)
            {
                Line($"{label}:");
                for (int tab = 1; tab <= view.Tabs.Count; tab++)
                    Format($"    .long {Address(view.TabStateLabel(tab, isPath))}");
            }
        }

        private static string TabControlLabel(ApplicationView view, int tab, string name) =>
            FormattableString.Invariant($"boot_application_{view.Id}_tab_{tab}_{name}");
    }
}
