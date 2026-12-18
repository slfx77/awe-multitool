using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.WinUI.Workflows;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.Media.Blender.Operations;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>
///     Browses individual models: the animated <c>.ASE</c> characters and every <c>3DSh</c> prop.
/// </summary>
public sealed partial class ModelsTab : UserControl, IAsyncDisposable
{
    private readonly BrowserFilterController<ModelThumbnailTile> _modelFilter;
    private readonly Button _noTree = new();
    private readonly Dictionary<ListRow, ModelThumbnailTile> _tiles = new(ReferenceEqualityComparer.Instance);
    private ListRow? _selectedRow;
    private InspectionTarget? _modelDetailsTarget;
    private bool _updatingModelProjection;
    private ApplicationThumbnailCache? _thumbnailCache;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "RetireModelThumbnails detaches and asynchronously disposes the loader; _thumbnailCleanup retains failed retirement for explicit retry.")]
    private ThumbnailLoader<ModelPreviewRequest>? _thumbnailSession;
    private Task _thumbnailRetirement = Task.CompletedTask;
    private readonly RetainedAsyncDisposal _thumbnailCleanup = new();
    private long _thumbnailSerial;
    private string? _thumbnailRoot;
    private CancellationToken _thumbnailSourceCancellation;
    private double _thumbnailScale = 1;
    private DisplayLanguage? _thumbnailLanguage;

    /// <summary>The shared controller's single retained collection of the original thumbnail adapters.</summary>
    private ReadOnlyObservableCollection<ModelThumbnailTile> VisibleModelTiles => _modelFilter.VisibleItems;

    /// <summary>The shared native list/gallery surface; the row remains the preview identity in either mode.</summary>
    private GridView ModelList => ModelGallery.ItemsView;

    /// <summary>Retains preview focus while a visibility-only search removes its native list container.</summary>
    private ListRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (!ReferenceEquals(_selectedRow, value))
            {
                _selectedRow = value;
                ClearModelDetails();
            }
            ModelList.SelectedItem = value is not null && VisibleModelTiles.Contains(GetThumbnailTile(value)) ? GetThumbnailTile(value) : null;
        }
    }

    /// <summary>Revokes details when the actual source row changes, independently of native tile replacement.</summary>
    /// <param name="value">The admitted original row, or null when selection retires.</param>
    private void SetSelectedRowReference(ListRow? value)
    {
        if (ReferenceEquals(_selectedRow, value)) return;
        _selectedRow = value;
        ClearModelDetails();
    }

    /// <summary>Revokes the details occurrence and native workflow binding without changing source ownership.</summary>
    private void ClearModelDetails()
    {
        _modelDetailsTarget = null;
        DetailsPane.Clear();
        DetailsPane.UseSharedCatalog = false;
    }

    /// <summary>Resolves thumbnail captions through the owning window's current shared language.</summary>
    /// <param name="key">The invariant shared catalog key.</param><returns>The current display text.</returns>
    private string ThumbnailText(string key) => ThumbnailStrings.GetString(key);

    /// <summary>Combines the existing application snapshot and shared thumbnail labels for the window's current language.</summary>
    private ModelThumbnailStringCatalog ThumbnailStrings => new(Workflow.Window.Localization.Language.Catalog,
        SharedStrings.Create(Workflow.Window.Localization.Language.Culture, Workflow.Window.Localization.Language.IsPseudoLocalized));

    /// <summary>The shared composition's retained viewport, retired by the existing presenter.</summary>
    private NativeSceneView NativeModelView => NativeModelHost.View;

    /// <summary>The shared composition's camera controls; navigation never recreates them.</summary>
    private NativeSceneCameraControls NativeCameraControls => NativeModelHost.CameraControls;

    /// <summary>The shared composition's animation controls bound to the native clock.</summary>
    private NativeSceneAnimationControls NativeAnimationControls => NativeModelHost.AnimationControls;

    private WindowWorkflowContext? _workflowContext;
    private ExportJobPresenter<ModelExportJobRequest, bool>? _export;
    private readonly ExclusiveWorkflowOperation _exportActions;
    private readonly ExclusiveWorkflowOperation _destinationActions;
    private readonly ExclusiveWorkflowOperation _sourceCheckActions;
    private IAsyncDisposable? _failedModelInputOwner;
    private bool _preparedExportAvailable;
    private long _exportRequestRevision;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private AssetTabLocation? _location;
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private static readonly string[] ModelFileExtensions = [".grn", ".gr2", ".glb"];
    private static readonly string[] GrnAnimationFileExtensions = [".grn"];
    private static readonly string[] Gr2AnimationFileExtensions = [".gr2"];
    // Folder scans, suggestion searches and complete candidate preparation share one cancellable worker slot.
    private readonly LatestOnlyJob _scanJob = new(maximumConcurrency: 1);
    private object _catalogStatusRequest = new();
    // A direct-file admission retains the old catalog during metadata validation.
    private object? _catalogAdmissionRequest;
    private IWindowWorkflowServices? _catalogStatus;
    private List<ListRow> _all = [];
    private ModelAnimationCatalog? _animationCatalog;
    private AseDirectoryCatalog? _companions;
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private GrannyTextureLibrary? _grannyTextures;
    private LegacyModelDocument? _lastDocument;
    private ModelPreviewPreparation? _lastPreparation;
    private ModelPreviewRequest? _lastDetailsRequest;
    private IReadOnlyDictionary<string, string>? _lastPreparedReaderOptions;
    private string _lastStem = "model";
    private string _lastTextureRelativeSource = "model.source";
    private string? _modelRoot;
    private readonly LatestOnlyJob _previewJobs = new(1);
    private readonly RetainedAsyncDisposal _auxiliarySourceCleanup = new();
    private long _previewRevision;
    private long _activePreviewRevision;
    private GameTextureLibrary? _textures;
    private bool _updatingAnimations;
    private bool _updatingOutfits;
    private bool _sourceOwnedPreviewStarted;
    private AssetBrowserCatalog? _outfitCatalog;
    private readonly Dictionary<ModelEntry, ModelEntry> _outfitSelections = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Task> _pendingPreviews = [];
    private CancellationToken _modelSourceCancellation;
    private NativeModelPresenter? _nativePresenter;
    private Core.Diagnostics.ViewerParityTrace? _parityTrace;
    private bool _selectingModelSource;
    private Task? _disposeTask;
    private bool _presentationActive = true;
    private Func<object, BrowserSnapshot?, long, Exception, Task>? _nativeFailureReporter;
    private Func<Task>? _resumeBrowserPreview;
    private long _browserFallbackSerial;
    private bool _browserFallbackLoading;
    private ModelEntry? _presentedEntry;
    private BrowserSnapshot? _presentedSnapshot;
    private bool _presentedNatively;
    private NativeSceneCameraState? _recompositionCamera;
    private long _browserCameraRevision;
    private bool _browserCameraAvailable;
    private readonly List<Exception> _previewDiagnosticFailures = [];

    /// <summary>Creates one shared hierarchy projection and binds the retained list/gallery to it.</summary>
    public ModelsTab()
    {
        _exportActions = new(static () => { }, RefreshExportAvailability, ReportExportCommandFailure);
        _destinationActions = new(static () => { }, static () => { }, ReportExportCommandFailure);
        _sourceCheckActions = new(static () => { }, RefreshSourceCheckControls, ReportExportCommandFailure);
        _modelFilter = new BrowserFilterController<ModelThumbnailTile>(ModelSearchFields, KnownModelChildren,
            static tile => tile.Row is ContainerEntry { IsExpanded: true });
        InitializeComponent();
        ModelGallery.ViewMode = BrowserViewMode.List;
        ModelList.ItemsSource = VisibleModelTiles;
        AutomationProperties.SetAutomationId(ModelList, "ModelList");
        ModelList.SelectionChanged += ModelList_SelectionChanged;
        ModelGallery.ThumbnailRequested += ModelThumbnailRequested;
        ModelGallery.ThumbnailScaleChanged += ModelThumbnailScaleChanged;
        SearchToolbar.SearchChanged += Filter_TextChanged;
        var selectVisible = SearchToolbar.Results.SelectVisible;
        selectVisible.Visibility = Visibility.Visible;
        selectVisible.IsEnabled = false;
        UiText.Bind(selectVisible, ContentControl.ContentProperty, "Models.Checks.Visible");
        AutomationProperties.SetAutomationId(selectVisible, "Models.CheckVisible");
        selectVisible.Click += CheckVisible_Click;
        _modelTypes.Changed += OnModelTypesChanged;
        SearchToolbar.SettingsFailed += ModelViewSettingsFailed;
        ModelViewer.SetIdlePromptKey("Viewer.IdleModel");

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds the existing window and shared workspace while retaining both center preview backends.</summary>
    /// <param name="context">The borrowed workspace and native window services, including the retained localization owner.</param>
    /// <remarks>Panel widths and collapse state belong to this pane instance and are never persisted.</remarks>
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
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, context.Window.Localization);
        ModelViewer.BindWindowServices(context.Window);
        _workflowContext = context;
        context.Workspace.Changed += OnSourceChanged;
        ModelTypeFilters.Initialize(_modelTypes, context.Window.Localization, "Models.Filter.Types");
        ThumbnailCacheActions.Failed += OnThumbnailCacheFailed;
        if (_thumbnailCache is { } cache)
            ThumbnailCacheActions.Initialize(cache, context.Window.Localization, "Models.ThumbnailCache.Clear");
        _export = new ExportJobPresenter<ModelExportJobRequest, bool>(new ModelExportJobOperation(),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization, static written => written);
        ExportDestination.Initialize(context.Window.Localization, "Models.Export.Destination");
        SourceConversionOptions.Initialize(ModelWorkflow.CreateWriters(), context.Window.Localization, "Models.SourceConversion");
        InitializeSourceChecks();
        _thumbnailLanguage = context.Window.Localization.Language;
        _thumbnailLanguage.Changed += ModelThumbnailLanguageChanged;
        // Models are grouped by container in the gallery, so the layout's tree pane stays hidden.
        Workspace.UseTreeToolbarButton(_noTree);
        Workspace.Initialize(context.Window.Localization, null, "Models");
        Workspace.TreePanel.SetCollapsed(true);
        RefreshExportAvailability();
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    /// <summary>Initializes the retained inspector and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Models pane.</param>
    /// <param name="e">The first native loaded notification; a retired pane creates no layout owner.</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            // A SelectorBar rejects a selection before it is loaded.
            PanelSelector.SelectedItem = DetailsPanelItem;
            var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
            _location ??= new AssetTabLocation(Workflow.Window.Localization, Workspace, FolderText, "Assets.ModelsOnly", OpenModelButton);
            await SearchToolbar.InitializeAsync(ModelGallery, Workflow.Window.Localization,
                new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Models"));
            if (_disposed) return;

            EnsureFolderBinding();
            _folder!.Sync();
        }
        catch (Exception ex)
        {
            Report(ex, Workflow.CaptureStatus(() => !_disposed));
        }
    }

    /// <summary>Preserves this pane's diagnostic prefix and error resource on its owning window.</summary>
    /// <param name="ex">The operation failure to report.</param>
    /// <param name="status">Authority captured before the failing work; null preserves diagnostic logging only.</param>
    private static void Report(Exception ex, IWindowWorkflowServices? status)
    {
        Console.WriteLine($"[AweMultitool] ModelsTab: {ex}");
        status?.SetStatusResource("Status.ModelsTabxaml.1", ex.Message);
    }

    /// <summary>Captures the displayed catalog and selection before a preview or picker yields.</summary>
    /// <returns>A publisher that cannot become authoritative for a replacement catalog or selection.</returns>
    private IWindowWorkflowServices CaptureSelectionStatus()
    {
        var entry = SelectedRow;
        var catalog = _catalogStatus ?? Workflow.CaptureStatus(() => false);
        return WindowWorkflowContext.CaptureStatus(catalog,
            () => !_disposed && ReferenceEquals(SelectedRow, entry));
    }

    /// <summary>Captures the exact admitted preview owner while retaining the catalog's original source or direct-file authority.</summary>
    /// <param name="revision">The original request revision, or zero while clearing.</param>
    /// <param name="cancellationToken">The captured source or retained selection lifetime.</param>
    /// <returns>A publisher invalidated by preview replacement, cancellation or catalog retirement.</returns>
    private IWindowWorkflowServices CapturePreviewStatus(long revision, CancellationToken cancellationToken)
    {
        var status = CaptureSelectionStatus();
        return WindowWorkflowContext.CaptureStatus(status, () => !_disposed && revision != 0 &&
            Volatile.Read(ref _activePreviewRevision) == revision && !cancellationToken.IsCancellationRequested);
    }

    /// <summary>Retains the existing source binding for ordinary browsing and the opt-in native route.</summary>
    private void EnsureFolderBinding()
    {
        _folder ??= new SharedFolderBinding(Workflow, this, nameof(ModelsTab), path =>
        {
            FolderText.Text = path;
            FolderText.Visibility = Visibility.Collapsed;
        }, LoadModelsAsync, loadOwnsFailureStatus: true, cancelLoad: _scanJob.Cancel);
    }

    /// <summary>Injects window-owned services into the admitted native Models presenter with optional parity observations.</summary>
    /// <param name="graphics">Window-owned native graphics service.</param><param name="trace">Optional developer-route observations.</param>
    internal void EnableNativePreview(Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics graphics,
        Core.Diagnostics.ViewerParityTrace? trace = null)
    {
        if (_nativePresenter is not null) throw new InvalidOperationException("Native Models was already configured.");
        _parityTrace = trace;
        _nativePresenter = new NativeModelPresenter(NativeModelHost, graphics, Workflow.Window, trace, OpenInspectedSource);
        _nativePresenter.PresentationFailed += OnNativePresentationFailed;
        _nativePresenter.SharedPresentationFailed += OnSharedNativePresentationFailed;
    }

    /// <summary>Uses the existing folder scan, companion resolution, selection conversion, and native presenter for one explicit fixture.</summary>
    /// <param name="path">The model file in the current workspace folder to select and present.</param>
    /// <exception cref="InvalidOperationException">The source has not been opened, its catalog did not load, or the explicit row cannot be selected.</exception>
    /// <param name="animateOwnAnimation">Explicitly selects this Granny file's own clips.</param>
    /// <param name="animationPath">Explicit Granny 2 clip; never inferred from nearby files.</param>
    /// <param name="shapeId">The explicitly selected OMT shape chunk; containers are not combined into one prop.</param>
    /// <exception cref="AggregateException">Parity setup and source retirement both fail.</exception>
    internal async Task OpenParitySourceAsync(string path, bool animateOwnAnimation = false, string? animationPath = null,
        int? shapeId = null)
    {
        var omt = Path.GetExtension(path).Equals(".omt", StringComparison.OrdinalIgnoreCase);
        if (!omt && !Path.GetExtension(path).Equals(".ase", StringComparison.OrdinalIgnoreCase))
        {
            await OpenModelFileAsync(path, animateOwnAnimation, animationPath, propagateFailure: true);
            return;
        }
        EnsureFolderBinding();
        var lease = _folder!.AcquireCurrent() ?? throw new InvalidOperationException("Open the parity source's folder first.");
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            await _folder.EnsureLoadedAsync(lease.Snapshot);
            lease.Snapshot.CancellationToken.ThrowIfCancellationRequested();
            if (_disposed || !_folder.IsCurrent(lease.Snapshot)) return;
            if (_modelSourceCancellation != lease.Snapshot.CancellationToken)
                throw new InvalidOperationException("The parity source's catalog did not load.");
            ModelEntry? entry;
            if (omt)
            {
                var container = _all.OfType<ContainerEntry>().FirstOrDefault(candidate =>
                    StringComparer.OrdinalIgnoreCase.Equals(candidate.Path, path)) ??
                    throw new InvalidOperationException("The explicit OMT container is absent from its loaded catalog.");
                entry = LoadChildren(container).SingleOrDefault(model => model.ChunkId == shapeId) ??
                    throw new InvalidOperationException("The explicit OMT shape is absent from its container.");
                container.IsExpanded = true;
            }
            else
            {
                entry = _all.OfType<ModelEntry>().FirstOrDefault(model =>
                    model.Source == ModelSource.Ase && StringComparer.OrdinalIgnoreCase.Equals(model.Path, path));
                if (entry is null)
                {
                    entry = new ModelEntry
                    {
                        Path = path,
                        Source = ModelSource.Ase,
                        DisplayName = Path.GetFileNameWithoutExtension(path),
                        IsChild = false,
                        Summary = ""
                    };
                    _all.Add(entry);
                    RefreshModelTypes();
                    InitializeModelChecks(_modelSourceCancellation);
                }
            }
            SearchToolbar.Query = "";
            _modelTypes.SetSelected(entry.Source.ToString(), true);
            ApplyFilter();
            _selectingModelSource = true;
            try { SelectedRow = entry; PopulateAnimations(); }
            finally { _selectingModelSource = false; }
            if (!ReferenceEquals(SelectedRow, entry))
                throw new InvalidOperationException("The parity source could not be selected after its catalog loaded.");
            await ShowSelectedAsync(propagateFailure: true);
        }, lease);
    }

    /// <summary>Stops both preview backends on departure and activates only the visible browser backend before resuming deferred loading.</summary>
    /// <param name="active">Whether Models is the selected application pane.</param>
    internal void SetPresentationActive(bool active)
    {
        if (_disposed) return;
        _presentationActive = active;
        if (!active)
        {
            ResetAnimationBrowser();
        }
        _nativePresenter?.SetPresentationActive(active);
        DetailsPane.SetPresentationActive(active);
        SourceCheckResultView.SetPresentationActive(active);
        var presentationOwner = Volatile.Read(ref _activePreviewRevision);
        ObserveDeferredPreview(TrackPreview(_ => ModelViewer.SetPresentationActiveAsync(
            active && ModelViewer.Visibility == Visibility.Visible)), presentationOwner, _modelSourceCancellation);
        if (!active && _browserFallbackLoading)
        {
            ++_browserFallbackSerial;
            _browserFallbackLoading = false;
            ++_browserCameraRevision;
            _browserCameraAvailable = false;
            var owner = Volatile.Read(ref _activePreviewRevision);
            ObserveDeferredPreview(TrackPreview(_ => ModelViewer.ClearAsync()), owner, _modelSourceCancellation);
        }
        else if (active && _resumeBrowserPreview is { } resume)
        {
            _resumeBrowserPreview = null;
            var owner = Volatile.Read(ref _activePreviewRevision);
            ObserveDeferredPreview(TrackPreview(_ => resume()), owner, _modelSourceCancellation);
        }
    }

    /// <summary>Revokes a replaced folder catalog immediately, even when Models is hidden or the new source is an archive.</summary>
    /// <param name="sender">The existing window workspace.</param><param name="args">Its source-publication notification.</param>
    /// <remarks>Independent direct-file catalogs and already-admitted export jobs retain their own lifetimes.
    /// The existing folder binding remains responsible for loading a newly visible folder.</remarks>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_disposed || !_modelSourceCancellation.CanBeCanceled ||
            _modelSourceCancellation == Workflow.Workspace.Session.Current?.CancellationToken) return;
        _catalogStatusRequest = new object();
        _catalogStatus = null;
        _modelSourceCancellation = default;
        _scanJob.Cancel();
        var selecting = _selectingModelSource;
        _selectingModelSource = true;
        try { ObserveDeferredPreview(TrackPreview(_ => ResetCatalogue()), 0, CancellationToken.None); }
        finally { _selectingModelSource = selecting; }
    }

    /// <summary>Whether catalog loads, preparation inputs and independent source-lease cleanup have completely retired.</summary>
    internal bool FolderSourceRetired => !_previewJobs.HasRetainedInputs &&
        !_auxiliarySourceCleanup.HasPending && !_thumbnailCleanup.HasPending && _folder?.IsRetired != false;

    /// <summary>Explicitly retries retained preparation, auxiliary leases, thumbnails and catalog cleanup without replaying native teardown.</summary>
    /// <returns>Completion after all four independent owner groups have received their cleanup attempt.</returns>
    /// <exception cref="Exception">One original cleanup fails, or an aggregate preserves all independent failures.</exception>
    internal async ValueTask RetireFolderSourceAsync()
    {
        List<Exception> failures = [];
        try { await _previewJobs.RetryRetainedInputCleanupAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await _auxiliarySourceCleanup.RetryFailedAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await RetryModelThumbnailRetirementAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try
        {
            if (_folder is { } folder)
            {
                await folder.DisposeAsync();
            }
        }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }
        if (failures.Count > 1)
        {
            throw new AggregateException("Models source cleanup remains incomplete.", failures);
        }
    }

    /// <summary>Publishes shutdown before callbacks can reenter and drains conversion while the window remains mounted.</summary>
    /// <returns>The shared shutdown task; after failure, an explicit later call retries retained export inputs
    /// while preserving the original shutdown diagnostic. Preparation inputs use the separate source-cleanup retry.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is { IsFaulted: true } failed && _failedModelInputOwner is not null)
            return new ValueTask(RetryModelInputRetirementAfterShutdownAsync(failed));
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Settles the public retirement marker for both aggregated cleanup failures and unexpected exceptions.</summary>
    /// <param name="completion">The marker published before cancellation or borrowed controls can reenter.</param>
    /// <returns>Completion after the original cleanup outcome has been transferred.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try { await DisposeCoreAsync(); completion.TrySetResult(); }
        catch (OperationCanceledException error) { completion.TrySetCanceled(error.CancellationToken); }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Reports successful native retirement independently of conversion or browser cleanup failures.</summary>
    internal bool NativeResourcesRetired { get; private set; }

    /// <summary>Detaches layout observers, cancels pending work, and releases source leases and renderer owners in dependency order.</summary>
    /// <returns>Completion after the existing preview and native renderer retirement has finished.</returns>
    /// <remarks>Panel disposal retains content and never disposes borrowed window or localization services.</remarks>
    private async Task DisposeCoreAsync()
    {
        List<Exception> failures = [];
        Task exportActions = Task.CompletedTask;
        try { exportActions = _exportActions.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); }
        Task destinationActions = Task.CompletedTask;
        try { destinationActions = _destinationActions.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); }
        Task sourceCheckActions = Task.CompletedTask;
        try { sourceCheckActions = _sourceCheckActions.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); }
        CollectCleanupFailure(() => _export?.Cancel(), failures);
        CollectCleanupFailure(RetireSourceChecks, failures);
        CollectCleanupFailure(_scanJob.Cancel, failures);
        CollectCleanupFailure(ResetAnimationBrowser, failures);
        CollectCleanupFailure(CancelPreview, failures);
        Task previewRetirement = Task.CompletedTask;
        try { previewRetirement = _previewJobs.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); }
        var actions = Task.WhenAll(exportActions, destinationActions, sourceCheckActions);
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));
        try { await RetryFailedModelInputOwnerAsync(); }
        catch (Exception failure) { failures.Add(failure); }

        ResetModelChecks();
        ++_thumbnailSerial;
        _thumbnailRoot = null;
        ModelList.SelectionChanged -= ModelList_SelectionChanged;
        _modelTypes.Changed -= OnModelTypesChanged;
        ModelTypeFilters.Dispose();
        _modelFilter.Dispose();
        ModelGallery.ThumbnailRequested -= ModelThumbnailRequested;
        ModelGallery.ThumbnailScaleChanged -= ModelThumbnailScaleChanged;
        SearchToolbar.SearchChanged -= Filter_TextChanged;
        _location?.Dispose();
        SearchToolbar.Results.SelectVisible.Click -= CheckVisible_Click;
        SearchToolbar.SettingsFailed -= ModelViewSettingsFailed;
        ThumbnailCacheActions.Failed -= OnThumbnailCacheFailed;
        if (_thumbnailLanguage is not null) _thumbnailLanguage.Changed -= ModelThumbnailLanguageChanged;
        if (_workflowContext is not null) _workflowContext.Workspace.Changed -= OnSourceChanged;
        var thumbnailRetirement = RetireModelThumbnails();
        if (_nativePresenter is not null) _nativePresenter.PresentationFailed -= OnNativePresentationFailed;
        if (_nativePresenter is not null) _nativePresenter.SharedPresentationFailed -= OnSharedNativePresentationFailed;
        Loaded -= OnLoaded;
        Task layoutRetirement;
        try { layoutRetirement = Workspace.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); layoutRetirement = Task.CompletedTask; }
        _modelDetailsTarget = null;
        DetailsPane.Dispose();
        SourceCheckResultView.Failed -= SourceCheckPresentationFailed;
        SourceCheckResultView.Dispose();
        await previewRetirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (previewRetirement.Exception is { } previewFailures) failures.AddRange(previewFailures.InnerExceptions);
        else if (previewRetirement.IsCanceled) failures.Add(new TaskCanceledException(previewRetirement));
        Task folderRetirement;
        try { folderRetirement = _folder?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception exception) { folderRetirement = Task.FromException(exception); }
        var scanRetirement = _scanJob.DisposeAsync().AsTask();
        ResetPresentedCamera();
        Task cacheRetirement;
        try { cacheRetirement = ThumbnailCacheActions.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); cacheRetirement = Task.CompletedTask; }
        Task exportRetirement;
        try { exportRetirement = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception exception) { failures.Add(exception); exportRetirement = Task.CompletedTask; }
        try { await exportRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await scanRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await folderRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await thumbnailRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await cacheRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await layoutRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await SearchToolbar.DisposeAsync(); ModelGallery.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        try { await Task.WhenAll(_pendingPreviews.ToArray()); }
        catch (Exception exception) { failures.Add(exception); }
        failures.AddRange(_previewDiagnosticFailures);
        try
        {
            if (_nativePresenter is not null) await _nativePresenter.DisposeAsync();
            else
            {
                try { NativeModelHost.InspectionControls.Dispose(); }
                catch (Exception exception) { failures.Add(exception); }
                try { NativeCameraControls.Dispose(); }
                catch (Exception exception) { failures.Add(exception); }
                try { NativeAnimationControls.Dispose(); }
                catch (Exception exception) { failures.Add(exception); }
                await NativeModelView.DisposeAsync();
            }
            NativeResourcesRetired = true;
        }
        catch (Exception exception) { failures.Add(exception); }
        try { ModelViewer.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count != 0) throw new AggregateException("Models preview cleanup failed.", failures);
    }

    /// <summary>Preserves an independent cancellation or cleanup failure while later owners still retire.</summary>
    /// <param name="cleanup">The synchronous owner callback to attempt.</param>
    /// <param name="failures">The failures returned after retirement completes.</param>
    private static void CollectCleanupFailure(Action cleanup, List<Exception> failures)
    {
        try { cleanup(); }
        catch (Exception exception) { failures.Add(exception); }
    }

    /// <summary>Opens a shared source while retaining pane authority for picker failures.</summary>
    /// <param name="sender">The source command.</param><param name="e">The click event.</param>
    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureStatus(() => !_disposed);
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
            Report(ex, status);
        }
    }

    /// <summary>Opens an independent model catalog and publishes it only if no newer catalog request or shutdown supersedes its preview cleanup.</summary>
    /// <param name="sender">The direct model command.</param>
    /// <param name="e">The native command event.</param>
    /// <remarks>Current failures are reported while the window remains open. Direct files do not borrow the explored folder lifetime.</remarks>
    private async void OpenModel_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureStatus(() => !_disposed);
        try
        {
            var filePath = await Workflow.Window.PickFileAsync(ModelFileExtensions);
            if (filePath is null || _disposed || Workflow.IsClosing)
            {
                return;
            }

            await OpenModelFileAsync(filePath);
        }
        catch (Exception ex)
        {
            if (!_disposed && !Workflow.IsClosing) Report(ex, status);
        }
    }

    /// <summary>Inspects one independent model off-thread under the existing latest-only catalog owner, then adopts its preview.</summary>
    /// <param name="filePath">An explicit Granny or GLB file; the owning Explore source remains independent.</param>
    /// <param name="animateOwnAnimation">Whether this Granny source's own clips were explicitly requested.</param>
    /// <param name="animationPath">An explicitly selected Granny 2 clip, never guessed from adjacent files.</param>
    /// <param name="propagateFailure">Whether a failed initial presentation must fail the diagnostic route.</param>
    /// <returns>Completion after inspection, catalog retirement and latest-result preview adoption, or superseding cancellation.</returns>
    /// <remarks>Metadata and option validation finish before clearing the preceding catalog. Replacement and shutdown
    /// cancel inspection without borrowing the Explore source or retaining the short-lived scan token for playback.</remarks>
    private async Task OpenModelFileAsync(string filePath, bool animateOwnAnimation = false,
        string? animationPath = null, bool propagateFailure = false)
    {
        var status = Workflow.CaptureStatus(() => !_disposed);
        ModelEntry? entry = null;
        var selected = false;
        var request = new object();

        // Admission precedes inspection and preview cleanup so a later folder or direct-file request wins,
        // even when an obsolete metadata read or the old viewer's asynchronous clear finishes last.
        // _scanJob owns cancellation; direct files are independent of Explore and preview lifetimes.
        _catalogAdmissionRequest = request;
        try
        {
            await _scanJob.RunOnContextAsync(async token =>
            {
                _catalogStatusRequest = request;
                status = Workflow.CaptureStatus(() => !_disposed && ReferenceEquals(_catalogStatusRequest, request));
                _catalogStatus = status;
                var prepared = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    ModelEntry candidate;
                    if (Path.GetExtension(filePath).Equals(".glb", StringComparison.OrdinalIgnoreCase))
                    {
                        candidate = new ModelEntry
                        {
                            Path = filePath,
                            DisplayName = Path.GetFileNameWithoutExtension(filePath),
                            Source = ModelSource.Glb,
                            IsChild = false,
                            Summary = "glTF binary"
                        };
                    }
                    else
                    {
                        var info = GrannyModelLoader.Inspect(filePath, token);
                        if (!info.HasModel)
                        {
                            throw new InvalidDataException($"{Path.GetFileName(filePath)} does not contain a renderable model.");
                        }

                        // Direct-file admission is independent of the previous preview and Explore source.
                        var character = info.IsGranny2 ? null : GamClassTable.FindVerifiedIdleForModel(filePath,
                            cancellationToken: token);
                        candidate = new ModelEntry
                        {
                            Path = filePath,
                            DisplayName = Path.GetFileNameWithoutExtension(filePath),
                            CharacterBinding = character,
                            EngineClass = character?.Class,
                            Source = info.IsGranny2 ? ModelSource.Granny2 : ModelSource.Granny1,
                            HasOwnAnimation = info.HasOwnAnimation,
                            IsChild = false,
                            Summary = GrannySummary(info)
                        };
                    }

                    if (animateOwnAnimation && (candidate.Source is not (ModelSource.Granny1 or ModelSource.Granny2) ||
                                                !candidate.HasOwnAnimation || animationPath is not null))
                        throw new ArgumentException("Own animation requires a Granny model with self-contained clips.");
                    if (animationPath is not null && candidate.Source is not (ModelSource.Granny1 or ModelSource.Granny2))
                        throw new ArgumentException("An explicit animation file requires a Granny model.");
                    candidate.ExplicitAnimationPath = animationPath;
                    token.ThrowIfCancellationRequested();
                    return candidate;
                }, token);
                token.ThrowIfCancellationRequested();
                _modelSourceCancellation = default;
                await ResetCatalogue();
                token.ThrowIfCancellationRequested();
                return prepared;
            }, current =>
            {
                if (_disposed || Workflow.IsClosing) return;
                _all = [current];
                RefreshModelTypes();
                InitializeModelChecks(CancellationToken.None);
                BeginModelThumbnails(Path.GetDirectoryName(current.Path)!, CancellationToken.None);
                FolderText.Text = filePath;
                FolderText.Visibility = Visibility.Visible;
                SearchToolbar.Query = "";
                ApplyFilter();
                RefreshExportAvailability();
                _selectingModelSource = true;
                try
                {
                    SelectedRow = current;
                    PopulateAnimations(selectExplicit: animationPath is not null);
                    if (animateOwnAnimation)
                    {
                        AnimationCombo.SelectedItem = AnimationCombo.Items.OfType<ComboBoxItem>()
                            .FirstOrDefault(item => Equals(item.Tag, "Models.Animation.Own"));
                    }
                }
                finally { _selectingModelSource = false; }
                entry = current;
                selected = true;
                status.SetStatusResource("Status.ModelsTabxaml.2", Path.GetFileName(filePath));
            }, CancellationToken.None);
        }
        finally
        {
            if (ReferenceEquals(_catalogAdmissionRequest, request)) _catalogAdmissionRequest = null;
        }
        if (selected && !_disposed && !Workflow.IsClosing && ReferenceEquals(_catalogStatusRequest, request) &&
            ReferenceEquals(SelectedRow, entry))
            await ShowSelectedAsync(propagateFailure);
    }

    /// <summary>Admits one folder catalog with its captured source and stable request authority before yielding to preview cleanup.</summary>
    /// <param name="root">The admitted folder path.</param><param name="cancellationToken">Its existing source lifetime.</param>
    /// <param name="status">The source-bound status services captured by the folder binding.</param>
    /// <returns>Completion after preview retirement and the latest-only scan finish.</returns>
    /// <remarks>This callback exclusively owns catalog failure display; the binding still logs and observes the original fault.
    /// Cancellation propagates without error status. A failed status publisher preserves both failures.</remarks>
    /// <exception cref="AggregateException">Both catalog loading and its status publication fail.</exception>
    private async Task LoadModelsAsync(string root, IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        var request = new object();
        // Folder admission supersedes a direct-file request even while its canceled parser drains.
        // A later direct-file admission keeps its own identity and cannot be cleared by that predecessor.
        _catalogAdmissionRequest = null;
        _catalogStatusRequest = request;
        status = WindowWorkflowContext.CaptureStatus(status, () => !_disposed && ReferenceEquals(_catalogStatusRequest, request));
        _catalogStatus = status;
        try
        {
            _modelSourceCancellation = cancellationToken;
            // A folder change invalidates all path-backed state before the first await. Apart from
            // preventing stale exports, this ensures an older scan cannot leave its selected model on
            // screen while the replacement catalogue is still being built.
            var clearTask = ResetCatalogue();
            status.SetStatusResource("Status.ModelsTabxaml.3");

            // Start the latest-only job before yielding to the viewer clear, so two folder changes retain
            // their invocation order even if one WebView operation completes before the other.
            var scanTask = _scanJob.RunAsync(
                token => Scan(root, token),
                scan => ShowCatalogue(scan, status), cancellationToken);
            await clearTask;
            await scanTask;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            try { status.SetStatusResource("Status.ModelsTabxaml.1", exception.Message); }
            catch (Exception reportingFailure)
            {
                throw new AggregateException("Models catalog failure reporting failed.", exception, reportingFailure);
            }
            throw;
        }
    }

    /// <summary>Publishes the admitted catalog and its summary using the original request authority.</summary>
    /// <param name="scan">The latest successful scan.</param><param name="status">Its captured status publisher.</param>
    private void ShowCatalogue(ModelScanResult scan, IWindowWorkflowServices status)
    {
        _all = scan.Entries;
        _animationCatalog = scan.Animations;
        RefreshModelTypes();
        _textures = new GameTextureLibrary(scan.Root);
        _grannyTextures = new GrannyTextureLibrary(scan.Root);
        _companions = scan.Companions;
        _modelRoot = scan.Root;
        InitializeModelChecks(_modelSourceCancellation);
        BeginModelThumbnails(scan.Root, _modelSourceCancellation);
        ApplyFilter();
        RefreshExportAvailability();

        status.SetStatusResource("Status.ModelsTabxaml.4", scan.Entries.OfType<ModelEntry>().Count(), scan.Entries.OfType<ContainerEntry>().Count());
    }

    private Task ResetCatalogue()
    {
        RetireSourceChecks();
        ResetModelChecks();
        CancelPreview();
        ++_thumbnailSerial;
        _thumbnailRoot = null;
        var thumbnails = RetireModelThumbnails();
        _all = [];
        _animationCatalog = null;
        ResetAnimationBrowser();
        _outfitSelections.Clear();
        _outfitCatalog = null;
        RefreshModelTypes();
        _textures = null;
        _grannyTextures = null;
        _companions = null;
        _modelRoot = null;
        SelectedRow = null;
        _modelFilter.ReplaceItems(Array.Empty<ModelThumbnailTile>());
        _tiles.Clear();
        ExportAllButton.IsEnabled = false;
        var clearTask = ClearPreviewAndExportAsync();

        ClearModelDetails();
        PopulateAnimations();
        return Task.WhenAll(clearTask, thumbnails);
    }

    private void CancelPreview()
    {
        Interlocked.Exchange(ref _activePreviewRevision, 0);
        _nativeFailureReporter = null;
        _resumeBrowserPreview = null;
        _previewJobs.Cancel();
    }

    /// <summary>
    ///     Invalidates selection-derived output synchronously before optionally clearing both viewers.
    ///     Same-model recomposition keeps the presented view without leaving its old export available.
    /// </summary>
    /// <param name="preserveCamera">Keeps a previously admitted same-model view while its replacement is prepared.</param>
    /// <returns>Viewer retirement, or completed work when only prepared output is invalidated.</returns>
    private Task ClearPreviewAndExportAsync(bool preserveCamera = false)
    {
        InvalidatePreviewAndExport();
        return ClearPreviewPresentationAsync(preserveCamera);
    }

    /// <summary>Revokes prepared exports and deferred callbacks before selection admission can yield or reenter.</summary>
    private void InvalidatePreviewAndExport()
    {
        _lastPreparation = null;
        _lastDetailsRequest = null;
        _lastPreparedReaderOptions = null;
        _lastDocument = null;
        _nativeFailureReporter = null;
        _resumeBrowserPreview = null;
        ++_browserFallbackSerial;
        _browserFallbackLoading = false;
        SetExportEnabled(false);
        ModelViewer.CaptureSource = null;
        ModelViewer.CaptureOptions = null;
    }

    /// <summary>Clears backend presentation only while its caller retains the original preparation input.</summary>
    /// <param name="preserveCamera">Retains the same-model viewport while resetting its presentation messages.</param>
    /// <returns>Complete browser/native clear, or completed work for same-model recomposition.</returns>
    private Task ClearPreviewPresentationAsync(bool preserveCamera)
    {
        ModelViewer.SetLoading(false);
        ModelViewer.SetError(null);
        ModelViewer.SetInfo("");
        if (preserveCamera) return Task.CompletedTask;
        ResetPresentedCamera();
        NativeModelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        return Task.WhenAll(ModelViewer.ClearAsync(), _nativePresenter?.ClearAsync() ?? Task.CompletedTask);
    }

    /// <summary>Retires camera identity whenever the source or model is cleared, without retaining a source lease.</summary>
    private void ResetPresentedCamera()
    {
        _presentedEntry = null;
        _presentedSnapshot = null;
        _presentedNatively = false;
        _recompositionCamera = null;
        ++_browserCameraRevision;
        _browserCameraAvailable = false;
    }

    /// <summary>Records a successfully adopted model so only recompositions of its exact source may retain the view.</summary>
    /// <param name="entry">The current model occurrence, independent of checked export selection.</param>
    /// <param name="snapshot">The exact source generation, or null for an independently opened model.</param>
    /// <param name="native">Whether the native presenter owns the newly adopted view.</param>
    private void RememberPresentedCamera(ModelEntry entry, BrowserSnapshot? snapshot, bool native)
    {
        _presentedEntry = entry;
        _presentedSnapshot = snapshot;
        _presentedNatively = native;
        _recompositionCamera = native ? _nativePresenter?.CaptureCameraState() : null;
        _browserCameraAvailable = !native;
        if (native) ++_browserCameraRevision;
    }

    private static ModelScanResult Scan(string openedRoot, CancellationToken cancellationToken)
    {
        // Anchor on the installed game. Opening the disc root would otherwise sweep the installer
        // payload beside it, which is both slow and a source of duplicate containers.
        cancellationToken.ThrowIfCancellationRequested();
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var entries = new List<ListRow>();
        var animationFiles = new List<(string Path, bool IsGranny2)>();
        long animationPathCharacters = 0;
        var table = AseClassTable.Default;

        // Characters, not files: bennystop, bennywalk and bennytalk are one character with three
        // animations. Keep each sibling directory independent when several game folders are opened.
        var companions = AseDirectoryCatalog.Read(root, cancellationToken);
        foreach (var character in companions.Characters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var animations = new List<string> { character.BasePath };
            animations.AddRange(character.AnimationPaths);

            entries.Add(new ModelEntry
            {
                Path = character.BasePath,
                DisplayName = character.Name,
                Source = ModelSource.Ase,
                AnimationPaths = animations,
                EngineClass = table.ClassFor(character.BasePath),
                IsChild = false,
                // A model with a single file has nothing worth saying underneath its name.
                Summary = animations.Count > 1 ? $"{animations.Count} animations" : ""
            });
        }

        // Granny animation files often sit beside their models and share the same extension. Inspect
        // their structure rather than guessing from names such as *_model or *_idle. Granny 2 clips
        // are deliberately not attached here: choosing a separate clip remains an explicit action.
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(file);
            if (extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase))
            {
                GrannyModelInfo info;
                try
                {
                    info = GrannyModelLoader.Inspect(file, cancellationToken);
                }
                catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or
                                               IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                // Retain animation-only files too; inspected generation is not compatibility proof.
                animationPathCharacters += Path.GetRelativePath(root, file).Length;
                if (animationFiles.Count == AssetBrowserCatalog.MaximumFolderEntries ||
                    animationPathCharacters > AssetBrowserCatalog.MaximumFolderPathCharacters)
                {
                    throw new NotSupportedException("The animation catalog exceeds the source metadata budget.");
                }
                animationFiles.Add((file, info.IsGranny2));
                if (!info.HasModel)
                {
                    continue;
                }
                try
                {
                    var character = info.IsGranny2 ? null : GamClassTable.FindVerifiedIdleForModel(file,
                        cancellationToken: cancellationToken);
                    entries.Add(new ModelEntry
                    {
                        Path = file,
                        DisplayName = Path.GetFileNameWithoutExtension(file),
                        CharacterBinding = character,
                        EngineClass = character?.Class,
                        Source = info.IsGranny2 ? ModelSource.Granny2 : ModelSource.Granny1,
                        HasOwnAnimation = info.HasOwnAnimation,
                        IsChild = false,
                        Summary = GrannySummary(info)
                    });
                }
                catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or
                                               IOException or UnauthorizedAccessException)
                {
                    // One malformed or unreadable source does not hide the rest of the game.
                }

                continue;
            }

            if (extension.Equals(".glb", StringComparison.OrdinalIgnoreCase))
            {
                entries.Add(new ModelEntry
                {
                    Path = file,
                    DisplayName = Path.GetFileNameWithoutExtension(file),
                    Source = ModelSource.Glb,
                    IsChild = false,
                    Summary = "glTF binary"
                });
            }
        }

        // Containers stay collapsed. A level holds hundreds of shapes, and listing them flat buries
        // the characters under them.
        foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var source = File.OpenRead(file);
                var children = OmtFile.Read(source, cancellationToken).Entries
                    .Select((entry, ordinal) => (Entry: entry, Ordinal: ordinal))
                    .Where(item => item.Entry.Directory == OmtFile.ShapeType)
                    .OrderBy(item => item.Entry.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(item => new ModelEntry
                    {
                        Path = file,
                        DisplayName = item.Entry.Name,
                        Source = ModelSource.Shape,
                        ChunkId = item.Entry.Id,
                        OmtDirectoryOrdinal = item.Ordinal,
                        IsChild = true,
                        Summary = ""
                    }).ToArray();
                if (children.Length > 0)
                {
                    entries.Add(new ContainerEntry
                    {
                        Path = file,
                        DisplayName = Path.GetFileNameWithoutExtension(file),
                        ShapeCount = children.Length,
                        CachedChildren = children,
                        Summary = EnglishCount.Of(children.Length, "shape", "shapes")
                    });
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                // Not a readable container; skip it.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ModelScanResult(
            root,
            [.. entries.OrderBy(Rank).ThenBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase)],
            companions,
            new ModelAnimationCatalog(root, animationFiles, cancellationToken));

        static int Rank(ListRow entry) => entry is ModelEntry ? 0 : 1;
    }

    private static string GrannySummary(GrannyModelInfo info)
    {
        if (info.IsGranny2)
        {
            return "Granny 2";
        }

        return info.HasOwnAnimation ? "Granny 1 · own animation" : "Granny 1";
    }

    /// <summary>Returns directory metadata already captured by the source scan without reopening the container.</summary>
    /// <param name="container">The current container whose exact directory ordinals are retained.</param>
    /// <returns>The complete immutable child order, including shapes beneath collapsed containers.</returns>
    private static IReadOnlyList<ModelEntry> LoadChildren(ContainerEntry container) => container.CachedChildren;

    /// <summary>Uses the existing application-wide cache without opening storage during pane construction.</summary>
    /// <param name="cache">The shared per-application 512 MiB artwork owner.</param>
    public void ConfigureThumbnailCache(ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_workflowContext is { } context)
            ThumbnailCacheActions.Initialize(cache, context.Window.Localization, "Models.ThumbnailCache.Clear");
        _thumbnailCache = cache;
    }

    /// <summary>Forwards an unexpected shared cache-action failure without replacing the retained model preview.</summary>
    /// <param name="sender">The shared contextual cache control.</param>
    /// <param name="error">The original failure retained by the workflow diagnostic sink.</param>
    private void OnThumbnailCacheFailed(object? sender, Exception error)
    {
        if (!_disposed) Workflow.Window.ReportFailure(nameof(ModelsTab), error);
    }

    /// <summary>Creates one tile per original row without replacing its preview or container identity.</summary>
    /// <param name="row">The existing source or container row.</param><returns>The retained native gallery tile.</returns>
    private ModelThumbnailTile GetThumbnailTile(ListRow row)
    {
        if (_tiles.TryGetValue(row, out var tile)) return tile;
        var request = row is ModelEntry model
            ? new ModelPreviewRequest(model.Source, model.Path, model.DisplayName, model.ChunkId,
                OmtDirectoryOrdinal: model.OmtDirectoryOrdinal, IsCharacter: model.CharacterBinding is not null)
            : new ModelPreviewRequest(ModelSource.Shape, ((ContainerEntry)row).Path, row.DisplayName);
        tile = new ModelThumbnailTile(row, request, ThumbnailText);
        tile.RefreshMetadata(ThumbnailStrings);
        _tiles.Add(row, tile);
        BindModelCheck(tile);
        return tile;
    }

    /// <summary>Queues only currently realized thumbnail artwork; list mode does not create a renderer per row.</summary>
    /// <param name="sender">The shared gallery.</param><param name="tile">The exact realized adapter item.</param>
    private void ModelThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (!_disposed && tile is ModelThumbnailTile { CanRequestThumbnail: true } model) _thumbnailSession?.Request(model);
    }

    /// <summary>Regenerates artwork for the current display without replacing catalog, checks or preview.</summary>
    /// <param name="sender">The retained thumbnail gallery.</param>
    /// <param name="args">The changed display scale.</param>
    private void ModelThumbnailScaleChanged(object? sender, EventArgs args)
    {
        if (_disposed || _thumbnailRoot is not { } root || _thumbnailSourceCancellation.IsCancellationRequested)
        {
            return;
        }
        if (_thumbnailSession is not null && _thumbnailScale == ModelGallery.ThumbnailScale)
        {
            return;
        }
        BeginModelThumbnails(root, _thumbnailSourceCancellation);
    }

    /// <summary>Refreshes display-only text without replacing artwork, selection, source or playback.</summary>
    /// <param name="sender">The existing window language owner.</param><param name="args">The committed language change.</param>
    private void ModelThumbnailLanguageChanged(object? sender, EventArgs args)
    {
        var strings = ThumbnailStrings;
        foreach (var tile in _tiles.Values) tile.RefreshMetadata(strings);
        RefreshModelChecks();
    }

    /// <summary>Reports persistence failures through the owning workflow without changing its selected mode.</summary>
    /// <param name="sender">The shared view selector.</param><param name="failure">The storage failure.</param>
    private void ModelViewSettingsFailed(object? sender, Exception failure) =>
        Workflow.Window.ReportFailure(nameof(ModelsTab), failure);

    /// <summary>Retires the preceding renderer before starting thumbnail work for a newly published catalog.</summary>
    /// <param name="root">The installed game or direct source directory.</param>
    /// <param name="cancellationToken">The catalog's existing source lifetime.</param>
    private void BeginModelThumbnails(string root, CancellationToken cancellationToken)
    {
        _thumbnailRoot = root;
        _thumbnailSourceCancellation = cancellationToken;
        var serial = ++_thumbnailSerial;
        var retirement = RetireModelThumbnails();
        foreach (var tile in _tiles.Values)
        {
            tile.Reset();
        }
        ObserveDeferredPreview(TrackPreview(_ => StartModelThumbnailsAsync(root, serial, retirement, cancellationToken)), 0, cancellationToken);
    }

    /// <summary>Acquires source retention only after prior readers drain and the intended catalog is still current.</summary>
    /// <param name="root">The captured source directory.</param>
    /// <param name="serial">This pane's thumbnail request identity.</param><param name="retirement">Prior decoder/native drainage.</param>
    /// <param name="token">Source cancellation.</param>
    /// <returns>Completion after the bounded loader is ready or its source becomes obsolete.</returns>
    private async Task StartModelThumbnailsAsync(string root, long serial, Task retirement, CancellationToken token)
    {
        await retirement;
        if (_disposed || serial != _thumbnailSerial || token.IsCancellationRequested) return;
        if (_thumbnailCleanup.HasPending)
            throw new InvalidOperationException("Model thumbnail cleanup must finish before starting another session.");
        BrowserLease? lease = null;
        ModelThumbnailSource? producer = null;
        ThumbnailLoader<ModelPreviewRequest>? loader = null;
        Exception? preparationFailure = null;
        try
        {
            lease = _modelRoot is not null ? _folder?.AcquireCurrent() : null;
            if (_modelRoot is not null && (lease is null || lease.Snapshot.CancellationToken != token)) return;
            var scale = ModelGallery.ThumbnailScale;
#pragma warning disable CA2000 // The loader takes the producer; the finally block retires any unadopted producer through _thumbnailCleanup.
            producer = new ModelThumbnailSource(root, _thumbnailCache, lease?.Snapshot);
#pragma warning restore CA2000
            loader = new ThumbnailLoader<ModelPreviewRequest>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale,
                decoderOwner: producer, inputOwner: lease);
            var decode = producer.Produce;
            producer = null;
            lease = null;
            loader.BeginContentSession(decode, token);
            _thumbnailScale = scale;
            _thumbnailSession = loader;
            loader = null;
            if (ModelGallery.ViewMode == BrowserViewMode.Thumbnails)
                foreach (var tile in VisibleModelTiles)
                    if (tile.IsRealized && tile.CanRequestThumbnail) _thumbnailSession.Request(tile);
        }
        catch (Exception failure)
        {
            preparationFailure = failure;
            throw;
        }
        finally
        {
            // Loader construction transfers both owners only on success. Otherwise the producer
            // must retire before its source, including when construction or preparation also fails.
            IAsyncDisposable? unadopted = loader;
            if (unadopted is null && producer is not null)
                unadopted = lease is null ? producer : new MediaInputOwner(producer, lease);
            else unadopted ??= lease;
            if (unadopted is not null)
                await _thumbnailCleanup.RunOwnedAsync(() => preparationFailure is null
                    ? Task.CompletedTask : Task.FromException(preparationFailure), unadopted);
        }
    }

    /// <summary>Detaches obsolete work synchronously and retains every prior native/source retirement.</summary>
    /// <returns>Completion after all detached sessions have drained, including a previously observed failure.</returns>
    private Task RetireModelThumbnails()
    {
        var previous = Interlocked.Exchange(ref _thumbnailSession, null);
        if (previous is not null)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, completion.Task);
            _ = CompleteModelThumbnailRetirementAsync(previous, completion);
        }
        return _thumbnailRetirement;
    }

    /// <summary>Retires a detached loader after its completion marker is visible to reentrant source changes.</summary>
    /// <param name="loader">The original loader owning worker, native producer and source cleanup in that order.</param>
    /// <param name="completion">The marker retained by all callers of the current retirement generation.</param>
    /// <returns>Completion after the cleanup outcome has been recorded without losing the failed loader.</returns>
    private async Task CompleteModelThumbnailRetirementAsync(ThumbnailLoader<ModelPreviewRequest> loader,
        TaskCompletionSource completion)
    {
        try
        {
            await _thumbnailCleanup.RunOwnedAsync(static () => Task.CompletedTask, loader);
            completion.TrySetResult();
        }
        catch (OperationCanceledException failure) { completion.TrySetCanceled(failure.CancellationToken); }
        catch (Exception failure) { completion.TrySetException(failure); }
    }

    /// <summary>Retries only failed thumbnail cleanup and unblocks later generations after every retained owner succeeds.</summary>
    /// <returns>Completion after the captured retirement drains and failed dependencies receive one explicit retry.</returns>
    /// <remarks>Original callers retain their failed task. A newer or still-active retirement is never cleared.</remarks>
    private async Task RetryModelThumbnailRetirementAsync()
    {
        var previous = _thumbnailRetirement;
        await previous.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        await _thumbnailCleanup.RetryFailedAsync();
        if (!_thumbnailCleanup.HasPending && ReferenceEquals(previous, _thumbnailRetirement))
            _thumbnailRetirement = Task.CompletedTask;
    }

    /// <summary>Invalidates only the selected tile when its immutable source recipe changes.</summary>
    /// <param name="entry">The existing selected source row.</param><param name="request">Captured preparation options.</param>
    private void RefreshModelThumbnail(ModelEntry entry, ModelPreviewRequest request)
    {
        if (!_tiles.TryGetValue(entry, out var previous) || previous.Reference == request) return;
        var next = new ModelThumbnailTile(entry, request, ThumbnailText);
        previous.ClearExportCheck();
        next.RefreshMetadata(ThumbnailStrings);
        _tiles[entry] = next;
        BindModelCheck(next);
        ModelGallery.PublishPreservingView(ApplyFilter);
    }

    /// <summary>Changes source visibility without changing the selected model's preview or export preparation.</summary>
    /// <param name="sender">The shared search field.</param><param name="e">The query change.</param>
    private void Filter_TextChanged(object? sender, EventArgs e)
    {
        if (_constructed)
        {
            ApplyFilter();
        }
    }

    /// <summary>Refreshes shared hierarchy visibility while retaining preview focus and prepared export input.</summary>
    /// <remarks>Search examines retained directory metadata; filtering and expansion never reopen source files.</remarks>
    private void ApplyFilter()
    {
        if (!_constructed || _disposed) return;
        _updatingModelProjection = true;
        try
        {
            _modelFilter.ReplaceItems(_all.Select(GetThumbnailTile));
            _modelFilter.SetFilter(SearchToolbar.Query, ModelKindVisible);
            ModelList.SelectedItem = _selectedRow is not null &&
                VisibleModelTiles.Contains(GetThumbnailTile(_selectedRow)) ? GetThumbnailTile(_selectedRow) : null;
        }
        finally { _updatingModelProjection = false; }
        RefreshModelChecks();
    }

    /// <summary>Supplies cached shape adapters without opening or expanding any source during filtering.</summary>
    /// <param name="tile">The original container or model adapter.</param>
    /// <returns>Stable child tile identities in the container's existing order, or an empty leaf.</returns>
    private ModelThumbnailTile[] KnownModelChildren(ModelThumbnailTile tile) =>
        tile.Row is ContainerEntry { CachedChildren: { } children }
            ? children.Select(GetThumbnailTile).ToArray() : Array.Empty<ModelThumbnailTile>();

    /// <summary>Supplies existing model metadata to Shared's ordinal, literal browser search.</summary>
    /// <param name="tile">The existing row whose source and preview identity remain unchanged.</param>
    /// <returns>Names, format summary, source path and applicable native identifiers.</returns>
    private static IEnumerable<string?> ModelSearchFields(ModelThumbnailTile tile)
    {
        var row = tile.Row;
        yield return row.DisplayName;
        yield return row.Summary;
        if (row is ModelEntry model)
        {
            yield return model.Path;
            yield return model.EngineClass;
            yield return model.CharacterBinding?.Code;
            if (model.ChunkId >= 0) yield return model.ChunkId.ToString(CultureInfo.InvariantCulture);
        }
        else if (row is ContainerEntry container) yield return container.Path;
    }

    /// <summary>Toggles the retained container state and reapplies the current shared search projection.</summary>
    /// <param name="container">The visible source heading selected by the existing list/gallery action.</param>
    private void ToggleContainer(ContainerEntry container)
    {
        if (!VisibleModelTiles.Contains(GetThumbnailTile(container))) return;
        if (!container.IsExpanded) LoadChildren(container);
        container.IsExpanded = !container.IsExpanded;
        ApplyFilter();
    }

    /// <summary>Refreshes the selected model and keeps any failure attached to the admitted request.</summary>
    /// <param name="sender">The selection or preview option control.</param><param name="e">The native control event.</param>
    private async void ModelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingModelProjection || _modelFilter.IsUpdating || _disposed) return;
        var selected = (ModelList.SelectedItem as ModelThumbnailTile)?.Row;
        if (_selectingModelSource) { SetSelectedRowReference(selected); return; }
        if (selected is not ContainerEntry) SetSelectedRowReference(selected);
        IWindowWorkflowServices? status = null;
        try
        {
            status = CaptureSelectionStatus();
            if (selected is ContainerEntry container)
            {
                // Expansion changes visibility; the current preview and its preparation remain owned.
                ToggleContainer(container);
                return;
            }

            PopulateAnimations();
            var preview = ShowSelectedAsync();
            status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _modelSourceCancellation);
            await preview;
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Refreshes the selected model and keeps any failure attached to the admitted request.</summary>
    /// <param name="sender">The selection or preview option control.</param><param name="e">The native control event.</param>
    private async void Animation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (!_updatingAnimations && !_selectingModelSource && !_disposed)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _modelSourceCancellation);
                await preview;
            }
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Refreshes the selected model and keeps any failure attached to the admitted request.</summary>
    /// <param name="sender">The selection or preview option control.</param><param name="e">The native control event.</param>
    private async void Collision_Changed(object sender, RoutedEventArgs e)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (_constructed && SelectedRow is ModelEntry)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _modelSourceCancellation);
                await preview;
            }
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (DetailsPane is null || ExportPane is null || SourceChecksPane is null)
        {
            return;
        }

        var details = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = ReferenceEquals(sender.SelectedItem, ExportPanelItem) ? Visibility.Visible : Visibility.Collapsed;
        SourceChecksPane.Visibility = ReferenceEquals(sender.SelectedItem, SourceChecksPanelItem) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Fills the animation selector without inferring a Granny clip from nearby files.</summary>
    /// <param name="selectExplicit">Whether the retained explicit clip option is selected.</param>
    /// <remarks>Language changes update retained option captions without refilling or selecting an animation.</remarks>
    private void PopulateAnimations(bool selectExplicit = false)
    {
        var entry = SelectedRow as ModelEntry;
        ResetAnimationBrowser();

        _updatingAnimations = true;
        try
        {
            AnimationCombo.Items.Clear();
            if (entry?.Source == ModelSource.Ase)
            {
                foreach (var animation in entry.AnimationPaths)
                {
                    var name = Path.GetFileNameWithoutExtension(animation);
                    var label = name.Length > entry.DisplayName.Length &&
                                name.StartsWith(entry.DisplayName, StringComparison.OrdinalIgnoreCase)
                        ? name[entry.DisplayName.Length..]
                        : name;
                    AnimationCombo.Items.Add(label);
                }
            }
            else if (entry?.Source is ModelSource.Granny1 or ModelSource.Granny2)
            {
                if (IsInitialActorCandidate(entry, _modelRoot))
                {
                    AddAnimationOption("Models.Animation.SourceDefault");
                }
                AddAnimationOption("Models.Animation.BindPose");
                if (entry.HasOwnAnimation)
                {
                    AddAnimationOption("Models.Animation.Own");
                }
                if (entry.ExplicitAnimationPath is { } animationPath)
                {
                    AddAnimationOption("Models.Animation.Clip", Path.GetFileNameWithoutExtension(animationPath));
                }
            }

            if (AnimationCombo.Items.Count > 0)
            {
                AnimationCombo.SelectedIndex = selectExplicit && AnimationCombo.Items.Count > 1
                    ? AnimationCombo.Items.Count - 1 : 0;
            }
        }
        finally
        {
            _updatingAnimations = false;
        }

        var showAse = entry?.Source == ModelSource.Ase && entry.AnimationPaths.Count > 1;
        var showGranny = entry?.Source is ModelSource.Granny1 or ModelSource.Granny2;
        AnimationSection.Visibility = showAse || showGranny
            ? Visibility.Visible
            : Visibility.Collapsed;
        ExplicitAnimationButtons.Visibility = showGranny
            ? Visibility.Visible
            : Visibility.Collapsed;
        ClearAnimationButton.Visibility = showGranny && entry?.ExplicitAnimationPath is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
        BrowseAnimationButton.Visibility = showGranny && _animationCatalog is not null
            ? Visibility.Visible : Visibility.Collapsed;
        UiText.Bind(AnimationNote, TextBlock.TextProperty, "Models.Animation.ChooseNote");
        AnimationNote.Visibility = showGranny ? Visibility.Visible : Visibility.Collapsed;
        PopulateOutfits();
    }

    /// <summary>Recognizes only the existing BFBB actor path before its retained-source evidence is verified.</summary>
    /// <param name="entry">The selected source row.</param>
    /// <param name="root">The retained source root, or null for an independent file.</param>
    /// <returns>Whether the existing qualified initial-appearance operation applies.</returns>
    private static bool IsInitialActorCandidate(ModelEntry entry, string? root) =>
        entry.Source == ModelSource.Granny2 && root is not null &&
        Gr2ModelIdleBinding.IsInitialAppearanceCandidate(Path.GetRelativePath(root, entry.Path));

    /// <summary>Offers source-default appearance and explicit retained Granny 2 outfit overrides.</summary>
    /// <remarks>Selections are scoped to the current source and base row. Language updates use retained native bindings.</remarks>
    private void PopulateOutfits()
    {
        _updatingOutfits = true;
        try
        {
            OutfitCombo.Items.Clear();
            var label = new TextBlock();
            var none = new ComboBoxItem { Content = label };
            var localization = Workflow.Window.Localization;
            localization.Bind(label, TextBlock.TextProperty, "Models.Outfit.None");
            localization.Bind(none, AutomationProperties.NameProperty, "Models.Outfit.None");
            AutomationProperties.SetAutomationId(none, "Models.Outfit.None");
            OutfitCombo.Items.Add(none);
            OutfitCombo.SelectedItem = none;
            var entry = SelectedRow as ModelEntry;
            var available = entry?.Source == ModelSource.Granny2 && _modelRoot is not null;
            OutfitSection.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (!available) { return; }
            _outfitSelections.TryGetValue(entry!, out var selected);
            UiText.Bind(OutfitNote, TextBlock.TextProperty, selected is null ? "Models.Outfit.Note" : "Models.Outfit.CaptureNote");
            foreach (var candidate in _all.OfType<ModelEntry>())
            {
                if (candidate.Source != ModelSource.Granny2 || ReferenceEquals(candidate, entry)) { continue; }
                var caption = Path.GetRelativePath(_modelRoot!, candidate.Path);
                var item = new ComboBoxItem { Content = caption, Tag = candidate };
                AutomationProperties.SetName(item, caption);
                AutomationProperties.SetAutomationId(item,
                    "Models.Outfit.Option." + OutfitCombo.Items.Count.ToString(CultureInfo.InvariantCulture));
                OutfitCombo.Items.Add(item);
                if (ReferenceEquals(candidate, selected)) { OutfitCombo.SelectedItem = item; }
            }
        }
        finally { _updatingOutfits = false; }
    }

    /// <summary>Reflects the admitted outfit without replacing items owned by an in-progress native selection.</summary>
    /// <param name="entry">The selected model whose committed appearance still owns the picker.</param>
    private void RestoreOutfitSelection(ModelEntry entry)
    {
        _updatingOutfits = true;
        try
        {
            _outfitSelections.TryGetValue(entry, out var selected);
            OutfitCombo.SelectedItem = OutfitCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => ReferenceEquals(item.Tag, selected));
            UiText.Bind(OutfitNote, TextBlock.TextProperty, selected is null ? "Models.Outfit.Note" : "Models.Outfit.CaptureNote");
        }
        finally { _updatingOutfits = false; }
    }

    /// <summary>Prepares an outfit or source-default restoration before replacing the currently admitted appearance.</summary>
    /// <param name="sender">The native outfit selector.</param><param name="e">The keyboard or pointer selection change.</param>
    private async void Outfit_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingOutfits || _selectingModelSource || _disposed || SelectedRow is not ModelEntry { Source: ModelSource.Granny2 } entry)
        {
            return;
        }
        IWindowWorkflowServices? status = null;
        try
        {
            var outfit = (OutfitCombo.SelectedItem as ComboBoxItem)?.Tag as ModelEntry;
            // Keep the native selector's current items alive while its selection event is still in progress.
            // The selector continues to describe the live scene while the candidate is read or rejected.
            RestoreOutfitSelection(entry);
            var authority = _catalogStatusRequest;
            var sourceCancellation = _modelSourceCancellation;
            var revision = Volatile.Read(ref _activePreviewRevision);
            var choiceRevision = Interlocked.Increment(ref _previewRevision);
            status = WindowWorkflowContext.CaptureStatus(CaptureSelectionStatus(),
                () => IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation));
            if (!IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation) ||
                _modelRoot is not { } root || Workflow.Workspace.Session.Current is not { } snapshot ||
                _folder?.IsCurrent(snapshot) != true || snapshot.CancellationToken != sourceCancellation ||
                (outfit is not null && (outfit.Source != ModelSource.Granny2 || ReferenceEquals(outfit, entry) ||
                    !_all.Any(row => ReferenceEquals(row, outfit)))))
            {
                return;
            }
            ResetAnimationBrowser();
            var animationOption = (AnimationCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            bool? ownAnimation = animationOption == "Models.Animation.SourceDefault" ? null : animationOption == "Models.Animation.Own";
            var animationPath = animationOption == "Models.Animation.Clip" ? entry.ExplicitAnimationPath : null;
            var options = CaptureModelReaderOptions(root, ownAnimation, animationPath, outfit);
            var initialAppearance = IsInitialActorCandidate(entry, root);
            var retainedAppearance = initialAppearance || outfit is not null;
            var request = new ModelPreviewRequest(entry.Source, entry.Path, entry.DisplayName, entry.ChunkId,
                IncludeCollision: CollisionCheckBox.IsChecked == true, AnimateOwnAnimation: ownAnimation == true,
                AnimationPath: animationPath, OmtDirectoryOrdinal: entry.OmtDirectoryOrdinal,
                BfbbOutfitSource: options.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitSourceOption),
                BfbbOutfitOccurrence: options.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption),
                ExplicitBindPose: animationOption == "Models.Animation.BindPose");
            var cachedCatalog = ReferenceEquals(_outfitCatalog?.Source, snapshot.Source) ? _outfitCatalog : null;
            ModelAnimationPreparation? accepted = null;
            AssetBrowserCatalog? acceptedCatalog = null;
            await _scanJob.RunOnContextAsync(async token =>
            {
                var lifetime = retainedAppearance ? new ModelReadLifetime() : null;
                var catalog = cachedCatalog;
                ModelAnimationPreparation? prepared = null;
#pragma warning disable CA2000 // RunOwnedAsync retains the original source lease through candidate preparation and failed reader cleanup.
                var owner = new ModelExportInputOwner(snapshot.AcquireLease());
#pragma warning restore CA2000
                await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
                {
                    try
                    {
                        ArchiveModelPreviewRequest? retainedRequest = null;
                        if (retainedAppearance)
                        {
                            if (snapshot.Source is not FolderAssetSource folder)
                            {
                                throw new InvalidOperationException("An outfit choice requires its original folder source.");
                            }
                            catalog ??= await AssetBrowserCatalog.CreateFolderAsync(folder, token);
                            var input = ModelWorkflow.CreateFileInput(folder, root, entry.Path);
                            retainedRequest = new ArchiveModelPreviewRequest(catalog, input.Source.Reference,
                                readerOptions: options, readLifetime: lifetime);
                        }
                        prepared = await ModelAnimationPreparation.CreateOutfitAsync(request, root, retainedRequest,
                            initialAppearance, null, token);
                        if (!prepared.Model.HasContent || prepared.Model.Triangles == 0)
                        {
                            throw new InvalidDataException(string.Format(CultureInfo.CurrentCulture,
                                Workflow.Window.Localization.Language.Catalog.GetString("Viewer.NoDrawableGeometry"), entry.DisplayName));
                        }
                    }
                    finally
                    {
                        if (lifetime is not null)
                        {
                            var resources = new List<IAsyncDisposable>(2);
                            if (lifetime.UnretiredInput is { } input)
                            {
                                resources.Add(input);
                            }
                            if (lifetime.UnretiredCache is { } cache)
                            {
                                resources.Add(cache);
                            }
                            owner.CaptureReturnedResources(resources);
                        }
                    }
                }, owner);
                token.ThrowIfCancellationRequested();
                return (Preparation: prepared!, Catalog: catalog);
            }, current =>
            {
                if (IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation))
                {
                    accepted = current.Preparation;
                    acceptedCatalog = current.Catalog;
                }
            }, sourceCancellation);
            if (accepted is null || !IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation))
            {
                return;
            }
            if (outfit is not null)
            {
                _outfitSelections[entry] = outfit;
            }
            else
            {
                _outfitSelections.Remove(entry);
            }
            RestoreOutfitSelection(entry);
            var preview = ShowSelectedAsync(preserveCamera: true, preparedAnimation: accepted, animationCatalog: acceptedCatalog);
            status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _modelSourceCancellation);
            await preview;
        }
        catch (Exception failure)
        {
            Report(failure, status);
        }
    }

    /// <summary>Captures the current explicit outfit as a path within the already retained folder, alongside independent animation choices.</summary>
    /// <param name="physicalRoot">The original source root, never an artist-machine or new source authority.</param>
    /// <param name="ownAnimation">Null for source default, false for bind pose, or true for the explicit own clip.</param>
    /// <param name="animationPath">The existing explicitly selected same-source clip, or null.</param>
    /// <param name="outfit">An existing source row explicitly selected in the contextual control, or null.</param>
    /// <returns>A copied immutable option bag shared by preview and selected source operations.</returns>
    private static IReadOnlyDictionary<string, string> CaptureModelReaderOptions(string physicalRoot,
        bool? ownAnimation, string? animationPath, ModelEntry? outfit)
    {
        var animation = GrannyConversionSelection.CapturePhysicalSelection(physicalRoot, ownAnimation, animationPath);
        if (outfit is null) { return animation; }
        var relative = AssetPath.Normalize(Path.GetRelativePath(Path.GetFullPath(physicalRoot), Path.GetFullPath(outfit.Path)));
        if (relative.Length == 0) { throw new ArgumentException("The outfit must identify one file in the retained source.", nameof(outfit)); }
        var options = new Dictionary<string, string>(animation, StringComparer.Ordinal)
        {
            [GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./" + relative
        };
        // Folder sources have one exact path occurrence; the reader rejects any ambiguous companion projection.
        return new ReadOnlyDictionary<string, string>(options);
    }

    /// <summary>Adds one localized native option while preserving the selector's index-based animation identity.</summary>
    /// <param name="resourceKey">The domain caption key rendered by the owning window.</param>
    /// <param name="arguments">Raw display arguments, including an explicit clip's filename.</param>
    /// <remarks>Both visual text and the accessible name bind before the option is attached or first opened.</remarks>
    private void AddAnimationOption(string resourceKey, params object?[] arguments)
    {
        var label = new TextBlock();
        var item = new ComboBoxItem { Content = label, Tag = resourceKey };
        var localization = Workflow.Window.Localization;
        localization.Bind(label, TextBlock.TextProperty, resourceKey, arguments);
        localization.Bind(item, AutomationProperties.NameProperty, resourceKey, arguments);
        AutomationProperties.SetAutomationId(item,
            "Models.Animation.Option." + AnimationCombo.Items.Count.ToString(CultureInfo.InvariantCulture));
        AnimationCombo.Items.Add(item);
    }

    /// <summary>Inspects an explicitly chosen clip off-thread without replacing the current clip until validation succeeds.</summary>
    /// <param name="sender">The explicit animation picker command.</param><param name="e">The native activation event.</param>
    /// <remarks>The native picker remains outside scan retirement because this window API has no cancellation overload.
    /// Returned paths use the existing catalog job; source, row, option and catalog replacement reject obsolete results.</remarks>
    private async void ChooseExternalAnimation_Click(object sender, RoutedEventArgs e)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (SelectedRow is not ModelEntry { Source: ModelSource.Granny1 or ModelSource.Granny2 } entry)
            {
                return;
            }

            var catalog = _catalogStatusRequest;
            var sourceCancellation = _modelSourceCancellation;
            var revision = Volatile.Read(ref _activePreviewRevision);
            // Issue a new choice identity without changing the active preview or canceling a catalog scan.
            var pickerRevision = Interlocked.Increment(ref _previewRevision);
            status = WindowWorkflowContext.CaptureStatus(CaptureSelectionStatus(),
                () => IsCurrentAnimationSelection(entry, catalog, revision, pickerRevision, sourceCancellation));
            if (!IsCurrentAnimationSelection(entry, catalog, revision, pickerRevision, sourceCancellation)) return;
            var filePath = await Workflow.Window.PickFileAsync(entry.Source == ModelSource.Granny1
                ? GrnAnimationFileExtensions : Gr2AnimationFileExtensions);
            if (filePath is null || !IsCurrentAnimationSelection(entry, catalog, revision, pickerRevision, sourceCancellation)) return;

            await AcceptAnimationChoiceAsync(entry, filePath, catalog, revision, pickerRevision,
                status, sourceCancellation);
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Rejects animation metadata after a newer catalog, selection, option or source becomes authoritative.</summary>
    /// <param name="entry">The exact model selected when its native picker opened.</param>
    /// <param name="catalog">The catalog authority captured before yielding to the picker or worker.</param>
    /// <param name="revision">The preview revision, including changes away from and back to the same model.</param>
    /// <param name="pickerRevision">The command revision that invalidates earlier still-open native pickers.</param>
    /// <param name="sourceCancellation">The original folder lifetime, or the independent direct-file default.</param>
    /// <returns>Whether the original selection still owns animation publication and failure reporting.</returns>
    private bool IsCurrentAnimationSelection(ModelEntry entry, object? catalog, long revision, long pickerRevision,
        CancellationToken sourceCancellation) => !_disposed && !Workflow.IsClosing &&
        _catalogAdmissionRequest is null &&
        Volatile.Read(ref _previewRevision) == pickerRevision && ReferenceEquals(SelectedRow, entry) &&
        ReferenceEquals(_catalogStatusRequest, catalog) &&
        Volatile.Read(ref _activePreviewRevision) == revision && _modelSourceCancellation == sourceCancellation &&
        !sourceCancellation.IsCancellationRequested;

    /// <summary>Refreshes the selected model and keeps any failure attached to the admitted request.</summary>
    /// <param name="sender">The selection or preview option control.</param><param name="e">The native control event.</param>
    private async void ClearAnimation_Click(object sender, RoutedEventArgs e)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (SelectedRow is not ModelEntry { Source: ModelSource.Granny1 or ModelSource.Granny2 } entry)
            {
                return;
            }

            entry.ExplicitAnimationPath = null;
            PopulateAnimations();
            var preview = ShowSelectedAsync(preserveCamera: true);
            status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _modelSourceCancellation);
            await preview;
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Tracks actual conversion tasks so native window shutdown can drain their source leases.</summary>
    /// <param name="propagateFailure">Only the initial developer-route fixture rethrows load failures to ordered startup cleanup.</param>
    /// <param name="preserveCamera">Retains the view only when an option recomposes the same model and source generation.</param>
    /// <param name="preparedAnimation">An already prepared and retired animation/outfit choice, or null for ordinary preparation.</param>
    /// <param name="animationCatalog">Its borrowed current-source metadata, if the retained actor route used one.</param>
    /// <returns>The complete presentation operation, including Shared-owned input cleanup.</returns>
    private Task ShowSelectedAsync(bool propagateFailure = false, bool preserveCamera = false,
        ModelAnimationPreparation? preparedAnimation = null, AssetBrowserCatalog? animationCatalog = null)
    {
        return TrackPreview(completion => ShowSelectedCoreAsync(propagateFailure, preserveCamera, completion,
            preparedAnimation, animationCatalog));
    }

    /// <summary>Publishes lifetime ownership before invoking preview callbacks that may synchronously raise further events.</summary>
    /// <param name="start">Starts the work; its completion task is supplied only for dependent follow-up drainage.</param>
    /// <returns>The full operation, including its retained source-lease cleanup.</returns>
    private Task TrackPreview(Func<Task, Task> start)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPreviews.Add(completion.Task);
        _ = CompletePreviewAsync(start, completion);
        return completion.Task;
    }

    /// <summary>Transfers the original terminal state after the tracked work and all of its source ownership finish.</summary>
    /// <param name="start">The work factory, invoked only after tracking is published.</param>
    /// <param name="completion">The published task used by shutdown and dependent preview work.</param>
    /// <returns>Completion of task-state transfer and pending-set removal.</returns>
    private async Task CompletePreviewAsync(Func<Task, Task> start, TaskCompletionSource completion)
    {
        try { await start(completion.Task); completion.TrySetResult(); }
        catch (OperationCanceledException exception) { completion.TrySetCanceled(exception.CancellationToken); }
        catch (Exception exception) { completion.TrySetException(exception); }
        finally { _pendingPreviews.Remove(completion.Task); }
    }

    /// <summary>Observes an event-started task without an async-void exception or unowned rendering operation.</summary>
    /// <param name="task">Already tracked complete preview operation.</param><param name="revision">Captured selection diagnostic authority.</param>
    /// <param name="cancellationToken">Captured source or retained selection cancellation.</param>
    /// <param name="status">Previously admitted authority, or a synchronous capture of the supplied preview owner.</param>
    private void ObserveDeferredPreview(Task task, long revision, CancellationToken cancellationToken, IWindowWorkflowServices? status = null)
    {
        status ??= CapturePreviewStatus(revision, cancellationToken);
        _ = TrackPreview(_ => ReportDeferredPreviewAsync(task, revision, status, cancellationToken));
    }

    /// <summary>Reports deferred failures after their owned tasks drain; source cancellation remains an ordinary outcome.</summary>
    /// <param name="task">Already tracked operation.</param><param name="revision">Original selection diagnostic authority.</param>
    /// <param name="cancellationToken">Captured source or retained selection cancellation.</param>
    /// <returns>Completion of diagnostic observation; reporting failures are retained for shutdown.</returns>
    /// <param name="status">Authority captured when the deferred work was admitted.</param>
    private async Task ReportDeferredPreviewAsync(Task task, long revision, IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        try { await task; }
        catch (OperationCanceledException)
        {
            // Source or selection cancellation is an ordinary deferred-preview outcome.
        }
        catch (Exception exception)
        {
            WritePreviewDiagnostic(exception);
            if (!_disposed && revision != 0 && !cancellationToken.IsCancellationRequested &&
                Volatile.Read(ref _activePreviewRevision) == revision)
            {
                try { Report(exception, status); }
                catch (Exception diagnosticFailure)
                {
                    _previewDiagnosticFailures.Add(new AggregateException("Models error reporting failed.", exception, diagnosticFailure));
                }
            }
        }
    }

    /// <summary>Contains console failures so diagnostics cannot interrupt fallback or become an unobserved task fault.</summary>
    /// <param name="exception">The original operation failure, retained with a diagnostic failure when necessary.</param>
    private void WritePreviewDiagnostic(Exception exception)
    {
        try { Console.WriteLine($"[AweMultitool] Models preview: {exception}"); }
        catch (Exception diagnosticFailure)
        {
            _previewDiagnosticFailures.Add(new AggregateException("Models console reporting failed.", exception, diagnosticFailure));
        }
    }

    /// <summary>Reports one exact presenter failure through the current selection's captured authority without changing renderers.</summary>
    /// <param name="document">Original prepared model.</param><param name="snapshot">Original retained source.</param>
    /// <param name="request">Exact shared native request.</param><param name="failure">Observed presentation failure.</param>
    private void OnNativePresentationFailed(LegacyModelDocument document, BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (_disposed || _nativeFailureReporter is not { } report) return;
        var revision = Volatile.Read(ref _activePreviewRevision);
        ObserveDeferredPreview(TrackPreview(_ => report(document, snapshot, request, failure)), revision,
            snapshot?.CancellationToken ?? CancellationToken.None);
    }

    /// <summary>Prepares one current selection for native admission, deactivating the hidden browser and retaining its exact Explore snapshot through fallback.</summary>
    /// <param name="propagateFailure">Whether invalid or unreadable fixture data must fail developer-route startup after resetting preview output.</param>
    /// <param name="preserveCamera">Whether this request recomposes an already presented model's animation or collision options.</param>
    /// <param name="completion">The original tracked outcome awaited by late native failure reporting.</param>
    /// <param name="preparedAnimation">Complete source-independent animation/outfit output, avoiding another decode after admission.</param>
    /// <param name="animationCatalog">Current-source metadata already used by that candidate, or null.</param>
    /// <returns>Preparation and current-request publication, including Shared-owned input cleanup and retained failed cleanup.</returns>
    private async Task ShowSelectedCoreAsync(bool propagateFailure, bool preserveCamera, Task completion,
        ModelAnimationPreparation? preparedAnimation, AssetBrowserCatalog? animationCatalog)
    {
        if (_disposed) return;
        RetireSourceChecks();
        if (SelectedRow is not ModelEntry entry)
        {
            CancelPreview();
            ClearModelDetails();
            await ClearPreviewAndExportAsync();
            return;
        }

        var modelRoot = _modelRoot;
        var sourceSnapshot = modelRoot is not null ? Workflow.Workspace.Session.Current : null;
        if (modelRoot is not null && (sourceSnapshot is null || _folder?.IsCurrent(sourceSnapshot) != true ||
            sourceSnapshot.CancellationToken != _modelSourceCancellation)) return;
        var sourceLifetime = sourceSnapshot?.CancellationToken ?? CancellationToken.None;
        var detailsTarget = GetModelDetailsTarget(entry, sourceSnapshot);
        preserveCamera &= ReferenceEquals(_presentedEntry, entry) &&
            ReferenceEquals(_presentedSnapshot, sourceSnapshot) &&
            (sourceSnapshot is null || (!sourceSnapshot.CancellationToken.IsCancellationRequested &&
                                       _folder?.IsCurrent(sourceSnapshot) == true));
        // Capture before cancellation retires native input. A second option change during preparation
        // falls back to this same-model capture instead of framing an intermediate or canceled scene.
        var retainedCamera = preserveCamera && _presentedNatively
            ? _nativePresenter?.CaptureCameraState() ?? _recompositionCamera : null;
        _recompositionCamera = retainedCamera;
        var browserCameraRevision = preserveCamera && !_presentedNatively && _browserCameraAvailable
            ? _browserCameraRevision : -1;
        var textures = _textures;
        var grannyTextures = _grannyTextures;
        var includeCollision = CollisionCheckBox.IsChecked == true;

        var path = SelectedModelPath(entry);
        var companions = entry.Source == ModelSource.Ase ? _companions?.FindCompanions(path) : null;

        var animationOption = (AnimationCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var animateOwnAnimation = entry.Source is ModelSource.Granny1 or ModelSource.Granny2 &&
                                  animationOption == "Models.Animation.Own";
        var animationPath = entry.Source is ModelSource.Granny1 or ModelSource.Granny2 &&
                            animationOption == "Models.Animation.Clip"
            ? entry.ExplicitAnimationPath
            : null;

        var outfit = entry.Source == ModelSource.Granny2 && modelRoot is not null &&
                     _outfitSelections.TryGetValue(entry, out var chosenOutfit) ? chosenOutfit : null;
        var initialActorCandidate = IsInitialActorCandidate(entry, modelRoot);
        var explicitBindPose = animationOption == "Models.Animation.BindPose";
        bool? ownAnimationSelection = animationOption == "Models.Animation.SourceDefault" ? null : animateOwnAnimation;
        var retainedAppearance = outfit is not null || initialActorCandidate;
        var readerOptions = !retainedAppearance ? null : CaptureModelReaderOptions(modelRoot!, ownAnimationSelection, animationPath, outfit);
        var readLifetime = retainedAppearance && preparedAnimation is null ? new ModelReadLifetime() : null;
        var cachedOutfitCatalog = ReferenceEquals(_outfitCatalog?.Source, sourceSnapshot?.Source) ? _outfitCatalog : null;
        AssetBrowserCatalog? preparedOutfitCatalog = animationCatalog;
        IReadOnlyDictionary<string, string>? preparedReaderOptions = preparedAnimation?.ReaderOptions;

        var presentationRequest = new ModelPreviewRequest(entry.Source, path, entry.DisplayName,
            entry.ChunkId, includeCollision, animateOwnAnimation, animationPath, OmtDirectoryOrdinal: entry.OmtDirectoryOrdinal,
            IsCharacter: entry.CharacterBinding is not null,
            BfbbOutfitSource: readerOptions?.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitSourceOption),
            BfbbOutfitOccurrence: readerOptions?.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption),
            ExplicitBindPose: explicitBindPose);

        var stem = entry.Source switch
        {
            ModelSource.Ase => Path.GetFileNameWithoutExtension(path),
            ModelSource.Shape when entry.OmtDirectoryOrdinal is { } shapeOrdinal =>
                $"{Path.GetFileNameWithoutExtension(path)}.shape-{shapeOrdinal.ToString(CultureInfo.InvariantCulture)}",
            _ => entry.DisplayName
        };
        var textureSourcePath = entry.Source == ModelSource.Ase ? path : entry.Path;
        var textureRelativeSource = GrannyExportLayout.RelativeSourcePath(
            textureSourcePath, modelRoot);
        if (entry.Source == ModelSource.Shape)
        {
            var parent = Path.GetDirectoryName(textureRelativeSource);
            var fileName =
                $"{Path.GetFileNameWithoutExtension(textureRelativeSource)}-shape-" +
                (entry.OmtDirectoryOrdinal is { } textureOrdinal
                    ? $"ordinal-{textureOrdinal.ToString(CultureInfo.InvariantCulture)}"
                    : entry.ChunkId.ToString(CultureInfo.InvariantCulture)) +
                Path.GetExtension(textureRelativeSource);
            textureRelativeSource = string.IsNullOrEmpty(parent)
                ? fileName
                : Path.Combine(parent, fileName);
        }

        // ASE animation choices are separate source files, unlike Granny 2 where the selected
        // clip is an explicit option applied to the model. Point P/capture at what was actually
        // converted so the copied command reproduces the preview.
        var captureSource = entry.Source == ModelSource.Ase ? path : entry.Path;
        string? captureOptions;
        if (entry.Source == ModelSource.Shape)
        {
            captureOptions = entry.OmtDirectoryOrdinal is { } captureOrdinal
                ? $"--shape-ordinal {captureOrdinal.ToString(CultureInfo.InvariantCulture)}"
                : $"--shape-id {entry.ChunkId.ToString(CultureInfo.InvariantCulture)}";
            if (includeCollision)
            {
                captureOptions += " --collision";
            }
        }
        else if (animationPath is not null)
        {
            captureOptions = $"--animation {PowerShellCommandText.QuoteLiteral(animationPath)}";
        }
        else if (animateOwnAnimation)
        {
            captureOptions = "--animate";
        }
        else
        {
            // Automatic native capture otherwise selects the source initial idle; preserve the visible Bind pose choice.
            captureOptions = initialActorCandidate && explicitBindPose ? "--bind-pose" : null;
        }

        if (outfit is not null)
            captureOptions = NativeCaptureCommand.AppendOutfitOptions(captureOptions, modelRoot!, readerOptions!);
        var nativeCapture = new NativeCaptureCommand(captureSource, captureOptions);

        var revision = Interlocked.Increment(ref _previewRevision);
        Interlocked.Exchange(ref _activePreviewRevision, revision);
        // Revoke old exports before obtaining the unique input transferred directly into Shared.
        InvalidatePreviewAndExport();
        Task clearTask = Task.CompletedTask;
        ExceptionDispatchInfo? explicitFailure = null;
        OperationCanceledException? clearCancellation = null;
        CancellationToken admittedToken = default;
        var preparationStarted = false;
        Task preparation = Task.CompletedTask;
        if (IsCurrentPreviewRequest(entry, revision, sourceSnapshot, sourceLifetime))
        {
            try
            {
                if (_sourceOwnedPreviewStarted || retainedAppearance)
                {
                    _sourceOwnedPreviewStarted = true;
                    await _previewJobs.CancelAndDrainAsync();
                    if (_previewJobs.HasRetainedInputs)
                        throw new IOException("The previous model reader must finish retirement before another appearance can be prepared.");
                }
                if (IsCurrentPreviewRequest(entry, revision, sourceSnapshot, sourceLifetime))
                {
#pragma warning disable CA2000 // The retained preview job consumes this fresh owner even on rejected admission and retains failed cleanup for retry.
                    var previewOwner = sourceSnapshot is null ? new ModelExportInputOwner()
                        : new ModelExportInputOwner(sourceSnapshot.AcquireLease());
#pragma warning restore CA2000
                    preparation = _previewJobs.RunOwnedRetainedOnContextAsync(async token =>
                    {
                        try
                        {
                            if (!IsCurrentPreviewRequest(entry, revision, sourceSnapshot, token)) return;
                            preparationStarted = true;
                            admittedToken = token;
                            var status = CapturePreviewStatus(revision, token);
                            clearTask = ClearPreviewPresentationAsync(preserveCamera);
                            try { await clearTask; }
                            catch (OperationCanceledException failure)
                            {
                                clearCancellation = failure;
                                throw;
                            }
                            if (token.IsCancellationRequested || Volatile.Read(ref _activePreviewRevision) != revision ||
                                !ReferenceEquals(SelectedRow, entry)) return;
                            DetailsPane.UseSharedCatalog = false;
                            DetailsPane.SetDocument(new StructuredDocument(detailsTarget.Domain, entry.PresentationLabel,
                                target: detailsTarget), preserveView: true, sourceCancellation: sourceLifetime);
                            ModelViewer.SetLoading(true);
                            ModelViewer.SetInfoResource("Viewer.ConvertingModel", entry.DisplayName);
                            RefreshModelThumbnail(entry, presentationRequest);
                            if (token.IsCancellationRequested || Volatile.Read(ref _activePreviewRevision) != revision) return;
                            _lastStem = stem;
                            _lastTextureRelativeSource = textureRelativeSource;
                            try
                            {
                                var result = preparedAnimation?.Model ?? (!retainedAppearance
                                    ? await Task.Run(() => Prepare(entry, path, includeCollision, textures,
                                        grannyTextures, companions, animateOwnAnimation, animationPath, cancellationToken: token), token)
                                    : await Task.Run(async () =>
                                    {
                                        if (sourceSnapshot?.Source is not FolderAssetSource folderSource)
                                            throw new InvalidOperationException("An explicit outfit requires the retained folder source.");
                                        var catalog = cachedOutfitCatalog ??
                                            await AssetBrowserCatalog.CreateFolderAsync(folderSource, token).ConfigureAwait(false);
                                        preparedOutfitCatalog = catalog;
                                        var selectedInput = ModelWorkflow.CreateFileInput(folderSource, modelRoot!, path);
                                        var sourceRequest = new ArchiveModelPreviewRequest(catalog, selectedInput.Source.Reference,
                                            readerOptions: readerOptions, readLifetime: readLifetime);
                                        if (initialActorCandidate)
                                        {
                                            var appearance = await AweOperations.PrepareArchiveModelThumbnailAsync(sourceRequest, token).ConfigureAwait(false);
                                            preparedReaderOptions = GrannyConversionSelection.CapturePreparedAppearance(readerOptions!, appearance);
                                            return appearance.Model;
                                        }
                                        return await AweOperations.PrepareArchiveModelPreviewAsync(sourceRequest, token).ConfigureAwait(false);
                                    }, token));

                                if (token.IsCancellationRequested || Volatile.Read(ref _activePreviewRevision) != revision ||
                                    !ReferenceEquals(SelectedRow, entry) ||
                                    (sourceSnapshot is not null && (_folder?.IsCurrent(sourceSnapshot) != true ||
                                        sourceSnapshot.CancellationToken != _modelSourceCancellation))) return;

                                if (preparedOutfitCatalog is not null && ReferenceEquals(preparedOutfitCatalog.Source, sourceSnapshot?.Source))
                                {
                                    _outfitCatalog = preparedOutfitCatalog;
                                }
                                ModelViewer.SetLoading(false);
                                if (token.IsCancellationRequested || Volatile.Read(ref _activePreviewRevision) != revision) return;
                                _lastPreparation = result;
                                _lastDetailsRequest = presentationRequest;
                                _lastPreparedReaderOptions = preparedReaderOptions;
                                _lastDocument = result.Document;
                                SetExportEnabled(result.HasContent);
                                if (!IsCurrentPreparation(result, entry, revision, sourceSnapshot, token)) return;
                                UpdateDetails(entry, path, result, sourceSnapshot);
                                if (!IsCurrentPreparation(result, entry, revision, sourceSnapshot, token)) return;

                                ModelViewer.CaptureSource = !retainedAppearance ? captureSource : null;
                                ModelViewer.CaptureOptions = !retainedAppearance ? captureOptions : null;
                                if (_nativePresenter is null && (result.SharedScene is not null || result.Document is not null))
                                    throw new InvalidDataException("The native model renderer is unavailable.");
                                if (result.SharedScene is { } importedScene && _nativePresenter is not null)
                                {
                                    _nativeFailureReporter = (failedDocument, failedSource, request, failure) =>
                                        ReportNativeFailureAsync(result, entry, revision, sourceSnapshot,
                                            failedDocument, failedSource, request, failure, status, completion, token);
                                    NativeModelHost.Visibility = Visibility.Visible;
                                    ModelViewer.Visibility = Visibility.Collapsed;
                                    await ModelViewer.SetPresentationActiveAsync(false);
                                    if (!IsCurrentPreparation(result, entry, revision, sourceSnapshot, token)) return;
                                    var adopted = await _nativePresenter.TryShowAsync(importedScene, sourceSnapshot,
                                        preserveCamera: retainedCamera is not null, eyeHeight: null, retainedCamera,
                                        nativeCapture, mapCoordinates: null,
                                        result.AnimationTimeline, token);
                                    token.ThrowIfCancellationRequested();
                                    if (!IsCurrentPreparation(result, entry, revision, sourceSnapshot, token)) return;
                                    if (adopted)
                                    {
                                        RememberPresentedCamera(entry, sourceSnapshot, native: true);
                                        await ModelViewer.ClearAsync();
                                        if (!IsCurrentPreparation(result, entry, revision, sourceSnapshot, token)) return;
                                        _nativePresenter.SetPresentationActive(_presentationActive && Visibility == Visibility.Visible);
                                        status.SetStatusResource("NativeModels.Loaded", entry.DisplayName);
                                        return;
                                    }
                                    // A real native resource failure is not a capability fallback and must remain visible.
                                    if (_nativePresenter.ImportedUnsupportedReason is not { } unsupported)
                                        throw new InvalidDataException("The native renderer could not prepare the shared model. See diagnostics for the native failure.");
                                    if (entry.Source == ModelSource.Granny2 && animateOwnAnimation)
                                        throw new NotSupportedException(string.Format(CultureInfo.CurrentCulture,
                                            Workflow.Window.Localization.Language.Catalog.GetString("NativeModels.OwnGranny2Unsupported"), unsupported));
                                    _parityTrace?.Record("native-fallback", new { reason = unsupported, source = result.SourceGlbSha256.IsEmpty ? "shared-model-admission" : "glb-admission" });
                                    await ShowPreparedBrowserAsync(result, entry, path, revision, sourceSnapshot, propagateFailure, status, token, browserCameraRevision);
                                    return;
                                }
                                if (_nativePresenter is not null && result.Document is { } nativeDocument)
                                {
                                    var snapshot = sourceSnapshot;
                                    _nativeFailureReporter = (failedDocument, failedSource, request, failure) =>
                                        ReportNativeFailureAsync(result, entry, revision, snapshot,
                                            failedDocument, failedSource, request, failure, status, completion, token);
                                    NativeModelHost.Visibility = Visibility.Visible;
                                    ModelViewer.Visibility = Visibility.Collapsed;
                                    await ModelViewer.SetPresentationActiveAsync(false);
                                    if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
                                    var adopted = await _nativePresenter.TryShowAsync(nativeDocument, snapshot,
                                        preserveCamera: retainedCamera is not null, eyeHeight: null, retainedCamera,
                                        nativeCapture, token);
                                    token.ThrowIfCancellationRequested();
                                    if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
                                    if (adopted)
                                    {
                                        RememberPresentedCamera(entry, sourceSnapshot, native: true);
                                        await ModelViewer.ClearAsync();
                                        if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
                                        _nativePresenter.SetPresentationActive(_presentationActive && Visibility == Visibility.Visible);
                                        status.SetStatusResource("NativeModels.Loaded", entry.DisplayName);
                                        return;
                                    }
                                    if (_nativePresenter.ImportedUnsupportedReason is not { } unsupported)
                                        throw new InvalidDataException("The native renderer could not prepare the model. See diagnostics for the native failure.");
                                    _parityTrace?.Record("native-fallback", new { reason = unsupported, source = "legacy-model-admission" });
                                }
                                _nativeFailureReporter = null;
                                await ShowPreparedBrowserAsync(result, entry, path, revision, sourceSnapshot, propagateFailure, status, token, browserCameraRevision);
                            }
                            catch (OperationCanceledException exception)
                            {
                                // Actual source/selection cancellation remains an ordinary interactive outcome.
                                // An unrelated cancellation cannot silently count as a loaded initial fixture.
                                if (propagateFailure && !token.IsCancellationRequested &&
                                    Volatile.Read(ref _activePreviewRevision) == revision)
                                    throw new InvalidOperationException("The initial native fixture load canceled without source or selection cancellation.", exception);
                                if (propagateFailure) throw;
                            }
                            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or
                                                           IOException or UnauthorizedAccessException)
                            {
                                if (token.IsCancellationRequested ||
                                    Volatile.Read(ref _activePreviewRevision) != revision)
                                {
                                    if (propagateFailure) throw;
                                    return;
                                }

                                ModelViewer.SetLoading(false);
                                ResetPresentedCamera();
                                _nativeFailureReporter = null;
                                _resumeBrowserPreview = null;
                                NativeModelHost.Visibility = Visibility.Collapsed;
                                ModelViewer.Visibility = Visibility.Visible;
                                ModelViewer.SetError($"{entry.DisplayName}: {ex.Message}");
                                ModelViewer.SetInfo("");
                                // A native renderer failure does not invalidate an already imported GLB's original export bytes.
                                _lastPreparation = entry.Source == ModelSource.Glb ? _lastPreparation : null;
                                _lastDocument = null;
                                ModelViewer.CaptureSource = null;
                                ModelViewer.CaptureOptions = null;
                                SetExportEnabled(_lastPreparation?.HasContent == true);
                                await Task.WhenAll(ModelViewer.ClearAsync(), _nativePresenter?.ClearAsync() ?? Task.CompletedTask);
                                if (propagateFailure) throw;
                            }
                        }
                        catch (Exception failure) when (propagateFailure)
                        {
                            // Explicit startup retains its original outcome when Shared suppresses an obsolete action.
                            explicitFailure = ExceptionDispatchInfo.Capture(failure);
                            throw;
                        }
                        finally
                        {
                            if (readLifetime is not null)
                            {
                                var resources = new List<IAsyncDisposable>(2);
                                if (readLifetime.UnretiredInput is { } input) resources.Add(input);
                                if (readLifetime.UnretiredCache is { } cache) resources.Add(cache);
                                previewOwner.CaptureReturnedResources(resources);
                            }
                        }
                    }, inputOwner: previewOwner, sourceLifetime: sourceLifetime);
                }
            }
            catch (Exception failure)
            {
                // Argument evaluation can fail before any lease exists; valid fresh inputs transfer even on closed admission.
                preparation = Task.FromException(failure);
            }
        }
        // The callback may be queued: join it before observing the clear task that it published.
        await preparation.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        Task[] completed = [preparation, clearTask];
        await Task.WhenAll(completed).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        var failures = new List<Exception>();
        var observed = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        foreach (var task in completed)
        {
            if (task.Exception is { } failed)
            {
                failures.AddRange(failed.InnerExceptions.Where(observed.Add));
                observed.UnionWith(failed.Flatten().InnerExceptions);
            }
            else if (ReferenceEquals(task, clearTask) && task.IsCanceled && clearCancellation is not null)
            {
                if (observed.Add(clearCancellation)) failures.Add(clearCancellation);
            }
            else if (task.IsCanceled)
            {
                try { await task; }
                catch (OperationCanceledException failure)
                {
                    if (observed.Add(failure)) failures.Add(failure);
                }
            }
        }
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException("Model preparation and preview retirement failed.", failures);
        if (!propagateFailure) return;
        explicitFailure?.Throw();
        sourceSnapshot?.CancellationToken.ThrowIfCancellationRequested();
        admittedToken.ThrowIfCancellationRequested();
        if (!preparationStarted || Volatile.Read(ref _activePreviewRevision) != revision ||
            !ReferenceEquals(SelectedRow, entry))
            throw new OperationCanceledException("The requested model preview was superseded.", new CancellationToken(true));
    }

    /// <summary>Reports a current imported GLB's native failure without reopening it in a different renderer.</summary>
    /// <param name="scene">The exact imported scene reported by the shared owner.</param>
    /// <param name="snapshot">Its original optional browser source.</param>
    /// <param name="request">The adopted native request identity.</param>
    /// <param name="failure">The actual native render failure.</param>
    private void OnSharedNativePresentationFailed(Slfx77.Multitool.Core.Models.ModelDocument scene,
        BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (_disposed || _nativeFailureReporter is not { } report) return;
        var revision = Volatile.Read(ref _activePreviewRevision);
        ObserveDeferredPreview(TrackPreview(_ => report(scene, snapshot, request, failure)), revision,
            snapshot?.CancellationToken ?? CancellationToken.None);
    }

    /// <summary>Checks request authority before queued work can clear a viewport or publish selection state.</summary>
    /// <param name="entry">The exact selected row captured before admission.</param>
    /// <param name="revision">The published selection request revision.</param>
    /// <param name="snapshot">The original folder snapshot, or null for an independent standalone model.</param>
    /// <param name="token">The captured source lifetime before admission, or retained selection lifetime afterward.</param>
    /// <returns>Whether the row and its original catalog still own this request.</returns>
    private bool IsCurrentPreviewRequest(ModelEntry entry, long revision, BrowserSnapshot? snapshot, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && revision != 0 &&
        Volatile.Read(ref _activePreviewRevision) == revision && ReferenceEquals(SelectedRow, entry) &&
        (snapshot is null ? _modelRoot is null :
            _folder?.IsCurrent(snapshot) == true && snapshot.CancellationToken == _modelSourceCancellation);

    /// <summary>Checks source, selected row, preparation and cancellation identity before any deferred publication.</summary>
    /// <param name="result">Captured prepared model.</param><param name="entry">Captured selected row.</param>
    /// <param name="revision">Exact selection request revision.</param>
    /// <param name="snapshot">Exact source snapshot, or null for direct standalone inputs.</param>
    /// <param name="token">The Shared retained selection token.</param>
    /// <returns>Whether this preparation still belongs to the current live selection.</returns>
    private bool IsCurrentPreparation(ModelPreviewPreparation result, ModelEntry entry, long revision,
        BrowserSnapshot? snapshot, CancellationToken token) =>
        IsCurrentPreviewRequest(entry, revision, snapshot, token) && ReferenceEquals(_lastPreparation, result);

    /// <summary>Reports an exact current native failure after adoption without retiring its owner or starting another backend.</summary>
    /// <param name="result">Already prepared model, reused without parsing.</param><param name="entry">Original selected row.</param>
    /// <param name="revision">Original selection request revision.</param>
    /// <param name="token">Original retained selection/source token.</param><param name="snapshot">Original source snapshot.</param>
    /// <param name="failedDocument">Document reported by the native presenter.</param><param name="failedSource">Reported source.</param>
    /// <param name="request">Reported exact native request.</param><param name="failure">Observed native failure.</param>
    /// <param name="status">The original preview status authority retained through this native request.</param>
    /// <param name="initialCompletion">The original tracked admission and source-lease cleanup.</param>
    /// <returns>Completion after reporting and independent source-lease retirement.</returns>
    private async Task ReportNativeFailureAsync(ModelPreviewPreparation result, ModelEntry entry,
        long revision, BrowserSnapshot? snapshot,
        object failedDocument, BrowserSnapshot? failedSource, long request, Exception failure,
        IWindowWorkflowServices status, Task initialCompletion, CancellationToken token)
    {
        if (!IsCurrentPreparation(result, entry, revision, snapshot, token) ||
            !(ReferenceEquals(result.Document, failedDocument) || ReferenceEquals(result.SharedScene, failedDocument)) ||
            !ReferenceEquals(snapshot, failedSource)) return;
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            try { await initialCompletion; }
            catch (Exception) { return; } // Initial admission already owns its failure report.
            var currentNative = failedDocument switch
            {
                LegacyModelDocument legacy => _nativePresenter?.IsCurrent(legacy, snapshot, request) == true,
                Slfx77.Multitool.Core.Models.ModelDocument shared => _nativePresenter?.IsCurrent(shared, snapshot, request) == true,
                _ => false
            };
            if (_nativeFailureReporter is null || !currentNative ||
                !IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
            _nativeFailureReporter = null;
            WritePreviewDiagnostic(failure);
            status.ReportFailure(nameof(ModelsTab), failure);
        }, snapshot?.AcquireLease());
    }

    /// <summary>Reacquires the exact still-current source when an inactive pane later resumes its prepared fallback.</summary>
    /// <param name="result">Retained prepared output.</param><param name="entry">Original row.</param><param name="path">Original source/clip path.</param>
    /// <param name="revision">Original selection request revision.</param><param name="token">The Shared retained selection token.</param>
    /// <param name="snapshot">Captured source, or null for an explicitly opened standalone model.</param>
    /// <param name="propagateFailure">Whether missing geometry is a developer-route failure.</param>
    /// <returns>The resumed presentation and its source-lease cleanup.</returns>
    /// <param name="status">The original preview status authority retained through native fallback and inactive deferral.</param>
    /// <param name="browserCameraRevision">The still-present browser camera generation, or -1 to frame a fresh view.</param>
    private async Task ResumePreparedBrowserAsync(ModelPreviewPreparation result, ModelEntry entry, string path,
        long revision, BrowserSnapshot? snapshot, bool propagateFailure, IWindowWorkflowServices status,
        long browserCameraRevision, CancellationToken token)
    {
        if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            await ShowPreparedBrowserAsync(result, entry, path, revision, snapshot, propagateFailure, status, token, browserCameraRevision);
        }, snapshot?.AcquireLease());
    }

    /// <summary>Restores browser presentation without restarting animation and publishes fallback only while its source and active pane remain current.</summary>
    /// <param name="result">Prepared document or direct GLB.</param><param name="entry">Exact selected row.</param>
    /// <param name="path">Captured source/clip path.</param><param name="revision">Original selection request revision.</param>
    /// <param name="token">The Shared retained selection token.</param><param name="snapshot">Caller-leased original source, when present.</param>
    /// <param name="propagateFailure">Whether missing geometry should fail explicit parity startup.</param>
    /// <returns>Completed loading or inactive deferral; the caller retains its lease throughout.</returns>
    /// <param name="status">The original preview status authority retained through native fallback and inactive deferral.</param>
    /// <param name="browserCameraRevision">The same-model browser camera generation; -1 frames a new model or native-to-browser fallback.</param>
    private async Task ShowPreparedBrowserAsync(ModelPreviewPreparation result, ModelEntry entry, string path,
        long revision, BrowserSnapshot? snapshot, bool propagateFailure, IWindowWorkflowServices status,
        CancellationToken token, long browserCameraRevision = -1)
    {
        if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
        Func<Task> resume = () => ResumePreparedBrowserAsync(result, entry, path, revision, snapshot, propagateFailure, status, browserCameraRevision, token);
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        var (glb, triangles) = await Task.Run(() => result.GetGlb(token), token);
        token.ThrowIfCancellationRequested();
        if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        NativeModelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        SetExportEnabled(glb is not null);
        UpdateDetails(entry, path, result, snapshot);
        if (glb is null)
        {
            var reason = string.Format(CultureInfo.CurrentCulture,
                Workflow.Window.Localization.Language.Catalog.GetString("Viewer.NoDrawableGeometry"), entry.DisplayName);
            ModelViewer.CaptureSource = null;
            ModelViewer.CaptureOptions = null;
            ModelViewer.SetErrorResource("Viewer.NoDrawableGeometry", entry.DisplayName);
            ModelViewer.SetInfo("");
            ResetPresentedCamera();
            await ModelViewer.ClearAsync(reason, entry.DisplayName);
            if (propagateFailure) throw new InvalidDataException(reason);
            return;
        }
        if (result.Document is { } document)
        {
            if (result.Frames > 1)
                ModelViewer.SetInfoResource("Viewer.AnimatedModelInfo", triangles, document.Textures.Count, result.Frames, glb.Length / 1024);
            else
                ModelViewer.SetInfoResource("Viewer.ModelInfo", triangles, document.Textures.Count, glb.Length / 1024);
        }
        else ModelViewer.SetInfoResource("Viewer.GlbInfo", glb.Length / 1024);
        _parityTrace?.Record("browser-fallback", new { source = entry.Source.ToString(), path });
        await ModelViewer.InitializeAsync();
        token.ThrowIfCancellationRequested();
        if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        await ModelViewer.SetPresentationActiveAsync(_presentationActive);
        token.ThrowIfCancellationRequested();
        if (!IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        var serial = ++_browserFallbackSerial;
        _browserFallbackLoading = true;
        _resumeBrowserPreview = resume;
        var preserveCamera = browserCameraRevision == _browserCameraRevision && _browserCameraAvailable &&
            !_presentedNatively && ReferenceEquals(_presentedEntry, entry) && ReferenceEquals(_presentedSnapshot, snapshot);
        try { await ModelViewer.LoadGlbAsync(glb, isLevel: false, preserveCamera, status: status); }
        finally { if (serial == _browserFallbackSerial) _browserFallbackLoading = false; }
        if (serial != _browserFallbackSerial || !IsCurrentPreparation(result, entry, revision, snapshot, token)) return;
        if (!_presentationActive) return;
        _resumeBrowserPreview = null;
        RememberPresentedCamera(entry, snapshot, native: false);
        status.SetStatusResource("Status.ModelsTabxaml.5", entry.DisplayName);
    }

    /// <summary>
    ///     Describes what was loaded, including the ways the shipped data falls short — an authoring
    ///     file nothing references, or a source for which no texture could be resolved.
    /// </summary>
    /// <param name="entry">Selected model identity.</param><param name="path">Selected model or ASE clip path.</param>
    /// <param name="result">Prepared data and available triangle metadata, independent of GLB availability.</param>
    /// <param name="snapshot">The exact captured source generation; null for an admitted standalone model.</param>
    private void UpdateDetails(ModelEntry entry, string path, ModelPreviewPreparation result, BrowserSnapshot? snapshot)
    {
        var request = _lastDetailsRequest ?? new ModelPreviewRequest(entry.Source, path, entry.DisplayName, entry.ChunkId, OmtDirectoryOrdinal: entry.OmtDirectoryOrdinal);
        var unsupported = result.NativeUnsupportedReason ??
            (ReferenceEquals(_lastPreparation, result) ? _nativePresenter?.ImportedUnsupportedReason : null);
        var target = GetModelDetailsTarget(entry, snapshot);
        DetailsPane.UseSharedCatalog = false;
        DetailsPane.SetDocument(ModelDetailsPresentation.Create(target.Domain, request, result,
            entry.EngineClass, entry.CharacterBinding, unsupported, target), preserveView: true,
            sourceCancellation: snapshot?.CancellationToken ?? CancellationToken.None);
    }

    /// <summary>Opens the picked original node record in the existing inspector without changing camera, playback or asset selection.</summary>
    /// <param name="document">The Shared presentation of the exact source-node occurrence.</param>
    /// <param name="cancellationToken">The current preview lifetime; replacement clears these details.</param>
    private void OpenInspectedSource(StructuredDocument document, CancellationToken cancellationToken)
    {
        if (_disposed || Workflow.IsClosing) return;
        cancellationToken.ThrowIfCancellationRequested();
        DetailsPane.UseSharedCatalog = true;
        DetailsPane.SetDocument(document, sourceCancellation: cancellationToken);
        PanelSelector.SelectedItem = DetailsPanelItem;
        Workspace.PreviewPanel.SetCollapsed(false);
    }

    /// <summary>Retains one detail-only occurrence across recipe changes within the same source generation.</summary>
    /// <param name="entry">The retained row from the current catalog or independent file opening.</param>
    /// <param name="snapshot">The exact admitted source snapshot, or null for a standalone row.</param>
    /// <returns>A borrowed presentation marker with no source lease or navigation callback.</returns>
    private InspectionTarget GetModelDetailsTarget(ModelEntry entry, BrowserSnapshot? snapshot)
    {
        object sourceIdentity = snapshot is null ? entry : snapshot.Source;
        var generation = snapshot?.Generation ?? 0;
        if (_modelDetailsTarget is { } current && ReferenceEquals(current.Domain.SourceIdentity, sourceIdentity) &&
            current.Domain.SourceGeneration == generation && ReferenceEquals(current.Domain.CatalogIdentity, entry))
        {
            return current;
        }
        var domain = new InspectionDomain(sourceIdentity, generation, entry,
            typeof(ModelDetailsPresentation), typeof(ModelEntry), 1);
        return _modelDetailsTarget = new InspectionTarget(domain, 0);
    }

    /// <summary>Enables prepared exports independently of the original source conversion controls.</summary>
    /// <param name="enabled">Whether the current prepared preview supports the existing export path.</param>
    private void SetExportEnabled(bool enabled)
    {
        _preparedExportAvailable = enabled;
        RefreshExportAvailability();
    }

    /// <summary>Combines current preview/source readiness with complete-action admission without changing focus or checks.</summary>
    private void RefreshExportAvailability()
    {
        if (!_constructed || _disposed) return;
        var idle = !_exportActions.IsBusy && _workflowContext is { IsClosing: false };
        ExportGlbButton.IsEnabled = idle && _preparedExportAvailable;
        ExportTexturesButton.IsEnabled = idle && _preparedExportAvailable && (_lastDocument is { Textures.Count: > 0 } ||
            _lastPreparation?.SharedScene is { Images.Count: > 0 });
        ExportAllButton.IsEnabled = idle && _all.OfType<ModelEntry>().Any();
        ExportCheckedButton.IsEnabled = idle && HasCurrentModelChecks && _modelChecks!.SelectedCount > 0;
        var hasChecked = HasCurrentModelChecks && _modelChecks!.SelectedCount > 0;
        ConvertCheckedSourceButton.IsEnabled = idle && hasChecked;
        SourceConversionSection.Visibility = hasChecked || SupportsSourceConversion(SelectedRow as ModelEntry)
            ? Visibility.Visible : Visibility.Collapsed;
        ConvertSourceButton.IsEnabled = idle && SupportsSourceConversion(SelectedRow as ModelEntry);
        DumpSourceButton.IsEnabled = idle && SupportsSourceConversion(SelectedRow as ModelEntry);
        PackageSourceButton.IsEnabled = idle && SupportsSourceConversion(SelectedRow as ModelEntry);
        RefreshSourceCheckControls();
    }

    /// <summary>Admits direct source conversion only when the selected reader has an exact model identity.</summary>
    private static bool SupportsSourceConversion(ModelEntry? entry) => entry is
    { Source: ModelSource.Ase or ModelSource.Granny1 or ModelSource.Granny2 } or
    { Source: ModelSource.Shape, OmtDirectoryOrdinal: not null };

    /// <summary>Captures the selected original model or ASE animation file without depending on preview preparation.</summary>
    /// <param name="entry">The current catalog occurrence, retained independently from checked export selection.</param>
    /// <returns>The physical source path represented by the current animation selector.</returns>
    private string SelectedModelPath(ModelEntry entry) => entry.AnimationPaths.Count > 1 &&
        AnimationCombo.SelectedIndex >= 0 && AnimationCombo.SelectedIndex < entry.AnimationPaths.Count
        ? entry.AnimationPaths[AnimationCombo.SelectedIndex] : entry.Path;

    /// <summary>Runs the existing parser, companion and animation preparation without requiring a GLB writer.</summary>
    /// <param name="entry">Captured selected model identity and options.</param><param name="path">Selected model or ASE clip path.</param>
    /// <param name="includeCollision">Whether the OMT shape includes collision geometry.</param>
    /// <param name="textures">Source-bound game texture resolver used during preparation.</param>
    /// <param name="grannyTextures">Source-bound Granny texture resolver used during preparation.</param>
    /// <param name="companions">Captured ASE companion index.</param><param name="animateOwnAnimation">Selected Granny own-animation choice.</param>
    /// <param name="animationPath">Explicit selected Granny 2 clip, when present.</param>
    /// <param name="prepareNativeGlb">Whether direct GLB bytes need native import; raw batch export leaves this false.</param>
    /// <param name="cancellationToken">Source and selected-row cancellation observed during shared GLB import.</param>
    /// <returns>Completed in-memory model data or validated direct GLB bytes, with the original writer deferred.</returns>
    private static ModelPreviewPreparation Prepare(
        ModelEntry entry, string path, bool includeCollision,
        GameTextureLibrary? textures,
        GrannyTextureLibrary? grannyTextures,
        AseCompanionIndex? companions,
        bool animateOwnAnimation,
        string? animationPath, bool prepareNativeGlb = true, CancellationToken cancellationToken = default)
        => ModelPreviewBuilder.Prepare(new ModelPreviewRequest(entry.Source, path, entry.DisplayName,
            entry.ChunkId, includeCollision, animateOwnAnimation, animationPath, prepareNativeGlb, entry.OmtDirectoryOrdinal),
            textures, grannyTextures, companions, cancellationToken);

    /// <summary>Registers an independent export before its picker or writer starts, retaining it through window shutdown.</summary>
    /// <param name="export">Captures the selected content synchronously before its first await.</param>
    /// <remarks>Source or preview replacement does not cancel an accepted export. The mounted window drains its complete task.</remarks>
    private void BeginExport(Func<IWindowWorkflowServices, Task> export)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        ++_exportRequestRevision;
        var status = Workflow.CaptureStatus(() => !_disposed);
        _ = _exportActions.RunAsync(async () =>
        {
            await RetryFailedModelInputOwnerAsync();
            if (_disposed || Workflow.IsClosing) return;
            // Capture the source, options and lease before refreshing native controls can reenter.
            var execution = export(status);
            Exception? presentationFailure = null;
            try { RefreshExportAvailability(); }
            catch (Exception error) { presentationFailure = error; }
            try { await execution; }
            catch (Exception error) when (presentationFailure is not null)
            {
                throw new AggregateException(presentationFailure, error);
            }
            if (presentationFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(presentationFailure).Throw();
        });
    }

    /// <summary>Reports live admission or destination failures while Shared retains failures observed during retirement.</summary>
    /// <param name="error">The original action or native presentation failure.</param>
    private void ReportExportCommandFailure(Exception error) =>
        Report(error, _workflowContext is { IsClosing: false } context ? context.CaptureStatus(() => !_disposed) : null);

    /// <summary>Starts a retained GLB export of the current prepared selection.</summary>
    /// <param name="sender">Export button.</param><param name="e">Click event.</param>
    private void ExportGlb_Click(object sender, RoutedEventArgs e) => BeginExport(ExportGlbAsync);

    /// <summary>Captures the original selected model and common writer choices before the destination picker.</summary>
    private void ConvertSource_Click(object sender, RoutedEventArgs e) => BeginExport(status => ExportSourceAsync(status, SourceExportKind.Conversion));

    /// <summary>Saves source JSON through the retained source job, independently of preview or writer admission.</summary>
    /// <param name="sender">The source JSON action.</param><param name="e">The native click event.</param>
    private void DumpSource_Click(object sender, RoutedEventArgs e) => BeginExport(status => ExportSourceAsync(status, SourceExportKind.Json));

    /// <summary>Packages the focused source through Shared without depending on preview export or installed Blender.</summary>
    /// <param name="sender">The source package action.</param><param name="e">The native activation event.</param>
    private void PackageSource_Click(object sender, RoutedEventArgs e) => BeginExport(status => ExportSourceAsync(status, SourceExportKind.BlenderPackage));

    /// <summary>Runs direct conversion, JSON serialization or Blender package preparation under one captured source lifetime.</summary>
    /// <param name="status">The independent export authority captured before the picker.</param>
    /// <param name="kind">The explicit source action, independent of prepared previews and checked batch selection.</param>
    /// <returns>Completion after source reads, writing and returned cleanup handles have retired.</returns>
    private async Task ExportSourceAsync(IWindowWorkflowServices status, SourceExportKind kind)
    {
        var revision = _exportRequestRevision;
        var dump = kind == SourceExportKind.Json;
        ModelExportInputOwner? inputOwner = null;
        try
        {
            if (SelectedRow is not ModelEntry selected || !SupportsSourceConversion(selected)) return;
            SourceConversionReport.Text = string.Empty;
            var selectedPath = SelectedModelPath(selected);
            var shapeOrdinal = selected.OmtDirectoryOrdinal;
            var animationChoice = (AnimationCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            bool? ownAnimation = animationChoice == "Models.Animation.SourceDefault" ? null :
                selected.Source is ModelSource.Granny1 or ModelSource.Granny2 && animationChoice == "Models.Animation.Own";
            var animationPath = selected.Source is ModelSource.Granny1 or ModelSource.Granny2 &&
                                animationChoice == "Models.Animation.Clip" ? selected.ExplicitAnimationPath : null;
            var outfit = selected.Source == ModelSource.Granny2 && _outfitSelections.TryGetValue(selected, out var chosenOutfit)
                ? chosenOutfit : null;
            var options = dump ? null : SourceConversionOptions.CaptureOptions();
            if (kind == SourceExportKind.BlenderPackage)
                options = new ModelConvertOptions("blend", options!.Scale, options.Overwrite, options.Layers);
            var includeNative = SourceDumpNative.IsChecked == true;
            var overwriteJson = SourceDumpOverwrite.IsChecked == true;
            double? units = dump && double.IsNaN(SourceMetersPerUnit.Value) ? null : SourceMetersPerUnit.Value;
            if ((!dump && units is null) || units is { } declared && (!double.IsFinite(declared) || declared <= 0))
            {
                status.SetStatusResource(dump ? "Models.SourceDump.InvalidUnits" : "Models.SourceConversion.InvalidUnits");
                SourceMetersPerUnit.Focus(FocusState.Programmatic);
                return;
            }
            var root = Workflow.Workspace.Folder;
            var lease = _modelRoot is not null ? _folder?.AcquireCurrent() : null;
#pragma warning disable CA2000 // The export path takes this owner; the finally block retires any untransferred owner, retaining failed cleanup for retry.
            if (lease is not null) inputOwner = new ModelExportInputOwner(lease);
#pragma warning restore CA2000
            if (_modelRoot is not null && (lease is null || root is null ||
                lease.Snapshot.CancellationToken != _modelSourceCancellation)) return;
#pragma warning disable CA2000 // The input owner takes the folder; export takes the owner, or the finally block retires it and retains failed cleanup.
            var independent = lease is null ? new FolderAssetSource(Path.GetDirectoryName(selectedPath)!) : null;
            if (independent is not null) inputOwner = new ModelExportInputOwner(independent);
#pragma warning restore CA2000
            var source = lease?.Snapshot.Source ?? independent!;
            var physicalRoot = lease is null ? Path.GetDirectoryName(selectedPath)! : root!;
            var input = ModelWorkflow.CreateFileInput(source, physicalRoot, selectedPath);
            IReadOnlyDictionary<string, string>? readerOptions = null;
            if (selected.Source is ModelSource.Granny1 or ModelSource.Granny2)
            {
                try { readerOptions = CaptureModelReaderOptions(physicalRoot, ownAnimation, animationPath, outfit); }
                catch (ArgumentException)
                {
                    status.SetStatusResource("Models.SourceConversion.AnimationOutsideSource", animationPath, physicalRoot);
                    return;
                }
            }
            // Conversion follows the qualified visible appearance. Raw source dumps retain only explicit source choices.
            if (!dump && IsInitialActorCandidate(selected, _modelRoot))
            {
                if (_lastPreparation?.HasContent != true || _lastDetailsRequest?.Path != selectedPath ||
                    _lastPreparedReaderOptions is not { } preparedOptions)
                {
                    throw new InvalidOperationException("Prepare the selected source appearance before converting it.");
                }
                readerOptions = preparedOptions;
            }
            var folder = await PickFolderAsync();
            if (folder is null) return;
            if (kind == SourceExportKind.BlenderPackage)
            {
                var packageName = shapeOrdinal is { } shape
                    ? string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(selectedPath)}.shape-{shape}.blender.zip")
                    : Path.GetFileName(selectedPath) + ".blender.zip";
                var packagePath = ArchiveExtractionPath.Resolve(folder, packageName);
                var packageRequest = ModelWorkflow.CreatePackageRequest(input, packagePath, options!, units,
                    shapeOrdinal, readerOptions, CancellationToken.None);
                ModelPackageResult? packaged = null;
                var packageCaptions = new ExportStatusText<ModelExportJobRequest, bool>(
                    _ => DocumentText.Resource("Models.SourcePackage.Preparing"),
                    _ => DocumentText.Resource("Models.SourcePackage.Preparing"),
                    (job, _) => SourcePackageCaption(packaged, job.CancellationRequested));
                var packageExportRequest = new ModelExportJobRequest(packageRequest, result => packaged = result, inputOwner);
                var packageOwner = inputOwner;
                inputOwner = null;
                try
                {
                    await RunModelExportAsync([packageExportRequest], packageCaptions, packageOwner);
                }
                finally
                {
                    if (!_disposed && revision == _exportRequestRevision && packaged is not null)
                    {
                        using var packageReport = new StringWriter(CultureInfo.InvariantCulture);
                        ModelPackageTextFormatter.Write(packageReport, packaged, CancellationToken.None);
                        SourceConversionReport.Text = packageReport.ToString();
                    }
                }
                return;
            }
            if (dump)
            {
                var jsonName = shapeOrdinal is { } shape
                    ? string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(selectedPath)}.shape-{shape}.json")
                    : Path.GetFileName(selectedPath) + ".json";
                var outputPath = Path.Combine(folder, jsonName);
                var dumpRequest = new ModelSourceDumpRequest(input, outputPath, includeNative, overwriteJson,
                    units, shapeOrdinal, readerOptions);
                var dumpCaptions = new ExportStatusText<ModelExportJobRequest, bool>(
                    _ => DocumentText.Resource("Models.SourceDump.Preparing"),
                    _ => DocumentText.Resource("Models.SourceDump.Preparing"),
                    (job, _) =>
                    {
                        if (job.Results.Any(item => item.Result))
                            return DocumentText.Resource("Models.SourceDump.Completed", outputPath);
                        return DocumentText.Resource(job.CancellationRequested ? "Models.SourceDump.Canceled" : "Models.SourceDump.Failed");
                    });
                var dumpExportRequest = new ModelExportJobRequest(dumpRequest, inputOwner: inputOwner);
                var dumpOwner = inputOwner;
                inputOwner = null;
                await RunModelExportAsync([dumpExportRequest], dumpCaptions, dumpOwner);
                if (!_disposed && revision == _exportRequestRevision) SourceConversionReport.Text = string.Empty;
                return;
            }
            var destination = shapeOrdinal is { } ordinal
                ? Path.Combine(folder, string.Create(CultureInfo.InvariantCulture,
                    $"{Path.GetFileNameWithoutExtension(selectedPath)}.shape-{ordinal}.{options!.Format}"))
                : folder;
            // The pane job supplies execution cancellation; preview replacement must not cancel this export.
            var request = ModelWorkflow.CreateConversionRequest([input], destination, options!, units!.Value, shapeOrdinal,
                readerOptions, CancellationToken.None);
            ModelConvertResult? completed = null;
            var captions = new ExportStatusText<ModelExportJobRequest, bool>(
                _ => DocumentText.Resource("Models.SourceConversion.Preparing"),
                _ => DocumentText.Resource("Models.SourceConversion.Preparing"),
                (job, _) => SourceConversionCaption(completed, job.CancellationRequested));
            var exportRequest = new ModelExportJobRequest(request, result => completed = result, inputOwner);
            var transferred = inputOwner;
            inputOwner = null;
            try
            {
                await RunModelExportAsync([exportRequest], captions, transferred);
            }
            finally
            {
                // Retirement or native presentation can fail after the completed result is captured.
                // Preserve its per-item outcomes just as the package action does, while the outer
                // error handler still reports the independent failure.
                if (!_disposed && revision == _exportRequestRevision && completed is not null)
                {
                    using var report = new StringWriter(CultureInfo.InvariantCulture);
                    ModelConvertTextFormatter.Write(report, completed, CancellationToken.None);
                    SourceConversionReport.Text = report.ToString();
                }
            }
        }
        catch (Exception error) when (!_disposed) { Report(error, status); }
        finally
        {
            if (inputOwner is not null) await RetireModelInputOwnerAsync(inputOwner);
        }
    }

    /// <summary>Reports publication, skipped destinations and retirement failures as distinct package outcomes.</summary>
    /// <param name="result">The actual shared package result, or null before terminal accounting arrives.</param>
    /// <param name="canceled">Whether the pane job requested cancellation before receiving a result.</param>
    /// <returns>The live-localized package status; the detailed invariant report retains original failure text.</returns>
    private static DocumentText SourcePackageCaption(ModelPackageResult? result, bool canceled)
    {
        if (result is null) return DocumentText.Resource(canceled ? "Models.SourcePackage.Canceled" : "Models.SourcePackage.Failed");
        return result.Outcome switch
        {
            ModelItemOutcome.Converted => DocumentText.Resource(result.CleanupFailure is null
                ? "Models.SourcePackage.Completed" : "Models.SourcePackage.PublishedCleanupFailed", result.OutputPath),
            ModelItemOutcome.Skipped when result.CleanupFailure is null => DocumentText.Resource("Models.SourcePackage.Skipped", result.OutputPath),
            ModelItemOutcome.Canceled when result.CleanupFailure is null => DocumentText.Resource("Models.SourcePackage.Canceled"),
            _ => DocumentText.Resource("Models.SourcePackage.Failed")
        };
    }

    /// <summary>The focused source actions sharing the pane's input capture, job scheduling and retirement.</summary>
    private enum SourceExportKind
    {
        /// <summary>Invokes the selected registered model writer.</summary>
        Conversion,
        /// <summary>Writes the normalized source document as JSON.</summary>
        Json,
        /// <summary>Prepares the portable Blender import ZIP without launching Blender.</summary>
        BlenderPackage
    }

    /// <summary>Reports actual shared outcomes rather than treating failed source conversion as an existing-output skip.</summary>
    private static DocumentText SourceConversionCaption(ModelConvertResult? result, bool canceled)
    {
        if (result is null) return DocumentText.Resource(canceled
            ? "Models.SourceConversion.Canceled" : "Models.SourceConversion.Failed");
        return DocumentText.Resource(result.Canceled ? "Models.SourceConversion.CanceledCounts" : "Models.SourceConversion.Completed",
            result.Items.Count(item => item.Outcome == ModelItemOutcome.Converted),
            result.Items.Count(item => item.Outcome == ModelItemOutcome.Skipped),
            result.Items.Count(item => item.Outcome is not (ModelItemOutcome.Converted or ModelItemOutcome.Skipped or ModelItemOutcome.Canceled)),
            result.ExitCode);
    }

    /// <summary>Starts retained export of the current prepared texture bytes.</summary>
    /// <param name="sender">Texture export button.</param><param name="e">Click event.</param>
    private void ExportTextures_Click(object sender, RoutedEventArgs e) => BeginExport(ExportTexturesAsync);

    /// <summary>Starts a retained export of the current catalog and its source owner.</summary>
    /// <param name="sender">Export-all button.</param><param name="e">Click event.</param>
    private void ExportAll_Click(object sender, RoutedEventArgs e) => BeginExport(ExportAllAsync);

    /// <summary>Exports the captured prepared selection, building GLB only after the destination picker succeeds.</summary>
    /// <returns>Completion after the captured bytes are written or the existing error reporting finishes.</returns>
    /// <remarks>Prepared geometry, animation and encoded textures need no source reads after the picker. A failed export leaves native viewing and retry available.</remarks>
    /// <param name="status">Independent pane authority captured before the export picker; source replacement does not cancel the export.</param>
    private async Task ExportGlbAsync(IWindowWorkflowServices status)
    {
        try
        {
            if (_lastPreparation is not { } preparation || !preparation.HasContent)
            {
                return;
            }

            // Keep prepared data and its name from the same selection if a shared-folder or
            // selection change lands while the folder picker is open.
            var stem = _lastStem;
            var revision = _exportRequestRevision;
            var reportSource = Workflow.Workspace.Session.Current;
            var sourceCancellation = _modelSourceCancellation;

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var target = ArchiveExtractionPath.Resolve(folder, stem + ".glb");
            var request = new ModelExportRequest(preparation, Path.GetDirectoryName(target)!,
                Path.GetFileNameWithoutExtension(target));
            using var report = new StringWriter(CultureInfo.InvariantCulture);
            if (CanPublishModelExportReport(revision, reportSource, sourceCancellation)) SourceConversionReport.Text = string.Empty;
            try
            {
                await RunModelExportAsync([new ModelExportJobRequest(request,
                    completed: result => WriteModelExportReport(report, result))]);
            }
            finally
            {
                if (CanPublishModelExportReport(revision, reportSource, sourceCancellation)) SourceConversionReport.Text = report.ToString();
            }
        }
        catch (Exception ex) when (!_disposed)
        {
            Report(ex, status);
        }
    }

    /// <summary>Captures prepared texture bytes and naming before the picker and retains all writes through shutdown.</summary>
    /// <returns>Completion after the shared job retires and each captured texture succeeds, fails or is canceled.</returns>
    /// <param name="status">Independent pane authority captured before the export picker; source replacement does not cancel the export.</param>
    private async Task ExportTexturesAsync(IWindowWorkflowServices status)
    {
        try
        {
            var prepared = _lastPreparation;
            if (prepared is null) return;
            var relativeSource = _lastTextureRelativeSource;
            var textures = prepared.Document is { } document
                ? GrannyTextureExporter.FromDocument(document) : [];
            var images = prepared.SharedScene?.Images;
            if (textures.Count == 0 && images is not { Count: > 0 }) return;

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var failures = new List<Exception>();
            var captured = images is not null
                ? images.Select((image, index) => new ModelTextureExportRequest(image, index + 1, folder, relativeSource))
                : textures.Select(texture => new ModelTextureExportRequest(texture, folder, relativeSource));
            var requests = captured.Select(request => new ModelExportJobRequest(request,
                failure => failures.Add(new IOException(
                    $"Texture {request.Ordinal} from '{relativeSource}' failed: {failure.Message}", failure)))).ToArray();
            try { await RunModelExportAsync(requests); }
            finally
            {
                foreach (var failure in failures) Report(failure, status);
            }
        }
        catch (Exception ex) when (!_disposed)
        {
            Report(ex, status);
        }
    }

    /// <summary>Exports each captured model with the existing viewer GLB intent and batch naming/default options.</summary>
    /// <returns>Completion after all captured models and their source lease finish, including individual failure reporting.</returns>
    /// <remarks>The source lease and input list are captured before the picker. The shared job serializes source preparation and writes, retaining successful outputs and per-file failures through cancellation.</remarks>
    /// <param name="status">Independent pane authority captured before the export picker; source replacement does not cancel the export.</param>
    private async Task ExportAllAsync(IWindowWorkflowServices status)
    {
        ModelExportInputOwner? inputOwner = null;
        try
        {
            var sourceLease = _modelRoot is not null ? _folder?.AcquireCurrent() : null;
#pragma warning disable CA2000 // ExportModelsAsync takes this owner; the finally block retires any untransferred owner, retaining failed cleanup for retry.
            if (sourceLease is not null) inputOwner = new ModelExportInputOwner(sourceLease);
#pragma warning restore CA2000
            if (_modelRoot is not null && (sourceLease is null ||
                sourceLease.Snapshot.CancellationToken != _modelSourceCancellation)) return;
            var models = _all.OfType<ModelEntry>().Select(CaptureBatchModel).ToArray();
            var modelRoot = _modelRoot;
            var transferred = inputOwner;
            inputOwner = null;
            await ExportModelsAsync(models, modelRoot, status, transferred);
        }
        catch (Exception ex) when (!_disposed)
        {
            Report(ex, status);
        }
        finally
        {
            if (inputOwner is not null) await RetireModelInputOwnerAsync(inputOwner);
        }
    }

    /// <summary>Executes an immutable all-model or checked capture with the existing batch defaults and per-item results.</summary>
    /// <param name="models">Exact source requests captured before the destination picker, including OMT directory ordinals.</param>
    /// <param name="modelRoot">The captured installed-game root, or null for an independent file.</param>
    /// <param name="status">The source-independent export authority supplied by the calling workflow.</param>
    /// <param name="inputOwner">Transferred original source ownership, retained through planning and final job retirement.</param>
    /// <returns>Completion after source preparation, successful writes and individual failures retire.</returns>
    private async Task ExportModelsAsync(IReadOnlyList<ModelPreviewRequest> models, string? modelRoot,
        IWindowWorkflowServices status, ModelExportInputOwner? inputOwner)
    {
        try
        {
            var revision = _exportRequestRevision;
            var reportSource = Workflow.Workspace.Session.Current;
            var sourceCancellation = _modelSourceCancellation;
            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var failures = new List<Exception>();
            using var report = new StringWriter(CultureInfo.InvariantCulture);
            var sourceContext = new ModelExportSourceContext(modelRoot);
            var requests = ModelBatchExportLayout.Plan(models, modelRoot, folder).Select(plan =>
            {
                var request = new ModelExportRequest(plan.Source, modelRoot, Path.GetDirectoryName(plan.TargetPath)!,
                    Path.GetFileNameWithoutExtension(plan.TargetPath), sourceContext);
                return new ModelExportJobRequest(request, failure => failures.Add(
                    new IOException($"Export failed for '{plan.RelativeSourcePath}': {failure.Message}", failure)),
                    completed: result => WriteModelExportReport(report, result));
            }).ToArray();
            if (CanPublishModelExportReport(revision, reportSource, sourceCancellation)) SourceConversionReport.Text = string.Empty;
            var transferred = inputOwner;
            inputOwner = null;
            try { await RunModelExportAsync(requests, inputOwner: transferred); }
            finally
            {
                // Worker observations are complete before the native status service is used.
                if (CanPublishModelExportReport(revision, reportSource, sourceCancellation)) SourceConversionReport.Text = report.ToString();
                foreach (var failure in failures) Report(failure, status);
            }
        }
        finally
        {
            if (inputOwner is not null) await RetireModelInputOwnerAsync(inputOwner);
        }
    }

    /// <summary>Admits captured model exports to the existing shared progress, cancellation and retirement owner.</summary>
    /// <param name="requests">The ordered immutable input snapshot retained by the admitted job.</param>
    /// <param name="statusText">Optional workflow-specific status captions.</param>
    /// <param name="inputOwner">Transferred original source ownership, including readers returned after failed release.</param>
    /// <returns>Completion after all admitted work retires and unexpected processing or presentation failures are observed.</returns>
    private async Task RunModelExportAsync(IEnumerable<ModelExportJobRequest> requests,
        ExportStatusText<ModelExportJobRequest, bool>? statusText = null, ModelExportInputOwner? inputOwner = null)
    {
        var revision = _exportRequestRevision;
        ModelExportJobRequest[] captured;
        Task<ExportPresentationResult<ModelExportJobRequest, bool>> execution;
        try
        {
            var export = _export ?? throw new InvalidOperationException("The model export presenter is not bound to a window.");
            captured = requests.ToArray();
            execution = export.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(captured), statusText,
                inputOwner, cancellationToken: CancellationToken.None);
        }
        catch (Exception admissionFailure)
        {
            if (inputOwner is not null)
            {
                try { await RetireModelInputOwnerAsync(inputOwner); }
                catch (Exception cleanupFailure)
                {
                    throw new AggregateException("Model export admission and input retirement failed.", admissionFailure, cleanupFailure);
                }
            }
            throw;
        }
        var presentation = await execution;
        if (presentation.Operation.FailedInputOwner is { } failedOwner) _failedModelInputOwner = failedOwner;
        try
        {
            var observerFailures = captured.Select(request => request.ExportObserverFailure).OfType<Exception>().ToList();
            if (observerFailures.Count > 0)
            {
                try { presentation.ThrowIfUnreportedFailure(); }
                catch (Exception processingFailure) { observerFailures.Insert(0, processingFailure); }
                throw new AggregateException("Model output accounting is retained, but export report presentation failed.", observerFailures);
            }
            presentation.ThrowIfUnreportedFailure();
        }
        finally { AnnounceExportTerminal(revision); }
    }

    /// <summary>Attempts one unadmitted source release while retaining its failed dependencies for the next explicit retry.</summary>
    /// <param name="owner">Transferred source ownership after picker cancellation or failed job admission.</param>
    private async Task RetireModelInputOwnerAsync(ModelExportInputOwner owner)
    {
        try { await owner.DisposeAsync(); }
        catch
        {
            _failedModelInputOwner = owner;
            throw;
        }
    }

    /// <summary>Retries the single failed owner before another export or after existing actions have drained for shutdown.</summary>
    /// <remarks>The serialized action owner prevents another source job until this attempt succeeds.</remarks>
    private async Task RetryFailedModelInputOwnerAsync()
    {
        if (_failedModelInputOwner is not { } owner) return;
        await owner.DisposeAsync();
        _failedModelInputOwner = null;
    }

    /// <summary>Retries only the retained input after failed shutdown without repeating completed control retirement.</summary>
    /// <param name="previous">The original failed shutdown whose diagnostic remains observable after the retry.</param>
    private async Task RetryModelInputRetirementAfterShutdownAsync(Task previous)
    {
        var original = previous.Exception!;
        try { await RetryFailedModelInputOwnerAsync(); }
        catch (Exception failure)
        {
            throw new AggregateException("Model input retirement remains incomplete after shutdown.", original, failure);
        }
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(original).Throw();
    }

    /// <summary>Formats every certified-writer row while preserving the job's committed result separately from presentation.</summary>
    /// <param name="report">The action-owned text buffer, used only by the serialized export observer.</param>
    /// <param name="result">The confirmed publication or skip; legacy and original-byte exports have no certified report.</param>
    /// <remarks>The caller publishes text after job retirement under the captured pane revision. A formatting
    /// failure is retained by the request and reported independently without changing successful output counts.</remarks>
    private static void WriteModelExportReport(TextWriter report, ModelExportResult result)
    {
        if (result.WriteResult is not { } written) return;
        ModelWriteTextFormatter.Write(report, written, CancellationToken.None);
        report.WriteLine();
    }

    /// <summary>Allows an export report to update only the action and source that originally admitted it.</summary>
    /// <param name="revision">The captured pane action revision.</param>
    /// <param name="snapshot">The exact window source snapshot, or null for an independent source.</param>
    /// <param name="sourceCancellation">The captured model catalog lifetime.</param>
    /// <returns>Whether current presentation still belongs to the original source and action.</returns>
    private bool CanPublishModelExportReport(long revision, BrowserSnapshot? snapshot, CancellationToken sourceCancellation) =>
        !_disposed && !Workflow.IsClosing && revision == _exportRequestRevision && sourceCancellation == _modelSourceCancellation &&
        !sourceCancellation.IsCancellationRequested && ReferenceEquals(snapshot, Workflow.Workspace.Session.Current);

    /// <summary>Announces the completed export caption once without reading every progress change or the full detail report.</summary>
    /// <param name="revision">The original admitted action; a replacement or disposed pane cannot announce its result.</param>
    private void AnnounceExportTerminal(long revision)
    {
        if (_disposed || !_presentationActive || !IsLoaded || Visibility != Visibility.Visible ||
            ExportPane.Visibility != Visibility.Visible || Workspace.PreviewPanel.IsCollapsed ||
            revision != _exportRequestRevision || string.IsNullOrWhiteSpace(ExportStatus.Text)) return;
        try
        {
            // Leave automatic live announcements off: progress and localization cannot repeat this result.
            var peer = FrameworkElementAutomationPeer.FromElement(ExportStatus) ??
                       FrameworkElementAutomationPeer.CreatePeerForElement(ExportStatus);
            peer?.RaiseNotificationEvent(AutomationNotificationKind.Other,
                AutomationNotificationProcessing.CurrentThenMostRecent, ExportStatus.Text, "Models.ExportStatus");
        }
        catch (Exception error)
        {
            // Accessibility failure must not replace a conversion error or reclassify successfully written files.
            WritePreviewDiagnostic(error);
        }
    }

    /// <summary>Requests export cancellation without releasing prepared input or source leases before work retires.</summary>
    /// <param name="sender">The native cancel command.</param><param name="e">The click event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    /// <summary>Chooses and retains a destination through the existing window without changing the Explore source.</summary>
    /// <param name="sender">The shared destination's browse command.</param>
    /// <param name="args">The native activation event.</param>
    private async void BrowseExportDestination_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || Workflow.IsClosing) return;
        await _destinationActions.RunAsync(() => ExportDestination.PickAsync(Workflow.Window.PickFolderAsync,
            () => !_disposed && !Workflow.IsClosing));
    }

    /// <summary>Captures the editable export destination, using the existing picker only when the field is blank.</summary>
    /// <returns>The valid destination, or null for invalid input, picker dismissal or owner shutdown.</returns>
    /// <remarks>Accepted exports retain their captured source and do not follow later preview or source changes.</remarks>
    private Task<string?> PickFolderAsync() => ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
        () => !_disposed && !Workflow.IsClosing);

    private sealed record ModelScanResult(
        string Root,
        List<ListRow> Entries,
        AseDirectoryCatalog Companions,
        ModelAnimationCatalog Animations);

}
