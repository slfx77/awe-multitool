using CommunityToolkit.WinUI.Controls;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Playback;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Images;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

/// <summary>Browses exact cabinet records with persistent selection, bounded standalone previews and captured exports.</summary>
public sealed class ArchiveTab : UserControl, IAsyncDisposable
{
    private const long MaximumPreviewBytes = 64L * 1024 * 1024;
    private const long MaximumPreviewPixels = 16L * 1024 * 1024;
    private readonly BrowserFilterController<ArchiveGalleryItem> _filter =
        new(static item => new[] { item.Entry.OriginalPath, item.Entry.Reference.Path, item.Entry.ExportPath });
    private readonly BrowserFilterToolbar _toolbar = new();
    private readonly ThumbnailCacheControl _cacheActions = new();
    private readonly BrowserTypeFilterSelection _assetTypes = new();
    private readonly BrowserTypeFilterControl _typeFilters = new();
    private readonly ThumbnailGallery _gallery = new() { ViewMode = BrowserViewMode.List };
    private readonly Dictionary<CabinetCatalogEntry, ArchiveGalleryItem> _tiles = new(ReferenceEqualityComparer.Instance);
    private readonly CheckBox _readableOnly = new();
    private readonly CheckBox _renamedOnly = new();
    private LocalizationController? _localization;
    private WindowWorkflowContext? _workflowContext;
    private ApplicationThumbnailCache? _thumbnailCache;
    private ThumbnailLoader<AssetReference>? _thumbnails;
    private BrowserLease? _thumbnailLease;
    private Task _thumbnailRetirement = Task.CompletedTask;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly TextBlock _previewStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _exportStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _export = new();
    private readonly Button _cancelExport = new();
    private readonly NativeMediaPreview _playback = new()
    {
        IsAudioOnly = true, ShowAudioWaveform = true, Volume = 0.8, Visibility = Visibility.Collapsed
    };
    private readonly ImagePreviewControl _image = new() { Visibility = Visibility.Collapsed };
    private readonly Grid _preview = new() { RowSpacing = 8 };
    private AssetCheckSelection<CabinetCatalogEntry>? _selection;
    private readonly List<Task> _pending = [];
    private readonly NativeMediaSession _media;
    private ExploreWorkspace? _workspace;
    private InstallShieldAssetSource? _source;
    private CabinetCatalogEntry? _focused;
    private CancellationTokenSource? _previewWork;
    private CancellationTokenSource? _exportWork;
    private bool _updatingSelection;
    private bool _disposed;
    private bool _playbackFailed;
    private int _previewVersion;
    private Task? _disposeTask;

