using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Applies the legacy writer's untextured fallback for empty prepared PNGs during export only.</summary>
/// <remarks>Native source admission retains its image requirements. Nonempty image payloads are never decoded,
/// repaired or replaced by this preparation.</remarks>
internal static class AweExportTextures
{
    private const string MetadataName = "aweTextureFallback";

    /// <summary>Removes empty image slots and remaps their material bindings without changing source content.</summary>
    /// <param name="source">The stable prepared document whose objects and encoded buffers remain unchanged.</param>
    /// <param name="token">Cancellation checked during texture scans, material preparation and collection copying.</param>
    /// <returns>The source without empty images, otherwise an export snapshot sharing all unchanged content.</returns>
    /// <exception cref="ArgumentNullException">The source document is null.</exception>
    /// <exception cref="InvalidDataException">Source metadata is not object-shaped or already declares this policy.</exception>
    /// <remarks>Only bindings to in-range source textures are remapped. Already invalid indices retain the existing
    /// material adapter's untextured behavior. Material indices, repeated object aliases and every other surface
    /// property are retained. Valid images and authored mip buffers remain shared without copying or decoding.
    /// Time and auxiliary storage are linear in the existing texture, material and document collection counts;
    /// provenance has one row per texture and one per affected material, with no pixel-sized allocations.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        token.ThrowIfCancellationRequested();
        if (!HasEmptyImage(source, token)) return source;

        var extras = SourceExtras(source);
        token.ThrowIfCancellationRequested();
        var result = Snapshot(source, token);
        var mapping = new int?[source.Textures.Count];
        var textures = new JsonArray();
        for (var index = 0; index < source.Textures.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var texture = source.Textures[index];
            if (texture.PngBytes.Length > 0)
            {
                mapping[index] = result.Textures.Count;
                result.Textures.Add(texture);
            }
            var entry = new JsonObject { ["sourceTexture"] = index, ["exportTexture"] = mapping[index] };
            if (mapping[index] is null)
            {
                entry["name"] = texture.Name;
                entry["sourceChunkId"] = texture.SourceChunkId;
                entry["width"] = texture.Width;
                entry["height"] = texture.Height;
                entry["hasTransparency"] = texture.HasTransparency;
                entry["hasSoftAlpha"] = texture.HasSoftAlpha;
                entry["omittedMipCount"] = texture.MipLevels.Count;
            }
            textures.Add(entry);
        }

        var materials = new JsonArray();
        var replacements = new Dictionary<RenderMaterial, RenderMaterial>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < source.Materials.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var material = source.Materials[index];
            if (material.TextureIndex is not { } original || (uint)original >= (uint)mapping.Length ||
                mapping[original] == original)
            {
                result.Materials.Add(material);
                continue;
            }
            var replacement = mapping[original];
            if (!replacements.TryGetValue(material, out var prepared))
            {
                prepared = CopyMaterial(material, replacement);
                replacements.Add(material, prepared);
            }
            result.Materials.Add(prepared);
            materials.Add(new JsonObject
            {
                ["sourceMaterial"] = index,
                ["sourceTexture"] = original,
                ["exportTexture"] = replacement
            });
        }

        extras.Add(MetadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "legacy-empty-png-untextured",
            ["textures"] = textures,
            ["materials"] = materials
        });
        token.ThrowIfCancellationRequested();
        result.ExtrasJson = SceneJson.Serialize(extras);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Checks for the exact legacy fallback condition without allocating a projection.</summary>
    /// <param name="source">The unchanged prepared texture collection.</param>
    /// <param name="token">Cancellation checked for each texture slot.</param>
    /// <returns>Whether at least one prepared PNG has no encoded bytes.</returns>
    private static bool HasEmptyImage(LegacyModelDocument source, CancellationToken token)
    {
        foreach (var texture in source.Textures)
        {
            token.ThrowIfCancellationRequested();
            if (texture.PngBytes.Length == 0) return true;
        }
        return false;
    }

    /// <summary>Copies every surface property while replacing only the prepared image index.</summary>
    /// <param name="source">The unchanged original surface.</param>
    /// <param name="textureIndex">The compacted image identity, or null for an omitted empty PNG.</param>
    /// <returns>An owned surface with the same factors, sampling, lighting and alpha semantics.</returns>
    private static RenderMaterial CopyMaterial(RenderMaterial source, int? textureIndex) => new()
    {
        Name = source.Name,
        BaseColor = source.BaseColor,
        TextureIndex = textureIndex,
        AlphaMode = source.AlphaMode,
        AlphaCutoff = source.AlphaCutoff,
        DoubleSided = source.DoubleSided,
        RepeatTexture = source.RepeatTexture,
        Unlit = source.Unlit
    };

    /// <summary>Copies every document field except the separately prepared textures, materials and extras.</summary>
    /// <param name="source">The original document retaining geometry, hierarchy, animation and diagnostics.</param>
    /// <param name="token">Cancellation checked while copying unchanged collection references.</param>
    /// <returns>A snapshot borrowing content that texture preparation never changes.</returns>
    private static LegacyModelDocument Snapshot(LegacyModelDocument source, CancellationToken token)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        CopyCollection(source.Scenes, result.Scenes, token);
        CopyCollection(source.Nodes, result.Nodes, token);
        CopyCollection(source.Meshes, result.Meshes, token);
        CopyCollection(source.Skins, result.Skins, token);
        CopyCollection(source.SkeletalAnimations, result.SkeletalAnimations, token);
        CopyCollection(source.Diagnostics, result.Diagnostics, token);
        CopyCollection(source.NativePreviewLimitations, result.NativePreviewLimitations, token);
        return result;
    }

    /// <summary>Retains collection order and aliases with cancellation at bounded intervals.</summary>
    /// <typeparam name="T">An unchanged source collection element.</typeparam>
    /// <param name="source">The stable source collection.</param>
    /// <param name="destination">The snapshot's independently owned collection.</param>
    /// <param name="token">Cancellation checked while copying references.</param>
    private static void CopyCollection<T>(IReadOnlyList<T> source, List<T> destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        for (var index = 0; index < source.Count; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            destination.Add(source[index]);
        }
    }

    /// <summary>Preserves source extras and rejects a collision before recording texture fallback provenance.</summary>
    /// <param name="source">The unchanged document with optional object-shaped metadata.</param>
    /// <returns>An owned metadata object preserving every existing source property.</returns>
    /// <exception cref="InvalidDataException">The metadata is not an object or already declares this fallback.</exception>
    private static JsonObject SourceExtras(LegacyModelDocument source)
    {
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey(MetadataName))
            throw new InvalidDataException("Source metadata already declares AWE texture fallback.");
        return extras;
    }
}
