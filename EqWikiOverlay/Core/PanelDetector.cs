using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace EqWikiOverlay.Core;

/// <summary>
/// Finds EQ's tooltip / Description panel within a screen capture: a large, dark, roughly
/// rectangular region (the panel background) distinct from the colorful game world behind it. The
/// item name, icon, and stats are bright "holes" inside that dark background, so the background is a
/// single connected dark component whose bounding box is the panel.
///
/// Cropping OCR to this panel removes background noise (bookshelves, walls) that was intermittently
/// swallowing the green item title, and yields clean images for wiki screenshots.
/// </summary>
public static class PanelDetector
{
    /// <summary>Max per-pixel brightness (max of R,G,B) counted as dark panel background.</summary>
    private const int DarkThreshold = 90;

    /// <summary>
    /// Returns the bounding box (in bitmap pixel coords) of the dark panel, or null if none is
    /// confidently found. When <paramref name="mustContain"/> is given, only a panel whose bounds
    /// cover that point qualifies (used to pick the panel under the cursor among several dark UIs).
    /// </summary>
    public static Rectangle? Detect(Bitmap bmp, System.Drawing.Point? mustContain = null)
    {
        int w = bmp.Width, h = bmp.Height;
        if (w < 20 || h < 20)
            return null;

        var dark = BuildDarkMask(bmp);
        var visited = new bool[w * h];
        var stack = new Stack<int>();

        int bestSize = 0;
        Rectangle best = Rectangle.Empty;

        for (int start = 0; start < dark.Length; start++)
        {
            if (!dark[start] || visited[start])
                continue;

            int minX = w, minY = h, maxX = 0, maxY = 0, size = 0;
            stack.Push(start);
            visited[start] = true;

            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int x = p % w, y = p / w;
                size++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;

                if (x > 0)     { int q = p - 1; if (dark[q] && !visited[q]) { visited[q] = true; stack.Push(q); } }
                if (x < w - 1) { int q = p + 1; if (dark[q] && !visited[q]) { visited[q] = true; stack.Push(q); } }
                if (y > 0)     { int q = p - w; if (dark[q] && !visited[q]) { visited[q] = true; stack.Push(q); } }
                if (y < h - 1) { int q = p + w; if (dark[q] && !visited[q]) { visited[q] = true; stack.Push(q); } }
            }

            // The cursor may sit on bright text (a hole) inside the panel, so match against the
            // component's bounding box, not an exact dark pixel.
            if (mustContain is System.Drawing.Point mc &&
                !(minX <= mc.X && mc.X <= maxX && minY <= mc.Y && mc.Y <= maxY))
                continue;

            if (size > bestSize)
            {
                bestSize = size;
                best = Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
            }
        }

        if (bestSize == 0)
            return null;

        // The dark background of a tooltip often links up with other dark UI below it (chat panels),
        // so the raw component runs to the bottom of the screen. The tooltip is the dense block at
        // the TOP (nearest the cursor); trim off everything past the first vertical gap under it.
        var trimmed = TrimToTopBlock(dark, w, best);
        int filled = CountDark(dark, w, trimmed);
        return IsPanelLike(trimmed, w, h, filled) ? trimmed : null;
    }

    /// <summary>
    /// Trims a component's bounding box to just the dense block at its top, cutting at the first
    /// sustained low-darkness gap below it — the game-world strip between the tooltip and lower UI.
    /// </summary>
    private static Rectangle TrimToTopBlock(bool[] dark, int w, Rectangle bbox)
    {
        int left = bbox.Left, right = bbox.Right, top = bbox.Top, bottom = bbox.Bottom;
        int rows = bottom - top;
        if (rows <= 0)
            return bbox;

        var rowCount = new int[rows];
        for (int i = 0; i < rows; i++)
        {
            int baseIdx = (top + i) * w, c = 0;
            for (int x = left; x < right; x++)
                if (dark[baseIdx + x]) c++;
            rowCount[i] = c;
        }

        // Representative panel-row darkness, taken from the top (where the tooltip sits).
        int sample = Math.Min(20, rows);
        var head = new int[sample];
        Array.Copy(rowCount, head, sample);
        Array.Sort(head);
        int topCount = head[sample / 2];
        double denseRow = 0.60 * topCount;   // clearly panel background
        double gapRow = 0.30 * topCount;     // clearly a gap (game world showing through)
        const int gapRows = 6;               // ignore thin gaps (a blank line inside the tooltip)

        int newBottomRow = rows, gapRun = 0;
        bool started = false;
        for (int i = 0; i < rows; i++)
        {
            if (rowCount[i] >= denseRow) { started = true; gapRun = 0; }
            else if (started && rowCount[i] < gapRow)
            {
                gapRun++;
                if (gapRun >= gapRows) { newBottomRow = i - gapRun + 1; break; }
            }
            else if (started) gapRun = 0;
        }
        int newBottom = top + Math.Max(1, newBottomRow);

        // Tighten left/right to the dark extent of the rows we kept.
        int minX = right, maxX = left - 1;
        for (int y = top; y < newBottom; y++)
        {
            int baseIdx = y * w;
            for (int x = left; x < right; x++)
                if (dark[baseIdx + x]) { if (x < minX) minX = x; if (x > maxX) maxX = x; }
        }
        return maxX < minX
            ? Rectangle.FromLTRB(left, top, right, newBottom)
            : Rectangle.FromLTRB(minX, top, maxX + 1, newBottom);
    }

    private static int CountDark(bool[] dark, int w, Rectangle r)
    {
        int n = 0;
        for (int y = r.Top; y < r.Bottom; y++)
        {
            int baseIdx = y * w;
            for (int x = r.Left; x < r.Right; x++)
                if (dark[baseIdx + x]) n++;
        }
        return n;
    }

    /// <summary>Accepts a detected region only if it's a plausibly panel-sized, densely-filled block.</summary>
    private static bool IsPanelLike(Rectangle r, int w, int h, int filledPixels)
    {
        if (r.Width < 60 || r.Height < 40)
            return false;

        double area = (double)r.Width * r.Height;
        double capArea = (double)w * h;
        if (area < 0.04 * capArea || area > 0.99 * capArea)
            return false;

        // A real panel background densely fills its bounding box; a stray dark streak or an L-shaped
        // patch of game shadow does not.
        return filledPixels / area >= 0.5;
    }

    private static bool[] BuildDarkMask(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var mask = new bool[w * h];
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            var buf = new byte[stride * h];
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4; // BGRA
                    int max = Math.Max(buf[i], Math.Max(buf[i + 1], buf[i + 2]));
                    mask[y * w + x] = max < DarkThreshold;
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return mask;
    }
}
