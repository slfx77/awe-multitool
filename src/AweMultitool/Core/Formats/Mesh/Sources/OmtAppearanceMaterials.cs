// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Resolves container-local presentation materials and prepared canvases into owned Shared collections.</summary>
internal sealed class OmtAppearanceMaterials
{
    private readonly Dictionary<int, ArchiveEntry?> _materialEntries = [];
    private readonly Dictionary<int, ArchiveEntry?> _canvasEntries = [];
    private readonly Dictionary<int, int> _materialIndices = [];
    private readonly Dictionary<int, int> _canvasIndices = [];
    private readonly OmSceneSource _source;
    private readonly OmtAppearanceMetadata _metadata;
    private readonly ModelAppearanceImages _images = new();
    internal List<SceneMaterial> Materials { get; } = [];
    internal List<SceneSampler> Samplers { get; } = [];
    internal IReadOnlyList<SceneImage> Images => _images.Images;

    /// <summary>Indexes links once while retaining ambiguity instead of picking one occurrence by display name or ID.</summary>
    internal OmtAppearanceMaterials(OmSceneSource source, OmtAppearanceMetadata metadata, CancellationToken token)
    {
        _source = source;
        _metadata = metadata;
        foreach (var entry in source.Entries)
        {
            token.ThrowIfCancellationRequested();
            var entries = entry.Directory switch
            {
                OmtFile.MaterialType => _materialEntries,
                OmtFile.CanvasType => _canvasEntries,
                _ => null
            };
            if (entries is not null && !entries.TryAdd(entry.Id, entry)) entries[entry.Id] = null;
        }
    }

    /// <summary>Preserves the existing visibility rule for negative or absent material links.</summary>
    internal bool HasMaterial(int id) => id >= 0 && _materialEntries.ContainsKey(id);

    /// <summary>Resolves one material and its canvas through bounded borrowed reads; unresolved links retain the existing fallback.</summary>
    /// <param name="input">The scoped source with its linked read and conversion cancellation.</param>
    /// <param name="id">The original material chunk ID, independent of directory occurrence identity.</param>
    /// <returns>The ordinary material index, or null for explicitly included collision/unresolved geometry.</returns>
    /// <exception cref="NotSupportedException">A referenced material or canvas has ambiguous occurrences.</exception>
    internal int? Resolve(OmSceneInput input, int id)
    {
        input.CheckCancellation();
        if (!HasMaterial(id)) return null;
        if (_materialIndices.TryGetValue(id, out var previous)) return previous;
        var entry = _materialEntries[id] ?? throw new NotSupportedException($"OMT material link {id} is ambiguous.");
        var parsed = input.ReadMaterial(entry);
        var image = ResolveCanvas(input, parsed.TextureChunkId);
        SceneTextureBinding? binding = image < 0 ? null : new SceneTextureBinding(image, Samplers.Count);
        var alpha = image < 0 ? (false, false) : _images.GetAlpha(image);
        var material = OmtMaterialPreparation.Create(entry.Name, parsed, binding, alpha.Item1, alpha.Item2);
        var index = Materials.Count;
        _metadata.CaptureMaterial(parsed, entry, _source.GetOrdinal(entry), index, image < 0 ? null : image, input.CancellationToken);
        if (image >= 0)
            Samplers.Add(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
                Images[image].MipLevels.Count > 0 ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
        Materials.Add(material);
        _materialIndices.Add(id, index);
        return index;
    }

    /// <summary>Finalizes wrapping and appends the existing explicit double-sided white collision fallback after authored materials.</summary>
    /// <returns>The same meshes, replacing only missing-material primitives with their final fallback index.</returns>
    internal IReadOnlyList<SceneMesh> Complete(IReadOnlyList<SceneMesh> meshes, CancellationToken token)
    {
        ModelTextureWrapPolicy.Apply(Materials, Samplers, meshes, token);
        if (!meshes.Any(static mesh => mesh.Primitives.Any(static primitive => primitive.MaterialIndex is null))) return meshes;
        var fallback = Materials.Count;
        Materials.Add(new SceneMaterial("default", Vector4.One, doubleSided: true, unlit: true));
        var completed = new List<SceneMesh>(meshes.Count);
        foreach (var mesh in meshes)
        {
            token.ThrowIfCancellationRequested();
            completed.Add(new SceneMesh(mesh.Name, mesh.Primitives.Select(primitive => primitive.MaterialIndex is not null
                ? primitive : new ScenePrimitive(primitive.Name, primitive.Vertices, primitive.Indices, fallback,
                    primitive.ColorEncoding, extrasJson: primitive.ExtrasJson)), mesh.ExtrasJson));
        }
        return completed;
    }

    /// <summary>Decodes each exact linked canvas once and preserves the established missing-canvas untextured fallback.</summary>
    private int ResolveCanvas(OmSceneInput input, int id)
    {
        if (id < 0) return -1;
        if (_canvasIndices.TryGetValue(id, out var previous)) return previous;
        if (!_canvasEntries.TryGetValue(id, out var entry))
        {
            _canvasIndices.Add(id, -1);
            return -1;
        }
        if (entry is null) throw new NotSupportedException($"OMT canvas link {id} is ambiguous.");
        var texture = input.ReadTexture(entry);
        var index = _images.Register(_source.GetOrdinal(entry).ToString(CultureInfo.InvariantCulture), texture, input.CancellationToken);
        _canvasIndices.Add(id, index);
        return index;
    }
}
