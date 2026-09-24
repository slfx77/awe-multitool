// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Resolves exact in-container links once while borrowing all source ownership from the active model read.</summary>
internal sealed class OmtModelSourceState
{
    private const long MaximumMaterialBytes = 64L * 1024 * 1024;
    private const long MaximumOriginalImageBytes = 128L * 1024 * 1024;
    private const long MaximumDerivedImageBytes = 256L * 1024 * 1024;
    private readonly ModelReadContext _context;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<(string Type, int Id), List<OmtSourceDirectoryEntry>> _entries = [];
    private readonly Dictionary<int, OmMaterial> _sourceMaterials = [];
    private readonly Dictionary<(int, bool, ushort, short, int, int, short), int> _materialVariants = [];
    private readonly Dictionary<(string Type, int Id), SceneTextureBinding> _textures = [];
    private readonly HashSet<string> _diagnosticCodes = new(StringComparer.Ordinal);
    private long _materialBytes;
    private long _originalImageBytes;
    private long _derivedImageBytes;

    /// <summary>Indexes all original occurrences before resolving any link; duplicate IDs remain explicit.</summary>
    internal OmtModelSourceState(ModelReadContext context, OmtDirectory directory, CancellationToken cancellationToken)
    {
        _context = context;
        _cancellationToken = cancellationToken;
        foreach (var entry in directory.SourceEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = (entry.Type, entry.Id);
            if (!_entries.TryGetValue(key, out var entries))
            {
                entries = [];
                _entries.Add(key, entries);
            }
            entries.Add(entry);
        }
    }

    /// <summary>Typed material variants retain polygon raster differences instead of merging by display name.</summary>
    internal List<SceneMaterial> Materials { get; } = [];
    /// <summary>Images are retained once per exact original canvas link.</summary>
    internal List<SceneImage> Images { get; } = [];
    /// <summary>Native source declarations accompanying the typed projection.</summary>
    internal OmtModelNativeBuffer NativeStates { get; } = new();
    /// <summary>Interpretation limits and unresolved links, independently visible to inspection and conversion.</summary>
    internal List<SceneDiagnostic> Diagnostics { get; } = [];
    /// <summary>Directory occurrence ordinals actually consumed for the selected shape's materials and images.</summary>
    internal HashSet<int> UsedEntries { get; } = [];

    /// <summary>Builds one material index per original polygon; absent or deleted material links retain NoDraw semantics.</summary>
    /// <param name="input">The complete borrowed container extent.</param>
    /// <param name="shape">A strictly read shape with original polygon link fields.</param>
    /// <returns>Indices into Materials, with null only for the source's undrawn polygons.</returns>
    internal int?[] ReadMaterials(BorrowedBinaryReader input, OmShape shape)
    {
        var result = new int?[shape.Polygons.Length];
        var missing = 0;
        for (var index = 0; index < result.Length; index++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var polygon = shape.Polygons[index];
            var fields = polygon.Source ?? throw new ArgumentException("Source polygons require exact metadata.", nameof(shape));
            var entry = Resolve(fields.MaterialLink, OmtFile.MaterialType);
            if (entry is null) { missing++; continue; }
            var key = (entry.Ordinal, polygon.TwoSided, fields.TwoSidedFlag, fields.PriorityKey,
                BitConverter.SingleToInt32Bits(fields.CorrectSorting), BitConverter.SingleToInt32Bits(fields.BackCorrectSorting), fields.SortReferencePoint);
            if (_materialVariants.TryGetValue(key, out var existing)) { result[index] = existing; continue; }
            if (Materials.Count == 4096) throw new NotSupportedException("OMT exceeds 4096 distinct material/raster variants.");
            if (!_sourceMaterials.TryGetValue(entry.Ordinal, out var material))
            {
                if (entry.Length > MaximumMaterialBytes - _materialBytes)
                    throw new NotSupportedException("OMT material payloads exceed the 64 MiB aggregate read budget.");
                material = OmMaterialFile.ParseSource(input.Slice(entry.Offset, entry.Length), entry.Name, _cancellationToken);
                _sourceMaterials.Add(entry.Ordinal, material);
                _materialBytes += entry.Length;
                UsedEntries.Add(entry.Ordinal);
            }
            var texture = ReadTexture(input, material.Source!.TextureLink);
            var built = OmtModelMaterialBuilder.Build(material, polygon, texture, Materials.Count, _cancellationToken);
            result[index] = Materials.Count;
            _materialVariants.Add(key, Materials.Count);
            Materials.Add(built.Material);
            NativeStates.AddRange(built.NativeStates, _cancellationToken);
            // These explain shared projection rules, so duplicate messages add no information per variant.
            Diagnostics.AddRange(built.Diagnostics.Where(diagnostic => _diagnosticCodes.Add(diagnostic.Code)));
        }
        if (missing > 0)
            Diagnostics.Add(new SceneDiagnostic("awt.omt.no-draw", DocumentText.Raw(
                $"{missing} polygons have absent or deleted material links. Their source geometry is retained as NoDraw; no collision classification or substitute visible material is inferred.")));
        return result;
    }

