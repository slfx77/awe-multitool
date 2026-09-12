using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Images;
using System.Collections.ObjectModel;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Settings;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
///     Browses the game's images as rows or thumbnails: every <c>Canv</c> chunk, the loose files beside the
///     containers, and what is still readable in container free space.
/// </summary>
public sealed partial class TexturesTab : UserControl, IDisposable, IAsyncDisposable
{
    /// <summary>The shared native view retaining source binding and preview selection.</summary>
    private GridView Gallery => TextureGallery.ItemsView;

    private readonly LatestOnlyJob _containerJob = new();
    private readonly ExportRun _export;
    private readonly ObservableCollection<CanvasGalleryItem> _gallery = [];
    private readonly LatestOnlyJob _previewJob = new();
    private readonly LatestOnlyJob _cacheClearJob = new();

    private readonly ObservableCollection<ListRow> _sources = [];

    private IReadOnlyList<CanvasSource> _catalogue = [];

    /// <summary>
    ///     False until the constructor finishes. A control declaring an initial state — the Recovered box
    ///     is checked, both filter combos select index 0 — raises its change event during
    ///     <c>InitializeComponent</c>, when the fields those handlers touch are still null.
    /// </summary>
    private bool _constructed;

    private bool _disposed;
    private SharedFolderBinding? _folder;
    private List<CanvasGalleryItem> _items = [];
    private CanvasRef? _selected;
    private CanvasImage? _selectedImage;
    private ITextureSource? _source;
    private CancellationToken _sourceCancellation;
    private ThumbnailLoader<CanvasRef>? _thumbnails;
    private ApplicationThumbnailCache? _thumbnailCache;
    private bool _updatingFilter;
    private CanvasGalleryItem? _previewItem;
    private Task? _viewModeDisposal;

    public TexturesTab()
    {
        InitializeComponent();
        SourceList.ItemsSource = _sources;
        Gallery.ItemsSource = _gallery;
        Gallery.SelectionChanged += Gallery_SelectionChanged;
        TextureGallery.ThumbnailRequested += OnThumbnailRequested;
        ViewModeSelector.SettingsFailed += OnViewSettingsFailed;
        UiText.Language.Changed += OnDisplayLanguageChanged;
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
        _viewModeDisposal = ViewModeSelector.DisposeAsync().AsTask();
        Loaded -= OnLoaded;
        Gallery.SelectionChanged -= Gallery_SelectionChanged;
        TextureGallery.ThumbnailRequested -= OnThumbnailRequested;
        UiText.Language.Changed -= OnDisplayLanguageChanged;
        _folder?.Dispose();
        _containerJob.Dispose();
        _previewJob.Dispose();
        _cacheClearJob.Dispose();
        _export.Dispose();
        _thumbnails?.Dispose();
        TextureGallery.Dispose();
    }

