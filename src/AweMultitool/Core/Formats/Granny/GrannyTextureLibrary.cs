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
    private readonly Lazy<Dictionary<string, ImmutableArray<string>>> _loose;
    private readonly SourceReadFingerprint? _content;

    /// <summary>Creates a source-art resolver whose optional fingerprint observes all bytes consumed by this instance.</summary>
    /// <param name="installRoot">The installed game root used for existing companion precedence.</param>
    /// <param name="content">Optional exact-read identity owner; use a fresh resolver for each fingerprint.</param>
    public GrannyTextureLibrary(string installRoot, SourceReadFingerprint? content = null)
    {
        ArgumentNullException.ThrowIfNull(installRoot);
        _content = content;
        _loose = new Lazy<Dictionary<string, ImmutableArray<string>>>(() =>
            Directory.Exists(installRoot) ? LooseImageIndex.CandidatesByStem(installRoot) : []);
    }

    /// <summary>The texture a model names, resolved to art on disc, or null when it is not found.</summary>
    public ModelTexture? Resolve(string modelPath, string textureName)
    {
        return Resolve(modelPath, textureName, true);
    }

    /// <summary>The texture a model names, resolved to art on disc, or null when it is not found.</summary>
    /// <param name="allowSiblingFallback">
    ///     Whether a sibling OMT without an exact canvas-name match may supply its largest canvas. This
    ///     preserves legacy single-texture files whose source name went stale, but must be false for a
    ///     multi-texture model or one missing stem could silently receive another material's image.
    /// </param>
    public ModelTexture? Resolve(string modelPath, string textureName, bool allowSiblingFallback)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(textureName);

        var stem = SourceStem(textureName);
        if (stem.Length == 0)
        {
            return null;
        }

        // Exact canvas names are authoritative. Legacy single-texture callers may opt into the
        // fallback for stale source names; multi-texture consumers disable it or reject a returned
        // canvas whose name differs (GrnModelBuilder does the latter for its legacy resolver seam).
        var sibling = SiblingOmt(modelPath);
        if (sibling is not null && FromContainer(sibling, stem, false) is { } fromSibling)
        {
            return fromSibling;
        }

        if (_loose.Value.TryGetValue(stem, out var looseCandidates))
        {
            foreach (var loosePath in looseCandidates)
            {
                if (IsUnrelatedActorCutout(modelPath, loosePath))
                {
                    continue;
                }

                try
                {
                    return CanvasTexture.From(LooseImageFile.Encode(loosePath, _content), stem);
                }
                catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
                {
                    // One corrupt exact loose image must not suppress another same-stem candidate
                    // or the legacy sibling-container fallback below.
                }
            }
        }

        if (allowSiblingFallback && sibling is not null &&
            FromContainer(sibling, stem, true) is { } fromSiblingFallback)
        {
            return fromSiblingFallback;
        }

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

    private static string? SiblingOmt(string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        var wanted = Path.GetFileNameWithoutExtension(modelPath) + ".omt";
        return Directory.EnumerateFiles(directory)
            .FirstOrDefault(file => string.Equals(
                Path.GetFileName(file), wanted, StringComparison.OrdinalIgnoreCase));
    }

    private ModelTexture? FromContainer(string omtPath, string stem, bool allowFallback)
    {
        byte[] data;
        try
        {
            data = SourceFileRead.ReadAllBytes(omtPath, _content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        IReadOnlyList<CanvasRef> canvases;
        try
        {
            canvases = CanvasCatalog.ReadLive(omtPath, data);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        if (canvases.Count == 0)
        {
            return null;
        }

        var pick = canvases.FirstOrDefault(canvas =>
            string.Equals(canvas.Name, stem, StringComparison.OrdinalIgnoreCase));
        if (pick is null && allowFallback)
        {
            // The sibling container is the model's own art, so its largest canvas is the texture.
            pick = canvases.OrderByDescending(canvas => canvas.Length).First();
        }

        if (pick is null)
        {
            return null;
        }

        try
        {
            return CanvasTexture.From(
                OmtTextureSource.Encode(data.AsSpan(pick.Offset, pick.Length), pick.Name),
                pick.Name,
                pick.ChunkId);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            return null;
        }
    }
}
