using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using AweMultitool.Core.Formats.Archives;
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
}

/// <summary>One selectable model.</summary>
public sealed class ModelEntry : ListRow
{
    public required string Path { get; init; }

    public required ModelSource Source { get; init; }

    /// <summary>Chunk id of the shape, for <see cref="ModelSource.Shape"/> entries.</summary>
    public int ChunkId { get; init; } = -1;

    /// <summary>
    /// The character's animations, base mesh first. Each is a separate file that borrows this one's
    /// surface, so they are listed under the character rather than beside it.
    /// </summary>
    public IReadOnlyList<string> AnimationPaths { get; init; } = [];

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
/// Browses individual models: the animated <c>.ASE</c> characters and every <c>3DSh</c> prop.
/// </summary>
public sealed partial class ModelsTab : UserControl, IDisposable
{
    private readonly ObservableCollection<ListRow> _visible = [];
    private List<ListRow> _all = [];
    private GameTextureLibrary? _textures;
    private AseCompanionIndex? _companions;
    private CancellationTokenSource? _previewCts;
    private byte[]? _lastGlb;
    private ModelDocument? _lastDocument;
    private string _lastStem = "model";
    private bool _constructed;
    private bool _updatingAnimations;
    private bool _disposed;
    private SharedFolderBinding? _folder;

    public ModelsTab()
    {
        InitializeComponent();
        ModelList.ItemsSource = _visible;
        ModelViewer.SetIdlePrompt("Select a model to preview.");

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

            _folder = new SharedFolderBinding(
                this, nameof(ModelsTab), path => FolderText.Text = path, LoadModelsAsync);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private static void Report(Exception ex)
    {
        Console.WriteLine($"[AweMultitool] ModelsTab: {ex}");
        MainWindow.Instance?.SetStatus($"Error: {ex.Message}");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _folder?.Dispose();
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        ModelViewer.Dispose();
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

    private async Task LoadModelsAsync(string root)
    {
        MainWindow.Instance?.SetStatus("Scanning for models…");

        var (found, companions) = await Task.Run(() => Scan(root), CancellationToken.None);

        _all = found;
        _textures = new GameTextureLibrary(root);
        _companions = companions;
        ApplyFilter();

        MainWindow.Instance?.SetStatus(
            $"Found {found.OfType<ModelEntry>().Count()} character(s) and " +
            $"{found.OfType<ContainerEntry>().Count()} container(s).");
    }

    private static (List<ListRow> Entries, AseCompanionIndex? Companions) Scan(string openedRoot)
    {
        // Anchor on the installed game. Opening the disc root would otherwise sweep the installer
        // payload beside it, which is both slow and a source of duplicate containers.
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);
        var entries = new List<ListRow>();
        AseCompanionIndex? companions = null;
        var table = AseClassTable.Default;

        // Characters, not files: bennystop, bennywalk and bennytalk are one character with three
        // animations, and the engine's own class table is what says so.
        var aseDirectory = Directory.EnumerateFiles(root, "*.ase", SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName)
            .FirstOrDefault(d => d is not null);

        if (aseDirectory is not null)
        {
            companions = new AseCompanionIndex(aseDirectory, table);
            foreach (var character in companions.GroupCharacters())
            {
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
                    Summary = animations.Count > 1 ? $"{animations.Count} animations" : "",
                });
            }
        }

