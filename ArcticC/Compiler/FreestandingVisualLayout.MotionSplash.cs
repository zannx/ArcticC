namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int BootMotionFrameBytes = 8 * sizeof(int);
        private const int BootMotionHoldTicks = 35;

        private string EmitMotionSplash(Widget splash, BootMedia media)
        {
            int spriteBytes = checked(media.Width * media.Height * sizeof(int));
            Bounds[] dirtyBounds = ComputeMotionDirtyBounds(media);
            int patchBytes = dirtyBounds.Max(bounds => checked(bounds.Width * bounds.Height * sizeof(int)));

            EmitBootMediaShow(patchBytes);
            EmitMotionSplashPlayback(splash);
            EmitBootMediaWait();

            Line("boot_media_paint_screen:");
            Line("    call boot_media_paint_background");
            Line("    pushl %edi");
            Format($"    movl ${Address("boot_media_motion_frames")}, %edi");
            Line("    call boot_media_paint_motion_frame");
            Line("    popl %edi");
            FinishBootMediaPaint();

            Line("boot_media_paint_background:");
            PaintBootMediaBackground(splash, media.HasBackground);
            Line("    ret");

            Line("boot_media_paint_motion_frame:");
            Format($"    movl ${Address("boot_media_frames")}, %eax");
            Line("    addl 12(%edi), %eax");
            Line("    pushl %eax");
            Push(media.Height, media.Width);
            Line("    pushl 8(%edi)");
            Line("    pushl 4(%edi)");
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
            Line("    ret");

            EmitBootMediaOverlay(splash);
            EmitBootMediaPayload(media);
            Line(".balign 4");
            Line("boot_media_motion_frames:");
            for (int i = 0; i < media.MotionFrames.Count; i++)
            {
                BootMotionFrame frame = media.MotionFrames[i];
                Bounds dirty = dirtyBounds[i];
                int spriteOffset = checked(frame.Sprite * spriteBytes);
                Format($"    .long {frame.Tick}, {frame.X}, {frame.Y}, {spriteOffset}");
                Format($"    .long {dirty.X}, {dirty.Y}, {dirty.Width}, {dirty.Height}");
            }
            Line("boot_media_motion_end:");
            return output.ToString();
        }

        private void EmitMotionSplashPlayback(Widget splash)
        {
            Line("boot_gui_finish_boot_screen:");
            Format($"    cmpl $0, {Address("boot_gui_framebuffer")}");
            Line("    je boot_media_finish_done");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            EmitAction(splash.Design?.OnShown);
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    je boot_media_start_timer");
            Line("    call boot_media_paint_screen");
            Line("boot_media_start_timer:");
            Line("    call boot_get_ticks");
            Line("    movl %eax, %ebx");
            Format($"    movl $({Address("boot_media_motion_frames")} + {BootMotionFrameBytes}), %edi");
            Line("boot_media_next_frame:");
            Format($"    cmpl ${Address("boot_media_motion_end")}, %edi");
            Line("    je boot_media_hold_endpoint");
            Line("    movl %ebx, %esi");
            Line("    addl 0(%edi), %esi");
            Line("    call boot_media_wait_until");

            // Recompose only the bounding rectangle of the previous and current sprite.
            Line("    pushl 28(%edi)");
            Line("    pushl 24(%edi)");
            Format($"    movl {Address("boot_gui_center_y")}, %eax");
            Line("    addl 20(%edi), %eax");
            Line("    pushl %eax");
            Format($"    movl {Address("boot_gui_center_x")}, %eax");
            Line("    addl 16(%edi), %eax");
            Line("    pushl %eax");
            Line("    call boot_gui_update_begin");
            Line("    addl $16, %esp");
            Line("    call boot_media_paint_background");
            Line("    call boot_media_paint_motion_frame");
            Line("    call boot_media_paint_overlay");
            Line("    call boot_gui_update_end");
            Format($"    addl ${BootMotionFrameBytes}, %edi");
            Line("    jmp boot_media_next_frame");

            Line("boot_media_hold_endpoint:");
            Line("    call boot_get_ticks");
            Format($"    leal {BootMotionHoldTicks}(%eax), %esi");
            Line("    call boot_media_wait_until");
            SetOrigin(null, null);
            EmitAction(splash.Design?.OnReady);
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("boot_media_finish_done:");
            Line("    ret");
        }

        private static Bounds[] ComputeMotionDirtyBounds(BootMedia media)
        {
            var result = new Bounds[media.MotionFrames.Count];
            BootMotionFrame previous = media.MotionFrames[0];
            for (int i = 0; i < result.Length; i++)
            {
                BootMotionFrame current = media.MotionFrames[i];
                int left = Math.Min(previous.X, current.X);
                int top = Math.Min(previous.Y, current.Y);
                int right = Math.Max(previous.X, current.X) + media.Width;
                int bottom = Math.Max(previous.Y, current.Y) + media.Height;
                result[i] = new Bounds(left, top, right - left, bottom - top);
                previous = current;
            }
            return result;
        }
    }
}
