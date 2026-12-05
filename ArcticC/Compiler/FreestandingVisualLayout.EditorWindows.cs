using System.Text;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal string EditorWindowUsedLabel => Label("editor_window_used", Id);
        internal string EditorNewWindowLabel => Label("editor_new_window", Id);
    }

    private sealed partial class AssemblyOutput
    {
        private const string EditorWindowLimitFeedback = "Dosežena je omejitev oken.";
        private const string EditorWindowLimitSerial = "GUI editor window limit reached\n";

        private void PrepareEditorWindowClones()
        {
            foreach (ApplicationView original in applicationViews.Where(view => view.EditorWindowCount > 1).ToArray())
            {
                if (!original.IsManagedWindow || ContainsSingleton(original.Screen.Window))
                    throw new NativeCompilationException($"{original.Screen.Route}: EditorWindows requires a standalone document Form without shared application widgets.");

                Widget window = original.Screen.Window;
                for (int ordinal = 1; ordinal < original.EditorWindowCount; ordinal++)
                {
                    string title = FormattableString.Invariant($"{window.Caption?.Prefix ?? "Beležka"} {ordinal + 1}");
                    Caption caption = new(title, string.Empty, TextWidth(title.Length, window.Scale, window.LetterSpacing), Binding: null);
                    ApplicationScreen screen = original.Screen with { Window = window with { Caption = caption } };
                    applicationViews.Add(new ApplicationView(applicationViews.Count + 1, screen, original.Bounds, ordinal));
                }
            }

            static bool ContainsSingleton(Widget widget) =>
                widget.Design?.Kind is ArcticC.Projects.VisualWidgetKind.FileExplorer or ArcticC.Projects.VisualWidgetKind.PixelCanvas
                    or ArcticC.Projects.VisualWidgetKind.InstalledApps or ArcticC.Projects.VisualWidgetKind.WifiNetworks ||
                    widget.Children.Any(ContainsSingleton);
        }

        private void EmitEditorWindowData(ApplicationView view)
        {
            if (view.EditorWindowCount == 1)
                return;
            Line(".balign 4");
            Line($"{view.EditorWindowUsedLabel}: .long 0");
            EmitText(Label(view, "window_opened_text"), WindowOpenedMessage(view));
            EmitText(Label(view, "window_limit_text"), EditorWindowLimitSerial);
            Line(".balign 4");
            string feedback = Label(view, "window_limit_feedback");
            Format($"{feedback}: .long {Encoding.UTF8.GetByteCount(EditorWindowLimitFeedback)}");
            EmitText(feedback + "_bytes", EditorWindowLimitFeedback);
        }

        private void EmitEditorNewWindowAction(ApplicationView view)
        {
            ApplicationView[] slots = applicationViews.Where(candidate => candidate != view &&
                ApplicationPathComparer.Equals(candidate.Screen.Route, view.Screen.Route)).ToArray();

            Line($"{view.EditorNewWindowLabel}:");
            // Prefer a never-used empty slot. A restored dirty draft can exist
            // in a closed slot even before its first open since boot.
            foreach (ApplicationView candidate in slots)
            {
                string next = Label(view, $"window_try_used_{candidate.Id}");
                Format($"    cmpl $0, {Address(candidate.EditorWindowUsedLabel)}");
                Format($"    jne {next}");
                Format($"    cmpl $0, {Address(candidate.ManagedDirtyLabel)}");
                Format($"    jne {next}");
                EmitFindClosedSlot(candidate);
                Line($"{next}:");
            }

            // Reuse a closed window in place. Its tabs, paths, caret and
            // unsaved changes belong to that slot until the user closes them.
            foreach (ApplicationView candidate in slots)
                EmitFindClosedSlot(candidate);

            EmitManagedFeedback(view, Label(view, "window_limit_feedback"));
            Serial(Label(view, "window_limit_text"), EditorWindowLimitSerial);
            Line("    jmp boot_view_redraw_scene");

            foreach (ApplicationView candidate in slots)
            {
                Line($"{Label(view, $"window_open_{candidate.Id}")}:");
                EmitManagedWindowShow(candidate);
                FocusEditorDocument(candidate);
                Serial(Label(candidate, "window_opened_text"), WindowOpenedMessage(candidate));
                Line("    jmp boot_view_redraw_scene");
            }

            void EmitFindClosedSlot(ApplicationView candidate)
            {
                Format($"    movl ${candidate.Id}, %eax");
                Line("    call boot_app_window_is_open");
                Line("    testl %eax, %eax");
                Format($"    jz {Label(view, $"window_open_{candidate.Id}")}");
            }
        }

        private static string WindowOpenedMessage(ApplicationView view) =>
            FormattableString.Invariant($"GUI editor window opened: {view.EditorWindowOrdinal + 1}\n");
    }
}
