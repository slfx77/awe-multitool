// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Captures optional application appearance choices independently of borrowed ASE geometry.</summary>
/// <remarks>Values are immutable. Game class interpretation remains with the caller; omitted choices preserve ordinary Models appearance.</remarks>
internal sealed record AseAppearanceOptions
{
    /// <summary>The ordinary appearance with no level-specific material changes.</summary>
    internal static AseAppearanceOptions None { get; } = new();

    /// <summary>Captures a scene-wide fallback texture and an optional explicit additive opacity.</summary>
    /// <param name="fallbackTextureName">A game-library texture reference used only if the complete scene resolved no image.</param>
    /// <param name="additiveOpacity">An explicit finite unit-range opacity; null preserves each ordinary material's blend and tint.</param>
    /// <exception cref="ArgumentOutOfRangeException">The supplied opacity is nonfinite or outside zero through one.</exception>
    internal AseAppearanceOptions(string? fallbackTextureName = null, float? additiveOpacity = null)
    {
        if (additiveOpacity is { } value && (!float.IsFinite(value) || value < 0 || value > 1))
            throw new ArgumentOutOfRangeException(nameof(additiveOpacity));
        FallbackTextureName = string.IsNullOrEmpty(fallbackTextureName) ? null : fallbackTextureName;
        AdditiveOpacity = additiveOpacity;
    }

    /// <summary>The unchanged fallback reference, with an empty reference treated as omission.</summary>
    internal string? FallbackTextureName { get; }
    /// <summary>The explicit additive strength, independently captured from the ordinary material opacity.</summary>
    internal float? AdditiveOpacity { get; }
}
