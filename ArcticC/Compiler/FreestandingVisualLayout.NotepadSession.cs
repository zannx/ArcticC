using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class ApplicationView
    {
        internal string EditorSessionPersistLabel => Label("editor_session_persist", Id);
        internal string EditorSessionDescriptorLabel => Label("editor_session_descriptor", Id);
        internal string EditorSessionOwnedLabel => Label("editor_session_owned", Id);
        internal string EditorSessionPathLabel => Label("editor_session_path", Id);
    }

    private sealed partial class AssemblyOutput
    {
        private const string EditorSessionRestoredMessage = "GUI document session restored: ";
        private IEnumerable<ApplicationView> EditorSessionViews => applicationViews.Where(view => view.HasEditorCommands);

        private void EmitEditorSessionRestore()
        {
            foreach (ApplicationView view in EditorSessionViews)
            {
                string next = $".Leditor_session_restore_next_{view.Id}";
                Format($"    movl ${Address(view.EditorSessionDescriptorLabel)}, %eax");
                Line("    call boot_gui_notepad_session_restore");
                Line("    testl %eax, %eax");
                Format($"    jz {next}");
                Serial("boot_application_editor_session_restored_text", EditorSessionRestoredMessage);
                Format($"    movl ${view.EditorWindowOrdinal}, %eax");
                EmitManagedSerialNumber();
                Line($"{next}:");
            }

            // Restore every draft window, then give the main window focus.
            foreach (ApplicationView view in EditorSessionViews.Where(view => view.IsManagedWindow)
                         .OrderByDescending(view => view.IsEditorWindowClone))
            {
                string next = $".Leditor_session_show_next_{view.Id}";
                Format($"    cmpl $0, {Address(view.EditorSessionOwnedLabel)}");
                Format($"    je {next}");
                EmitManagedWindowShow(view);
                Line($"{next}:");
            }
        }

        private void EmitEditorSessionActions(ApplicationView view)
        {
            if (!view.HasEditorCommands)
                return;

            Line($"{view.EditorSessionPersistLabel}:");
            Line("    pushfl");
            Line("    pushl %eax");
            Line("    pushl %ecx");
            Line("    pushl %edx");
            Format($"    movl ${Address(view.EditorSessionDescriptorLabel)}, %eax");
            Line("    call boot_gui_notepad_session_save");
            Line("    popl %edx");
            Line("    popl %ecx");
            Line("    popl %eax");
            Line("    popfl");
            Line("    ret");
        }

        private void EmitEditorSessionPersist(ApplicationView view)
        {
            if (view.HasEditorCommands)
                Format($"    call {view.EditorSessionPersistLabel}");
        }

        private void EmitEditorSessionData(ApplicationView view)
        {
            if (!view.HasEditorCommands)
                return;
            if (view == EditorSessionViews.First())
                EmitText("boot_application_editor_session_restored_text", EditorSessionRestoredMessage);

            // The route and instance ordinal stay stable when unrelated apps
            // are added or moved in the launcher. Store the identity in the
            // record as well as its path to detect unrelated guest entries.
            byte[] identity = SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant(
                $"{view.Screen.Route}#{view.EditorWindowOrdinal}")));
            uint low = BinaryPrimitives.ReadUInt32LittleEndian(identity);
            uint high = BinaryPrimitives.ReadUInt32LittleEndian(identity.AsSpan(sizeof(uint)));
            string path = "/sistem/nastavitve/.acnote-" + Convert.ToHexString(identity.AsSpan(0, 8)).ToLowerInvariant() + ".bin";

            Line(".balign 4");
            Line($"{view.EditorSessionOwnedLabel}:");
            Line("    .long 0");
            Line($"{view.EditorSessionDescriptorLabel}:");
            Format($"    .long 0x{low:x8}, 0x{high:x8}, {Address(view.EditorSessionPathLabel)}, {view.Tabs.Count}");
            Format($"    .long {Address(view.ManagedOpenLabel)}, {Address(view.ManagedDirtyLabel)}, {Address(view.TabIndexLabel)}");
            Format($"    .long {Address(view.DocumentStateTableLabel)}, {Address(view.PathStateTableLabel)}, {Address(view.EditorSessionOwnedLabel)}");
            Line($"{view.EditorSessionPathLabel}:");
            Format($"    .long {path.Length}");
            Line($"    .ascii \"{path}\"");
        }
    }
}
