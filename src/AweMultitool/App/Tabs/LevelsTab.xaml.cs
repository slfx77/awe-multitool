using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Workflows;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using System.Collections.ObjectModel;
using System.Globalization;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AweMultitool;

/// <summary>What a geometry container actually is.</summary>
public enum ContainerKind
{
    /// <summary>A place, paired with a <c>.gam</c> that positions everything in it.</summary>
    Level,

    /// <summary>
    ///     One prop out of an art kit. A container without a <c>.gam</c> is not a scene: each of its
    ///     shapes is modeled about its own origin and placed independently by whichever entity uses
    ///     it, so drawing them together stacks unrelated props on top of each other.
    /// </summary>
    Prop,

    /// <summary>A sky container, drawn around the camera rather than standing in the world.</summary>
    Sky
}

/// <summary>One entry in the container list: a whole level or sky, or a single prop out of a kit.</summary>
public sealed class LevelEntry
{
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    public required string Summary { get; init; }

    public int ShapeCount { get; init; }

    public ContainerKind Kind { get; init; }

    /// <summary>The explicit entity population for a level entry; null for props and skies.</summary>
    public LevelScenario? Scenario { get; init; }

    /// <summary>The chunk id of the one shape to draw, or -1 for the whole container.</summary>
    public int ShapeId { get; init; } = -1;

    /// <summary>Heading this entry sits under in the grouped list.</summary>
    public string Group => Kind switch
    {
        ContainerKind.Prop => "Props",
        ContainerKind.Sky => "Skies",
        _ => "Levels"
    };
}

