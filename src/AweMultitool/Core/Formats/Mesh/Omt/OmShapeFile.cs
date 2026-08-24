using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>One corner of a polygon: which vertex and normal it uses, and its texture coordinate.</summary>
public readonly record struct OmPolygonVertex(int VertexIndex, int NormalIndex, float U, float V);

/// <summary>
/// A convex polygon. Since OMT 2.0 a polygon may have any number of corners, so consumers must
/// triangulate rather than assume triangles or quads.
/// </summary>
public sealed class OmPolygon
{
    public required OmPolygonVertex[] Vertices { get; init; }

    public Vector3 Normal { get; init; }

    public bool TwoSided { get; init; }

    /// <summary>Chunk id of the <c>3DMa</c> material, or -1 when the polygon is untextured.</summary>
    public int MaterialChunkId { get; init; } = -1;
}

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

    /// <summary>Triangles produced by fan-triangulating every polygon.</summary>
    public int TriangleCount => Polygons.Sum(polygon => Math.Max(polygon.Vertices.Length - 2, 0));
}

/// <summary>
/// Reader for Open Media Toolkit <c>3DSh</c> shape chunks (payload magic <c>3DSP</c>).
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/omt-shape.md</c>.</para>
/// <para>
/// Big-endian throughout, and <c>bool</c> is stored as a 16-bit value. The polygon record has two
/// layouts selected by the <em>shape</em> version: this game ships version 2, which uses the legacy
/// branch where a corner is <c>(vertexIndex, u, v, normalIndex)</c> rather than the later
/// <c>(vertexIndex, normalIndex, colorIndex, u, v)</c>.
/// </para>
/// </remarks>
public static class OmShapeFile
{
    private const int MaxSupportedVersion = 5;

    public static bool IsShape(ReadOnlySpan<byte> payload) => BigEndian.TagEquals(payload, 0, "3DSP");

    public static OmShape Parse(ReadOnlySpan<byte> payload, string name = "shape")
    {
        if (!IsShape(payload))
        {
            throw new InvalidDataException(
                $"'{name}': expected a '3DSP' shape, found '{BigEndian.Tag(payload, 0)}'.");
        }

        var p = 4;
        var version = (int)BigEndian.U32(payload, p);
        p += 4;

        if (version > MaxSupportedVersion)
        {
            throw new InvalidDataException(
                $"'{name}': shape version {version} exceeds the maximum known version {MaxSupportedVersion}.");
        }

        var visualSphere = new Vector4(
            BigEndian.F32(payload, p), BigEndian.F32(payload, p + 4),
            BigEndian.F32(payload, p + 8), BigEndian.F32(payload, p + 12));
        p += 16;
        p += 16; // global bounding sphere

        if (version is > 0 and < 3)
        {
            p += 4; // custom far-Z clip
            p += 2; // do-custom-far-Z-clip, stored as a 16-bit bool
        }

        var vertices = ReadVectors(payload, ref p, name, "vertex");

        var polygonCount = (int)BigEndian.U32(payload, p);
        p += 4;
        var polygons = new OmPolygon[polygonCount];
        for (var i = 0; i < polygonCount; i++)
        {
            polygons[i] = ReadPolygon(payload, ref p, version, name, i);
        }

        // Bounding spheres: four floats each, unused when converting.
        var boundingSphereCount = (int)BigEndian.U32(payload, p);
        p += 4;
        Advance(ref p, checked(boundingSphereCount * 16), payload.Length, name, "bounding spheres");

        var normals = ReadVectors(payload, ref p, name, "normal");

        // Versions above 2 add vertex colours, flags and extra texture passes. This game ships
        // version 2, so those blocks are absent; refuse rather than mis-parse if one ever appears.
        if (version > 2)
        {
            throw new NotSupportedException(
                $"'{name}': shape version {version} carries vertex colour and extra-pass blocks that are not implemented.");
        }

        return new OmShape
        {
            Name = name,
            Version = version,
            VisualSphere = visualSphere,
            Vertices = vertices,
            Normals = normals,
            Polygons = polygons,
            BytesConsumed = p,
        };
    }

