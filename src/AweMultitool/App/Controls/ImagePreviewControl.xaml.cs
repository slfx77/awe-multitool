using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace AweMultitool;

/// <summary>
/// A zoomable image preview: "Zoom to fit" scales to the pane, "100%" shows one image pixel per
/// screen pixel with drag-to-pan. With filtering off, fit mode snaps to the largest whole scale that
/// fits and upscales nearest-neighbour instead.
/// </summary>
/// <remarks>
/// <para>
/// Filtering defaults to off here, unlike the tool this is adapted from. Almost everything in this
/// game is pixel art — 63 canvases are 8x8, and every glyph of the bitmap font is 8, 16 or 32 pixels
/// square — and bilinear scaling turns all of it to mush.
/// </para>
/// <para>
/// Every size is worked out in <em>device</em> pixels and only converted to DIPs when it reaches a
/// layout property. A <see cref="WriteableBitmap"/>'s natural size is in DIPs, so on a 150% display an
/// untouched "100%" image is drawn across 1.5x the pixels it has, filtered — which would quietly
/// defeat the whole nearest-neighbour path.
/// </para>
/// </remarks>
public sealed partial class ImagePreviewControl : UserControl
{
    private const int CheckerboardMaximumDimension = 1024;
    private const double CheckerboardCellSize = 16;

    /// <summary>Ceiling on an upscaled buffer. A 640x480 canvas at 4x is already 20 MB.</summary>
    private const long MaximumScaledBytes = 64L * 1024 * 1024;

    private WriteableBitmap? _bitmap;
    private int _checkerboardCellSize;
    private int _checkerboardHeight;
    private bool _checkerboardPending;
    private int _checkerboardWidth;
    private bool _dragging;
    private Point _dragStart;
    private double _dragStartH;
    private double _dragStartV;
    private bool _rescalePending;
    private WriteableBitmap? _scaledBitmap;
    private int _scaledScale;
    private WriteableBitmap? _scaledSourceOf;

    public ImagePreviewControl()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private bool IsActualSize => ZoomModeCombo.SelectedIndex == 1;

    private bool IsFilteringEnabled => FilteringCheckbox?.IsChecked != false;

    /// <summary>
    /// Device pixels per DIP, so integer scales land on real pixels. Taken from the
    /// <see cref="XamlRoot"/> rather than <see cref="UIElement.RasterizationScale"/>, which reads zero
    /// until the element has been through a layout pass.
    /// </summary>
    private double DeviceScale =>
        XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1.0;

