using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.Core.Browsing;
using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.WinUI.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>
///     Browses Nighty Nightmare's generation-4 level files and previews their fixed walk-grid raster.
/// </summary>
public sealed partial class Gen4Tab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private BrowserSnapshot? _mapSource;
    private Gen4MapPresentation? _mapPresentation;
    private readonly long _mapVisibilityToken;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private ExportJobPresenter<Gen4LevelExportRequest, OperationAttempt<bool>>? _export;
    private readonly List<Task> _pending = [];
    private Task? _disposeTask;
    private long _catalogGeneration;
    private long _exportRevision;
    private readonly ExclusiveWorkflowOperation _exportActions;
    private readonly ExclusiveWorkflowOperation _destinationActions;
    private readonly LatestOnlyJob _renderJob = new();
    private readonly BrowserTypeFilterSelection _gridTypes = new();
    private bool _updatingGridProjection;
    private readonly LatestOnlyJob _scanJob = new();
    private bool _constructed;
    private bool _disposed;

    private IReadOnlyList<Gen4LevelEntry> _entries = [];
    private SharedFolderBinding? _folder;
    private long _renderStatusRevision;
    private string? _root;
    private Gen4LevelEntry? _selected;

    /// <summary>Creates the retained grid controls; window services are supplied separately before loading.</summary>
    public Gen4Tab()
    {
        _exportActions = new(RefreshExportAvailability, RefreshExportAvailability, ReportExportCommandFailure);
        _destinationActions = new(static () => { }, static () => { }, ReportExportCommandFailure);
        InitializeComponent();
        RefreshGridTypes(0, 0);
        _gridTypes.Changed += OnGridTypesChanged;
        InitializeGridTable();
        InitializeObjectTable();
        SearchToolbar.SearchChanged += GridSearch_Changed;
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
        foreach (var item in ExportFormatBox.Items.OfType<ComboBoxItem>())
            context.Window.Localization.BindChoice(item, "Export.SceneFormat." + (string)item.Tag);
        ExportDestination.Initialize(context.Window.Localization, "Gen4.Export.Destination");
        SearchToolbar.InitializeSearch(context.Window.Localization);
        ObjectSearchToolbar.InitializeSearch(context.Window.Localization);
        GridTypeFilters.Initialize(_gridTypes, context.Window.Localization, "Gen4.Filter.Kinds");
        context.Workspace.Changed += OnSourceChanged;
        _export = new ExportJobPresenter<Gen4LevelExportRequest, OperationAttempt<bool>>(new RecoverableOperation<Gen4LevelExportRequest, bool>(new Gen4LevelExportOperation(),
                static error => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization,
            static result => result.IsSuccess && result.Value);
        Workspace.Initialize(context.Window.Localization,
            "Gui.Gen4Tab.Generation4levels.Text", "Gui.Gen4Tab.DetailsPanelItem.Text", "Gen4");
    }

    /// <summary>Whether this pane's catalog loads and their retained source cleanup have retired.</summary>
    internal bool FolderSourceRetired => _folder?.IsRetired != false;

    /// <summary>Drains catalog ownership independently of this pane's one-time native teardown.</summary>
    /// <returns>A shared drain or a retry of unfinished final-lease cleanup.</returns>
    internal ValueTask RetireFolderSourceAsync() => _folder?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <summary>Cancels and drains exports, scans and renders before this pane's window services retire.</summary>
    /// <returns>The same complete shutdown task on every call, including any cleanup failures.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        _exportRevision++;
        _ = DisposeCoreAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Attempts independent releases and always waits for admitted background work.</summary>
    /// <param name="completion">The shutdown marker published before native callbacks can reenter.</param>
    /// <returns>Completion after all tracked work and release attempts settle.</returns>
    private async Task DisposeCoreAsync(TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        Task exportActions = Task.CompletedTask;
        try { exportActions = _exportActions.DisposeAsync().AsTask(); }
        catch (Exception error) { failures.Add(error); }
        Task destinationActions = Task.CompletedTask;
        try { destinationActions = _destinationActions.DisposeAsync().AsTask(); }
        catch (Exception error) { failures.Add(error); }

        // Retains one release failure while allowing independent releases to continue.
        void Detach(Action release)
        {
            try { release(); }
            catch (Exception error) { failures.Add(error); }
        }

        Detach(() => _export?.Cancel());
        Detach(_scanJob.Cancel);
        Detach(_renderJob.Cancel);
        var actions = Task.WhenAll(exportActions, destinationActions);
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));

        Task exportRetirement = Task.CompletedTask;
        try { exportRetirement = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception error) { failures.Add(error); }
        Task toolbarRetirement = Task.CompletedTask;
        try { toolbarRetirement = SearchToolbar.DisposeAsync().AsTask(); }
        catch (Exception error) { failures.Add(error); }
        Task objectToolbarRetirement = Task.CompletedTask;
        try { objectToolbarRetirement = ObjectSearchToolbar.DisposeAsync().AsTask(); }
        catch (Exception error) { failures.Add(error); }

        Detach(() => Loaded -= OnLoaded);
        Detach(() => SearchToolbar.SearchChanged -= GridSearch_Changed);
        Detach(() => _gridTypes.Changed -= OnGridTypesChanged);
        Detach(GridTypeFilters.Dispose);
        if (_workflowContext is { } context)
            Detach(() => context.Workspace.Changed -= OnSourceChanged);
        Detach(RetireGridTable);
        Detach(RetireObjectTable);
        _entries = [];
        _selected = null;
        _root = null;
        Detach(() => UnregisterPropertyChangedCallback(VisibilityProperty, _mapVisibilityToken));
        Task folderRetirement;
        try { folderRetirement = RetireFolderSourceAsync().AsTask(); }
        catch (Exception error) { folderRetirement = Task.FromException(error); }
        Detach(_scanJob.Dispose);
        Detach(_renderJob.Dispose);
        Detach(Workspace.Dispose);
        Detach(SummaryDetails.Dispose);
        try
        {
            var drain = Task.WhenAll(_pending.Append(exportRetirement).Append(toolbarRetirement)
                .Append(objectToolbarRetirement).Append(folderRetirement)
                .Append(_scanJob.DisposeAsync().AsTask()).Append(_renderJob.DisposeAsync().AsTask()));
            await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            if (drain.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
            else if (drain.IsCanceled) failures.Add(new TaskCanceledException(drain));
        }
        catch (Exception error) { failures.Add(error); }
        Detach(Preview.Dispose);
        _mapPresentation = null;
        _mapSource = null;
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(new AggregateException("Grid workflow cleanup failed.", failures));
    }

    /// <summary>Publishes a drain marker before admitting scan or render work that may reenter native controls.</summary>
    /// <param name="start">The existing operation, including its presentation and error handling.</param>
    /// <returns>Its completion and failure, or immediate completion after disposal.</returns>
    private Task Track(Func<Task> start)
    {
        if (_disposed) return Task.CompletedTask;
        _pending.RemoveAll(task => task.IsCompleted);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.Add(completion.Task);
        _ = CompleteTrackedAsync(start, completion);
        return completion.Task;
    }

    /// <summary>Completes a previously published marker after an admitted operation settles.</summary>
    /// <param name="start">The operation to invoke exactly once.</param>
    /// <param name="completion">The marker retained by shutdown and returned to the original caller.</param>
    /// <returns>Completion after success or the original failure has been published.</returns>
    private static async Task CompleteTrackedAsync(Func<Task> start, TaskCompletionSource completion)
    {
        try { await start(); completion.TrySetResult(); }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Initializes the retained inspector and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Grids pane.</param>
    /// <param name="e">The initial native loaded notification; a retired pane returns without creating owners.</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            Preview.SetPlaceholderKey("Viewer.IdleGrid");

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(Gen4Tab), path => FolderText.Text = path, LoadAsync, cancelLoad: _scanJob.Cancel);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Opens the existing shared folder picker and lets source publication reload this pane.</summary>
    /// <param name="sender">The retained browse command.</param><param name="e">The native activation event.</param>
    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_folder is { } binding)
            {
                await binding.PickAsync();
            }
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Clears obsolete grid presentation and scans under the exact source's status authority.</summary>
    /// <param name="root">The captured source folder.</param>
    /// <param name="cancellationToken">The source lifetime, independent of navigation.</param>
    /// <param name="status">Status authority captured when the folder binding admitted this load.</param>
    /// <returns>The existing latest-only scan and publication.</returns>
    private Task LoadAsync(string root, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        if (_disposed) return Task.CompletedTask;
        ClearSourcePresentation();
        _mapSource = Workflow.Workspace.Session.Current;
        status.SetStatusResource("Status.Gen4Tabxaml.1");

        return Track(() => _scanJob.RunAsync(
            token => Gen4BrowserCatalog.Scan(root, token),
            entries => ShowCatalog(root, entries, status), cancellationToken));
    }

    /// <summary>Releases obsolete rows and previews immediately even while this retained pane is hidden.</summary>
    /// <param name="sender">The existing workspace that published a replacement source.</param>
    /// <param name="args">The source-publication notification.</param>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_disposed || _mapSource is not { } snapshot || Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        ClearSourcePresentation();
    }

    /// <summary>Cancels the old catalog, preview and export while retaining the user's search and category choices.</summary>
    private void ClearSourcePresentation()
    {
        _catalogGeneration++;
        _renderStatusRevision++;
        _mapSource = null;
        _mapPresentation = null;
        _exportRevision++;
        ReplaceObjectSource();
        _scanJob.Cancel();
        _renderJob.Cancel();
        _export?.Cancel();
        _export?.ClearPresentation();
        _selected = null;
        _root = null;
        _entries = [];
        ReplaceGridSource(_entries);
        RefreshGridTypes(0, 0);
        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = false;
        Preview.Clear();
        Preview.SetPlaceholderKey("Viewer.IdleGrid");
        ResetDetails();
    }

    /// <summary>Publishes the current grid catalog and its retained source-owned status.</summary>
    /// <param name="root">The scanned folder.</param>
    /// <param name="entries">Grid entries produced by the current scan.</param>
    /// <param name="status">The admitted source's publication service.</param>
    private void ShowCatalog(string root, IReadOnlyList<Gen4LevelEntry> entries, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        _root = root;
        _entries = entries;
        var marked = entries.Count(entry => entry.HasWalkGrid);

        _updatingGridProjection = true;
        try
        {
            RefreshGridTypes(entries.Count, marked);
            ReplaceGridSource(entries);
        }
        finally { _updatingGridProjection = false; }

        RefreshExportAvailability();
        status.SetStatusResource("Status.Gen4Tabxaml.2", entries.Count, marked, entries.Count - marked);
    }

    /// <summary>Provides catalog metadata to shared search without reopening or rendering a level.</summary>
    /// <param name="entry">The original discovered level occurrence.</param>
    /// <returns>Its names, paths, invariant object and property counts, and marked or empty grid category.</returns>
    private static IEnumerable<string?> GridSearchFields(Gen4LevelEntry entry) =>
        [entry.DisplayName, entry.Path, entry.RelativePath,
            entry.ObjectCount.ToString(CultureInfo.InvariantCulture) + " objects",
            entry.PropertyCount.ToString(CultureInfo.InvariantCulture) + " properties",
            entry.HasWalkGrid ? "marked grid" : "empty grid"];

    /// <summary>Restores the native row when visible without changing the logical grid, camera or layer state.</summary>
    private void SynchronizeGridSelection()
    {
        var updating = _updatingGridProjection;
        _updatingGridProjection = true;
        try
        {
            var retained = _selected is not null &&
                FileList.Items.Any(entry => ReferenceEquals(entry, _selected)) ? _selected : null;
            if (!ReferenceEquals(FileList.SelectedItem, retained)) FileList.SelectedItem = retained;
        }
        finally { _updatingGridProjection = updating; }
    }

    /// <summary>Updates visible rows while preserving the logical preview and complete export catalog.</summary>
    private void ApplyGridFilter()
    {
        if (!_constructed || _disposed) return;
        var updating = _updatingGridProjection;
        _updatingGridProjection = true;
        try
        {
            ApplyGridTableFilter();
            SynchronizeGridSelection();
        }
        finally { _updatingGridProjection = updating; }
    }

    /// <summary>Refreshes both category counts without resetting decisions or reopening source files.</summary>
    /// <param name="totalCount">The complete admitted catalog count, independent of visible rows.</param>
    /// <param name="markedCount">The catalog entries containing a walk grid.</param>
    private void RefreshGridTypes(int totalCount, int markedCount) => _gridTypes.ReplaceOptions(
        [new BrowserTypeFilterOption("marked", "Gen4.FilterMarked", markedCount),
            new BrowserTypeFilterOption("empty", "Gen4.FilterEmpty", totalCount - markedCount)]);

    /// <summary>Reads the shared category decisions without parsing the catalog row again.</summary>
    /// <param name="entry">The discovered level whose visibility is being projected.</param>
    /// <returns>Whether this level's grid category is visible, independently of preview and export selection.</returns>
    private bool GridKindVisible(Gen4LevelEntry entry) => _gridTypes.IsSelected(entry.HasWalkGrid ? "marked" : "empty");

    /// <summary>Applies the retained shared toolbar's current query.</summary>
    /// <param name="sender">The existing toolbar.</param><param name="args">Its search-change notification.</param>
    private void GridSearch_Changed(object? sender, EventArgs args) => ApplyGridFilter();

    /// <summary>Refreshes visibility after shared category decisions change while retaining the selected preview.</summary>
    /// <param name="sender">The retained shared category-selection owner.</param>
    /// <param name="args">Its committed selection or count notification.</param>
    private void OnGridTypesChanged(object? sender, EventArgs args)
    {
        if (!_updatingGridProjection) ApplyGridFilter();
    }

    /// <summary>Binds metadata for each realized or recycled row through the retained localization owner.</summary>
    /// <param name="sender">The shared row whose summary follows the current display language.</param>
    /// <param name="args">The original catalog occurrence, or null when its row is retired.</param>
    private void GridSummary_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not Gen4LevelEntry entry)
        {
            UiText.SetValue(sender, BrowserRowView.SummaryProperty, string.Empty);
            return;
        }
        UiText.Bind(sender, BrowserRowView.SummaryProperty, entry.HasWalkGrid ? "Gen4.BrowserMarked" : "Gen4.BrowserEmpty",
            entry.ObjectCount, entry.PropertyCount);
    }

    /// <summary>Tracks the selected grid's complete render and failure handling through shutdown.</summary>
    /// <param name="sender">The retained grid list.</param>
    /// <param name="e">The native selection change.</param>
    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _updatingGridProjection || FileTableBehavior.GetIsUpdating(GridTableHost) || _disposed)
        {
            return;
        }

        var requested = FileList.SelectedItem as Gen4LevelEntry;
        if (ReferenceEquals(_selected, requested)) return;
        await Track(() => ShowSelectedAsync(requested));
    }

    /// <summary>Rebuilds the selected preview when its object-marker option changes.</summary>
    /// <param name="sender">The existing marker option.</param>
    /// <param name="e">The native checked-state change.</param>
    private async void ObjectMarkers_Changed(object sender, RoutedEventArgs e)
    {
        if (_constructed && !_disposed && _selected is { } requested)
        {
            await Track(() => ShowSelectedAsync(requested));
        }
    }

    /// <summary>Renders the selected grid and presents failures only for its captured source and selection.</summary>
    /// <param name="requested">The exact logical selection, including a retained row hidden by the current filter.</param>
    /// <returns>Completion after the existing latest-only render job and its failure handling.</returns>
    private async Task ShowSelectedAsync(Gen4LevelEntry? requested)
    {
        var revision = ++_renderStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _renderStatusRevision && requested is not null && ReferenceEquals(_selected, requested));
        try
        {
            if (requested is null)
            {
                _renderJob.Cancel();
                _selected = null;
                _mapPresentation = null;
                ReplaceObjectSource();
                ExportSelectedButton.IsEnabled = false;
                Preview.Clear();
                Preview.SetPlaceholderKey("Viewer.IdleGrid");
                ResetDetails();
                return;
            }

            var sameEntry = ReferenceEquals(_selected, requested);
            _selected = requested;
            RefreshExportAvailability();
            if (!sameEntry)
            {
                _mapPresentation = null;
                ReplaceObjectSource();
                Preview.Clear();
            }
            ResetDetails();
            Preview.SetLoading(true);

            var includeObjectMarkers = ObjectMarkersCheckBox.IsChecked == true;
            if (_mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
            await using var lease = snapshot.AcquireLease();
            await _renderJob.RunAsync(
                token => Render(requested, includeObjectMarkers, token),
                ShowRender, snapshot.CancellationToken);
        }
        catch (OperationCanceledException) when (_disposed || _mapSource?.CancellationToken.IsCancellationRequested == true) { return; }
        catch (Exception ex)
        {
            if (_disposed || revision != _renderStatusRevision || requested is null || !ReferenceEquals(_selected, requested))
            {
                return;
            }

            _mapPresentation = null;
            ReplaceObjectSource();
            Preview.Clear();
            ResetDetails();
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Parses and renders one grid under the selected source's cancellation token.</summary>
    /// <param name="entry">The original catalog occurrence selected by the user.</param>
    /// <param name="includeObjectMarkers">Whether the existing renderer should include its optional object markers.</param>
    /// <param name="cancellationToken">The latest render and source lifetime.</param>
    /// <returns>The parsed level and prepared grid pixels for the same catalog occurrence.</returns>
    private static Gen4LevelRender Render(
        Gen4LevelEntry entry, bool includeObjectMarkers, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var source = File.OpenRead(entry.Path);
        var document = LevelFile.Parse(source, Path.GetFileName(entry.Path), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var grid = Gen4WalkGridRenderer.Render(document, includeObjectMarkers, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new Gen4LevelRender(entry, document, grid);
    }

    /// <summary>Publishes the current logical grid selection and retains its camera and map-layer choices on refresh.</summary>
    /// <param name="render">The completed render for an original catalog occurrence.</param>
    private void ShowRender(Gen4LevelRender render)
    {
        if (_disposed || !ReferenceEquals(_selected, render.Entry) ||
            _mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        var previous = _mapPresentation;
        var presentation = new Gen4MapPresentation(render.Document, render.Grid, snapshot, snapshot.Generation,
            render.Entry, render.Entry.RelativePath, previous);
        _mapPresentation = presentation;
        Preview.SetDocument(presentation.Document, presentation, presentation.Describe,
            preserveView: previous is not null && ReferenceEquals(previous.Domain, presentation.Domain),
            sourceCancellation: snapshot.CancellationToken);
        ReplaceObjectSource();

        ShowDetails(render, presentation.Domain, snapshot);
    }

    /// <summary>Switches retained summary, object lookup and export controls without replacing the map or inspection owner.</summary>
    /// <param name="sender">The inspector's selector.</param>
    /// <param name="args">The native selection notification.</param>
    private void PanelSelector_SelectionChanged(
        SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed || _disposed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        var showingObjects = ReferenceEquals(sender.SelectedItem, ObjectsPanelItem);
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        ObjectsPane.Visibility = showingObjects ? Visibility.Visible : Visibility.Collapsed;
        MapInspectionHost.Visibility = showingDetails || showingObjects ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = showingDetails || showingObjects ? Visibility.Collapsed : Visibility.Visible;
    }
}
