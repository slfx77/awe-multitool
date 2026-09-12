using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     The entity classes whose constructors make their own art blend additively, and the strength
///     they use.
/// </summary>
/// <remarks>
///     <para>
///         <c>C3DObject::SetAlpha</c> (<c>0x40e4a0</c>) walks every polygon of the entity's shape and
///         rewrites its material: diffuse becomes <c>(1, 1, 1, alpha)</c>, the source blend becomes
///         SRCALPHA and the destination blend becomes ONE. That is additive, so a black texel contributes
///         nothing — which is how these effects are drawn on black and still read as translucent glows.
///         The tractor beam's texture is a quarter pure black, the shrink ray's five sixths.
///     </para>
///     <para>
///         Only classes that call it unconditionally while constructing belong here. <c>C3DTesla</c> and
///         <c>C3DJimmy</c> call the same routine from scripted fades, and Jimmy's resets to zero, so
///         neither is additive at spawn.
///     </para>
/// </remarks>
public static class AdditiveEffects
{
    private static readonly Dictionary<string, float> Strengths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C3DTractorBeam"] = 0.5f, // 0x446526
        ["C3DHydrant"] = 0.3f, // 0x421084
        ["C3DLightCone"] = 0.5f // 0x42d709
    };

    /// <summary>
    ///     The opacity the class blends its art at, or <see langword="null" /> when it is not one of
    ///     these effects.
    /// </summary>
    public static float? StrengthFor(string? className)
    {
        return className is not null && Strengths.TryGetValue(className, out var alpha) ? alpha : null;
    }

    /// <summary>Switches the given materials to additive at the class's strength.</summary>
    public static void Apply(IEnumerable<RenderMaterial> materials, float alpha)
    {
        ArgumentNullException.ThrowIfNull(materials);

        foreach (var material in materials)
        {
            material.AlphaMode = ModelAlphaMode.Add;

            // SetAlpha replaces whatever diffuse the material carried, so the texture arrives
            // unmodulated at the chosen strength.
            material.BaseColor = new Vector4(1f, 1f, 1f, alpha);
        }
    }
}