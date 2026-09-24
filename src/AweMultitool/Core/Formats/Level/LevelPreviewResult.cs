// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Retains source-independent level or prop preparation and the existing assembly status counters.</summary>
/// <remarks>This result owns no open source, lease or decoder. Native consumers use Preparation directly;
/// browser and export consumers request its lazy encoding only when needed.</remarks>
internal sealed class LevelPreviewResult
{
    /// <summary>Retains completed preparation and snapshots its status messages without copying geometry or images.</summary>
    /// <param name="preparation">The completed native or legacy presentation, with deferred output encoding.</param>
    /// <param name="entityCount">Objects declared by the selected entity file; zero for props.</param>
    /// <param name="spriteCount">Sprite billboards placed by level assembly; zero for props.</param>
    /// <param name="meshCount">Placed entity bodies, or one for a selected prop even when collision filtering hides it.</param>
    /// <param name="textureCount">Owned textures in the prepared presentation.</param>
    /// <param name="warnings">Existing assembly warnings in stable display order; empty for independently selected props.</param>
    internal LevelPreviewResult(ModelPreviewPreparation preparation, int entityCount, int spriteCount,
        int meshCount, int textureCount, IReadOnlyList<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(warnings);
        Preparation = preparation;
        EntityCount = entityCount;
        SpriteCount = spriteCount;
        MeshCount = meshCount;
        TextureCount = textureCount;
        Warnings = Array.AsReadOnly(warnings.ToArray());
    }

    /// <summary>Gets the owned presentation and its lazy browser/export encoding.</summary>
    internal ModelPreviewPreparation Preparation { get; }
    /// <summary>Gets the number of objects declared by the entity population.</summary>
    internal int EntityCount { get; }
    /// <summary>Gets the number of sprite billboards actually placed.</summary>
    internal int SpriteCount { get; }
    /// <summary>Gets the existing placed-body or selected-prop count.</summary>
    internal int MeshCount { get; }
    /// <summary>Gets the retained presentation texture count without exporting it.</summary>
    internal int TextureCount { get; }
    /// <summary>Gets the immutable assembly warnings; direct prop diagnostics remain on their shared scene.</summary>
    internal IReadOnlyList<string> Warnings { get; }
}
