using System.Collections.Immutable;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     Resolves the texture a Granny model names — a <c>.bmp</c> path in its string pool — to a decoded
///     <see cref="ModelTexture" />.
/// </summary>
/// <remarks>
///     Internal textures are handled by the generation-specific model builders. The games often also
///     ship source art: Employee of the Month in a sibling <c>&lt;model&gt;.omt</c> container, Jimmy vs
///     Negatron and later games as loose images. Those external sources are read through the same
///     texture-source seam every other mesh path uses.
/// </remarks>
public sealed class GrannyTextureLibrary
{
    private readonly string _installRoot;
    private Dictionary<string, ImmutableArray<string>>? _loose;
    private readonly SourceReadFingerprint? _content;
    private readonly Lock _materialGate = new();
    private GrnOmtMaterialCatalog? _materialCatalog;
    private string? _materialModelPath;
    private string? _materialSiblingPath;
    private long _materialSiblingLength;
    private long _materialSiblingWriteTicks;
    private long _materialSiblingCreationTicks;

    /// <summary>Creates a source-art resolver whose optional fingerprint observes all bytes consumed by this instance.</summary>
    /// <param name="installRoot">The installed game root used for existing companion precedence.</param>
    /// <param name="content">Optional exact-read identity owner; use a fresh resolver for each fingerprint.</param>
    public GrannyTextureLibrary(string installRoot, SourceReadFingerprint? content = null)
    {
        ArgumentNullException.ThrowIfNull(installRoot);
        _content = content;
        _installRoot = installRoot;
    }

    /// <summary>Starts a model read without carrying a prior request's material values across same-path source replacement.</summary>
    /// <remarks>The library's existing image index remains reusable. Within a read, all materials share one bounded
    /// catalog; each later model read rereads its actual directory and material payload even if file timestamps match.</remarks>
    internal void ResetMaterialContext()
    {
        lock (_materialGate)
        {
            _materialCatalog = null;
            _materialModelPath = null;
            _materialSiblingPath = null;
        }
    }

    /// <summary>Resolves one exact registered material from the model's actual same-directory, same-stem OMT.</summary>
    /// <param name="modelPath">The original model path, never an artist-machine texture filename.</param>
    /// <param name="registrationName">The unchanged Granny texture __ObjectName registration.</param>
    /// <param name="cancellationToken">Cancels sibling enumeration, directory parsing and bounded payload reads.</param>
    /// <returns>The owned exact material, or null when this model has no sibling or matching registration.</returns>
    /// <exception cref="InvalidDataException">Sibling or material names are ambiguous or a material is malformed.</exception>
    /// <exception cref="NotSupportedException">The exact material context exceeds its source or retention admission.</exception>
    /// <remarks>Only one current model catalog is cached. Full paths plus length and write/creation times invalidate
    /// ordinary replacements during one read. Model loaders reset this context before each request, so cached values
    /// do not survive same-path replacements which preserve timestamps. Fingerprinted resolvers retain actual reads.</remarks>
    internal GrnOmtMaterialBinding? ResolveMaterial(string modelPath, string registrationName,
        CancellationToken cancellationToken)
    {
        lock (_materialGate)
        {
            return ResolveMaterialCore(modelPath, registrationName, cancellationToken);
        }
    }

