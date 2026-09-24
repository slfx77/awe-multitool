// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Applies OMT's existing unlit presentation factors and texture alpha policy.</summary>
/// <remarks>This prepares the established appearance, not the separate exact source material schema.
/// Factors are retained without clamping, including nonfinite values awaiting consumer validation.</remarks>
internal static class OmtMaterialPreparation
{
    /// <summary>Creates the same single-sided, unlit surface used by existing OMT previews and exports.</summary>
    /// <param name="name">The original material occurrence label.</param>
    /// <param name="parsed">The borrowed interpreted material, including its unchanged alpha and diffuse factors.</param>
    /// <param name="binding">The resolved canvas binding, or null when the existing lookup found no canvas.</param>
    /// <param name="hasTransparency">Whether the resolved canvas contains transparent pixels; ignored without a binding.</param>
    /// <param name="hasSoftAlpha">Whether the resolved canvas contains partial coverage; ignored without a binding.</param>
    /// <returns>An ordinary Shared material with the existing alpha cutoff and no new source interpretation.</returns>
    /// <exception cref="ArgumentNullException">The label or parsed material is null.</exception>
    internal static SceneMaterial Create(string name, OmMaterial parsed, SceneTextureBinding? binding,
        bool hasTransparency, bool hasSoftAlpha)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(parsed);
        var textured = binding is not null;
        var baseColor = textured
            ? new Vector4(1f, 1f, 1f, parsed.Alpha)
            : new Vector4(parsed.Diffuse, parsed.Alpha);

        // Alpha that rounds to a full byte remains opaque. Keyed canvases use testing;
        // authored partial material coverage or a real canvas alpha ramp requires blending.
        var alphaMode = SceneAlphaMode.Opaque;
        if (parsed.Alpha < 1f - 1f / 255f || textured && hasSoftAlpha)
        {
            alphaMode = SceneAlphaMode.Blend;
        }
        else if (textured && hasTransparency)
        {
            alphaMode = SceneAlphaMode.Mask;
        }

        return new SceneMaterial(name, baseColor, binding, alphaMode, doubleSided: false, unlit: true);
    }
}
