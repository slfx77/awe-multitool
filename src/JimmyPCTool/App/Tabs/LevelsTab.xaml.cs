using System.Collections.ObjectModel;
using JimmyPCTool.Core.Formats.Level;
using JimmyPCTool.Core.Formats.Mesh.Ase;
using JimmyPCTool.Core.Formats.Mesh.Conversion;
using JimmyPCTool.Core.Formats.Omt;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace JimmyPCTool;

/// <summary>One OMT container that holds geometry.</summary>
public sealed class LevelEntry
{
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    public required string Summary { get; init; }

    public int ShapeCount { get; init; }
}

/// <summary>
/// Lists the game's level containers and previews the selected one in the 3D viewer.
/// </summary>
public sealed partial class LevelsTab : UserControl, IDisposable
{
    /// <summary>
    /// Jimmy's eye height in world units. Calibrated against the shipped art: a car measures 248
    /// units tall and a house 1200, putting the scale near 165 units per metre.
    /// </summary>
    private const double WalkEyeHeight = 200;

    private readonly ObservableCollection<LevelEntry> _levels = [];
    private CancellationTokenSource? _previewCts;
    private bool _constructed;
    private bool _disposed;

    public LevelsTab()
    {
        InitializeComponent();
        LevelList.ItemsSource = _levels;
        Loaded += OnLoaded;

        // A checkbox declared IsChecked="True" raises Checked while the XAML tree is still being
        // built, so its handler runs before the rest of this control's fields exist.
        _constructed = true;
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        try
        {
            if (App.StartupFolder is { } folder && Directory.Exists(folder))
            {
                FolderText.Text = folder;
                await LoadLevelsAsync(folder);
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private static void Report(Exception ex)
    {
        Console.WriteLine($"[JimmyPCTool] LevelsTab: {ex}");
        MainWindow.Instance?.SetStatus($"Error: {ex.Message}");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        ModelViewer.Dispose();
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance));

        try
        {
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                return;
            }

            FolderText.Text = folder.Path;
            await LoadLevelsAsync(folder.Path);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async Task LoadLevelsAsync(string openedRoot)
    {
        MainWindow.Instance?.SetStatus("Scanning for level geometry…");

        // Anchor on the installed game: the disc root also holds the installer payload, and
        // scanning it turns up duplicate containers as well as taking far longer.
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);

        var found = await Task.Run(() =>
        {
            var entries = new List<LevelEntry>();
            foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
            {
                try
                {
                    var data = File.ReadAllBytes(file);
                    if (!OmtFile.IsOmt(data))
                    {
                        continue;
                    }

                    var chunks = OmtFile.GetFileList(data);
                    var shapes = chunks.Count(c => c.Directory == OmtFile.ShapeType);
                    if (shapes == 0)
                    {
                        continue;
                    }

                    entries.Add(new LevelEntry
                    {
                        Path = file,
                        DisplayName = Path.GetFileNameWithoutExtension(file),
                        ShapeCount = shapes,
                        Summary = $"{shapes} shape(s), " +
                                  $"{chunks.Count(c => c.Directory == OmtFile.CanvasType)} texture(s)",
                    });
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException)
                {
                    // Not a readable container; skip it rather than failing the whole scan.
                }
            }

            // Alphabetical, so a named level can be found where its name says it will be. Ordering by
            // size instead put level1 after level4c and scattered each level's own variants.
            return entries
                .OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });

        _levels.Clear();
        foreach (var entry in found)
        {
            _levels.Add(entry);
        }

        MainWindow.Instance?.SetStatus($"Found {found.Count} container(s) with geometry.");
    }

    private async void Layers_Changed(object sender, RoutedEventArgs e)
    {
        // Re-convert with the new settings. Every layer is resolved during scene assembly rather
        // than hidden at render time, so the level has to be rebuilt.
        try
        {
            if (_constructed && LevelList.SelectedItem is LevelEntry)
            {
                await ShowSelectedAsync(preserveCamera: true);
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async void LevelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            await ShowSelectedAsync(preserveCamera: false);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private async Task ShowSelectedAsync(bool preserveCamera)
    {
        if (LevelList.SelectedItem is not LevelEntry entry)
        {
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
        };

        ModelViewer.SetError(null);
        ModelViewer.SetLoading(true);
        ModelViewer.SetInfo($"Converting {entry.DisplayName}…");
        await ModelViewer.SetViewerStatusAsync("Converting…");

        try
        {
            var result = await Task.Run(() =>
            {
                var assembly = LevelAssembler.Build(entry.Path, options);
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

            var sprites = result.Sprites + result.Meshes > 0
                ? $" · {result.Sprites} sprite(s) · {result.Meshes} entity mesh(es)"
                : "";
            ModelViewer.SetInfo(
                $"{entry.ShapeCount} shape(s) · {result.Triangles:N0} triangles · " +
                $"{result.Textures} texture(s){sprites} · {result.Glb.Length / 1024:N0} KB");

            ModelViewer.CaptureSource = entry.Path;
            await ModelViewer.LoadGlbAsync(result.Glb, isLevel: true, preserveCamera, WalkEyeHeight);

            MainWindow.Instance?.SetStatus(result.Warnings.Count > 0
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
}
