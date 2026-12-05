namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int WallpaperAnimationFrameTicks = 3;
        private const int WallpaperAnimationTicksPerSecond = 100;
        private const int WallpaperAnimationTickMask = 0x7fffffff;
        private const int WallpaperAnimationHalfClock = 0x40000000;
        private const string WallpaperAnimationFrame = "boot_wallpaper_animation_frame";
        private const string WallpaperAnimationNext = "boot_wallpaper_animation_next";

        private void DrawWallpaperAnimation() => Line("    call boot_wallpaper_animation_draw");

        private void EmitWallpaperAnimation(DesktopWallpaperAnimation animation)
        {
            var motion = animation.Motion;
            int interval = checked(motion.IntervalSeconds * WallpaperAnimationTicksPerSecond);
            int duration = (motion.DurationMs + 9) / 10;
            updateBufferBytes = Math.Max(updateBufferBytes, checked(motion.Width * motion.Height * sizeof(int)));
            string sprite = RegisterWidgetImage(new WidgetImage(motion.Width, motion.Height, animation.Pixels));

            EmitWallpaperAnimationSchedule(interval, duration);
            EmitWallpaperAnimationRepaint(motion.Width, motion.Height);
            EmitWallpaperAnimationPosition(animation, Math.Max(1, duration - 1));
            Format($$"""
                boot_wallpaper_animation_draw:
                    movl {{Address(WallpaperAnimationFrame)}}, %eax
                    testl %eax, %eax
                    js .Lwallpaper_animation_draw_done
                    call .Lwallpaper_animation_position
                    pushl ${{Address(sprite)}}
                    pushl ${{motion.Height}}
                    pushl ${{motion.Width}}
                    pushl %edx
                    pushl %eax
                    call boot_gui_draw_alpha_pixels
                    addl $20, %esp
                .Lwallpaper_animation_draw_done:
                    ret
                .balign 4
                {{WallpaperAnimationNext}}: .long 0
                {{WallpaperAnimationFrame}}: .long -1
                """);
        }

        private void EmitWallpaperAnimationSchedule(int interval, int duration)
        {
            // PIT ticks increment at 100 Hz and wrap from 0x7fffffff to zero.
            // Each deadline is within half that period, so differences tested
            // modulo the clock distinguish a due deadline from a future one.
            Format($$"""
                boot_wallpaper_animation_initialize:
                    call boot_get_ticks
                    addl ${{interval}}, %eax
                    andl ${{WallpaperAnimationTickMask}}, %eax
                    movl %eax, {{Address(WallpaperAnimationNext)}}
                    movl $-1, {{Address(WallpaperAnimationFrame)}}
                    ret

                boot_wallpaper_animation_poll:
                    call boot_get_ticks
                    movl %eax, %ecx
                    subl {{Address(WallpaperAnimationNext)}}, %eax
                    andl ${{WallpaperAnimationTickMask}}, %eax
                    cmpl ${{WallpaperAnimationHalfClock}}, %eax
                    jb .Lwallpaper_animation_start
                    movl {{Address(WallpaperAnimationFrame)}}, %edx
                    testl %edx, %edx
                    js .Lwallpaper_animation_poll_done
                    addl ${{interval}}, %eax
                    andl ${{WallpaperAnimationTickMask}}, %eax
                    cmpl ${{duration}}, %eax
                    jae .Lwallpaper_animation_hide
                    cmpl ${{duration - 1}}, %eax
                    je .Lwallpaper_animation_publish
                    movl %eax, %ecx
                    subl %edx, %ecx
                    cmpl ${{WallpaperAnimationFrameTicks}}, %ecx
                    jb .Lwallpaper_animation_poll_done
                    jmp .Lwallpaper_animation_publish

                .Lwallpaper_animation_start:
                    # Remainder is time since the last scheduled start. Skip a
                    # missed flight and keep its original recurring cadence.
                    pushl %ecx
                    xorl %edx, %edx
                    movl ${{interval}}, %ecx
                    divl %ecx
                    popl %eax
                    subl %edx, %eax
                    addl %ecx, %eax
                    andl ${{WallpaperAnimationTickMask}}, %eax
                    movl %eax, {{Address(WallpaperAnimationNext)}}
                    movl %edx, %eax
                    cmpl ${{duration}}, %eax
                    jb .Lwallpaper_animation_publish
                .Lwallpaper_animation_hide:
                    movl $-1, %eax
                .Lwallpaper_animation_publish:
                    movl {{Address(WallpaperAnimationFrame)}}, %ecx
                    cmpl %ecx, %eax
                    je .Lwallpaper_animation_poll_done
                    movl %eax, {{Address(WallpaperAnimationFrame)}}
                """);

            if (hasTerminal)
            {
                Format($"    cmpl $0, {Address("boot_shell_settings_open")}");
                Line("    jne .Lwallpaper_animation_poll_done");
            }
            if (ContextDesktopEnabled)
            {
                Format($"    cmpl $0, {Address(ContextWallpaperLabel)}");
                Line("    jne .Lwallpaper_animation_poll_done");
            }
            Line("    movl %ecx, %eax");
            Line("    jmp .Lwallpaper_animation_redraw");
            Line(".Lwallpaper_animation_poll_done:");
            Line("    ret");
        }

        private void EmitWallpaperAnimationRepaint(int width, int height)
        {
            // EAX is the old frame; the global holds the new frame. Recompose
            // affected rectangles from the entire desktop so open windows,
            // text, and other overlays stay above the sprite.
            Format($$"""
                .Lwallpaper_animation_redraw:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl %eax, %esi
                    testl %esi, %esi
                    js .Lwallpaper_animation_new_frame
                    call .Lwallpaper_animation_position
                    movl %eax, %ebx
                    movl %edx, %edi
                .Lwallpaper_animation_new_frame:
                    movl {{Address(WallpaperAnimationFrame)}}, %eax
                    testl %eax, %eax
                    js .Lwallpaper_animation_erase
                    call .Lwallpaper_animation_position
                    testl %esi, %esi
                    js .Lwallpaper_animation_paint_new
                    cmpl %eax, %ebx
                    jne .Lwallpaper_animation_both_regions
                    cmpl %edx, %edi
                    je .Lwallpaper_animation_redraw_done
                .Lwallpaper_animation_both_regions:
                    pushl %eax
                    pushl %edx
                    movl %ebx, %eax
                    movl %edi, %edx
                    call .Lwallpaper_animation_repaint_region
                    popl %edx
                    popl %eax
                .Lwallpaper_animation_paint_new:
                    call .Lwallpaper_animation_repaint_region
                    jmp .Lwallpaper_animation_restore_cursor
                .Lwallpaper_animation_erase:
                    movl %ebx, %eax
                    movl %edi, %edx
                    call .Lwallpaper_animation_repaint_region
                .Lwallpaper_animation_restore_cursor:
                    # A patch uncovers the pointer only if it intersects the
                    # saved cursor area. Leave an unaffected cursor untouched.
                    cmpl $0, {{Address("boot_gui_cursor_screen")}}
                    jne .Lwallpaper_animation_redraw_done
                    call boot_view_draw_cursor
                .Lwallpaper_animation_redraw_done:
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                .Lwallpaper_animation_repaint_region:
                    # EAX X, EDX Y. Intersect the sprite with the screen before
                    # giving the update buffer a physical destination rectangle.
                    leal {{height}}(%edx), %ecx
                    cmpl {{Address("boot_gui_height")}}, %ecx
                    cmovg {{Address("boot_gui_height")}}, %ecx
                    testl %edx, %edx
                    jns .Lwallpaper_animation_region_top
                    xorl %edx, %edx
                .Lwallpaper_animation_region_top:
                    subl %edx, %ecx
                    jle .Lwallpaper_animation_region_done
                    pushl %ecx
                    leal {{width}}(%eax), %ecx
                    cmpl {{Address("boot_gui_width")}}, %ecx
                    cmovg {{Address("boot_gui_width")}}, %ecx
                    testl %eax, %eax
                    jns .Lwallpaper_animation_region_left
                    xorl %eax, %eax
                .Lwallpaper_animation_region_left:
                    subl %eax, %ecx
                    jle .Lwallpaper_animation_no_region_width
                    pushl %ecx
                    pushl %edx
                    pushl %eax
                    call boot_gui_update_begin
                    addl $16, %esp
                    call boot_view_paint_scene
                    jmp boot_gui_update_end
                .Lwallpaper_animation_no_region_width:
                    addl $4, %esp
                .Lwallpaper_animation_region_done:
                    ret
                """);
        }

        private void EmitWallpaperAnimationPosition(DesktopWallpaperAnimation animation, int lastFrame)
        {
            var motion = animation.Motion;
            int canvasWidth = animation.CanvasWidth;
            int canvasHeight = animation.CanvasHeight;
            // Interpolate in authored coordinates, then map onto the active
            // display. The sprite has a fixed pixel size; only its path scales.
            Format($$"""
                .Lwallpaper_animation_position:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl %eax, %ebx
                    imull ${{motion.ToX - motion.X}}, %eax
                    cltd
                    movl ${{lastFrame}}, %ecx
                    idivl %ecx
                    addl ${{motion.X}}, %eax
                    movl %eax, %esi
                    movl %ebx, %eax
                    imull ${{motion.ToY - motion.Y}}, %eax
                    cltd
                    idivl %ecx
                    addl ${{motion.Y}}, %eax
                    movl %eax, %edi
                """);
            if (animation.Cover)
            {
                Format($$"""
                        movl {{Address("boot_gui_width")}}, %eax
                        imull ${{canvasHeight}}, %eax
                        movl {{Address("boot_gui_height")}}, %ecx
                        imull ${{canvasWidth}}, %ecx
                        cmpl %ecx, %eax
                        jge .Lwallpaper_animation_cover_width
                    """);
                CenterAndScale("%esi", "boot_gui_width", canvasWidth, "boot_gui_height", canvasHeight);
                Line("    movl %eax, %esi");
                Scale("%edi", "boot_gui_height", canvasHeight);
                Line("    jmp .Lwallpaper_animation_position_done");
                Line(".Lwallpaper_animation_cover_width:");
                Scale("%esi", "boot_gui_width", canvasWidth);
                Line("    movl %eax, %esi");
                CenterAndScale("%edi", "boot_gui_height", canvasHeight, "boot_gui_width", canvasWidth);
                Line(".Lwallpaper_animation_position_done:");
            }
            else
            {
                Scale("%esi", "boot_gui_width", canvasWidth);
                Line("    movl %eax, %esi");
                Scale("%edi", "boot_gui_height", canvasHeight);
            }
            Line("    movl %eax, %edx");
            Line("    movl %esi, %eax");
            Line("    popl %edi");
            Line("    popl %esi");
            Line("    popl %ebx");
            Line("    ret");

            void Scale(string coordinate, string dimension, int canvasSize)
            {
                Format($"    movl {coordinate}, %eax");
                Format($"    imull {Address(dimension)}, %eax");
                DivideBy(canvasSize);
            }

            void CenterAndScale(string coordinate, string dimension, int canvasSize, string coverDimension, int coverSize)
            {
                // Center in that axis using the other axis' cover scale:
                // (2*point-canvas)*scale/2 + screen/2, in one signed division.
                Format($"    leal -{canvasSize}(,{coordinate},2), %eax");
                Format($"    imull {Address(coverDimension)}, %eax");
                Format($"    movl {Address(dimension)}, %ecx");
                Format($"    imull ${coverSize}, %ecx");
                Line("    addl %ecx, %eax");
                DivideBy(2 * coverSize);
            }

            void DivideBy(int divisor)
            {
                Line("    cltd");
                Format($"    movl ${divisor}, %ecx");
                Line("    idivl %ecx");
            }
        }
    }
}
