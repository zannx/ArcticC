namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string DesktopShortcutReleaseAck = "boot_desktop_shortcut_release_ack";

        private void EmitViewShortcutReleaseDispatch()
        {
            // Mouse release can activate a shortcut. Keep other input events
            // intact when the release only ends a drag or single click.
            Line("    pushl %eax");
            Line("    pushl %edx");
            Line("    call boot_desktop_shortcut_release");
            Line("    testl %eax, %eax");
            Line("    jz .Lview_shortcut_release_done");
            Line("    addl $8, %esp");
            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Format($"    movl $1, {Address(DesktopShortcutReleaseAck)}");
            Line(".endif");
            Line("    jmp boot_desktop_shortcut_open");
            Line(".Lview_shortcut_release_done:");
            Line("    popl %edx");
            Line("    popl %eax");
        }

        private void EmitViewPressAck()
        {
            if (desktopShortcutLayouts.Count == 0)
            {
                EmitInputAck('P');
                return;
            }

            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line("    movb $'P', %al");
            Format($"    cmpl $0, {Address(DesktopShortcutReleaseAck)}");
            Line("    je .Lview_pointer_ack");
            Format($"    movl $0, {Address(DesktopShortcutReleaseAck)}");
            Line("    movb $'R', %al");
            Line(".Lview_pointer_ack:");
            Line("    call boot_view_input_ack");
            Line(".endif");
        }

        private void EmitDesktopShortcutInputData()
        {
            if (desktopShortcutLayouts.Count == 0)
                return;

            Line(".ifdef ARCTICC_BOOT_INPUT_ACK");
            Line(".balign 4");
            Format($"{DesktopShortcutReleaseAck}: .long 0");
            Line(".endif");
        }
    }
}
