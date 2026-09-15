namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>One complete normalized binding entry before any legacy four-slot interchange reduction.</summary>
/// <param name="JointIndex">Index into the owning skin's joint palette.</param>
/// <param name="Weight">Finite nonnegative weight in the complete vertex binding.</param>
public readonly record struct ModelVertexInfluence(int JointIndex, float Weight);