        // Containers stay collapsed. A level holds hundreds of shapes, and listing them flat buries
        // the characters under them.
        foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
        {
            try
            {
                var data = File.ReadAllBytes(file);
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
                        Summary = $"{shapes} shape(s)",
                    });
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                // Not a readable container; skip it.
            }
        }

        return ([.. entries.OrderBy(Rank).ThenBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase)], companions);

        static int Rank(ListRow entry) => entry is ModelEntry ? 0 : 1;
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
                    Summary = "",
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
            if (!_updatingAnimations)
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

    /// <summary>
    /// Fills the animation selector, labelling each by what the file adds to the character's name —
    /// <c>bennywalk</c> under "benny" reads as "walk".
    /// </summary>
    private void PopulateAnimations()
    {
        var entry = ModelList.SelectedItem as ModelEntry;
        var animations = entry?.AnimationPaths ?? [];

        _updatingAnimations = true;
        try
        {
            AnimationCombo.Items.Clear();
            foreach (var animation in animations)
            {
                var name = Path.GetFileNameWithoutExtension(animation);
                var label = entry is not null && name.Length > entry.DisplayName.Length &&
                            name.StartsWith(entry.DisplayName, StringComparison.OrdinalIgnoreCase)
                    ? name[entry.DisplayName.Length..]
                    : name;
                AnimationCombo.Items.Add(label);
            }

            if (AnimationCombo.Items.Count > 0)
            {
                AnimationCombo.SelectedIndex = 0;
            }
        }
        finally
        {
            _updatingAnimations = false;
        }

        AnimationSection.Visibility = animations.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ShowSelectedAsync()
    {
        if (ModelList.SelectedItem is not ModelEntry entry)
        {
            _lastGlb = null;
            _lastDocument = null;
            SetExportEnabled(false);
            DetailsName.Text = "Nothing selected";
            DetailsFacts.Children.Clear();
            DetailsNote.Visibility = Visibility.Collapsed;
            await ModelViewer.ClearAsync();
            return;
        }

        // Publish the replacement before cancelling, so a newer selection cannot be overwritten by
        // an older one resuming from its await.
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _previewCts, cts);
        if (previous is not null)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        var token = cts.Token;
        var textures = _textures;
        var companions = _companions;
        var includeCollision = CollisionCheckBox.IsChecked == true;

        // A character's list holds every animation; the selector says which file to load.
        var path = entry.Path;
        if (entry.AnimationPaths.Count > 1 && AnimationCombo.SelectedIndex >= 0 &&
            AnimationCombo.SelectedIndex < entry.AnimationPaths.Count)
        {
            path = entry.AnimationPaths[AnimationCombo.SelectedIndex];
        }

        _lastStem = entry.Source == ModelSource.Ase
            ? Path.GetFileNameWithoutExtension(path)
            : entry.DisplayName;

        await ModelViewer.InitializeAsync();
        if (token.IsCancellationRequested)
        {
            return;
        }

        ModelViewer.SetError(null);
        ModelViewer.SetLoading(true);
        ModelViewer.SetInfo($"Converting {entry.DisplayName}…");
        await ModelViewer.SetViewerStatusAsync("Converting…");

        try
        {
            var result = await Task.Run(
                () => Convert(entry, path, includeCollision, textures, companions), token);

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
                return;
            }

            var frames = result.Frames > 1 ? $" · {result.Frames} frames" : "";
            ModelViewer.SetInfo(
                $"{result.Triangles:N0} triangles · {result.Document!.Textures.Count} texture(s){frames} · " +
                $"{result.Glb.Length / 1024:N0} KB");

            ModelViewer.CaptureSource = path;
            await ModelViewer.LoadGlbAsync(result.Glb, isLevel: false, preserveCamera: false);
            MainWindow.Instance?.SetStatus($"Loaded {entry.DisplayName}.");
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

    /// <summary>
    /// Describes what was loaded, including the ways the shipped data falls short — an authoring
    /// file nothing references, or a pose with no texture coordinates anywhere to borrow.
    /// </summary>
    private void UpdateDetails(ModelEntry entry, string path, ConversionResult result)
    {
        DetailsName.Text = entry.DisplayName;
        DetailsFacts.Children.Clear();

        if (entry.Source == ModelSource.Ase)
        {
            Fact("File", Path.GetFileName(path));
            Fact("Engine class", entry.EngineClass ?? "none — nothing in the game loads this file");
        }
        else
        {
            Fact("Container", Path.GetFileName(entry.Path));
            Fact("Chunk", entry.ChunkId.ToString(CultureInfo.InvariantCulture));
        }

        Fact("Triangles", result.Triangles.ToString("N0", CultureInfo.InvariantCulture));
        Fact("Textures", (result.Document?.Textures.Count ?? 0).ToString(CultureInfo.InvariantCulture));
        if (result.Frames > 1)
        {
            Fact("Frames", result.Frames.ToString(CultureInfo.InvariantCulture));
        }

        var notes = new List<string>();
        if (entry.Source == ModelSource.Ase && entry.EngineClass is null)
        {
            notes.Add("Nothing in the game references this file; it is left over from authoring.");
        }

        if (result.Glb is not null && result.Document is { Textures.Count: 0 })
        {
            notes.Add(
                "No texture coordinates, and no sibling of matching topology to borrow them from, " +
                "so this renders untextured — which is all the file contains.");
        }

        DetailsNote.Text = string.Join(" ", notes);
        DetailsNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        return;

        void Fact(string label, string value) => DetailsFacts.Children.Add(new TextBlock
        {
            Text = $"{label}: {value}",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
        });
    }

    private void SetExportEnabled(bool enabled)
    {
        ExportGlbButton.IsEnabled = enabled;
        ExportTexturesButton.IsEnabled = enabled && _lastDocument is { Textures.Count: > 0 };
    }

    private sealed record ConversionResult(byte[]? Glb, int Triangles, int Frames, ModelDocument? Document);

    private static ConversionResult Convert(
        ModelEntry entry, string path, bool includeCollision,
        GameTextureLibrary? textures, AseCompanionIndex? companions)
    {
        ModelDocument document;
        var frames = 1;

        if (entry.Source == ModelSource.Ase)
        {
            var scene = AseParser.ParseFile(path);
            document = AseSceneBuilder.Build(scene, textures, companions?.FindDonor(scene, path));
            frames = document.Animation?.FrameTimes.Count ?? 1;
        }
        else
        {
            var data = File.ReadAllBytes(path);
            var shape = OmtFile.GetFileList(data)
                .FirstOrDefault(e => e.Directory == OmtFile.ShapeType && e.Id == entry.ChunkId);
            if (shape is null)
            {
                return new ConversionResult(null, 0, 1, null);
            }

            document = OmSceneBuilder.BuildShape(data, shape, entry.DisplayName, includeCollision);
        }

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
        return new ConversionResult(glb, triangles, frames, document);
    }

    private async void ExportGlb_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_lastGlb is not { } glb)
            {
                return;
            }

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var target = ArchiveExtractionPath.Resolve(folder, _lastStem + ".glb");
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

            var folder = await PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            foreach (var texture in document.Textures)
            {
                var target = ArchiveExtractionPath.Resolve(folder, texture.Name + ".png");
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
            var companions = _companions;

            ExportProgress.Visibility = Visibility.Visible;
            ExportProgress.Maximum = models.Count;
            ExportProgress.Value = 0;
            ExportStatus.Text = "Exporting…";

            var written = 0;
            foreach (var model in models)
            {
                var result = await Task.Run(
                    () => Convert(model, model.Path, includeCollision: false, textures, companions),
                    CancellationToken.None);
                if (result.Glb is not null)
                {
                    var target = ArchiveExtractionPath.Resolve(folder, model.DisplayName + ".glb");
                    await File.WriteAllBytesAsync(target, result.Glb, CancellationToken.None);
                    written++;
                }

                ExportProgress.Value += 1;
            }

            ExportProgress.Visibility = Visibility.Collapsed;
            ExportStatus.Text = $"Wrote {written} of {models.Count} model(s).";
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
}
