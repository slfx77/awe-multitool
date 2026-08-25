using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
/// Browses the game's images as a gallery: every <c>Canv</c> chunk, the loose files beside the
/// containers, and what is still readable in container free space.
/// </summary>
/// <remarks>
/// A gallery rather than a list because the names carry almost nothing — <c>16a</c>, <c>800</c> and
/// <c>canvas_0001a2f0</c> say nothing about what they draw, and most of the art is a sprite frame or a
/// font glyph that is recognisable at a glance and by no other means.
/// </remarks>
public sealed partial class TexturesTab : UserControl, IDisposable
{
    /// <summary>Gallery cell size in DIPs; the tile art is generated for this square.</summary>
    private const int ThumbnailCellDips = 96;

    private readonly ObservableCollection<ListRow> _sources = [];
    private readonly ObservableCollection<CanvasGalleryItem> _gallery = [];
    private readonly LatestOnlyJob _containerJob = new();
    private readonly LatestOnlyJob _previewJob = new();
    private readonly ExportRun _export;

    private IReadOnlyList<CanvasSource> _catalogue = [];
    private List<CanvasGalleryItem> _items = [];
    private ThumbnailLoader? _thumbnails;
    private ITextureSource? _source;
    private CanvasRef? _selected;
    private CanvasImage? _selectedImage;

    /// <summary>
    /// False until the constructor finishes. A control declaring an initial state — the Recovered box
    /// is checked, both filter combos select index 0 — raises its change event during
    /// <c>InitializeComponent</c>, when the fields those handlers touch are still null.
    /// </summary>
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;

    public TexturesTab()
    {
        InitializeComponent();
        SourceList.ItemsSource = _sources;
        Gallery.ItemsSource = _gallery;
        _export = new ExportRun(ExportProgress, ExportStatus);

        Loaded += OnLoaded;
        _constructed = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _folder?.Dispose();
        _containerJob.Dispose();
        _previewJob.Dispose();
        _export.Dispose();
        _thumbnails?.Dispose();
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            _ = new PanelWidthClamp(ContentColumnsGrid, ListColumn, GalleryColumn, SidePanelColumn);

            // Generated at device resolution so a 150% display gets a sharp tile rather than one
            // scaled up by the compositor.
            var scale = XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1.0;
            _thumbnails = new ThumbnailLoader(
                DispatcherQueue, (int)Math.Round(ThumbnailCellDips * scale), scale);

            Preview.SetPlaceholder("Select an image to preview.");

            _folder = new SharedFolderBinding(
                this, nameof(TexturesTab), path => FolderText.Text = path, LoadAsync);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Shared: the pick moves every tab, and this one reloads through the binding.
            if (_folder is { } binding)
            {
                await binding.PickAsync();
            }
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private async Task LoadAsync(string root)
    {
        TabChrome.SetStatus("Scanning for images…");

        var catalogue = await Task.Run(() => CanvasCatalog.Scan(root));
        _catalogue = catalogue;

        _sources.Clear();
        foreach (var source in catalogue)
        {
            _sources.Add(new CanvasSourceRow
            {
                Source = source,
                Items = source.Live,
                DisplayName = source.DisplayName,
                Summary = $"{source.Live.Count} image(s)",
            });
        }

        var total = catalogue.Sum(source => source.Live.Count);
        var containers = catalogue.Count(source => !source.IsLooseFiles);
        TabChrome.SetStatus($"Found {total} image(s) across {containers} container(s) and loose files.");

        if (_sources.Count > 0)
        {
            SourceList.SelectedIndex = 0;
        }
    }

    private async void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed)
        {
            return;
        }

