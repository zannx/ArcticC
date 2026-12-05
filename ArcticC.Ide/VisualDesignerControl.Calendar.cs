using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private void AddCalendarPreview(Panel desktop, Control taskbar, VisualDesignNode clock)
    {
        VisualDesignNode? calendar = clock.Children.SingleOrDefault();
        var popup = new CalendarPreview(PreviewColor(calendar?.Accent, Color.FromArgb(0x27, 0x94, 0x88)))
        {
            AccessibleName = "Koledar",
            BackColor = PreviewColor(calendar?.Background, Color.FromArgb(0x17, 0x2C, 0x42)),
            ForeColor = PreviewColor(calendar?.Foreground, Color.FromArgb(0xE3, 0xEE, 0xF6)),
            Visible = false,
        };
        SetPreviewFont(popup, calendar?.FontSize ?? 16);
        if (calendar is not null)
            RegisterWidgetSelection(calendar, popup);
        else
            RegisterSelectionClick(popup, () => clock);

        desktop.Controls.Add(popup);
        popup.BringToFront();
        calendarPreview = popup;
        desktop.ClientSizeChanged += (_, _) => PositionPopup();
        taskbar.LocationChanged += (_, _) => PositionPopup();
        PositionPopup();

        void PositionPopup()
        {
            int margin = Scale(12);
            int bottom = Math.Max(1, taskbar.Top - margin);
            int width = Math.Min(Scale(calendar?.Width ?? 324), Math.Max(1, desktop.ClientSize.Width - 2 * margin));
            int height = Math.Min(Scale(calendar?.Height ?? 260), Math.Max(1, bottom - margin));
            int left = Math.Max(0, desktop.ClientSize.Width - margin - width);
            popup.Bounds = new Rectangle(left, bottom - height, width, height);
        }
    }

    private sealed class CalendarPreview : Control
    {
        private static readonly CultureInfo Slovenian = CultureInfo.GetCultureInfo("sl-SI");
        private static readonly string[] Weekdays = ["Po", "To", "Sr", "Če", "Pe", "So", "Ne"];
        private static readonly TextFormatFlags TextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
        private readonly Color accent;
        private DateTime date;

        internal CalendarPreview(Color accent)
        {
            this.accent = accent;
            date = DateTime.Today;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal void ShowDate(DateTime value)
        {
            if (date != value)
            {
                date = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            int padding = LogicalToDeviceUnits(16);
            int spacing = LogicalToDeviceUnits(8);
            Rectangle grid = Rectangle.Inflate(ClientRectangle, -padding, -padding);
            int header = Math.Max(LogicalToDeviceUnits(30), Font.Height + spacing);
            int weekdayHeight = Font.Height + spacing;
            int weekTop = grid.Top + header;
            int monthTop = weekTop + weekdayHeight;
            int monthHeight = grid.Bottom - monthTop;
            if (grid.Width >= Weekdays.Length && monthHeight >= 6)
            {
                string title = Slovenian.TextInfo.ToTitleCase(date.ToString("MMMM yyyy", Slovenian));
                DrawText(title, new Rectangle(grid.Left, grid.Top, grid.Width, header));
                DrawText("<", Column(0, grid.Top, header));
                DrawText(">", Column(Weekdays.Length - 1, grid.Top, header));
                for (int column = 0; column < Weekdays.Length; column++)
                    DrawText(Weekdays[column], Column(column, weekTop, weekdayHeight));

                DayOfWeek weekday = new DateTime(date.Year, date.Month, 1).DayOfWeek;
                int firstColumn = ((int)weekday + 6) % Weekdays.Length;
                int days = DateTime.DaysInMonth(date.Year, date.Month);
                int inset = LogicalToDeviceUnits(2);
                for (int day = 1; day <= days; day++)
                {
                    int slot = firstColumn + day - 1;
                    int row = slot / Weekdays.Length;
                    int top = monthTop + row * monthHeight / 6;
                    int bottom = monthTop + (row + 1) * monthHeight / 6;
                    Rectangle cell = Column(slot % Weekdays.Length, top, bottom - top);
                    if (day == date.Day && cell.Width > 2 * inset && cell.Height > 2 * inset)
                    {
                        using var brush = new SolidBrush(accent);
                        args.Graphics.FillRectangle(brush, Rectangle.Inflate(cell, -inset, -inset));
                    }
                    DrawText(day.ToString(CultureInfo.InvariantCulture), cell);
                }
            }
            base.OnPaint(args);

            Rectangle Column(int index, int top, int height)
            {
                int left = grid.Left + index * grid.Width / Weekdays.Length;
                int right = grid.Left + (index + 1) * grid.Width / Weekdays.Length;
                return new Rectangle(left, top, right - left, height);
            }

            void DrawText(string content, Rectangle bounds) =>
                TextRenderer.DrawText(args.Graphics, content, Font, bounds, ForeColor, TextFlags);
        }
    }
}