    /// <summary>Resolves source type and signed ID together, refusing ambiguous occurrences instead of choosing one.</summary>
    private OmtSourceDirectoryEntry? Resolve(OmStreamLinkSource? link, string expectedType)
    {
        if (link?.FilledFlag is null or 0) return null;
        if (link.ChunkType != expectedType)
            throw new NotSupportedException($"The OMT link declares '{link.ChunkType}', but this field requires '{expectedType}'.");
        if (!_entries.TryGetValue((expectedType, link.ChunkId!.Value), out var matches)) return null;
        if (matches.Count != 1)
            throw new NotSupportedException($"The OMT {expectedType} link ID {link.ChunkId} is ambiguous across {matches.Count} original directory occurrences.");
        return matches[0];
    }

    /// <summary>Retains one original canvas plus its explicitly produced PNG, or a visible unresolved-image declaration.</summary>
    private SceneTextureBinding? ReadTexture(BorrowedBinaryReader input, OmStreamLinkSource? link)
    {
        if (link?.FilledFlag is null or 0) return null;
        var key = (link.ChunkType!, link.ChunkId!.Value);
        if (_textures.TryGetValue(key, out var existing)) return existing;
        var entry = Resolve(link, OmtFile.CanvasType);
        SceneImage image;
        if (entry is null)
        {
            image = new SceneImage($"{key.Item1}:{key.Item2}", new SceneImageSource("omt.canvas", new SceneTextureDescriptor(), null,
                origin: SceneImageOrigin.SourceReference, missingReason: $"No original {key.Item1} entry has signed ID {key.Item2}."));
        }
        else
        {
            if (entry.Length > MaximumOriginalImageBytes - _originalImageBytes)
                throw new NotSupportedException("OMT original canvas content exceeds the 128 MiB aggregate image budget.");
            image = OmtModelCanvasBuilder.Read(input.Slice(entry.Offset, entry.Length),
                entry.Name.Length == 0 ? $"{entry.Type}:{entry.Id}" : entry.Name,
                new SceneSourceLocation(_context.Item.Reference.SourceId, $"omt.chunk:{entry.Ordinal}", entry.Offset, entry.Length,
                    _context.Item.Reference), _context.Purpose, _cancellationToken);
            var source = image.Source!;
            var derivedBytes = source.Derivation?.Payload?.ByteLength ?? 0;
            if (derivedBytes > MaximumDerivedImageBytes - _derivedImageBytes)
                throw new NotSupportedException("OMT produced images exceed the 256 MiB aggregate image budget.");
            _originalImageBytes += source.Original?.ByteLength ?? 0;
            _derivedImageBytes += derivedBytes;
            UsedEntries.Add(entry.Ordinal);
        }
        var binding = new SceneTextureBinding(Images.Count, 0);
        Images.Add(image);
        _textures.Add(key, binding);
        return binding;
    }
}