    /// <summary>Captures one material catalog while replacement requests cannot clear or mix its cached identity fields.</summary>
    /// <param name="modelPath">The original model whose same-stem sibling is eligible.</param>
    /// <param name="registrationName">The unchanged original registration identity.</param>
    /// <param name="cancellationToken">Cancels source work after the serialized catalog boundary is entered.</param>
    /// <returns>The exact owned binding, or null for absent context or name.</returns>
    private GrnOmtMaterialBinding? ResolveMaterialCore(string modelPath, string registrationName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(registrationName);
        CheckCancellation(cancellationToken);
        var fullModelPath = Path.GetFullPath(modelPath);
        var sibling = MaterialSiblingOmt(fullModelPath, cancellationToken);
        if (sibling is null)
        {
            _materialCatalog = null;
            return null;
        }
        var info = new FileInfo(sibling);
        info.Refresh();
        var length = info.Length;
        var writeTicks = info.LastWriteTimeUtc.Ticks;
        var creationTicks = info.CreationTimeUtc.Ticks;
        if (_materialCatalog is not null && _materialModelPath == fullModelPath && _materialSiblingPath == sibling &&
            _materialSiblingLength == length && _materialSiblingWriteTicks == writeTicks &&
            _materialSiblingCreationTicks == creationTicks)
        {
            return _materialCatalog.Resolve(registrationName, cancellationToken);
        }
        _materialCatalog = null;
        using var source = new FileStream(sibling, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var observed = _content?.ObserveReads(sibling + "\0granny-material-catalog", source, source.Length,
            leaveOpen: true);
        var catalog = GrnOmtMaterialCatalog.Read(observed ?? (Stream)source, sibling, null, null, cancellationToken);
        info.Refresh();
        if (!info.Exists || info.Length != length || info.LastWriteTimeUtc.Ticks != writeTicks ||
            info.CreationTimeUtc.Ticks != creationTicks || source.Length != length)
        {
            throw new IOException("The sibling OMT material source changed during preparation.");
        }
        CheckCancellation(cancellationToken);
        _materialModelPath = fullModelPath;
        _materialSiblingPath = sibling;
        _materialSiblingLength = length;
        _materialSiblingWriteTicks = writeTicks;
        _materialSiblingCreationTicks = creationTicks;
        _materialCatalog = catalog;
        return catalog.Resolve(registrationName, cancellationToken);
    }

    /// <summary>Finds the exact sibling filename while refusing multiple filesystem occurrences.</summary>
    /// <param name="modelPath">The full original model path.</param>
    /// <param name="cancellationToken">Cancels before and during enumeration.</param>
    /// <returns>The original sibling path, or null when absent; image fallback policy is unchanged.</returns>
    private static string? MaterialSiblingOmt(string modelPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(modelPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }
        var wanted = Path.GetFileNameWithoutExtension(modelPath) + ".omt";
        string? selected = null;
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(Path.GetFileName(file), wanted, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (selected is not null && selected != file)
            {
                throw new InvalidDataException($"Sibling material container '{wanted}' is ambiguous across filesystem occurrences.");
            }
            selected = file;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return selected;
    }

    /// <summary>The texture a model names, resolved to art on disc, or null when it is not found.</summary>
    public ModelTexture? Resolve(string modelPath, string textureName)
    {
        return Resolve(modelPath, textureName, true, CancellationToken.None);
    }

    /// <summary>Resolves one material using the existing single-texture fallback policy with request cancellation.</summary>
    /// <param name="modelPath">The original model whose sibling art is preferred.</param>
    /// <param name="textureName">The authored texture name.</param>
    /// <param name="cancellationToken">Cancels discovery, metadata and canvas reads.</param>
    /// <returns>The resolved texture or null when the existing candidates are absent/unreadable.</returns>
    public ModelTexture? Resolve(string modelPath, string textureName, CancellationToken cancellationToken) =>
        Resolve(modelPath, textureName, true, cancellationToken);

    /// <summary>The texture a model names, resolved to art on disc, or null when it is not found.</summary>
    /// <param name="allowSiblingFallback">
    ///     Whether a sibling OMT without an exact canvas-name match may supply its largest canvas. This
    ///     preserves legacy single-texture files whose source name went stale, but must be false for a
    ///     multi-texture model or one missing stem could silently receive another material's image.
    /// </param>
    /// <param name="modelPath">The original model whose sibling art is preferred.</param>
    /// <param name="textureName">The authored texture name.</param>
    /// <param name="cancellationToken">Cancels discovery, metadata reads and selected canvas decoding.</param>
    public ModelTexture? Resolve(string modelPath, string textureName, bool allowSiblingFallback,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(textureName);
        CheckCancellation(cancellationToken);

        var stem = SourceStem(textureName);
        if (stem.Length == 0)
        {
            return null;
        }

        // Exact canvas names are authoritative. Legacy single-texture callers may opt into the
        // fallback for stale source names; multi-texture consumers disable it or reject a returned
        // canvas whose name differs (GrnModelBuilder does the latter for its legacy resolver seam).
        var sibling = SiblingOmt(modelPath, cancellationToken);
        if (sibling is not null && FromContainer(sibling, stem, false, cancellationToken) is { } fromSibling)
        {
            return fromSibling;
        }

        _loose ??= Directory.Exists(_installRoot)
            ? LooseImageIndex.CandidatesByStem(_installRoot, cancellationToken) : [];
        CheckCancellation(cancellationToken);
        if (_loose.TryGetValue(stem, out var looseCandidates))
        {
            foreach (var loosePath in looseCandidates)
            {
                CheckCancellation(cancellationToken);
                if (IsUnrelatedActorCutout(modelPath, loosePath))
                {
                    continue;
                }

                try
                {
                    var texture = CanvasTexture.From(LooseImageFile.Encode(loosePath, _content, cancellationToken), stem);
                    CheckCancellation(cancellationToken);
                    return texture;
                }
                catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
                {
                    // One corrupt exact loose image must not suppress another same-stem candidate
                    // or the legacy sibling-container fallback below.
                }
            }
        }

        if (allowSiblingFallback && sibling is not null &&
            FromContainer(sibling, stem, true, cancellationToken) is { } fromSiblingFallback)
        {
            return fromSiblingFallback;
        }

        CheckCancellation(cancellationToken);
        return null;
    }

    /// <summary>
    ///     Generation 3 stores transparent dialogue portraits beneath
    ///     <c>Elements/Interface/Actors/Cutouts</c>. Their stems deliberately match character names,
    ///     but they are not the characters' 3D material art: for example, the 256-square proprietary
    ///     Biologist texture otherwise resolves to a 96-by-105 portrait and turns the whole model into
    ///     alpha-blended shards. A same-directory source remains eligible; only a cross-subsystem stem
    ///     collision is rejected.
    /// </summary>
    private static bool IsUnrelatedActorCutout(string modelPath, string loosePath)
    {
        var looseDirectory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(loosePath))!);
        if (!IsNamed(looseDirectory, "Cutouts") ||
            !IsNamed(looseDirectory.Parent, "Actors") ||
            !IsNamed(looseDirectory.Parent?.Parent, "Interface") ||
            !IsNamed(looseDirectory.Parent?.Parent?.Parent, "Elements"))
        {
            return false;
        }

        var modelDirectory = Path.GetDirectoryName(Path.GetFullPath(modelPath));
        return !string.Equals(
            modelDirectory, looseDirectory.FullName, StringComparison.OrdinalIgnoreCase);

        static bool IsNamed(DirectoryInfo? directory, string name)
        {
            return directory is not null && directory.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    ///     Returns the source-art stem from either Windows or Unix notation. Granny files preserve the
    ///     artists' Windows paths even when the command-line tool is running on Linux or macOS.
    /// </summary>
    internal static string SourceStem(string path)
    {
        var separator = path.LastIndexOfAny(['/', '\\']);
        var leaf = separator < 0 ? path : path[(separator + 1)..];
        return Path.GetFileNameWithoutExtension(leaf);
    }

    /// <summary>Preserves first matching sibling-container precedence while checking discovery cancellation.</summary>
    /// <param name="modelPath">The model whose basename determines its sibling container.</param>
    /// <param name="cancellationToken">Cancels between filesystem enumeration steps.</param>
    /// <returns>The existing case-insensitive sibling path or null.</returns>
    private static string? SiblingOmt(string modelPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(modelPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        var wanted = Path.GetFileNameWithoutExtension(modelPath) + ".omt";
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Path.GetFileName(file), wanted, StringComparison.OrdinalIgnoreCase)) return file;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>Reads the existing canvas ordering and decodes only its selected original range.</summary>
    /// <param name="omtPath">The exact sibling container to retain through metadata and decoding.</param>
    /// <param name="stem">The preferred case-insensitive canvas name.</param>
    /// <param name="allowFallback">Whether the existing largest-canvas fallback is permitted.</param>
    /// <param name="cancellationToken">Cancels bounded reads and image decoding.</param>
    /// <returns>The selected texture, or null for existing absent/unreadable-candidate cases.</returns>
    private ModelTexture? FromContainer(string omtPath, string stem, bool allowFallback,
        CancellationToken cancellationToken)
    {
        OmtModelTextureSource source;
        try
        {
            source = new OmtModelTextureSource(omtPath, _content, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        using (source)
        {
            IReadOnlyList<CanvasRef> canvases;
            try
            {
                canvases = source.ReadCanvases(cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return null;
            }

            if (canvases.Count == 0) return null;

            CheckCancellation(cancellationToken);
            var pick = canvases.FirstOrDefault(canvas =>
                string.Equals(canvas.Name, stem, StringComparison.OrdinalIgnoreCase));
            if (pick is null && allowFallback)
            {
                // The sibling container is the model's own art, so its largest canvas is the texture.
                pick = canvases.OrderByDescending(canvas => canvas.Length).First();
            }

            if (pick is null) return null;

            try
            {
                return source.ReadTexture(pick.Offset, pick.Length, pick.Name, pick.ChunkId, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>Checks request and exact-read fingerprint cancellation without caching a canceled discovery.</summary>
    /// <param name="cancellationToken">The current model, preview or export request.</param>
    private void CheckCancellation(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _content?.ThrowIfCancellationRequested();
    }
}
