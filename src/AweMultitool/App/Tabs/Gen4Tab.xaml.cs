using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.Core.Browsing;
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.WinUI.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
///     Browses Nighty Nightmare's generation-4 level files and previews their fixed walk-grid raster.
/// </summary>
public sealed partial class Gen4Tab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private PanelWidthClamp? _panelClamp;
    private BrowserSnapshot? _mapSource;
    private Gen4MapPresentation? _mapPresentation;
    private readonly long _mapVisibilityToken;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private ExportJobPresenter<Gen4GridExportRequest>? _export;
    private readonly List<Task> _pending = [];
    private Task? _disposeTask;
    private long _catalogGeneration;
    private long _exportRevision;
    private bool _exportUiActive;
    private readonly LatestOnlyJob _renderJob = new();
    private readonly ObservableCollection<ListRow> _rows = [];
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
        InitializeComponent();
        FileList.ItemsSource = _rows;
        MapInspectionHost.Content = Preview.InspectionPanel;
        _mapVisibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            Preview.SetPresentationActive(Visibility == Visibility.Visible));
        Preview.SetPresentationActive(Visibility == Visibility.Visible);

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds the existing window and initializes shared side panels without loading or rebuilding content.</summary>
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
        _export = new ExportJobPresenter<Gen4GridExportRequest>(new Gen4GridExportOperation(),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization);
        BrowserPanel.Initialize(FilesColumn, BrowserSplitter, context.Window.Localization,
            "Gui.Gen4Tab.Generation4levels.Text", "Gen4.BrowserPanel");
        InspectorPanel.Initialize(SidePanelColumn, InspectorSplitter, context.Window.Localization,
            "Gui.Gen4Tab.DetailsPanelItem.Text", "Gen4.InspectorPanel", collapseToRight: true);
    }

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
        Task exportRetirement = Task.CompletedTask;
        try { exportRetirement = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception error) { failures.Add(error); }

        // Retains one release failure while allowing independent releases to continue.
        void Detach(Action release)
        {
            try { release(); }
            catch (Exception error) { failures.Add(error); }
        }

        Detach(() => Loaded -= OnLoaded);
        Detach(() => UnregisterPropertyChangedCallback(VisibilityProperty, _mapVisibilityToken));
        Detach(() => _folder?.Dispose());
        Detach(_scanJob.Dispose);
        Detach(_renderJob.Dispose);
        Detach(() => _panelClamp?.Dispose());
        Detach(BrowserPanel.Dispose);
        Detach(InspectorPanel.Dispose);
        Detach(SummaryDetails.Dispose);
        try
        {
            var drain = Task.WhenAll(_pending.Append(exportRetirement));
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

    /// <summary>Initializes the retained inspector, width clamp and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Grids pane.</param>
    /// <param name="e">The initial native loaded notification; a retired pane returns without creating owners.</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            _panelClamp = new PanelWidthClamp(ContentColumnsGrid, FilesColumn, PreviewColumn, SidePanelColumn);
            Preview.SetPlaceholderKey("Viewer.IdleGrid");

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(Gen4Tab), path => FolderText.Text = path, LoadAsync);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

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
        _catalogGeneration++;
        _mapSource = Workflow.Workspace.Session.Current;
        _mapPresentation = null;
        _exportRevision++;
        _exportUiActive = false;
        _renderJob.Cancel();
        _export?.Cancel();
        _export?.ClearPresentation();
        _selected = null;
        _root = null;
        _entries = [];
        _rows.Clear();
        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = false;
        Preview.Clear();
        Preview.SetPlaceholderKey("Viewer.IdleGrid");
        ResetDetails();
        status.SetStatusResource("Status.Gen4Tabxaml.1");

        return Track(() => _scanJob.RunAsync(
            token => Scan(root, token),
            entries => ShowCatalog(root, entries, status), cancellationToken));
    }

    private static List<Gen4LevelEntry> Scan(
        string root, CancellationToken cancellationToken)
    {
        var entries = new List<Gen4LevelEntry>();
        foreach (var path in Gen4Catalog.Levelfiles(root))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var data = File.ReadAllBytes(path);
                cancellationToken.ThrowIfCancellationRequested();
                if (!LevelFile.IsLevelFile(data))
                {
                    continue;
                }

                var document = LevelFile.Parse(data, Path.GetFileName(path));
                var levelDirectory = Path.GetDirectoryName(path)!;
                var area = Path.GetFileName(Path.GetDirectoryName(levelDirectory));
                entries.Add(new Gen4LevelEntry
                {
                    Path = path,
                    RelativePath = Path.GetRelativePath(root, path),
                    DisplayName = string.IsNullOrEmpty(area)
                        ? document.Name
                        : $"{area} · {document.Name}",
                    ObjectCount = document.Objects.Count,
                    PropertyCount = document.Objects.Sum(entity => entity.Properties.Count),
                    HasWalkGrid = document.HasWalkGrid
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // One unreadable candidate does not make the rest of the install disappear.
            }
        }

        entries.Sort(static (left, right) =>
            StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath));
        return entries;
    }

    /// <summary>Publishes the current grid catalog and its retained source-owned status.</summary>
    /// <param name="root">The scanned folder.</param>
    /// <param name="entries">Grid entries produced by the current scan.</param>
    /// <param name="status">The admitted source's publication service.</param>
    private void ShowCatalog(string root, List<Gen4LevelEntry> entries, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        _root = root;
        _entries = entries;

        foreach (var entry in entries)
        {
            _rows.Add(new Gen4LevelRow
            {
                Entry = entry,
                DisplayName = entry.DisplayName,
                Summary = $"{entry.ObjectCount:N0} object(s) · " +
                          (entry.HasWalkGrid ? "marked grid" : "empty grid")
            });
        }

        var marked = entries.Count(entry => entry.HasWalkGrid);
        ExportAllButton.IsEnabled = marked > 0 && !_exportUiActive;
        status.SetStatusResource("Status.Gen4Tabxaml.2", entries.Count, marked, entries.Count - marked);
    }

    /// <summary>Tracks the selected grid's complete render and failure handling through shutdown.</summary>
    /// <param name="sender">The retained grid list.</param>
    /// <param name="e">The native selection change.</param>
    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed)
        {
            return;
        }

        await Track(ShowSelectedAsync);
    }

    /// <summary>Rebuilds the selected preview when its object-marker option changes.</summary>
    /// <param name="sender">The existing marker option.</param>
    /// <param name="e">The native checked-state change.</param>
    private async void ObjectMarkers_Changed(object sender, RoutedEventArgs e)
    {
        if (_constructed && !_disposed && FileList.SelectedItem is Gen4LevelRow)
        {
            await Track(ShowSelectedAsync);
        }
    }

    /// <summary>Renders the selected grid and presents failures only for its captured source and selection.</summary>
    /// <returns>Completion after the existing latest-only render job and its failure handling.</returns>
    private async Task ShowSelectedAsync()
    {
        Gen4LevelEntry? requested = null;
        var revision = ++_renderStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _renderStatusRevision && requested is not null && ReferenceEquals(_selected, requested));
        try
        {
            if (FileList.SelectedItem is not Gen4LevelRow row)
            {
                _renderJob.Cancel();
                _selected = null;
                _mapPresentation = null;
                ExportSelectedButton.IsEnabled = false;
                Preview.Clear();
                Preview.SetPlaceholderKey("Viewer.IdleGrid");
                ResetDetails();
                return;
            }

            requested = row.Entry;
            var sameEntry = ReferenceEquals(_selected, requested);
            _selected = requested;
            ExportSelectedButton.IsEnabled = requested.HasWalkGrid && !_exportUiActive;
            if (!sameEntry)
            {
                _mapPresentation = null;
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

            Preview.Clear();
            ResetDetails();
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    private static Gen4LevelRender Render(
        Gen4LevelEntry entry, bool includeObjectMarkers, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = File.ReadAllBytes(entry.Path);
        cancellationToken.ThrowIfCancellationRequested();
        var document = LevelFile.Parse(data, Path.GetFileName(entry.Path));
        cancellationToken.ThrowIfCancellationRequested();
        var grid = Gen4WalkGridRenderer.Render(document, includeObjectMarkers, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new Gen4LevelRender(entry, document, grid);
    }

    private void ShowRender(Gen4LevelRender render)
    {
        if (_disposed || _mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        var previous = _mapPresentation;
        var presentation = new Gen4MapPresentation(render.Document, render.Grid, snapshot, snapshot.Generation,
            render.Entry, render.Entry.RelativePath, previous);
        _mapPresentation = presentation;
        Preview.SetDocument(presentation.Document, presentation, presentation.Describe,
            preserveView: previous is not null && ReferenceEquals(previous.Domain, presentation.Domain),
            sourceCancellation: snapshot.CancellationToken);

        ShowDetails(render, presentation.Domain, snapshot);
    }

    /// <summary>Switches the retained inspector between grid details and contextual export controls.</summary>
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
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = showingDetails ? Visibility.Collapsed : Visibility.Visible;
    }
}
