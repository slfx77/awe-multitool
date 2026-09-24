// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Composes recovered ASE presentation materials and owned images directly into Shared scene collections.</summary>
/// <remarks>Use one instance per scene preparation, on one thread, and complete wrapping before constructing
/// the final document. The game library remains borrowed; no LegacyModelDocument or source-schema conversion is created.</remarks>
public sealed class AseAppearanceMaterials
{
    /// <summary>The maximum retained encoded base-image and authored-mip bytes in one prepared presentation.</summary>
    public const long MaximumEncodedImageBytes = 512L * 1024 * 1024;
    /// <summary>The maximum distinct material recipes or images retained in one preparation.</summary>
    public const int MaximumEntries = 65536;
    /// <summary>The aggregate cache-key and image-name text budget, measured in UTF-16 characters.</summary>
    public const int MaximumIdentityCharacters = 16 * 1024 * 1024;

    private readonly GameTextureLibrary? _textures;
    private readonly CancellationToken _cancellationToken;
    private readonly List<SceneMaterial> _materials = [];
    private readonly List<SceneImage> _images = [];
    private readonly List<SceneSampler> _samplers = [];
    private readonly List<(bool HasTransparency, bool HasSoftAlpha)> _imageAlpha = [];
    private readonly Dictionary<string, int> _materialIndices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _imageIndices = new(StringComparer.Ordinal);
    private long _encodedImageBytes;
    private long _identityCharacters;
    private bool _complete;

    /// <summary>Captures the existing game texture adapter and one preparation lifetime without opening a source.</summary>
    /// <param name="textures">The caller's class/donor-aware texture library, or null for untextured presentation.</param>
    /// <param name="cancellationToken">Cancels preparation, image registration and final UV traversal.</param>
    /// <remarks>The library's synchronous lookup observes cancellation before and after its existing decode,
    /// not during that decode. The encoded-byte limit bounds retained output, not the library's transient decode allocations.</remarks>
    public AseAppearanceMaterials(GameTextureLibrary? textures = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _textures = textures;
        _cancellationToken = cancellationToken;
        Materials = _materials.AsReadOnly();
        Images = _images.AsReadOnly();
        Samplers = _samplers.AsReadOnly();
    }

    /// <summary>The registered ordinary unlit materials in original first-use order.</summary>
    public IReadOnlyList<SceneMaterial> Materials { get; }
    /// <summary>The owned PNG base images and immutable authored mip levels, deduplicated by the legacy ordinal name rule.</summary>
    public IReadOnlyList<SceneImage> Images { get; }
    /// <summary>Per-textured-material samplers; final wrapping is established by <see cref="Complete"/>.</summary>
    public IReadOnlyList<SceneSampler> Samplers { get; }

