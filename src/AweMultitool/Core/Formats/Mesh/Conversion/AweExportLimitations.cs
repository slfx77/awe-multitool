using System.Text.Json.Nodes;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Discloses unsupported source behavior when exporting the historical prepared channels.</summary>
/// <remarks>Unsupported producer channels remain absent. This metadata permits no native or source-fidelity
/// claim and does not change the prepared geometry, animation or native admission policy.</remarks>
internal static class AweExportLimitations
{
    private const string MetadataName = "aweExportLimitations";

    /// <summary>Records exact ordered native limitations without replacing existing source metadata.</summary>
    /// <param name="extras">The exclusively owned export metadata receiving one complete disclosure record.</param>
    /// <param name="limitations">The unchanged producer limitation strings, retaining order and duplicates.</param>
    /// <param name="token">Cancellation checked before admission, for each copied string and before publication.</param>
    /// <exception cref="ArgumentNullException">The metadata or limitation collection is null.</exception>
    /// <exception cref="InvalidDataException">Nonempty limitations would collide with a reserved metadata key.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled before the complete record is added.</exception>
    /// <remarks>An empty list leaves metadata unchanged. Otherwise the owned record is built before the final
    /// add, so collisions and cancellation leave the destination unchanged. Work and storage are linear in
    /// the limitation collection; strings are neither deduplicated, interpreted nor rewritten.</remarks>
    internal static void Record(JsonObject extras, IReadOnlyList<string> limitations, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(extras);
        ArgumentNullException.ThrowIfNull(limitations);
        token.ThrowIfCancellationRequested();
        if (limitations.Count == 0) return;
        if (extras.ContainsKey(MetadataName))
            throw new InvalidDataException("Source metadata already declares AWE export limitations.");

        var entries = new JsonArray();
        foreach (var limitation in limitations)
        {
            token.ThrowIfCancellationRequested();
            entries.Add((JsonNode?)JsonValue.Create(limitation));
        }
        var record = new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "legacy-prepared-channels",
            ["nativeFidelity"] = false,
            ["limitations"] = entries
        };
        token.ThrowIfCancellationRequested();
        extras.Add(MetadataName, record);
    }
}
