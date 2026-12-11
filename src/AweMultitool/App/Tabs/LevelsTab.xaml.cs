using System.Runtime.ExceptionServices;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.WinUI.Workflows;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using System.Globalization;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Presentation.Maps;
using AweMultitool.Core.Presentation.Levels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AweMultitool;

/// <summary>
///     Lists the game's level containers and previews the selected one in the 3D viewer.
/// </summary>
public sealed partial class LevelsTab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    /// <summary>
    ///     Jimmy's eye height in world units. Calibrated against the shipped art: a car measures 248
    ///     units tall and a house 1200, putting the scale near 165 units per meter.
    /// </summary>
    private const double WalkEyeHeight = 200;

    private readonly BrowserFilterController<LevelEntry> _levelFilter = new(LevelBrowserCatalog.SearchFields);
    private readonly BrowserTypeFilterSelection _levelTypes = new();
    private readonly LevelLayerSelection _layerChoices = new();
    private IReadOnlyList<LevelEntry> _levels = [];
    private LevelEntry? _selectedLevel;
    private bool _updatingLevelProjection;

    /// <summary>The retained preview identity, independent of whether search currently shows its native row.</summary>
    private LevelEntry? SelectedLevel
    {
        get => _selectedLevel;
        set
        {
            _selectedLevel = value;
            SynchronizeVisibleSelection();
            if (_constructed && !_disposed) RefreshLevelExportAvailability();
        }
    }
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private IWindowWorkflowServices? _catalogStatus;
    private readonly LatestOnlyJob _previewJobs = new(1);
    private readonly RetainedAsyncDisposal _auxiliarySourceCleanup = new();
    private long _previewRevision;
    private long _activePreviewRevision;
    private CancellationToken _catalogSourceCancellation;
    private readonly HashSet<Task> _pendingPreviews = [];
    private readonly List<Exception> _diagnosticFailures = [];
    private NativeModelPresenter? _nativePresenter;
    private Task? _disposeTask;
    private Task _clearingPreview = Task.CompletedTask;
    private LevelEntry? _presentedEntry;
    private NativeSceneCameraState? _recompositionCamera;
    private bool _selectingLevel;
    private bool _presentationActive = true;
    private Func<object, BrowserSnapshot?, long, Exception, Task>? _nativeFailureHandler;
    private Func<Task>? _resumeBrowserPreview;
    private long _browserLoadSerial;
    private bool _browserLoading;

    /// <summary>Reports native retirement before the containing window releases its shared graphics owner.</summary>
    internal bool NativeResourcesRetired { get; private set; }

    /// <summary>
    ///     Raised while the story picker is being refilled for a new level, whose selection events
    ///     must not rebuild the scene the refill was triggered by.
    /// </summary>
    private bool _refillingStory;

    /// <summary>Creates the retained shared browser projection and existing level presentation.</summary>
    public LevelsTab()
    {
        _levelExportActions = new(RefreshLevelExportAvailability, RefreshLevelExportAvailability, ReportLevelExportCommandFailure);
        _levelDestinationActions = new(static () => { }, static () => { }, ReportLevelExportCommandFailure);
        InitializeComponent();
        _levelTypes.ReplaceOptions(LevelBrowserCatalog.CreateTypeFilterOptions(_levels));
        _levelTypes.Changed += OnLevelTypesChanged;
        LevelList.ItemsSource = _levelFilter.VisibleItems;
        SearchToolbar.SearchChanged += LevelSearch_Changed;
        LevelLayers.UserSelectionChanged += Layers_Changed;
        Loaded += OnLoaded;
        _constructed = true;
        UpdateLayerAvailability(null);
    }

    /// <summary>Binds the existing window and shared two-column workspace without replacing the scene or its viewer.</summary>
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
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, context.Window.Localization);
        ModelViewer.BindWindowServices(context.Window);
        _workflowContext = context;
        SearchToolbar.InitializeSearch(context.Window.Localization);
        LevelTypeFilters.Initialize(_levelTypes, context.Window.Localization, "Levels.Filter.Kinds");
        LevelLayers.LayerAutomationIdPrefix = "Levels.Layers.";
        LevelLayers.Initialize(_layerChoices.Selection, context.Window.Localization, "Levels.Layers");
        context.Workspace.Changed += OnSourceChanged;
        Workspace.Initialize(context.Window.Localization, "Gui.LevelsTab.Levels.Text",
            "Gui.ModelsTab.DetailsPanelItem.Text", "Levels");
        Workspace.InspectorPanel.SetCollapsed(true);
        InitializeLevelExport(context);
    }

    /// <summary>The selected invariant story gate, or <see langword="null" /> for the whole story.</summary>
    /// <remarks>Localized captions never determine the level's population or exported options.</remarks>
    private int? SelectedStoryProgress =>
        StoryCombo.SelectedItem is ComboBoxItem { Tag: int progress } ? progress : null;

    /// <summary>Attaches the existing source binding once for the live level pane.</summary>
    /// <param name="sender">The mounted Levels pane.</param>
    /// <param name="e">The initial loaded notification; retired panes do not acquire owners.</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            EnsureFolderBinding();
            _folder!.Sync();
        }
        catch (OperationCanceledException) { /* Replaced source or selection. */ }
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
        Console.WriteLine($"[AweMultitool] LevelsTab: {ex}");
        status?.SetStatusResource("Status.LevelsTabxaml.1", ex.Message);
    }

    /// <summary>Captures the published catalog and selected row before preview preparation or story discovery yields.</summary>
    /// <returns>A publisher retaining the original source and row authority.</returns>
    private IWindowWorkflowServices CaptureSelectionStatus()
    {
        var entry = SelectedLevel;
        var catalog = _catalogStatus ?? Workflow.CaptureStatus(() => false);
        return WindowWorkflowContext.CaptureStatus(catalog,
            () => !_disposed && ReferenceEquals(SelectedLevel, entry));
    }

    /// <summary>Captures the exact preview request without acquiring a new source or cancellation owner.</summary>
    /// <param name="revision">The admitted request revision, or zero when presentation has no owner.</param>
    /// <param name="cancellationToken">The shared retained selection lifetime when preparation has started.</param>
    /// <returns>A publisher invalidated by source, selection or request replacement.</returns>
    private IWindowWorkflowServices CapturePreviewStatus(long revision, CancellationToken cancellationToken)
    {
        var status = CaptureSelectionStatus();
        return WindowWorkflowContext.CaptureStatus(status, () => !_disposed && revision != 0 &&
            Volatile.Read(ref _activePreviewRevision) == revision && !cancellationToken.IsCancellationRequested);
    }

    /// <summary>Creates this pane's source binding once, including explicit startup before its first loaded event.</summary>
    private void EnsureFolderBinding()
    {
        if (_disposed || _folder is not null) return;
        _folder = new SharedFolderBinding(Workflow, this, nameof(LevelsTab),
            path => FolderText.Text = path, LoadLevelsAsync);
    }

    /// <summary>Supplies the window's existing device and services to the shared native scene implementation.</summary>
    /// <param name="graphics">The borrowed window graphics owner.</param>
    /// <param name="trace">Optional trace for an explicitly selected Levels diagnostic route.</param>
    internal void EnableNativePreview(Direct3D12Graphics graphics, Core.Diagnostics.ViewerParityTrace? trace = null)
    {
        if (_nativePresenter is not null) throw new InvalidOperationException("Native Levels was already configured.");
        _nativePresenter = new NativeModelPresenter(NativeLevelHost, graphics, Workflow.Window, trace, OpenInspectedSource);
        _nativePresenter.PresentationFailed += OnNativePresentationFailed;
        _nativePresenter.SharedPresentationFailed += OnNativePresentationFailed;
        _nativePresenter.SetPresentationActive(_presentationActive);
    }

    /// <summary>Opens the picked placement's original node record in the retained native source inspector.</summary>
    /// <param name="document">Shared source facts with the exact picked placement identity.</param>
    /// <param name="cancellationToken">The existing preview lifetime, canceled on selection or source replacement.</param>
    private void OpenInspectedSource(Slfx77.Multitool.Core.Documents.StructuredDocument document,
        CancellationToken cancellationToken)
    {
        if (_disposed || Workflow.IsClosing) return;
        cancellationToken.ThrowIfCancellationRequested();
        PanelSelector.SelectedItem = DetailsPanelItem;
        SourceDetails.SetDocument(document, sourceCancellation: cancellationToken);
        Workspace.InspectorPanel.SetCollapsed(false);
    }

    /// <summary>Stops hidden native/browser playback, retaining the source, camera and deferred fallback.</summary>
    /// <param name="active">Whether the window currently presents this pane.</param>
    /// <returns>The activity transition, observed and drained by the containing window.</returns>
    internal async Task SetPresentationActiveAsync(bool active)
    {
        if (_disposed) return;
        _presentationActive = active;
        SourceDetails.SetPresentationActive(active);
        _nativePresenter?.SetPresentationActive(active && NativeLevelHost.Visibility == Visibility.Visible);
        await ModelViewer.SetPresentationActiveAsync(active && ModelViewer.Visibility == Visibility.Visible);
        if (_disposed || active != _presentationActive) return;
        if (!active && _browserLoading)
        {
            ++_browserLoadSerial;
            _browserLoading = false;
            await ModelViewer.ClearAsync();
        }
        else if (active && _resumeBrowserPreview is { } resume)
        {
            _resumeBrowserPreview = null;
            await resume();
        }
    }

    /// <summary>Invalidates path-backed rows and previews immediately, including while this pane is hidden.</summary>
    /// <param name="sender">The existing window workspace.</param><param name="args">Its source publication notification.</param>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_disposed) return;
        RetireLevelExport();
        _catalogSourceCancellation = default;
        _catalogStatus = null;
        _selectingLevel = true;
        try
        {
            SelectedLevel = null;
            _levels = [];
            _levelFilter.ReplaceItems(_levels);
            _levelTypes.ReplaceOptions(LevelBrowserCatalog.CreateTypeFilterOptions(_levels));
            StoryCombo.Items.Clear();
            StoryCombo.IsEnabled = false;
            UpdateLayerAvailability(null);
        }
        finally { _selectingLevel = false; }
        CancelPreview();
        var clear = ClearPreviewAsync();
        _clearingPreview = clear;
        ObserveDeferred(TrackPreview(_ => clear), Workflow.CaptureStatus(() => !_disposed));
    }

    /// <summary>Cancels the admitted selection and revokes its deferred fallback before any cleanup can yield.</summary>
    private void CancelPreview()
    {
        Interlocked.Exchange(ref _activePreviewRevision, 0);
        _nativeFailureHandler = null;
        _resumeBrowserPreview = null;
        _presentedEntry = null;
        _recompositionCamera = null;
        ++_browserLoadSerial;
        _browserLoading = false;
        _previewJobs.Cancel();
    }

    /// <summary>Retires both backends without initializing the browser or allocating an interchange payload.</summary>
    /// <returns>The complete native and browser clear operations.</returns>
    private Task ClearPreviewAsync()
    {
        SourceDetails.Clear();
        ModelViewer.CaptureSource = null;
        ModelViewer.CaptureOptions = null;
        ModelViewer.SetLoading(false);
        ModelViewer.SetError(null);
        ModelViewer.SetInfo("");
        NativeLevelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        return Task.WhenAll(ModelViewer.ClearAsync(), _nativePresenter?.ClearAsync() ?? Task.CompletedTask);
    }

    /// <summary>Whether catalog ownership, preparation inputs and independent source-lease cleanup have retired.</summary>
    internal bool FolderSourceRetired => _folder?.IsRetired != false &&
        !_previewJobs.HasRetainedInputs && !_auxiliarySourceCleanup.HasPending;

    /// <summary>Explicitly retries retained preparation, independent source leases and catalog cleanup without repeating native teardown.</summary>
    /// <returns>Completion after all three independent owner groups have received their cleanup attempt.</returns>
    /// <exception cref="Exception">One original cleanup fails, or an aggregate preserves all independent failures.</exception>
    internal async ValueTask RetireFolderSourceAsync()
    {
        List<Exception> failures = [];
        try { await _previewJobs.RetryRetainedInputCleanupAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await _auxiliarySourceCleanup.RetryFailedAsync(); }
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
            throw new AggregateException("Levels source cleanup remains incomplete.", failures);
        }
    }

    /// <summary>Publishes asynchronous retirement once so shutdown drains preparation before releasing native owners.</summary>
    /// <returns>The same complete retirement for repeated calls.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        ++_levelExportRevision;
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Settles the published shutdown task even when cleanup fails outside an expected per-owner failure boundary.</summary>
    /// <param name="completion">The shutdown marker published before cancellation or native callbacks can reenter.</param>
    /// <returns>Completion after the public marker receives success, cancellation or the original cleanup failure.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try
        {
            await DisposeCoreAsync();
            completion.TrySetResult();
        }
        catch (OperationCanceledException error) { completion.TrySetCanceled(error.CancellationToken); }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Drains preparation once before retiring catalogs and viewers, retaining failed inputs for explicit source cleanup.</summary>
    /// <returns>Completion of ordered retirement; independent cleanup failures are aggregated.</returns>
    private async Task DisposeCoreAsync()
    {
        List<Exception> failures = [];
        Task exportActions = Task.CompletedTask;
        try { exportActions = _levelExportActions.DisposeAsync().AsTask(); }
        catch (Exception failure) { failures.Add(failure); }
        Task destinationActions = Task.CompletedTask;
        try { destinationActions = _levelDestinationActions.DisposeAsync().AsTask(); }
        catch (Exception failure) { failures.Add(failure); }
        CollectCleanupFailure(() => _levelExport?.Cancel(), failures);
        CollectCleanupFailure(CancelPreview, failures);
        Task previewRetirement = Task.CompletedTask;
        try { previewRetirement = _previewJobs.DisposeAsync().AsTask(); }
        catch (Exception failure) { failures.Add(failure); }
        var actions = Task.WhenAll(exportActions, destinationActions);
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));

        Task exportRetirement = Task.CompletedTask;
        try { exportRetirement = _levelExport?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception failure) { failures.Add(failure); }
        CollectCleanupFailure(() => Loaded -= OnLoaded, failures);
        CollectCleanupFailure(() => SearchToolbar.SearchChanged -= LevelSearch_Changed, failures);
        CollectCleanupFailure(() => _levelTypes.Changed -= OnLevelTypesChanged, failures);
        CollectCleanupFailure(() => LevelLayers.UserSelectionChanged -= Layers_Changed, failures);
        CollectCleanupFailure(LevelLayers.Dispose, failures);
        CollectCleanupFailure(LevelTypeFilters.Dispose, failures);
        CollectCleanupFailure(_levelFilter.Dispose, failures);
        _levels = [];
        _selectedLevel = null;
        try { await SearchToolbar.DisposeAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        if (_workflowContext is { } context)
            CollectCleanupFailure(() => context.Workspace.Changed -= OnSourceChanged, failures);
        CollectCleanupFailure(SourceDetails.Dispose, failures);
        CollectCleanupFailure(ExportResult.Dispose, failures);
        CollectCleanupFailure(Workspace.Dispose, failures);
        await previewRetirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (previewRetirement.Exception is { } previewFailures) failures.AddRange(previewFailures.InnerExceptions);
        else if (previewRetirement.IsCanceled) failures.Add(new TaskCanceledException(previewRetirement));
        try
        {
            if (_folder is { } folder)
            {
                await folder.DisposeAsync();
            }
        }
        catch (Exception failure) { failures.Add(failure); }
        if (_nativePresenter is not null)
        {
            CollectCleanupFailure(() => _nativePresenter.PresentationFailed -= OnNativePresentationFailed, failures);
            CollectCleanupFailure(() => _nativePresenter.SharedPresentationFailed -= OnNativePresentationFailed, failures);
        }
        var pending = _pendingPreviews.Append(exportRetirement).ToArray();
        try { await Task.WhenAll(pending); }
        catch (Exception)
        {
            foreach (var task in pending)
                if (task.Exception is { } failure) failures.AddRange(failure.InnerExceptions);
        }
        failures.AddRange(_diagnosticFailures);
        try
        {
            if (_nativePresenter is not null) await _nativePresenter.DisposeAsync();
            else
            {
                CollectCleanupFailure(NativeLevelHost.InspectionControls.Dispose, failures);
                CollectCleanupFailure(NativeLevelHost.CameraControls.Dispose, failures);
                CollectCleanupFailure(NativeLevelHost.AnimationControls.Dispose, failures);
                await NativeLevelHost.View.DisposeAsync();
            }
            NativeResourcesRetired = true;
        }
        catch (Exception exception) { failures.Add(exception); }
        CollectCleanupFailure(ModelViewer.Dispose, failures);
        if (failures.Count > 0) throw new AggregateException("Levels preview retirement failed.", failures);
    }

    /// <summary>Retains an independent cleanup failure so remaining work and source owners still retire.</summary>
    /// <param name="cleanup">The synchronous cleanup to attempt.</param>
    /// <param name="failures">The ordered failures reported after all retirement steps finish.</param>
    private static void CollectCleanupFailure(Action cleanup, List<Exception> failures)
    {
        try { cleanup(); }
        catch (Exception exception) { failures.Add(exception); }
    }

    /// <summary>Registers complete work before invoking callbacks that can yield or admit a replacement.</summary>
    /// <param name="start">The source-owned operation, supplied with its published completion for delayed failure reporting.</param>
    /// <returns>The original terminal outcome after its source leases have retired.</returns>
    private Task TrackPreview(Func<Task, Task> start)
    {
        if (_disposed) return Task.CompletedTask;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPreviews.Add(completion.Task);
        _ = CompletePreviewAsync(start, completion);
        return completion.Task;
    }

    /// <summary>Transfers one operation's outcome without leaving an unobserved async-void task.</summary>
    /// <param name="start">The registered work.</param><param name="completion">Its published lifetime.</param>
    /// <returns>Completion of outcome transfer and pending-set removal.</returns>
    private async Task CompletePreviewAsync(Func<Task, Task> start, TaskCompletionSource completion)
    {
        try { await start(completion.Task); completion.TrySetResult(); }
        catch (OperationCanceledException exception) { completion.TrySetCanceled(exception.CancellationToken); }
        catch (Exception exception) { completion.TrySetException(exception); }
        finally { _pendingPreviews.Remove(completion.Task); }
    }

    /// <summary>Observes event-started fallback while preserving its original diagnostic authority.</summary>
    /// <param name="task">The already tracked operation.</param><param name="status">The captured source/selection publisher.</param>
    private void ObserveDeferred(Task task, IWindowWorkflowServices status) =>
        _ = TrackPreview(_ => ReportDeferredAsync(task, status));

    /// <summary>Contains expected cancellation and retains secondary reporting failures for shutdown.</summary>
    /// <param name="task">The original operation.</param><param name="status">Its captured publisher.</param>
    /// <returns>Completion of diagnostic observation.</returns>
    private async Task ReportDeferredAsync(Task task, IWindowWorkflowServices status)
    {
        try { await task; }
        catch (OperationCanceledException) { /* Replaced source or selection. */ }
        catch (Exception exception)
        {
            try { Report(exception, status); }
            catch (Exception reportingFailure) { _diagnosticFailures.Add(new AggregateException(exception, reportingFailure)); }
        }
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
        catch (OperationCanceledException) { /* Replaced source or selection. */ }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Scans the admitted source and publishes its rows and status without rebinding late work to a replacement source.</summary>
    /// <param name="openedRoot">The admitted folder.</param><param name="cancellationToken">Its existing load lifetime.</param>
    /// <param name="status">The original source status authority captured by the folder binding.</param>
    /// <returns>Completion after the current scan publishes its catalog.</returns>
    private Task LoadLevelsAsync(string openedRoot, IWindowWorkflowServices status, CancellationToken cancellationToken) =>
        TrackPreview(_ => LoadLevelsCoreAsync(openedRoot, status, cancellationToken));

    /// <summary>Reads directory metadata through the stream reader and publishes only the admitted source catalog.</summary>
    /// <param name="openedRoot">The prepared source root.</param><param name="status">Its captured status authority.</param>
    /// <param name="cancellationToken">The exact source lifetime.</param><returns>The completed catalog publication.</returns>
    private async Task LoadLevelsCoreAsync(string openedRoot, IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        RetireLevelExport();
        _catalogSourceCancellation = cancellationToken;
        await _clearingPreview;
        cancellationToken.ThrowIfCancellationRequested();
        status.SetStatusResource("Status.LevelsTabxaml.2");

        using var scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            _folder?.LoadCancellation ?? CancellationToken.None);
        IReadOnlyList<LevelEntry> found;
        try
        {
            found = await Task.Run(() => LevelBrowserCatalog.Scan(openedRoot, scanCancellation.Token), scanCancellation.Token);
        }
        catch (OperationCanceledException exception) when (exception.CancellationToken == scanCancellation.Token &&
            cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(exception.Message, exception, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || _catalogSourceCancellation != cancellationToken) return;

        if (SelectedLevel is { } selected && !found.Contains(selected))
        {
            SelectedLevel = null;
            CancelPreview();
            _clearingPreview = ClearPreviewAsync();
            await _clearingPreview;
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed || _catalogSourceCancellation != cancellationToken) return;
        }
        _catalogStatus = status;
        _updatingLevelProjection = true;
        try
        {
            _levels = found;
            _levelTypes.ReplaceOptions(LevelBrowserCatalog.CreateTypeFilterOptions(found));
            _levelFilter.ReplaceItems(found);
            SynchronizeVisibleSelection();
        }
        finally { _updatingLevelProjection = false; }

        status.SetStatusResource("Status.LevelsTabxaml.3", found.Count);
        RefreshLevelExportAvailability();
    }

    /// <summary>Updates native row selection without changing the retained source, camera or active preparation.</summary>
    private void SynchronizeVisibleSelection()
    {
        var updating = _updatingLevelProjection;
        _updatingLevelProjection = true;
        try
        {
            LevelList.SelectedItem = _selectedLevel is not null && _levelFilter.VisibleItems.Contains(_selectedLevel)
                ? _selectedLevel : null;
        }
        finally { _updatingLevelProjection = updating; }
    }

    /// <summary>Applies shared search and kind visibility decisions without restarting a preview.</summary>
    private void ApplyLevelFilter()
    {
        if (!_constructed || _disposed) return;
        _updatingLevelProjection = true;
        try
        {
            _levelFilter.SetFilter(SearchToolbar.Query, LevelKindVisible);
            SynchronizeVisibleSelection();
        }
        finally { _updatingLevelProjection = false; }
    }

    /// <summary>Limits visible rows to the selected game-specific kinds without changing export or layer settings.</summary>
    /// <param name="entry">The catalog row whose source identity remains unchanged.</param>
    /// <returns>Whether its kind is enabled in the browser filter dropdown.</returns>
    private bool LevelKindVisible(LevelEntry entry) => _levelTypes.IsSelected(entry.Kind.ToString());

    /// <summary>Refreshes visibility after the shared search text changes.</summary>
    /// <param name="sender">The existing shared search toolbar.</param><param name="args">The text-change notification.</param>
    private void LevelSearch_Changed(object? sender, EventArgs args) => ApplyLevelFilter();

    /// <summary>Refreshes visibility after shared kind decisions change, retaining the selected preview and its camera.</summary>
    /// <param name="sender">The retained Shared kind-selection owner.</param>
    /// <param name="args">Its committed state notification, including catalog-count updates.</param>
    private void OnLevelTypesChanged(object? sender, EventArgs args)
    {
        if (!_updatingLevelProjection) ApplyLevelFilter();
    }

    /// <summary>Recomposes once after a shared row or bulk gesture commits, preserving the current camera and story.</summary>
    /// <param name="sender">The shared layer chooser.</param><param name="e">The single committed user action.</param>
    private async void Layers_Changed(object? sender, EventArgs e)
    {
        // Re-convert with the new settings. Every layer is resolved during scene assembly rather
        // than hidden at render time, so the level has to be rebuilt.
        IWindowWorkflowServices? status = null;
        try
        {
            if (_constructed && !_disposed && !Workflow.IsClosing && !_selectingLevel && SelectedLevel is not null)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _catalogSourceCancellation);
                await preview;
            }
        }
        catch (OperationCanceledException) { /* Replaced source or selection. */ }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Refreshes the selected level while retaining the admitted request for failure publication.</summary>
    /// <param name="sender">The selection or layer control.</param><param name="e">The native control event.</param>
    private async void LevelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectingLevel || _updatingLevelProjection || _levelFilter.IsUpdating || _disposed) return;
        _selectedLevel = LevelList.SelectedItem as LevelEntry;
        RefreshLevelExportAvailability();
        var selected = SelectedLevel;
        IWindowWorkflowServices? discoveryStatus = null;
        try
        {
            discoveryStatus = CaptureSelectionStatus();
            await TrackPreview(_ => RefillStoryPickerAsync());
            if (_disposed || !ReferenceEquals(selected, SelectedLevel)) return;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Report(ex, discoveryStatus);
            return;
        }

        IWindowWorkflowServices? previewStatus = null;
        try
        {
            var preview = ShowSelectedAsync(preserveCamera: false);
            previewStatus = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _catalogSourceCancellation);
            await preview;
        }
        catch (OperationCanceledException) { /* Replaced source or selection. */ }
        catch (Exception ex)
        {
            Report(ex, previewStatus);
        }
    }

    /// <summary>Refreshes the selected level while retaining the admitted request for failure publication.</summary>
    /// <param name="sender">The selection or layer control.</param><param name="e">The native control event.</param>
    private async void Story_Changed(object sender, SelectionChangedEventArgs e)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (_constructed && !_refillingStory && !_selectingLevel && SelectedLevel is not null)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _catalogSourceCancellation);
                await preview;
            }
        }
        catch (OperationCanceledException) { /* Replaced source or selection. */ }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>
    ///     Fills the story picker with the values at which the selected level's population changes.
    /// </summary>
    /// <returns>Completion after ordered gate discovery and the default whole-story selection are published.</returns>
    /// <remarks>Only a level selection refills options; language changes update retained text and accessible names.</remarks>
    private async Task RefillStoryPickerAsync()
    {
        if (_disposed) return;
        var entry = SelectedLevel;
        UpdateLayerAvailability(entry);
        var lease = _folder?.AcquireCurrent();
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            if (lease is null || lease.Snapshot.CancellationToken != _catalogSourceCancellation) return;
            var token = lease.Snapshot.CancellationToken;
            var gates = entry is { Kind: ContainerKind.Level, Scenario: { } scenario }
                ? await Task.Run(() => LevelAssembler.StoryGates(scenario, token), token)
                : [];
            token.ThrowIfCancellationRequested();
            if (_disposed || !ReferenceEquals(SelectedLevel, entry) || !_folder!.IsCurrent(lease.Snapshot)) return;
            _refillingStory = true;
            try
            {
                StoryCombo.Items.Clear();
                StoryCombo.Items.Add(CreateStoryOption(null));
                foreach (var gate in gates) StoryCombo.Items.Add(CreateStoryOption(gate));
                StoryCombo.SelectedIndex = 0;
                StoryCombo.IsEnabled = StoryCombo.Items.Count > 1;
            }
            finally { _refillingStory = false; }
        }, lease);
    }

    /// <summary>Offers only the layer controls that affect the selected kind of entry.</summary>
    /// <param name="entry">The current level, prop or sky, or null before selection.</param>
    private void UpdateLayerAvailability(LevelEntry? entry)
    {
        _layerChoices.SetContext(entry?.Kind);
        LayersButton.IsEnabled = entry is not null;
    }

    /// <summary>Creates a retained native choice whose numeric identity is independent of its display language.</summary>
    /// <param name="progress">The original story gate, or null for the whole-story option.</param>
    /// <returns>The option with its existing-window visual and accessibility bindings already applied.</returns>
    private ComboBoxItem CreateStoryOption(int? progress)
    {
        var key = progress.HasValue ? "Levels.Story.Progress" : "Levels.Story.Whole";
        object?[] arguments = progress.HasValue ? [progress.Value] : [];
        var item = new ComboBoxItem { Tag = progress };
        Workflow.Window.Localization.BindChoice(item, key, arguments);
        AutomationProperties.SetAutomationId(item,
            "Levels.Story." + (progress?.ToString(CultureInfo.InvariantCulture) ?? "Whole"));
        return item;
    }

    /// <summary>Tracks one selected level through preparation and native admission or deferred browser fallback.</summary>
    /// <param name="preserveCamera">Retains the camera only when recomposing the same entry.</param>
    /// <param name="propagateFailure">Explicit diagnostic startup treats invalid input as failure.</param>
    /// <returns>The complete operation, including source-lease cleanup.</returns>
    private Task ShowSelectedAsync(bool preserveCamera, bool propagateFailure = false) =>
        TrackPreview(completion => ShowSelectedCoreAsync(preserveCamera, propagateFailure, completion));

    /// <summary>Composes exact source-owned geometry and independent animation timing before viewer admission; GLB creation is deferred.</summary>
    /// <param name="preserveCamera">Whether this is a layer/story recomposition.</param>
    /// <param name="propagateFailure">Whether invalid fixture input must fail startup.</param>
    /// <param name="completion">This operation's lifetime, awaited before reporting a late native failure.</param>
    /// <returns>Completion after viewer adoption and the preparation input's first cleanup attempt.</returns>
    /// <remarks>Shared owns the source lease across queued admission and retains failed cleanup for explicit retry.
    /// Selection cancellation remains retained after adoption; the native presenter acquires its separate source lease.</remarks>
    private async Task ShowSelectedCoreAsync(bool preserveCamera, bool propagateFailure, Task completion)
    {
        if (_disposed) return;
        if (SelectedLevel is not LevelEntry entry)
        {
            CancelPreview();
            await ClearPreviewAsync();
            return;
        }
        var snapshot = Workflow.Workspace.Session.Current;
        if (snapshot is null || _folder?.IsCurrent(snapshot) != true ||
            snapshot.CancellationToken != _catalogSourceCancellation || snapshot.CancellationToken.IsCancellationRequested)
        {
            return;
        }
        preserveCamera &= ReferenceEquals(_presentedEntry, entry);
        var retainedCamera = preserveCamera ? _nativePresenter?.CaptureCameraState() ?? _recompositionCamera : null;
        _recompositionCamera = retainedCamera;
        var preserveBrowserCamera = preserveCamera && ModelViewer.Visibility == Visibility.Visible;
        var options = _layerChoices.ApplyTo(new LevelAssemblyOptions
        {
            StoryProgress = SelectedStoryProgress
        });
        var revision = Interlocked.Increment(ref _previewRevision);
        Interlocked.Exchange(ref _activePreviewRevision, revision);
        _nativeFailureHandler = null;
        _resumeBrowserPreview = null;
        ++_browserLoadSerial;
        _browserLoading = false;
        if (!IsCurrent(entry, revision, snapshot, snapshot.CancellationToken) ||
            snapshot.CancellationToken != _catalogSourceCancellation)
        {
            return;
        }
        ExceptionDispatchInfo? explicitFailure = null;
        CancellationToken admittedToken = default;
        var preparationStarted = false;
        await _previewJobs.RunOwnedRetainedOnContextAsync(async token =>
        {
            if (!IsCurrent(entry, revision, snapshot, token) ||
                snapshot.CancellationToken != _catalogSourceCancellation)
            {
                return;
            }
            preparationStarted = true;
            admittedToken = token;
            try
            {
                var status = CapturePreviewStatus(revision, token);
                var clear = preserveCamera ? Task.CompletedTask : ClearPreviewAsync();
                await Task.WhenAll(clear, _clearingPreview);
                if (!IsCurrent(entry, revision, snapshot, token)) return;
                ModelViewer.SetError(null);
                ModelViewer.SetLoading(true);
                ModelViewer.SetInfoResource("Viewer.ConvertingModel", entry.DisplayName);
                try
                {
                    var result = await Task.Run(() => LevelPreviewBuilder.PrepareComposed(entry.Path, entry.Scenario,
                        entry.Kind == ContainerKind.Prop ? entry.ShapeId : null, options, entry.ShapeOrdinal, token), token);
                    if (!IsCurrent(entry, revision, snapshot, token)) return;
                    var preparation = result.Preparation;
                    ModelViewer.SetLoading(false);
                    ModelViewer.CaptureSource = entry.Path;
                    var captureOptions = CaptureOptionsFor(entry, options);
                    ModelViewer.CaptureOptions = captureOptions;
                    if (_nativePresenter is not null)
                    {
                        _nativeFailureHandler = (document, failedSource, request, failure) =>
                            HandleNativeFailureAsync(document, failedSource, request, failure, preparation,
                                entry, revision, snapshot, status, completion, token);
                        NativeLevelHost.Visibility = Visibility.Visible;
                        ModelViewer.Visibility = Visibility.Collapsed;
                        await ModelViewer.SetPresentationActiveAsync(false);
                        if (!IsCurrent(entry, revision, snapshot, token)) return;
                        _nativePresenter.SetPresentationActive(_presentationActive);
                        var mapCoordinates = entry is { Kind: ContainerKind.Level, Scenario: { } scenario }
                            ? LevelMapCoordinates.Create(scenario)
                            : null;
                        var captureCommand = new NativeCaptureCommand(entry.Path, captureOptions);
                        var adopted = preparation.SharedScene is { } scene
                            ? await _nativePresenter.TryShowAsync(scene, snapshot, preserveCamera,
                                (float)WalkEyeHeight, retainedCamera, captureCommand, mapCoordinates, result.Timeline, result.Composition, token)
                            : await _nativePresenter.TryShowAsync(preparation.Document!, snapshot, preserveCamera,
                                (float)WalkEyeHeight, retainedCamera, captureCommand, mapCoordinates, token);
                        if (adopted)
                        {
                            if (!IsCurrent(entry, revision, snapshot, token)) return;
                            _presentedEntry = entry;
                            PublishLoaded(status, entry, result);
                            return;
                        }
                        if (!IsCurrent(entry, revision, snapshot, token)) return;
                        _nativeFailureHandler = null;
                        if (_nativePresenter.ImportedUnsupportedReason is null)
                            throw new InvalidDataException("The native renderer could not prepare the model. See diagnostics for the native failure.");
                        await _nativePresenter.ClearAsync();
                    }
                    else
                    {
                        throw new NotSupportedException("The native renderer is unavailable for this level preview.");
                    }
                    if (!IsCurrent(entry, revision, snapshot, token)) return;
                    await ShowBrowserPreparedAsync(preparation, result, entry, revision, snapshot, status,
                        preserveBrowserCamera, propagateFailure, token);
                }
                catch (OperationCanceledException) when (!propagateFailure) { /* Replaced source or selection. */ }
                catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException)
                {
                    if (IsCurrent(entry, revision, snapshot, token))
                    {
                        _nativeFailureHandler = null;
                        if (_nativePresenter is not null) await _nativePresenter.ClearAsync();
                        if (IsCurrent(entry, revision, snapshot, token))
                        {
                            NativeLevelHost.Visibility = Visibility.Collapsed;
                            ModelViewer.Visibility = Visibility.Visible;
                            ModelViewer.SetLoading(false);
                            ModelViewer.SetError($"{entry.DisplayName}: {exception.Message}");
                        }
                    }
                    if (propagateFailure) throw;
                }
            }
            catch (Exception failure) when (propagateFailure)
            {
                // Explicit startup retains its original outcome when Shared suppresses an obsolete action.
                explicitFailure = ExceptionDispatchInfo.Capture(failure);
                throw;
            }
        }, snapshot.AcquireLease(), snapshot.CancellationToken);
        if (!propagateFailure) return;
        explicitFailure?.Throw();
        snapshot.CancellationToken.ThrowIfCancellationRequested();
        admittedToken.ThrowIfCancellationRequested();
        if (!preparationStarted || !IsCurrent(entry, revision, snapshot, admittedToken))
            throw new OperationCanceledException("The requested level preview was superseded.", new CancellationToken(true));
    }

    /// <summary>Checks the exact row, request and source before asynchronous work can publish.</summary>
    /// <param name="entry">The original row.</param><param name="revision">Its original request revision.</param>
    /// <param name="snapshot">The retained original source.</param><param name="token">The shared retained selection token.</param>
    /// <returns>Whether this operation still owns presentation authority.</returns>
    private bool IsCurrent(LevelEntry entry, long revision, BrowserSnapshot snapshot, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && ReferenceEquals(SelectedLevel, entry) &&
        Volatile.Read(ref _activePreviewRevision) == revision && _folder?.IsCurrent(snapshot) == true;

    /// <summary>Observes one current native failure without changing the selected rendering backend.</summary>
    /// <param name="document">The adopted model identity.</param><param name="snapshot">Its source.</param>
    /// <param name="request">The failed native request.</param><param name="failure">The renderer failure.</param>
    private void OnNativePresentationFailed(object document, BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (_disposed || _nativeFailureHandler is not { } handler) return;
        var status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), snapshot?.CancellationToken ?? CancellationToken.None);
        ObserveDeferred(TrackPreview(_ => handler(document, snapshot, request, failure)), status);
    }

    /// <summary>Waits for adoption to settle before reporting a still-current native failure; unsupported admission alone permits browser compatibility.</summary>
    /// <param name="document">The failed model identity.</param><param name="failedSource">The failed source identity.</param>
    /// <param name="request">The exact native request.</param><param name="failure">The original diagnostic.</param>
    /// <param name="preparation">The existing prepared data; geometry is not decoded again.</param>
    /// <param name="entry">The original row.</param>
    /// <param name="owner">The original selection revision.</param><param name="snapshot">The original source.</param>
    /// <param name="status">The captured publisher.</param><param name="initialCompletion">The initial tracked adoption.</param>
    /// <param name="token">The selection lifetime.</param><returns>Completion after current-request reporting and source cleanup.</returns>
    private async Task HandleNativeFailureAsync(object document, BrowserSnapshot? failedSource, long request,
        Exception failure, ModelPreviewPreparation preparation, LevelEntry entry,
        long owner, BrowserSnapshot snapshot, IWindowWorkflowServices status,
        Task initialCompletion, CancellationToken token)
    {
        if (!ReferenceEquals(failedSource, snapshot) ||
            !(ReferenceEquals(document, preparation.Document) || ReferenceEquals(document, preparation.SharedScene)) ||
            !IsCurrent(entry, owner, snapshot, token)) return;
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            try { await initialCompletion; }
            catch (Exception) { return; } // The initial operation already owns its failure report.
            if (!IsCurrent(entry, owner, snapshot, token) || !IsCurrentNative(document, snapshot, request)) return;
            _nativeFailureHandler = null;
            Report(failure, status);
        }, snapshot.AcquireLease());
    }

    /// <summary>Checks the original document type against the single shared presenter's request and source authority.</summary>
    /// <param name="document">The exact retained identity reported by native presentation.</param>
    /// <param name="snapshot">The original source snapshot.</param><param name="request">The adopted native request.</param>
    /// <returns>Whether the legacy or shared document still owns the live presentation.</returns>
    private bool IsCurrentNative(object document, BrowserSnapshot snapshot, long request) => document switch
    {
        ModelDocument scene => _nativePresenter?.IsCurrent(scene, snapshot, request) == true,
        LegacyModelDocument legacy => _nativePresenter?.IsCurrent(legacy, snapshot, request) == true,
        _ => false
    };

    /// <summary>Defers browser serialization while hidden and retains the same prepared output when navigation resumes.</summary>
    /// <param name="preparation">Owned normalized data and lazy GLB output.</param><param name="result">Assembly diagnostics.</param>
    /// <param name="entry">The original row.</param><param name="owner">The selection revision.</param>
    /// <param name="snapshot">The caller-retained source.</param><param name="status">The captured publisher.</param>
    /// <param name="preserveCamera">Retains this same browser scene's view when recomposing layers.</param>
    /// <param name="propagateFailure">Whether empty fixture geometry fails startup.</param>
    /// <param name="token">The selection lifetime.</param><returns>Completed adoption or inactive deferral.</returns>
    private async Task ShowBrowserPreparedAsync(ModelPreviewPreparation preparation, LevelPreviewResult result,
        LevelEntry entry, long owner, BrowserSnapshot snapshot, IWindowWorkflowServices status,
        bool preserveCamera, bool propagateFailure, CancellationToken token)
    {
        if (!IsCurrent(entry, owner, snapshot, token)) return;
        Func<Task> resume = () => ResumeBrowserPreparedAsync(preparation, result, entry, owner, snapshot, status,
            preserveCamera, propagateFailure, token);
        _resumeBrowserPreview = resume;
        NativeLevelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        if (!_presentationActive) return;
        var output = await Task.Run(() => preparation.GetGlb(token), token);
        if (!IsCurrent(entry, owner, snapshot, token)) return;
        if (output.Glb is null)
        {
            var message = string.Format(CultureInfo.CurrentCulture,
                Workflow.Window.Localization.Language.Catalog.GetString("Viewer.NoDrawableGeometry"), entry.DisplayName);
            _resumeBrowserPreview = null;
            ModelViewer.SetErrorResource("Viewer.NoDrawableGeometry", entry.DisplayName);
            await ModelViewer.ClearAsync(message, entry.DisplayName);
            if (propagateFailure) throw new InvalidDataException(message);
            return;
        }
        if (result.SpriteCount + result.MeshCount > 0)
            ModelViewer.SetInfoResource("Viewer.LevelEntityInfo", entry.ShapeCount, output.Triangles,
                result.TextureCount, result.SpriteCount, result.MeshCount, output.Glb.Length / 1024);
        else
            ModelViewer.SetInfoResource("Viewer.LevelInfo", entry.ShapeCount, output.Triangles,
                result.TextureCount, output.Glb.Length / 1024);
        await ModelViewer.SetPresentationActiveAsync(_presentationActive);
        if (!IsCurrent(entry, owner, snapshot, token) || !_presentationActive) return;
        var serial = ++_browserLoadSerial;
        _browserLoading = true;
        try { await ModelViewer.LoadGlbAsync(output.Glb, isLevel: true, preserveCamera, WalkEyeHeight, status); }
        finally { if (serial == _browserLoadSerial) _browserLoading = false; }
        if (serial != _browserLoadSerial || !IsCurrent(entry, owner, snapshot, token) || !_presentationActive) return;
        _resumeBrowserPreview = null;
        _presentedEntry = entry;
        PublishLoaded(status, entry, result);
    }

    /// <summary>Reacquires the exact current source when navigation resumes a deferred browser fallback.</summary>
    /// <param name="preparation">The retained prepared output.</param><param name="result">Its diagnostics.</param>
    /// <param name="entry">The original row.</param><param name="owner">The original selection revision.</param>
    /// <param name="snapshot">The original source.</param><param name="status">The original publisher.</param>
    /// <param name="preserveCamera">Same-scene camera policy.</param><param name="propagateFailure">Explicit startup failure policy.</param>
    /// <param name="token">The captured lifetime.</param><returns>The resumed load and lease cleanup.</returns>
    private async Task ResumeBrowserPreparedAsync(ModelPreviewPreparation preparation, LevelPreviewResult result,
        LevelEntry entry, long owner, BrowserSnapshot snapshot, IWindowWorkflowServices status,
        bool preserveCamera, bool propagateFailure, CancellationToken token)
    {
        if (!IsCurrent(entry, owner, snapshot, token)) return;
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            await ShowBrowserPreparedAsync(preparation, result, entry, owner, snapshot, status,
                preserveCamera, propagateFailure, token);
        }, snapshot.AcquireLease());
    }

    /// <summary>Preserves the existing loaded-level message and first assembly warning for either backend.</summary>
    /// <param name="status">The original publisher.</param><param name="entry">The original row.</param>
    /// <param name="result">The original assembly diagnostics.</param>
    private static void PublishLoaded(IWindowWorkflowServices status, LevelEntry entry, LevelPreviewResult result) =>
        status.SetStatus(result.Warnings.Count > 0
            ? $"Loaded {entry.DisplayName}. {result.Warnings[0]}" : $"Loaded {entry.DisplayName}.");

    /// <summary>Uses the actual source catalog, layer controls and preview path for an explicit Levels diagnostic.</summary>
    /// <param name="path">The exact OMT container.</param><param name="options">Explicit layer and story choices.</param>
    /// <param name="shapeId">One prop chunk, or null for a level/sky.</param>
    /// <param name="scenarioName">An explicitly selected scenario when several populations share a container.</param>
    /// <returns>The same preview adoption used by ordinary selection.</returns>
    /// <exception cref="InvalidOperationException">The entry is absent or ambiguous.</exception>
    /// <exception cref="AggregateException">Parity setup and source retirement both fail.</exception>
    internal async Task OpenParitySourceAsync(string path, LevelAssemblyOptions options, int? shapeId, string? scenarioName)
    {
        EnsureFolderBinding();
        var lease = _folder!.AcquireCurrent() ?? throw new InvalidOperationException("Open the Levels source first.");
        await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
        {
            await _folder.EnsureLoadedAsync(lease.Snapshot);
            lease.Snapshot.CancellationToken.ThrowIfCancellationRequested();
            var candidates = _levels.Where(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Path, path) &&
                (shapeId is { } id ? entry.Kind == ContainerKind.Prop && entry.ShapeId == id : entry.Kind != ContainerKind.Prop) &&
                (scenarioName is null || StringComparer.OrdinalIgnoreCase.Equals(entry.Scenario?.EntityStem, scenarioName))).ToArray();
            if (candidates.Length != 1) throw new InvalidOperationException("Select one exact Levels entry; ambiguous containers require --scenario.");
            var selected = candidates[0];
            _selectingLevel = true;
            try
            {
                SearchToolbar.Query = string.Empty;
                _levelTypes.SelectAll(true);
                ApplyLevelFilter();
                SelectedLevel = selected;
                await TrackPreview(_ => RefillStoryPickerAsync());
                lease.Snapshot.CancellationToken.ThrowIfCancellationRequested();
                if (_disposed || !ReferenceEquals(SelectedLevel, selected) || !_folder.IsCurrent(lease.Snapshot)) return;
                _layerChoices.SetSelection(options);
                if (options.StoryProgress is { } story)
                {
                    var item = StoryCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(value => value.Tag is int gate && gate == story);
                    if (item is null) { item = CreateStoryOption(story); StoryCombo.Items.Add(item); }
                    StoryCombo.SelectedItem = item;
                    StoryCombo.IsEnabled = true;
                }
            }
            finally { _selectingLevel = false; }
            await ShowSelectedAsync(preserveCamera: false, propagateFailure: true);
        }, lease);
    }

    /// <summary>Source-selection switches that make a copied headless capture reproduce this view.</summary>
    internal static string? CaptureOptionsFor(LevelEntry entry, LevelAssemblyOptions options)
    {
        var switches = new List<string>();
        if (entry.Kind == ContainerKind.Prop)
        {
            switches.Add(entry.ShapeOrdinal is { } ordinal
                ? $"--shape-ordinal {ordinal.ToString(CultureInfo.InvariantCulture)}"
                : $"--shape-id {entry.ShapeId.ToString(CultureInfo.InvariantCulture)}");
        }
        else if (entry.Scenario is { } scenario)
        {
            switches.Add($"--scenario {PowerShellCommandText.QuoteLiteral(scenario.EntityStem)}");
        }

        if (options.IncludeCollision)
        {
            switches.Add("--collision");
        }

        if (!options.IncludeSprites && entry.Kind == ContainerKind.Level)
        {
            switches.Add("--no-entities");
        }

        if (!options.IncludeSky && entry.Kind == ContainerKind.Level)
        {
            switches.Add("--no-sky");
        }

        if (options.IncludeEditorIcons && entry.Kind == ContainerKind.Level)
        {
            switches.Add("--icons");
        }

        if (options.StoryProgress is { } story && entry.Kind == ContainerKind.Level)
        {
            switches.Add($"--story {story.ToString(CultureInfo.InvariantCulture)}");
        }

        return switches.Count == 0 ? null : string.Join(' ', switches);
    }
}
