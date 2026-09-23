namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
///     Playback timing for a document's morph targets.
/// </summary>
/// <remarks>
///     <paramref name="FrameTimes" /> holds one entry per pose in seconds, starting with the rest pose:
///     entry 0 is the base mesh and entry <c>i + 1</c> is morph target <c>i</c>. Playing the animation
///     means holding each pose's weight at 1 while every other is 0, interpolating in between.
/// </remarks>
public sealed record ModelMorphAnimation(string Name, IReadOnlyList<float> FrameTimes);