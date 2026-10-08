using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Tables;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Core.Workflows;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Maps;
using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.WinUI.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
///     Browses the pre-rendered rooms of the five games that ship scene files, compositing one on
///     selection — a backdrop and its <c>2DOB</c> layers, drawn the way the engine draws them — and
///     showing the result as a single image.
/// </summary>
/// <remarks>
///     A two-content-pane browser rather than the Scripts tab's three: a scene has no navigable sub-item
///     list the way a script level does, so the room list sits beside the composite it renders, with the
///     details and export panes stacked in a side panel. The compositing itself is
///     <see cref="SceneCompositor" />'s — this tab only drives the scan, the render job, and the preview.
/// </remarks>
public sealed partial class ScenesTab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private BrowserSnapshot? _mapSource;
    private SceneMapPresentation? _mapPresentation;
    private readonly long _mapVisibilityToken;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private ExportJobPresenter<SceneBrowserExportRequest, OperationAttempt<bool>>? _export;
    private readonly ExclusiveWorkflowOperation _exportActions;
    private readonly ExclusiveWorkflowOperation _destinationActions;
    private readonly List<Task> _pending = [];
    private Task? _disposeTask;
    private long _catalogRevision;
    private readonly LayerSelection _layerSelection = new();
    private readonly Dictionary<string, int> _layerOffsets = new(StringComparer.Ordinal);
    private readonly LatestOnlyJob _renderJob = new();
    private readonly LatestOnlyJob _scanJob = new();
    private readonly BrowserTypeFilterSelection _sceneTypes = new();
    private bool _updatingSceneProjection;

    /// <summary>
    ///     False until the constructor finishes, so a control raising its initial-state event during
    ///     <c>InitializeComponent</c> does not run a handler before the fields it touches exist.
    /// </summary>
    private bool _constructed;

    private SceneRender? _current;
    private bool _disposed;

    private IReadOnlyList<SceneEntry> _entries = [];
    private IReadOnlyList<ChapterSource> _chapters = [];
    private SceneBrowserItem[] _browserItems = [];
    private SceneBrowserItem? _selectedBrowserItem;
    private ChapterPresentation? _chapterPresentation;
    private SelectorBarItem? _sceneInspectorSelection;
    private CancellationTokenRegistration _catalogRetired;
    private SharedFolderBinding? _folder;
    private long _renderStatusRevision;
    private SceneEntry? _layerEntry;
    private bool _refillingLayers;

    /// <summary>The install root the art library and the export pane resolve paths against.</summary>
    private string? _root;

    private SceneEntry? _selected;

    /// <summary>Creates retained scene, layer and preview controls without starting a source scan.</summary>
    public ScenesTab()
    {
        _exportActions = new(RefreshExportAvailability, RefreshExportAvailability, ReportExportCommandFailure);
        _destinationActions = new(static () => { }, static () => { }, ReportExportCommandFailure);
        InitializeComponent();
        RefreshSceneTypes();
        _sceneTypes.Changed += SceneTypes_Changed;
        InitializeSceneTable();
        SearchToolbar.SearchChanged += SceneSearch_Changed;
        SceneLayerSelection.UserSelectionChanged += Layers_UserSelectionChanged;
        MapInspectionHost.Content = Preview.InspectionPanel;
        _mapVisibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            Preview.SetPresentationActive(Visibility == Visibility.Visible && _selectedBrowserItem?.Chapter is null));
        Preview.SetPresentationActive(Visibility == Visibility.Visible);

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds the existing window and initializes the shared workspace without loading or rebuilding content.</summary>
    /// <param name="context">The borrowed workspace and native window services, including the retained localization owner.</param>
    /// <remarks>Panel widths and collapse state last only for this pane instance; no workflow preference is written.</remarks>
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
        _workflowContext = context;
        foreach (var item in ExportFormat.Items.OfType<ComboBoxItem>())
            context.Window.Localization.BindChoice(item, "Export.SceneFormat." + (string)item.Tag);
        foreach (var item in DepthOrderCombo.Items.OfType<ComboBoxItem>())
            context.Window.Localization.BindChoice(item, "Scenes.DepthOrder." + (string)item.Tag);
        ExportDestination.Initialize(context.Window.Localization, "Scenes.Export.Destination");
        SearchToolbar.InitializeSearch(context.Window.Localization);
        SceneTypeFilters.Initialize(_sceneTypes, context.Window.Localization, "Scenes.Filter.Kinds");
        SceneLayerSelection.EmptyMessage = DocumentText.Resource("Scene.Select");
        SceneLayerSelection.Initialize(_layerSelection, context.Window.Localization, "Scenes.Layers");
        _export = new ExportJobPresenter<SceneBrowserExportRequest, OperationAttempt<bool>>(new RecoverableOperation<SceneBrowserExportRequest, bool>(new SceneBrowserExportOperation(),
                static error => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization,
            static result => result.IsSuccess && result.Value);
        Workspace.Initialize(context.Window.Localization,
            "Gui.ScenesTab.Scenes.Text", "Gui.ScenesTab.DetailsPanelItem.Text", "Scenes");
        RefreshExportAvailability();
    }

    /// <summary>Whether this pane's catalog loads and their retained source cleanup have retired.</summary>
    internal bool FolderSourceRetired => _folder?.IsRetired != false;

    /// <summary>Drains catalog ownership independently of this pane's one-time native teardown.</summary>
    /// <returns>A shared drain or a retry of unfinished final-lease cleanup.</returns>
    internal ValueTask RetireFolderSourceAsync() => _folder?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <summary>Publishes one shutdown task before canceling and draining exports, scans and renders.</summary>
    /// <returns>The same retirement task for repeated or reentrant shutdown calls.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Settles the published shutdown marker even when an unexpected teardown failure escapes the owner-specific guards.</summary>
    /// <param name="completion">The single retirement marker returned to every shutdown caller.</param>
    /// <returns>Completion after the existing cleanup publishes its aggregate result or an unexpected failure is retained.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try { await DisposeCoreAsync(completion); }
        catch (Exception exception) { completion.TrySetException(exception); }
    }

    /// <summary>Detaches every independent owner and waits for accepted work before releasing the pane.</summary>
    /// <param name="completion">The retirement marker published before callbacks can reenter.</param>
    /// <returns>Completion after all work settles, preserving every observed cleanup failure.</returns>
    private async Task DisposeCoreAsync(TaskCompletionSource completion)
    {
        _disposed = true;
        _catalogRevision++;
        List<Exception> failures = [];
        Task exportActions = Task.CompletedTask;
        try { exportActions = _exportActions.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); }
        Task destinationActions = Task.CompletedTask;
        try { destinationActions = _destinationActions.DisposeAsync().AsTask(); }
        catch (Exception exception) { failures.Add(exception); }
        TryDetach(() => _export?.Cancel(), failures);
        TryDetach(_scanJob.Cancel, failures);
        TryDetach(_renderJob.Cancel, failures);
        var actions = Task.WhenAll(exportActions, destinationActions);
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));

        Task exportRetirement;
        try { exportRetirement = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception exception) { exportRetirement = Task.FromException(exception); }
        Loaded -= OnLoaded;
        SearchToolbar.SearchChanged -= SceneSearch_Changed;
        _sceneTypes.Changed -= SceneTypes_Changed;
        SceneLayerSelection.UserSelectionChanged -= Layers_UserSelectionChanged;
        Task toolbarRetirement;
        try { toolbarRetirement = SearchToolbar.DisposeAsync().AsTask(); }
        catch (Exception exception) { toolbarRetirement = Task.FromException(exception); }
        TryDetach(SceneTypeFilters.Dispose, failures);
        TryDetach(SceneLayerSelection.Dispose, failures);
        TryDetach(RetireSceneTable, failures);
        _entries = [];
        _chapters = [];
        _browserItems = [];
        _selectedBrowserItem = null;
        _chapterPresentation = null;
        TryDetach(_catalogRetired.Dispose, failures);
        _selected = null;
        TryDetach(() => UnregisterPropertyChangedCallback(VisibilityProperty, _mapVisibilityToken), failures);
        Task folderRetirement;
        try { folderRetirement = RetireFolderSourceAsync().AsTask(); }
        catch (Exception exception) { folderRetirement = Task.FromException(exception); }
        TryDetach(_scanJob.Dispose, failures);
        TryDetach(_renderJob.Dispose, failures);
        try
        {
            var drain = Task.WhenAll(_pending.Append(exportRetirement).Append(toolbarRetirement).Append(folderRetirement)
                    .Append(_scanJob.DisposeAsync().AsTask()).Append(_renderJob.DisposeAsync().AsTask()));
            await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            if (drain.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
            else if (drain.IsCanceled) failures.Add(new TaskCanceledException(drain));
        }
        catch (Exception exception) { failures.Add(exception); }
        TryDetach(Workspace.Dispose, failures);
        TryDetach(SummaryDetails.Dispose, failures);
        TryDetach(ChapterPreview.Dispose, failures);
        TryDetach(Preview.Dispose, failures);
        var current = _current;
        _current = null;
        try { if (current is not null) await current.Document.DisposeAsync(); }
        catch (Exception exception) { failures.Add(exception); }
        _mapPresentation = null;
        _mapSource = null;
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(new AggregateException("Scene workflow cleanup failed.", failures));
    }

    /// <summary>Attempts one detachment without skipping later independent owners after a failure.</summary>
    /// <param name="detach">The existing owner or event detachment.</param>
    /// <param name="failures">Original cleanup failures accumulated for the shutdown caller.</param>
    private static void TryDetach(Action detach, List<Exception> failures)
    {
        try { detach(); }
        catch (Exception exception) { failures.Add(exception); }
    }

    /// <summary>Retains accepted work, including superseded jobs, until window shutdown can drain it.</summary>
    /// <param name="task">An operation whose normal caller observes its result and errors.</param>
    /// <returns>The same task without introducing another operation or cancellation owner.</returns>
    private Task Track(Task task)
    {
        _pending.RemoveAll(item => item.IsCompleted);
        _pending.Add(task);
        return task;
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    /// <summary>Initializes the retained inspector and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Scenes pane.</param>
    /// <param name="e">The initial native loaded notification; a retired pane returns without creating owners.</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;

            Preview.SetPlaceholderKey("Viewer.IdleScene");

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(ScenesTab), path => FolderText.Text = path, LoadAsync, cancelLoad: _scanJob.Cancel);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            if (!_disposed && !Workflow.IsClosing) Workflow.Window.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    /// <summary>Opens the shared folder picker and lets the existing source binding admit a catalog reload.</summary>
    /// <param name="sender">The existing browse command.</param>
    /// <param name="e">The native activation event.</param>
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
            if (!_disposed && !Workflow.IsClosing) Workflow.Window.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    /// <summary>Replaces source-owned presentation and scans without granting inactive work another pane's footer.</summary>
    /// <param name="root">The captured source folder.</param>
    /// <param name="cancellationToken">The source lifetime, independent of navigation.</param>
    /// <param name="status">Status authority captured by the existing folder binding.</param>
    /// <returns>The existing latest-only catalog job.</returns>
    private Task LoadAsync(string root, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        if (_disposed || Workflow.IsClosing || Workflow.Workspace.Session.Current is not { } snapshot ||
            snapshot.CancellationToken != cancellationToken) return Task.CompletedTask;
        _catalogRetired.Dispose();
        ClearSceneCatalog();
        _mapSource = snapshot;
        _catalogRetired = cancellationToken.Register(() => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_disposed && ReferenceEquals(_mapSource, snapshot) && cancellationToken.IsCancellationRequested)
            {
                ClearSceneCatalog();
                _mapSource = null;
            }
        }));
        status.SetStatusResource("Status.ScenesTabxaml.1");
        return Track(ScanCatalogAsync(root, snapshot, status));
    }

    /// <summary>Retains the exact source while the existing latest-only worker reads and publishes its chapter and scene catalog.</summary>
    /// <param name="root">The original source directory.</param>
    /// <param name="snapshot">The admitted generation, never recaptured after asynchronous work.</param>
    /// <param name="status">The initiating workflow's retained status authority.</param>
    /// <returns>Completion after discovery and source-lease retirement.</returns>
    private async Task ScanCatalogAsync(string root, BrowserSnapshot snapshot,
        Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        await using var lease = snapshot.AcquireLease();
        await _scanJob.RunAsync(token => SceneBrowserCatalog.Scan(root, token),
            catalog => ShowCatalog(root, catalog, snapshot, status), snapshot.CancellationToken);
    }

    /// <summary>Retires catalog presentation and source-backed work before another generation may publish.</summary>
    private void ClearSceneCatalog()
    {
        _catalogRevision++;
        _renderStatusRevision++;
        _scanJob.Cancel();
        _renderJob.Cancel();
        _export?.Cancel();
        _export?.ClearPresentation();
        _selected = null;
        _selectedBrowserItem = null;
        _root = null;
        _entries = [];
        _chapters = [];
        _browserItems = [];
        _chapterPresentation = null;
        _mapPresentation = null;
        _updatingSceneProjection = true;
        try
        {
            FileTableBehavior.SetSource(SceneTableHost, Array.Empty<SceneBrowserItem>());
            RefreshSceneTypes();
            SynchronizeSceneSelection();
        }
        finally { _updatingSceneProjection = false; }
        RefreshExportAvailability();
        ExportFormat.Visibility = Visibility.Collapsed;
        FileDiagnostics.Text = string.Empty;
        FileFailures.Visibility = Visibility.Collapsed;
        SetChapterPresentation(false);
        Preview.Clear();
        ChapterPreview.Clear();
        ResetDetails();
        ResetLayers();
        ReplaceCurrent(null);
    }

    /// <summary>Publishes a current scene catalog with the source identity retained by its admitted status service.</summary>
    /// <param name="root">The scanned folder.</param>
    /// <param name="catalog">The current job's scenes, parsed chapters and read failures.</param>
    /// <param name="snapshot">The exact admitted source generation.</param>
    /// <param name="status">The initiating source's retained status authority.</param>
    private void ShowCatalog(string root, SceneBrowserCatalogResult catalog, BrowserSnapshot snapshot,
        Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        if (_disposed || !ReferenceEquals(_mapSource, snapshot) ||
            !Workflow.Workspace.Session.IsCurrent(snapshot) || snapshot.CancellationToken.IsCancellationRequested) return;
        _root = root;
        _entries = catalog.Scenes;
        _chapters = catalog.Chapters;
        _browserItems = _entries.Select(entry => new SceneBrowserItem(entry))
            .Concat(_chapters.Select(chapter => new SceneBrowserItem(chapter, root))).ToArray();
        _chapterPresentation = new ChapterPresentation(_chapters, _entries, root, snapshot, snapshot.Generation,
            snapshot.CancellationToken);
        _updatingSceneProjection = true;
        try
        {
            RefreshSceneTypes();
            FileTableBehavior.SetSource(SceneTableHost, _browserItems);
            SynchronizeSceneSelection();
        }
        finally { _updatingSceneProjection = false; }
        FileDiagnostics.Text = string.Join(Environment.NewLine, catalog.ChapterFailures.Select(failure =>
            $"{Path.GetRelativePath(root, failure.Path)}: {failure.Message}"));
        FileFailures.Visibility = catalog.ChapterFailures.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshExportAvailability();
        ExportFormat.Visibility = _entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var gen3 = _entries.Count(entry => entry.Generation == SceneGeneration.Generation3);
        status.SetStatusResource("Scenes.CatalogFound", _entries.Count, _entries.Count - gen3, gen3,
            _chapters.Count, catalog.ChapterFailures.Count);
    }

    /// <summary>Restores a visible native row without replacing the logical map, layer choices or render request.</summary>
    private void SynchronizeSceneSelection()
    {
        var updating = _updatingSceneProjection;
        _updatingSceneProjection = true;
        try
        {
            var retained = _selectedBrowserItem is not null && FileList.Items.Contains(_selectedBrowserItem)
                ? _selectedBrowserItem : null;
            if (!ReferenceEquals(FileList.SelectedItem, retained)) FileList.SelectedItem = retained;
        }
        finally { _updatingSceneProjection = updating; }
    }

    /// <summary>Changes catalog visibility while retaining preview identity and the complete export catalog.</summary>
    private void ApplySceneFilter()
    {
        if (!_constructed || _disposed) return;
        var updating = _updatingSceneProjection;
        _updatingSceneProjection = true;
        try
        {
            ApplySceneTableFilter();
            SynchronizeSceneSelection();
        }
        finally { _updatingSceneProjection = updating; }
    }

    /// <summary>Refreshes complete catalog counts while retaining both generation identities and their visibility choices.</summary>
    /// <remarks>Zero-count options remain present during source replacement, preserving this pane's existing filter choices.</remarks>
    private void RefreshSceneTypes()
    {
        long generation2 = 0;
        long generation3 = 0;
        foreach (var generation in _entries.Select(static entry => entry.Generation))
        {
            if (generation == SceneGeneration.Generation2) generation2++;
            else if (generation == SceneGeneration.Generation3) generation3++;
        }
        _sceneTypes.ReplaceOptions(
        [
            new(nameof(SceneGeneration.Generation2), "Scene.FilterGeneration2", generation2),
            new(nameof(SceneGeneration.Generation3), "Scene.FilterGeneration3", generation3),
            new("Chapters", "Scenes.FilterChapters", _chapters.Count)
        ]);
    }

    /// <summary>Reads shared visibility decisions without decoding a scene or changing layer selection.</summary>
    /// <param name="entry">The exact discovered scene occurrence.</param>
    /// <returns>Whether the corresponding generation is visible; unknown future generations remain visible.</returns>
    private bool SceneGenerationVisible(SceneBrowserItem entry) => entry.Scene?.Generation switch
    {
        SceneGeneration.Generation2 => _sceneTypes.IsSelected(nameof(SceneGeneration.Generation2)),
        SceneGeneration.Generation3 => _sceneTypes.IsSelected(nameof(SceneGeneration.Generation3)),
        _ => entry.Chapter is null || _sceneTypes.IsSelected("Chapters")
    };

    /// <summary>Refreshes the borrowed catalog projection after shared search input.</summary>
    /// <param name="sender">The retained shared toolbar.</param><param name="args">The query-change notification.</param>
    private void SceneSearch_Changed(object? sender, EventArgs args) => ApplySceneFilter();

    /// <summary>Refreshes scene visibility after shared type decisions change, retaining preview and export identities.</summary>
    /// <param name="sender">The retained shared type selection.</param><param name="args">The committed option or selection notification.</param>
    private void SceneTypes_Changed(object? sender, EventArgs args) => ApplySceneFilter();

    /// <summary>Prepares the selected scene through its existing render owner and captures source authority before awaiting.</summary>
    /// <param name="sender">The retained scene list.</param>
    /// <param name="e">The native selection change.</param>
    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _updatingSceneProjection || FileTableBehavior.GetIsUpdating(SceneTableHost) || _disposed || Workflow.IsClosing)
        {
            return;
        }

        if (_mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot) ||
            snapshot.CancellationToken.IsCancellationRequested) return;
        var requested = FileList.SelectedItem as SceneBrowserItem;
        var revision = ++_renderStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _renderStatusRevision && ReferenceEquals(_selectedBrowserItem, requested));
        try
        {
            _renderJob.Cancel();
            _selectedBrowserItem = requested;
            _selected = requested?.Scene;
            _mapPresentation = null;
            RefreshExportAvailability();
            Preview.Clear();
            ChapterPreview.Clear();
            ResetDetails();
            ResetLayers();
            ReplaceCurrent(null);
            SetChapterPresentation(requested?.Chapter is not null);
            if (requested?.Chapter is { } chapter)
            {
                if (_chapterPresentation is { } presentation)
                    ChapterPreview.SetDocument(presentation.File(chapter), NavigateChapterScene,
                        snapshot.CancellationToken);
                return;
            }
            if (_selected is not { } entry || _root is not { } root) return;
            Preview.SetLoading(true);
            await Track(RenderMapAsync(entry, root, new SceneCompositorOptions()));
        }
        catch (OperationCanceledException) when (_disposed || snapshot.CancellationToken.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (_disposed || Workflow.IsClosing || !ReferenceEquals(_selectedBrowserItem, requested)) return;
            Preview.Clear();
            ChapterPreview.Clear();
            ResetDetails();
            ResetLayers();
            ReplaceCurrent(null);
            status.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    /// <summary>Retains the existing source through composition and includes lease retirement in the tracked render task.</summary>
    /// <param name="entry">Selected source occurrence.</param>
    /// <param name="root">Its captured art-resolution root.</param>
    /// <param name="options">Current background, body and drawing-order choices.</param>
    /// <returns>Completion after current publication, supersession and source-lease release.</returns>
    private async Task RenderMapAsync(SceneEntry entry, string root, SceneCompositorOptions options)
    {
        if (_mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        await using var lease = snapshot.AcquireLease();
        SceneRender? prepared = null;
        try
        {
            await _renderJob.RunAsync(token =>
                {
                    var render = SceneComposition.Compose(entry, root, options, token);
                    prepared = render;
                    return render;
                },
                render =>
                {
                    ShowComposite(render);
                    if (ReferenceEquals(_current, render)) prepared = null;
                }, snapshot.CancellationToken);
        }
        finally
        {
            // A canceled or superseded job never transfers its document to the preview.
            if (prepared is not null) await prepared.Document.DisposeAsync();
        }
    }

    /// <summary>Publishes the current composed pixels and corresponding details without rebuilding unchanged layer choices.</summary>
    /// <param name="render">The latest source-owned composition accepted by the render job.</param>
    private void ShowComposite(SceneRender render)
    {
        if (_disposed || _mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot) ||
            !ReferenceEquals(_selected, render.Entry)) return;
        if (!ReferenceEquals(_layerEntry, render.Entry))
        {
            PopulateLayers(render);
        }

        var previous = _mapPresentation;
        var presentation = new SceneMapPresentation(render.Document, render.Composite, snapshot, snapshot.Generation,
            render.Entry, render.Entry.RelativePath, previous);
        _mapPresentation = presentation;
        Preview.SetDocument(presentation.Document, presentation, presentation.Describe,
            preserveView: previous is not null && ReferenceEquals(previous.Domain, presentation.Domain),
            sourceCancellation: snapshot.CancellationToken);
        ShowDetails(render, presentation.Domain, snapshot);
        ReplaceCurrent(render);
    }

    /// <summary>Transfers the current document after presentation changes and tracks retirement of the previous source.</summary>
    /// <param name="render">The newly presented scene, or null after clearing its native presentation.</param>
    private void ReplaceCurrent(SceneRender? render)
    {
        var previous = _current;
        _current = render;
        if (previous is not null && !ReferenceEquals(previous, render))
            _ = Track(RetireDocumentAsync(previous.Document));
    }

    /// <summary>Drains a detached document and observes cleanup failures without replacing the new preview's status.</summary>
    /// <param name="document">The source whose native presentation has already been detached.</param>
    /// <returns>Completion after all admitted record cursors close.</returns>
    private static async Task RetireDocumentAsync(SceneDocument document)
    {
        try { await document.DisposeAsync(); }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Scene source retirement failed: {0}", error);
        }
    }

    /// <summary>Shows the selected retained inspector section without changing source or preview ownership.</summary>
    /// <param name="sender">The existing inspector selector.</param>
    /// <param name="args">The native selection event.</param>
    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed || _disposed || Workflow.IsClosing)
        {
            return;
        }

        DetailsPane.Visibility = ReferenceEquals(sender.SelectedItem, DetailsPanelItem)
            ? Visibility.Visible
            : Visibility.Collapsed;
        LayersPane.Visibility = ReferenceEquals(sender.SelectedItem, LayersPanelItem)
            ? Visibility.Visible
            : Visibility.Collapsed;
        ExportPane.Visibility = ReferenceEquals(sender.SelectedItem, ExportPanelItem)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }
}