    private static Vector3[] ReadVectors(ReadOnlySpan<byte> payload, ref int p, string name, string what)
    {
        var count = (int)BigEndian.U32(payload, p);
        p += 4;

        if (count < 0 || !BigEndian.IsRangeWithin(p, (long)count * 12, payload.Length))
        {
            throw new InvalidDataException($"'{name}': {count} {what} entries do not fit in the chunk.");
        }

        var values = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = new Vector3(
                BigEndian.F32(payload, p), BigEndian.F32(payload, p + 4), BigEndian.F32(payload, p + 8));
            p += 12;
        }

        return values;
    }

    private static OmPolygon ReadPolygon(
        ReadOnlySpan<byte> payload, ref int p, int version, string name, int index)
    {
        Require(p, 12, payload.Length, name, $"polygon {index} header");

        var twoSided = BigEndian.I16(payload, p) != 0;
        p += 2;
        p += 2; // selected
        p += 2; // priority key
        p += 4; // user id

        if (version > 0)
        {
            p += 8; // correctSorting + backCorrectSorting
        }

        p += 2; // sort reference point

        int cornerCount = BigEndian.U16(payload, p);
        p += 2;

        // Legacy corner: vertexIndex, u, v, and (version > 1) normalIndex.
        var cornerSize = version > 1 ? 16 : 12;
        Require(p, checked(cornerCount * cornerSize), payload.Length, name, $"polygon {index} corners");

        var corners = new OmPolygonVertex[cornerCount];
        for (var i = 0; i < cornerCount; i++)
        {
            var vertexIndex = (int)BigEndian.U32(payload, p);
            var u = BigEndian.F32(payload, p + 4);
            var v = BigEndian.F32(payload, p + 8);
            p += 12;

            // Before version 2 the normal was implicitly the vertex's own index.
            var normalIndex = vertexIndex;
            if (version > 1)
            {
                normalIndex = (int)BigEndian.U32(payload, p);
                p += 4;
            }

            corners[i] = new OmPolygonVertex(vertexIndex, normalIndex, u, v);
        }

        Require(p, 14, payload.Length, name, $"polygon {index} tail");
        var normal = new Vector3(
            BigEndian.F32(payload, p), BigEndian.F32(payload, p + 4), BigEndian.F32(payload, p + 8));
        p += 12;

        var materialChunkId = -1;
        var loadMaterial = BigEndian.I16(payload, p) != 0;
        p += 2;
        if (loadMaterial)
        {
            materialChunkId = ReadStreamLink(payload, ref p, name, index);
        }

        return new OmPolygon
        {
            Vertices = corners,
            Normal = normal,
            TwoSided = twoSided,
            MaterialChunkId = materialChunkId,
        };
    }

    /// <summary>
    /// Reads an <c>OMediaDBObjectStreamLink</c>: a 16-bit "filled" flag, then a chunk type and id.
    /// The id addresses a chunk in the containing database, not an array index.
    /// </summary>
    internal static int ReadStreamLink(ReadOnlySpan<byte> payload, ref int p, string name, int index)
    {
        Require(p, 2, payload.Length, name, $"stream link {index}");
        var filled = BigEndian.I16(payload, p) != 0;
        p += 2;

        if (!filled)
        {
            return -1;
        }

        Require(p, 8, payload.Length, name, $"stream link {index} target");
        p += 4; // chunk type code, e.g. '3DMa' or 'Canv'
        var chunkId = BigEndian.I32(payload, p);
        p += 4;
        return chunkId;
    }

    private static void Require(int offset, int length, int available, string name, string what)
    {
        if (!BigEndian.IsRangeWithin(offset, length, available))
        {
            throw new InvalidDataException(
                $"'{name}': {what} needs {length} bytes at {offset} but the chunk is {available} bytes.");
        }
    }

    private static void Advance(ref int p, int length, int available, string name, string what)
    {
        Require(p, length, available, name, what);
        p += length;
    }
}
