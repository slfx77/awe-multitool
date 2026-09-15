using Slfx77.Multitool.WinUI.Layout;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Workflows;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>One selectable model.</summary>
public sealed class ModelEntry : ListRow
{
    public required string Path { get; init; }

    public required ModelSource Source { get; init; }

    /// <summary>Chunk id of the shape, for <see cref="ModelSource.Shape" /> entries.</summary>
    public int ChunkId { get; init; } = -1;

    /// <summary>
    ///     The character's animations, base mesh first. Each is a separate file that borrows this one's
    ///     surface, so they are listed under the character rather than beside it.
    /// </summary>
    public IReadOnlyList<string> AnimationPaths { get; init; } = [];

    /// <summary>Whether this Granny 1 file contains one usable track per anonymous bone.</summary>
    public bool HasOwnAnimation { get; init; }

    /// <summary>The same-generation Granny clip the user explicitly picked; never populated by discovery.</summary>
    internal string? ExplicitAnimationPath { get; set; }

    /// <summary>The engine class that owns this mesh, when one does.</summary>
    public string? EngineClass { get; init; }

    /// <summary>Set for a shape that sits under its container row.</summary>
    public required bool IsChild { get; init; }

    public override bool IsChildEntry => IsChild;
}

/// <summary>An OMT container, whose shapes appear beneath it when expanded.</summary>
public sealed class ContainerEntry : ContainerRow
{
    public required string Path { get; init; }

    public required int ShapeCount { get; init; }

    /// <summary>Built on first expansion; a level container can hold hundreds of shapes.</summary>
    internal List<ModelEntry>? CachedChildren { get; set; }

    /// <summary>A container with no shapes has nothing to expand into.</summary>
    public override int ChildCount => ShapeCount;
}

/// <summary>
///     Browses individual models: the animated <c>.ASE</c> characters and every <c>3DSh</c> prop.
/// </summary>
public sealed partial class ModelsTab : UserControl, IAsyncDisposable
{
    private readonly ObservableCollection<ModelThumbnailTile> _visibleTiles = [];
    private readonly Dictionary<ListRow, ModelThumbnailTile> _tiles = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ListRow> _visibleRows = new(ReferenceEqualityComparer.Instance);
    private ListRow? _selectedRow;
    private bool _updatingModelProjection;
    private ApplicationThumbnailCache? _thumbnailCache;
    private ModelThumbnailSession? _thumbnailSession;
    private Task _thumbnailRetirement = Task.CompletedTask;
    private long _thumbnailSerial;
    private DisplayLanguage? _thumbnailLanguage;

    /// <summary>The shared native list/gallery surface; the row remains the preview identity in either mode.</summary>
    private GridView ModelList => ModelGallery.ItemsView;