    /// <summary>Drains layout preference writes before the window's display services are released.</summary>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await _viewModeDisposal!;
        ViewModeSelector.SettingsFailed -= OnViewSettingsFailed;
    }

    /// <summary>Reports a storage failure while preserving the browser's chosen layout.</summary>
    private void OnViewSettingsFailed(object? sender, Exception error) => TabChrome.Report(nameof(TexturesTab), error);

    /// <summary>Refreshes retained tile labels and tooltips without decoding or replacing source items.</summary>
    private void OnDisplayLanguageChanged(object? sender, EventArgs args)
    {
        foreach (var item in _items) item.SetDisplayCatalog(UiText.Language.Catalog);
    }

    /// <summary>Uses the window's artwork cache without touching storage or replacing any source.</summary>
    /// <param name="cache">The application cache also available to future media and actor producers.</param>
    public void ConfigureThumbnailCache(ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _thumbnailCache = cache;
        ClearThumbnailCacheButton.IsEnabled = true;
    }

    /// <summary>Clears persistent artwork off the UI thread while retaining current preview and selection.</summary>
    /// <param name="sender">The contextual clear-cache button.</param>
    /// <param name="e">The activation event.</param>
    private async void ClearThumbnailCache_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || _thumbnailCache is not { } cache) return;
        ClearThumbnailCacheButton.IsEnabled = false;
        try
        {
            await _cacheClearJob.RunAsync(token => cache.Clear(token),
                cleared => TabChrome.SetStatusResource(cleared ? "ThumbnailCache.Cleared" : "ThumbnailCache.ClearFailed"));
        }
        catch (Exception error) { TabChrome.Report(nameof(TexturesTab), error); }
        finally { if (!_disposed) ClearThumbnailCacheButton.IsEnabled = true; }
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
            await ViewModeSelector.InitializeAsync(TextureGallery, MainWindow.Instance!.Localization,
                new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Textures"));
            if (_disposed) return;
            _ = new PanelWidthClamp(ContentColumnsGrid, ListColumn, GalleryColumn, SidePanelColumn);

            // Generated at device resolution so a 150% display gets a sharp tile rather than one
            // scaled up by the compositor.
            var scale = XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1.0;
            _thumbnails = new ThumbnailLoader<CanvasRef>(
                DispatcherQueue, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale), scale);

            Preview.SetPlaceholderKey("Viewer.IdleImage");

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

    private async Task LoadAsync(string root, CancellationToken cancellationToken)
    {
        if (_disposed) return;
        cancellationToken.ThrowIfCancellationRequested();
        _sourceCancellation = cancellationToken;
        _containerJob.Cancel();
        _previewJob.Cancel();
        _thumbnails?.ClearSession();
        _source = null;
        _sources.Clear();
        _catalogue = [];
        _selected = null;
        _previewItem = null;
        _selectedImage = null;
        _items.Clear();
        _gallery.Clear();
        ExportContainerButton.IsEnabled = false;
        ExportSelectedButton.IsEnabled = false;
        Preview.SetPlaceholderKey("Viewer.IdleImage");
        TabChrome.SetStatusResource("Status.TexturesTabxaml.1");

        var catalogue = await Task.Run(() => CanvasCatalog.Scan(root, cancellationToken), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || cancellationToken != _sourceCancellation) return;
        _catalogue = catalogue;

        _sources.Clear();
        foreach (var source in catalogue)
        {
            _sources.Add(new CanvasSourceRow
            {
                Source = source,
                Items = source.Live,
                DisplayName = source.DisplayName,
                Summary = $"{source.Live.Count} image(s)"
            });
        }

        var total = catalogue.Sum(source => source.Live.Count);
        var containers = catalogue.Count(source => !source.IsLooseFiles);
        TabChrome.SetStatusResource("Status.TexturesTabxaml.2", total, containers);

        if (_sources.Count > 0)
        {
            SourceList.SelectedIndex = 0;
        }
    }

    private async void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed)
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
        if (!_constructed || _disposed)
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
            result => PresentSource(source, result), _sourceCancellation);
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
        _previewItem = null;
        _selected = null;
        _selectedImage = null;
        _previewJob.Cancel();
        Preview.Clear();
        DetailsFacts.Children.Clear();
        DetailsNote.Visibility = Visibility.Collapsed;
        UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
        ExportSelectedButton.IsEnabled = false;
        _items =
        [
            .. result.Items.Select(item => new CanvasGalleryItem
            {
                Reference = item,
                DisplayName = item.Origin == CanvasOrigin.LooseFile ? Path.GetFileName(item.SourcePath) : item.Name,
                DisplayCatalog = UiText.Language.Catalog
            })
        ];

        // The session must exist before any tile is realized, or the first screenful never decodes.
        var thumbnailSource = result.Source;
        var omtThumbnails = thumbnailSource is OmtTextureSource omt
            ? new OmtThumbnailProducer(omt, _thumbnailCache) : null;
        _thumbnails?.BeginSession((reference, cellPixels, token) =>
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (omtThumbnails is not null) return omtThumbnails.Produce(reference, cellPixels, token);
                var image = CanvasThumbnailer.Fit(thumbnailSource.Decode(reference), cellPixels);
                return new Slfx77.Multitool.Core.Media.DecodedImage(image.Width, image.Height, image.Rgba);
            }
            catch (Exception error) when (LooseImageFile.IsDecodeFailure(error)) { return null; }
        }, _sourceCancellation);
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
        if (!_constructed || _disposed)
        {
            return;
        }

        var name = FilterBox.Text;
        var depth = DepthFilter.SelectedIndex;
        var size = SizeFilter.SelectedIndex;
        var transparentOnly = TransparentOnly.IsChecked == true;

        _updatingFilter = true;
        try
        {
            _gallery.Clear();
            foreach (var item in _items.Where(item => MatchesName(item, name) &&
                     MatchesDepth(item, depth) && MatchesSize(item, size) &&
                     MatchesTransparency(item, transparentOnly)))
            {
                _gallery.Add(item);
            }
            if (_previewItem is { } selected && _gallery.Contains(selected)) Gallery.SelectedItem = selected;
        }
        finally { _updatingFilter = false; }

        ExportContainerButton.IsEnabled = _gallery.Count > 0;
    }

    private static bool MatchesName(CanvasGalleryItem item, string filter) =>
        string.IsNullOrWhiteSpace(filter) ||
        item.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        item.Reference.SourcePath.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        item.Reference.RelativeDirectory.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        item.Reference.ChunkId.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        $"0x{item.Reference.Offset:X}".Contains(filter, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     Depth filter. 24-bit is here because the later games' loose JPEGs and Targas are almost all
    ///     truecolour, and before loose files reported their real depth they matched nothing but "any".
    /// </summary>
    private static bool MatchesDepth(CanvasGalleryItem item, int selection) => selection switch
    {
        1 => item.Reference.Info?.Depth == 8,
        2 => item.Reference.Info?.Depth == 16,
        3 => item.Reference.Info?.Depth == 24,
        4 => item.Reference.Info?.Depth == 32,
        _ => true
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
            _ => true
        };
    }

    private static bool MatchesTransparency(CanvasGalleryItem item, bool required) =>
        !required || item.Reference.Info?.HasTransparency == true;

    /// <summary>Connects the shared gallery's completed tile bindings to the typed source decoder.</summary>
    /// <param name="sender">The retained shared thumbnail gallery.</param>
    /// <param name="tile">The exact source tile whose thumbnail is requested.</param>
    private void OnThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (!_disposed && tile is CanvasGalleryItem item) _thumbnails?.Request(item);
    }

    /// <summary>Retires prior preview pixels and work before adopting a new focus or clearing selection.</summary>
    private async void Gallery_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed || _updatingFilter ||
            Gallery.SelectedItem is not CanvasGalleryItem focused || ReferenceEquals(focused, _previewItem))
        {
            return;
        }

        try
        {
            _previewItem = focused;
            _previewJob.Cancel();
            _selectedImage = null;
            Preview.Clear();
            DetailsFacts.Children.Clear();
            DetailsNote.Text = string.Empty;
            DetailsNote.Visibility = Visibility.Collapsed;
            if (Gallery.SelectedItem is not CanvasGalleryItem item)
            {
                _selected = null;
                ExportSelectedButton.IsEnabled = false;
                UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
                return;
            }

            _selected = item.Reference;
            UiText.SetValue(DetailsName, TextBlock.TextProperty, item.Reference.Name);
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
                image => ShowPreview(reference, image), _sourceCancellation);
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
        if (!_constructed || _disposed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = showingDetails ? Visibility.Collapsed : Visibility.Visible;
    }
}
