// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains exact OMT evidence while projecting only the proven Granny companion lighting switch.</summary>
internal static class GrnCompanionMaterialProjection
{
    /// <summary>Changes only known lighting admission while preserving the existing compatibility appearance.</summary>
    /// <param name="prepared">The existing surface or unresolved inspection material.</param>
    /// <param name="binding">The exact original companion material occurrence.</param>
    /// <param name="diagnostics">Destination for missing declarations and explicit projection limitations.</param>
    /// <returns>The original surface for unknown lighting, otherwise its lighting-only projection.</returns>
    internal static SceneMaterial Project(SceneMaterial prepared, GrnOmtMaterialBinding binding,
        List<SceneDiagnostic> diagnostics)
    {
        var material = binding.Material;
        var source = material.Source;
        bool? unlit = material.Version == 1 && source is not null ? material.MaterialType switch
        {
            0 => true,
            1 => false,
            2 when source.ShadedFlag == 0 => true,
            2 when source.ShadedFlag == 1 => false,
            _ => null
        } : null;
        if (source is not null &&
            (source.GouraudFlag is > 1 || source.NoFogFlag > 1 || source.ContainFlag is > 1))
        {
            diagnostics.Add(Diagnostic("flags-unknown",
                "A companion Gouraud, fog or texture-selector flag is noncanonical. Exact fields remain native state; no unsupported interpolation, fog or canvas behavior is inferred."));
        }
        diagnostics.Add(Diagnostic("compatibility-appearance",
            "Only the companion lighting switch is projected. Existing Granny base color, pixels, alpha, UV sampling and culling remain compatibility behavior; companion canvas, color, opacity and render-state parity are not established."));
        if (unlit is null)
        {
            diagnostics.Add(Diagnostic("lighting-unknown",
                "The companion revision, layout or Shaded flag has no proven lighting declaration. Existing compatibility lighting remains; this is not an authored unlit assertion."));
            return prepared;
        }
        diagnostics.Add(Diagnostic("lighting-projection",
            "The authored lighting switch is retained separately from Gouraud interpolation. Lit presentation uses limited Lambert lighting; scene lights, source color response, interpolation and a shading-error bound are not established."));
        var original = prepared.Source;
        var inspection = original is null ? null : new SceneMaterialSource(original.BaseColor, unlit.Value,
            original.LightingModel, original.Layers, requiredPreparation: original.RequiredPreparation);
        return new SceneMaterial(prepared.Name, prepared.BaseColor, prepared.Texture, prepared.AlphaMode,
            prepared.AlphaCutoff, prepared.DoubleSided, unlit.Value, prepared.ExtrasJson)
        {
            LightingModel = prepared.LightingModel,
            Source = inspection,
            RenderState = prepared.RenderState
        };
    }

    /// <summary>Copies the complete original chunk and records exact binding fields on its target material.</summary>
    /// <param name="binding">The immutable resolver result with original occurrence and raw bytes.</param>
    /// <param name="registrationName">The exact Granny registration identity used for lookup.</param>
    /// <param name="target">The destination material ordinal.</param>
    /// <returns>An owning native row independent of the resolver and source buffers.</returns>
    /// <exception cref="NotSupportedException">Names cannot fit the bounded native-state metadata row.</exception>
    internal static SceneNativeState Capture(GrnOmtMaterialBinding binding, string registrationName, int target)
    {
        if (registrationName.Length > SceneNativeState.MaximumPayloadCharacters / 16 ||
            binding.Material.Name.Length > SceneNativeState.MaximumPayloadCharacters / 16)
        {
            throw new NotSupportedException("Granny companion names exceed the bounded native-state text row.");
        }
        var source = binding.Material.Source;
        var data = new JsonObject
        {
            ["registrationName"] = registrationName,
            ["materialName"] = binding.Material.Name,
            ["chunkId"] = binding.ChunkId,
            ["directoryOrdinal"] = binding.DirectoryOrdinal,
            ["containerSha256"] = binding.ContainerSha256,
            ["payloadSha256"] = binding.PayloadSha256,
            ["revision"] = binding.Material.Version,
            ["materialType"] = binding.Material.MaterialType,
            ["inverseAlphaBits"] = source?.InverseAlphaBits,
            ["noFogFlag"] = source?.NoFogFlag,
            ["gouraudFlag"] = source?.GouraudFlag,
            ["shadedFlag"] = source?.ShadedFlag,
            ["containFlag"] = source?.ContainFlag,
            ["diffuseRgb16"] = Color(source?.Diffuse),
            ["emissionRgb16"] = Color(source?.Emission),
            ["specularRgb16"] = Color(source?.Specular),
            ["ambientRgb16"] = Color(source?.Ambient),
            ["textureLink"] = source?.TextureLink is { } link ? new JsonObject
            {
                ["filledFlag"] = link.FilledFlag,
                ["chunkTypeCode"] = link.ChunkTypeCode,
                ["chunkId"] = link.ChunkId
            } : null,
            ["originalBytes"] = binding.OriginalBytes.Length,
            ["projection"] = "lighting-switch-only-existing-granny-compatibility-appearance"
        };
        return new SceneNativeState(new SceneElementRef(SceneElementKind.Material, target),
            "awt.grn.omt-material-binding", 1, data.ToJsonString(), binding.Location, binding.OriginalBytes);
    }

    /// <summary>Builds a localized-document-compatible limitation with an invariant scoped machine code.</summary>
    /// <param name="suffix">The stable diagnostic code suffix.</param><param name="message">Current coverage wording.</param>
    /// <returns>The immutable diagnostic.</returns>
    internal static SceneDiagnostic Diagnostic(string suffix, string message) =>
        new("awt.grn.companion-material." + suffix, DocumentText.Raw(message));

    /// <summary>Retains exact optional source color words without assuming a transfer function.</summary>
    /// <param name="color">The original channels, absent when the source layout has none.</param>
    /// <returns>The exact RGB16 JSON tuple or null for absence.</returns>
    private static JsonArray? Color(OmMaterialRgb16? color) => color is { } value ?
        new JsonArray(value.Red, value.Green, value.Blue) : null;
}
