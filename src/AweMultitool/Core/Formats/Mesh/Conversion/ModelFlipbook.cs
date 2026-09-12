namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>One frame's membership in a cycling sprite animation.</summary>
/// <param name="Group">Which animated sprite instance the frame belongs to.</param>
/// <param name="Frame">This node's position in the cycle.</param>
/// <param name="Count">Frames in the full cycle.</param>
/// <param name="PeriodMs">Milliseconds for one full cycle.</param>
public sealed record ModelFlipbook(int Group, int Frame, int Count, float PeriodMs);