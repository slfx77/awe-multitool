using System.Buffers.Binary;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using SixLabors.ImageSharp;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
/// Loads the skins the game's character meshes wear.
/// </summary>
/// <remarks>
/// <para>
/// Textures come from <c>DATA1/png</c> and are named by <see cref="AseClassTable"/> — the engine's
/// own class-to-texture binding — not by the mesh file. An <c>.ASE</c> material does carry a
/// <c>*BITMAP</c> path, but it is an absolute path into the artist's machine: every one of the 631
/// references in this game points at <c>D:\</c> or <c>H:\</c>, and 595 name <c>.bmp</c> files that
/// were never shipped. Carl's material asks for <c>carl3.bmp</c>; what ships is <c>png/carl.png</c>,
/// which <c>C3DCarl</c> names directly.
/// </para>
/// <para>
/// Only the file stem of a <c>*BITMAP</c> is used, and only as a last resort for the 79 meshes no
/// class claims. A bare name is never looked up across containers — canvas names are unique only
/// within their own container, so matching across all 99 of them resolves a name to whichever level
/// happens to be enumerated first. The one container lookup allowed is anchored: a canvas counts
/// only when it sits in the same container as a <c>3DSh</c> shape named after the mesh, which is the
/// container's own copy of the object and therefore the game's own pairing.
/// </para>
/// </remarks>
public sealed class GameTextureLibrary
{
    private readonly string _root;
    private readonly AseClassTable _classes;
    private readonly Dictionary<string, ModelTexture> _cache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string>? _looseFiles;
    private List<ContainerNames>? _containers;

    /// <summary>Creates a library rooted at an installed game directory.</summary>
    /// <param name="root">
    /// Any directory at or above the installed game. The constructor descends to the directory that
    /// actually holds <c>png/</c>, so opening the disc root behaves the same as opening
    /// <c>DATA1</c>.
    /// </param>
    /// <param name="classes">The class table to consult; defaults to the shipped one.</param>
    public GameTextureLibrary(string root, AseClassTable? classes = null)
    {
        _root = FindInstalledRoot(root);
        _classes = classes ?? AseClassTable.Default;
    }

    /// <summary>Builds a library for a file somewhere inside an installed game.</summary>
    public static GameTextureLibrary ForFile(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var parent = directory is null ? null : Path.GetDirectoryName(directory);
        return new GameTextureLibrary(parent ?? directory ?? ".");
    }

