using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Images;
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Gen4;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
///     Browses Nighty Nightmare's generation-4 level files and previews their fixed walk-grid raster.
/// </summary>
public sealed partial class Gen4Tab : UserControl, IDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private PanelWidthClamp? _panelClamp;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private readonly ExportRun _export;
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

    public Gen4Tab()
    {
        InitializeComponent();
        FileList.ItemsSource = _rows;
        _export = new ExportRun(ExportProgress, ExportStatus);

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
        BrowserPanel.Initialize(FilesColumn, BrowserSplitter, context.Window.Localization,
            "Gui.Gen4Tab.Generation4levels.Text", "Gen4.BrowserPanel");
        InspectorPanel.Initialize(SidePanelColumn, InspectorSplitter, context.Window.Localization,
            "Gui.Gen4Tab.DetailsPanelItem.Text", "Gen4.InspectorPanel", collapseToRight: true);
    }

    /// <summary>Detaches retained layout owners and cancels this pane's existing source, render and export jobs.</summary>
    /// <remarks>The shared panels release their handlers without disposing content or the borrowed window/localization owners.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnLoaded;
        _panelClamp?.Dispose();
        BrowserPanel.Dispose();
        InspectorPanel.Dispose();
        _folder?.Dispose();
        _scanJob.Dispose();
        _renderJob.Dispose();
        _export.Dispose();
    }

    /// <summary>Initializes the retained inspector, width clamp and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Grids pane.</param>
    /// <param name="e">The initial native loaded notification; a retired pane returns without creating owners.</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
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
        _renderJob.Cancel();
        _export.Cancel();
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

        return _scanJob.RunAsync(
            token => Scan(root, token),
            entries => ShowCatalog(root, entries, status), cancellationToken);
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
        ExportAllButton.IsEnabled = marked > 0;
        status.SetStatusResource("Status.Gen4Tabxaml.2", entries.Count, marked, entries.Count - marked);
    }

    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed)
        {
            return;
        }

        await ShowSelectedAsync();
    }

    private async void ObjectMarkers_Changed(object sender, RoutedEventArgs e)
    {
        if (_constructed && FileList.SelectedItem is Gen4LevelRow)
        {
            await ShowSelectedAsync();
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
                ExportSelectedButton.IsEnabled = false;
                Preview.Clear();
                Preview.SetPlaceholderKey("Viewer.IdleGrid");
                ResetDetails();
                return;
            }

            requested = row.Entry;
            _selected = requested;
            ExportSelectedButton.IsEnabled = requested.HasWalkGrid;
            Preview.Clear();
            ResetDetails();
            Preview.SetLoading(true);

            var includeObjectMarkers = ObjectMarkersCheckBox.IsChecked == true;
            await _renderJob.RunAsync(
                token => Render(requested, includeObjectMarkers, token),
                ShowRender);
        }
        catch (Exception ex)
        {
            if (requested is null || !ReferenceEquals(_selected, requested))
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
        var bgra = BitmapHelper.ToPremultipliedBgra(grid.Image.Rgba);
        cancellationToken.ThrowIfCancellationRequested();
        return new Gen4LevelRender(entry, document, grid, bgra);
    }

    private void ShowRender(Gen4LevelRender render)
    {
        if (render.Grid.MarkedCells == 0 && render.Grid.ObjectMarkers.Count == 0)
        {
            Preview.Clear();
            Preview.SetPlaceholderKey("Viewer.EmptyGrid");
        }
        else
        {
            Preview.SetSource(BitmapHelper.CreateFromBgra(
                render.Grid.Image.Width, render.Grid.Image.Height, render.PremultipliedBgra));
        }

        ShowDetails(render);
    }

    private void PanelSelector_SelectionChanged(
        SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = showingDetails ? Visibility.Collapsed : Visibility.Visible;
    }
}
