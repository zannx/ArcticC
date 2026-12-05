namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int StarRadius = 18;
        private const int StarExtent = StarRadius + 2;
        private const int DefaultStarOutline = 0xFFFFFF;
        private const int LaunchDelayTicks = 18;
        private const int FlightFrameTicks = 3;
        private const int FlightFrameCount = 43;
        private const int LandingHoldTicks = 54;

        internal string EmitIllustratedSplash(Widget splash, BootArtwork artwork)
        {
            SplashFrame[] frames = BuildFlightFrames(artwork);
            int patchBytes = frames.Max(frame => frame.Dirty.Width * frame.Dirty.Height * sizeof(int));
            int captionX = Math.Clamp(artwork.StarX - splash.Width / 2, 0, ScreenWidth - splash.Width);
            int captionY = Math.Clamp(artwork.StarY + 80, 0, ScreenHeight - splash.Height);
            int background = ReadUiColor(splash.Design?.Background) ?? 0x000000;
            int accent = ReadUiColor(splash.Design?.Accent) ?? DefaultStarOutline;

            Line(".section .text");
            Line(".code32");
            Line(".p2align 2");
            Line("boot_gui_show_boot_screen:");
            Line("    pushl %esi");
            Line("    call boot_gui_init");
            Line("    testl %eax, %eax");
            Line("    jz boot_splash_show_done");
            Push(patchBytes);
            Line("    call boot_gui_update_init");
            Line("    addl $4, %esp");
            Line("    call boot_splash_paint_screen");
            Serial("boot_splash_shown_text", BootScreenMessage);
            Line("boot_splash_show_done:");
            Line("    popl %esi");
            Line("    ret");

            EmitStarFlight(splash.Design?.OnShown, splash.Design?.OnReady);

            Line("boot_splash_paint_screen:");
            DrawScreenBackground(background);
            Line("    call boot_splash_paint_background");
            SetOrigin(null, null);
            Format($"    movl $0, {Address("boot_gui_display_repaint")}");
            Line("    ret");

            Line("boot_splash_paint_background:");
            SetOrigin("boot_gui_center_x", "boot_gui_extra_y");
            Format($"    pushl ${Address("boot_splash_artwork")}");
            Line("    call boot_gui_draw_grayscale");
            Line("    addl $4, %esp");
            foreach (int x in new[] { artwork.StarX - 40, artwork.StarX + 40 })
            {
                Format($"    movl ${x}, %eax");
                Format($"    movl ${artwork.StarY - 64}, %edx");
                Line("    call boot_splash_draw_star");
            }
            DrawWidget(splash, captionX, captionY);
            Line("    ret");

            EmitStarOutline(accent);
            EmitText("boot_splash_shown_text", BootScreenMessage);
            foreach ((string text, string label) in textLabels)
                EmitText(label, text);

            Line(".balign 4");
            Line("boot_splash_frames:");
            foreach (SplashFrame frame in frames)
                Format($"    .long {frame.X}, {frame.Y}, {frame.Dirty.X}, {frame.Dirty.Y}, {frame.Dirty.Width}, {frame.Dirty.Height}");
            Line("boot_splash_artwork:");
            Format($"    .incbin \"{BootArtwork.PayloadFile}\"");
            return output.ToString();
        }

        private void EmitStarFlight(string? onShown, string? onReady)
        {
            Line("boot_gui_finish_boot_screen:");
            Format($"    cmpl $0, {Address("boot_gui_framebuffer")}");
            Line("    je boot_splash_finish_done");
            Line("    pushl %ebx");
            Line("    pushl %esi");
            Line("    pushl %edi");
            EmitAction(onShown);
            Format($"    cmpl $0, {Address("boot_gui_display_repaint")}");
            Line("    je boot_splash_start_flight");
            Line("    call boot_splash_paint_screen");
            Line("boot_splash_start_flight:");
            Line("    call boot_get_ticks");
            Format($"    leal {LaunchDelayTicks}(%eax), %esi");
            Line("    xorl %ebx, %ebx");
            Line("boot_splash_next_frame:");
            Line("    call boot_splash_wait_until");
            Line("    imull $24, %ebx, %edi");
            Format($"    addl ${Address("boot_splash_frames")}, %edi");
            Line("    pushl 20(%edi)");
            Line("    pushl 16(%edi)");
            Format($"    movl {Address("boot_gui_extra_y")}, %eax");
            Line("    addl 12(%edi), %eax");
            Line("    pushl %eax");
            Format($"    movl {Address("boot_gui_center_x")}, %eax");
            Line("    addl 8(%edi), %eax");
            Line("    pushl %eax");
            Line("    call boot_gui_update_begin");
            Line("    addl $16, %esp");
            Line("    call boot_splash_paint_background");
            Line("    movl 0(%edi), %eax");
            Line("    movl 4(%edi), %edx");
            Line("    call boot_splash_draw_star");
            Line("    call boot_gui_update_end");
            Line("    incl %ebx");
            Format($"    cmpl ${FlightFrameCount}, %ebx");
            Line("    je boot_splash_hold");
            Format($"    addl ${FlightFrameTicks}, %esi");
            Line("    jmp boot_splash_next_frame");
            Line("boot_splash_hold:");
            Format($"    addl ${LandingHoldTicks}, %esi");
            Line("    call boot_splash_wait_until");
            SetOrigin(null, null);
            EmitAction(onReady);
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("boot_splash_finish_done:");
            Line("    ret");

            Line("boot_splash_wait_until:");
            Line("    call boot_get_ticks");
            Line("    subl %esi, %eax");
            Line("    jns boot_splash_reached_tick");
            Line("    hlt");
            Line("    jmp boot_splash_wait_until");
            Line("boot_splash_reached_tick:");
            Line("    ret");
        }

        private static SplashFrame[] BuildFlightFrames(BootArtwork artwork)
        {
            const int arcHeight = 64;
            var frames = new SplashFrame[FlightFrameCount];
            int previousX = artwork.MouthX;
            int previousY = artwork.MouthY;
            for (int frame = 0; frame < frames.Length; frame++)
            {
                double time = (double)frame / (frames.Length - 1);
                double progress = time * time * (3 - 2 * time);
                double arc = 4 * arcHeight * progress * (1 - progress);
                int x = (int)Math.Round(artwork.MouthX + (artwork.StarX - artwork.MouthX) * progress);
                int y = Math.Clamp((int)Math.Round(artwork.MouthY + (artwork.StarY - artwork.MouthY) * progress - arc),
                    0, ScreenHeight - 1);
                int left = Math.Max(0, Math.Min(previousX, x) - StarExtent);
                int right = Math.Min(ScreenWidth, Math.Max(previousX, x) + StarExtent + 1);
                int top = Math.Max(0, Math.Min(previousY, y) - StarExtent);
                int bottom = Math.Min(ScreenHeight, Math.Max(previousY, y) + StarExtent + 1);
                frames[frame] = new SplashFrame(x, y, new Bounds(left, top, right - left, bottom - top));
                previousX = x;
                previousY = y;
            }
            return frames;
        }

        private void EmitStarOutline(int foreground)
        {
            var vertices = new (double X, double Y)[12];
            for (int corner = 0; corner < vertices.Length; corner++)
            {
                double angle = (corner - 3) * Math.PI / 6;
                double radius = corner % 2 == 0 ? StarRadius : StarRadius * 0.53;
                vertices[corner] = (radius * Math.Cos(angle), radius * Math.Sin(angle));
            }

            Line("boot_splash_draw_star:");
            Line("    pushl %ebx");
            Line("    pushl %edi");
            Line("    movl %eax, %ebx");
            Line("    movl %edx, %edi");
            for (int row = -StarExtent; row <= StarExtent; row++)
            {
                int column = -StarExtent;
                while (column <= StarExtent)
                {
                    if (!OnStarOutline(vertices, column, row))
                    {
                        column++;
                        continue;
                    }

                    int start = column++;
                    while (column <= StarExtent && OnStarOutline(vertices, column, row))
                        column++;

                    Push(foreground, 1, column - start);
                    Format($"    leal {row}(%edi), %eax");
                    Line("    pushl %eax");
                    Format($"    leal {start}(%ebx), %eax");
                    Line("    pushl %eax");
                    Line("    call boot_gui_fill");
                    Line("    addl $20, %esp");
                }
            }
            Line("    popl %edi");
            Line("    popl %ebx");
            Line("    ret");
        }

        private static bool OnStarOutline((double X, double Y)[] vertices, int x, int y)
        {
            const double halfStrokeWidth = 1.1;
            for (int corner = 0; corner < vertices.Length; corner++)
            {
                (double x0, double y0) = vertices[corner];
                (double x1, double y1) = vertices[(corner + 1) % vertices.Length];
                double dx = x1 - x0;
                double dy = y1 - y0;
                double projection = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / (dx * dx + dy * dy), 0, 1);
                double offsetX = x - (x0 + projection * dx);
                double offsetY = y - (y0 + projection * dy);
                if (offsetX * offsetX + offsetY * offsetY <= halfStrokeWidth * halfStrokeWidth)
                    return true;
            }
            return false;
        }

        private readonly record struct SplashFrame(int X, int Y, Bounds Dirty);
    }
}