    /// <summary>
    /// Finds the installed game inside whatever the user opened.
    /// </summary>
    /// <returns>The directory holding <c>png/</c>, or <paramref name="start"/> if there is none.</returns>
    /// <remarks>
    /// The disc root holds the installer payload — <c>DATA1.CAB</c>, <c>AUTORUN/</c> and so on —
    /// beside the installed <c>DATA1/</c>. Anchoring on the directory that owns <c>png/</c> keeps a
    /// texture lookup from wandering into the rest of the disc.
    /// </remarks>
    public static string FindInstalledRoot(string start)
    {
        if (Directory.Exists(Path.Combine(start, "png")))
        {
            return start;
        }

        try
        {
            foreach (var candidate in Directory.EnumerateDirectories(start, "png", SearchOption.AllDirectories))
            {
                var parent = Path.GetDirectoryName(candidate);
                if (parent is not null)
                {
                    return parent;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall through to the directory we were given.
        }

        return start;
    }

    /// <summary>Names that were asked for and could not be found.</summary>
    public HashSet<string> Missing { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves the texture for one mesh file, preferring what the engine binds to its class over
    /// what the mesh's own material asks for.
    /// </summary>
    /// <param name="surfaceFileNameOrPath">
    /// The sibling this mesh borrowed its texture coordinates from, if it borrowed any. A mesh
    /// wearing another file's surface wears that file's skin: <c>abductwave</c> carries no material
    /// and no class of its own, and is only drawn at all because it is Hugh's mesh exactly.
    /// Consulted second, so a mesh the table does name keeps its own binding even when the donor it
    /// matched on topology belongs to someone else.
    /// </param>
    public ModelTexture? ResolveForMesh(
        string aseFileNameOrPath, string? materialBitmap, string? surfaceFileNameOrPath = null)
    {
        var named = _classes.TextureFor(aseFileNameOrPath)
            ?? (surfaceFileNameOrPath is null ? null : _classes.TextureFor(surfaceFileNameOrPath));

        if (named is not null)
        {
            return Load(Path.GetFileNameWithoutExtension(named));
        }

        return Resolve(materialBitmap)
            ?? LoadFromContainerBesideShape(aseFileNameOrPath, materialBitmap);
    }

    /// <summary>
    /// Resolves a bare <c>*BITMAP</c> reference. Only meaningful for meshes no class claims.
    /// </summary>
    public ModelTexture? Resolve(string? bitmapReference)
    {
        // The paths are Windows-style regardless of the host, so split on both separators.
        var stem = StemOf(bitmapReference);
        return stem is null ? null : Load(stem);
    }

    private ModelTexture? Load(string stem)
    {
        if (_cache.TryGetValue(stem, out var cached))
        {
            return cached;
        }

        var texture = LoadLoose(stem);
        if (texture is null)
        {
            Missing.Add(stem);
            return null;
        }

        _cache[stem] = texture;
        return texture;
    }

    private ModelTexture? LoadLoose(string stem)
    {
        _looseFiles ??= IndexLooseFiles();
        if (!_looseFiles.TryGetValue(stem, out var path))
        {
            return null;
        }

        try
        {
            var bytes = ImageWriter.EnsurePng(File.ReadAllBytes(path));
            var (width, height) = ReadPngSize(bytes);
            return new ModelTexture
            {
                Name = stem,
                PngBytes = bytes,
                Width = width,
                Height = height,
                // Read rather than assumed. Every loose texture in this game turns out to be fully
                // opaque, and marking one transparent costs it alpha testing, which cannot
                // anti-alias and leaves visibly jagged edges wherever a mesh overlaps itself.
                HasTransparency = ImageWriter.HasTransparentPixel(bytes),
            };
        }
        catch (Exception ex) when (IsUnreadableImage(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Whether an exception means "these bytes are not a readable image" rather than a defect.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ImageSharp signals an unreadable file with <see cref="UnknownImageFormatException"/> or
    /// <see cref="InvalidImageContentException"/>, and both derive from
    /// <see cref="ImageFormatException"/>, which derives from <see cref="Exception"/> and from
    /// nothing else. Catching <see cref="IOException"/>, <see cref="InvalidDataException"/> and
    /// <see cref="NotSupportedException"/> — the obvious set, and what this used to do — therefore
    /// misses both, and one bad file ends the whole conversion instead of costing one mesh its skin.
    /// </para>
    /// <para>
    /// It is not hypothetical. <c>png/Vulture.png</c> in <i>Jimmy Neutron vs. Jimmy Negatron</i> is a
    /// Paint Shop Pro image under a <c>.png</c> name; with it present nothing exported, and with it
    /// removed all 291 meshes did.
    /// </para>
    /// </remarks>
    private static bool IsUnreadableImage(Exception exception) =>
        exception is ImageFormatException or InvalidDataException or NotSupportedException
                  or IOException or UnauthorizedAccessException
                  or ArgumentException or OverflowException or IndexOutOfRangeException;

    /// <summary>
    /// Finds the mesh's bitmap as a canvas in a container that also holds a shape of the mesh's
    /// name — the one case where looking inside a container is unambiguous.
    /// </summary>
    /// <remarks>
    /// Canvas names are unique only within their own container, so a bare name search across all 99
    /// resolves to whichever container is enumerated first. Anchoring on the shape removes that: a
    /// level that carries its own <c>3DSh</c> copy of the mesh keeps the mesh's texture beside it,
    /// because that is how the level itself draws the object. In the shipped game this fires for
    /// exactly one mesh — <c>diamondpress.ASE</c>, whose <c>press.bmp</c> never shipped as a PNG but
    /// whose canvas sits in <c>level1b.omt</c> two chunks from <c>3DSh/diamondpress</c>.
    /// </remarks>
    private ModelTexture? LoadFromContainerBesideShape(string aseFileNameOrPath, string? materialBitmap)
    {
        var meshStem = Path.GetFileNameWithoutExtension(aseFileNameOrPath);
        var bitmapStem = StemOf(materialBitmap);
        if (meshStem.Length == 0 || bitmapStem is null)
        {
            return null;
        }

        if (_cache.TryGetValue(bitmapStem, out var cached))
        {
            return cached;
        }

        _containers ??= IndexContainers();
        var home = _containers.FirstOrDefault(c =>
            c.Shapes.Contains(meshStem) && c.Canvases.Contains(bitmapStem));
        if (home is null)
        {
            return null;
        }

        try
        {
            var data = File.ReadAllBytes(home.Path);
            var entry = OmtFile.GetFileList(data).FirstOrDefault(e =>
                e.Directory == OmtFile.CanvasType &&
                string.Equals(e.Name, bitmapStem, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return null;
            }

            var texture = CanvasTexture.Create(data, entry);
            _cache[bitmapStem] = texture;
            return texture;
        }
        catch (Exception ex) when (IsUnreadableImage(ex))
        {
            return null;
        }
    }

    /// <summary>One pass over every container, keeping only the names needed for the lookup.</summary>
    private List<ContainerNames> IndexContainers()
    {
        var index = new List<ContainerNames>();

        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*.omt", SearchOption.AllDirectories)
                         .Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var data = File.ReadAllBytes(file);
                    if (!OmtFile.IsOmt(data))
                    {
                        continue;
                    }

                    var shapes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var canvases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in OmtFile.GetFileList(data))
                    {
                        if (entry.Directory == OmtFile.ShapeType)
                        {
                            shapes.Add(entry.Name);
                        }
                        else if (entry.Directory == OmtFile.CanvasType)
                        {
                            canvases.Add(entry.Name);
                        }
                    }

                    index.Add(new ContainerNames(file, shapes, canvases));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    // An unreadable container simply cannot lend a texture.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No containers to search; the caller falls back to untextured.
        }

        return index;
    }

    private sealed record ContainerNames(string Path, HashSet<string> Shapes, HashSet<string> Canvases);

    private static string? StemOf(string? bitmapReference)
    {
        if (string.IsNullOrWhiteSpace(bitmapReference))
        {
            return null;
        }

        var fileName = bitmapReference.AsSpan();
        var separator = fileName.LastIndexOfAny('\\', '/');
        if (separator >= 0)
        {
            fileName = fileName[(separator + 1)..];
        }

        var stem = Path.GetFileNameWithoutExtension(fileName).ToString();
        return stem.Length == 0 ? null : stem;
    }

    private Dictionary<string, string> IndexLooseFiles()
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in new[] { Path.Combine(_root, "png"), _root })
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.png"))
            {
                index.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            }
        }

        return index;
    }

    /// <summary>Reads a PNG's dimensions from its IHDR chunk, which always leads the file.</summary>
    private static (int Width, int Height) ReadPngSize(ReadOnlySpan<byte> png) =>
        png.Length >= 24
            ? (BinaryPrimitives.ReadInt32BigEndian(png[16..]), BinaryPrimitives.ReadInt32BigEndian(png[20..]))
            : (0, 0);
}
