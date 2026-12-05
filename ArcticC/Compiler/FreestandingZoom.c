/* Scale the logical desktop onto the real framebuffer. The pointer is a
   physical overlay so its one-pixel strokes and tip stay predictable. */

enum {
    ZoomMaximumWidth = 2560,
    ZoomMaximumHeight = 1600,
    ZoomBlendUnit = 256,
    ZoomCursorRadius = 6,
    ZoomCursorColor = 0x172433,
};

static struct {
    const unsigned *logical;
    volatile unsigned char *physical;
    unsigned logicalWidth, logicalHeight;
    unsigned physicalWidth, physicalHeight, physicalPitch;
    unsigned sourceX[ZoomMaximumWidth], sourceY[ZoomMaximumHeight];
    int cursorX, cursorY, cursorVisible;
} zoomDisplay;

void boot_zoom_configure(const unsigned *logical, unsigned width, unsigned height,
    volatile unsigned *physical, unsigned physicalWidth, unsigned physicalHeight, unsigned physicalPitch)
    __asm__("boot_zoom_configure");
void boot_zoom_present(int left, int top, int right, int bottom) __asm__("boot_zoom_present");
void boot_zoom_cursor_restore(void) __asm__("boot_zoom_cursor_restore");
void boot_zoom_cursor_draw(int x, int y) __asm__("boot_zoom_cursor_draw");
int boot_zoom_cursor_changed(int x, int y) __asm__("boot_zoom_cursor_changed");

static void zoom_axis(unsigned *positions, unsigned pixels, unsigned logical)
{
    for (unsigned index = 0; index < pixels; ++index)
        positions[index] = (2 * index + 1) * logical * (ZoomBlendUnit / 2) / pixels - ZoomBlendUnit / 2;
}

void boot_zoom_configure(const unsigned *logical, unsigned width, unsigned height,
    volatile unsigned *physical, unsigned physicalWidth, unsigned physicalHeight, unsigned physicalPitch)
{
    zoomDisplay.logical = logical;
    zoomDisplay.logicalWidth = width;
    zoomDisplay.logicalHeight = height;
    zoomDisplay.physical = (volatile unsigned char *)physical;
    zoomDisplay.physicalWidth = physicalWidth;
    zoomDisplay.physicalHeight = physicalHeight;
    zoomDisplay.physicalPitch = physicalPitch;
    zoomDisplay.cursorVisible = 0;
    zoom_axis(zoomDisplay.sourceX, physicalWidth, width);
    zoom_axis(zoomDisplay.sourceY, physicalHeight, height);
}

static unsigned zoom_rgb(unsigned a, unsigned b, unsigned weight)
{
    const unsigned redBlue = 0x00ff00ff;
    const unsigned green = 0x0000ff00;
    unsigned inverse = ZoomBlendUnit - weight;
    unsigned rb = ((a & redBlue) * inverse + (b & redBlue) * weight + 0x00800080) >> 8;
    unsigned g = ((a & green) * inverse + (b & green) * weight + 0x00008000) >> 8;
    return (rb & redBlue) | (g & green);
}

static void zoom_paint_pixels(int left, int top, int right, int bottom)
{
    if (left < 0)
        left = 0;
    if (top < 0)
        top = 0;
    if (right > (int)zoomDisplay.physicalWidth)
        right = (int)zoomDisplay.physicalWidth;
    if (bottom > (int)zoomDisplay.physicalHeight)
        bottom = (int)zoomDisplay.physicalHeight;
    if (left >= right || top >= bottom)
        return;

    const unsigned width = zoomDisplay.logicalWidth;
    for (int y = top; y < bottom; ++y) {
        unsigned sourceY = zoomDisplay.sourceY[y];
        unsigned row = sourceY / ZoomBlendUnit;
        const unsigned *upper = zoomDisplay.logical + row * width;
        const unsigned *lower = row + 1 < zoomDisplay.logicalHeight ? upper + width : upper;
        volatile unsigned *out = (volatile unsigned *)(zoomDisplay.physical + (unsigned)y * zoomDisplay.physicalPitch);
        for (int x = left; x < right; ++x) {
            unsigned sourceX = zoomDisplay.sourceX[x];
            unsigned column = sourceX / ZoomBlendUnit;
            unsigned next = column + (column + 1 < width);
            unsigned fraction = sourceX % ZoomBlendUnit;
            unsigned first = zoom_rgb(upper[column], upper[next], fraction);
            unsigned second = zoom_rgb(lower[column], lower[next], fraction);
            out[x] = zoom_rgb(first, second, sourceY % ZoomBlendUnit);
        }
    }
}

