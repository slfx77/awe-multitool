using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Mesh;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Builds an independently authored scale/shear curve and an actual child-weighted triangle for native capture.</summary>
internal static class Gr2QuadraticMatrixFixture
{
    /// <summary>Creates one skinned model whose matrix track is bound by the production Granny 2 builder.</summary>
    /// <param name="sourceKind">Optional explicit routing to exercise the retained compatibility writer with the same controls.</param>
    /// <returns>A model with repeated and negative source knots, complete shear controls and a three-second curve interval.</returns>
    internal static LegacyModelDocument Create(ModelSourceKind sourceKind = ModelSourceKind.Granny2)
    {
        var document = NativeLegacyGlbFixture.MatrixAnimation(sourceKind);
        document.SkeletalAnimations.Clear();
        var clip = new ModelSkeletalAnimation { Name = "quadratic shear", Duration = 3 };
        clip.MatrixTracks.Add(Bind(Curve([-.5f, .5f, .5f, 2]), 3, 1));
        document.SkeletalAnimations.Add(clip);
        return document;
    }

    /// <summary>Parses exact independent raw-float controls, including changing diagonal scale and multiple shear axes.</summary>
    /// <param name="knots">The authored nondecreasing times; no playback clipping or deduplication occurs.</param>
    /// <returns>The existing format reader's curve, usable as an independent evaluator oracle.</returns>
    internal static Gr2AnimationCurve Curve(float[] knots)
    {
        var controls = new float[knots.Length * 9];
        for (var key = 0; key < knots.Length; key++)
        {
            var offset = key * 9;
            controls[offset] = 1 + key * .25f;
            controls[offset + 1] = key * .125f;
            controls[offset + 2] = -key * .03125f;
            controls[offset + 3] = key * .0625f;
            controls[offset + 4] = 1 - key * .125f;
            controls[offset + 5] = key * .03125f;
            controls[offset + 6] = -key * .0625f;
            controls[offset + 7] = key * .015625f;
            controls[offset + 8] = 1 + key * .125f;
        }
        return Gr2AnimationCurveFixture.ReadCurve(2, knots, controls, 9,
            "clip[0]/group[0]/track[0]/ScaleShearCurve", "quadratic.gr2");
    }

    /// <summary>Uses the production binding path rather than constructing a normalized track in the fixture.</summary>
    /// <param name="curve">The parsed degree-two scale/shear curve.</param>
    /// <param name="duration">The original Granny clip duration, including zero for final-knot fallback.</param>
    /// <param name="node">The exact scale/shear child node.</param>
    /// <returns>The application model track with its original controls and endpoint interval.</returns>
    internal static ModelMatrixTrack Bind(Gr2AnimationCurve curve, float duration, int node) =>
        Gr2ModelBuilder.BuildMatrixTrack(new Gr2AnimationClip("quadratic.gr2: clip[0]", "quadratic shear", duration,
            1f / 30, []), curve, node);
}
