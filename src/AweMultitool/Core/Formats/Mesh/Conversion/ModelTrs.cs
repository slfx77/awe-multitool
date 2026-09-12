using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>A node's local transform kept as its separate translation, rotation and scale.</summary>
public readonly record struct ModelTrs(Vector3 Translation, Quaternion Rotation, Vector3 Scale);