namespace AweMultitool.Core.Formats.Granny;

/// <summary>The three independently timed transform curves for one named bone.</summary>
internal sealed record Gr2TransformTrack(
    string? Name,
    Gr2AnimationCurve PositionCurve,
    Gr2AnimationCurve OrientationCurve,
    Gr2AnimationCurve ScaleShearCurve);