    /// <summary>Resolves one existing material recipe and registers its owned Shared image without constructing a legacy document.</summary>
    /// <param name="meshFile">The original mesh file used for the first class-texture lookup.</param>
    /// <param name="surfaceFile">The own or donor surface file used for the cache and secondary class lookup.</param>
    /// <param name="material">The selected submaterial, or null for class-only skinning.</param>
    /// <param name="hasTexCoords">Whether texture lookup is permitted by the final surface.</param>
    /// <param name="doubleSided">The existing geometry preparation's reversed-face policy.</param>
    /// <returns>The existing or newly registered material index.</returns>
    /// <exception cref="InvalidOperationException">Wrapping has already completed.</exception>
    /// <exception cref="InvalidDataException">A retained output or identity exceeds its explicit budget.</exception>
    public int Resolve(string meshFile, string surfaceFile, AseMaterial? material, bool hasTexCoords, bool doubleSided)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_complete) throw new InvalidOperationException("ASE appearance material registration has completed.");
        var key = AseMaterialPreparation.CacheKey(surfaceFile, material, hasTexCoords, doubleSided);
        if (_materialIndices.TryGetValue(key, out var previous)) return previous;
        if (_materials.Count == MaximumEntries || key.Length > MaximumIdentityCharacters - _identityCharacters)
            throw new InvalidDataException("ASE appearance material count or identity text exceeds its preparation budget.");
        var prepared = AseMaterialPreparation.Resolve(meshFile, surfaceFile, material, hasTexCoords, doubleSided,
            _textures, _cancellationToken);
        SceneTextureBinding? binding = null;
        SceneSampler? sampler = null;
        var transparency = false;
        var softAlpha = false;
        if (prepared.Texture is { } texture)
        {
            var image = RegisterImage(texture);
            (transparency, softAlpha) = _imageAlpha[image];
            binding = new SceneTextureBinding(image, _samplers.Count);
            sampler = new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
                _images[image].MipLevels.Count > 0 ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic);
        }
        _cancellationToken.ThrowIfCancellationRequested();
        if (key.Length > MaximumIdentityCharacters - _identityCharacters)
            throw new InvalidDataException("ASE appearance material identity text exceeds its preparation budget.");
        var result = prepared.CreateMaterial(binding, transparency, softAlpha);
        var index = _materials.Count;
        if (sampler is { } registeredSampler) _samplers.Add(registeredSampler);
        _materials.Add(result);
        _materialIndices.Add(key, index);
        _identityCharacters += key.Length;
        return index;
    }

    /// <summary>Applies the same common wrap aggregation as legacy models to the complete final vertex UV domains.</summary>
    /// <param name="meshes">Final Shared meshes after donor and geometry preparation; their storage remains borrowed.</param>
    /// <exception cref="InvalidOperationException">Completion was already performed.</exception>
    /// <remarks>All UVs participate, matching legacy behavior. Material indices and image bytes remain stable;
    /// only per-material sampler wrapping changes, and lower mip filtering remains unchanged.</remarks>
    public void Complete(IEnumerable<SceneMesh> meshes)
    {
        ArgumentNullException.ThrowIfNull(meshes);
        _cancellationToken.ThrowIfCancellationRequested();
        if (_complete) throw new InvalidOperationException("ASE appearance material wrapping has already completed.");
        var repeats = ModelTextureWrapPolicy.Evaluate(_materials.Count,
            meshes.SelectMany(static mesh => mesh.Primitives).Select(static primitive =>
                (primitive.MaterialIndex ?? -1, primitive.Vertices.Select(static vertex => vertex.TexCoord))),
            _cancellationToken);
        var samplers = _samplers.ToArray();
        for (var index = 0; index < _materials.Count; index++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (_materials[index].Texture is not { } binding) continue;
            var wrap = repeats[index] ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
            samplers[binding.SamplerIndex] = samplers[binding.SamplerIndex] with { WrapU = wrap, WrapV = wrap };
        }
        _cancellationToken.ThrowIfCancellationRequested();
        _samplers.Clear();
        _samplers.AddRange(samplers);
        _complete = true;
    }

    /// <summary>Copies one base PNG and retains immutable authored mips under the original first-name-occurrence policy.</summary>
    /// <param name="texture">The temporarily borrowed library image and classification.</param>
    /// <returns>The stable image index, using the first registered occurrence's pixels and alpha flags.</returns>
    private int RegisterImage(ModelTexture texture)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_imageIndices.TryGetValue(texture.Name, out var previous)) return previous;
        if (_images.Count == MaximumEntries || texture.Name.Length > MaximumIdentityCharacters - _identityCharacters)
            throw new InvalidDataException("ASE appearance image count or identity text exceeds its preparation budget.");
        if (texture.PngBytes.Length == 0 || texture.MipLevels.Count > 30)
            throw new InvalidDataException("ASE appearance images require an encoded base PNG and at most thirty authored lower mips.");
        long bytes = texture.PngBytes.LongLength;
        foreach (var mip in texture.MipLevels)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (mip is null) throw new InvalidDataException("ASE appearance mip levels cannot contain null entries.");
            bytes = checked(bytes + mip.ByteLength);
        }
        if (bytes > MaximumEncodedImageBytes - _encodedImageBytes)
            throw new InvalidDataException("ASE appearance encoded images exceed the 512 MiB preparation budget.");
        var image = new SceneImage(texture.Name, texture.PngBytes, SceneJson.Serialize(new JsonObject
        {
            ["aweSourceImage"] = new JsonObject
            {
                ["chunkId"] = texture.SourceChunkId, ["width"] = texture.Width, ["height"] = texture.Height,
                ["hasTransparency"] = texture.HasTransparency, ["hasSoftAlpha"] = texture.HasSoftAlpha
            }
        }), texture.MipLevels);
        _cancellationToken.ThrowIfCancellationRequested();
        var index = _images.Count;
        _images.Add(image);
        _imageAlpha.Add((texture.HasTransparency, texture.HasSoftAlpha));
        _imageIndices.Add(texture.Name, index);
        _encodedImageBytes += bytes;
        _identityCharacters += texture.Name.Length;
        return index;
    }
}
