using System.Buffers.Binary;
using JimmyPCTool.Core.BinaryIO;
using JimmyPCTool.Core.Formats.Mesh.Conversion;

namespace JimmyPCTool.Core.Formats.Mesh.Ase;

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
/// class claims. Nothing looks a texture up inside an OMT container: canvas names are unique only
/// within their own container, so matching across all 99 of them resolves a name to whichever level
/// happens to be enumerated first.
/// </para>
/// </remarks>
public sealed class GameTextureLibrary
{
    private readonly string _root;
    private readonly AseClassTable _classes;
    private readonly Dictionary<string, ModelTexture> _cache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string>? _looseFiles;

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

        return Resolve(materialBitmap);
    }

    /// <summary>
    /// Resolves a bare <c>*BITMAP</c> reference. Only meaningful for meshes no class claims.
    /// </summary>
    public ModelTexture? Resolve(string? bitmapReference)
    {
        if (string.IsNullOrWhiteSpace(bitmapReference))
        {
            return null;
        }

        // The paths are Windows-style regardless of the host, so split on both separators.
        var fileName = bitmapReference.AsSpan();
        var separator = fileName.LastIndexOfAny('\\', '/');
        if (separator >= 0)
        {
            fileName = fileName[(separator + 1)..];
        }

        var stem = Path.GetFileNameWithoutExtension(fileName).ToString();
        return stem.Length == 0 ? null : Load(stem);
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
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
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