/// <summary>
///     Lists the game's level containers and previews the selected one in the 3D viewer.
/// </summary>
public sealed partial class LevelsTab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private PanelWidthClamp? _panelClamp;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    /// <summary>
    ///     Jimmy's eye height in world units. Calibrated against the shipped art: a car measures 248
    ///     units tall and a house 1200, putting the scale near 165 units per meter.
    /// </summary>
    private const double WalkEyeHeight = 200;

    private readonly ObservableCollection<LevelEntry> _levels = [];
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private IWindowWorkflowServices? _catalogStatus;
    private CancellationTokenSource? _previewCts;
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
    private Func<ModelDocument, BrowserSnapshot?, long, Exception, Task>? _nativeFailureFallback;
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

    public LevelsTab()
    {
        InitializeComponent();
        LevelList.ItemsSource = _levels;
        Loaded += OnLoaded;

        // A checkbox declared IsChecked="True" raises Checked while the XAML tree is still being
        // built, so its handler runs before the rest of this control's fields exist.
        _constructed = true;
        UpdateLayerAvailability(null);
    }

    /// <summary>Binds the existing window and shared level list panel without replacing the scene or its viewer.</summary>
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
        context.Workspace.Changed += OnSourceChanged;
        BrowserPanel.Initialize(FilesColumn, BrowserSplitter, context.Window.Localization,
            "Gui.LevelsTab.Levels.Text", "Levels.BrowserPanel");
    }

    /// <summary>The selected invariant story gate, or <see langword="null" /> for the whole story.</summary>
    /// <remarks>Localized captions never determine the level's population or exported options.</remarks>
    private int? SelectedStoryProgress =>
        StoryCombo.SelectedItem is ComboBoxItem { Tag: int progress } ? progress : null;

    /// <summary>Attaches the two-column width clamp and existing source binding once for the live level pane.</summary>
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
        var entry = LevelList.SelectedItem;
        var catalog = _catalogStatus ?? Workflow.CaptureStatus(() => false);
        return WindowWorkflowContext.CaptureStatus(catalog,
            () => !_disposed && ReferenceEquals(LevelList.SelectedItem, entry));
    }

    /// <summary>Captures the exact preview request without acquiring a new source or cancellation owner.</summary>
    /// <param name="owner">The admitted preview cancellation owner.</param>
    /// <returns>A publisher invalidated by source, selection or request replacement.</returns>
    private IWindowWorkflowServices CapturePreviewStatus(CancellationTokenSource? owner)
    {
        var status = CaptureSelectionStatus();
        return WindowWorkflowContext.CaptureStatus(status, () => !_disposed && owner is not null &&
            ReferenceEquals(Volatile.Read(ref _previewCts), owner) && !owner.IsCancellationRequested);
    }

    /// <summary>Creates this pane's source binding once, including explicit startup before its first loaded event.</summary>
    private void EnsureFolderBinding()
    {
        if (_disposed || _folder is not null) return;
        _panelClamp = new PanelWidthClamp(ContentColumnsGrid, FilesColumn, PreviewColumn);
        _folder = new SharedFolderBinding(Workflow, this, nameof(LevelsTab),
            path => FolderText.Text = path, LoadLevelsAsync);
    }

    /// <summary>Supplies the window's existing device and services to the shared native scene implementation.</summary>
    /// <param name="graphics">The borrowed window graphics owner.</param>
    /// <param name="trace">Optional trace for an explicitly selected Levels diagnostic route.</param>
    internal void EnableNativePreview(Direct3D12Graphics graphics, Core.Diagnostics.ViewerParityTrace? trace = null)
    {
        if (_nativePresenter is not null) throw new InvalidOperationException("Native Levels was already configured.");
        _nativePresenter = new NativeModelPresenter(NativeLevelHost, graphics, Workflow.Window, trace);
        _nativePresenter.PresentationFailed += OnNativePresentationFailed;
        _nativePresenter.SetPresentationActive(_presentationActive);
    }

    /// <summary>Stops hidden native/browser playback, retaining the source, camera and deferred fallback.</summary>
    /// <param name="active">Whether the window currently presents this pane.</param>
    /// <returns>The activity transition, observed and drained by the containing window.</returns>
    internal async Task SetPresentationActiveAsync(bool active)
    {
        if (_disposed) return;
        _presentationActive = active;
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
        _catalogSourceCancellation = default;
        _catalogStatus = null;
        _selectingLevel = true;
        try
        {
            LevelList.SelectedItem = null;
            _levels.Clear();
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
        var previous = Interlocked.Exchange(ref _previewCts, null);
        _nativeFailureFallback = null;
        _resumeBrowserPreview = null;
        _presentedEntry = null;
        _recompositionCamera = null;
        ++_browserLoadSerial;
        _browserLoading = false;
        try { previous?.Cancel(); }
        finally { previous?.Dispose(); }
    }

    /// <summary>Retires both backends without initializing the browser or allocating an interchange payload.</summary>
    /// <returns>The complete native and browser clear operations.</returns>
    private Task ClearPreviewAsync()
    {
        ModelViewer.CaptureSource = null;
        ModelViewer.CaptureOptions = null;
        ModelViewer.SetLoading(false);
        ModelViewer.SetError(null);
        ModelViewer.SetInfo("");
        NativeLevelHost.Visibility = Visibility.Collapsed;
        ModelViewer.Visibility = Visibility.Visible;
        return Task.WhenAll(ModelViewer.ClearAsync(), _nativePresenter?.ClearAsync() ?? Task.CompletedTask);
    }

    /// <summary>Publishes asynchronous retirement once so shutdown drains preparation before releasing native owners.</summary>
    /// <returns>The same complete retirement for repeated calls.</returns>
    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    /// <summary>Unsubscribes sources, cancels requests and drains all work before retiring either viewer.</summary>
    /// <returns>Completion of ordered retirement; independent cleanup failures are aggregated.</returns>
    private async Task DisposeCoreAsync()
    {
        _disposed = true;
        List<Exception> failures = [];
        CollectCleanupFailure(() => Loaded -= OnLoaded, failures);
        if (_workflowContext is { } context)
            CollectCleanupFailure(() => context.Workspace.Changed -= OnSourceChanged, failures);
        CollectCleanupFailure(() => _panelClamp?.Dispose(), failures);
        CollectCleanupFailure(BrowserPanel.Dispose, failures);
        CollectCleanupFailure(() => _folder?.Dispose(), failures);
        if (_nativePresenter is not null)
            CollectCleanupFailure(() => _nativePresenter.PresentationFailed -= OnNativePresentationFailed, failures);
        CollectCleanupFailure(CancelPreview, failures);
        var pending = _pendingPreviews.ToArray();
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
    /// <param name="start">The source-owned operation, supplied with its published completion for dependent fallback.</param>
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
        _catalogSourceCancellation = cancellationToken;
        await _clearingPreview;
        cancellationToken.ThrowIfCancellationRequested();
        status.SetStatusResource("Status.LevelsTabxaml.2");

        // Anchor on the installed game: the disc root also holds the installer payload, and
        // scanning it turns up duplicate containers as well as taking far longer.
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);

        var found = await Task.Run(() =>
        {
            var entries = new List<LevelEntry>();
            foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var stream = File.OpenRead(file);
                    var chunks = OmtFile.Read(stream, cancellationToken).Entries;
                    var shapeChunks = chunks.Where(c => c.Directory == OmtFile.ShapeType).ToList();
                    if (shapeChunks.Count == 0)
                    {
                        continue;
                    }

                    entries.AddRange(Classify(file, chunks, shapeChunks));
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException)
                {
                    // Not a readable container; skip it rather than failing the whole scan.
                }
            }

            // Levels first, then the prop kits, then the skies; alphabetical within each, so a named
            // level can be found where its name says it will be. Ordering by size instead put level1
            // after level4c and scattered each level's own variants.
            return entries
                .OrderBy(x => x.Kind)
                .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || _catalogSourceCancellation != cancellationToken) return;

        _catalogStatus = status;
        _levels.Clear();
        foreach (var entry in found)
        {
            _levels.Add(entry);
        }

        status.SetStatusResource("Status.LevelsTabxaml.3", found.Count);
    }

    /// <summary>
    ///     Works out what a geometry container is, and turns a prop kit into one entry per prop.
    /// </summary>
    /// <remarks>
    ///     A container with a sibling <c>.gam</c> is a level: the entity file places its shapes in a
    ///     world. Without one there is no scene to assemble: each shape is modeled about its own
    ///     origin and positioned by whichever entity loads it, so listing the container as a level and
    ///     drawing all of it at once stacks unrelated props inside each other. <c>jeep.omt</c> is the
    ///     clearest case: its lawnmower sits entirely within the truck's bounds.
    /// </remarks>
    private static IEnumerable<LevelEntry> Classify(
        string file, IReadOnlyList<ArchiveEntry> chunks, List<ArchiveEntry> shapeChunks)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        var textures = chunks.Count(c => c.Directory == OmtFile.CanvasType);

        var scenarios = LevelAssembler.Scenarios(file);
        if (scenarios.Count > 0)
        {
            return scenarios.Select(scenario => new LevelEntry
            {
                Path = file,
                Scenario = scenario,
                DisplayName = scenario.EntityStem,
                ShapeCount = shapeChunks.Count,
                Kind = ContainerKind.Level,
                Summary = string.Equals(scenario.EntityStem, stem, StringComparison.OrdinalIgnoreCase)
                    ? $"{shapeChunks.Count} shape(s), {textures} texture(s)"
                    : $"scenario on {stem}.omt · {shapeChunks.Count} shape(s), {textures} texture(s)"
            });
        }

        if (GamClassTable.ForFile(file).IsSkyContainer(stem))
        {
            return
            [
                new LevelEntry
                {
                    Path = file,
                    DisplayName = stem,
                    ShapeCount = shapeChunks.Count,
                    Kind = ContainerKind.Sky,
                    Summary = $"sky · {textures} texture(s)"
                }
            ];
        }

        return shapeChunks.Select(shape => new LevelEntry
        {
            Path = file,
            DisplayName = $"{stem} · {shape.Name}",
            ShapeCount = 1,
            Kind = ContainerKind.Prop,
            ShapeId = shape.Id,
            Summary = $"prop from {stem}.omt"
        });
    }

    /// <summary>Refreshes the selected level while retaining the admitted request for failure publication.</summary>
    /// <param name="sender">The selection or layer control.</param><param name="e">The native control event.</param>
    private async void Layers_Changed(object sender, RoutedEventArgs e)
    {
        // Re-convert with the new settings. Every layer is resolved during scene assembly rather
        // than hidden at render time, so the level has to be rebuilt.
        IWindowWorkflowServices? status = null;
        try
        {
            if (_constructed && !_selectingLevel && LevelList.SelectedItem is LevelEntry)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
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
        if (_selectingLevel || _disposed) return;
        var selected = LevelList.SelectedItem;
        IWindowWorkflowServices? discoveryStatus = null;
        try
        {
            discoveryStatus = CaptureSelectionStatus();
            await TrackPreview(_ => RefillStoryPickerAsync());
            if (_disposed || !ReferenceEquals(selected, LevelList.SelectedItem)) return;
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
            previewStatus = CapturePreviewStatus(Volatile.Read(ref _previewCts));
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
            if (_constructed && !_refillingStory && !_selectingLevel && LevelList.SelectedItem is LevelEntry)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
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
        var entry = LevelList.SelectedItem as LevelEntry;
        UpdateLayerAvailability(entry);
        await using var lease = _folder?.AcquireCurrent();
        if (lease is null || lease.Snapshot.CancellationToken != _catalogSourceCancellation) return;
        var token = lease.Snapshot.CancellationToken;
        var gates = entry is { Kind: ContainerKind.Level, Scenario: { } scenario }
            ? await Task.Run(() => LevelAssembler.StoryGates(scenario), token)
            : [];
        token.ThrowIfCancellationRequested();
        if (_disposed || !ReferenceEquals(LevelList.SelectedItem, entry) || !_folder!.IsCurrent(lease.Snapshot)) return;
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
    }

    /// <summary>Offers only the layer controls that affect the selected kind of entry.</summary>
    /// <param name="entry">The current level, prop or sky, or null before selection.</param>
    private void UpdateLayerAvailability(LevelEntry? entry)
    {
        var level = entry?.Kind == ContainerKind.Level;
        SpritesCheckBox.IsEnabled = level;
        IconsCheckBox.IsEnabled = level;
        SkyCheckBox.IsEnabled = level;
        CollisionCheckBox.IsEnabled = entry is not null;
    }

    /// <summary>Creates a retained native choice whose numeric identity is independent of its display language.</summary>
    /// <param name="progress">The original story gate, or null for the whole-story option.</param>
    /// <returns>The option with its existing-window visual and accessibility bindings already applied.</returns>
    private ComboBoxItem CreateStoryOption(int? progress)
    {
        var key = progress.HasValue ? "Levels.Story.Progress" : "Levels.Story.Whole";
        object?[] arguments = progress.HasValue ? [progress.Value] : [];
        var label = new TextBlock();
        var item = new ComboBoxItem { Tag = progress, Content = label };
        var localization = Workflow.Window.Localization;
        localization.Bind(label, TextBlock.TextProperty, key, arguments);
        localization.Bind(item, AutomationProperties.NameProperty, key, arguments);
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

    /// <summary>Prepares exact source-owned geometry before choosing an admitted viewer; GLB creation is deferred.</summary>
    /// <param name="preserveCamera">Whether this is a layer/story recomposition.</param>
    /// <param name="propagateFailure">Whether invalid fixture input must fail startup.</param>
    /// <param name="completion">This operation's lifetime, awaited by late native failure fallback.</param>
    /// <returns>Completion after the selected viewer has adopted the prepared data.</returns>
    private async Task ShowSelectedCoreAsync(bool preserveCamera, bool propagateFailure, Task completion)
    {
        if (_disposed) return;
        if (LevelList.SelectedItem is not LevelEntry entry)
        {
            CancelPreview();
            await ClearPreviewAsync();
            return;
        }
        await using var lease = _folder?.AcquireCurrent();
        if (lease is null || lease.Snapshot.CancellationToken != _catalogSourceCancellation) return;
        var snapshot = lease.Snapshot;
        preserveCamera &= ReferenceEquals(_presentedEntry, entry);
        var retainedCamera = preserveCamera ? _nativePresenter?.CaptureCameraState() ?? _recompositionCamera : null;
        _recompositionCamera = retainedCamera;
        var preserveBrowserCamera = preserveCamera && ModelViewer.Visibility == Visibility.Visible;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken);
        var token = cts.Token;
        var previous = Interlocked.Exchange(ref _previewCts, cts);
        var status = CapturePreviewStatus(cts);
        _nativeFailureFallback = null;
        _resumeBrowserPreview = null;
        ++_browserLoadSerial;
        _browserLoading = false;
        var clear = preserveCamera ? Task.CompletedTask : ClearPreviewAsync();
        if (previous is not null)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }
        await Task.WhenAll(clear, _clearingPreview);
        if (!IsCurrent(entry, cts, snapshot, token)) return;
        var options = new LevelAssemblyOptions
        {
            IncludeCollision = CollisionCheckBox.IsChecked == true,
            IncludeSprites = SpritesCheckBox.IsChecked == true,
            IncludeEntityMeshes = SpritesCheckBox.IsChecked == true,
            IncludeEditorIcons = IconsCheckBox.IsChecked == true,
            IncludeSky = SkyCheckBox.IsChecked == true,
            StoryProgress = SelectedStoryProgress
        };
        ModelViewer.SetError(null);
        ModelViewer.SetLoading(true);
        ModelViewer.SetInfoResource("Viewer.ConvertingModel", entry.DisplayName);
        try
        {
            var result = await Task.Run(() => LevelPreviewBuilder.Build(entry.Path, entry.Scenario,
                entry.Kind == ContainerKind.Prop ? entry.ShapeId : null, options, token), token);
            if (!IsCurrent(entry, cts, snapshot, token)) return;
            var preparation = new ModelPreviewPreparation(result.Document, frames: 1);
            ModelViewer.SetLoading(false);
            ModelViewer.CaptureSource = entry.Path;
            var captureOptions = CaptureOptionsFor(entry, options);
            ModelViewer.CaptureOptions = captureOptions;
            if (_nativePresenter is not null)
            {
                _nativeFailureFallback = (document, failedSource, request, failure) =>
                    HandleNativeFailureAsync(document, failedSource, request, failure, preparation, result,
                        entry, cts, snapshot, status, completion, token);
                NativeLevelHost.Visibility = Visibility.Visible;
                ModelViewer.Visibility = Visibility.Collapsed;
                await ModelViewer.SetPresentationActiveAsync(false);
                if (!IsCurrent(entry, cts, snapshot, token)) return;
                _nativePresenter.SetPresentationActive(_presentationActive);
                var mapCoordinates = entry is { Kind: ContainerKind.Level, Scenario: { } scenario }
                    ? LevelMapCoordinates.Create(scenario)
                    : null;
                if (await _nativePresenter.TryShowAsync(result.Document, snapshot, preserveCamera,
                    (float)WalkEyeHeight, retainedCamera, new NativeCaptureCommand(entry.Path, captureOptions), mapCoordinates, token))
                {
                    if (!IsCurrent(entry, cts, snapshot, token)) return;
                    _presentedEntry = entry;
                    PublishLoaded(status, entry, result);
                    return;
                }
                if (!IsCurrent(entry, cts, snapshot, token)) return;
                _nativeFailureFallback = null;
                await _nativePresenter.ClearAsync();
            }
            if (!IsCurrent(entry, cts, snapshot, token)) return;
            await ShowBrowserPreparedAsync(preparation, result, entry, cts, snapshot, status,
                preserveBrowserCamera, propagateFailure, token);
        }
        catch (OperationCanceledException) when (!propagateFailure) { /* Replaced source or selection. */ }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException)
        {
            if (IsCurrent(entry, cts, snapshot, token))
            {
                _nativeFailureFallback = null;
                if (_nativePresenter is not null) await _nativePresenter.ClearAsync();
                if (IsCurrent(entry, cts, snapshot, token))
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

    /// <summary>Checks the exact row, request and source before asynchronous work can publish.</summary>
    /// <param name="entry">The original row.</param><param name="owner">Its original cancellation owner.</param>
    /// <param name="snapshot">The retained original source.</param><param name="token">The captured linked token.</param>
    /// <returns>Whether this operation still owns presentation authority.</returns>
    private bool IsCurrent(LevelEntry entry, CancellationTokenSource owner, BrowserSnapshot snapshot, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && ReferenceEquals(LevelList.SelectedItem, entry) &&
        ReferenceEquals(Volatile.Read(ref _previewCts), owner) && _folder?.IsCurrent(snapshot) == true;

    /// <summary>Forwards one current native failure into tracked application-specific fallback.</summary>
    /// <param name="document">The adopted model identity.</param><param name="snapshot">Its source.</param>
    /// <param name="request">The failed native request.</param><param name="failure">The renderer failure.</param>
    private void OnNativePresentationFailed(ModelDocument document, BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (_disposed || _nativeFailureFallback is not { } fallback) return;
        var status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
        ObserveDeferred(TrackPreview(_ => fallback(document, snapshot, request, failure)), status);
    }

    /// <summary>Retains source ownership while a failed native adoption settles, then runs the existing fallback once.</summary>
    /// <param name="document">The failed model identity.</param><param name="failedSource">The failed source identity.</param>
    /// <param name="request">The exact native request.</param><param name="failure">The original diagnostic.</param>
    /// <param name="preparation">The existing prepared data; geometry is not decoded again.</param>
    /// <param name="result">The original assembly statistics and warnings.</param><param name="entry">The original row.</param>
    /// <param name="owner">The original selection owner.</param><param name="snapshot">The original source.</param>
    /// <param name="status">The captured publisher.</param><param name="initialCompletion">The initial tracked adoption.</param>
    /// <param name="token">The selection lifetime.</param><returns>The observed fallback and source cleanup.</returns>
    private async Task HandleNativeFailureAsync(ModelDocument document, BrowserSnapshot? failedSource, long request,
        Exception failure, ModelPreviewPreparation preparation, LevelAssemblyResult result, LevelEntry entry,
        CancellationTokenSource owner, BrowserSnapshot snapshot, IWindowWorkflowServices status,
        Task initialCompletion, CancellationToken token)
    {
        if (!ReferenceEquals(failedSource, snapshot) || !ReferenceEquals(document, result.Document) ||
            !IsCurrent(entry, owner, snapshot, token)) return;
        await using var lease = snapshot.AcquireLease();
        try { await initialCompletion; }
        catch (Exception) { return; } // The initial operation already owns its failure report.
        if (!IsCurrent(entry, owner, snapshot, token) || _nativePresenter?.IsCurrent(document, snapshot, request) != true) return;
        _nativeFailureFallback = null;
        Report(failure, status);
        await _nativePresenter.ClearAsync();
        if (!IsCurrent(entry, owner, snapshot, token)) return;
        await ShowBrowserPreparedAsync(preparation, result, entry, owner, snapshot, status,
            preserveCamera: false, propagateFailure: false, token);
    }

    /// <summary>Defers browser serialization while hidden and retains the same prepared output when navigation resumes.</summary>
    /// <param name="preparation">Owned normalized data and lazy GLB output.</param><param name="result">Assembly diagnostics.</param>
    /// <param name="entry">The original row.</param><param name="owner">The selection owner.</param>
    /// <param name="snapshot">The caller-retained source.</param><param name="status">The captured publisher.</param>
    /// <param name="preserveCamera">Retains this same browser scene's view when recomposing layers.</param>
    /// <param name="propagateFailure">Whether empty fixture geometry fails startup.</param>
    /// <param name="token">The selection lifetime.</param><returns>Completed adoption or inactive deferral.</returns>
    private async Task ShowBrowserPreparedAsync(ModelPreviewPreparation preparation, LevelAssemblyResult result,
        LevelEntry entry, CancellationTokenSource owner, BrowserSnapshot snapshot, IWindowWorkflowServices status,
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
            var message = $"{entry.DisplayName} has no drawable geometry.";
            _resumeBrowserPreview = null;
            ModelViewer.SetError(message);
            await ModelViewer.ClearAsync(message);
            if (propagateFailure) throw new InvalidDataException(message);
            return;
        }
        if (result.SpriteCount + result.MeshCount > 0)
            ModelViewer.SetInfoResource("Viewer.LevelEntityInfo", entry.ShapeCount, output.Triangles,
                result.Document.Textures.Count, result.SpriteCount, result.MeshCount, output.Glb.Length / 1024);
        else
            ModelViewer.SetInfoResource("Viewer.LevelInfo", entry.ShapeCount, output.Triangles,
                result.Document.Textures.Count, output.Glb.Length / 1024);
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
    /// <param name="entry">The original row.</param><param name="owner">The original selection owner.</param>
    /// <param name="snapshot">The original source.</param><param name="status">The original publisher.</param>
    /// <param name="preserveCamera">Same-scene camera policy.</param><param name="propagateFailure">Explicit startup failure policy.</param>
    /// <param name="token">The captured lifetime.</param><returns>The resumed load and lease cleanup.</returns>
    private async Task ResumeBrowserPreparedAsync(ModelPreviewPreparation preparation, LevelAssemblyResult result,
        LevelEntry entry, CancellationTokenSource owner, BrowserSnapshot snapshot, IWindowWorkflowServices status,
        bool preserveCamera, bool propagateFailure, CancellationToken token)
    {
        if (!IsCurrent(entry, owner, snapshot, token)) return;
        await using var lease = snapshot.AcquireLease();
        await ShowBrowserPreparedAsync(preparation, result, entry, owner, snapshot, status,
            preserveCamera, propagateFailure, token);
    }

    /// <summary>Preserves the existing loaded-level message and first assembly warning for either backend.</summary>
    /// <param name="status">The original publisher.</param><param name="entry">The original row.</param>
    /// <param name="result">The original assembly diagnostics.</param>
    private static void PublishLoaded(IWindowWorkflowServices status, LevelEntry entry, LevelAssemblyResult result) =>
        status.SetStatus(result.Warnings.Count > 0
            ? $"Loaded {entry.DisplayName}. {result.Warnings[0]}" : $"Loaded {entry.DisplayName}.");

    /// <summary>Uses the actual source catalog, layer controls and preview path for an explicit Levels diagnostic.</summary>
    /// <param name="path">The exact OMT container.</param><param name="options">Explicit layer and story choices.</param>
    /// <param name="shapeId">One prop chunk, or null for a level/sky.</param>
    /// <param name="scenarioName">An explicitly selected scenario when several populations share a container.</param>
    /// <returns>The same preview adoption used by ordinary selection.</returns>
    /// <exception cref="InvalidOperationException">The entry is absent or ambiguous.</exception>
    internal async Task OpenParitySourceAsync(string path, LevelAssemblyOptions options, int? shapeId, string? scenarioName)
    {
        EnsureFolderBinding();
        await using var lease = _folder!.AcquireCurrent() ?? throw new InvalidOperationException("Open the Levels source first.");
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
            LevelList.SelectedItem = selected;
            await TrackPreview(_ => RefillStoryPickerAsync());
            lease.Snapshot.CancellationToken.ThrowIfCancellationRequested();
            if (_disposed || !ReferenceEquals(LevelList.SelectedItem, selected) || !_folder.IsCurrent(lease.Snapshot)) return;
            SpritesCheckBox.IsChecked = options.IncludeSprites || options.IncludeEntityMeshes;
            IconsCheckBox.IsChecked = options.IncludeEditorIcons;
            CollisionCheckBox.IsChecked = options.IncludeCollision;
            SkyCheckBox.IsChecked = options.IncludeSky;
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
    }

    /// <summary>Source-selection switches that make a copied headless capture reproduce this view.</summary>
    private static string? CaptureOptionsFor(LevelEntry entry, LevelAssemblyOptions options)
    {
        var switches = new List<string>();
        if (entry.Kind == ContainerKind.Prop)
        {
            switches.Add($"--shape-id {entry.ShapeId.ToString(CultureInfo.InvariantCulture)}");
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
