using System.Text.Json.Nodes;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Records prepared material references resolved by the existing unlit white export fallback.</summary>
internal static class AweExportMaterialFallback
{
    /// <summary>Identifies OMT references that previously selected the complete legacy writer and its morph-clock policy.</summary>
    /// <param name="document">The prepared source before material references are normalized.</param>
    /// <param name="token">Cancellation checked for each primitive.</param>
    /// <returns>Whether a missing reference other than the already admitted collision sentinel selected legacy output.</returns>
    internal static bool RequiresLegacyClockLookup(LegacyModelDocument document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (document.SourceKind != ModelSourceKind.Omt) return false;
        foreach (var mesh in document.Meshes)
        {
            token.ThrowIfCancellationRequested();
            foreach (var materialIndex in mesh.Primitives.Select(static primitive => primitive.MaterialIndex))
            {
                token.ThrowIfCancellationRequested();
                if (materialIndex != -1 && (uint)materialIndex >= (uint)document.Materials.Count)
                    return true;
            }
        }
        return false;
    }

    /// <summary>Retains invalid source references separately from their normalized fallback material.</summary>
    /// <param name="document">The export snapshot whose primitive and material indices remain unchanged.</param>
    /// <param name="extras">Owned metadata receiving one complete record when a fallback is used.</param>
    /// <param name="token">Cancellation checked while scanning meshes and primitives and before publication.</param>
    /// <exception cref="InvalidDataException">Source metadata already uses the reserved fallback key.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled before publication.</exception>
    /// <remarks>Indices identify the prepared document; any earlier geometry compaction retains its own
    /// source mapping in aweGeometryRecovery. Work is linear in primitive count and storage is linear in
    /// fallback references. No source primitive or material is changed.</remarks>
    internal static void Record(LegacyModelDocument document, JsonObject extras, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        const string key = "aweMaterialFallback";
        JsonArray? entries = null;
        for (var mesh = 0; mesh < document.Meshes.Count; mesh++)
        {
            token.ThrowIfCancellationRequested();
            var primitives = document.Meshes[mesh].Primitives;
            for (var primitive = 0; primitive < primitives.Count; primitive++)
            {
                token.ThrowIfCancellationRequested();
                var original = primitives[primitive].MaterialIndex;
                if ((uint)original < (uint)document.Materials.Count) continue;
                if (extras.ContainsKey(key))
                    throw new InvalidDataException("Source metadata already declares AWE material fallback.");
                entries ??= [];
                entries.Add(new JsonObject
                {
                    ["preparedMesh"] = mesh,
                    ["preparedPrimitive"] = primitive,
                    ["sourceMaterial"] = original,
                    ["exportMaterial"] = document.Materials.Count
                });
            }
        }
        if (entries is null) return;
        token.ThrowIfCancellationRequested();
        extras.Add(key, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "legacy-white-unlit-double-sided",
            ["sourceMaterialCount"] = document.Materials.Count,
            ["references"] = entries
        });
    }
}
