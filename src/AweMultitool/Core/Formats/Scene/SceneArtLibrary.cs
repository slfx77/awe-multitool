using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     Resolves the art a scene's records name, whichever way that generation names it.
/// </summary>
/// <remarks>
///     <para>
///         This is the one place the two generations' naming differs. A generation-2 body carries a bare
///         canvas name resolved inside the <c>Sceneart</c> container beside its scene; a generation-3 body
///         carries a path below the install, e.g. <c>Scenes\SBHouse\Backgrounds\Hlane01.tga</c>. Both come
///         out of <see cref="Resolve" /> as pixels, and nothing downstream has to know which it asked for.
///     </para>
///     <para>
///         Decoded images are cached, because a room draws the same cutout more than once —
///         <i>
///             Battle for
///             Bikini Bottom
///         </i>
///         's <c>dgmgc01</c> places ten copies of one 64-pixel coin — and decoding a
///         640-by-4800 backdrop twice is the expensive kind of waste.
///     </para>
/// </remarks>
public sealed class SceneArtLibrary : IDisposable
{
    /// <summary>
    ///     The canvas every generation-2 scene calls its backdrop.
    /// </summary>
    /// <remarks>
    ///     Not a guess: all 116 <i>Battle for Bikini Bottom</i> containers hold a canvas under this
    ///     name, and in all 116 it is the largest one there. No <c>2DOB</c> record names it, so the
    ///     engine draws it as the room itself rather than as a layer, and so does the compositor.
    /// </remarks>
    public const string BackgroundName = "background";

    private readonly Dictionary<string, CanvasImage?> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, CanvasRef> _canvases =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly OmtTextureSource? _container;
    private readonly List<string> _missing = [];
    private readonly string? _root;
    private readonly CancellationToken _cancellationToken;
    private readonly int _primaryBackgroundOccurrences;
    private readonly int _alternateBackgroundOccurrences;
    private bool _disposed;

    /// <summary>Owns the optional container and reads its directory without materializing it.</summary>
    /// <param name="container">The owned art container, or null for loose art.</param>
    /// <param name="root">The install root for loose paths.</param>
    /// <param name="cancellationToken">Cancels directory reads and subsequent art decoding.</param>
    private SceneArtLibrary(OmtTextureSource? container, string? root, CancellationToken cancellationToken)
    {
        _container = container;
        _root = root;
        _cancellationToken = cancellationToken;

        if (container is null)
        {
            return;
        }

        foreach (var item in container.ReadLive(cancellationToken))
        {
            _canvases.TryAdd(item.Name, item);
            if (item.Name.Equals(BackgroundName, StringComparison.OrdinalIgnoreCase))
            {
                _primaryBackgroundOccurrences++;
            }
            else if (item.Name.Equals("background2", StringComparison.OrdinalIgnoreCase))
            {
                _alternateBackgroundOccurrences++;
            }
        }
    }

    /// <summary>Names the library was asked for and could not produce, in order of first ask.</summary>
    public IReadOnlyList<string> Missing => _missing;

    /// <summary>How many distinct canvases the scene's container holds, or 0 for generation 3.</summary>
    public int CanvasCount => _canvases.Count;

    /// <summary>The backdrop, or null when the scene has none this reader can find.</summary>
    public CanvasImage? Background => Resolve(BackgroundName);

    /// <summary>Whether the retained art contains one unambiguous primary backdrop.</summary>
    internal bool HasUniquePrimaryBackground =>
        _primaryBackgroundOccurrences == 1 && _canvases.ContainsKey(BackgroundName);

    /// <summary>Counts original alternate backdrop occurrences, including duplicate names.</summary>
    internal int AlternateBackgroundCount => _alternateBackgroundOccurrences;

    /// <summary>Opens the art store for one scene.</summary>
    /// <param name="entry">The scene, as the catalogue found it.</param>
    /// <param name="installRoot">
    ///     The installed payload root, which is what a generation-3 body's path is relative to.
    /// </param>
    /// <param name="cancellationToken">Cancels metadata preparation and art decoding during composition.</param>
    public static SceneArtLibrary ForScene(SceneEntry entry, string installRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(installRoot);
        cancellationToken.ThrowIfCancellationRequested();

        if (entry.Generation == SceneGeneration.Generation2 && entry.ArtContainer is { } container)
        {
            var source = OmtTextureSource.Open(container);
            try
            {
                return new SceneArtLibrary(source, installRoot, cancellationToken);
            }
            catch
            {
                source.Dispose();
                throw;
            }
        }

        return new SceneArtLibrary(null, installRoot, cancellationToken);
    }

    /// <summary>
    ///     Decodes one piece of art, or returns null when it cannot be found or read.
    /// </summary>
    /// <remarks>
    ///     A miss is recorded rather than thrown, because a scene naming art its container does not hold
    ///     is a real and uninteresting condition — <i>Scooby-Doo 2</i>'s dress-up rooms name frames that
    ///     were never shipped — and one of them must not take the whole room down with it.
    /// </remarks>
    public CanvasImage? Resolve(string art)
    {
        ArgumentNullException.ThrowIfNull(art);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _cancellationToken.ThrowIfCancellationRequested();

        if (art.Length == 0)
        {
            return null;
        }

        if (_cache.TryGetValue(art, out var cached))
        {
            return cached;
        }

        var image = Load(art);
        _cache[art] = image;
        if (image is null)
        {
            _missing.Add(art);
        }

        return image;
    }

    /// <summary>Releases the retained container and cached pixels after composition finishes.</summary>
    public void Dispose()
    {
        _disposed = true;
        _container?.Dispose();
        _cache.Clear();
    }

    /// <summary>Resolves a container name or loose path, treating supported decode failures as missing art.</summary>
    /// <param name="art">The source-authored art name.</param>
    /// <returns>Decoded pixels, or null when the source is absent or malformed.</returns>
    private CanvasImage? Load(string art)
    {
        try
        {
            if (_container is not null)
            {
                return _canvases.TryGetValue(art, out var reference)
                    ? _container.Decode(reference, _cancellationToken)
                    : null;
            }

            return _root is not null && ResolvePath(_root, art) is { } file
                ? LooseImageFile.Decode(file, _cancellationToken)
                : null;
        }
        catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    ///     Turns a body's stored path into a file on disk, or null when nothing answers to it.
    /// </summary>
    /// <remarks>
    ///     The separator is normalised because the games are Windows-only and write backslashes, which
    ///     are an ordinary filename character everywhere else. The extension is retried because the
    ///     records name what the artist exported — <c>.tga</c> — while the disc ships the renamed
    ///     <c>.sba</c> and <c>.sbg</c> the installer produced.
    /// </remarks>
    private static string? ResolvePath(string root, string art)
    {
        var relative = art.Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);

        var direct = Path.Combine(root, relative);
        if (File.Exists(direct))
        {
            return direct;
        }

        var directory = Path.GetDirectoryName(direct);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(direct);
        foreach (var extension in LooseImageIndex.Extensions)
        {
            var candidate = Path.Combine(directory, stem + extension);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
