using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Workflows;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Operations;
using AweMultitool.Core.Operations;
using System.Collections.ObjectModel;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Settings;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Media.Images;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace AweMultitool;

/// <summary>
///     Browses the game's images as rows or thumbnails: every <c>Canv</c> chunk, the loose files beside the
///     containers, and what is still readable in container free space.
/// </summary>
public sealed partial class TexturesTab : UserControl, IDisposable, IAsyncDisposable
{
    private const long MaximumPreviewImageBytes = 64L * 1024 * 1024;
    private static readonly ImageFramePolicy PreviewImagePolicy =
        new(16 * 1024 * 1024, int.MaxValue, 256, 256L * 1024 * 1024);
    private WindowWorkflowContext? _workflowContext;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private AssetTabLocation? _location;
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private Slfx77.Multitool.Core.Localization.DisplayLanguage? _displayLanguage;

    /// <summary>The shared native view retaining source binding and preview selection.</summary>
    private GridView Gallery => TextureGallery.ItemsView;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "DisposeCoreAsync awaits this preparation owner through StartRetirement; RetireFolderSourceAsync explicitly retries its DisposeAsync after failure.")]
    private readonly OwnedPreparation<ThumbnailLoader<CanvasRef>> _containerJob;
    private readonly RetainedAsyncDisposal _thumbnailInputs = new();
    private ExportJobPresenter<TextureExportRequest, OperationAttempt<bool>>? _export;
    private readonly ExclusiveWorkflowOperation _exportActions;
    private readonly ExclusiveWorkflowOperation _destinationActions;
    private readonly BrowserFilterController<CanvasGalleryItem> _filter =
        new(item => CanvasBrowserFilter.SearchFields(item.Reference, item.DisplayName));
    private readonly ReadOnlyObservableCollection<CanvasGalleryItem> _gallery;
    private readonly LatestOnlyJob _previewJob = new(maximumConcurrency: 1);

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
    private DisplayedTexture? _displayedTexture;
    private ITextureSource? _source;
    private CancellationToken _sourceCancellation;
    private ThumbnailLoader<CanvasRef>? _thumbnails;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "Borrowed alias of the original worker owned by _thumbnailSourceLifetime; RetireSource transfers that lifetime for awaited cleanup.")]
    private ThumbnailLoader<CanvasRef>? _thumbnailSourceOwner;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "RetireSource transfers this root to _thumbnailInputs; borrowed worker leases delay its decoder retirement until their drains finish.")]
    private MediaInputOwner? _thumbnailSourceLifetime;
    private bool _adoptingTextureSource;
    private double _thumbnailScale;
    private Task _thumbnailScaleRefresh = Task.CompletedTask;
    private ITextureSource? _thumbnailScaleSource;
    private Task _thumbnailScaleWork = Task.CompletedTask;
    private ApplicationThumbnailCache? _thumbnailCache;
    private CanvasGalleryItem? _previewItem;
    private Task? _disposal;
    private Task _sourceRetirement = Task.CompletedTask;
    private long _containerStatusRevision;
    private int _displayedMipLevel;
    private int _displayedFrameIndex;
    private long _previewImageRevision;
    private bool _restoringImageSelection;

    /// <summary>Retains one successfully displayed image with its original source occurrence and subresource identity.</summary>
    /// <param name="Reference">The exact selected occurrence, never renamed for export.</param>
    /// <param name="Image">Owned original RGBA pixels, independent of channel-display conversion.</param>
    /// <param name="Snapshot">The catalog generation that admitted the source read.</param>
    /// <param name="FrameIndex">The zero-based stored frame whose pixels were displayed.</param>
    /// <param name="MipLevel">The zero-based authored mip whose pixels were displayed.</param>
    private sealed record DisplayedTexture(CanvasRef Reference, CanvasImage Image, BrowserSnapshot Snapshot,
        int FrameIndex, int MipLevel);

    /// <summary>Connects the existing image workflows to shared filtering, gallery presentation and search controls.</summary>
    public TexturesTab()
    {
        _containerJob = new(RetainFailedTextureThumbnailInput);
        _exportActions = new(RefreshExportAvailability, RefreshExportAvailability, ReportExportCommandFailure);
        _destinationActions = new(static () => { }, static () => { }, ReportExportCommandFailure);
        _gallery = _filter.VisibleItems;
        InitializeComponent();
        SourceList.ItemsSource = _sources;
        Gallery.ItemsSource = _gallery;
        Gallery.SelectionChanged += Gallery_SelectionChanged;
        TextureGallery.ThumbnailRequested += OnThumbnailRequested;
        TextureGallery.ThumbnailScaleChanged += OnThumbnailScaleChanged;
        SearchToolbar.SettingsFailed += OnViewSettingsFailed;
        SearchToolbar.SearchChanged += Filter_TextChanged;
        var selectVisible = SearchToolbar.Results.SelectVisible;
        selectVisible.Visibility = Visibility.Visible;
        selectVisible.IsEnabled = false;
        UiText.Bind(selectVisible, ContentControl.ContentProperty, "CanvasBrowser.CheckVisible");
        AutomationProperties.SetAutomationId(selectVisible, "Textures.CheckVisible");
        selectVisible.Click += CheckVisible_Click;
        ThumbnailCacheActions.Failed += OnThumbnailCacheFailed;
        Preview.ChannelConversionFailed += OnImageConversionFailed;
        Preview.MipLevelChanged += OnImageSubresourceChanged;
        Preview.FrameChanged += OnImageSubresourceChanged;

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds accessible source metadata directly to native containers and releases recycled row references.</summary>
    /// <param name="sender">The retained source list.</param>
    /// <param name="args">The current row, native container and realization phase.</param>
    private void SourceList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || _disposed || args.Item is not CanvasSourceRow row)
        {
            args.ItemContainer.ClearValue(AutomationProperties.NameProperty);
            args.ItemContainer.ClearValue(AutomationProperties.HelpTextProperty);
            return;
        }
        if (args.Phase != 0) return;
        args.ItemContainer.SetBinding(AutomationProperties.NameProperty,
            new Binding { Source = row, Path = new PropertyPath(nameof(CanvasSourceRow.DisplayTitle)), Mode = BindingMode.OneWay });
        args.ItemContainer.SetBinding(AutomationProperties.HelpTextProperty,
            new Binding { Source = row, Path = new PropertyPath(nameof(CanvasSourceRow.DisplaySummary)), Mode = BindingMode.OneWay });
    }

    /// <summary>Binds the window and shared workspace shell while retaining gallery and preview content.</summary>
    /// <remarks>Filter choices receive localization ownership before their menus open. Panel widths and collapse state remain in this pane instance without preference writes.</remarks>
    /// <param name="context">The borrowed workspace and native window services.</param>
    /// <exception cref="ArgumentNullException">The context is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane is already disposed.</exception>
    /// <exception cref="InvalidOperationException">A different window context was already assigned.</exception>
    internal void BindWorkflow(WindowWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_workflowContext, context)) return;
        if (_workflowContext is not null)
            throw new InvalidOperationException("The pane is already bound to another workflow owner.");
        var localization = context.Window.Localization;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, localization);
        // ComboBox items and their selected content may remain detached until the first opening.
        // Assign the existing XAML declarations an owner without replacing content or selection.
        foreach (var filter in new[] { DepthFilter, SizeFilter })
        {
            Slfx77.Multitool.WinUI.Localization.Localization.SetContext(filter, localization);
            foreach (var candidate in filter.Items)
            {
                if (candidate is not ComboBoxItem item) continue;
                Slfx77.Multitool.WinUI.Localization.Localization.SetContext(item, localization);
                if (item.Content is TextBlock label)
                    Slfx77.Multitool.WinUI.Localization.Localization.SetContext(label, localization);
            }
        }
        _workflowContext = context;
        ExportDestination.Initialize(context.Window.Localization, "Textures.Export.Destination");
        if (_thumbnailCache is { } cache)
            ThumbnailCacheActions.Initialize(cache, localization, "Textures.ThumbnailCache.Clear");
        _export = new ExportJobPresenter<TextureExportRequest, OperationAttempt<bool>>(
            new RecoverableOperation<TextureExportRequest, bool>(new TextureExportOperation(), LooseImageFile.IsDecodeFailure),
            ExportProgress, ExportStatus, CancelExportButton, localization,
            static result => result.IsSuccess && result.Value);
        Workspace.Initialize(localization, null, "Textures");
        _displayLanguage = context.Window.Localization.Language;
        _displayLanguage.Changed += OnDisplayLanguageChanged;
        RefreshExportAvailability();
    }

    /// <summary>Stops command admission and starts draining exports, browser work and accepted preference writes.</summary>
    /// <remarks>Call <see cref="DisposeAsync"/> before releasing the window's settings and localization owners. Shared workspace disposal does not dispose its retained preview content.</remarks>
    public void Dispose() => _ = DisposeAsync().AsTask();

    /// <summary>Whether catalog loads and detached thumbnail inputs have retired.</summary>
    internal bool FolderSourceRetired => _thumbnails is null && _thumbnailSourceOwner is null && !_thumbnailInputs.HasPending &&
        _sourceRetirement.IsCompletedSuccessfully && _folder?.IsRetired != false;

    /// <summary>Drains preparations, then retries detached thumbnail and catalog inputs without replaying native teardown.</summary>
    /// <returns>Completion after each independent owner group has received its cleanup attempt.</returns>
    /// <exception cref="AggregateException">One or more preparations or retained owners could not retire.</exception>
    internal async ValueTask RetireFolderSourceAsync()
    {
        var folderRetirement = StartRetirement(() => _folder?.DisposeAsync() ?? ValueTask.CompletedTask);
        List<Exception> failures = [];
        try { await _containerJob.DisposeAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await RetryTextureThumbnailInputsAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await folderRetirement; }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count > 0) throw new AggregateException("Texture source cleanup remains incomplete.", failures);
    }

    /// <summary>Publishes one retirement task before stopping admission, canceling work or invoking native callbacks.</summary>
    /// <returns>The same complete shutdown task for repeated or reentrant calls, including original cleanup failures.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposal is not null) return new ValueTask(_disposal);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposal = completion.Task;
        _disposed = true;
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(_disposal);
    }

    /// <summary>Settles the public shutdown marker even if an unexpected failure escapes the independent cleanup guards.</summary>
    /// <param name="completion">The single retirement marker returned to every caller.</param>
    /// <returns>Completion after successful retirement or preservation of its original failure.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try { await DisposeCoreAsync(); completion.TrySetResult(); }
        catch (Exception exception) { completion.TrySetException(exception); }
    }

    /// <summary>Cancels existing work, drains complete commands, then retires presenters and the original browser owners.</summary>
    /// <returns>Completion after pickers, export callbacks, preparation, source reads and native cleanup finish.</returns>
    /// <exception cref="AggregateException">One or more owners failed to retire; independent cleanup was still attempted.</exception>
    private async Task DisposeCoreAsync()
    {
        List<Exception> failures = [];
        var actions = Task.WhenAll(StartRetirement(_exportActions.DisposeAsync),
            StartRetirement(_destinationActions.DisposeAsync));
        TryRelease(() => _export?.Cancel(), failures);
        TryRelease(_containerJob.Cancel, failures);
        TryRelease(_previewJob.Cancel, failures);
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));

        TryRelease(() => Preview.ChannelConversionFailed -= OnImageConversionFailed, failures);
        TryRelease(() => Preview.MipLevelChanged -= OnImageSubresourceChanged, failures);
        TryRelease(() => Preview.FrameChanged -= OnImageSubresourceChanged, failures);
        TryRelease(Preview.Clear, failures);
        _selectedImage = null;
        _displayedTexture = null;
        TryRelease(ResetTextureChecks, failures);
        var exportDisposal = _export is null ? Task.CompletedTask : StartRetirement(_export.DisposeAsync);
        TryRelease(() => ThumbnailCacheActions.Failed -= OnThumbnailCacheFailed, failures);
        var viewModeDisposal = Task.WhenAll(StartRetirement(SearchToolbar.DisposeAsync),
            StartRetirement(ThumbnailCacheActions.DisposeAsync));
        var containerDisposal = StartRetirement(_containerJob.DisposeAsync);
        var previewDisposal = StartRetirement(_previewJob.DisposeAsync);
        TryRelease(() => Loaded -= OnLoaded, failures);
        var layoutDisposal = StartRetirement(Workspace.DisposeAsync);
        TryRelease(() => Gallery.SelectionChanged -= Gallery_SelectionChanged, failures);
        TryRelease(() => SearchToolbar.SearchChanged -= Filter_TextChanged, failures);
        TryRelease(() => _location?.Dispose(), failures);
        TryRelease(() => SearchToolbar.Results.SelectVisible.Click -= CheckVisible_Click, failures);
        TryRelease(() => TextureGallery.ThumbnailRequested -= OnThumbnailRequested, failures);
        TryRelease(() => TextureGallery.ThumbnailScaleChanged -= OnThumbnailScaleChanged, failures);
        if (_displayLanguage is { } language)
            TryRelease(() => language.Changed -= OnDisplayLanguageChanged, failures);
        var folderRetirement = StartRetirement(() => _folder?.DisposeAsync() ?? ValueTask.CompletedTask);
        TryRelease(RetireSource, failures);
        TryRelease(_filter.Dispose, failures);
        TryRelease(TextureGallery.Dispose, failures);
        TryRelease(DetailsPane.Dispose, failures);
        var retirement = Task.WhenAll(viewModeDisposal, layoutDisposal, exportDisposal, containerDisposal, previewDisposal, folderRetirement,
            _sourceRetirement, _thumbnailScaleWork, Preview.ChannelUpdate);
        await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (retirement.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
        else if (retirement.IsCanceled) failures.Add(new TaskCanceledException(retirement));
        TryRelease(() => SearchToolbar.SettingsFailed -= OnViewSettingsFailed, failures);
        if (failures.Count != 0) throw new AggregateException("Texture pane retirement failed.", failures);
    }

    /// <summary>Preserves a cleanup failure while allowing later independent owners to retire.</summary>
    /// <param name="release">The existing event detachment or synchronous release.</param>
    /// <param name="failures">Original failures retained for the public retirement result.</param>
    private static void TryRelease(Action release, List<Exception> failures)
    {
        try { release(); }
        catch (Exception exception) { failures.Add(exception); }
    }

    /// <summary>Turns synchronous retirement failures into tasks so other independent owners still begin draining.</summary>
    /// <param name="retire">One retained owner's asynchronous disposal entry point.</param>
    /// <returns>The complete release task, including an immediately thrown failure.</returns>
    private static Task StartRetirement(Func<ValueTask> retire)
    {
        try { return retire().AsTask(); }
        catch (Exception exception) { return Task.FromException(exception); }
    }

    /// <summary>Detaches source presentation and lets Shared drain thumbnail work before releasing its prepared input.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000",
        Justification = "The newly composed owner transfers immediately to _thumbnailInputs; its handle drains the worker before the source lifetime, and the registry retains failed cleanup for explicit retry.")]
    private void RetireSource()
    {
        var loader = _thumbnails;
        var sourceOwner = _thumbnailSourceOwner;
        var sourceLifetime = _thumbnailSourceLifetime;
        _thumbnails = null;
        _thumbnailSourceOwner = null;
        _thumbnailSourceLifetime = null;
        _source = null;
        IAsyncDisposable? owner = loader is not null && sourceLifetime is not null && !ReferenceEquals(loader, sourceOwner)
            ? new MediaInputOwner(loader, sourceLifetime) : (IAsyncDisposable?)sourceLifetime ?? loader;
        var cleanup = _thumbnailInputs.Own(owner);
        if (cleanup is not null) _ = BeginTextureThumbnailRetirement(cleanup);
    }

    /// <summary>Retains a rejected preparation after Shared has attempted its initial cleanup.</summary>
    /// <param name="loader">The exact failed owner transferred by the existing preparation lifecycle.</param>
    /// <param name="failure">The initial cleanup failure that must continue to block new source admission.</param>
    private void RetainFailedTextureThumbnailInput(ThumbnailLoader<CanvasRef> loader, Exception failure)
    {
        _thumbnailInputs.RetainFailed(loader);
        _sourceRetirement = Task.WhenAll(_sourceRetirement, Task.FromException(failure));
    }

    /// <summary>Publishes the drain before invoking cleanup callbacks for a detached source or partial preparation.</summary>
    /// <param name="cleanup">A retained cleanup handle, or a rejected loader still owned by the preparation lifecycle.</param>
    /// <returns>The initial cleanup outcome, also retained by the next source's admission barrier.</returns>
    private Task BeginTextureThumbnailRetirement(IAsyncDisposable cleanup)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sourceRetirement = Task.WhenAll(_sourceRetirement, completion.Task);
        _ = CompleteTextureThumbnailRetirementAsync(cleanup, completion);
        return completion.Task;
    }

    /// <summary>Observes initial cleanup while Shared retains failed input ownership for explicit retry.</summary>
    /// <param name="cleanup">The detached owner, retained either by its cleanup handle or by the preparation lifecycle.</param>
    /// <param name="completion">The initial marker already joined into the source-retirement barrier.</param>
    /// <returns>Completion after the original cleanup outcome has been published.</returns>
    private static async Task CompleteTextureThumbnailRetirementAsync(IAsyncDisposable cleanup, TaskCompletionSource completion)
    {
        try { await cleanup.DisposeAsync(); completion.SetResult(); }
        catch (Exception failure) { completion.SetException(failure); }
    }

    /// <summary>Retries detached inputs after their initial attempts settle, without touching the current loader.</summary>
    /// <returns>Completion after retained inputs retire; failed worker drains remain fail-closed in Shared.</returns>
    private async Task RetryTextureThumbnailInputsAsync()
    {
        Task retirement;
        do
        {
            retirement = _sourceRetirement;
            await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                                            ConfigureAwaitOptions.SuppressThrowing);
            await _thumbnailInputs.RetryFailedAsync();
        } while (!ReferenceEquals(retirement, _sourceRetirement));
        _sourceRetirement = Task.CompletedTask;
    }

    /// <summary>Reports a storage failure while preserving the browser's chosen layout.</summary>
    /// <param name="sender">The shared browser toolbar.</param>
    /// <param name="error">The original workflow-settings failure.</param>
    private void OnViewSettingsFailed(object? sender, Exception error) => Workflow.Window.ReportFailure(nameof(TexturesTab), error);

    /// <summary>Refreshes retained source rows, tile labels and tooltips without decoding or replacing source items.</summary>
    /// <param name="sender">The window's display-language service.</param>
    /// <param name="args">The applied language change.</param>
    private void OnDisplayLanguageChanged(object? sender, EventArgs args)
    {
        var catalog = Workflow.Window.Localization.Language.Catalog;
        foreach (var source in _sources.OfType<CanvasSourceRow>()) source.SetDisplayCatalog(catalog);
        foreach (var item in _items) item.SetDisplayCatalog(catalog);
    }

    /// <summary>Uses the window's artwork cache without touching storage or replacing any source.</summary>
    /// <param name="cache">The application cache also available to future media and actor producers.</param>
    public void ConfigureThumbnailCache(ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_workflowContext is { } context)
            ThumbnailCacheActions.Initialize(cache, context.Window.Localization, "Textures.ThumbnailCache.Clear");
        _thumbnailCache = cache;
    }

    /// <summary>Forwards an unexpected shared cache-action failure to the existing workflow diagnostics.</summary>
    /// <param name="sender">The shared contextual cache control.</param>
    /// <param name="error">The original failure; the control retains its localized inline status.</param>
    private void OnThumbnailCacheFailed(object? sender, Exception error)
    {
        if (!_disposed) Workflow.Window.ReportFailure(nameof(TexturesTab), error);
    }

    /// <summary>Reports failure of the current shared channel conversion through this pane's existing diagnostics.</summary>
    /// <param name="sender">The retained image preview control.</param>
    /// <param name="error">The current conversion failure; obsolete requests are suppressed by the control.</param>
    private void OnImageConversionFailed(object? sender, Exception error)
    {
        if (!_disposed) _workflowContext?.Window.ReportFailure(nameof(TexturesTab), error);
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    /// <summary>Initializes the shared toolbar and source binding without opening a texture input.</summary>
    /// <param name="sender">The mounted texture pane.</param>
    /// <param name="e">The first native loaded notification.</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
            _location ??= new AssetTabLocation(Workflow.Window.Localization, Workspace, FolderText, "Assets.TexturesOnly", RecoveredCheckBox);
            await SearchToolbar.InitializeAsync(TextureGallery, Workflow.Window.Localization,
                new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Textures"));
            if (_disposed) return;
            Preview.SetPlaceholderKey("Viewer.IdleImage");

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(TexturesTab), path => FolderText.Text = path, LoadAsync);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Opens the shared folder picker and reports failures beside this workflow.</summary>
    /// <param name="sender">The folder action.</param>
    /// <param name="e">The native activation.</param>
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
            Workflow.Window.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Retires prior source presentation, then scans and publishes the current folder's canvas catalog.</summary>
    /// <param name="root">The selected folder retained by the window's browser binding.</param>
    /// <param name="cancellationToken">The source generation's cancellation token.</param>
    /// <param name="status">Status authority captured for the initiating source.</param>
    /// <returns>Completion after catalog publication and the initial container selection.</returns>
    /// <exception cref="OperationCanceledException">Source replacement or retirement canceled the scan.</exception>
    private async Task LoadAsync(string root, IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        if (_disposed) return;
        cancellationToken.ThrowIfCancellationRequested();
        ResetTextureChecks();
        _sourceCancellation = cancellationToken;
        _containerJob.Cancel();
        _previewJob.Cancel();
        _previewImageRevision++;
        _displayedMipLevel = 0;
        _displayedFrameIndex = 0;
        RetireSource();
        _sources.Clear();
        _catalogue = [];
        _selected = null;
        _previewItem = null;
        _selectedImage = null;
        _displayedTexture = null;
        _items.Clear();
        _filter.ReplaceItems(_items);
        DetailsPane.Clear();
        Preview.Clear();
        RefreshExportAvailability();
        Preview.SetPlaceholderKey("Viewer.IdleImage");
        status.SetStatusResource("Status.TexturesTabxaml.1");

        using var scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            _folder?.LoadCancellation ?? CancellationToken.None);
        IReadOnlyList<CanvasSource> catalogue;
        try
        {
            catalogue = await Task.Run(() => CanvasCatalog.Scan(root, scanCancellation.Token), scanCancellation.Token);
        }
        catch (OperationCanceledException exception) when (exception.CancellationToken == scanCancellation.Token &&
            cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(exception.Message, exception, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || cancellationToken != _sourceCancellation) return;
        _catalogue = catalogue;

        _sources.Clear();
        var displayCatalog = Workflow.Window.Localization.Language.Catalog;
        foreach (var source in catalogue)
        {
            var row = new CanvasSourceRow
            {
                Source = source,
                Items = source.Live,
                DisplayName = source.DisplayName,
                Summary = EnglishCount.Of(source.Live.Count, "image", "images")
            };
            row.SetDisplayCatalog(displayCatalog);
            _sources.Add(row);
        }

        var total = catalogue.Sum(source => source.Live.Count);
        var containers = catalogue.Count(source => !source.IsLooseFiles);
        status.SetStatusResource("Status.TexturesTabxaml.2", total, containers);

        var snapshot = Workflow.Workspace.Session.Current;
        if (snapshot is null || snapshot.CancellationToken != cancellationToken) return;
        InitializeTextureChecks(snapshot);

        if (_sources.Count > 0)
        {
            SourceList.SelectedIndex = 0;
        }
    }

    /// <summary>Loads the selected container through the existing source job and reports recoverable failures.</summary>
    /// <param name="sender">The retained container list.</param>
    /// <param name="e">The native selection change.</param>
    private async void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed)
        {
            return;
        }

        var status = CaptureContainerStatus();
        try
        {
            await ShowSourceAsync(status);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Rebuilds the selected source when explicitly enabling or disabling recovered entries.</summary>
    /// <param name="sender">The source-recovery checkbox.</param>
    /// <param name="e">The changed discovery option.</param>
    private async void Recovered_Changed(object sender, RoutedEventArgs e)
    {
        if (!_constructed || _disposed)
        {
            return;
        }

        var status = CaptureContainerStatus();
        try
        {
            await ShowSourceAsync(status);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Captures one container interaction before work starts, including repeated options on the same row.</summary>
    /// <returns>Status valid for this exact source, row, option and request revision.</returns>
    private IWindowWorkflowServices CaptureContainerStatus()
    {
        var revision = ++_containerStatusRevision;
        var row = SourceList.SelectedItem;
        var recovered = RecoveredCheckBox.IsChecked == true;
        return WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _containerStatusRevision &&
                  ReferenceEquals(SourceList.SelectedItem, row) && (RecoveredCheckBox.IsChecked == true) == recovered);
    }

    /// <summary>Reads the selected container and rebuilds the gallery from it.</summary>
    /// <param name="status">The same pre-work authority used for both publication and failure reporting.</param>
    /// <returns>Completion after the current source job publishes, is superseded, or reports a failure.</returns>
    private async Task ShowSourceAsync(IWindowWorkflowServices status)
    {
        if (SourceList.SelectedItem is not CanvasSourceRow row || row.Source is null)
        {
            return;
        }

        var source = row.Source;
        var includeRecovered = RecoveredCheckBox.IsChecked == true && !source.IsLooseFiles;
        await using var lease = _folder?.AcquireCurrent();
        if (lease is null || lease.Snapshot.CancellationToken != _sourceCancellation) return;
        var sourceCancellation = lease.Snapshot.CancellationToken;
        var thumbnailScale = TextureGallery.ThumbnailScale;
        TextureSourcePreparation? prepared = null;
        await _containerJob.RunAsync(
            async token =>
            {
                await _sourceRetirement.WaitAsync(token);
                prepared = await Task.Run(() => TextureSourcePreparation.Read(source, includeRecovered, token), token);
                return await PrepareThumbnailsAsync(prepared, thumbnailScale, sourceCancellation, token);
            },
            loader => PresentSource(source, prepared!, loader, thumbnailScale, status), sourceCancellation);
        OnThumbnailScaleChanged(TextureGallery, EventArgs.Empty);
    }

    /// <summary>Transfers a prepared input to an independent shared loader before it can be adopted or retired.</summary>
    /// <param name="prepared">The exclusively owned input and its exact occurrence catalog.</param>
    /// <param name="scale">The exact pixel scale retained with the prepared worker.</param>
    /// <param name="sourceCancellation">The browser generation lifetime, retained after preparation completes.</param>
    /// <param name="preparationCancellation">Cancels waiting for earlier retired workers and prevents obsolete publication.</param>
    /// <returns>A loader owning the input even when later view adoption fails.</returns>
    /// <remarks>Only the already retiring loader is awaited; the current preview stays usable during preparation.
    /// New workers therefore do not accumulate behind an earlier retirement that ignores cancellation.</remarks>
    private async Task<ThumbnailLoader<CanvasRef>> PrepareThumbnailsAsync(TextureSourcePreparation prepared,
        double scale, CancellationToken sourceCancellation, CancellationToken preparationCancellation)
    {
        ThumbnailLoader<CanvasRef>? loader = null;
        try
        {
            await _sourceRetirement.WaitAsync(preparationCancellation);
            preparationCancellation.ThrowIfCancellationRequested();
            if (_thumbnailInputs.HasPending)
                throw new InvalidOperationException("Texture thumbnail cleanup must finish before starting another source.");
            loader = new ThumbnailLoader<CanvasRef>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale, inputOwner: prepared);
            StartTextureThumbnails(loader, prepared.Source, sourceCancellation);
            return loader;
        }
        catch (Exception preparationFailure)
        {
            try
            {
                IAsyncDisposable owner = loader is not null ? loader : prepared;
                await BeginTextureThumbnailRetirement(_thumbnailInputs.Own(owner)!);
            }
            catch (Exception retirementFailure)
            {
                throw new AggregateException("Texture thumbnail preparation and input retirement failed.",
                    preparationFailure, retirementFailure);
            }
            throw;
        }
    }

    /// <summary>Configures the same decoder and cache recipe for both source-owned and borrowed workers.</summary>
    private void StartTextureThumbnails(ThumbnailLoader<CanvasRef> loader, ITextureSource source,
        CancellationToken sourceCancellation)
    {
        var omtThumbnails = source is OmtTextureSource omt ? new OmtThumbnailProducer(omt, _thumbnailCache) : null;
        var looseThumbnails = source is LooseTextureSource loose ? new LooseImageThumbnailProducer(loose, _thumbnailCache) : null;
        loader.BeginSession((reference, cellPixels, token) =>
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (omtThumbnails is not null)
                {
                    return omtThumbnails.Produce(reference, cellPixels, token);
                }
                if (looseThumbnails is not null)
                {
                    return looseThumbnails.Produce(reference, cellPixels, token);
                }
                return CanvasThumbnailer.FitDecoded(DecodeSource(source, reference, token), cellPixels, token);
            }
            catch (Exception error) when (LooseImageFile.IsDecodeFailure(error)) { return null; }
        }, sourceCancellation);
    }

    /// <summary>Adopts the prepared decoder and thumbnail owner before exposing its tile objects to shared filtering.</summary>
    /// <param name="source">The selected canvas container or loose-image group.</param>
    /// <param name="result">The opened decoder and its indexed or explicitly recovered references.</param>
    /// <param name="loader">The shared worker/input owner; ownership transfers only after adoption returns normally.</param>
    /// <param name="scale">The pixel scale used by this exact prepared loader.</param>
    /// <param name="status">Captured source and container-selection authority.</param>
    private void PresentSource(
        CanvasSource source, TextureSourcePreparation result, ThumbnailLoader<CanvasRef> loader,
        double scale, IWindowWorkflowServices status)
    {
        List<CanvasGalleryItem> items =
        [
            .. CanvasSourceRow.Sorted(result.Items).Select(item => new CanvasGalleryItem
            {
                Reference = item,
                DisplayName = item.Origin == CanvasOrigin.LooseFile ? Path.GetFileName(item.SourcePath) : item.Name,
                DisplayCatalog = Workflow.Window.Localization.Language.Catalog
            })
        ];

        _previewJob.Cancel();
        _previewImageRevision++;
        _displayedMipLevel = 0;
        _displayedFrameIndex = 0;
        try
        {
            _adoptingTextureSource = true;
            RetireSource();
            _thumbnails = loader;
            _thumbnailSourceOwner = loader;
            _thumbnailSourceLifetime = new MediaInputOwner(loader);
            _thumbnailScale = scale;
            _source = result.Source;
            _previewItem = null;
            _selected = null;
            _selectedImage = null;
            _displayedTexture = null;
            Preview.Clear();
            DetailsPane.Clear();
            RefreshExportAvailability();
            BindTextureChecks(source, result.Items, items);
            _items = items;
            _filter.ReplaceItems(_items);
            ApplyFilter();

            var recovered = result.Items.Count(item => item.Origin == CanvasOrigin.Recovered);
            object sourceLabel = source.IsLooseFiles
                ? new ResourceArgument("Canvas.Source.LooseFiles")
                : source.DisplayName;
            status.SetStatusResource(recovered > 0
                ? "Canvas.Status.SourceRecovered" : "Canvas.Status.SourceImages",
                sourceLabel, result.Items.Count, recovered);
        }
        catch
        {
            // Failed adoption leaves ownership with OwnedPreparation; detach every retained
            // callback before that owner releases the result.
            if (ReferenceEquals(_thumbnails, loader))
            {
                _thumbnails = null;
                _thumbnailSourceOwner = null;
                _thumbnailSourceLifetime = null;
                _source = null;
            }
            // Rejected views may already have requested tiles; include their worker in the next admission gate.
            _ = BeginTextureThumbnailRetirement(loader);
            _previewJob.Cancel();
            throw;
        }
        finally
        {
            _adoptingTextureSource = false;
        }
    }

    /// <summary>Decodes a canvas with cancellation inside both container and loose-image processing.</summary>
    /// <param name="source">The decoder retained by the active preparation.</param>
    /// <param name="reference">The selected source occurrence.</param>
    /// <param name="cancellationToken">The preview or thumbnail request lifetime.</param>
    /// <returns>Decoded pixels owned by the caller.</returns>
    private static CanvasImage DecodeSource(ITextureSource source, CanvasRef reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = source.Decode(reference, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return image;
    }

    /// <summary>Applies the shared toolbar's query without changing source discovery or the active preview.</summary>
    /// <param name="sender">The retained shared browser toolbar.</param>
    /// <param name="e">The search text change.</param>
    private void Filter_TextChanged(object? sender, EventArgs e) => ApplyFilter();

    /// <summary>Applies the declared-transparency constraint to the shared projection.</summary>
    /// <param name="sender">The contextual checkbox.</param>
    /// <param name="e">The changed check state.</param>
    private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

    /// <summary>Applies a canvas depth or size constraint without rebuilding source items.</summary>
    /// <param name="sender">The contextual selector.</param>
    /// <param name="e">The new selector choice.</param>
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    /// <summary>Projects existing tiles through shared search and canvas metadata rules, preserving hidden preview focus.</summary>
    private void ApplyFilter()
    {
        if (!_constructed || _disposed) return;
        var depth = DepthFilter.SelectedIndex;
        var size = SizeFilter.SelectedIndex;
        var transparentOnly = TransparentOnly.IsChecked == true;
        _filter.SetFilter(SearchToolbar.Query,
            item => CanvasBrowserFilter.Matches(item.Reference, depth, size, transparentOnly));
        if (_previewItem is { } selected && _gallery.Contains(selected)) Gallery.SelectedItem = selected;
        RefreshTextureChecks();
    }

    /// <summary>Connects the shared gallery's completed tile bindings to the typed source decoder.</summary>
    /// <param name="sender">The retained shared thumbnail gallery.</param>
    /// <param name="tile">The exact source tile whose thumbnail is requested.</param>
    private void OnThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (_disposed || tile is not CanvasGalleryItem item || !item.CanRequestThumbnail ||
            _source is not { } source || _sourceCancellation.IsCancellationRequested ||
            !_items.Contains(item) ||
            (ReferenceEquals(source, _thumbnailScaleSource) && !_thumbnailScaleRefresh.IsCompleted))
        {
            return;
        }
        try
        {
            if (_thumbnails is null && _sourceRetirement.IsCompletedSuccessfully && _thumbnailSourceLifetime is not null)
            {
                CreateBorrowedTextureThumbnails(source);
            }
            _thumbnails?.Request(item);
        }
        catch (Exception error)
        {
            if (!_disposed && ReferenceEquals(source, _source))
            {
                Workflow.Window.ReportFailure(nameof(TexturesTab), error);
            }
        }
    }

    /// <summary>Creates an artwork worker whose lease keeps the unchanged preview decoder alive through retirement.</summary>
    private void CreateBorrowedTextureThumbnails(ITextureSource source)
    {
        var lifetime = _thumbnailSourceLifetime ?? throw new InvalidOperationException("The texture source has retired.");
        var scale = TextureGallery.ThumbnailScale;
        MediaInputLease? lease = lifetime.AcquireLease();
        ThumbnailLoader<CanvasRef>? replacement = null;
        try
        {
            replacement = new ThumbnailLoader<CanvasRef>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale, inputOwner: lease);
            lease = null;
            StartTextureThumbnails(replacement, source, _sourceCancellation);
            _thumbnails = replacement;
            _thumbnailScale = scale;
        }
        catch
        {
            IAsyncDisposable owner = replacement is not null ? replacement : lease!;
            _ = BeginTextureThumbnailRetirement(_thumbnailInputs.Own(owner)!);
            throw;
        }
    }

    /// <summary>Retains the preview decoder while replacing only its thumbnail worker and bitmap state.</summary>
    private void OnThumbnailScaleChanged(object? sender, EventArgs args)
    {
        if (_disposed || _adoptingTextureSource || _source is not { } source || _thumbnailSourceOwner is not { } owner ||
            !_thumbnailScaleRefresh.IsCompleted || (_thumbnails is not null && _thumbnailScale == TextureGallery.ThumbnailScale))
        {
            return;
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _thumbnailScaleSource = source;
        _thumbnailScaleRefresh = completion.Task;
        _thumbnailScaleWork = _thumbnailScaleWork.IsCompletedSuccessfully ? completion.Task :
            Task.WhenAll(_thumbnailScaleWork, completion.Task);
        _ = RefreshThumbnailScaleAsync(source, owner, completion);
    }

    /// <summary>Drains artwork before reusing the unchanged source and realized tile objects.</summary>
    private async Task RefreshThumbnailScaleAsync(ITextureSource source, ThumbnailLoader<CanvasRef> owner,
        TaskCompletionSource completion)
    {
        try
        {
            var rows = _items.ToArray();
            var loader = _thumbnails;
            _thumbnails = null;
            if (ReferenceEquals(loader, owner))
            {
                // This constant owner also retains the preview decoder until the actual source retires.
                var drain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _sourceRetirement = Task.WhenAll(_sourceRetirement, drain.Task);
                _ = ClearTextureThumbnailWorkerAsync(owner, drain);
            }
            else if (loader is not null)
            {
                _ = BeginTextureThumbnailRetirement(_thumbnailInputs.Own(loader)!);
            }
            var retirement = _sourceRetirement;
            foreach (var row in rows)
            {
                if (_disposed || !ReferenceEquals(source, _source) || !ReferenceEquals(owner, _thumbnailSourceOwner))
                {
                    break;
                }
                row.Reset();
            }
            await retirement;
            if (!_disposed && ReferenceEquals(source, _source) && ReferenceEquals(owner, _thumbnailSourceOwner) &&
                !_sourceCancellation.IsCancellationRequested)
            {
                foreach (var row in rows)
                {
                    if (_disposed || !ReferenceEquals(source, _source) || !ReferenceEquals(owner, _thumbnailSourceOwner) ||
                        _sourceCancellation.IsCancellationRequested)
                    {
                        break;
                    }
                    if (!row.IsRealized || !row.CanRequestThumbnail)
                    {
                        continue;
                    }
                    if (_thumbnails is null)
                    {
                        CreateBorrowedTextureThumbnails(source);
                    }
                    _thumbnails!.Request(row);
                }
            }
            completion.TrySetResult();
            if (!_disposed && _thumbnails is not null && _thumbnailScale != TextureGallery.ThumbnailScale)
            {
                OnThumbnailScaleChanged(TextureGallery, EventArgs.Empty);
            }
        }
        catch (Exception error)
        {
            // This marker joins UI work; failed owners remain in the separate retirement barrier.
            completion.TrySetResult();
            if (!_disposed && ReferenceEquals(source, _source))
            {
                try { Workflow.Window.ReportFailure(nameof(TexturesTab), error); }
                catch (Exception reportingFailure) { System.Diagnostics.Debug.WriteLine(reportingFailure); }
            }
        }
    }

    /// <summary>Clears the original worker without releasing the decoder borrowed by the selected preview.</summary>
    private static async Task ClearTextureThumbnailWorkerAsync(ThumbnailLoader<CanvasRef> owner, TaskCompletionSource completion)
    {
        try { await owner.ClearSessionAsync(); completion.TrySetResult(); }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Decodes a newly focused tile while ignoring projection resets and reselected preview items.</summary>
    /// <param name="sender">The retained native gallery.</param>
    /// <param name="e">The native selection notification, including resets suppressed during shared filtering.</param>
    private async void Gallery_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed || _filter.IsUpdating ||
            Gallery.SelectedItem is not CanvasGalleryItem focused || ReferenceEquals(focused, _previewItem))
        {
            return;
        }

        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && ReferenceEquals(_previewItem, focused));
        try
        {
            _previewItem = focused;
            _previewJob.Cancel();
            _previewImageRevision++;
            _displayedMipLevel = 0;
            _displayedFrameIndex = 0;
            _selectedImage = null;
            _displayedTexture = null;
            Preview.Clear();
            DetailsPane.Clear();
            if (Gallery.SelectedItem is not CanvasGalleryItem item)
            {
                _selected = null;
                RefreshExportAvailability();
                return;
            }

            _selected = item.Reference;
            RefreshExportAvailability();

            var reference = item.Reference;
            var source = _source;
            if (source is null)
            {
                return;
            }

            var sourceCancellation = _sourceCancellation;
            Preview.SetLoading(true);
            await _previewJob.RunOnContextAsync(
                token => PreparePreviewAsync(source, reference, 0, 0, sourceCancellation, token),
                result => ShowPreview(reference, result.Preview, result.Snapshot, status, preserveViewport: false),
                sourceCancellation);
        }
        catch (Exception ex)
        {
            if (_disposed || !ReferenceEquals(_previewItem, focused)) return;
            Preview.Clear();
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Acquires a source only after bounded preparation admission and releases it before the job signals completion.</summary>
    /// <param name="source">The texture adapter captured with this selection.</param>
    /// <param name="reference">The immutable occurrence to decode.</param>
    /// <param name="level">The requested authored mip, or zero for an ordinary image.</param>
    /// <param name="frameIndex">The requested stored frame, or zero for a DDS or container canvas.</param>
    /// <param name="sourceCancellation">The source generation that owns the adapter and selection.</param>
    /// <param name="cancellationToken">The scheduler's linked selection and shutdown lifetime.</param>
    /// <returns>Independent pixels and their source identity after all read and lease cleanup finishes.</returns>
    /// <exception cref="OperationCanceledException">The source retired or preparation was superseded.</exception>
    private async Task<(TexturePreviewPreparation Preview, BrowserSnapshot Snapshot)> PreparePreviewAsync(
        ITextureSource source, CanvasRef reference, int level, int frameIndex, CancellationToken sourceCancellation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var lease = _folder?.AcquireCurrent();
        if (lease is null || lease.Snapshot.CancellationToken != sourceCancellation)
            throw new OperationCanceledException(cancellationToken);
        var result = await Task.Run(() => TexturePreviewPreparation.ReadBounded(source, reference, level, frameIndex,
                PreviewImagePolicy, MaximumPreviewImageBytes, cancellationToken),
            cancellationToken);
        return (result, lease.Snapshot);
    }

    /// <summary>Publishes selected pixels and captures their original RGBA for explicit frame or mip export.</summary>
    /// <param name="reference">The source occurrence admitted by the current preview job.</param>
    /// <param name="result">The decoded image, bounded frame or mip choices and optional nonfatal discovery diagnostic.</param>
    /// <param name="snapshot">The source retained for this decode, used to reject obsolete publication.</param>
    /// <param name="status">The initiating pane, source and request authority retained for localized success status.</param>
    /// <param name="preserveViewport">Whether this is a frame or mip change within the retained preview occurrence.</param>
    /// <remarks>The PNG capture uses decoded original pixels, independently of asynchronous channel visualization.</remarks>
    private void ShowPreview(CanvasRef reference, TexturePreviewPreparation result, BrowserSnapshot snapshot,
        IWindowWorkflowServices status, bool preserveViewport)
    {
        if (_disposed || _folder?.IsCurrent(snapshot) != true || snapshot.CancellationToken.IsCancellationRequested ||
            !ReferenceEquals(_selected, reference)) return;
        var image = result.Image;
        _restoringImageSelection = true;
        try
        {
            Preview.SetSource(new DecodedImage(image.Width, image.Height, image.Rgba), preserveViewport);
            Preview.SetPalette(image.SourcePalette);
            Preview.SetMipLevels(result.Mips?.Levels.Select(level =>
                new ImageMipOption(level.Level, level.Width, level.Height)) ?? [], result.Level);
            Preview.SetFrames(Enumerable.Range(0, result.Frames?.FrameCount ?? 0)
                .Select(index => new ImageFrameOption(index)), result.FrameIndex);
        }
        finally { _restoringImageSelection = false; }
        // Existing export actions keep base pixels; only the explicit action uses another stored subresource.
        _selectedImage = result.Level == 0 && result.FrameIndex == 0 ? image : null;
        _displayedMipLevel = result.Level;
        _displayedFrameIndex = result.FrameIndex;
        var displayed = new DisplayedTexture(reference, image, snapshot, result.FrameIndex, result.Level);
        _displayedTexture = displayed;
        RefreshExportAvailability();
        UpdateDetails(reference, image, snapshot, result.Mips is null ? null : result.Level, result.MipDiagnostic,
            result.Frames?.FrameCount > 1 ? result.FrameIndex : null,
            result.Frames is { IsComplete: true } frames ? frames.FrameCount : null, result.FrameDiagnostic);
        WindowWorkflowContext.CaptureStatus(status, () => ReferenceEquals(_displayedTexture, displayed))
            .SetStatusResource("Textures.PreviewReady", reference.Name, image.Width, image.Height);
    }

    /// <summary>Serializes both subresource selectors through the existing latest-only job and source lease.</summary>
    /// <param name="sender">The shared native image preview.</param>
    /// <param name="selection">The changed frame or mip identity; both current choices are captured together.</param>
    private async void OnImageSubresourceChanged(object? sender, int selection)
    {
        if (_restoringImageSelection || _disposed || !_constructed || _selected is not { } reference || _source is not { } source)
            return;
        var level = Preview.SelectedMipLevel;
        var frameIndex = Preview.SelectedFrameIndex;
        var revision = ++_previewImageRevision;
        _previewJob.Cancel();
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _previewImageRevision && ReferenceEquals(_selected, reference));
        BrowserSnapshot? snapshot = null;
        try
        {
            var sourceCancellation = _sourceCancellation;
            Preview.SetLoading(true);
            await _previewJob.RunOnContextAsync(async token =>
                {
                    var result = await PreparePreviewAsync(source, reference, level, frameIndex, sourceCancellation, token);
                    snapshot = result.Snapshot;
                    return result;
                }, result =>
                {
                    if (revision == _previewImageRevision && Preview.SelectedMipLevel == level &&
                        Preview.SelectedFrameIndex == frameIndex)
                        ShowPreview(reference, result.Preview, result.Snapshot, status, preserveViewport: true);
                }, sourceCancellation);
        }
        catch (Exception error)
        {
            if (_disposed || revision != _previewImageRevision || !ReferenceEquals(_selected, reference) ||
                snapshot is not null && _folder?.IsCurrent(snapshot) != true) return;
            Preview.SetLoading(false);
            _restoringImageSelection = true;
            try
            {
                if (Preview.SelectedMipLevel != _displayedMipLevel) Preview.SetMipLevel(_displayedMipLevel);
                if (Preview.SelectedFrameIndex != _displayedFrameIndex) Preview.SetFrame(_displayedFrameIndex);
            }
            finally { _restoringImageSelection = false; }
            status.ReportFailure(nameof(TexturesTab), error);
        }
    }

    /// <summary>Switches the retained details and export controls without changing the image selection.</summary>
    /// <param name="sender">The contextual details/export selector.</param>
    /// <param name="args">The native selector notification.</param>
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