        try
        {
            await ShowSourceAsync();
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private async void Recovered_Changed(object sender, RoutedEventArgs e)
    {
        if (!_constructed)
        {
            return;
        }

        try
        {
            await ShowSourceAsync();
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Reads the selected container and rebuilds the gallery from it.</summary>
    private async Task ShowSourceAsync()
    {
        if (SourceList.SelectedItem is not CanvasSourceRow row || row.Source is null)
        {
            return;
        }

        var source = row.Source;
        var includeRecovered = RecoveredCheckBox.IsChecked == true && !source.IsLooseFiles;

        await _containerJob.RunAsync(
            _ => ReadSource(source, includeRecovered),
            result => PresentSource(source, result));
    }

    private static (ITextureSource Source, IReadOnlyList<CanvasRef> Items) ReadSource(
        CanvasSource source, bool includeRecovered)
    {
        var opened = source.Open();
        if (opened is not OmtTextureSource container)
        {
            return (opened, CanvasSourceRow.Sorted(source.Live));
        }

        var items = source.Live.AsEnumerable();

        if (includeRecovered)
        {
            try
            {
                // A carved payload identical to a live chunk is a stale copy left by a rewrite, not a
                // recovery, so showing both would only duplicate the tile.
                items = items.Concat(
                    CanvasCatalog.Recover(source.Path, container.Container)
                        .Where(item => !item.IsDuplicateOfLiveChunk));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                // A container that will not carve still shows its live images.
            }
        }

        return (opened, CanvasSourceRow.Sorted(items));
    }

    private void PresentSource(
        CanvasSource source, (ITextureSource Source, IReadOnlyList<CanvasRef> Items) result)
    {
        _source = result.Source;
        _items = [.. result.Items.Select(item => new CanvasGalleryItem
        {
            Reference = item,
            DisplayName = item.Name,
        })];

        // The session must exist before any tile is realized, or the first screenful never decodes.
        _thumbnails?.BeginSession(result.Source);
        ApplyFilter();

        var recovered = result.Items.Count(item => item.Origin == CanvasOrigin.Recovered);
        TabChrome.SetStatus(recovered > 0
            ? $"{source.DisplayName}: {result.Items.Count} image(s), {recovered} recovered."
            : $"{source.DisplayName}: {result.Items.Count} image(s).");
    }

    private void Filter_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (!_constructed)
        {
            return;
        }

        var name = FilterBox.Text;
        var depth = DepthFilter.SelectedIndex;
        var size = SizeFilter.SelectedIndex;
        var transparentOnly = TransparentOnly.IsChecked == true;

        _gallery.Clear();
        foreach (var item in _items)
        {
            // Tiles are reused across filter passes, so a stale thumbnail would otherwise persist
            // against a recycled container.
            item.IsRealized = false;

            if (MatchesName(item, name) &&
                MatchesDepth(item, depth) &&
                MatchesSize(item, size) &&
                MatchesTransparency(item, transparentOnly))
            {
                _gallery.Add(item);
            }
        }

        ExportContainerButton.IsEnabled = _gallery.Count > 0;
    }

    private static bool MatchesName(CanvasGalleryItem item, string filter) =>
        string.IsNullOrWhiteSpace(filter) ||
        item.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Depth filter. 24-bit is here because the later games' loose JPEGs and Targas are almost all
    /// truecolour, and before loose files reported their real depth they matched nothing but "any".
    /// </summary>
    private static bool MatchesDepth(CanvasGalleryItem item, int selection) => selection switch
    {
        1 => item.Reference.Info?.Depth == 8,
        2 => item.Reference.Info?.Depth == 16,
        3 => item.Reference.Info?.Depth == 24,
        4 => item.Reference.Info?.Depth == 32,
        _ => true,
    };

    private static bool MatchesSize(CanvasGalleryItem item, int selection)
    {
        if (selection == 0)
        {
            return true;
        }

        if (item.Reference.Info is not { } info)
        {
            return false;
        }

        var longest = Math.Max(info.Width, info.Height);
        return selection switch
        {
            1 => longest <= 16,
            2 => longest is > 16 and <= 128,
            3 => longest > 128,
            _ => true,
        };
    }

    private static bool MatchesTransparency(CanvasGalleryItem item, bool required) =>
        !required || item.Reference.Info?.HasTransparency == true;

    private void Gallery_ContainerContentChanging(
        ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is not CanvasGalleryItem item)
        {
            return;
        }

        if (args.InRecycleQueue)
        {
            item.IsRealized = false;
            return;
        }

        // Phase 0 must run the template's bindings normally, so the thumbnail request waits for a
        // later phase rather than marking the container handled.
        if (args.Phase == 0)
        {
            args.RegisterUpdateCallback(1, Gallery_ContainerContentChanging);
            return;
        }

        item.IsRealized = true;
        _thumbnails?.Request(item);
    }

    private async void Gallery_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed)
        {
            return;
        }

        try
        {
            if (Gallery.SelectedItem is not CanvasGalleryItem item)
            {
                _selected = null;
                _selectedImage = null;
                ExportSelectedButton.IsEnabled = false;
                Preview.Clear();
                return;
            }

            _selected = item.Reference;
            ExportSelectedButton.IsEnabled = true;
            Preview.SetLoading(true);

            var reference = item.Reference;
            var source = _source;
            if (source is null)
            {
                return;
            }

            await _previewJob.RunAsync(
                _ => source.Decode(reference),
                image => ShowPreview(reference, image));
        }
        catch (Exception ex)
        {
            Preview.SetLoading(false);
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private void ShowPreview(CanvasRef reference, CanvasImage image)
    {
        // Kept as straight RGBA: the export writer wants it that way, and premultiplying is only for
        // what goes on screen.
        _selectedImage = image;
        Preview.SetSource(BitmapHelper.CreateFromRgba(image.Width, image.Height, image.Rgba));
        UpdateDetails(reference, image);
    }

    private void PanelSelector_SelectionChanged(
        SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = showingDetails ? Visibility.Collapsed : Visibility.Visible;
    }
}
