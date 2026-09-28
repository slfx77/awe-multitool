// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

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

    private readonly IAseTextureLibrary? _textures;
    private readonly CancellationToken _cancellationToken;
    private readonly List<SceneMaterial> _materials = [];
    private readonly ModelAppearanceImages _images = new();
    private readonly List<SceneSampler> _samplers = [];
    private readonly Dictionary<string, int> _materialIndices = new(StringComparer.Ordinal);
    private long _identityCharacters;
    private bool _complete;

    /// <summary>Captures the existing game texture adapter and one preparation lifetime without opening a source.</summary>
    /// <param name="textures">The caller's class/donor-aware texture library, or null for untextured presentation.</param>
    /// <param name="cancellationToken">Cancels preparation, image registration and final UV traversal.</param>
    /// <remarks>Container lookup and decoding observe cancellation during reads; loose-image decoding remains
    /// synchronous with surrounding checks. The encoded-byte limit bounds retained output, not transient decoded pixels.</remarks>
    public AseAppearanceMaterials(IAseTextureLibrary? textures = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _textures = textures;
        _cancellationToken = cancellationToken;
        Materials = _materials.AsReadOnly();
        Images = _images.Images;
        Samplers = _samplers.AsReadOnly();
    }

    /// <summary>The registered ordinary unlit materials in original first-use order.</summary>
    public IReadOnlyList<SceneMaterial> Materials { get; }
    /// <summary>The owned PNG base images and immutable authored mip levels, deduplicated by the legacy ordinal name rule.</summary>
    public IReadOnlyList<SceneImage> Images { get; }
    /// <summary>Per-textured-material samplers; final wrapping is established by <see cref="Complete(IEnumerable{SceneMesh})"/>.</summary>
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
            (transparency, softAlpha) = _images.GetAlpha(image);
            binding = new SceneTextureBinding(image, _samplers.Count);
            sampler = new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
                _images.Images[image].MipLevels.Count > 0 ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic);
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
    public void Complete(IEnumerable<SceneMesh> meshes) => Complete(meshes, AseAppearanceOptions.None);

    /// <summary>Applies optional level choices after complete texture resolution and before equivalent final wrapping.</summary>
    /// <param name="meshes">Final prepared geometry whose complete UV domains determine per-material wrapping.</param>
    /// <param name="appearance">The immutable scene-wide fallback and additive choices.</param>
    /// <remarks>The legacy builder computes wrapping while materials may still be unbound. Installing a fallback
    /// before this Shared wrap pass preserves those decisions without changing tint or inferring new alpha behavior.</remarks>
    internal void Complete(IEnumerable<SceneMesh> meshes, AseAppearanceOptions appearance)
    {
        ArgumentNullException.ThrowIfNull(meshes);
        ArgumentNullException.ThrowIfNull(appearance);
        _cancellationToken.ThrowIfCancellationRequested();
        if (_complete) throw new InvalidOperationException("ASE appearance material wrapping has already completed.");
        ApplyAppearance(appearance);
        var samplers = _samplers.ToArray();
        ModelTextureWrapPolicy.Apply(_materials, samplers, meshes, _cancellationToken);
        _cancellationToken.ThrowIfCancellationRequested();
        _samplers.Clear();
        _samplers.AddRange(samplers);
        _complete = true;
    }

    /// <summary>Preserves the legacy scene-wide PNG fallback and class additive policy on this builder's ordinary materials.</summary>
    /// <param name="appearance">Captured application choices; no game class is inferred here.</param>
    /// <remarks>Fallback images do not replace an existing image or recompute material tint, opacity or alpha classification.
    /// Each material receives its own sampler so different UV domains remain independent.</remarks>
    private void ApplyAppearance(AseAppearanceOptions appearance)
    {
        int? fallbackImage = null;
        if (_images.Images.Count == 0 && appearance.FallbackTextureName is { } name)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var texture = _textures?.Resolve(name, _cancellationToken);
            _cancellationToken.ThrowIfCancellationRequested();
            if (texture is not null) fallbackImage = RegisterImage(texture);
        }
        if (fallbackImage is null && appearance.AdditiveOpacity is null) return;
        for (var index = 0; index < _materials.Count; index++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var material = _materials[index];
            var binding = material.Texture;
            if (binding is null && fallbackImage is { } image)
            {
                binding = new SceneTextureBinding(image, _samplers.Count);
                _samplers.Add(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
                    _images.Images[image].MipLevels.Count > 0
                        ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
            }
            var color = appearance.AdditiveOpacity is { } opacity ? new Vector4(1, 1, 1, opacity) : material.BaseColor;
            var alpha = appearance.AdditiveOpacity is not null ? SceneAlphaMode.Additive : material.AlphaMode;
            _materials[index] = new SceneMaterial(material.Name, color, binding, alpha,
                material.AlphaCutoff, material.DoubleSided, material.Unlit, material.ExtrasJson);
        }
        _cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Copies one base PNG and retains immutable authored mips under the original first-name-occurrence policy.</summary>
    /// <param name="texture">The temporarily borrowed library image and classification.</param>
    /// <returns>The stable image index, using the first registered occurrence's pixels and alpha flags.</returns>
    private int RegisterImage(ModelTexture texture)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_images.TryGet(texture.Name, out var previous)) return previous;
        if (texture.Name.Length > MaximumIdentityCharacters - _identityCharacters)
            throw new InvalidDataException("ASE appearance image identity text exceeds its preparation budget.");
        var index = _images.Register(texture.Name, texture, _cancellationToken);
        _identityCharacters += texture.Name.Length;
        return index;
    }
}
