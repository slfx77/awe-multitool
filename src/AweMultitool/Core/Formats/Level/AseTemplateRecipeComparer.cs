// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Preserves the game resolver's case-insensitive reference identity across complete ASE appearance recipes.</summary>
internal sealed class AseTemplateRecipeComparer : IEqualityComparer<(string FileName, AseAppearanceOptions Appearance)>
{
    /// <summary>The stateless comparer shared by each level's private template cache.</summary>
    internal static AseTemplateRecipeComparer Instance { get; } = new();

    /// <summary>Compares mesh and fallback references without case while retaining the exact additive choice.</summary>
    public bool Equals((string FileName, AseAppearanceOptions Appearance) left,
        (string FileName, AseAppearanceOptions Appearance) right) =>
        StringComparer.OrdinalIgnoreCase.Equals(left.FileName, right.FileName) &&
        StringComparer.OrdinalIgnoreCase.Equals(left.Appearance.FallbackTextureName, right.Appearance.FallbackTextureName) &&
        Nullable.Equals(left.Appearance.AdditiveOpacity, right.Appearance.AdditiveOpacity);

    /// <summary>Hashes references with the same case policy and includes the optional additive opacity.</summary>
    public int GetHashCode((string FileName, AseAppearanceOptions Appearance) value) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(value.FileName),
            value.Appearance.FallbackTextureName is { } name ? StringComparer.OrdinalIgnoreCase.GetHashCode(name) : 0,
            value.Appearance.AdditiveOpacity);
}
