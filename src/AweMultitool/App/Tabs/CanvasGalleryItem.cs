using System.ComponentModel;
using System.Runtime.CompilerServices;
using AweMultitool.Core.Formats.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AweMultitool;

/// <summary>One tile in the texture gallery.</summary>
/// <remarks>
/// Not a <see cref="ListRow"/>: a tile has no chevron, indent or summary, and it does need a
/// thumbnail that arrives later. <see cref="Thumbnail"/> binds <c>OneWay</c>, so
/// <see cref="SetThumbnail"/> must be called on the UI thread — raising the change from a background
/// continuation throws.
/// </remarks>
public sealed class CanvasGalleryItem : INotifyPropertyChanged
{
    private ImageSource? _thumbnail;
    private bool _broken;

    public required CanvasRef Reference { get; init; }

    public required string DisplayName { get; init; }

    /// <summary>Geometry and depth, or why neither is known.</summary>
    public string Caption
    {
        get
        {
            if (Reference.Info is not { } info)
            {
                return "unreadable header";
            }

            return Reference.Origin == CanvasOrigin.LooseFile
                ? $"{info.Width}×{info.Height}"
                : $"{info.Width}×{info.Height} · {info.Depth}-bit";
        }
    }

    public string Badge => Reference.Origin switch
    {
        CanvasOrigin.Recovered => "recovered",
        CanvasOrigin.LooseFile => "loose",
        _ => "",
    };

    public Visibility BadgeVisibility =>
        Badge.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        private set
        {
            _thumbnail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlaceholderVisibility));
        }
    }

    /// <summary>Shown until a thumbnail arrives, and permanently for a tile that would not decode.</summary>
    public Visibility PlaceholderVisibility =>
        _thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

    public string PlaceholderGlyph => _broken ? "" : "";

    /// <summary>
    /// Whether the gallery currently has this tile realized. The loader reads it to skip work for
    /// tiles that have scrolled away, and re-checks it before applying a result. UI thread only.
    /// </summary>
    internal bool IsRealized { get; set; }

    /// <summary>Whether this tile has already been queued in the current session.</summary>
    internal bool IsRequested { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Size to draw the thumbnail at, in DIPs, so one thumbnail pixel covers exactly one device pixel.
    /// </summary>
    /// <remarks>
    /// Binding these rather than capping the element at a fixed size is what keeps the art sharp. The
    /// thumbnail has already been scaled by a whole number; letting the layout fit it into a 96-DIP box
    /// would scale it again by a fraction, and every 8x8 glyph in the font would come out soft.
    /// </remarks>
    public double ThumbnailWidth { get; private set; }

    public double ThumbnailHeight { get; private set; }

    /// <summary>Attaches a decoded thumbnail. UI thread only.</summary>
    /// <param name="deviceScale">Device pixels per DIP, from the tile's <c>XamlRoot</c>.</param>
    internal void SetThumbnail(WriteableBitmap? source, double deviceScale)
    {
        _broken = source is null;

        if (source is not null && deviceScale > 0)
        {
            ThumbnailWidth = source.PixelWidth / deviceScale;
            ThumbnailHeight = source.PixelHeight / deviceScale;
            OnPropertyChanged(nameof(ThumbnailWidth));
            OnPropertyChanged(nameof(ThumbnailHeight));
        }

        Thumbnail = source;

        if (_broken)
        {
            OnPropertyChanged(nameof(PlaceholderGlyph));
        }
    }

    /// <summary>Drops the thumbnail so a new session starts clean.</summary>
    internal void Reset()
    {
        _broken = false;
        IsRequested = false;
        Thumbnail = null;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
