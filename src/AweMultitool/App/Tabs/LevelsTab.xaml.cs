using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Workflows;
using System.Collections.ObjectModel;
using System.Globalization;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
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
    ///     shapes is modelled about its own origin and placed independently by whichever entity uses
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

    /// <summary>The chunk id of the one shape to draw, or −1 for the whole container.</summary>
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
public sealed partial class LevelsTab : UserControl, IDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private PanelWidthClamp? _panelClamp;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    /// <summary>
    ///     Jimmy's eye height in world units. Calibrated against the shipped art: a car measures 248
    ///     units tall and a house 1200, putting the scale near 165 units per metre.
    /// </summary>
    private const double WalkEyeHeight = 200;

    private readonly ObservableCollection<LevelEntry> _levels = [];
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private IWindowWorkflowServices? _catalogStatus;
    private CancellationTokenSource? _previewCts;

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
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            _panelClamp = new PanelWidthClamp(ContentColumnsGrid, FilesColumn, PreviewColumn);
            _folder = new SharedFolderBinding(
                Workflow, this, nameof(LevelsTab), path => FolderText.Text = path, LoadLevelsAsync);
            _folder.Sync();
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

    /// <summary>Stops hidden level presentation without clearing its scene, camera or sampled animation pose.</summary>
    /// <param name="active">Whether the containing window currently displays this pane.</param>
    /// <returns>The activity bridge, retained and drained by the window before disposing this pane.</returns>
    internal Task SetPresentationActiveAsync(bool active) =>
        _disposed ? Task.CompletedTask : ModelViewer.SetPresentationActiveAsync(active);

    /// <summary>Detaches shared panel layout, cancels preview work and retires the existing level viewer.</summary>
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
        _folder?.Dispose();
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        ModelViewer.Dispose();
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

    /// <summary>Scans the admitted source and publishes its rows and status without rebinding late work to a replacement source.</summary>
    /// <param name="openedRoot">The admitted folder.</param><param name="cancellationToken">Its existing load lifetime.</param>
    /// <param name="status">The original source status authority captured by the folder binding.</param>
    /// <returns>Completion after the current scan publishes its catalog.</returns>
    private async Task LoadLevelsAsync(string openedRoot, IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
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
                    var data = File.ReadAllBytes(file);
                    if (!OmtFile.IsOmt(data))
                    {
                        continue;
                    }

                    var chunks = OmtFile.GetFileList(data);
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
    ///     world. Without one there is no scene to assemble — each shape is modelled about its own
    ///     origin and positioned by whichever entity loads it — so listing the container as a level and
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
            if (_constructed && LevelList.SelectedItem is LevelEntry)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
                await preview;
            }
        }
        catch (Exception ex)
        {
            Report(ex, status);
        }
    }

    /// <summary>Refreshes the selected level while retaining the admitted request for failure publication.</summary>
    /// <param name="sender">The selection or layer control.</param><param name="e">The native control event.</param>
    private async void LevelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        IWindowWorkflowServices? discoveryStatus = null;
        try
        {
            discoveryStatus = CaptureSelectionStatus();
            await RefillStoryPickerAsync();
        }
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
            if (_constructed && !_refillingStory && LevelList.SelectedItem is LevelEntry)
            {
                var preview = ShowSelectedAsync(preserveCamera: true);
                status = CapturePreviewStatus(Volatile.Read(ref _previewCts));
                await preview;
            }
        }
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
        _refillingStory = true;
        try
        {
            StoryCombo.Items.Clear();
            StoryCombo.Items.Add(CreateStoryOption(null));

            // Only a level has a story: a prop kit and a sky have no entity file to gate.
            if (LevelList.SelectedItem is LevelEntry
                {
                    Kind: ContainerKind.Level, Scenario: { } scenario
                })
            {
                var gates = await Task.Run(
                    () => LevelAssembler.StoryGates(scenario),
                    CancellationToken.None);
                if (_disposed) return;
                foreach (var gate in gates)
                {
                    StoryCombo.Items.Add(CreateStoryOption(gate));
                }
            }

            StoryCombo.SelectedIndex = 0;
            StoryCombo.IsEnabled = StoryCombo.Items.Count > 1;
        }
        finally
        {
            _refillingStory = false;
        }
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

    /// <summary>Prepares the selected level and retains its source and request status authority through browser loading.</summary>
    /// <param name="preserveCamera">Whether rebuilding an existing level preserves its camera.</param>
    /// <returns>Completion after conversion and viewer loading; superseded requests cannot publish footer status.</returns>
    private async Task ShowSelectedAsync(bool preserveCamera)
    {
        if (LevelList.SelectedItem is not LevelEntry entry)
        {
            ModelViewer.CaptureSource = null;
            ModelViewer.CaptureOptions = null;
            await ModelViewer.ClearAsync();
            return;
        }

        // Publish the replacement before cancelling, so a newer selection cannot be overwritten by
        // an older one resuming from its await.
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _previewCts, cts);
        var status = CapturePreviewStatus(cts);
        if (previous is not null)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        var token = cts.Token;

        await ModelViewer.InitializeAsync();
        if (token.IsCancellationRequested)
        {
            return;
        }

        var options = new LevelAssemblyOptions
        {
            IncludeCollision = CollisionCheckBox.IsChecked == true,
            IncludeSprites = SpritesCheckBox.IsChecked == true,
            IncludeEntityMeshes = SpritesCheckBox.IsChecked == true,
            IncludeEditorIcons = IconsCheckBox.IsChecked == true,
            StoryProgress = SelectedStoryProgress
        };

        ModelViewer.SetError(null);
        ModelViewer.SetLoading(true);
        ModelViewer.SetInfoResource("Viewer.ConvertingModel", entry.DisplayName);
        await ModelViewer.SetViewerStatusAsync("Viewer.Converting");

        try
        {
            var result = await Task.Run(() =>
            {
                // A prop is one shape out of a kit, built on its own. Assembling the whole
                // container would draw every unrelated prop in it at the same origin.
                if (entry.Kind == ContainerKind.Prop)
                {
                    var bytes = File.ReadAllBytes(entry.Path);
                    var shape = OmtFile.GetFileList(bytes)
                        .First(c => c.Directory == OmtFile.ShapeType && c.Id == entry.ShapeId);
                    var document = OmSceneBuilder.BuildShape(
                        bytes, shape, entry.DisplayName, options.IncludeCollision);
                    var (propGlb, propTriangles) = GltfModelExporter.BuildGlbBytes(document);
                    return (
                        Glb: propGlb,
                        Triangles: propTriangles,
                        Textures: document.Textures.Count,
                        Sprites: 0,
                        Meshes: 1,
                        Warnings: (IReadOnlyList<string>)[]);
                }

                var assembly = entry.Scenario is { } scenario
                    ? LevelAssembler.Build(scenario, options)
                    : LevelAssembler.Build(entry.Path, options);
                var (glb, triangles) = GltfModelExporter.BuildGlbBytes(assembly.Document);
                return (
                    Glb: glb,
                    Triangles: triangles,
                    Textures: assembly.Document.Textures.Count,
                    Sprites: assembly.SpriteCount,
                    Meshes: assembly.MeshCount,
                    Warnings: assembly.Warnings);
            }, token);

            if (token.IsCancellationRequested || !ReferenceEquals(Volatile.Read(ref _previewCts), cts))
            {
                return;
            }

            ModelViewer.SetLoading(false);

            if (result.Glb is null)
            {
                var reason = $"{entry.DisplayName} has no drawable geometry.";
                ModelViewer.SetError(reason);
                ModelViewer.SetInfo("");
                await ModelViewer.ClearAsync(reason);
                return;
            }

            if (result.Sprites + result.Meshes > 0)
                ModelViewer.SetInfoResource("Viewer.LevelEntityInfo", entry.ShapeCount, result.Triangles, result.Textures, result.Sprites, result.Meshes, result.Glb.Length / 1024);
            else
                ModelViewer.SetInfoResource("Viewer.LevelInfo", entry.ShapeCount, result.Triangles, result.Textures, result.Glb.Length / 1024);

            ModelViewer.CaptureSource = entry.Path;
            ModelViewer.CaptureOptions = CaptureOptionsFor(entry, options);
            await ModelViewer.LoadGlbAsync(result.Glb, isLevel: true, preserveCamera, WalkEyeHeight, status);

            status.SetStatus(result.Warnings.Count > 0
                ? $"Loaded {entry.DisplayName}. {result.Warnings[0]}"
                : $"Loaded {entry.DisplayName}.");
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer selection.
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
        {
            ModelViewer.SetLoading(false);
            ModelViewer.SetError($"{entry.DisplayName}: {ex.Message}");
        }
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