    /// <summary>Creates one persistent catalog and preview surface shared by Data and Assets.</summary>
    public ArchiveTab()
    {
        _media = new NativeMediaSession(_playback);
        _media.Failed += OnPlaybackFailed;
        var root = new Grid { Margin = new Thickness(16), RowSpacing = 8 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AutomationProperties.SetAutomationId(_toolbar, "Archive.FilterToolbar");
        _toolbar.SearchChanged += OnSearchChanged;
        _toolbar.SettingsFailed += OnViewSettingsFailed;
        _cacheActions.Failed += OnThumbnailCacheFailed;
        _toolbar.Actions = _cacheActions;
        var filters = new StackPanel { Spacing = 8 };
        filters.Children.Add(_typeFilters);
        _assetTypes.Changed += OnAssetTypesChanged;
        UiText.Bind(_readableOnly, ContentControl.ContentProperty, "Archive.ReadableOnly");
        UiText.Bind(_renamedOnly, ContentControl.ContentProperty, "Archive.RenamedOnly");
        AutomationProperties.SetAutomationId(_readableOnly, "Archive.Filter.Readable");
        AutomationProperties.SetAutomationId(_renamedOnly, "Archive.Filter.Renamed");
        _readableOnly.Checked += OnFilterChanged;
        _readableOnly.Unchecked += OnFilterChanged;
        _renamedOnly.Checked += OnFilterChanged;
        _renamedOnly.Unchecked += OnFilterChanged;
        filters.Children.Add(_readableOnly);
        filters.Children.Add(_renamedOnly);
        _toolbar.Filters = filters;
        root.Children.Add(_toolbar);
        AutomationProperties.SetAutomationId(_summary, "Archive.Summary");
        AutomationProperties.SetAutomationId(_details, "Archive.Details");
        AutomationProperties.SetAutomationId(_previewStatus, "Archive.PreviewStatus");
        AutomationProperties.SetAutomationId(_exportStatus, "Archive.ExportStatus");
        Grid.SetRow(_summary, 1); root.Children.Add(_summary);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 220 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        body.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 220 });
        _gallery.ItemsView.IsSynchronizedWithCurrentItem = false;
        _gallery.ItemsView.ItemsSource = _filter.VisibleItems;
        _gallery.ItemsView.SelectionChanged += OnSelectionChanged;
        _gallery.ItemsView.ContainerContentChanging += OnContainerContentChanging;
        _gallery.ThumbnailRequested += OnThumbnailRequested;
        AutomationProperties.SetAutomationId(_gallery.ItemsView, "Archive.Entries");
        body.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardBorderStyle"], Child = _gallery });
        var splitter = new GridSplitter { Style = (Style)Application.Current.Resources["MultitoolColumnSplitterStyle"] };
        AutomationProperties.SetAutomationId(splitter, "Archive.Splitter");
        Grid.SetColumn(splitter, 1); body.Children.Add(splitter);
        var right = new Grid { RowSpacing = 8 };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition());
        right.Children.Add(_details);
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition());
        _preview.Children.Add(_previewStatus);
        AutomationProperties.SetAutomationId(_playback, "Archive.Playback");
        Grid.SetRow(_playback, 1); _preview.Children.Add(_playback);
        Grid.SetRow(_image, 2); _preview.Children.Add(_image);
        Grid.SetRow(_preview, 1); right.Children.Add(_preview);
        right.Margin = new Thickness(12);
        var previewCard = new Border { Style = (Style)Application.Current.Resources["CardBorderStyle"], Child = right };
        Grid.SetColumn(previewCard, 2); body.Children.Add(previewCard);
        Grid.SetRow(body, 2); root.Children.Add(body);
        var footer = new StackPanel { Spacing = 8 };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var select = new Button();
        ConfigureButton(select, "Archive.SelectVisible", "Archive.SelectVisible", (_, _) => CheckVisible());
        var clear = new Button();
        ConfigureButton(clear, "Archive.ClearSelection", "Archive.ClearSelection", (_, _) =>
        {
            if (CurrentSelectionSnapshot() is not { } snapshot) return;
            _selection!.Clear(snapshot);
        });
        ConfigureButton(_export, "Archive.Export", "Archive.Export", (_, _) => Track(ExportAsync()));
        ConfigureButton(_cancelExport, "Archive.CancelExport", "Archive.CancelExport", (_, _) => _exportWork?.Cancel());
        _export.IsEnabled = _cancelExport.IsEnabled = false;
        actions.Children.Add(select); actions.Children.Add(clear); actions.Children.Add(_export); actions.Children.Add(_cancelExport);
        footer.Children.Add(actions); footer.Children.Add(_exportStatus);
        var scope = UiText.Label("Archive.Scope");
        scope.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(scope);
        Grid.SetRow(footer, 3); root.Children.Add(footer);
        Content = root;
    }

    /// <summary>Binds retained presentation to its existing window source, localization and workflow preference owners.</summary>
    /// <param name="context">The existing source policy and borrowed services belonging to this pane's window.</param>
    /// <param name="viewSettings">The archive workflow's layout preference in the common settings store.</param>
    /// <param name="thumbnailCache">The window's existing bounded persistent artwork cache.</param>
    /// <exception cref="ArgumentNullException">A required owner or workflow preference is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane is already disposed.</exception>
    /// <exception cref="InvalidOperationException">The pane was previously bound.</exception>
    internal void Bind(WindowWorkflowContext context, BrowserViewSettings viewSettings,
        ApplicationThumbnailCache thumbnailCache)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(viewSettings);
        ArgumentNullException.ThrowIfNull(thumbnailCache);
        if (_workspace is not null) throw new InvalidOperationException("Archive pane is already bound.");
        var workspace = context.Workspace;
        var localization = context.Window.Localization;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, localization);
        _workflowContext = context;
        _workspace = workspace;
        _localization = localization;
        _thumbnailCache = thumbnailCache;
        _cacheActions.Initialize(thumbnailCache, localization, "Archive.ThumbnailCache.Clear");
        _typeFilters.Initialize(_assetTypes, localization, "Archive.Filter.Types");
        workspace.Changed += OnSourceChanged;
        localization.Language.Changed += OnDisplayLanguageChanged;
        Track(InitializeToolbarAsync(viewSettings));
        OnSourceChanged(workspace, EventArgs.Empty);
    }

    /// <summary>Uses the shared view selector's retained settings reader and reports initialization failures beside the workflow.</summary>
    /// <param name="settings">The already constructed workflow preference; this method creates no parallel storage owner.</param>
    private async Task InitializeToolbarAsync(BrowserViewSettings settings)
    {
        try { await _toolbar.InitializeAsync(_gallery, _localization!, settings); }
        catch (Exception error) { if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, error.Message); }
    }

    /// <summary>Reports recoverable view preference storage failures without changing the source or chosen mode.</summary>
    /// <param name="sender">The retained shared browser toolbar.</param><param name="error">The original storage failure.</param>
    private void OnViewSettingsFailed(object? sender, Exception error)
    {
        if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, error.Message);
    }

    /// <summary>Reports shared cache-action failures through the existing archive workflow diagnostics.</summary>
    /// <param name="sender">The shared contextual cache control.</param>
    /// <param name="error">The original failure, also represented by localized inline status.</param>
    private void OnThumbnailCacheFailed(object? sender, Exception error)
    {
        if (!_disposed) _workflowContext?.Window.ReportFailure(nameof(ArchiveTab), error);
    }

    /// <summary>Refreshes existing metadata bindings without decoding, filtering or changing preview and export selection.</summary>
    /// <param name="sender">The window's live language service.</param><param name="args">The applied display-language change.</param>
    private void OnDisplayLanguageChanged(object? sender, EventArgs args)
    {
        if (_disposed || _localization is null) return;
        foreach (var tile in _tiles.Values) tile.SetDisplayCatalog(_localization.Language.Catalog);
    }

    /// <summary>Switches metadata/preview presentation without changing the catalog or selected export identities.</summary>
    public void ShowView(string view)
    {
        var visibility = view == "assets" ? Visibility.Visible : Visibility.Collapsed;
        if (_preview.Visibility == visibility) return;
        _preview.Visibility = visibility;
        if (view != "assets") ClearPreview();
        else if (_focused is { } entry) Track(PreviewAsync(entry));
    }

    /// <summary>Applies centralized text and stable UI automation identity to an action.</summary>
    private static void ConfigureButton(Button button, string textKey, string automationId, RoutedEventHandler handler)
    {
        UiText.Bind(button, ContentControl.ContentProperty, textKey);
        UiText.Bind(button, AutomationProperties.NameProperty, textKey);
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += handler;
    }

    /// <summary>Retains asynchronous handlers and their completed failures until owned shutdown observes them.</summary>
    private void Track(Task task)
    {
        _pending.RemoveAll(item => item.IsCompletedSuccessfully);
        _pending.Add(task);
    }

    /// <summary>Replaces the catalog after source publication; an already-captured export keeps its separate lease.</summary>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_disposed) return;
        RetireThumbnails();
        ClearPreview();
        if (_selection is not null) _selection.Changed -= OnChecksChanged;
        _selection = null;
        var snapshot = _workspace?.Session.Current;
        _source = snapshot?.Source as InstallShieldAssetSource;
        if (_source is not null)
        {
            _selection = new AssetCheckSelection<CabinetCatalogEntry>(snapshot!, _source.Catalog,
                static _ => Array.Empty<CabinetCatalogEntry>(), static entry => entry.Reference);
            _selection.Changed += OnChecksChanged;
        }
        _focused = null;
        UiText.SetValue(_details, TextBlock.TextProperty, string.Empty);
        _updatingSelection = true;
        try
        {
            _gallery.ItemsView.SelectedItem = null;
            _tiles.Clear();
            if (_selection is { } selection)
                foreach (var entry in _source!.Catalog)
                {
                    var name = Path.GetFileName(entry.OriginalPath);
                    _tiles.Add(entry, new ArchiveGalleryItem(entry, selection, CurrentSelectionSnapshot,
                        _localization!.Language.Catalog)
                    {
                        Reference = entry.Reference,
                        DisplayName = name.Length > 0 ? name : entry.Reference.Path
                    });
                }
            _filter.ReplaceItems(_tiles.Values);
            _assetTypes.ReplaceOptions(CabinetAssetTypeHints.CreateOptions(_tiles.Keys), resetSelection: true);
        }
        finally { _updatingSelection = false; }
        ApplyFilter();
    }

    /// <summary>Uses the window's existing source opening; identical catalog IDs do not authorize a stale callback.</summary>
    private BrowserSnapshot? CurrentSelectionSnapshot()
    {
        var snapshot = _workspace?.Session.Current;
        return !_disposed && snapshot is not null && !snapshot.CancellationToken.IsCancellationRequested &&
               ReferenceEquals(snapshot, _selection?.Snapshot) && ReferenceEquals(snapshot.Source, _source)
            ? snapshot : null;
    }

    /// <summary>Refreshes only changed native check bindings after the existing owner commits one coherent batch.</summary>
    /// <param name="sender">The current source's fixed catalog selection.</param><param name="args">Its final changed node states.</param>
    private void OnChecksChanged(object? sender, AssetChecksChangedEventArgs<CabinetCatalogEntry> args)
    {
        if (_disposed || !ReferenceEquals(sender, _selection)) return;
        foreach (var change in args.Changes)
            if (_tiles.TryGetValue(change.Node, out var tile)) tile.RefreshChecks();
        UpdateSelectionStatus();
    }

    /// <summary>Applies native search input through the shared retained projection.</summary>
    /// <param name="sender">The common browser toolbar.</param><param name="args">The changed query.</param>
    private void OnSearchChanged(object? sender, EventArgs args) => ApplyFilter();

    /// <summary>Combines domain checkbox predicates with the same search projection.</summary>
    /// <param name="sender">One contextual archive filter.</param><param name="args">Its new native check state.</param>
    private void OnFilterChanged(object sender, RoutedEventArgs args) => ApplyFilter();

    /// <summary>Refreshes visibility without changing the existing export-check owner or focused preview.</summary>
    /// <param name="sender">The retained kind-selection model.</param>
    /// <param name="args">The completed selection change.</param>
    private void OnAssetTypesChanged(object? sender, EventArgs args)
    {
        if (!_updatingSelection) ApplyFilter();
    }

    /// <summary>Filters existing tile objects while retaining hidden checks, focused preview and the shared layout state.</summary>
    private void ApplyFilter()
    {
        if (_disposed) return;
        var readableOnly = _readableOnly.IsChecked == true;
        var renamedOnly = _renamedOnly.IsChecked == true;
        _updatingSelection = true;
        try
        {
            _filter.SetFilter(_toolbar.Query, tile => _assetTypes.IsSelected(tile.KindId) && (!readableOnly || tile.Entry.CanRead) &&
                (!renamedOnly || tile.Entry.HasConflictingPath));
            _gallery.ItemsView.SelectedItem = _focused is { } entry && _tiles.TryGetValue(entry, out var focused) &&
                _filter.VisibleItems.Contains(focused) ? focused : null;
        }
        finally { _updatingSelection = false; }
        UpdateSelectionStatus();
    }

    /// <summary>Checks the visible original records in one existing-controller batch without selecting a preview.</summary>
    private void CheckVisible()
    {
        if (CurrentSelectionSnapshot() is not { } snapshot) return;
        _selection!.Apply(snapshot, _filter.VisibleItems.Select(tile => new AssetCheckChange<CabinetCatalogEntry>(tile.Entry, true)));
    }

    /// <summary>Uses native keyboard or pointer row selection only for preview focus; checks have a separate binding.</summary>
    /// <param name="sender">The shared gallery's native single-selection surface.</param><param name="args">Its selection notification.</param>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_disposed || _updatingSelection || _filter.IsUpdating || CurrentSelectionSnapshot() is null ||
            _gallery.ItemsView.SelectedItem is not ArchiveGalleryItem tile ||
            !_tiles.TryGetValue(tile.Entry, out var current) || !ReferenceEquals(current, tile)) return;
        Focus(tile.Entry);
    }

    /// <summary>Adds exact cabinet record automation identity while the shared control supplies accessible metadata and recycling.</summary>
    /// <param name="sender">The retained native gallery.</param><param name="args">The current or recycled container.</param>
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) args.ItemContainer.ClearValue(AutomationProperties.AutomationIdProperty);
        else if (!_disposed && args.Item is ArchiveGalleryItem tile && _tiles.TryGetValue(tile.Entry, out var current) &&
                 ReferenceEquals(current, tile))
            AutomationProperties.SetAutomationId(args.ItemContainer, "Archive." + tile.Entry.Reference.Path);
    }

    /// <summary>Queues actual image artwork only for a realized record in the current source snapshot.</summary>
    /// <param name="sender">The retained shared gallery.</param>
    /// <param name="tile">The realized tile whose source identity must still belong to this catalog.</param>
    private void OnThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (_disposed || tile is not ArchiveGalleryItem item || !item.CanRequestThumbnail ||
            CurrentSelectionSnapshot() is not { } snapshot ||
            !_tiles.TryGetValue(item.Entry, out var current) || !ReferenceEquals(current, item)) return;
        try { (_thumbnails ?? CreateThumbnailLoader(snapshot)).Request(item); }
        catch (Exception error)
        {
            if (!_disposed && ReferenceEquals(snapshot, CurrentSelectionSnapshot()))
                UiText.SetValue(_previewStatus, TextBlock.TextProperty, error.Message);
        }
    }

    /// <summary>Creates one bounded shared worker borrowing an explicitly retained cabinet source.</summary>
    /// <param name="snapshot">The exact current catalog snapshot captured before loader construction.</param>
    /// <returns>A newly configured loader that never waits for an older source's worker on the UI thread.</returns>
    /// <exception cref="InvalidOperationException">The supplied source no longer owns this archive catalog.</exception>
    private ThumbnailLoader<AssetReference> CreateThumbnailLoader(BrowserSnapshot snapshot)
    {
        if (!ReferenceEquals(snapshot, CurrentSelectionSnapshot()) || snapshot.Source is not InstallShieldAssetSource source)
            throw new InvalidOperationException("The thumbnail source is no longer the current cabinet.");
        var lease = snapshot.AcquireLease();
        ThumbnailLoader<AssetReference>? loader = null;
        try
        {
            var scale = XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1.0;
            var producer = new CabinetImageThumbnailProducer(source, _thumbnailCache);
            loader = new ThumbnailLoader<AssetReference>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale);
            // This new loader has no prior worker, so BeginSession has nothing to synchronously drain.
            loader.BeginSession(producer.Produce, snapshot.CancellationToken);
            _thumbnailLease = lease;
            _thumbnails = loader;
            return loader;
        }
        catch
        {
            _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, RetireThumbnailOwnerAsync(loader, lease));
            throw;
        }
    }

    /// <summary>Detaches a source immediately while its shared worker drains asynchronously under the captured lease.</summary>
    private void RetireThumbnails()
    {
        var loader = _thumbnails;
        var lease = _thumbnailLease;
        _thumbnails = null;
        _thumbnailLease = null;
        if (loader is not null || lease is not null)
            _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, RetireThumbnailOwnerAsync(loader, lease));
    }

    /// <summary>Releases source ownership only after the detached worker stops using its decoder and cache.</summary>
    /// <param name="loader">The detached shared worker, or null if construction failed before creating one.</param>
    /// <param name="lease">The source retained through worker completion.</param>
    /// <returns>Completion including independently preserved worker and source cleanup failures.</returns>
    private static async Task RetireThumbnailOwnerAsync(ThumbnailLoader<AssetReference>? loader, BrowserLease? lease)
    {
        Exception? failure = null;
        try { if (loader is not null) await loader.DisposeAsync(); }
        catch (Exception error) { failure = error; }
        try { if (lease is not null) await lease.DisposeAsync(); }
        catch (Exception error)
        {
            failure = failure is null ? error : new AggregateException(
                "Archive thumbnail worker and source cleanup both failed.", failure, error);
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Shows selected counts independently of the current filter or focused preview row.</summary>
    private void UpdateSelectionStatus()
    {
        var count = _selection?.SelectedCount ?? 0;
        UiText.Bind(_summary, TextBlock.TextProperty, "Archive.Counts", _filter.VisibleItems.Count, _source?.Catalog.Count ?? 0, count);
        _export.IsEnabled = !_disposed && count > 0 && _exportWork is null;
    }

    /// <summary>Shows original identity and its planned export destination before attempting any preview.</summary>
    private void Focus(CabinetCatalogEntry entry)
    {
        if (CurrentSelectionSnapshot() is null || _selection?.ContainsNode(entry) != true ||
            ReferenceEquals(_focused, entry)) return;
        _focused = entry;
        UiText.Bind(_details, TextBlock.TextProperty, "Archive.Details", entry.OriginalPath, entry.Reference.Path, entry.Volume,
            entry.Offset, entry.Length, entry.StoredLength, entry.ExportPath,
            entry.HasConflictingPath ? new UiTextArgument("Archive.Collision") : (object)string.Empty);
        if (_preview.Visibility == Visibility.Visible) Track(PreviewAsync(entry));
    }

    /// <summary>Cancels obsolete reads, hides contextual image controls and releases preview state without affecting export selection.</summary>
    private void ClearPreview()
    {
        _previewVersion++;
        _playbackFailed = false;
        try { _previewWork?.Cancel(); }
        finally
        {
            try { ReleaseWavePreview(); }
            finally
            {
                _image.Visibility = Visibility.Collapsed;
                _image.Clear();
                UiText.SetValue(_previewStatus, TextBlock.TextProperty, string.Empty);
            }
        }
    }

    /// <summary>Detaches the borrowed player before retiring the prepared file and its source lease.</summary>
    private void ReleaseWavePreview()
    {
        try { Track(RetirePlaybackAsync()); }
        finally
        {
            _playback.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Prepares a bounded current image or leased WAVE file with shared streaming PCM waveforms and contextual controls.</summary>
    private async Task PreviewAsync(CabinetCatalogEntry entry)
    {
        var selection = _selection;
        var snapshot = CurrentSelectionSnapshot();
        if (selection is null || snapshot is null || !selection.ContainsNode(entry)) return;
        ClearPreview();
        var version = _previewVersion;
        var lease = _workspace?.Session.AcquireCurrent();
        if (lease?.Snapshot.Source is not InstallShieldAssetSource source || !ReferenceEquals(source, _source) ||
            !ReferenceEquals(lease.Snapshot, snapshot) || !ReferenceEquals(selection, _selection))
        {
            if (lease is not null) await lease.DisposeAsync();
            return;
        }
        CabinetEntryMaterialization? materialized = null;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(lease.Snapshot.CancellationToken);
        _previewWork = work;
        var token = work.Token;
        try
        {
            if (!entry.CanRead || entry.Length > MaximumPreviewBytes)
            { UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.PreviewLimit"); return; }
            UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.Loading");
            materialized = await CabinetEntryMaterialization.CreateAsync(source, entry.Reference, token);
            var preparedPath = materialized.FilePath;
            var result = await Task.Run(async () =>
            {
                token.ThrowIfCancellationRequested();
                var header = new byte[12];
                using (var probe = File.OpenRead(preparedPath))
                    _ = await probe.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken: token);
                if (WaveFile.IsWave(header))
                {
                    var waveform = await WavePcmSourceAdapter.TryCreateFileFactoryAsync(preparedPath, token);
                    if (waveform is null)
                    {
                        // Preserve existing native-format admission for compressed and extended WAVE.
                        // Only this legacy fallback retains its bounded whole-record metadata parser.
                        var bytes = await File.ReadAllBytesAsync(preparedPath, token);
                        _ = WaveFile.Read(bytes);
                    }
                    return (Wave: true, Image: (AweMultitool.Core.Formats.Canvas.CanvasImage?)null, Waveform: waveform);
                }
                var info = LooseImageFile.Identify(preparedPath);
                if (info is null) throw new LocalizedPreviewException("Archive.NoPreview");
                if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaximumPreviewPixels)
                    throw new LocalizedPreviewException("Archive.PixelLimit");
                token.ThrowIfCancellationRequested();
                return (Wave: false, Image: LooseImageFile.Decode(preparedPath),
                    Waveform: (Func<CancellationToken, ValueTask<IAudioSource>>?)null);
            }, token);
            token.ThrowIfCancellationRequested();
            if (_disposed || version != _previewVersion || !ReferenceEquals(selection, _selection) ||
                !_workspace!.Session.IsCurrent(lease.Snapshot)) return;
            if (result.Wave)
            {
                var sourceToken = lease.Snapshot.CancellationToken;
                var preparedFile = materialized;
                var preparedLease = lease;
                try
                {
                    _playback.Visibility = Visibility.Visible;
                    await _media.ReplaceAsync(_ =>
                    {
                        var prepared = PreparedMediaInput.FromFile(preparedFile.FilePath, preparedFile, preparedLease);
                        materialized = null;
                        lease = null;
                        if (result.Waveform is { } waveform)
                            prepared.WithWaveformSource(waveform, WavePcmSourceAdapter.CreateCacheRequest(preparedFile.FilePath));
                        return Task.FromResult(prepared);
                    }, cancellationToken: sourceToken);
                    if (!_disposed && version == _previewVersion && !_playbackFailed)
                        UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.WaveReady");
                }
                catch
                {
                    if (!_disposed && version == _previewVersion) ReleaseWavePreview();
                    throw;
                }
            }
            else if (result.Image is { } image)
            {
                _image.SetSource(BitmapHelper.CreateFromRgba(image.Width, image.Height, image.Rgba));
                _image.Visibility = Visibility.Visible;
                UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ImageReady", image.Width, image.Height);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { /* Replaced source or preview. */ }
        catch (LocalizedPreviewException ex)
        { if (!_disposed && version == _previewVersion) UiText.Bind(_previewStatus, TextBlock.TextProperty, ex.ResourceKey); }
        catch (Exception ex)
        { if (!_disposed && version == _previewVersion) UiText.SetValue(_previewStatus, TextBlock.TextProperty, ex.Message); }
        finally
        {
            if (ReferenceEquals(_previewWork, work)) _previewWork = null;
            try { if (materialized is not null) await materialized.DisposeAsync(); }
            finally { if (lease is not null) await lease.DisposeAsync(); }
        }
    }

    /// <summary>Captures selected identities and source ownership before the picker, then observes the shared batch on this pane's dispatcher.</summary>
    /// <returns>Completion after dismissal, cancellation or export and release of the captured source lease.</returns>
    private async Task ExportAsync()
    {
        if (_disposed || _workflowContext is not { } context || context.IsClosing ||
            _exportWork is not null || _selection is not { SelectedCount: > 0 } selection) return;
        await using var lease = _workspace?.Session.AcquireCurrent();
        if (lease?.Snapshot.Source is not InstallShieldAssetSource source || !ReferenceEquals(source, _source) ||
            !ReferenceEquals(lease.Snapshot, selection.Snapshot)) return;
        var entries = selection.CaptureSelected(lease.Snapshot);
        using var work = new CancellationTokenSource();
        _exportWork = work;
        UpdateSelectionStatus();
        _cancelExport.IsEnabled = true;
        try
        {
            var output = await context.Window.PickFolderAsync();
            if (output is null || _disposed || context.IsClosing) return;
            work.Token.ThrowIfCancellationRequested();
            var complete = 0;
            var failureCount = 0;
            var dispatcher = DispatcherQueue;
            var request = new SequentialOperationRequest<CabinetExportItemRequest, CabinetExportItemResult>(
                entries.Select(reference => new CabinetExportItemRequest(source, reference, output)),
                completed: item =>
                {
                    if (item.Result.Success is not null) complete++;
                    else failureCount++;
                    var completedCount = complete;
                    var failedCount = failureCount;
                    _ = dispatcher.TryEnqueue(() =>
                    {
                        // Queued progress belongs to this job even after source replacement, but
                        // cannot replace its terminal result or a later job's presentation.
                        if (!_disposed && ReferenceEquals(_exportWork, work) && !work.IsCancellationRequested)
                            UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportProgress",
                                source.DisplayName, completedCount, entries.Count, failedCount);
                    });
                });
            var results = await AweOperations.ExportOriginalBatchAsync(request, work.Token);
            if (!_disposed)
            {
                var written = results.Count(item => item.Result.Success is not null);
                var failures = results.Where(item => item.Result.Failure is not null)
                    .Select(item => item.Input.Reference.Path + ": " + item.Result.Failure!.Message).ToArray();
                if (failures.Length > 0)
                    UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportFailures",
                        source.DisplayName, written, entries.Count, failures.Length, string.Join("\n", failures.Take(5)));
                else
                    UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportProgress",
                        source.DisplayName, written, entries.Count, 0);
            }
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        { if (!_disposed) UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportCanceled"); }
        catch (Exception ex) { if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, ex.Message); }
        finally
        {
            _exportWork = null;
            if (!_disposed)
            {
                _cancelExport.IsEnabled = false;
                UpdateSelectionStatus();
            }
        }
    }

    /// <summary>Reports platform playback failure beside the selected archive record.</summary>
    /// <param name="sender">The shared session after checking the originating player identity.</param>
    /// <param name="message">The current native source's error message, dispatched on this view's thread.</param>
    private void OnPlaybackFailed(object? sender, string message)
    {
        if (_disposed) return;
        _playbackFailed = true;
        UiText.SetValue(_previewStatus, TextBlock.TextProperty, message);
    }

    /// <summary>Drains a detached preview owner without allowing an old cleanup failure to replace new preview state.</summary>
    private async Task RetirePlaybackAsync()
    {
        try { await _media.ClearAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                      ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Trace.TraceWarning("Archive WAVE preview cleanup failed: {0}", ex.Message);
        }
    }

    /// <summary>Retires owned work, awaits temporary-file cleanup, and releases the player.</summary>
    /// <returns>The retained shutdown operation, including repeated calls while cleanup is pending.</returns>
    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    /// <summary>Drains preview and export cleanup even when cancellation callbacks fail.</summary>
    private async Task DisposeCoreAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _toolbar.SearchChanged -= OnSearchChanged;
        _toolbar.SettingsFailed -= OnViewSettingsFailed;
        _cacheActions.Failed -= OnThumbnailCacheFailed;
        _assetTypes.Changed -= OnAssetTypesChanged;
        _typeFilters.Dispose();
        _readableOnly.Checked -= OnFilterChanged;
        _readableOnly.Unchecked -= OnFilterChanged;
        _renamedOnly.Checked -= OnFilterChanged;
        _renamedOnly.Unchecked -= OnFilterChanged;
        _gallery.ItemsView.SelectionChanged -= OnSelectionChanged;
        _gallery.ItemsView.ContainerContentChanging -= OnContainerContentChanging;
        _gallery.ThumbnailRequested -= OnThumbnailRequested;
        if (_localization is not null) _localization.Language.Changed -= OnDisplayLanguageChanged;
        var toolbarDisposal = Task.WhenAll(_toolbar.DisposeAsync().AsTask(), _cacheActions.DisposeAsync().AsTask());
        RetireThumbnails();
        if (_workspace is not null) _workspace.Changed -= OnSourceChanged;
        if (_selection is not null) _selection.Changed -= OnChecksChanged;
        _media.Failed -= OnPlaybackFailed;
        try { ClearPreview(); }
        finally
        {
            var mediaDisposal = _media.DisposeAsync();
            try
            {
                try { if (_exportWork is { } exportWork) await exportWork.CancelAsync(); }
                finally { await Task.WhenAll(_pending.Append(_thumbnailRetirement)); }
            }
            finally
            {
                try { await mediaDisposal; }
                finally
                {
                    try { _playback.Dispose(); }
                    finally
                    {
                        try { await toolbarDisposal; }
                        finally
                        {
                            try { _gallery.Dispose(); }
                            finally
                            {
                                try { _filter.Dispose(); }
                                finally
                                {
                                    _tiles.Clear();
                                    _selection = null;
                                    _focused = null;
                                    _source = null;
                                    _workspace = null;
                                    _thumbnailCache = null;
                                    _localization = null;
                                    _workflowContext = null;
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
