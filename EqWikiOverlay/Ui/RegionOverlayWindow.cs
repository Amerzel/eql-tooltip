using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using EqWikiOverlay.Core;
using WinForms = System.Windows.Forms;
using ShapeRect = System.Windows.Shapes.Rectangle;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using DrawRect = System.Drawing.Rectangle;

namespace EqWikiOverlay.Ui;

/// <summary>
/// A transparent, click-through overlay that visualizes what a lookup would capture. It searches the
/// area BELOW-RIGHT of the cursor (where EQ opens a tooltip/Description window when you hover an
/// icon), OCRs it each tick, and snaps a gold box onto the bounding box of the tooltip's TEXT. Using
/// the text (rather than pixel darkness) makes the box immune to overlapping dark windows and the
/// chat panels behind/below the tooltip. Passes clicks through and excludes itself from capture.
/// </summary>
public sealed class RegionOverlayWindow : Window
{
    private const int SearchLeft = 32, SearchUp = 32, SearchWidth = 760, SearchHeight = 820;

    private static readonly Color SearchColor = Color.FromRgb(0x9a, 0xa0, 0xb0);
    private static readonly Color PanelColor = Color.FromRgb(0xf4, 0xc5, 0x42);

    private readonly OcrService _ocr = new();
    private readonly Canvas _canvas = new();
    private readonly ShapeRect _searchBox = MakeSearchBox();
    private readonly ShapeRect _panelBox = MakePanelBox();
    private readonly TextBlock _label = MakeLabel(PanelColor);
    private readonly DispatcherTimer _timer;
    private bool _busy;

    public RegionOverlayWindow()
    {
        Title = "EQ Wiki Overlay — capture regions";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;

        _canvas.Children.Add(_searchBox);
        _canvas.Children.Add(_panelBox);
        _canvas.Children.Add(_label);
        Content = _canvas;

        SourceInitialized += OnSourceInitialized;

        // Each tick captures + OCRs, so keep the cadence modest; the busy guard prevents pile-up.
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += async (_, _) => await UpdateAsync();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;

        int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);

        Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE);

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    public void Start()
    {
        if (!IsVisible) Show();
        _ = UpdateAsync();
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        Hide();
    }

    private async Task UpdateAsync()
    {
        if (_busy || !IsVisible)
            return;
        _busy = true;
        try
        {
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double sy = src?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

            var cursor = WinForms.Cursor.Position; // physical px
            var vs = WinForms.SystemInformation.VirtualScreen;
            var search = DrawRect.Intersect(
                new DrawRect(cursor.X - SearchLeft, cursor.Y - SearchUp, SearchWidth, SearchHeight), vs);
            PlaceRect(_searchBox, search, sx, sy);

            DrawRect? detected = null;
            string name = "";
            if (search.Width > 40 && search.Height > 40 && _ocr.Available)
            {
                IReadOnlyList<OcrLine> lines;
                using (var bmp = ScreenCapture.Capture(search))
                    lines = await _ocr.ReadLinesAsync(bmp);

                if (TooltipReader.TextExtent(lines) is DrawRect ext)
                {
                    detected = new DrawRect(search.X + ext.X, search.Y + ext.Y, ext.Width, ext.Height);
                    name = lines.OrderBy(l => l.Top).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Text))?.Text ?? "";
                }
            }

            if (!IsVisible) return; // toggled off while OCR was running

            if (detected is DrawRect d)
            {
                _panelBox.Visibility = Visibility.Visible;
                PlaceRect(_panelBox, d, sx, sy);
                var head = string.IsNullOrWhiteSpace(name) ? "" : TrimName(name) + " · ";
                SetLabel($"{head}{d.Width} × {d.Height}px", d.X * sx - Left, d.Y * sy - Top);
            }
            else
            {
                _panelBox.Visibility = Visibility.Collapsed;
                SetLabel(_ocr.Available ? "no tooltip text below-right" : "OCR unavailable",
                    search.X * sx - Left, search.Y * sy - Top);
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static string TrimName(string s) => s.Length <= 40 ? s : s[..40] + "…";

    private void PlaceRect(ShapeRect box, DrawRect r, double sx, double sy)
    {
        box.Width = Math.Max(0, r.Width * sx);
        box.Height = Math.Max(0, r.Height * sy);
        Canvas.SetLeft(box, r.X * sx - Left);
        Canvas.SetTop(box, r.Y * sy - Top);
    }

    private void SetLabel(string text, double x, double y)
    {
        _label.Text = text;
        Canvas.SetLeft(_label, x + 4);
        Canvas.SetTop(_label, y < 18 ? y + 3 : y - 17);
    }

    private static ShapeRect MakeSearchBox() => new()
    {
        Stroke = new SolidColorBrush(SearchColor) { Opacity = 0.6 },
        StrokeThickness = 1,
        StrokeDashArray = new DoubleCollection { 4, 4 },
        Fill = Brushes.Transparent,
        IsHitTestVisible = false,
        SnapsToDevicePixels = true,
    };

    private static ShapeRect MakePanelBox() => new()
    {
        Stroke = new SolidColorBrush(PanelColor),
        StrokeThickness = 2.5,
        Fill = new SolidColorBrush(Color.FromArgb(0x22, PanelColor.R, PanelColor.G, PanelColor.B)),
        IsHitTestVisible = false,
        SnapsToDevicePixels = true,
    };

    private static TextBlock MakeLabel(Color color) => new()
    {
        Foreground = new SolidColorBrush(color),
        FontFamily = new FontFamily("Consolas, monospace"),
        FontSize = 12,
        FontWeight = FontWeights.Bold,
        IsHitTestVisible = false,
        Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.9 },
    };
}
