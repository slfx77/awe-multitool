using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
///     One vertex's legacy four-slot skin binding and optional complete normalized binding.
/// </summary>
/// <remarks>
///     <see cref="Joints" /> holds indices into the owning skin's joint list — glTF <c>JOINTS_0</c>
///     semantics — not node indices. Weights are expected to sum to one; a reader that finds more than
///     four influences retains its legacy four largest entries here and records the complete binding
///     in <see cref="AllInfluences" /> for renderers that support it.
/// </remarks>
public readonly record struct ModelVertexSkin(Vector4 Joints, Vector4 Weights)
{
    /// <summary>Complete normalized influences, or null when the four legacy slots already contain every entry.</summary>
    /// <remarks>The adapter snapshots this list before native rendering and file export. Retained browser output uses the
    /// explicit compatibility projection in <see cref="Joints"/> and <see cref="Weights"/> without modifying this list.</remarks>
    public IReadOnlyList<ModelVertexInfluence>? AllInfluences { get; init; }
}
