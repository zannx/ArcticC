using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int WifiNetworkCapacity = 6;
    private const int WifiHeaderHeight = 34;
    private const int WifiRowHeight = 24;
    private const int WifiInset = 10;

    private sealed partial class LayoutMeasure
    {
        private Widget MeasureWifiNetworks(VisualDesignNode node, int availableWidth, int foreground, int background)
        {
            int width = node.Width ?? Math.Min(480, availableWidth);
            int height = node.Height ?? 204;
            if (width < 360 || width > availableWidth || height < WifiHeaderHeight + WifiNetworkCapacity * WifiRowHeight + WifiInset)
                throw Error("WifiNetworks requires at least 360 pixels of width and 188 pixels of height.");
            return new Widget(width, height, 0, background, null, foreground, 2, null, [], null, node.Role,
                Design: node, CornerRadius: node.CornerRadius);
        }
    }

    private sealed partial class AssemblyOutput
    {
        private static Bounds WifiRefreshBounds(Bounds pane) =>
            new(pane.X + pane.Width - WifiInset - 84, pane.Y + 4, 84, 26);

        private static Bounds WifiRowBounds(Bounds pane, int index) =>
            new(pane.X + WifiInset, pane.Y + WifiHeaderHeight + index * WifiRowHeight, pane.Width - 2 * WifiInset, WifiRowHeight);

        private void DrawWifiNetworks(Widget widget, int x, int y)
        {
            if (!hasTerminal || drawingApplication is not { WifiNetworksBounds: null } view ||
                applicationViews.Any(other => other.WifiNetworksBounds is not null))
                throw new NativeCompilationException("Place one WifiNetworks widget in a desktop application on a project with a Terminal layout.");

            var pane = new Bounds(x, y, widget.Width, widget.Height);
            view.WifiNetworksBounds = pane;
            string label = view.DrawNextLabel + "_wifi";
            string scanError = label + "_error";
            string unavailable = label + "_unavailable";
            string noAdapter = label + "_no_adapter";
            string empty = label + "_empty";
            string rowsDone = label + "_rows_done";
            string done = label + "_done";
            int spacing = DefaultLetterSpacing(2);
            Bounds refresh = WifiRefreshBounds(pane);

            DrawRoundedRectangle(x, y, pane.Width, pane.Height, widget.Background!.Value, widget.CornerRadius);
            DrawText("Omrežja v bližini", y + 9, widget.Foreground, 2, FormattableString.Invariant($"${x + WifiInset}"), spacing);
            DrawRoundedRectangle(refresh.X, refresh.Y, refresh.Width, refresh.Height, 0x315367, 5);
            DrawText("Osveži", refresh.Y + 5, 0xF1F8FB, 2, FormattableString.Invariant($"${refresh.X + 12}"), spacing);

            Line("    call boot_wifi_scan_status");
            Line("    testl %eax, %eax");
            Format($"    jz {noAdapter}");
            Line("    cmpl $1, %eax");
            Format($"    je {unavailable}");
            Line("    cmpl $2, %eax");
            Format($"    jne {scanError}");
            Line("    call boot_wifi_count");
            Line("    testl %eax, %eax");
            Format($"    jz {empty}");

            Line("    pushl %ebx");
            for (int index = 0; index < WifiNetworkCapacity; index++)
            {
                Bounds row = WifiRowBounds(pane, index);
                string unselected = label + "_unselected_" + index;
                string open = label + "_open_" + index;
                string nextRow = label + "_next_row_" + index;
                Push(index);
                Line("    call boot_wifi_name");
                Line("    addl $4, %esp");
                Line("    testl %eax, %eax");
                Format($"    jz {rowsDone}");
                Line("    movl %eax, %ebx");
                Line("    call boot_wifi_selected");
                Format($"    cmpl ${index}, %eax");
                Format($"    jne {unselected}");
                DrawRoundedRectangle(row.X, row.Y, row.Width, row.Height, 0x286758, 5);
                Line($"{unselected}:");

                const int securityWidth = 100;
                int textY = row.Y + (row.Height - 2 * CellHeight) / 2;
                int securityX = row.X + row.Width - securityWidth;
                Push(TextColumns(row.Width - securityWidth - 14, 2, spacing), spacing, 2, widget.Foreground);
                Line("    leal 4(%ebx), %eax");
                Line("    pushl %eax");
                Push(textY, row.X + 8);
                Line("    call boot_gui_text_columns");
                Line("    addl $28, %esp");

                Push(index);
                Line("    call boot_wifi_protected");
                Line("    addl $4, %esp");
                Line("    testl %eax, %eax");
                Format($"    jz {open}");
                DrawText("Zaščiteno", textY, widget.Foreground, 2, FormattableString.Invariant($"${securityX}"), spacing);
                Format($"    jmp {nextRow}");
                Line($"{open}:");
                DrawText("Odprto", textY, widget.Foreground, 2, FormattableString.Invariant($"${securityX}"), spacing);
                Line($"{nextRow}:");
            }
            Line($"{rowsDone}:");
            Line("    popl %ebx");
            Format($"    jmp {done}");

            Status(noAdapter, "Ni zaznanega Wi-Fi vmesnika.");
            Status(unavailable, "Za zaznani Wi-Fi manjka gonilnik.");
            Status(scanError, "Iskanje omrežij ni uspelo.", "Terminal: wifi native status");
            Status(empty, "Iskanje ni našlo omrežij.", "Poskusi znova z gumbom Osveži.");
            Line($"{done}:");

            void Status(string statusLabel, string message, string? hint = null)
            {
                Line($"{statusLabel}:");
                string textX = FormattableString.Invariant($"${x + WifiInset}");
                int textY = y + WifiHeaderHeight + 10;
                DrawText(message, textY, widget.Foreground, 2, textX, spacing);
                if (hint is not null)
                    DrawText(hint, textY + WifiRowHeight, widget.Foreground, 2, textX, spacing);
                Format($"    jmp {done}");
            }
        }

        private void EmitWifiNetworksInput(ApplicationView view)
        {
            if (view.WifiNetworksBounds is not { } pane)
                return;

            string label = view.TestNextLabel + "_wifi";
            string rows = label + "_rows";
            string update = label + "_update";
            string outside = label + "_outside";
            EmitHitTest(WifiRefreshBounds(pane), rows, view.Anchor);
            Line("    call boot_wifi_scan");
            Format($"    jmp {update}");
            Line($"{rows}:");
            for (int index = 0; index < WifiNetworkCapacity; index++)
            {
                string nextRow = index + 1 == WifiNetworkCapacity ? outside : label + "_next_row_" + index;
                EmitHitTest(WifiRowBounds(pane, index), nextRow, view.Anchor);
                Line("    call boot_wifi_selected");
                Format($"    cmpl ${index}, %eax");
                Line("    je boot_view_press_complete");
                Push(index);
                Line("    call boot_wifi_select");
                Line("    addl $4, %esp");
                Line("    testl %eax, %eax");
                Line("    jz boot_view_press_complete");
                Format($"    jmp {update}");
                if (index + 1 != WifiNetworkCapacity)
                    Line($"{nextRow}:");
            }
            Line($"{update}:");
            if (view.InputField is { Field.Password: true })
            {
                Line("    call boot_gui_edit_clear_password");
                Format($"    call {view.RedrawFieldLabel}");
            }
            EmitRegionUpdate(pane, anchor: view.Anchor);
            Line("    call boot_view_move_cursor");
            Line("    jmp boot_view_press_complete");
            Line($"{outside}:");
        }
    }
}
