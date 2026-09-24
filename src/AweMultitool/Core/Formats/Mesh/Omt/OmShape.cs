using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>A parsed <c>3DSh</c> chunk.</summary>
public sealed class OmShape
{
    public required string Name { get; init; }

    public int Version { get; init; }

    /// <summary>Centre and radius of the visual sphere, in level world coordinates.</summary>
    public Vector4 VisualSphere { get; init; }

    public required Vector3[] Vertices { get; init; }

    public required Vector3[] Normals { get; init; }

    public required OmPolygon[] Polygons { get; init; }

    /// <summary>Bytes consumed. Equal to the chunk size for a well-formed shape.</summary>
    public int BytesConsumed { get; init; }

    /// <summary>Complete revision-two source declarations when parsed through ParseSource; absent for legacy parsing.</summary>
    public OmShapeSourceMetadata? Source { get; init; }

    /// <summary>Triangles produced by fan-triangulating every polygon.</summary>
    public int TriangleCount => Polygons.Sum(polygon => Math.Max(polygon.Vertices.Length - 2, 0));
}
