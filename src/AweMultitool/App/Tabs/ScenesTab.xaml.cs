using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Maps;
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

    private ExportJobPresenter<SceneExportRequest, OperationAttempt<bool>>? _export;
    private readonly List<Task> _pending = [];
    private Task? _disposeTask;
    private long _catalogRevision;
    private readonly LayerSelection _layerSelection = new();
    private readonly Dictionary<string, int> _layerOffsets = new(StringComparer.Ordinal);
    private readonly LatestOnlyJob _renderJob = new();
    private readonly LatestOnlyJob _scanJob = new();
    private readonly BrowserFilterController<SceneEntry> _sceneFilter = new(SceneBrowserFilter.SearchFields);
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
        InitializeComponent();
        RefreshSceneTypes();
        _sceneTypes.Changed += SceneTypes_Changed;
        FileList.ItemsSource = _sceneFilter.VisibleItems;
        SearchToolbar.SearchChanged += SceneSearch_Changed;
        SceneLayerSelection.UserSelectionChanged += Layers_UserSelectionChanged;
        MapInspectionHost.Content = Preview.InspectionPanel;
        _mapVisibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            Preview.SetPresentationActive(Visibility == Visibility.Visible));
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
        SearchToolbar.InitializeSearch(context.Window.Localization);
        SceneTypeFilters.Initialize(_sceneTypes, context.Window.Localization, "Scenes.Filter.Kinds");
        SceneLayerSelection.EmptyMessage = DocumentText.Resource("Scene.Select");
        SceneLayerSelection.Initialize(_layerSelection, context.Window.Localization, "Scenes.Layers");
        _export = new ExportJobPresenter<SceneExportRequest, OperationAttempt<bool>>(new RecoverableOperation<SceneExportRequest, bool>(new SceneExportOperation(),
                static error => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization,
            static result => result.IsSuccess && result.Value);
        Workspace.Initialize(context.Window.Localization,
            "Gui.ScenesTab.Scenes.Text", "Gui.ScenesTab.DetailsPanelItem.Text", "Scenes");
    }

    /// <summary>Publishes one shutdown task before canceling and draining exports, scans and renders.</summary>
    /// <returns>The same retirement task for repeated or reentrant shutdown calls.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _ = DisposeCoreAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Detaches every independent owner and waits for accepted work before releasing the pane.</summary>
    /// <param name="completion">The retirement marker published before callbacks can reenter.</param>
    /// <returns>Completion after all work settles, preserving every observed cleanup failure.</returns>
    private async Task DisposeCoreAsync(TaskCompletionSource completion)
    {
        _disposed = true;
        List<Exception> failures = [];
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
        TryDetach(_sceneFilter.Dispose, failures);
        _entries = [];
        _selected = null;
        TryDetach(() => UnregisterPropertyChangedCallback(VisibilityProperty, _mapVisibilityToken), failures);
        TryDetach(() => _folder?.Dispose(), failures);
        TryDetach(_scanJob.Dispose, failures);
        TryDetach(_renderJob.Dispose, failures);
        TryDetach(Workspace.Dispose, failures);
        TryDetach(SummaryDetails.Dispose, failures);
        TryDetach(Preview.Dispose, failures);
        TryDetach(() => ReplaceCurrent(null), failures);
        _mapPresentation = null;
        _mapSource = null;
        var drain = Task.WhenAll(_pending.Append(exportRetirement).Append(toolbarRetirement));
        await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (drain.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
        else if (drain.IsCanceled) failures.Add(new TaskCanceledException(drain));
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
                Workflow, this, nameof(ScenesTab), path => FolderText.Text = path, LoadAsync);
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
        if (_disposed || Workflow.IsClosing) return Task.CompletedTask;
        _catalogRevision++;
        _mapSource = Workflow.Workspace.Session.Current;
        _mapPresentation = null;
        // A folder change invalidates every path-backed piece of state immediately. The scan is
        // latest-only because two folder picks can overlap; only the newest folder may repopulate
        // the tab even if an older disk walk finishes last.
        _renderJob.Cancel();
        _export?.Cancel();
        _export?.ClearPresentation();
        _selected = null;
        _root = null;
        _entries = [];
        _sceneFilter.ReplaceItems([]);
        RefreshSceneTypes();
        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = false;
        Preview.Clear();
        ResetDetails();
        ResetLayers();
        ReplaceCurrent(null);
        status.SetStatusResource("Status.ScenesTabxaml.1");

        return Track(_scanJob.RunAsync(
            token => SceneCatalog.Scan(root, token),
            entries => ShowCatalog(root, entries, status), cancellationToken));
    }

    /// <summary>Publishes a current scene catalog with the source identity retained by its admitted status service.</summary>
    /// <param name="root">The scanned folder.</param>
    /// <param name="entries">The current job's discovered scene entries.</param>
    /// <param name="status">The initiating source's retained status authority.</param>
    private void ShowCatalog(string root, IReadOnlyList<SceneEntry> entries, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        // Assigned together with the rows it describes, after the await: a second folder pick during
        // the scan must not leave _root naming a folder the listed rows did not come from — the art
        // library and the export pane both resolve paths against it.
        _root = root;
        _entries = entries;

        _updatingSceneProjection = true;
        try
        {
            RefreshSceneTypes();
            _sceneFilter.ReplaceItems(entries);
            SynchronizeSceneSelection();
        }
        finally { _updatingSceneProjection = false; }

        ExportSelectedButton.IsEnabled = _selected is not null;
        ExportAllButton.IsEnabled = entries.Count > 0;

        var gen3 = entries.Count(entry => entry.Generation == SceneGeneration.Generation3);
        var gen2 = entries.Count - gen3;
        status.SetStatusResource("Status.ScenesTabxaml.2", entries.Count, gen2, gen3);
    }

    /// <summary>Restores a visible native row without replacing the logical map, layer choices or render request.</summary>
    private void SynchronizeSceneSelection()
    {
        var updating = _updatingSceneProjection;
        _updatingSceneProjection = true;
        try
        {
            FileList.SelectedItem = _selected is not null && _sceneFilter.VisibleItems.Contains(_selected)
                ? _selected : null;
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
            _sceneFilter.SetFilter(SearchToolbar.Query, SceneGenerationVisible);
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
            new(nameof(SceneGeneration.Generation3), "Scene.FilterGeneration3", generation3)
        ]);
    }

    /// <summary>Reads shared visibility decisions without decoding a scene or changing layer selection.</summary>
    /// <param name="entry">The exact discovered scene occurrence.</param>
    /// <returns>Whether the corresponding generation is visible; unknown future generations remain visible.</returns>
    private bool SceneGenerationVisible(SceneEntry entry) => entry.Generation switch
    {
        SceneGeneration.Generation2 => _sceneTypes.IsSelected(nameof(SceneGeneration.Generation2)),
        SceneGeneration.Generation3 => _sceneTypes.IsSelected(nameof(SceneGeneration.Generation3)),
        _ => true
    };

    /// <summary>Refreshes the borrowed catalog projection after shared search input.</summary>
    /// <param name="sender">The retained shared toolbar.</param><param name="args">The query-change notification.</param>
    private void SceneSearch_Changed(object? sender, EventArgs args) => ApplySceneFilter();

    /// <summary>Refreshes scene visibility after shared type decisions change, retaining preview and export identities.</summary>
    /// <param name="sender">The retained shared type selection.</param><param name="args">The committed option or selection notification.</param>
    private void SceneTypes_Changed(object? sender, EventArgs args) => ApplySceneFilter();

    /// <summary>Binds metadata captions for a realized or recycled row through the existing shared localization owner.</summary>
    /// <param name="sender">The shared row whose summary follows the current display language.</param>
    /// <param name="args">The new original scene occurrence, or null when its container is retired.</param>
    private void SceneSummary_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not SceneEntry entry)
        {
            UiText.SetValue(sender, BrowserRowView.SummaryProperty, string.Empty);
            return;
        }
        var directory = Path.GetDirectoryName(entry.RelativePath);
        if (string.IsNullOrEmpty(directory))
            UiText.Bind(sender, BrowserRowView.SummaryProperty, "Scene.BrowserGeneration", (int)entry.Generation);
        else
            UiText.Bind(sender, BrowserRowView.SummaryProperty, "Scene.BrowserGenerationDirectory", (int)entry.Generation, directory);
    }

    /// <summary>Prepares the selected scene through its existing render owner and captures source authority before awaiting.</summary>
    /// <param name="sender">The retained scene list.</param>
    /// <param name="e">The native selection change.</param>
    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _updatingSceneProjection || _sceneFilter.IsUpdating || _disposed || Workflow.IsClosing)
        {
            return;
        }

        SceneEntry? requested = null;

        var revision = ++_renderStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _renderStatusRevision && requested is not null && ReferenceEquals(_selected, requested));
        try
        {
            if (FileList.SelectedItem is not SceneEntry row)
            {
                // Ctrl+click clears the selection; the preview and the export button must not keep
                // offering the room that is no longer selected.
                _renderJob.Cancel();
                _selected = null;
                _mapPresentation = null;
                ExportSelectedButton.IsEnabled = false;
                Preview.Clear();
                ResetDetails();
                ResetLayers();
                ReplaceCurrent(null);
                return;
            }

            requested = row;
            _selected = requested;
            _mapPresentation = null;
            ExportSelectedButton.IsEnabled = true;
            Preview.Clear();
            ResetDetails();
            ResetLayers();
            ReplaceCurrent(null);
            Preview.SetLoading(true);

            var entry = requested;
            var root = _root;
            if (root is null)
            {
                Preview.SetLoading(false);
                return;
            }

            await Track(RenderMapAsync(entry, root, new SceneCompositorOptions()));
        }
        catch (OperationCanceledException) when (_disposed || _mapSource?.CancellationToken.IsCancellationRequested == true) { return; }
        catch (Exception ex)
        {
            // A superseded handler can finish after a newer selection. It owns neither the current
            // spinner nor its error surface, so only the still-selected request may update them.
            if (_disposed || Workflow.IsClosing || requested is null || !ReferenceEquals(_selected, requested))
            {
                return;
            }

            Preview.Clear();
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
        if (_disposed || _mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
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
