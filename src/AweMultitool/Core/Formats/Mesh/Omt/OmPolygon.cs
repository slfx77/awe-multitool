using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>
///     A convex polygon. Since OMT 2.0 a polygon may have any number of corners, so consumers must
///     triangulate rather than assume triangles or quads.
/// </summary>
public sealed class OmPolygon
{
    public required OmPolygonVertex[] Vertices { get; init; }

    public Vector3 Normal { get; init; }

    public bool TwoSided { get; init; }

    /// <summary>Chunk id of the <c>3DMa</c> material, or -1 when the polygon is untextured.</summary>
    public int MaterialChunkId { get; init; } = -1;

    /// <summary>Exact source flags, sorting values and material link when strict source parsing was requested.</summary>
    public OmPolygonSourceMetadata? Source { get; init; }
}
