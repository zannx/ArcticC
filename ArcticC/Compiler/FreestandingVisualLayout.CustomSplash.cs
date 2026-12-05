namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int BootCaptionMargin = 24;
        private const int BootStillHoldTicks = 65;

        internal string EmitCustomSplash(Widget splash, BootMedia media)
        {
            if (media.MotionFrames.Count > 0)
                return EmitMotionSplash(splash, media);

            bool animated = media.FrameCount > 0;
            int patchBytes = checked(media.Width * media.Height * sizeof(int));

            EmitBootMediaShow(animated ? patchBytes : 0);
            EmitCustomSplashPlayback(splash, media, patchBytes);
            EmitBootMediaWait();

            Line("boot_media_paint_screen:");
            PaintBootMediaBackground(splash, media.HasBackground);
            if (animated)
            {
                Format($"    movl ${Address("boot_media_frames")}, %eax");
                Line("    call boot_media_paint_frame");
            }
            FinishBootMediaPaint();

            if (animated)
            {
                Line("boot_media_paint_frame:");
                Line("    pushl %eax");
                Push(media.Height, media.Width, media.Y, media.X);
                Line("    call boot_gui_draw_pixels");
                Line("    addl $20, %esp");
                Line("    ret");
            }

            EmitBootMediaOverlay(splash);
            EmitBootMediaPayload(media);
            return output.ToString();
        }

        private void EmitBootMediaShow(int patchBytes)
        {
            Line(".section .text");
            Line(".code32");
            Line(".p2align 2");
            Line("boot_gui_show_boot_screen:");
            Line("    pushl %esi");
            Line("    call boot_gui_init");
            Line("    testl %eax, %eax");
            Line("    jz boot_media_show_done");
            if (patchBytes > 0)
            {
                Push(patchBytes);
                Line("    call boot_gui_update_init");
                Line("    addl $4, %esp");
            }
            Line("    call boot_media_paint_screen");
            Serial("boot_media_shown_text", BootScreenMessage);
            Line("boot_media_show_done:");
            Line("    popl %esi");
            Line("    ret");
        }

        private void PaintBootMediaBackground(Widget splash, bool hasImage)
        {
            DrawScreenBackground(ReadUiColor(splash.Design?.Background) ?? 0x000000);
            SetOrigin("boot_gui_center_x", "boot_gui_center_y");
            if (hasImage)
            {
                Format($"    pushl ${Address("boot_media_payload")}");
                Push(ScreenHeight, ScreenWidth, 0, 0);
                Line("    call boot_gui_draw_pixels");
                Line("    addl $20, %esp");
            }
        }

        private void FinishBootMediaPaint()
        {
            Line("    call boot_media_paint_overlay");
            SetOrigin(null, null);
            Format($"    movl $0, {Address("boot_gui_display_repaint")}");
            Line("    ret");
        }

        private void EmitBootMediaOverlay(Widget splash)
        {
            Line("boot_media_paint_overlay:");
            if (splash.Caption is not null || splash.Children.Count != 0)
                DrawWidget(splash with { Background = null }, (ScreenWidth - splash.Width) / 2,
                    Math.Max(0, ScreenHeight - splash.Height - BootCaptionMargin));
            Line("    ret");
        }

        private void EmitBootMediaPayload(BootMedia media)
        {
            EmitText("boot_media_shown_text", BootScreenMessage);
            foreach ((string text, string label) in textLabels)
                EmitText(label, text);

            Line(".balign 4");
            Line("boot_media_payload:");
            Format($"    .incbin \"{BootMedia.PayloadFile}\"");
            if (media.FrameCount > 0 || media.MotionFrames.Count > 0)
            {
                int backgroundBytes = media.HasBackground ? ScreenWidth * ScreenHeight * sizeof(int) : 0;
                Format($".set boot_media_frames, boot_media_payload + {backgroundBytes}");
            }
        }

        private void EmitCustomSplashPlayback(Widget splash, BootMedia media, int patchBytes)
        {
            Line("boot_gui_finish_boot_screen:");
            Format($"    cmpl $0, {Address("boot_gui_framebuffer")}");
            Line("    je boot_media_finish_done");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            EmitAction(splash.Design?.OnShown);
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    je boot_media_start_timer");
            Line("    call boot_media_paint_screen");
            Line("boot_media_start_timer:");
            Line("    call boot_get_ticks");
            Line("    movl %eax, %esi");

            if (media.FrameCount > 0)
            {
                Line("    xorl %ebx, %ebx");
                Line("boot_media_hold_frame:");
                Format($"    addl ${media.FrameDelayTicks}, %esi");
                Line("    call boot_media_wait_until");
                Line("    incl %ebx");
                Format($"    cmpl ${media.FrameCount}, %ebx");
                Line("    je boot_media_playback_done");

                // Frame zero is already visible. Stage only the next frame and the intersecting overlay.
                Push(media.Height, media.Width);
                PushPosition(media.Y, "boot_gui_center_y");
                PushPosition(media.X, "boot_gui_center_x");
                Line("    call boot_gui_update_begin");
                Line("    addl $16, %esp");
                SetOrigin("boot_gui_center_x", "boot_gui_center_y");
                Format($"    imull ${patchBytes}, %ebx, %eax");
                Format($"    addl ${Address("boot_media_frames")}, %eax");
                Line("    call boot_media_paint_frame");
                Line("    call boot_media_paint_overlay");
                Line("    call boot_gui_update_end");
                Line("    jmp boot_media_hold_frame");
                Line("boot_media_playback_done:");
            }
            else
            {
                Format($"    addl ${BootStillHoldTicks}, %esi");
                Line("    call boot_media_wait_until");
            }

            SetOrigin(null, null);
            EmitAction(splash.Design?.OnReady);
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("boot_media_finish_done:");
            Line("    ret");
        }

        private void EmitBootMediaWait()
        {
            Line("boot_media_wait_until:");
            Line("    call boot_get_ticks");
            Line("    subl %esi, %eax");
            // The PIT counter wraps at 31 bits. Bit 30 is the sign of a short time difference.
            Line("    testl $0x40000000, %eax");
            Line("    je boot_media_reached_tick");
            Line("    hlt");
            Line("    jmp boot_media_wait_until");
            Line("boot_media_reached_tick:");
            Line("    ret");
        }
    }
}
