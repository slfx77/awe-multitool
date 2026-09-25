// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Shares ordinary material and sampler mapping after application-owned texture and wrap decisions.</summary>
internal static class ModelAppearanceMaterials
{
    /// <summary>Maps one prepared surface and appends its sampler when the resolved image exists.</summary>
    /// <param name="material">The final game surface, including geometry-derived wrap and alpha interpretation.</param>
    /// <param name="textures">Images in their original prepared index domain.</param>
    /// <param name="samplers">Destination for independent per-material sampling policies.</param>
    /// <param name="legacyRigidExport">Whether unknown alpha modes use the retained opaque fallback and
    /// non-mask cutoffs use the ignored-field default, with original values disclosed in metadata.</param>
    /// <returns>An immutable Shared surface retaining factors, cutoffs, sidedness and unlit behavior.</returns>
    /// <exception cref="InvalidDataException">The source declares an unknown alpha mode.</exception>
    internal static SceneMaterial Create(RenderMaterial material, IReadOnlyList<ModelTexture> textures,
        IList<SceneSampler> samplers, bool legacyRigidExport = false)
    {
        SceneTextureBinding? binding = null;
        if (material.TextureIndex is { } image && (uint)image < (uint)textures.Count)
        {
            var wrap = material.RepeatTexture ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
            binding = new SceneTextureBinding(image, samplers.Count);
            samplers.Add(new SceneSampler(wrap, wrap, textures[image].MipLevels.Count > 0
                ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
        }
        return new SceneMaterial(material.Name, material.BaseColor, binding, Alpha(material.AlphaMode, legacyRigidExport),
            legacyRigidExport && material.AlphaMode != ModelAlphaMode.Mask ? 0.5f : material.AlphaCutoff,
            material.DoubleSided, material.Unlit, legacyRigidExport ? LegacyMaterialExtras(material) : null);
    }

    /// <summary>Maps admitted blend semantics without changing the caller's native/export capability policy.</summary>
    /// <param name="mode">The source surface's interpreted alpha mode.</param>
    /// <param name="legacyRigidExport">Whether an unknown mode uses the retained opaque fallback.</param>
    /// <returns>The corresponding Shared mode, including explicit additive presentation.</returns>
    /// <exception cref="InvalidDataException">The alpha mode is unknown.</exception>
    private static SceneAlphaMode Alpha(ModelAlphaMode mode, bool legacyRigidExport) => mode switch
    {
        ModelAlphaMode.Opaque => SceneAlphaMode.Opaque,
        ModelAlphaMode.Mask => SceneAlphaMode.Mask,
        ModelAlphaMode.Blend => SceneAlphaMode.Blend,
        ModelAlphaMode.Add => SceneAlphaMode.Additive,
        _ when legacyRigidExport => SceneAlphaMode.Opaque,
        _ => throw new InvalidDataException("Unsupported portable alpha mode.")
    };

    /// <summary>Retains source values for the fields ignored by the rigid writer's compatibility policy.</summary>
    /// <param name="material">The unmodified prepared surface.</param>
    /// <returns>Object-shaped fallback provenance, or null when all emitted fields retain their values.</returns>
    private static string? LegacyMaterialExtras(RenderMaterial material)
    {
        var projection = new JsonObject { ["version"] = 1 };
        if (material.AlphaMode is not (ModelAlphaMode.Opaque or ModelAlphaMode.Mask or ModelAlphaMode.Blend or ModelAlphaMode.Add))
            projection["alphaMode"] = new JsonObject { ["sourceMode"] = (int)material.AlphaMode, ["fallback"] = "opaque" };
        if (material.AlphaMode != ModelAlphaMode.Mask &&
            BitConverter.SingleToUInt32Bits(material.AlphaCutoff) != BitConverter.SingleToUInt32Bits(0.5f))
            projection["alphaCutoff"] = new JsonObject
            {
                ["policy"] = "ignored-for-non-mask",
                ["float32Bits"] = BitConverter.SingleToUInt32Bits(material.AlphaCutoff).ToString("X8", CultureInfo.InvariantCulture)
            };
        return projection.Count == 1 ? null : new JsonObject { ["aweRigidMaterialProjection"] = projection }.ToJsonString();
    }
}