static void zoom_paint_cursor(void)
{
    for (int dy = -ZoomCursorRadius; dy <= ZoomCursorRadius; ++dy) {
        int y = zoomDisplay.cursorY + dy;
        if ((unsigned)y >= zoomDisplay.physicalHeight)
            continue;
        volatile unsigned *row = (volatile unsigned *)(zoomDisplay.physical + (unsigned)y * zoomDisplay.physicalPitch);
        for (int dx = -ZoomCursorRadius; dx <= ZoomCursorRadius; ++dx) {
            int x = zoomDisplay.cursorX + dx;
            if ((unsigned)x >= zoomDisplay.physicalWidth ||
                ((dx < -1 || dx > 1) && (dy < -1 || dy > 1)))
                continue;
            row[x] = (dx == 0 && dy > -ZoomCursorRadius && dy < ZoomCursorRadius) ||
                (dy == 0 && dx > -ZoomCursorRadius && dx < ZoomCursorRadius) ? ZoomCursorColor : 0xffffff;
        }
    }
}

static int zoom_near(int edge, unsigned logical, unsigned physical)
{
    unsigned value = edge > 0 ? (unsigned)edge : 0;
    return (int)(value * physical / logical) - 1;
}

static int zoom_far(int edge, unsigned logical, unsigned physical)
{
    unsigned value = edge < (int)logical ? (unsigned)edge : logical;
    return (int)((value * physical + logical - 1) / logical) + 1;
}

void boot_zoom_present(int left, int top, int right, int bottom)
{
    if (right <= 0 || bottom <= 0 || left >= (int)zoomDisplay.logicalWidth ||
        top >= (int)zoomDisplay.logicalHeight || left >= right || top >= bottom)
        return;
    zoom_paint_pixels(zoom_near(left, zoomDisplay.logicalWidth, zoomDisplay.physicalWidth),
        zoom_near(top, zoomDisplay.logicalHeight, zoomDisplay.physicalHeight),
        zoom_far(right, zoomDisplay.logicalWidth, zoomDisplay.physicalWidth),
        zoom_far(bottom, zoomDisplay.logicalHeight, zoomDisplay.physicalHeight));
    if (zoomDisplay.cursorVisible)
        zoom_paint_cursor();
}

void boot_zoom_cursor_restore(void)
{
    if (zoomDisplay.cursorVisible) {
        zoom_paint_pixels(zoomDisplay.cursorX - ZoomCursorRadius, zoomDisplay.cursorY - ZoomCursorRadius,
            zoomDisplay.cursorX + ZoomCursorRadius + 1, zoomDisplay.cursorY + ZoomCursorRadius + 1);
        zoomDisplay.cursorVisible = 0;
    }
}

int boot_zoom_cursor_changed(int x, int y)
{
    return !zoomDisplay.cursorVisible || zoomDisplay.cursorX != x || zoomDisplay.cursorY != y;
}

void boot_zoom_cursor_draw(int x, int y)
{
    if (boot_zoom_cursor_changed(x, y))
        boot_zoom_cursor_restore();
    zoomDisplay.cursorX = x;
    zoomDisplay.cursorY = y;
    zoomDisplay.cursorVisible = 1;
    zoom_paint_cursor();
}
