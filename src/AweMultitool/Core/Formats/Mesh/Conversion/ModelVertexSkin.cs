using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
///     One vertex's skin binding: up to four joints and their weights.
/// </summary>
/// <remarks>
///     <see cref="Joints" /> holds indices into the owning skin's joint list — glTF <c>JOINTS_0</c>
///     semantics — not node indices. Weights are expected to sum to one; a reader that finds more than
///     four influences keeps the four largest and renormalises.
/// </remarks>
public readonly record struct ModelVertexSkin(Vector4 Joints, Vector4 Weights);