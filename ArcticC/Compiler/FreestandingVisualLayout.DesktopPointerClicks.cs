namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int DesktopDoubleClickTicks = 50;
        private const int DesktopDoubleClickDistance = 6;
        private const string DesktopPressSerial = "boot_desktop_pointer_press_serial";
        private bool HasDesktopClickTracking => desktopFileGrid is not null || desktopShortcutLayouts.Count != 0;

        private void EmitDesktopPointerPress()
        {
            if (HasDesktopClickTracking)
                Format($"    incl {Address(DesktopPressSerial)}");
        }

        private void EmitDesktopClickHandling()
        {
            if (!HasDesktopClickTracking)
                return;

            Line($$"""
                .set DESKTOP_PRESS_SERIAL, {{Address(DesktopPressSerial)}}
                .set DESKTOP_DOUBLE_CLICK_TICKS, {{DesktopDoubleClickTicks}}
                .set DESKTOP_DOUBLE_CLICK_DISTANCE, {{DesktopDoubleClickDistance}}
                .set DESKTOP_CLICK_SERIAL, 0
                .set DESKTOP_CLICK_TICK, 4
                .set DESKTOP_CLICK_X, 8
                .set DESKTOP_CLICK_Y, 12

                # EAX points to the stamp from a press on the same item.
                boot_desktop_click_is_double:
                    pushl %ebx
                    movl %eax, %ebx
                    movl DESKTOP_PRESS_SERIAL, %eax
                    decl %eax
                    cmpl DESKTOP_CLICK_SERIAL(%ebx), %eax
                    jne .Ldesktop_click_single
                    call boot_get_ticks
                    subl DESKTOP_CLICK_TICK(%ebx), %eax
                    cmpl $DESKTOP_DOUBLE_CLICK_TICKS, %eax
                    ja .Ldesktop_click_single
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    subl DESKTOP_CLICK_X(%ebx), %eax
                    addl $DESKTOP_DOUBLE_CLICK_DISTANCE, %eax
                    cmpl $(2 * DESKTOP_DOUBLE_CLICK_DISTANCE), %eax
                    ja .Ldesktop_click_single
                    movl {{Address("boot_gui_mouse_y")}}, %eax
                    subl DESKTOP_CLICK_Y(%ebx), %eax
                    addl $DESKTOP_DOUBLE_CLICK_DISTANCE, %eax
                    cmpl $(2 * DESKTOP_DOUBLE_CLICK_DISTANCE), %eax
                    ja .Ldesktop_click_single
                    movl $1, %eax
                    popl %ebx
                    ret
                .Ldesktop_click_single:
                    xorl %eax, %eax
                    popl %ebx
                    ret

                boot_desktop_click_record:
                    pushl %ebx
                    movl %eax, %ebx
                    call boot_get_ticks
                    movl %eax, DESKTOP_CLICK_TICK(%ebx)
                    movl DESKTOP_PRESS_SERIAL, %eax
                    movl %eax, DESKTOP_CLICK_SERIAL(%ebx)
                    movl {{Address("boot_gui_mouse_x")}}, %eax
                    movl %eax, DESKTOP_CLICK_X(%ebx)
                    movl {{Address("boot_gui_mouse_y")}}, %eax
                    movl %eax, DESKTOP_CLICK_Y(%ebx)
                    popl %ebx
                    ret

                .balign 4
                {{DesktopPressSerial}}: .long 0
                """);
        }
    }
}
