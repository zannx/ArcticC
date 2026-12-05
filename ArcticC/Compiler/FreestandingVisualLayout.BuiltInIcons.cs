namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const int SystemIconSize = 24;
        private static readonly string[] RuntimeIconNames =
        [
            "action-back", "action-next", "action-launch", "action-remove", "action-confirm", "action-cancel",
            "apps", "calculator", "settings", "note",
        ];
        private readonly Dictionary<(string Name, int? Color, int Size), WidgetImage> builtInIcons = [];

        private WidgetImage GetBuiltInIcon(string name, int? color = null, int size = SystemIconSize)
        {
            if (builtInIcons.TryGetValue((name, color, size), out WidgetImage? icon))
                return icon;

            string asset = $"ArcticC.SystemTemplate.icons.{name}.png";
            using Stream source = typeof(FreestandingVisualLayout).Assembly.GetManifestResourceStream(asset)
                ?? throw new NativeCompilationException($"Missing ArcticC system icon '{name}'.");
            var png = new byte[checked((int)source.Length)];
            source.ReadExactly(png);
            icon = FitWidgetImage(BootPng.Decode(asset, png, maximumDimension: 64), size, size, enlarge: size > SystemIconSize);
            if (color is int tint)
            {
                byte[] pixels = icon.BgraPixels;
                for (int offset = 0; offset < pixels.Length; offset += 4)
                {
                    pixels[offset] = (byte)tint;
                    pixels[offset + 1] = (byte)(tint >> 8);
                    pixels[offset + 2] = (byte)(tint >> 16);
                }
            }
            builtInIcons.Add((name, color, size), icon);
            return icon;
        }

        private void DrawSystemIcon(Bounds bounds, string name, int? foreground = null) =>
            DrawWidgetImage(GetBuiltInIcon(name, foreground), bounds.X, bounds.Y, bounds.Width, bounds.Height);

        private void EmitRuntimeActionIcons()
        {
            Line("boot_view_draw_action_icon:");
            if (!applicationViews.Any(view => view.InstalledAppsBounds is not null))
            {
                Line("    ret");
                return;
            }

            Line("    movl 20(%esp), %eax");
            Format($"    cmpl ${RuntimeIconNames.Length}, %eax");
            Line("    jae boot_view_action_icon_done");
            Format($"    movl {Address("boot_view_action_icons")}(,%eax,4), %ecx");
            Line("    movl 12(%esp), %eax");
            Line("    movl 16(%esp), %edx");
            Format($"    subl ${SystemIconSize}, %eax");
            Format($"    subl ${SystemIconSize}, %edx");
            Line("    sarl $1, %eax");
            Line("    sarl $1, %edx");
            Line("    addl 4(%esp), %eax");
            Line("    addl 8(%esp), %edx");
            Line("    pushl %ecx");
            Push(SystemIconSize, SystemIconSize);
            Line("    pushl %edx");
            Line("    pushl %eax");
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
            Line("boot_view_action_icon_done:");
            Line("    ret");
            Line(".balign 4");
            Line("boot_view_action_icons:");
            foreach (string name in RuntimeIconNames)
            {
                WidgetImage icon = GetBuiltInIcon(name);
                if (icon.Width != SystemIconSize || icon.Height != SystemIconSize)
                    throw new NativeCompilationException($"ArcticC system icon '{name}' must fit a {SystemIconSize}-pixel square.");
                Format($"    .long {Address(RegisterWidgetImage(icon))}");
            }
        }
    }
}
