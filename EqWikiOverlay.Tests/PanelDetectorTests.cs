using System.Drawing;
using EqWikiOverlay.Core;

namespace EqWikiOverlay.Tests;

public class PanelDetectorTests
{
    private static Bitmap MakeBitmap(Color background, Action<Graphics> draw)
    {
        var bmp = new Bitmap(200, 150);
        using var g = Graphics.FromImage(bmp);
        g.Clear(background);
        draw(g);
        return bmp;
    }

    [Fact]
    public void Detect_FindsDarkPanelOnBrightBackground()
    {
        // Bright "bookshelf" background with a dark tooltip panel and bright green/white "text".
        using var bmp = MakeBitmap(Color.FromArgb(230, 210, 180), g =>
        {
            using var dark = new SolidBrush(Color.FromArgb(18, 20, 28));
            g.FillRectangle(dark, 20, 15, 120, 90);           // panel background
            g.FillRectangle(Brushes.LightGreen, 30, 25, 60, 8); // green item title
            g.FillRectangle(Brushes.White, 30, 45, 50, 8);      // white stat line
        });

        var r = PanelDetector.Detect(bmp);

        Assert.NotNull(r);
        Assert.InRange(r!.Value.Left, 18, 24);
        Assert.InRange(r.Value.Top, 13, 20);
        Assert.InRange(r.Value.Right, 138, 142);
        Assert.InRange(r.Value.Bottom, 103, 107);
    }

    [Fact]
    public void Detect_ReturnsNull_WhenNoDarkPanel()
    {
        using var bmp = MakeBitmap(Color.FromArgb(230, 210, 180), _ => { });
        Assert.Null(PanelDetector.Detect(bmp));
    }

    [Fact]
    public void Detect_ReturnsNull_ForTinyDarkSpeck()
    {
        // A small dark speck (e.g. a shadow) is not panel-sized and must be rejected.
        using var bmp = MakeBitmap(Color.FromArgb(230, 210, 180), g =>
        {
            using var dark = new SolidBrush(Color.FromArgb(10, 10, 10));
            g.FillRectangle(dark, 90, 70, 15, 12);
        });
        Assert.Null(PanelDetector.Detect(bmp));
    }

    [Fact]
    public void Detect_TrimsChatPanelConnectedBelowTheTooltip()
    {
        // Tooltip near the top, a thin dark "bridge" linking it to a wide chat bar at the bottom
        // (both dark, so a naive flood-fill spans the whole thing). Detection must trim to the
        // tooltip and drop the chat bar below the gap.
        using var bmp = new Bitmap(420, 360);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(228, 208, 178)); // bright game world
            using var dark = new SolidBrush(Color.FromArgb(16, 18, 26));
            g.FillRectangle(dark, 20, 10, 200, 120);   // tooltip
            g.FillRectangle(dark, 100, 130, 4, 130);   // thin bridge through the game-world gap
            g.FillRectangle(dark, 10, 260, 380, 80);   // chat bar
        }

        var r = PanelDetector.Detect(bmp);

        Assert.NotNull(r);
        Assert.InRange(r!.Value.Top, 8, 14);
        Assert.InRange(r.Value.Bottom, 126, 145);   // trimmed at the tooltip's bottom, not the chat's
        Assert.InRange(r.Value.Left, 18, 24);
        Assert.InRange(r.Value.Right, 210, 226);
    }

    [Fact]
    public void Detect_WithMustContain_PicksPanelUnderThePoint()
    {
        // Two dark panels (e.g. item tooltip + character sheet). mustContain selects the one the
        // cursor is over, even if the other is larger.
        using var bmp = MakeBitmap(Color.FromArgb(230, 210, 180), g =>
        {
            using var dark = new SolidBrush(Color.FromArgb(15, 17, 24));
            g.FillRectangle(dark, 5, 10, 60, 60);     // left panel (cursor here)
            g.FillRectangle(dark, 120, 10, 75, 130);  // larger right panel
        });

        var r = PanelDetector.Detect(bmp, new System.Drawing.Point(30, 40));

        Assert.NotNull(r);
        Assert.InRange(r!.Value.Left, 3, 8);
        Assert.InRange(r.Value.Right, 63, 68);
    }
}
