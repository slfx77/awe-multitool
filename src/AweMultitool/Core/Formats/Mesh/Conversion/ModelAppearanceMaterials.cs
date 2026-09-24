// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Shares ordinary material and sampler mapping after application-owned texture and wrap decisions.</summary>
internal static class ModelAppearanceMaterials
{
    /// <summary>Maps one prepared surface and appends its sampler when the resolved image exists.</summary>
    /// <param name="material">The final game surface, including geometry-derived wrap and alpha interpretation.</param>
    /// <param name="textures">Images in their original prepared index domain.</param>
    /// <param name="samplers">Destination for independent per-material sampling policies.</param>
    /// <returns>An immutable Shared surface retaining factors, cutoffs, sidedness and unlit behavior.</returns>
    /// <exception cref="InvalidDataException">The source declares an unknown alpha mode.</exception>
    internal static SceneMaterial Create(RenderMaterial material, IReadOnlyList<ModelTexture> textures,
        IList<SceneSampler> samplers)
    {
        SceneTextureBinding? binding = null;
        if (material.TextureIndex is { } image && (uint)image < (uint)textures.Count)
        {
            var wrap = material.RepeatTexture ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
            binding = new SceneTextureBinding(image, samplers.Count);
            samplers.Add(new SceneSampler(wrap, wrap, textures[image].MipLevels.Count > 0
                ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
        }
        return new SceneMaterial(material.Name, material.BaseColor, binding, Alpha(material.AlphaMode),
            material.AlphaCutoff, material.DoubleSided, material.Unlit);
    }

    /// <summary>Maps admitted blend semantics without changing the caller's native/export capability policy.</summary>
    /// <param name="mode">The source surface's interpreted alpha mode.</param>
    /// <returns>The corresponding Shared mode, including explicit additive presentation.</returns>
    /// <exception cref="InvalidDataException">The alpha mode is unknown.</exception>
    private static SceneAlphaMode Alpha(ModelAlphaMode mode) => mode switch
    {
        ModelAlphaMode.Opaque => SceneAlphaMode.Opaque,
        ModelAlphaMode.Mask => SceneAlphaMode.Mask,
        ModelAlphaMode.Blend => SceneAlphaMode.Blend,
        ModelAlphaMode.Add => SceneAlphaMode.Additive,
        _ => throw new InvalidDataException("Unsupported portable alpha mode.")
    };
}
