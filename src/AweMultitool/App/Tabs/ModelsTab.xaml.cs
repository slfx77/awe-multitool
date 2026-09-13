using Slfx77.Multitool.WinUI.Layout;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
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
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AweMultitool;

/// <summary>Where a model comes from, which decides how it is converted.</summary>
public enum ModelSource
{
    /// <summary>A single <c>3DSh</c> shape inside an OMT container.</summary>
    Shape,

    /// <summary>A 3ds Max ASCII export — the game's characters and animated props.</summary>
    Ase,

    /// <summary>An older, uncompressed Granny 1 model.</summary>
    Granny1,

    /// <summary>A reflected and Oodle-compressed Granny 2 model.</summary>
    Granny2,

    /// <summary>An already converted glTF binary, loaded without rebuilding it.</summary>
    Glb
}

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

    /// <summary>The Granny 2 clip the user explicitly picked; never populated by discovery.</summary>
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
    private readonly LatestOnlyJob _scanJob = new();
    private readonly ObservableCollection<ListRow> _visible = [];
    private List<ListRow> _all = [];
    private AseCompanionIndex? _companions;
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private GrannyTextureLibrary? _grannyTextures;
    private ModelDocument? _lastDocument;
    private byte[]? _lastGlb;
    private string _lastStem = "model";
    private string _lastTextureRelativeSource = "model.source";
    private string? _modelRoot;
    private CancellationTokenSource? _previewCts;
    private GameTextureLibrary? _textures;
    private bool _updatingAnimations;
    private readonly HashSet<Task> _pendingPreviews = [];
    private CancellationToken _modelSourceCancellation;
    private AseNativeModelPresenter? _nativePresenter;
    private Core.Diagnostics.ViewerParityTrace? _parityTrace;
    private bool _selectingParitySource;
    private Task? _disposeTask;

    public ModelsTab()
    {
        InitializeComponent();
        ModelList.ItemsSource = _visible;
        ModelViewer.SetIdlePromptKey("Viewer.IdleModel");

        Loaded += OnLoaded;
        _constructed = true;
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        try
        {
            // Both of these want the control in the visual tree: a SelectorBar rejects a selection
            // before it is loaded, and the clamp measures against the window.
            PanelSelector.SelectedItem = DetailsPanelItem;
            _ = new PanelWidthClamp(ContentColumnsGrid, ListColumn, ViewerColumn, SidePanelColumn);

            EnsureFolderBinding();
            _folder!.Sync();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private static void Report(Exception ex)
    {
        Console.WriteLine($"[AweMultitool] ModelsTab: {ex}");
        MainWindow.Instance?.SetStatusResource("Status.ModelsTabxaml.1", ex.Message);
    }

    /// <summary>Retains the existing source binding for ordinary browsing and the opt-in native route.</summary>
    private void EnsureFolderBinding()
    {
        _folder ??= new SharedFolderBinding(this, nameof(ModelsTab), path =>
        {
            FolderText.Text = path;
            FolderText.Visibility = Visibility.Collapsed;
        }, LoadModelsAsync);
    }

    /// <summary>Injects window-owned services into the actual Models presenter; ordinary launches retain their existing renderer.</summary>
    internal void EnableNativePreview(Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics graphics,
        Core.Diagnostics.ViewerParityTrace trace)
    {
        if (_nativePresenter is not null) throw new InvalidOperationException("Native Models was already configured.");
        _parityTrace = trace;
        _nativePresenter = new AseNativeModelPresenter(NativeModelView, NativeInspectionText, graphics, trace);
    }

    /// <summary>Uses the existing folder scan, companion resolution, selection conversion, and native presenter for one explicit fixture.</summary>
    internal async Task OpenParitySourceAsync(string path)
    {
        EnsureFolderBinding();
        await using var lease = _folder!.AcquireCurrent() ?? throw new InvalidOperationException("Open the parity source's folder first.");
        await LoadModelsAsync(Path.GetDirectoryName(path)!, lease.Snapshot.CancellationToken);
        lease.Snapshot.CancellationToken.ThrowIfCancellationRequested();
        if (_disposed || !_folder.IsCurrent(lease.Snapshot)) return;
        var entry = new ModelEntry
        {
            Path = path, Source = ModelSource.Ase, DisplayName = Path.GetFileNameWithoutExtension(path), IsChild = false
        };
        _all.Add(entry);
        FilterBox.Text = "";
        ApplyFilter();
        _selectingParitySource = true;
        try { ModelList.SelectedItem = entry; PopulateAnimations(); }
        finally { _selectingParitySource = false; }
        await ShowSelectedAsync(propagateFailure: true);
    }

    /// <summary>Stops shared native playback when another pane is selected without recreating the source or camera.</summary>
    internal void SetPresentationActive(bool active) => _nativePresenter?.SetPresentationActive(active);

    /// <summary>Drains conversion and native retirement while the containing window is still mounted.</summary>
    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    /// <summary>Reports successful native retirement independently of conversion or browser cleanup failures.</summary>
    internal bool NativeResourcesRetired { get; private set; }

    /// <summary>Cancels pending work, awaits its source leases, and then releases renderer owners in dependency order.</summary>
    private async Task DisposeCoreAsync()
    {
        _disposed = true;
        Loaded -= OnLoaded;
        _folder?.Dispose();
        _scanJob.Dispose();
        CancelPreview();
        List<Exception> failures = [];
        try { await Task.WhenAll(_pendingPreviews.ToArray()); }
        catch (Exception exception) { failures.Add(exception); }
        try
        {
            if (_nativePresenter is not null) await _nativePresenter.DisposeAsync();
            else await NativeModelView.DisposeAsync();
            NativeResourcesRetired = true;
        }
        catch (Exception exception) { failures.Add(exception); }
        try { ModelViewer.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count != 0) throw new AggregateException("Models preview cleanup failed.", failures);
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
            Report(ex);
        }
    }

    private async void OpenModel_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".grn");
            picker.FileTypeFilter.Add(".gr2");
            picker.FileTypeFilter.Add(".glb");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance));
            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            ModelEntry entry;
            if (Path.GetExtension(file.Path).Equals(".glb", StringComparison.OrdinalIgnoreCase))
            {
                entry = new ModelEntry
                {
                    Path = file.Path,
                    DisplayName = Path.GetFileNameWithoutExtension(file.Path),
                    Source = ModelSource.Glb,
                    IsChild = false,
                    Summary = "glTF binary"
                };
            }
            else
            {
                var info = GrannyModelLoader.Inspect(file.Path);
                if (!info.HasModel)
                {
                    throw new InvalidDataException($"{file.Name} does not contain a renderable model.");
                }

                entry = new ModelEntry
                {
                    Path = file.Path,
                    DisplayName = Path.GetFileNameWithoutExtension(file.Path),
                    Source = info.IsGranny2 ? ModelSource.Granny2 : ModelSource.Granny1,
                    HasOwnAnimation = info.HasOwnAnimation,
                    IsChild = false,
                    Summary = GrannySummary(info)
                };
            }

            // A direct file replaces the folder catalogue. Cancel its disk walk before publishing
            // this row, or a slower folder scan could overwrite the explicitly opened model.
            _scanJob.Cancel();
            await ResetCatalogue();
            _all = [entry];
            FolderText.Text = file.Path;
            FolderText.Visibility = Visibility.Visible;
            FilterBox.Text = "";
            ApplyFilter();
            ExportAllButton.IsEnabled = true;
            ModelList.SelectedItem = entry;
            MainWindow.Instance?.SetStatusResource("Status.ModelsTabxaml.2", file.Name);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async Task LoadModelsAsync(string root, CancellationToken cancellationToken)
    {
        _modelSourceCancellation = cancellationToken;
        // A folder change invalidates all path-backed state before the first await. Apart from
        // preventing stale exports, this ensures an older scan cannot leave its selected model on
        // screen while the replacement catalogue is still being built.
        var clearTask = ResetCatalogue();
        MainWindow.Instance?.SetStatusResource("Status.ModelsTabxaml.3");

        // Start the latest-only job before yielding to the viewer clear, so two folder changes retain
        // their invocation order even if one WebView operation completes before the other.
        var scanTask = _scanJob.RunAsync(
            token => Scan(root, token),
            ShowCatalogue, cancellationToken);
        await clearTask;
        await scanTask;
    }

    private void ShowCatalogue(ModelScanResult scan)
    {
        _all = scan.Entries;
        _textures = new GameTextureLibrary(scan.Root);
        _grannyTextures = new GrannyTextureLibrary(scan.Root);
        _companions = scan.Companions;
        _modelRoot = scan.Root;
        ApplyFilter();
        ExportAllButton.IsEnabled = scan.Entries.OfType<ModelEntry>().Any();

        MainWindow.Instance?.SetStatusResource("Status.ModelsTabxaml.4", scan.Entries.OfType<ModelEntry>().Count(), scan.Entries.OfType<ContainerEntry>().Count());
    }

    private Task ResetCatalogue()
    {
        CancelPreview();
        _all = [];
        _textures = null;
        _grannyTextures = null;
        _companions = null;
        _modelRoot = null;
        ModelList.SelectedItem = null;
        _visible.Clear();
        ExportAllButton.IsEnabled = false;
        var clearTask = ClearPreviewAndExportAsync();

        UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
        DetailsFacts.Children.Clear();
        DetailsNote.Visibility = Visibility.Collapsed;
        PopulateAnimations();
        return clearTask;
    }

    private void CancelPreview()
    {
        var previous = Interlocked.Exchange(ref _previewCts, null);
        previous?.Cancel();
        previous?.Dispose();
    }

    /// <summary>
    ///     Invalidates selection-derived output synchronously; only clearing the WebView itself is
    ///     asynchronous. Callers may therefore yield without leaving the previous model exportable.
    /// </summary>
    private Task ClearPreviewAndExportAsync()
    {
        _lastGlb = null;
        _lastDocument = null;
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

    private void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_constructed)
        {
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        var filter = FilterBox.Text;
        _visible.Clear();

        foreach (var entry in _all)
        {
            if (!string.IsNullOrWhiteSpace(filter) &&
                !entry.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _visible.Add(entry);
            if (entry is ContainerEntry { IsExpanded: true } container)
            {
                foreach (var child in LoadChildren(container))
                {
                    _visible.Add(child);
                }
            }
        }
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

    private async void ModelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectingParitySource || _disposed) return;
        try
        {
            if (ModelList.SelectedItem is ContainerEntry container)
            {
                // A container is a heading, not something to preview.
                ToggleContainer(container);
                ModelList.SelectedItem = null;
                return;
            }

            PopulateAnimations();
            await ShowSelectedAsync();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async void Animation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (!_updatingAnimations && !_selectingParitySource && !_disposed)
            {
                await ShowSelectedAsync();
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async void Collision_Changed(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_constructed && ModelList.SelectedItem is ModelEntry)
            {
                await ShowSelectedAsync();
            }
        }
        catch (Exception ex)
        {
            Report(ex);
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
    private void PopulateAnimations(bool selectExplicit = false)
    {
        var entry = ModelList.SelectedItem as ModelEntry;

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
            else if (entry?.Source == ModelSource.Granny1)
            {
                AnimationCombo.Items.Add("Bind pose");
                if (entry.HasOwnAnimation)
                {
                    AnimationCombo.Items.Add("Own animation");
                }
            }
            else if (entry?.Source == ModelSource.Granny2)
            {
                AnimationCombo.Items.Add("Bind pose");
                if (entry.ExplicitAnimationPath is { } animationPath)
                {
                    AnimationCombo.Items.Add($"Clip: {Path.GetFileNameWithoutExtension(animationPath)}");
                }
            }

            if (AnimationCombo.Items.Count > 0)
            {
                AnimationCombo.SelectedIndex = selectExplicit && AnimationCombo.Items.Count > 1 ? 1 : 0;
            }
        }
        finally
        {
            _updatingAnimations = false;
        }

        var showAse = entry?.Source == ModelSource.Ase && entry.AnimationPaths.Count > 1;
        var showGranny1 = entry is { Source: ModelSource.Granny1, HasOwnAnimation: true };
        var showGranny2 = entry?.Source == ModelSource.Granny2;
        AnimationSection.Visibility = showAse || showGranny1 || showGranny2
            ? Visibility.Visible
            : Visibility.Collapsed;
        ExplicitAnimationButtons.Visibility = showGranny2
            ? Visibility.Visible
            : Visibility.Collapsed;
        ClearAnimationButton.Visibility = showGranny2 && entry?.ExplicitAnimationPath is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
        AnimationNote.Text = entry?.Source switch
        {
            ModelSource.Granny1 =>
                "Granny 1 bones are anonymous, so only this file's own animation can be used.",
            ModelSource.Granny2 =>
                "Choose the exact Granny 2 clip to apply. Nearby files are never guessed or attached automatically.",
            _ => ""
        };
    }

    private async void ChooseAnimation_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ModelList.SelectedItem is not ModelEntry { Source: ModelSource.Granny2 } entry)
            {
                return;
            }

            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".gr2");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance));
            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            if (!GrannyModelLoader.Inspect(file.Path).IsGranny2)
            {
                throw new InvalidDataException($"{file.Name} is not a Granny 2 file.");
            }

            entry.ExplicitAnimationPath = file.Path;
            PopulateAnimations(selectExplicit: true);
            await ShowSelectedAsync();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async void ClearAnimation_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ModelList.SelectedItem is not ModelEntry { Source: ModelSource.Granny2 } entry)
            {
                return;
            }

            entry.ExplicitAnimationPath = null;
            PopulateAnimations();
            await ShowSelectedAsync();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    /// <summary>Tracks actual conversion tasks so native window shutdown can drain their source leases.</summary>
    /// <param name="propagateFailure">Only the initial developer-route fixture rethrows load failures to ordered startup cleanup.</param>
    private Task ShowSelectedAsync(bool propagateFailure = false)
    {
        var task = ShowSelectedCoreAsync(propagateFailure);
        _pendingPreviews.Add(task);
        return ObservePreviewAsync(task);
    }

    /// <summary>Removes completed preview work while preserving failures for the existing event-handler diagnostic boundary.</summary>
    private async Task ObservePreviewAsync(Task task)
    {
        try { await task; }
        finally { _pendingPreviews.Remove(task); }
    }

    /// <summary>Converts one current selection, retaining its exact Explore snapshot through preparation or fallback.</summary>
    /// <param name="propagateFailure">Whether invalid or unreadable fixture data must fail developer-route startup after resetting preview output.</param>
    private async Task ShowSelectedCoreAsync(bool propagateFailure)
    {
        if (_disposed) return;
        if (ModelList.SelectedItem is not ModelEntry entry)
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

        var animateOwnAnimation = entry.Source == ModelSource.Granny1 &&
                                  AnimationCombo.SelectedIndex == 1;
        var animationPath = entry.Source == ModelSource.Granny2 &&
                            AnimationCombo.SelectedIndex == 1
            ? entry.ExplicitAnimationPath
            : null;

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
                () => Convert(
                    entry,
                    path,
                    includeCollision,
                    textures,
                    grannyTextures,
                    companions,
                    animateOwnAnimation,
                    animationPath),
                token);

            if (token.IsCancellationRequested || !ReferenceEquals(Volatile.Read(ref _previewCts), cts))
            {
                return;
            }

            ModelViewer.SetLoading(false);
            _lastGlb = result.Glb;
            _lastDocument = result.Document;
            SetExportEnabled(result.Glb is not null);
            UpdateDetails(entry, path, result);

            if (result.Glb is null)
            {
                // Collision volumes carry no material, and the engine never draws them either.
                var reason = $"{entry.DisplayName} has no drawable geometry.";
                ModelViewer.SetError(reason);
                ModelViewer.SetInfo("");
                await ModelViewer.ClearAsync(reason);
                if (propagateFailure) throw new InvalidDataException(reason);
                return;
            }

            if (result.Document is { } document)
            {
                if (result.Frames > 1)
                    ModelViewer.SetInfoResource("Viewer.AnimatedModelInfo", result.Triangles, document.Textures.Count, result.Frames, result.Glb.Length / 1024);
                else
                    ModelViewer.SetInfoResource("Viewer.ModelInfo", result.Triangles, document.Textures.Count, result.Glb.Length / 1024);
            }
            else
            {
                ModelViewer.SetInfoResource("Viewer.GlbInfo", result.Glb.Length / 1024);
            }

            // ASE animation choices are separate source files, unlike Granny 2 where the selected
            // clip is an explicit option applied to the model. Point P/capture at what was actually
            // converted so the copied command reproduces the preview.
            ModelViewer.CaptureSource = entry.Source == ModelSource.Ase ? path : entry.Path;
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
            if (_nativePresenter is not null && result.Document is { } nativeDocument && sourceLease is not null)
            {
                NativeModelHost.Visibility = Visibility.Visible;
                ModelViewer.Visibility = Visibility.Collapsed;
                try
                {
                    if (await _nativePresenter.TryShowAsync(nativeDocument, sourceLease.Snapshot, token))
                    {
                        _nativePresenter.SetPresentationActive(Visibility == Visibility.Visible);
                        MainWindow.Instance?.SetStatusResource("NativeModels.Loaded", entry.DisplayName);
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
            _parityTrace?.Record("browser-fallback", new { source = entry.Source.ToString(), path });
            await ModelViewer.InitializeAsync();
            token.ThrowIfCancellationRequested();
            await ModelViewer.LoadGlbAsync(result.Glb, isLevel: false, preserveCamera: false);
            if (!token.IsCancellationRequested &&
                ReferenceEquals(Volatile.Read(ref _previewCts), cts))
            {
                MainWindow.Instance?.SetStatusResource("Status.ModelsTabxaml.5", entry.DisplayName);
            }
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
            ModelViewer.SetError($"{entry.DisplayName}: {ex.Message}");
            ModelViewer.SetInfo("");
            _lastGlb = null;
            _lastDocument = null;
            ModelViewer.CaptureSource = null;
            ModelViewer.CaptureOptions = null;
            SetExportEnabled(false);
            if (propagateFailure) throw;
        }
    }

    /// <summary>
    ///     Describes what was loaded, including the ways the shipped data falls short — an authoring
    ///     file nothing references, or a source for which no texture could be resolved.
    /// </summary>
    private void UpdateDetails(ModelEntry entry, string path, ConversionResult result)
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
                Fact("ModelFact.Animation", AnimationCombo.SelectedIndex == 1 ? "own file" : "bind pose");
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

        if (result.Frames > 1)
        {
            Fact("ModelFact.Frames", result.Frames.ToString(CultureInfo.InvariantCulture));
        }

        var notes = new List<string>();
        if (entry.Source == ModelSource.Ase && entry.EngineClass is null)
        {
            notes.Add("Nothing in the game references this file; it is left over from authoring.");
        }

        if (result.Glb is not null && result.Document is { Textures.Count: 0 })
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
            notes.Add("This existing GLB is passed to the viewer and exported without rebuilding it.");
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

    private static ConversionResult Convert(
        ModelEntry entry, string path, bool includeCollision,
        GameTextureLibrary? textures,
        GrannyTextureLibrary? grannyTextures,
        AseCompanionIndex? companions,
        bool animateOwnAnimation,
        string? animationPath)
    {
        ModelDocument? document;
        var frames = 1;

        switch (entry.Source)
        {
            case ModelSource.Ase:
                var scene = AseParser.ParseFile(path);
                document = AseSceneBuilder.Build(scene, textures, companions?.FindDonor(scene, path));
                frames = document.Animation?.FrameTimes.Count ?? 1;
                break;
            case ModelSource.Shape:
                var data = File.ReadAllBytes(path);
                var shape = OmtFile.GetFileList(data)
                    .FirstOrDefault(e => e.Directory == OmtFile.ShapeType && e.Id == entry.ChunkId);
                if (shape is null)
                {
                    return new ConversionResult(null, 0, 1, null);
                }

                document = OmSceneBuilder.BuildShape(data, shape, entry.DisplayName, includeCollision);
                break;
            case ModelSource.Granny1:
            case ModelSource.Granny2:
                document = grannyTextures is null
                    ? GrannyModelLoader.Load(path, animateOwnAnimation, animationPath)
                    : GrannyModelLoader.Load(
                        path, grannyTextures, animateOwnAnimation, animationPath);
                if (document is null)
                {
                    return new ConversionResult(null, 0, 1, null);
                }

                frames = AnimationFrameCount(document);
                break;
            case ModelSource.Glb:
                var sourceGlb = File.ReadAllBytes(path);
                ValidateGlb(sourceGlb, path);
                return new ConversionResult(sourceGlb, 0, 1, null);
            default:
                throw new InvalidOperationException($"Unsupported model source {entry.Source}.");
        }

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
        return new ConversionResult(glb, triangles, frames, document);
    }

    private static int AnimationFrameCount(ModelDocument document) =>
        document.SkeletalAnimations
            .SelectMany(clip =>
                clip.Tracks.Select(track => track.Times.Count)
                    .Concat(clip.MatrixTracks.Select(track => track.Times.Count)))
            .DefaultIfEmpty(1)
            .Max();

    private static void ValidateGlb(byte[] data, string path)
    {
        const uint Magic = 0x46546c67;
        if (data.Length < 12 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != data.Length)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a valid glTF 2 binary.");
        }
    }

    private async void ExportGlb_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_lastGlb is not { } glb)
            {
                return;
            }

            // Keep the bytes and their name from the same selection if a shared-folder or
            // selection change lands while the folder picker is open.
            var stem = _lastStem;

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var target = ArchiveExtractionPath.Resolve(folder, stem + ".glb");
            await File.WriteAllBytesAsync(target, glb, CancellationToken.None);
            ExportStatus.Text = $"Wrote {Path.GetFileName(target)}.";
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async void ExportTextures_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_lastDocument is not { } document || document.Textures.Count == 0)
            {
                return;
            }

            var relativeSource = _lastTextureRelativeSource;

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            for (var index = 0; index < document.Textures.Count; index++)
            {
                var texture = document.Textures[index];
                var target = GrannyExportLayout.TexturePath(
                    folder, relativeSource, index + 1, texture.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target, texture.PngBytes, CancellationToken.None);
            }

            ExportStatus.Text = $"Wrote {document.Textures.Count} texture(s).";
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var models = _all.OfType<ModelEntry>().ToList();
            var textures = _textures;
            var grannyTextures = _grannyTextures;
            var companions = _companions;
            var modelRoot = _modelRoot;
            var plans = GrannyExportLayout.PlanSources(
                models.Select(model => model.Path), modelRoot);
            var relativeSources = plans.ToDictionary(
                plan => plan.SourcePath,
                plan => plan.RelativeSourcePath,
                StringComparer.Ordinal);

            ExportProgress.Visibility = Visibility.Visible;
            ExportProgress.Maximum = models.Count;
            ExportProgress.Value = 0;
            ExportStatus.Text = "Exporting…";

            var written = 0;
            var failed = 0;
            foreach (var model in models)
            {
                try
                {
                    var result = await Task.Run(
                        () => Convert(
                            model,
                            model.Path,
                            includeCollision: false,
                            textures,
                            grannyTextures,
                            companions,
                            animateOwnAnimation: false,
                            animationPath: null),
                        CancellationToken.None);
                    if (result.Glb is not null)
                    {
                        var target = GrannyExportLayout.ModelPath(
                            folder, relativeSources[model.Path]);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        await File.WriteAllBytesAsync(target, result.Glb, CancellationToken.None);
                        written++;
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    Report(ex);
                }
                finally
                {
                    ExportProgress.Value += 1;
                }
            }

            ExportProgress.Visibility = Visibility.Collapsed;
            ExportStatus.Text = failed == 0
                ? $"Wrote {written} of {models.Count} model(s)."
                : $"Wrote {written} of {models.Count} model(s); {failed} failed.";
        }
        catch (Exception ex)
        {
            ExportProgress.Visibility = Visibility.Collapsed;
            ExportStatus.Text = $"Export failed: {ex.Message}";
            Report(ex);
        }
    }

    private static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance));
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    private sealed record ModelScanResult(
        string Root,
        List<ListRow> Entries,
        AseCompanionIndex? Companions);

    private sealed record ConversionResult(byte[]? Glb, int Triangles, int Frames, ModelDocument? Document);
}