    /// <summary>Shows an image, clearing the loading and placeholder states.</summary>
    public void SetSource(WriteableBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        _bitmap = bitmap;
        TransparencyBackground.Visibility = Visibility.Visible;
        QueueCheckerboardUpdate();
        DimensionsText.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight}";
        PlaceholderText.Visibility = Visibility.Collapsed;
        SetLoading(false);
        ApplyZoomMode();
    }

    /// <summary>Clears the image and shows the placeholder.</summary>
    public void Clear()
    {
        _bitmap = null;
        _scaledBitmap = null;
        _scaledSourceOf = null;
        PreviewImage.Source = null;
        PreviewImage.ClearValue(FrameworkElement.WidthProperty);
        PreviewImage.ClearValue(FrameworkElement.HeightProperty);
        TransparencyBackground.Visibility = Visibility.Collapsed;
        DimensionsText.Text = "";
        PlaceholderText.Visibility = Visibility.Visible;
        SetLoading(false);
    }

    public void SetLoading(bool loading)
    {
        LoadingRing.IsActive = loading;
        LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;

        if (loading)
        {
            PlaceholderText.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Replaces the text shown when nothing is selected.</summary>
    public void SetPlaceholder(string text) => PlaceholderText.Text = text;

    private static WriteableBitmap CreateCheckerboard(int width, int height, int cellSize)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var light = ((x / cellSize) + (y / cellSize)) % 2 == 0;
                var value = light ? (byte)148 : (byte)96;
                var offset = ((y * width) + x) * 4;
                pixels[offset] = value;
                pixels[offset + 1] = value;
                pixels[offset + 2] = value;
                pixels[offset + 3] = byte.MaxValue;
            }
        }

        var bitmap = new WriteableBitmap(width, height);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels, 0, pixels.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Moving the window to a display with different scaling changes what an integer scale means.
        if (XamlRoot is not null)
        {
            XamlRoot.Changed += (_, _) => ApplyZoomMode();
        }
    }

    private void ZoomModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ApplyZoomMode();

    private void FilteringCheckbox_Changed(object sender, RoutedEventArgs e) => ApplyZoomMode();

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The integer fit scale depends on the viewport, so recompute after a resize — coalescing
        // bursts of layout passes into one low-priority pass.
        if (_bitmap is null || IsActualSize || IsFilteringEnabled || _rescalePending)
        {
            return;
        }

        _rescalePending = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _rescalePending = false;
            ApplyZoomMode();
        });
    }

    private void TransparencyBackground_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (TransparencyBackground.Visibility == Visibility.Visible)
        {
            QueueCheckerboardUpdate();
        }
    }

    private void QueueCheckerboardUpdate()
    {
        if (_checkerboardPending)
        {
            return;
        }

        _checkerboardPending = true;
        if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                _checkerboardPending = false;
                UpdateCheckerboard();
            }))
        {
            _checkerboardPending = false;
        }
    }

    private void UpdateCheckerboard()
    {
        var displayWidth = TransparencyBackground.ActualWidth;
        var displayHeight = TransparencyBackground.ActualHeight;
        if (!double.IsFinite(displayWidth) || !double.IsFinite(displayHeight) ||
            displayWidth < 1 || displayHeight < 1)
        {
            return;
        }

        // Match the pane's aspect ratio so Stretch=Fill scales both axes equally and the checks stay
        // square. The bitmap is capped so a maximised pane does not allocate a display-sized buffer
        // for what is only a repeating pattern.
        var divisor = Math.Max(
            1, Math.Max(displayWidth, displayHeight) / CheckerboardMaximumDimension);
        var width = Math.Max(1, (int)Math.Round(displayWidth / divisor));
        var height = Math.Max(1, (int)Math.Round(displayHeight / divisor));
        var cellSize = Math.Max(1, (int)Math.Round(CheckerboardCellSize / divisor));

        if (width == _checkerboardWidth &&
            height == _checkerboardHeight &&
            cellSize == _checkerboardCellSize)
        {
            return;
        }

        TransparencyBackground.Source = CreateCheckerboard(width, height, cellSize);
        _checkerboardWidth = width;
        _checkerboardHeight = height;
        _checkerboardCellSize = cellSize;
    }

    private void ApplyZoomMode()
    {
        // ZoomModeCombo's SelectedIndex="0" raises SelectionChanged during InitializeComponent,
        // before these later-declared elements exist.
        if (Scroller is null || PreviewImage is null)
        {
            return;
        }

        if (_bitmap is null)
        {
            PreviewImage.Source = null;
            return;
        }

        if (IsActualSize)
        {
            ShowAtDevicePixels(_bitmap, 1);
            SetScrollEnabled(true);
        }
        else if (IsFilteringEnabled)
        {
            FitToViewport();
        }
        else
        {
            // Pixel-perfect fit: the largest whole scale that fits, upscaled nearest-neighbour on the
            // CPU because WinUI's Image offers no interpolation-mode control.
            var scale = ComputeIntegerFitScale();
            if (scale < 1)
            {
                // The image is bigger than the pane, so no whole scale fits. Shrink it smoothly:
                // nearest-neighbour minification only throws away pixels and aliases, and a "fit"
                // that leaves the image overflowing is not a fit.
                FitToViewport();
            }
            else
            {
                ShowAtDevicePixels(GetScaledBitmap(scale), 1);
                SetScrollEnabled(true);
            }
        }
    }

    /// <summary>
    /// Scales the image to the pane along its tighter axis, shrinking or enlarging as needed. The
    /// <see cref="ScrollViewer"/> constrains it, so nothing overflows and no scrollbars appear.
    /// </summary>
    private void FitToViewport()
    {
        PreviewImage.Source = _bitmap;
        PreviewImage.Stretch = Stretch.Uniform;
        PreviewImage.ClearValue(FrameworkElement.WidthProperty);
        PreviewImage.ClearValue(FrameworkElement.HeightProperty);
        SetScrollEnabled(false);
        Scroller.ChangeView(0, 0, null, true);
    }

    /// <summary>
    /// Sizes the element so each bitmap pixel covers exactly <paramref name="perPixel"/> device
    /// pixels, whatever the display scaling.
    /// </summary>
    private void ShowAtDevicePixels(WriteableBitmap bitmap, int perPixel)
    {
        var scale = DeviceScale;
        PreviewImage.Source = bitmap;

        // Stretch.None would ignore the explicit size below and draw at the bitmap's DIP size.
        PreviewImage.Stretch = Stretch.Uniform;
        PreviewImage.Width = bitmap.PixelWidth * perPixel / scale;
        PreviewImage.Height = bitmap.PixelHeight * perPixel / scale;
    }

    private void SetScrollEnabled(bool enabled)
    {
        Scroller.HorizontalScrollBarVisibility =
            enabled ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Scroller.VerticalScrollBarVisibility =
            enabled ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Scroller.HorizontalScrollMode = enabled ? ScrollMode.Enabled : ScrollMode.Disabled;
        Scroller.VerticalScrollMode = enabled ? ScrollMode.Enabled : ScrollMode.Disabled;
    }

    private int ComputeIntegerFitScale()
    {
        if (_bitmap is null)
        {
            return 1;
        }

        // Device pixels, not DIPs: on a 150% display a viewport of 300 DIPs holds 450 real pixels,
        // and scaling to the DIP count would leave the image soft at a third of the sizes.
        var raster = DeviceScale;
        var viewportWidth = Scroller.ActualWidth * raster;
        var viewportHeight = Scroller.ActualHeight * raster;
        if (viewportWidth < 1 || viewportHeight < 1)
        {
            return 1;
        }

        var scale = (int)Math.Min(
            viewportWidth / _bitmap.PixelWidth, viewportHeight / _bitmap.PixelHeight);

        // Zero means the image does not fit even at 1:1; the caller shrinks it instead of clamping
        // up to 1 and letting it overflow the pane.
        return scale < 1 ? 0 : ClampScaleToBudget(scale);
    }

    private int ClampScaleToBudget(int scale)
    {
        if (_bitmap is null)
        {
            return 1;
        }

        var pixels = (long)_bitmap.PixelWidth * _bitmap.PixelHeight * 4;
        while (scale > 1 && pixels * scale * scale > MaximumScaledBytes)
        {
            scale--;
        }

        return scale;
    }

    private WriteableBitmap GetScaledBitmap(int scale)
    {
        if (_bitmap is null)
        {
            throw new InvalidOperationException("There is no image to scale.");
        }

        if (scale <= 1)
        {
            return _bitmap;
        }

        if (_scaledBitmap is not null && ReferenceEquals(_scaledSourceOf, _bitmap) && _scaledScale == scale)
        {
            return _scaledBitmap;
        }

        var sourceWidth = _bitmap.PixelWidth;
        var sourceHeight = _bitmap.PixelHeight;
        var source = _bitmap.PixelBuffer.ToArray();
        var targetWidth = sourceWidth * scale;
        var targetHeight = sourceHeight * scale;
        var target = new byte[targetWidth * targetHeight * 4];
        var targetRowBytes = targetWidth * 4;

        for (var y = 0; y < sourceHeight; y++)
        {
            // Build one horizontally replicated row, then stamp it `scale` times.
            var rowStart = y * scale * targetRowBytes;
            for (var x = 0; x < sourceWidth; x++)
            {
                var s = ((y * sourceWidth) + x) * 4;
                for (var r = 0; r < scale; r++)
                {
                    var d = rowStart + (((x * scale) + r) * 4);
                    target[d] = source[s];
                    target[d + 1] = source[s + 1];
                    target[d + 2] = source[s + 2];
                    target[d + 3] = source[s + 3];
                }
            }

            for (var r = 1; r < scale; r++)
            {
                Buffer.BlockCopy(target, rowStart, target, rowStart + (r * targetRowBytes), targetRowBytes);
            }
        }

        var scaled = BitmapHelper.CreateFromBgra(targetWidth, targetHeight, target);
        _scaledBitmap = scaled;
        _scaledSourceOf = _bitmap;
        _scaledScale = scale;
        return scaled;
    }

    private void PreviewImage_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_bitmap is null || (!IsActualSize && IsFilteringEnabled))
        {
            return;
        }

        _dragging = true;
        _dragStart = e.GetCurrentPoint(Scroller).Position;
        _dragStartH = Scroller.HorizontalOffset;
        _dragStartV = Scroller.VerticalOffset;
        PreviewImage.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void PreviewImage_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var position = e.GetCurrentPoint(Scroller).Position;
        Scroller.ChangeView(
            _dragStartH - (position.X - _dragStart.X),
            _dragStartV - (position.Y - _dragStart.Y),
            null,
            true);
        e.Handled = true;
    }

    private void PreviewImage_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        PreviewImage.ReleasePointerCaptures();
    }
}
