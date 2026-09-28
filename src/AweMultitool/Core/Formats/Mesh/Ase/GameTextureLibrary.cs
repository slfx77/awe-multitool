using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Loads the skins the game's character meshes wear.
/// </summary>
/// <remarks>
///     <para>
///         Textures come from <c>DATA1/png</c> and are named by <see cref="AseClassTable" /> — the engine's
///         own class-to-texture binding — not by the mesh file. An <c>.ASE</c> material does carry a
///         <c>*BITMAP</c> path, but it is an absolute path into the artist's machine: every one of the 631
///         references in this game points at <c>D:\</c> or <c>H:\</c>, and 595 name <c>.bmp</c> files that
///         were never shipped. Carl's material asks for <c>carl3.bmp</c>; what ships is <c>png/carl.png</c>,
///         which <c>C3DCarl</c> names directly.
///     </para>
///     <para>
///         Only the file stem of a <c>*BITMAP</c> is used, and only as a last resort for the 79 meshes no
///         class claims. A bare name is never looked up across containers — canvas names are unique only
///         within their own container, so matching across all 99 of them resolves a name to whichever level
///         happens to be enumerated first. The one container lookup allowed is anchored: a canvas counts
///         only when it sits in the same container as a <c>3DSh</c> shape named after the mesh, which is the
///         container's own copy of the object and therefore the game's own pairing.
///     </para>
/// </remarks>
public sealed class GameTextureLibrary : IAseTextureLibrary
{
    private readonly Dictionary<string, ModelTexture> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Path, int Id, long Offset, long Length), ModelTexture> _containerTextures = [];
    private readonly AseClassTable _classes;
    private readonly string _root;
    private readonly SourceReadFingerprint? _content;
    private List<ContainerNames>? _containers;
    private Dictionary<string, string>? _looseFiles;

    /// <summary>Creates a library rooted at an installed game directory.</summary>
    /// <param name="root">
    ///     Any directory at or above the installed game. The constructor descends to the directory that
    ///     actually holds <c>png/</c>, so opening the disc root behaves the same as opening
    ///     <c>DATA1</c>.
    /// </param>
    /// <param name="classes">The class table to consult; defaults to the shipped one.</param>
    /// <param name="content">Optional exact-read identity owner; use a fresh library for each fingerprint.</param>
    /// <param name="cancellationToken">Cancels installed-root discovery before the resolver is published.</param>
    public GameTextureLibrary(string root, AseClassTable? classes = null, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        _root = FindInstalledRoot(root, cancellationToken);
        _classes = classes ?? AseClassTable.Default;
        _content = content;
    }

    /// <summary>Names that were asked for and could not be found.</summary>
    public HashSet<string> Missing { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Builds a library for a file somewhere inside an installed game.</summary>
    /// <param name="path">The model source used by the existing installed-root policy.</param>
    /// <param name="content">Optional exact-read fingerprint for the new private resolver.</param>
    /// <returns>A resolver rooted beside the model's media directory.</returns>
    /// <param name="cancellationToken">Cancels installed-root discovery.</param>
    public static GameTextureLibrary ForFile(string path, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var parent = directory is null ? null : Path.GetDirectoryName(directory);
        return new GameTextureLibrary(parent ?? directory ?? ".", content: content, cancellationToken: cancellationToken);
    }

    /// <summary>
    ///     Finds the installed game inside whatever the user opened.
    /// </summary>
    /// <returns>The directory holding <c>png/</c>, or <paramref name="start" /> if there is none.</returns>
    /// <remarks>
    ///     The disc root holds the installer payload — <c>DATA1.CAB</c>, <c>AUTORUN/</c> and so on —
    ///     beside the installed <c>DATA1/</c>. Anchoring on the directory that owns <c>png/</c> keeps a
    ///     texture lookup from wandering into the rest of the disc.
    /// </remarks>
    /// <param name="start">The existing root-discovery boundary.</param>
    /// <param name="cancellationToken">Cancels directory enumeration between filesystem operations.</param>
    public static string FindInstalledRoot(string start, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Directory.Exists(Path.Combine(start, "png")))
        {
            return start;
        }

        try
        {
            foreach (var candidate in Directory.EnumerateDirectories(start, "png", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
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

        cancellationToken.ThrowIfCancellationRequested();
        return start;
    }

    /// <summary>
    ///     Resolves the texture for one mesh file, preferring what the engine binds to its class over
    ///     what the mesh's own material asks for.
    /// </summary>
    /// <param name="surfaceFileNameOrPath">
    ///     The sibling this mesh borrowed its texture coordinates from, if it borrowed any. A mesh
    ///     wearing another file's surface wears that file's skin: <c>abductwave</c> carries no material
    ///     and no class of its own, and is only drawn at all because it is Hugh's mesh exactly.
    ///     Consulted second, so a mesh the table does name keeps its own binding even when the donor it
    ///     matched on topology belongs to someone else.
    /// </param>
    /// <param name="aseFileNameOrPath">The mesh whose authored class binding is preferred.</param>
    /// <param name="materialBitmap">The fallback authored bitmap reference.</param>
    /// <param name="cancellationToken">Cancels lookup, container metadata and selected canvas decoding.</param>
    public ModelTexture? ResolveForMesh(
        string aseFileNameOrPath, string? materialBitmap, string? surfaceFileNameOrPath = null,
        CancellationToken cancellationToken = default)
    {
        CheckCancellation(cancellationToken);
        var named = _classes.TextureFor(aseFileNameOrPath)
                    ?? (surfaceFileNameOrPath is null ? null : _classes.TextureFor(surfaceFileNameOrPath));

        if (named is not null)
        {
            return Load(Path.GetFileNameWithoutExtension(named), cancellationToken);
        }

        return Resolve(materialBitmap, cancellationToken)
               ?? LoadFromContainerBesideShape(aseFileNameOrPath, materialBitmap, cancellationToken);
    }

    /// <summary>
    ///     Resolves a bare <c>*BITMAP</c> reference. Only meaningful for meshes no class claims.
    /// </summary>
    /// <param name="bitmapReference">The source bitmap name or path.</param>
    /// <param name="cancellationToken">Cancels discovery, loose-image decoding and PNG preparation.</param>
    public ModelTexture? Resolve(string? bitmapReference, CancellationToken cancellationToken = default)
    {
        CheckCancellation(cancellationToken);
        // The paths are Windows-style regardless of the host, so split on both separators.
        var stem = StemOf(bitmapReference);
        return stem is null ? null : Load(stem, cancellationToken);
    }

    /// <summary>Returns one cached texture or resolves it through the unchanged loose-image precedence.</summary>
    /// <param name="stem">Case-insensitive source art stem.</param>
    /// <param name="cancellationToken">Cancels discovery and result publication, including cached results.</param>
    /// <returns>The texture or null when no loose image can be decoded.</returns>
    private ModelTexture? Load(string stem, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        if (_cache.TryGetValue(stem, out var cached))
        {
            return cached;
        }

        var texture = LoadLoose(stem, cancellationToken);
        if (texture is null)
        {
            Missing.Add(stem);
            return null;
        }

        _cache[stem] = texture;
        return texture;
    }

    /// <summary>Decodes the same first loose candidate without swallowing cancellation.</summary>
    /// <param name="stem">The lookup stem.</param>
    /// <param name="cancellationToken">Cancels enumeration, source reads, image decoding and PNG preparation.</param>
    /// <returns>Decoded texture pixels or null for an absent/unreadable candidate.</returns>
    private ModelTexture? LoadLoose(string stem, CancellationToken cancellationToken)
    {
        _looseFiles ??= LooseImageIndex.ByStem(_root, cancellationToken);
        CheckCancellation(cancellationToken);
        if (!_looseFiles.TryGetValue(stem, out var path))
        {
            return null;
        }

        try
        {
            // Transparency is read rather than assumed. Every loose texture in the first game turns
            // out to be fully opaque, and marking one transparent costs it alpha testing, which
            // cannot anti-alias and leaves jagged edges wherever a mesh overlaps itself.
            var texture = CanvasTexture.From(LooseImageFile.Encode(path, _content, cancellationToken), stem);
            CheckCancellation(cancellationToken);
            return texture;
        }
        catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    ///     Finds the mesh's bitmap as a canvas in a container that also holds a shape of the mesh's
    ///     name — the one case where looking inside a container is unambiguous.
    /// </summary>
    /// <remarks>
    ///     Canvas names are unique only within their own container, so a bare name search across all 99
    ///     resolves to whichever container is enumerated first. Anchoring on the shape removes that: a
    ///     level that carries its own <c>3DSh</c> copy of the mesh keeps the mesh's texture beside it,
    ///     because that is how the level itself draws the object. In the shipped game this fires for
    ///     exactly one mesh — <c>diamondpress.ASE</c>, whose <c>press.bmp</c> never shipped as a PNG but
    ///     whose canvas sits in <c>level1b.omt</c> two chunks from <c>3DSh/diamondpress</c>.
    /// </remarks>
    /// <param name="aseFileNameOrPath">The original mesh used for same-container anchoring.</param>
    /// <param name="materialBitmap">The source bitmap reference.</param>
    /// <param name="cancellationToken">Cancels indexing, metadata reads and selected texture decoding.</param>
    /// <returns>The first anchored texture, or null under the existing unreadable-input policy.</returns>
    private ModelTexture? LoadFromContainerBesideShape(string aseFileNameOrPath, string? materialBitmap,
        CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var meshStem = Path.GetFileNameWithoutExtension(aseFileNameOrPath);
        var bitmapStem = StemOf(materialBitmap);
        if (meshStem.Length == 0 || bitmapStem is null)
        {
            return null;
        }

        _containers ??= IndexContainers(cancellationToken);
        var home = _containers.FirstOrDefault(c =>
            c.Shapes.Contains(meshStem) && c.Canvases.Contains(bitmapStem));
        if (home is null)
        {
            return null;
        }

        try
        {
            using var source = new OmtModelTextureSource(home.Path, _content, cancellationToken);
            var entry = source.ReadDirectory(cancellationToken).Entries.FirstOrDefault(e =>
                e.Directory == OmtFile.CanvasType &&
                string.Equals(e.Name, bitmapStem, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return null;
            }

            var identity = (home.Path, entry.Id, entry.Offset, entry.Size);
            if (_containerTextures.TryGetValue(identity, out var cached)) return cached;
            var texture = source.ReadTexture(entry.Offset, entry.Size, entry.Name, entry.Id, cancellationToken);
            CheckCancellation(cancellationToken);
            _containerTextures[identity] = texture;
            return texture;
        }
        catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
        {
            return null;
        }
    }

    /// <summary>One pass over every container, keeping only the names needed for the lookup.</summary>
    /// <param name="cancellationToken">Cancels file discovery, directory parsing and index publication.</param>
    /// <returns>Names in the original sorted-container order, with no retained file handles or payload arrays.</returns>
    private List<ContainerNames> IndexContainers(CancellationToken cancellationToken)
    {
        var index = new List<ContainerNames>();

        try
        {
            var files = new List<string>();
            foreach (var file in Directory.EnumerateFiles(_root, "*.omt", SearchOption.AllDirectories))
            {
                CheckCancellation(cancellationToken);
                files.Add(file);
            }
            foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                CheckCancellation(cancellationToken);
                try
                {
                    using var source = new OmtModelTextureSource(file, _content, cancellationToken);
                    var shapes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var canvases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in source.ReadDirectory(cancellationToken).Entries)
                    {
                        CheckCancellation(cancellationToken);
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

        CheckCancellation(cancellationToken);
        return index;
    }

    /// <summary>Checks both the request lifetime and the optional cache fingerprint lifetime.</summary>
    /// <param name="cancellationToken">The current model or export request.</param>
    private void CheckCancellation(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _content?.ThrowIfCancellationRequested();
    }

    /// <summary>Extracts an authored stem using either source path separator, independent of the host platform.</summary>
    /// <param name="bitmapReference">The optional source bitmap path.</param>
    /// <returns>The leaf stem or null for an absent reference.</returns>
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

    private sealed record ContainerNames(string Path, HashSet<string> Shapes, HashSet<string> Canvases);
}
