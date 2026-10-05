// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Copies a borrowed texture lookup into source-independent material provenance.</summary>
internal static class Gr2MaterialTextureMetadata
{
    /// <summary>Records exact source addresses and map occurrences without retaining reader objects.</summary>
    /// <param name="materialIndex">Global prepared material slot.</param>
    /// <param name="materialAddress">Original material occurrence.</param>
    /// <param name="selection">Completed bounded texture lookup.</param>
    /// <param name="cancellationToken">Cancels the map-path copy.</param>
    /// <returns>A new owned JSON row; callers admit its aggregate retained size.</returns>
    internal static JsonObject Create(int materialIndex, Gr2Address materialAddress,
        Gr2MaterialTextureSelection selection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = new JsonArray();
        foreach (var ordinal in selection.MapOccurrences)
        {
            cancellationToken.ThrowIfCancellationRequested();
            path.Add(JsonValue.Create(ordinal));
        }
        return new JsonObject
        {
            ["materialOrdinal"] = materialIndex,
            ["materialAddress"] = Address(materialAddress),
            ["policy"] = selection.PolicyId,
            ["textureAddress"] = selection.Texture is { } texture ? Address(texture.Address) : null,
            ["textureMaterialAddress"] = selection.TextureMaterialAddress is { } owner ? Address(owner) : null,
            ["mapOccurrences"] = path,
            ["suppressedCycles"] = selection.CycleCount
        };
    }

    /// <summary>Preserves section and offset as independent machine identifiers.</summary>
    /// <param name="address">Original reflected address.</param>
    /// <returns>An owned address object with unchanged integer fields.</returns>
    private static JsonObject Address(Gr2Address address) => new()
    {
        ["section"] = address.Section,
        ["offset"] = address.Offset
    };
}
