using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Images;
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Scene;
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
public sealed partial class ScenesTab : UserControl, IDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private PanelWidthClamp? _panelClamp;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private readonly ExportRun _export;
    private readonly ObservableCollection<SceneLayerRow> _layers = [];
    private readonly LatestOnlyJob _renderJob = new();
    private readonly LatestOnlyJob _scanJob = new();
    private readonly ObservableCollection<ListRow> _scenes = [];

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

    public ScenesTab()
    {
        InitializeComponent();
        FileList.ItemsSource = _scenes;
        LayerList.ItemsSource = _layers;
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
            "Gui.ScenesTab.Scenes.Text", "Scenes.BrowserPanel");
        InspectorPanel.Initialize(SidePanelColumn, InspectorSplitter, context.Window.Localization,
            "Gui.ScenesTab.DetailsPanelItem.Text", "Scenes.InspectorPanel", collapseToRight: true);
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

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    /// <summary>Initializes the retained inspector, width clamp and source binding on its first mounted notification.</summary>
    /// <param name="sender">The mounted Scenes pane.</param>
    /// <param name="e">The initial native loaded notification; a retired pane returns without creating owners.</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            _panelClamp = new PanelWidthClamp(ContentColumnsGrid, FilesColumn, PreviewColumn, SidePanelColumn);

            Preview.SetPlaceholderKey("Viewer.IdleScene");

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(ScenesTab), path => FolderText.Text = path, LoadAsync);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScenesTab), ex);
        }
    }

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
            Workflow.Window.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    /// <summary>Replaces source-owned presentation and scans without granting inactive work another pane's footer.</summary>
    /// <param name="root">The captured source folder.</param>
    /// <param name="cancellationToken">The source lifetime, independent of navigation.</param>
    /// <param name="status">Status authority captured by the existing folder binding.</param>
    /// <returns>The existing latest-only catalog job.</returns>
    private Task LoadAsync(string root, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        // A folder change invalidates every path-backed piece of state immediately. The scan is
        // latest-only because two folder picks can overlap; only the newest folder may repopulate
        // the tab even if an older disk walk finishes last.
        _renderJob.Cancel();
        _export.Cancel();
        _selected = null;
        _current = null;
        _root = null;
        _entries = [];
        _scenes.Clear();
        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = false;
        Preview.Clear();
        ResetDetails();
        ResetLayers();
        status.SetStatusResource("Status.ScenesTabxaml.1");

        return _scanJob.RunAsync(
            token => SceneCatalog.Scan(root, token),
            entries => ShowCatalog(root, entries, status), cancellationToken);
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

        foreach (var entry in entries)
        {
            // The relative directory keeps same-stemmed rooms apart when the root spans more than one
            // install, which the eight-game media staging routinely does.
            var directory = Path.GetDirectoryName(entry.RelativePath);
            _scenes.Add(new SceneFileRow
            {
                Entry = entry,
                DisplayName = entry.Stem,
                Summary = $"generation {(int)entry.Generation}" +
                          (string.IsNullOrEmpty(directory) ? "" : $" · {directory}")
            });
        }

        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = _scenes.Count > 0;

        var gen3 = entries.Count(entry => entry.Generation == SceneGeneration.Generation3);
        var gen2 = entries.Count - gen3;
        status.SetStatusResource("Status.ScenesTabxaml.2", entries.Count, gen2, gen3);
    }

    /// <summary>Prepares the selected scene through its existing render owner and captures source authority before awaiting.</summary>
    /// <param name="sender">The retained scene list.</param>
    /// <param name="e">The native selection change.</param>
    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed)
        {
            return;
        }

        SceneEntry? requested = null;

        var revision = ++_renderStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _renderStatusRevision && requested is not null && ReferenceEquals(_selected, requested));
        try
        {
            if (FileList.SelectedItem is not SceneFileRow row)
            {
                // Ctrl+click clears the selection; the preview and the export button must not keep
                // offering the room that is no longer selected.
                _renderJob.Cancel();
                _selected = null;
                _current = null;
                ExportSelectedButton.IsEnabled = false;
                Preview.Clear();
                ResetDetails();
                ResetLayers();
                return;
            }

            requested = row.Entry;
            _selected = requested;
            _current = null;
            ExportSelectedButton.IsEnabled = true;
            Preview.Clear();
            ResetDetails();
            ResetLayers();
            Preview.SetLoading(true);

            var entry = requested;
            var root = _root;
            if (root is null)
            {
                Preview.SetLoading(false);
                return;
            }

            // Parse, resolve the art, and composite off the UI thread — the compositor returns a plain
            // CanvasImage and records, no XAML types — then wrap the pixels into a bitmap on the UI
            // thread in ShowComposite. LatestOnlyJob drops a superseded room's result.
            await _renderJob.RunAsync(
                token => Compose(entry, root, token),
                render => ShowComposite(render));
        }
        catch (Exception ex)
        {
            // A superseded handler can finish after a newer selection. It owns neither the current
            // spinner nor its error surface, so only the still-selected request may update them.
            if (requested is null || !ReferenceEquals(_selected, requested))
            {
                return;
            }

            _current = null;
            Preview.Clear();
            ResetDetails();
            ResetLayers();
            status.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    /// <summary>
    ///     Reads and composites one room. Runs on a thread-pool thread, so it touches no field and no XAML
    ///     type; <see cref="SceneArtLibrary.Missing" /> is captured after the render, once every layer and
    ///     the backdrop have been asked for.
    /// </summary>
    private static SceneRender Compose(
        SceneEntry entry, string root, CancellationToken cancellationToken = default)
        => Compose(entry, root, new SceneCompositorOptions(), cancellationToken);

    private static SceneRender Compose(
        SceneEntry entry,
        string root,
        SceneCompositorOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = File.ReadAllBytes(entry.Path);
        cancellationToken.ThrowIfCancellationRequested();
        var document = SceneFile.Parse(bytes, entry.Stem);
        cancellationToken.ThrowIfCancellationRequested();
        var art = SceneArtLibrary.ForScene(entry, root);
        cancellationToken.ThrowIfCancellationRequested();
        var composite = SceneCompositor.Render(document, art, options);
        cancellationToken.ThrowIfCancellationRequested();
        return new SceneRender(entry, document, composite, art.Missing, art.CanvasCount, options);
    }

    private void ShowComposite(SceneRender render)
    {
        _current = render;
        if (!ReferenceEquals(_layerEntry, render.Entry))
        {
            PopulateLayers(render);
        }

        var image = render.Composite.Image;
        Preview.SetSource(BitmapHelper.CreateFromRgba(image.Width, image.Height, image.Rgba));
        ShowDetails(render);
    }

    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed)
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
