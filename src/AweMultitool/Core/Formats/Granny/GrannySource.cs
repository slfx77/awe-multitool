// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Source limits and format identities shared by Granny readers and their consumers.</summary>
internal static class GrannySource
{
    /// <summary>Encoded byte limit per model or animation, independent of the decompression budget.</summary>
    internal const int MaximumSourceBytes = 512 * 1024 * 1024;

    /// <summary>Recognizes only the legacy and registered reader identities supported by the existing anatomy adapters.</summary>
    /// <param name="scene">The exact document whose source identity selects an adapter, not anatomical authority.</param>
    /// <returns>The declared Granny family, or null for other and composed source formats.</returns>
    internal static ModelSourceKind? GetSourceKind(ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.SourceFormat switch
        {
            "Granny1" or "awt.grn" => ModelSourceKind.Granny1,
            "Granny2" or "awt.gr2" => ModelSourceKind.Granny2,
            _ => null
        };
    }
}