    /// <summary>Retains preview focus while a visibility-only search removes its native list container.</summary>
    private ListRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            _selectedRow = value;
            ModelList.SelectedItem = value is not null && _visibleRows.Contains(value) ? GetThumbnailTile(value) : null;
        }
    }

    /// <summary>Resolves thumbnail captions through the owning window's current shared language.</summary>
    /// <param name="key">The invariant shared catalog key.</param><returns>The current display text.</returns>
    private string ThumbnailText(string key) => ThumbnailStrings.GetString(key);

    /// <summary>Gets a shared catalog snapshot for the window's current display language.</summary>
    private IStringCatalog ThumbnailStrings => SharedStrings.Create(Workflow.Window.Localization.Language.Culture,
        Workflow.Window.Localization.Language.IsPseudoLocalized);

    /// <summary>The shared composition's retained viewport, retired by the existing presenter.</summary>
    private NativeSceneView NativeModelView => NativeModelHost.View;

    /// <summary>The shared composition's camera controls; navigation never recreates them.</summary>
    private NativeSceneCameraControls NativeCameraControls => NativeModelHost.CameraControls;

    /// <summary>The shared composition's animation controls bound to the native clock.</summary>
    private NativeSceneAnimationControls NativeAnimationControls => NativeModelHost.AnimationControls;

    private WindowWorkflowContext? _workflowContext;
    private ExportJobPresenter<ModelExportJobRequest>? _export;
    private PanelWidthClamp? _panelClamp;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private static readonly string[] ModelFileExtensions = [".grn", ".gr2", ".glb"];
    private static readonly string[] GrnAnimationFileExtensions = [".grn"];
    private static readonly string[] Gr2AnimationFileExtensions = [".gr2"];
    private readonly LatestOnlyJob _scanJob = new();
    private object _catalogStatusRequest = new();
    private IWindowWorkflowServices? _catalogStatus;
    private readonly ObservableCollection<ListRow> _visible = [];
    private List<ListRow> _all = [];
    private AseCompanionIndex? _companions;
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private GrannyTextureLibrary? _grannyTextures;
    private ModelDocument? _lastDocument;
    private ModelPreviewPreparation? _lastPreparation;
    private string _lastStem = "model";
    private string _lastTextureRelativeSource = "model.source";
    private string? _modelRoot;
    private CancellationTokenSource? _previewCts;
    private GameTextureLibrary? _textures;
    private bool _updatingAnimations;
    private readonly HashSet<Task> _pendingPreviews = [];
    private CancellationToken _modelSourceCancellation;
    private NativeModelPresenter? _nativePresenter;
    private Core.Diagnostics.ViewerParityTrace? _parityTrace;
    private bool _selectingModelSource;
    private Task? _disposeTask;
    private bool _presentationActive = true;
    private Func<ModelDocument, BrowserSnapshot?, long, Exception, Task>? _nativeFailureFallback;
    private Func<Task>? _resumeBrowserPreview;
    private long _browserFallbackSerial;
    private bool _browserFallbackLoading;
    private readonly List<Exception> _previewDiagnosticFailures = [];

    public ModelsTab()
    {
        InitializeComponent();
        ModelGallery.ViewMode = BrowserViewMode.List;
        ModelList.ItemsSource = _visibleTiles;
        AutomationProperties.SetAutomationId(ModelList, "ModelList");
        ModelList.SelectionChanged += ModelList_SelectionChanged;
        _visible.CollectionChanged += ModelProjectionChanged;
        ModelGallery.ThumbnailRequested += ModelThumbnailRequested;
        SearchToolbar.SearchChanged += Filter_TextChanged;
        SearchToolbar.SettingsFailed += ModelViewSettingsFailed;
        ModelViewer.SetIdlePromptKey("Viewer.IdleModel");

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds the existing window and shared side panels while retaining both center preview backends.</summary>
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
        _export = new ExportJobPresenter<ModelExportJobRequest>(new ModelExportJobOperation(),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization);
        _thumbnailLanguage = context.Window.Localization.Language;
        _thumbnailLanguage.Changed += ModelThumbnailLanguageChanged;
        BrowserPanel.Initialize(ListColumn, BrowserSplitter, context.Window.Localization,
            "Gui.ModelsTab.Models.Text", "Models.BrowserPanel");
        InspectorPanel.Initialize(SidePanelColumn, InspectorSplitter, context.Window.Localization,
            "Gui.ModelsTab.DetailsPanelItem.Text", "Models.InspectorPanel", collapseToRight: true);
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    /// <summary>Initializes the retained inspector, width clamp and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Models pane.</param>
    /// <param name="e">The first native loaded notification; a retired pane creates no layout owner.</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            // Both of these want the control in the visual tree: a SelectorBar rejects a selection
            // before it is loaded, and the clamp measures against the window.
            PanelSelector.SelectedItem = DetailsPanelItem;
            var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
            await SearchToolbar.InitializeAsync(ModelGallery, Workflow.Window.Localization,
                new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Models"));
            if (_disposed) return;
            _panelClamp = new PanelWidthClamp(ContentColumnsGrid, ListColumn, ViewerColumn, SidePanelColumn);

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
    /// <param name="owner">The original selection cancellation owner, which may be absent while clearing.</param>
    /// <returns>A publisher invalidated by preview replacement, cancellation or catalog retirement.</returns>
    private IWindowWorkflowServices CapturePreviewStatus(CancellationTokenSource? owner)
    {
        var status = CaptureSelectionStatus();
        return WindowWorkflowContext.CaptureStatus(status, () => !_disposed && owner is not null &&
            ReferenceEquals(Volatile.Read(ref _previewCts), owner) && !owner.IsCancellationRequested);
    }

    /// <summary>Retains the existing source binding for ordinary browsing and the opt-in native route.</summary>
    private void EnsureFolderBinding()
    {
        _folder ??= new SharedFolderBinding(Workflow, this, nameof(ModelsTab), path =>
        {
            FolderText.Text = path;
            FolderText.Visibility = Visibility.Collapsed;
        }, LoadModelsAsync, loadOwnsFailureStatus: true);
    }

    /// <summary>Injects window-owned services into the admitted native Models presenter with optional parity observations.</summary>
    /// <param name="graphics">Window-owned native graphics service.</param><param name="trace">Optional developer-route observations.</param>
    internal void EnableNativePreview(Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics graphics,
        Core.Diagnostics.ViewerParityTrace? trace = null)
    {
        if (_nativePresenter is not null) throw new InvalidOperationException("Native Models was already configured.");
        _parityTrace = trace;
        _nativePresenter = new NativeModelPresenter(NativeModelHost, graphics, Workflow.Window, trace);
        _nativePresenter.PresentationFailed += OnNativePresentationFailed;
        _nativePresenter.SharedPresentationFailed += OnSharedNativePresentationFailed;
    }

    /// <summary>Uses the existing folder scan, companion resolution, selection conversion, and native presenter for one explicit fixture.</summary>
    /// <param name="path">The model file in the current workspace folder to select and present.</param>
    /// <exception cref="InvalidOperationException">The source has not been opened, its catalog did not load, or the explicit row cannot be selected.</exception>
    /// <param name="animateOwnAnimation">Explicitly selects this Granny 1 file's own clip.</param>
    /// <param name="animationPath">Explicit Granny 2 clip; never inferred from nearby files.</param>
    /// <param name="shapeId">The explicitly selected OMT shape chunk; containers are not combined into one prop.</param>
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
        await using var lease = _folder!.AcquireCurrent() ?? throw new InvalidOperationException("Open the parity source's folder first.");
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
                    Path = path, Source = ModelSource.Ase, DisplayName = Path.GetFileNameWithoutExtension(path), IsChild = false,
                    Summary = ""
                };
                _all.Add(entry);
            }
        }
        SearchToolbar.Query = "";
        ApplyFilter();
        _selectingModelSource = true;
        try { SelectedRow = entry; PopulateAnimations(); }
        finally { _selectingModelSource = false; }
        if (!ReferenceEquals(SelectedRow, entry))
            throw new InvalidOperationException("The parity source could not be selected after its catalog loaded.");
        await ShowSelectedAsync(propagateFailure: true);
    }

    /// <summary>Stops both preview backends when leaving the pane and resumes deferred loading only on activation.</summary>
    /// <param name="active">Whether Models is the selected application pane.</param>
    internal void SetPresentationActive(bool active)
    {
        if (_disposed) return;
        _presentationActive = active;
        _nativePresenter?.SetPresentationActive(active);
        var presentationOwner = Volatile.Read(ref _previewCts);
        ObserveDeferredPreview(TrackPreview(_ => ModelViewer.SetPresentationActiveAsync(active)), presentationOwner);
        if (!active && _browserFallbackLoading)
        {
            ++_browserFallbackSerial;
            _browserFallbackLoading = false;
            var owner = Volatile.Read(ref _previewCts);
            ObserveDeferredPreview(TrackPreview(_ => ModelViewer.ClearAsync()), owner);
        }
        else if (active && _resumeBrowserPreview is { } resume)
        {
            _resumeBrowserPreview = null;
            var owner = Volatile.Read(ref _previewCts);
            ObserveDeferredPreview(TrackPreview(_ => resume()), owner);
        }
    }

    /// <summary>Drains conversion and native retirement while the containing window is still mounted.</summary>
    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    /// <summary>Reports successful native retirement independently of conversion or browser cleanup failures.</summary>
    internal bool NativeResourcesRetired { get; private set; }

    /// <summary>Detaches layout observers, cancels pending work, and releases source leases and renderer owners in dependency order.</summary>
    /// <returns>Completion after the existing preview and native renderer retirement has finished.</returns>
    /// <remarks>Panel disposal retains content and never disposes borrowed window or localization services.</remarks>
    private async Task DisposeCoreAsync()
    {
        _disposed = true;
        ++_thumbnailSerial;
        ModelList.SelectionChanged -= ModelList_SelectionChanged;
        _visible.CollectionChanged -= ModelProjectionChanged;
        ModelGallery.ThumbnailRequested -= ModelThumbnailRequested;
        SearchToolbar.SearchChanged -= Filter_TextChanged;
        SearchToolbar.SettingsFailed -= ModelViewSettingsFailed;
        if (_thumbnailLanguage is not null) _thumbnailLanguage.Changed -= ModelThumbnailLanguageChanged;
        var thumbnailRetirement = RetireModelThumbnails();
        if (_nativePresenter is not null) _nativePresenter.PresentationFailed -= OnNativePresentationFailed;
        if (_nativePresenter is not null) _nativePresenter.SharedPresentationFailed -= OnSharedNativePresentationFailed;
        Loaded -= OnLoaded;
        _panelClamp?.Dispose();
        BrowserPanel.Dispose();
        InspectorPanel.Dispose();
        _folder?.Dispose();
        _scanJob.Dispose();
        CancelPreview();
        List<Exception> failures = [];
        Task exportRetirement;
        try { exportRetirement = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception exception) { failures.Add(exception); exportRetirement = Task.CompletedTask; }
        try { await exportRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        try { await thumbnailRetirement; }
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

    /// <summary>Opens one independent prepared model through the same picker and diagnostic-route workflow.</summary>
    /// <param name="filePath">An explicit Granny or GLB file; the owning Explore source remains independent.</param>
    /// <param name="animateOwnAnimation">Whether this Granny 1 source's own clip was explicitly requested.</param>
    /// <param name="animationPath">An explicitly selected Granny 2 clip, never guessed from adjacent files.</param>
    /// <param name="propagateFailure">Whether a failed initial presentation must fail the diagnostic route.</param>
    /// <returns>Completion after the latest admitted selection has prepared and adopted its preview.</returns>
    private async Task OpenModelFileAsync(string filePath, bool animateOwnAnimation = false,
        string? animationPath = null, bool propagateFailure = false)
    {
        var status = Workflow.CaptureStatus(() => !_disposed);
        ModelEntry entry;
        if (Path.GetExtension(filePath).Equals(".glb", StringComparison.OrdinalIgnoreCase))
        {
            entry = new ModelEntry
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
            var info = GrannyModelLoader.Inspect(filePath);
            if (!info.HasModel)
            {
                throw new InvalidDataException($"{Path.GetFileName(filePath)} does not contain a renderable model.");
            }

            entry = new ModelEntry
            {
                Path = filePath,
                DisplayName = Path.GetFileNameWithoutExtension(filePath),
                Source = info.IsGranny2 ? ModelSource.Granny2 : ModelSource.Granny1,
                HasOwnAnimation = info.HasOwnAnimation,
                IsChild = false,
                Summary = GrannySummary(info)
            };
        }

        if (animateOwnAnimation && (entry.Source != ModelSource.Granny1 || !entry.HasOwnAnimation || animationPath is not null))
            throw new ArgumentException("Own animation requires a Granny 1 model with a self-contained clip.");
        if (animationPath is not null && entry.Source is not (ModelSource.Granny1 or ModelSource.Granny2))
            throw new ArgumentException("An explicit animation file requires a Granny model.");
        entry.ExplicitAnimationPath = animationPath;
        var selected = false;

        // Admission precedes preview cleanup so a later folder or direct-file request wins,
        // even when the old viewer's asynchronous clear finishes last.
        // _scanJob owns cancellation; direct files are independent of Explore and preview lifetimes.
        await _scanJob.RunOnContextAsync(async _ =>
        {
            var request = new object();
            _catalogStatusRequest = request;
            status = Workflow.CaptureStatus(() => !_disposed && ReferenceEquals(_catalogStatusRequest, request));
            _catalogStatus = status;
            await ResetCatalogue();
            return entry;
        }, current =>
        {
            if (_disposed || Workflow.IsClosing) return;
            _all = [current];
            BeginModelThumbnails(Path.GetDirectoryName(current.Path)!, CancellationToken.None);
            FolderText.Text = filePath;
            FolderText.Visibility = Visibility.Visible;
            SearchToolbar.Query = "";
            ApplyFilter();
            ExportAllButton.IsEnabled = true;
            _selectingModelSource = true;
            try
            {
                SelectedRow = current;
                PopulateAnimations(selectExplicit: animationPath is not null);
                if (animateOwnAnimation) AnimationCombo.SelectedIndex = 1;
            }
            finally { _selectingModelSource = false; }
            selected = true;
            status.SetStatusResource("Status.ModelsTabxaml.2", Path.GetFileName(filePath));
        }, CancellationToken.None);
        if (selected && !_disposed && !Workflow.IsClosing && ReferenceEquals(SelectedRow, entry))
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
        _textures = new GameTextureLibrary(scan.Root);
        _grannyTextures = new GrannyTextureLibrary(scan.Root);
        _companions = scan.Companions;
        _modelRoot = scan.Root;
        BeginModelThumbnails(scan.Root, _modelSourceCancellation);
        ApplyFilter();
        ExportAllButton.IsEnabled = scan.Entries.OfType<ModelEntry>().Any();

        status.SetStatusResource("Status.ModelsTabxaml.4", scan.Entries.OfType<ModelEntry>().Count(), scan.Entries.OfType<ContainerEntry>().Count());
    }

    private Task ResetCatalogue()
    {
        CancelPreview();
        ++_thumbnailSerial;
        var thumbnails = RetireModelThumbnails();
        _all = [];
        _textures = null;
        _grannyTextures = null;
        _companions = null;
        _modelRoot = null;
        SelectedRow = null;
        _visible.Clear();
        _tiles.Clear();
        ExportAllButton.IsEnabled = false;
        var clearTask = ClearPreviewAndExportAsync();

        UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
        DetailsFacts.Children.Clear();
        DetailsNote.Visibility = Visibility.Collapsed;
        PopulateAnimations();
        return Task.WhenAll(clearTask, thumbnails);
    }

    private void CancelPreview()
    {
        var previous = Interlocked.Exchange(ref _previewCts, null);
        previous?.Cancel();
        previous?.Dispose();
    }

    /// <summary>
    ///     Invalidates selection-derived output synchronously; clearing the browser and native viewers is
    ///     asynchronous. Callers may therefore yield without leaving the previous model exportable.
    /// </summary>
    private Task ClearPreviewAndExportAsync()
    {
        _lastPreparation = null;
        _lastDocument = null;
        _nativeFailureFallback = null;
        _resumeBrowserPreview = null;
        ++_browserFallbackSerial;
        _browserFallbackLoading = false;
        SetExportEnabled(false);
        ModelViewer.CaptureSource = null;
        ModelViewer.CaptureOptions = null;
        ModelViewer.SetLoading(false);
        ModelViewer.SetError(null);
        ModelViewer.SetInfo("");
        NativeModelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        return Task.WhenAll(ModelViewer.ClearAsync(), _nativePresenter?.ClearAsync() ?? Task.CompletedTask);
    }

    private static ModelScanResult Scan(string openedRoot, CancellationToken cancellationToken)
    {
        // Anchor on the installed game. Opening the disc root would otherwise sweep the installer
        // payload beside it, which is both slow and a source of duplicate containers.
        cancellationToken.ThrowIfCancellationRequested();
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);
        cancellationToken.ThrowIfCancellationRequested();
        var entries = new List<ListRow>();
        AseCompanionIndex? companions = null;
        var table = AseClassTable.Default;

        // Characters, not files: bennystop, bennywalk and bennytalk are one character with three
        // animations, and the engine's own class table is what says so.
        string? aseDirectory = null;
        foreach (var asePath in Directory.EnumerateFiles(root, "*.ase", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            aseDirectory = Path.GetDirectoryName(asePath);
            if (aseDirectory is not null)
            {
                break;
            }
        }

        if (aseDirectory is not null)
        {
            companions = new AseCompanionIndex(aseDirectory, table);
            foreach (var character in companions.GroupCharacters())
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
                try
                {
                    var info = GrannyModelLoader.Inspect(file);
                    if (!info.HasModel)
                    {
                        continue;
                    }

                    entries.Add(new ModelEntry
                    {
                        Path = file,
                        DisplayName = Path.GetFileNameWithoutExtension(file),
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
                var data = File.ReadAllBytes(file);
                cancellationToken.ThrowIfCancellationRequested();
                if (!OmtFile.IsOmt(data))
                {
                    continue;
                }

                var shapes = OmtFile.GetFileList(data).Count(e => e.Directory == OmtFile.ShapeType);
                if (shapes > 0)
                {
                    entries.Add(new ContainerEntry
                    {
                        Path = file,
                        DisplayName = Path.GetFileNameWithoutExtension(file),
                        ShapeCount = shapes,
                        Summary = $"{shapes} shape(s)"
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
            companions);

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

    private static List<ModelEntry> LoadChildren(ContainerEntry container)
    {
        if (container.CachedChildren is { } cached)
        {
            return cached;
        }

        var children = new List<ModelEntry>();
        try
        {
            var data = File.ReadAllBytes(container.Path);
            children.AddRange(OmtFile.GetFileList(data)
                .Where(e => e.Directory == OmtFile.ShapeType)
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .Select(shape => new ModelEntry
                {
                    Path = container.Path,
                    DisplayName = shape.Name,
                    Source = ModelSource.Shape,
                    ChunkId = shape.Id,
                    IsChild = true,
                    Summary = ""
                }));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // An unreadable container simply expands to nothing.
        }

        container.CachedChildren = children;
        return children;
    }

    /// <summary>Uses the existing application-wide cache without opening storage during pane construction.</summary>
    /// <param name="cache">The shared per-application 512 MiB artwork owner.</param>
    public void ConfigureThumbnailCache(ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _thumbnailCache = cache;
    }

    /// <summary>Creates one tile per original row without replacing its preview or container identity.</summary>
    /// <param name="row">The existing source or container row.</param><returns>The retained native gallery tile.</returns>
    private ModelThumbnailTile GetThumbnailTile(ListRow row)
    {
        if (_tiles.TryGetValue(row, out var tile)) return tile;
        var request = row is ModelEntry model
            ? new ModelPreviewRequest(model.Source, model.Path, model.DisplayName, model.ChunkId)
            : new ModelPreviewRequest(ModelSource.Shape, ((ContainerEntry)row).Path, row.DisplayName);
        tile = new ModelThumbnailTile(row, request, ThumbnailText);
        tile.RefreshMetadata(ThumbnailStrings);
        _tiles.Add(row, tile);
        return tile;
    }

    /// <summary>Projects only changed rows into the shared gallery, preserving focus when search hides its tile.</summary>
    /// <param name="sender">The retained visible-row projection.</param><param name="args">One ordered collection change.</param>
    private void ModelProjectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        _updatingModelProjection = true;
        try
        {
            if (args.Action == NotifyCollectionChangedAction.Reset) { _visibleTiles.Clear(); _visibleRows.Clear(); }
            else if (args.Action == NotifyCollectionChangedAction.Move)
                _visibleTiles.Move(args.OldStartingIndex, args.NewStartingIndex);
            else
            {
                if (args.OldItems is not null)
                    for (var i = 0; i < args.OldItems.Count; i++)
                    {
                        _visibleRows.Remove((ListRow)args.OldItems[i]!);
                        _visibleTiles.RemoveAt(args.OldStartingIndex);
                    }
                if (args.NewItems is not null)
                    for (var i = 0; i < args.NewItems.Count; i++)
                    {
                        var row = (ListRow)args.NewItems[i]!;
                        _visibleRows.Add(row);
                        _visibleTiles.Insert(args.NewStartingIndex + i, GetThumbnailTile(row));
                    }
            }
            ModelList.SelectedItem = _selectedRow is not null && _visibleRows.Contains(_selectedRow)
                ? GetThumbnailTile(_selectedRow) : null;
        }
        finally { _updatingModelProjection = false; }
    }

    /// <summary>Queues only currently realized thumbnail artwork; list mode does not create a renderer per row.</summary>
    /// <param name="sender">The shared gallery.</param><param name="tile">The exact realized adapter item.</param>
    private void ModelThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (!_disposed && tile is ModelThumbnailTile model) _thumbnailSession?.Request(model);
    }

    /// <summary>Refreshes display-only text without replacing artwork, selection, source or playback.</summary>
    /// <param name="sender">The existing window language owner.</param><param name="args">The committed language change.</param>
    private void ModelThumbnailLanguageChanged(object? sender, EventArgs args)
    {
        var strings = ThumbnailStrings;
        foreach (var tile in _tiles.Values) tile.RefreshMetadata(strings);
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
        var serial = ++_thumbnailSerial;
        var retirement = RetireModelThumbnails();
        ObserveDeferredPreview(TrackPreview(_ => StartModelThumbnailsAsync(root, serial, retirement, cancellationToken)), null);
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
        BrowserLease? lease = null;
        try
        {
            if (_modelRoot is not null)
            {
                lease = _folder?.AcquireCurrent();
                if (lease is null || lease.Snapshot.CancellationToken != token) return;
            }
            var scale = XamlRoot is { RasterizationScale: > 0 } xaml ? xaml.RasterizationScale : 1;
            _thumbnailSession = new ModelThumbnailSession(DispatcherQueue, scale, root, _thumbnailCache, lease, token);
            lease = null;
            if (ModelGallery.ViewMode == BrowserViewMode.Thumbnails)
                foreach (var tile in _visibleTiles)
                    if (tile.IsRealized) _thumbnailSession.Request(tile);
        }
        finally { if (lease is not null) await lease.DisposeAsync(); }
    }

    /// <summary>Detaches obsolete work synchronously and retains every prior native/source retirement.</summary>
    /// <returns>Completion after all detached sessions have drained, including a previously observed failure.</returns>
    private Task RetireModelThumbnails()
    {
        var previous = Interlocked.Exchange(ref _thumbnailSession, null);
        if (previous is not null) _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, previous.DisposeAsync().AsTask());
        return _thumbnailRetirement;
    }

    /// <summary>Invalidates only the selected tile when its immutable source recipe changes.</summary>
    /// <param name="entry">The existing selected source row.</param><param name="request">Captured preparation options.</param>
    private void RefreshModelThumbnail(ModelEntry entry, ModelPreviewRequest request)
    {
        if (!_tiles.TryGetValue(entry, out var previous) || previous.Reference == request) return;
        var next = new ModelThumbnailTile(entry, request, ThumbnailText);
        next.RefreshMetadata(ThumbnailStrings);
        _tiles[entry] = next;
        var index = _visibleTiles.IndexOf(previous);
        if (index < 0) return;
        _updatingModelProjection = true;
        try
        {
            _visibleTiles[index] = next;
            if (ReferenceEquals(_selectedRow, entry)) ModelList.SelectedItem = next;
        }
        finally { _updatingModelProjection = false; }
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

    private void ApplyFilter()
    {
        var filter = SearchToolbar.Query;
        _visible.Clear();

        foreach (var entry in _all)
        {
            if (entry is ContainerEntry { IsExpanded: true } container)
            {
                var children = LoadChildren(container);
                var parentMatches = MatchesModelFilter(entry, filter);
                var matches = parentMatches ? children : children.Where(child => MatchesModelFilter(child, filter)).ToList();
                if (!parentMatches && matches.Count == 0) continue;
                _visible.Add(entry);
                foreach (var child in matches) _visible.Add(child);
            }
            else if (MatchesModelFilter(entry, filter)) _visible.Add(entry);
        }
    }

    /// <summary>Searches the available row metadata without reading or expanding previously unopened sources.</summary>
    /// <param name="row">The already indexed model or container.</param><param name="query">The user's visibility-only query.</param>
    /// <returns>Whether a name, path, format summary or known source identifier matches.</returns>
    private static bool MatchesModelFilter(ListRow row, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        if (row.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Summary.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return row switch
        {
            ModelEntry model => model.Path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (model.EngineClass?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (model.ChunkId >= 0 && model.ChunkId.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal)),
            ContainerEntry container => container.Path.Contains(query, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>Splices a container's shapes in below it, or takes them back out.</summary>
    private void ToggleContainer(ContainerEntry container)
    {
        var index = _visible.IndexOf(container);
        if (index < 0)
        {
            return;
        }

        if (container.IsExpanded)
        {
            while (index + 1 < _visible.Count && _visible[index + 1] is ModelEntry { IsChild: true })
            {
                _visible.RemoveAt(index + 1);
            }

            container.IsExpanded = false;
            return;
        }

        var children = LoadChildren(container);
        for (var i = 0; i < children.Count; i++)
        {
            _visible.Insert(index + 1 + i, children[i]);
        }

        container.IsExpanded = true;
    }

    /// <summary>Refreshes the selected model and keeps any failure attached to the admitted request.</summary>
    /// <param name="sender">The selection or preview option control.</param><param name="e">The native control event.</param>
    private async void ModelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingModelProjection || _disposed) return;
        _selectedRow = (ModelList.SelectedItem as ModelThumbnailTile)?.Row;
        if (_selectingModelSource) return;
        IWindowWorkflowServices? status = null;
        try
        {
            status = CaptureSelectionStatus();
            if (SelectedRow is ContainerEntry container)
            {
                // A container is a heading, not something to preview.
                ToggleContainer(container);
                SelectedRow = null;
                return;
            }

            PopulateAnimations();
            var preview = ShowSelectedAsync();
            status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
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
                var preview = ShowSelectedAsync();
                status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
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
                var preview = ShowSelectedAsync();
                status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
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
        if (DetailsPane is null || ExportPane is null)
        {
            return;
        }

        var details = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = details ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Fills the animation selector without inferring a Granny clip from nearby files.</summary>
    /// <param name="selectExplicit">Whether the second option is selected after an explicit clip choice.</param>
    /// <remarks>Language changes update retained option captions without refilling or selecting an animation.</remarks>
    private void PopulateAnimations(bool selectExplicit = false)
    {
        var entry = SelectedRow as ModelEntry;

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
                AddAnimationOption("Models.Animation.BindPose");
                if (entry.Source == ModelSource.Granny1 && entry.HasOwnAnimation)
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
        UiText.Bind(AnimationNote, TextBlock.TextProperty, "Models.Animation.ChooseNote");
        AnimationNote.Visibility = showGranny ? Visibility.Visible : Visibility.Collapsed;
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

    /// <summary>Refreshes the selected model and keeps any failure attached to the admitted request.</summary>
    /// <param name="sender">The selection or preview option control.</param><param name="e">The native control event.</param>
    private async void ChooseAnimation_Click(object sender, RoutedEventArgs e)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (SelectedRow is not ModelEntry { Source: ModelSource.Granny1 or ModelSource.Granny2 } entry)
            {
                return;
            }

            status = CaptureSelectionStatus();
            var filePath = await Workflow.Window.PickFileAsync(entry.Source == ModelSource.Granny1
                ? GrnAnimationFileExtensions : Gr2AnimationFileExtensions);
            if (filePath is null || _disposed || Workflow.IsClosing || !ReferenceEquals(SelectedRow, entry))
            {
                return;
            }

            if (GrannyModelLoader.Inspect(filePath).IsGranny2 != (entry.Source == ModelSource.Granny2))
            {
                throw new InvalidDataException("The animation must use the same Granny generation as the selected model.");
            }

            entry.ExplicitAnimationPath = filePath;
            PopulateAnimations(selectExplicit: true);
            var preview = ShowSelectedAsync();
            status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
            await preview;
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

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
            var preview = ShowSelectedAsync();
            status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
            await preview;
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Tracks actual conversion tasks so native window shutdown can drain their source leases.</summary>
    /// <param name="propagateFailure">Only the initial developer-route fixture rethrows load failures to ordered startup cleanup.</param>
    private Task ShowSelectedAsync(bool propagateFailure = false)
    {
        return TrackPreview(completion => ShowSelectedCoreAsync(propagateFailure, completion));
    }

    /// <summary>Publishes lifetime ownership before invoking preview or export callbacks that may synchronously raise further events.</summary>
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
    /// <param name="completion">The published task used by shutdown and dependent fallback.</param>
    /// <returns>Completion of task-state transfer and pending-set removal.</returns>
    private async Task CompletePreviewAsync(Func<Task, Task> start, TaskCompletionSource completion)
    {
        try { await start(completion.Task); completion.TrySetResult(); }
        catch (OperationCanceledException exception) { completion.TrySetCanceled(exception.CancellationToken); }
        catch (Exception exception) { completion.TrySetException(exception); }
        finally { _pendingPreviews.Remove(completion.Task); }
    }

    /// <summary>Observes an event-started task without an async-void exception or unowned rendering operation.</summary>
    /// <param name="task">Already tracked complete preview operation.</param><param name="owner">Captured selection diagnostic authority.</param>
    /// <param name="status">Previously admitted authority, or a synchronous capture of the supplied preview owner.</param>
    private void ObserveDeferredPreview(Task task, CancellationTokenSource? owner, IWindowWorkflowServices? status = null)
    {
        status ??= CapturePreviewStatus(owner);
        _ = TrackPreview(_ => ReportDeferredPreviewAsync(task, owner, status));
    }

    /// <summary>Reports deferred failures after their owned tasks drain; source cancellation remains an ordinary outcome.</summary>
    /// <param name="task">Already tracked operation.</param><param name="owner">Original selection diagnostic authority.</param>
    /// <returns>Completion of diagnostic observation; reporting failures are retained for shutdown.</returns>
    /// <param name="status">Authority captured when the deferred work was admitted.</param>
    private async Task ReportDeferredPreviewAsync(Task task, CancellationTokenSource? owner, IWindowWorkflowServices status)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            WritePreviewDiagnostic(exception);
            if (!_disposed && owner is not null && !owner.IsCancellationRequested &&
                ReferenceEquals(Volatile.Read(ref _previewCts), owner))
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

    /// <summary>Transfers one exact presenter failure to the current selection's tracked fallback callback.</summary>
    /// <param name="document">Original prepared model.</param><param name="snapshot">Original retained source.</param>
    /// <param name="request">Exact shared native request.</param><param name="failure">Observed presentation failure.</param>
    private void OnNativePresentationFailed(ModelDocument document, BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (_disposed || _nativeFailureFallback is not { } fallback) return;
        var owner = Volatile.Read(ref _previewCts);
        ObserveDeferredPreview(TrackPreview(_ => fallback(document, snapshot, request, failure)), owner);
    }

    /// <summary>Prepares one current selection for native admission, retaining its exact Explore snapshot through any deferred fallback conversion.</summary>
    /// <param name="propagateFailure">Whether invalid or unreadable fixture data must fail developer-route startup after resetting preview output.</param>
    /// <param name="completion">This selection's complete tracked lifetime, awaited by any delayed native failure fallback.</param>
    private async Task ShowSelectedCoreAsync(bool propagateFailure, Task completion)
    {
        if (_disposed) return;
        if (SelectedRow is not ModelEntry entry)
        {
            CancelPreview();
            UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
            DetailsFacts.Children.Clear();
            DetailsNote.Visibility = Visibility.Collapsed;
            await ClearPreviewAndExportAsync();
            return;
        }

        // Publish the replacement before cancelling, so a newer selection cannot be overwritten by
        // an older one resuming from its await.
        await using var sourceLease = _modelRoot is not null ? _folder?.AcquireCurrent() : null;
        if (_modelRoot is not null && (sourceLease is null ||
            sourceLease.Snapshot.CancellationToken != _modelSourceCancellation)) return;
        var cts = sourceLease is null ? new CancellationTokenSource() :
            CancellationTokenSource.CreateLinkedTokenSource(sourceLease.Snapshot.CancellationToken);
        var token = cts.Token;
        var previous = Interlocked.Exchange(ref _previewCts, cts);
        var status = CapturePreviewStatus(cts);

        // Clear every artifact from the prior selection before cancellation or viewer setup can
        // yield. In particular, an export click during conversion must never receive the old GLB.
        var clearTask = ClearPreviewAndExportAsync();
        UiText.SetValue(DetailsName, TextBlock.TextProperty, entry.DisplayName);
        DetailsFacts.Children.Clear();
        DetailsNote.Visibility = Visibility.Collapsed;
        ModelViewer.SetLoading(true);
        ModelViewer.SetInfoResource("Viewer.ConvertingModel", entry.DisplayName);

        if (previous is not null)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        await clearTask;
        if (token.IsCancellationRequested || !ReferenceEquals(Volatile.Read(ref _previewCts), cts))
        {
            return;
        }

        var textures = _textures;
        var grannyTextures = _grannyTextures;
        var companions = _companions;
        var includeCollision = CollisionCheckBox.IsChecked == true;

        // A character's list holds every animation; the selector says which file to load.
        var path = entry.Path;
        if (entry.AnimationPaths.Count > 1 && AnimationCombo.SelectedIndex >= 0 &&
            AnimationCombo.SelectedIndex < entry.AnimationPaths.Count)
        {
            path = entry.AnimationPaths[AnimationCombo.SelectedIndex];
        }

        var animationOption = (AnimationCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var animateOwnAnimation = entry.Source == ModelSource.Granny1 && animationOption == "Models.Animation.Own";
        var animationPath = entry.Source is ModelSource.Granny1 or ModelSource.Granny2 &&
                            animationOption == "Models.Animation.Clip"
            ? entry.ExplicitAnimationPath
            : null;

        RefreshModelThumbnail(entry, new ModelPreviewRequest(entry.Source, path, entry.DisplayName,
            entry.ChunkId, includeCollision, animateOwnAnimation, animationPath));

        _lastStem = entry.Source == ModelSource.Ase
            ? Path.GetFileNameWithoutExtension(path)
            : entry.DisplayName;
        var textureSourcePath = entry.Source == ModelSource.Ase ? path : entry.Path;
        _lastTextureRelativeSource = GrannyExportLayout.RelativeSourcePath(
            textureSourcePath, _modelRoot);
        if (entry.Source == ModelSource.Shape)
        {
            var parent = Path.GetDirectoryName(_lastTextureRelativeSource);
            var fileName =
                $"{Path.GetFileNameWithoutExtension(_lastTextureRelativeSource)}-shape-" +
                $"{entry.ChunkId.ToString(CultureInfo.InvariantCulture)}" +
                Path.GetExtension(_lastTextureRelativeSource);
            _lastTextureRelativeSource = string.IsNullOrEmpty(parent)
                ? fileName
                : Path.Combine(parent, fileName);
        }

        try
        {
            var result = await Task.Run(
                () => Prepare(
                    entry,
                    path,
                    includeCollision,
                    textures,
                    grannyTextures,
                    companions,
                    animateOwnAnimation,
                    animationPath, cancellationToken: token),
                token);

            if (token.IsCancellationRequested || !ReferenceEquals(Volatile.Read(ref _previewCts), cts))
            {
                return;
            }

            ModelViewer.SetLoading(false);
            _lastPreparation = result;
            _lastDocument = result.Document;
            SetExportEnabled(result.HasContent);
            UpdateDetails(entry, path, result);

            // ASE animation choices are separate source files, unlike Granny 2 where the selected
            // clip is an explicit option applied to the model. Point P/capture at what was actually
            // converted so the copied command reproduces the preview.
            var captureSource = entry.Source == ModelSource.Ase ? path : entry.Path;
            ModelViewer.CaptureSource = captureSource;
            string? captureOptions;
            if (entry.Source == ModelSource.Shape)
            {
                captureOptions = $"--shape-id {entry.ChunkId.ToString(CultureInfo.InvariantCulture)}";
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
                captureOptions = null;
            }

            ModelViewer.CaptureOptions = captureOptions;
            if (result.SharedScene is { } importedScene && _nativePresenter is not null)
            {
                _nativeFailureFallback = null;
                NativeModelHost.Visibility = Visibility.Visible;
                ModelViewer.Visibility = Visibility.Collapsed;
                var adopted = await _nativePresenter.TryShowAsync(importedScene, sourceLease?.Snapshot,
                    new NativeCaptureCommand(captureSource, captureOptions), token);
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(Volatile.Read(ref _previewCts), cts)) return;
                if (adopted)
                {
                    _nativePresenter.SetPresentationActive(_presentationActive && Visibility == Visibility.Visible);
                    status.SetStatusResource("NativeModels.Loaded", entry.DisplayName);
                    return;
                }
                // A real native resource failure is not a capability fallback and must remain visible.
                if (_nativePresenter.ImportedUnsupportedReason is not { } unsupported)
                    throw new InvalidDataException("The native renderer could not prepare the imported GLB. See diagnostics for the native failure.");
                _parityTrace?.Record("native-fallback", new { reason = unsupported, source = "glb-admission" });
                await ShowPreparedBrowserAsync(result, entry, path, cts, sourceLease?.Snapshot, propagateFailure, status, token);
                return;
            }
            if (_nativePresenter is not null && result.Document is { } nativeDocument)
            {
                var snapshot = sourceLease?.Snapshot;
                _nativeFailureFallback = (failedDocument, failedSource, request, failure) =>
                    HandleNativeFailureAsync(result, entry, path, cts, snapshot, completion,
                        failedDocument, failedSource, request, failure, status, token);
                NativeModelHost.Visibility = Visibility.Visible;
                ModelViewer.Visibility = Visibility.Collapsed;
                try
                {
                    if (await _nativePresenter.TryShowAsync(nativeDocument, snapshot,
                            new NativeCaptureCommand(captureSource, captureOptions), token))
                    {
                        token.ThrowIfCancellationRequested();
                        if (!ReferenceEquals(Volatile.Read(ref _previewCts), cts)) return;
                        _nativePresenter.SetPresentationActive(_presentationActive && Visibility == Visibility.Visible);
                        status.SetStatusResource("NativeModels.Loaded", entry.DisplayName);
                        return;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception exception) when (!token.IsCancellationRequested &&
                                                  ReferenceEquals(Volatile.Read(ref _previewCts), cts))
                {
                    _parityTrace?.Record("native-fallback", new { failure = exception.ToString() });
                    // Cleanup failure is observable and must not be hidden by starting another backend.
                    await _nativePresenter.ClearAsync();
                }
                token.ThrowIfCancellationRequested();
                NativeModelHost.Visibility = Visibility.Collapsed;
                ModelViewer.Visibility = Visibility.Visible;
            }
            _nativeFailureFallback = null;
            await ShowPreparedBrowserAsync(result, entry, path, cts, sourceLease?.Snapshot, propagateFailure, status, token);
        }
        catch (OperationCanceledException exception)
        {
            // Actual source/selection cancellation remains an ordinary interactive outcome.
            // An unrelated cancellation cannot silently count as a loaded initial fixture.
            if (propagateFailure && !token.IsCancellationRequested &&
                ReferenceEquals(Volatile.Read(ref _previewCts), cts))
                throw new InvalidOperationException("The initial native fixture load canceled without source or selection cancellation.", exception);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or
                                       IOException or UnauthorizedAccessException)
        {
            if (token.IsCancellationRequested ||
                !ReferenceEquals(Volatile.Read(ref _previewCts), cts))
            {
                return;
            }

            ModelViewer.SetLoading(false);
            if (entry.Source == ModelSource.Glb)
            {
                NativeModelHost.Visibility = Visibility.Collapsed;
                ModelViewer.Visibility = Visibility.Visible;
            }
            ModelViewer.SetError($"{entry.DisplayName}: {ex.Message}");
            ModelViewer.SetInfo("");
            // A native renderer failure does not invalidate an already imported GLB's original export bytes.
            _lastPreparation = entry.Source == ModelSource.Glb ? _lastPreparation : null;
            _lastDocument = null;
            ModelViewer.CaptureSource = null;
            ModelViewer.CaptureOptions = null;
            SetExportEnabled(_lastPreparation?.HasContent == true);
            if (propagateFailure) throw;
        }
    }

    /// <summary>Reports a current imported GLB's native failure without reopening it in a different renderer.</summary>
    /// <param name="scene">The exact imported scene reported by the shared owner.</param>
    /// <param name="snapshot">Its original optional browser source.</param>
    /// <param name="request">The adopted native request identity.</param>
    /// <param name="failure">The actual native render failure.</param>
    private void OnSharedNativePresentationFailed(Slfx77.Multitool.Core.Models.SceneDocument scene,
        BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (_disposed || !ReferenceEquals(_lastPreparation?.SharedScene, scene) ||
            _nativePresenter?.IsCurrent(scene, snapshot, request) != true) return;
        WritePreviewDiagnostic(failure);
        Workflow.Window.ReportFailure(nameof(ModelsTab), failure);
    }

    /// <summary>Checks source, selected row, preparation and cancellation identity before any deferred publication.</summary>
    /// <param name="result">Captured prepared model.</param><param name="entry">Captured selected row.</param>
    /// <param name="cts">Exact selection cancellation owner.</param><param name="token">Captured linked token.</param>
    /// <param name="snapshot">Exact source snapshot, or null for direct standalone inputs.</param>
    /// <returns>Whether this preparation still belongs to the current live selection.</returns>
    private bool IsCurrentPreparation(ModelPreviewPreparation result, ModelEntry entry, CancellationTokenSource cts,
        CancellationToken token, BrowserSnapshot? snapshot) =>
        !_disposed && !token.IsCancellationRequested && ReferenceEquals(Volatile.Read(ref _previewCts), cts) &&
        ReferenceEquals(_lastPreparation, result) && ReferenceEquals(SelectedRow, entry) &&
        (snapshot is null || (_folder?.IsCurrent(snapshot) == true && snapshot.CancellationToken == _modelSourceCancellation));

    /// <summary>Retains the failed source while draining initial adoption and retiring native ownership before fallback.</summary>
    /// <param name="result">Already prepared model, reused without parsing.</param><param name="entry">Original selected row.</param>
    /// <param name="path">Original selected model/clip path.</param><param name="cts">Original selection owner.</param>
    /// <param name="token">Original linked selection/source token.</param><param name="snapshot">Original source snapshot.</param>
    /// <param name="initialCompletion">Complete initial adoption task, including its lease release.</param>
    /// <param name="failedDocument">Document reported by the native presenter.</param><param name="failedSource">Reported source.</param>
    /// <param name="request">Reported exact native request.</param><param name="failure">Observed native failure.</param>
    /// <returns>Full fallback or deferred-inactive completion, including release of its fresh source lease.</returns>
    /// <param name="status">The original preview status authority retained through native fallback and inactive deferral.</param>
    private async Task HandleNativeFailureAsync(ModelPreviewPreparation result, ModelEntry entry, string path,
        CancellationTokenSource cts, BrowserSnapshot? snapshot, Task initialCompletion,
        ModelDocument failedDocument, BrowserSnapshot? failedSource, long request, Exception failure,
        IWindowWorkflowServices status, CancellationToken token)
    {
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot) ||
            !ReferenceEquals(result.Document, failedDocument) || !ReferenceEquals(snapshot, failedSource) ||
            _nativePresenter?.IsCurrent(failedDocument, snapshot, request) != true) return;
        await using var lease = snapshot?.AcquireLease();
        try { await initialCompletion; }
        catch (Exception) { return; } // Initial failure already belongs to the existing selection diagnostic boundary.
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot) ||
            _nativePresenter?.IsCurrent(failedDocument, snapshot, request) != true) return;
        _nativeFailureFallback = null;
        WritePreviewDiagnostic(failure);
        await _nativePresenter.ClearAsync();
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot)) return;
        await ShowPreparedBrowserAsync(result, entry, path, cts, snapshot, propagateFailure: false, status, token);
    }

    /// <summary>Reacquires the exact still-current source when an inactive pane later resumes its prepared fallback.</summary>
    /// <param name="result">Retained prepared output.</param><param name="entry">Original row.</param><param name="path">Original source/clip path.</param>
    /// <param name="cts">Original selection owner.</param><param name="token">Captured linked token.</param>
    /// <param name="snapshot">Captured source, or null for an explicitly opened standalone model.</param>
    /// <param name="propagateFailure">Whether missing geometry is a developer-route failure.</param>
    /// <returns>The resumed presentation and its source-lease cleanup.</returns>
    /// <param name="status">The original preview status authority retained through native fallback and inactive deferral.</param>
    private async Task ResumePreparedBrowserAsync(ModelPreviewPreparation result, ModelEntry entry, string path,
        CancellationTokenSource cts, BrowserSnapshot? snapshot, bool propagateFailure, IWindowWorkflowServices status, CancellationToken token)
    {
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot)) return;
        await using var lease = snapshot?.AcquireLease();
        await ShowPreparedBrowserAsync(result, entry, path, cts, snapshot, propagateFailure, status, token);
    }

    /// <summary>Publishes a prepared browser fallback only while its pane is active, preserving source and request guards.</summary>
    /// <param name="result">Prepared document or direct GLB.</param><param name="entry">Exact selected row.</param>
    /// <param name="path">Captured source/clip path.</param><param name="cts">Original selection owner.</param>
    /// <param name="token">Captured linked token.</param><param name="snapshot">Caller-leased original source, when present.</param>
    /// <param name="propagateFailure">Whether missing geometry should fail explicit parity startup.</param>
    /// <returns>Completed loading or inactive deferral; the caller retains its lease throughout.</returns>
    /// <param name="status">The original preview status authority retained through native fallback and inactive deferral.</param>
    private async Task ShowPreparedBrowserAsync(ModelPreviewPreparation result, ModelEntry entry, string path,
        CancellationTokenSource cts, BrowserSnapshot? snapshot, bool propagateFailure, IWindowWorkflowServices status, CancellationToken token)
    {
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot)) return;
        Func<Task> resume = () => ResumePreparedBrowserAsync(result, entry, path, cts, snapshot, propagateFailure, status, token);
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        var (glb, triangles) = await Task.Run(() => result.GetGlb(token), token);
        token.ThrowIfCancellationRequested();
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot)) return;
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        NativeModelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        SetExportEnabled(glb is not null);
        UpdateDetails(entry, path, result);
        if (glb is null)
        {
            var reason = $"{entry.DisplayName} has no drawable geometry.";
            ModelViewer.CaptureSource = null;
            ModelViewer.CaptureOptions = null;
            ModelViewer.SetError(reason);
            ModelViewer.SetInfo("");
            await ModelViewer.ClearAsync(reason);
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
        if (!IsCurrentPreparation(result, entry, cts, token, snapshot)) return;
        if (!_presentationActive) { _resumeBrowserPreview = resume; return; }
        var serial = ++_browserFallbackSerial;
        _browserFallbackLoading = true;
        _resumeBrowserPreview = resume;
        try { await ModelViewer.LoadGlbAsync(glb, isLevel: false, preserveCamera: false, status: status); }
        finally { if (serial == _browserFallbackSerial) _browserFallbackLoading = false; }
        if (serial != _browserFallbackSerial || !IsCurrentPreparation(result, entry, cts, token, snapshot)) return;
        if (!_presentationActive) return;
        _resumeBrowserPreview = null;
        status.SetStatusResource("Status.ModelsTabxaml.5", entry.DisplayName);
    }

    /// <summary>
    ///     Describes what was loaded, including the ways the shipped data falls short — an authoring
    ///     file nothing references, or a source for which no texture could be resolved.
    /// </summary>
    /// <param name="entry">Selected model identity.</param><param name="path">Selected model or ASE clip path.</param>
    /// <param name="result">Prepared data and available triangle metadata, independent of GLB availability.</param>
    private void UpdateDetails(ModelEntry entry, string path, ModelPreviewPreparation result)
    {
        UiText.SetValue(DetailsName, TextBlock.TextProperty, entry.DisplayName);
        DetailsFacts.Children.Clear();

        switch (entry.Source)
        {
            case ModelSource.Ase:
                Fact("ModelFact.File", Path.GetFileName(path));
                Fact("ModelFact.Engineclass", entry.EngineClass ?? "none — nothing in the game loads this file");
                break;
            case ModelSource.Shape:
                Fact("ModelFact.Container", Path.GetFileName(entry.Path));
                Fact("ModelFact.Chunk", entry.ChunkId.ToString(CultureInfo.InvariantCulture));
                break;
            case ModelSource.Granny1:
                Fact("ModelFact.File", Path.GetFileName(entry.Path));
                Fact("ModelFact.Format", "Granny 1");
                var grnAnimation = (AnimationCombo.SelectedItem as ComboBoxItem)?.Tag as string == "Models.Animation.Own"
                    ? "own file" : "bind pose";
                if (result.Document?.AnimationSourceIdentity is { } grnClip)
                    grnAnimation = Path.GetFileName(grnClip);
                Fact("ModelFact.Animation", grnAnimation);
                break;
            case ModelSource.Granny2:
                Fact("ModelFact.File", Path.GetFileName(entry.Path));
                Fact("ModelFact.Format", "Granny 2");
                Fact(
                    "ModelFact.Animation",
                    AnimationCombo.SelectedIndex == 1 && entry.ExplicitAnimationPath is { } clipPath
                        ? Path.GetFileName(clipPath)
                        : "bind pose");
                break;
            case ModelSource.Glb:
                Fact("ModelFact.File", Path.GetFileName(entry.Path));
                Fact("ModelFact.Format", "glTF binary (loaded directly)");
                break;
        }

        Fact("ModelFact.Triangles", result.Triangles.ToString("N0", CultureInfo.InvariantCulture));
        if (result.Document is { } document)
        {
            Fact("ModelFact.Textures", document.Textures.Count.ToString(CultureInfo.InvariantCulture));
            if (entry.Source is ModelSource.Granny1 or ModelSource.Granny2)
            {
                Fact(
                    "ModelFact.Bones",
                    document.Skins.Sum(skin => skin.JointNodeIndices.Length)
                        .ToString(CultureInfo.InvariantCulture));
                Fact(
                    "ModelFact.Clips",
                    document.SkeletalAnimations.Count.ToString(CultureInfo.InvariantCulture));
            }
        }
        else if (result.SharedScene is { } importedScene)
        {
            Fact("ModelFact.Textures", importedScene.Images.Count.ToString(CultureInfo.InvariantCulture));
            Fact("ModelFact.Clips", importedScene.Animations.Count.ToString(CultureInfo.InvariantCulture));
            Fact("ModelFact.Bones", importedScene.Skins.Sum(skin => skin.JointNodeIndices.Count).ToString(CultureInfo.InvariantCulture));
        }

        if (result.Frames > 1)
        {
            Fact("ModelFact.Frames", result.Frames.ToString(CultureInfo.InvariantCulture));
        }

        var notes = new List<string>();
        if (entry.Source == ModelSource.Ase && entry.EngineClass is null)
        {
            notes.Add("Nothing in the game references this file; it is left over from authoring.");
        }

        if (result.Document is { Textures.Count: 0 })
        {
            notes.Add(entry.Source switch
            {
                ModelSource.Ase =>
                    "No game texture was resolved for this ASE surface; any authored texture " +
                    "coordinates are preserved.",
                ModelSource.Shape =>
                    "This OMT shape did not yield a decodable texture; any authored texture " +
                    "coordinates are preserved.",
                ModelSource.Granny1 =>
                    "No decodable internal or external texture was resolved for this Granny 1 " +
                    "model; any authored texture coordinates are preserved.",
                ModelSource.Granny2 =>
                    "No decodable internal or external texture was resolved for this Granny 2 " +
                    "model; any authored texture coordinates are preserved.",
                _ => "No decoded texture was attached to this model."
            });
        }

        if (entry.Source == ModelSource.Glb)
        {
            var unsupported = result.NativeUnsupportedReason ??
                (ReferenceEquals(_lastPreparation, result) ? _nativePresenter?.ImportedUnsupportedReason : null);
            if (unsupported is not null)
                UiText.Bind(DetailsNote, TextBlock.TextProperty, "NativeModels.GlbUnsupported", unsupported);
            else
                UiText.Bind(DetailsNote, TextBlock.TextProperty, "NativeModels.GlbDirect");
            DetailsNote.Visibility = Visibility.Visible;
            return;
        }

        DetailsNote.Text = string.Join(" ", notes);
        DetailsNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        return;

        // The label key is authored UI text; the value retains its source identity.
        void Fact(string labelKey, string value)
        {
            var text = new TextBlock
            {
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                TextWrapping = TextWrapping.Wrap
            };
            UiText.Bind(text, TextBlock.TextProperty, labelKey, value);
            DetailsFacts.Children.Add(text);
        }
    }

    private void SetExportEnabled(bool enabled)
    {
        ExportGlbButton.IsEnabled = enabled;
        ExportTexturesButton.IsEnabled = enabled && _lastDocument is { Textures.Count: > 0 };
    }

    /// <summary>Runs the existing parser, companion and animation preparation without requiring a GLB writer.</summary>
    /// <param name="entry">Captured selected model identity and options.</param><param name="path">Selected model or ASE clip path.</param>
    /// <param name="includeCollision">Whether the OMT shape includes collision geometry.</param>
    /// <param name="textures">Source-bound game texture resolver used during preparation.</param>
    /// <param name="grannyTextures">Source-bound Granny texture resolver used during preparation.</param>
    /// <param name="companions">Captured ASE companion index.</param><param name="animateOwnAnimation">Selected Granny 1 animation flag.</param>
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
            entry.ChunkId, includeCollision, animateOwnAnimation, animationPath, prepareNativeGlb),
            textures, grannyTextures, companions, cancellationToken);

    /// <summary>Registers an independent export before its picker or writer starts, retaining it through window shutdown.</summary>
    /// <param name="export">Captures the selected content synchronously before its first await.</param>
    /// <remarks>Source or preview replacement does not cancel an accepted export. The mounted window drains its complete task.</remarks>
    private void BeginExport(Func<IWindowWorkflowServices, Task> export)
    {
        if (_disposed) return;
        var status = Workflow.CaptureStatus(() => !_disposed);
        ObserveDeferredPreview(TrackPreview(_ => export(status)), Volatile.Read(ref _previewCts), status);
    }

    /// <summary>Starts a retained GLB export of the current prepared selection.</summary>
    /// <param name="sender">Export button.</param><param name="e">Click event.</param>
    private void ExportGlb_Click(object sender, RoutedEventArgs e) => BeginExport(ExportGlbAsync);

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

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var target = ArchiveExtractionPath.Resolve(folder, stem + ".glb");
            var request = new ModelExportRequest(preparation, Path.GetDirectoryName(target)!,
                Path.GetFileNameWithoutExtension(target));
            await RunModelExportAsync([new ModelExportJobRequest(request)]);
        }
        catch (Exception ex)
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
            if (_lastDocument is not { } document || document.Textures.Count == 0)
            {
                return;
            }

            var relativeSource = _lastTextureRelativeSource;
            var textures = GrannyTextureExporter.FromDocument(document);

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var failures = new List<Exception>();
            var requests = textures.Select(texture =>
            {
                var request = new ModelTextureExportRequest(texture, folder, relativeSource);
                return new ModelExportJobRequest(request, failure => failures.Add(new IOException(
                    $"Texture {texture.Ordinal} from '{relativeSource}' failed: {failure.Message}", failure)));
            }).ToArray();
            try { await RunModelExportAsync(requests); }
            finally
            {
                foreach (var failure in failures) Report(failure, status);
            }
        }
        catch (Exception ex)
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
        try
        {
            await using var sourceLease = _modelRoot is not null ? _folder?.AcquireCurrent() : null;
            if (_modelRoot is not null && (sourceLease is null ||
                sourceLease.Snapshot.CancellationToken != _modelSourceCancellation)) return;
            var models = _all.OfType<ModelEntry>().ToList();
            var modelRoot = _modelRoot;
            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var plans = GrannyExportLayout.PlanSources(
                models.Select(model => model.Path), modelRoot);
            var relativeSources = plans.ToDictionary(
                plan => plan.SourcePath,
                plan => plan.RelativeSourcePath,
                StringComparer.Ordinal);

            var failures = new List<Exception>();
            var sourceContext = new ModelExportSourceContext(modelRoot);
            var requests = models.Select(model =>
            {
                var relative = relativeSources[model.Path];
                var target = GrannyExportLayout.ModelPath(folder, relative);
                var source = new ModelPreviewRequest(model.Source, model.Path, model.DisplayName,
                    model.ChunkId, PrepareNativeGlb: false);
                var request = new ModelExportRequest(source, modelRoot, Path.GetDirectoryName(target)!,
                    Path.GetFileNameWithoutExtension(target), sourceContext);
                return new ModelExportJobRequest(request, failure => failures.Add(
                    new IOException($"Export failed for '{relative}': {failure.Message}", failure)));
            }).ToArray();
            try { await RunModelExportAsync(requests); }
            finally
            {
                // Worker observations are complete before the native status service is used.
                foreach (var failure in failures) Report(failure, status);
            }
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Admits captured model exports to the existing shared progress, cancellation and retirement owner.</summary>
    /// <param name="requests">The ordered input snapshot, whose caller retains any source lease through this await.</param>
    /// <returns>Completion after all admitted work retires and unexpected processing or presentation failures are observed.</returns>
    private async Task RunModelExportAsync(IEnumerable<ModelExportJobRequest> requests)
    {
        var export = _export ?? throw new InvalidOperationException("The model export presenter is not bound to a window.");
        var presentation = await export.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(requests),
            cancellationToken: CancellationToken.None);
        presentation.ThrowIfUnreportedFailure();
    }

    /// <summary>Requests export cancellation without releasing prepared input or source leases before work retires.</summary>
    /// <param name="sender">The native cancel command.</param><param name="e">The click event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    /// <summary>Chooses an export directory without replacing the Explore source.</summary>
    /// <returns>The selected path, or null on dismissal or after this owner starts closing.</returns>
    private async Task<string?> PickFolderAsync()
    {
        var folder = await Workflow.Window.PickFolderAsync();
        return _disposed || Workflow.IsClosing ? null : folder;
    }

    private sealed record ModelScanResult(
        string Root,
        List<ListRow> Entries,
        AseCompanionIndex? Companions);

}
