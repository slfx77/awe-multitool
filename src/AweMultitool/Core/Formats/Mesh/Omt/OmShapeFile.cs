using System.Numerics;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>
///     Reader for Open Media Toolkit <c>3DSh</c> shape chunks (payload magic <c>3DSP</c>).
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/omt-shape.md</c>.</para>
///     <para>
///         Big-endian throughout, and <c>bool</c> is stored as a 16-bit value. The polygon record has two
///         layouts selected by the <em>shape</em> version: this game ships version 2, which uses the legacy
///         branch where a corner is <c>(vertexIndex, u, v, normalIndex)</c> rather than the later
///         <c>(vertexIndex, normalIndex, colorIndex, u, v)</c>.
///     </para>
/// </remarks>
public static class OmShapeFile
{
    private const int MaxSupportedVersion = 5;

    /// <summary>Checks for the shape magic without consuming or copying its payload.</summary>
    /// <param name="payload">The candidate bytes, which may be shorter than the magic.</param>
    /// <returns>Whether the bytes begin with <c>3DSP</c>.</returns>
    public static bool IsShape(ReadOnlySpan<byte> payload)
    {
        return BigEndian.TagEquals(payload, 0, "3DSP");
    }

    /// <summary>Parses one shape while retaining only its decoded geometry.</summary>
    /// <param name="payload">The shape and any following bytes; <see cref="OmShape.BytesConsumed"/> identifies its extent.</param>
    /// <param name="name">The diagnostic and resulting shape name.</param>
    /// <returns>The authored geometry, polygon links and consumed byte count.</returns>
    /// <exception cref="InvalidDataException">A recognized field cannot fit or the shape version is unknown.</exception>
    /// <exception cref="NotSupportedException">The recognized version requires unsupported extra-pass blocks.</exception>
    public static OmShape Parse(ReadOnlySpan<byte> payload, string name = "shape") =>
        Parse(new BorrowedBinaryReader(payload), name);

    /// <summary>Parses a borrowed seekable stream through bounded reads and restores its incoming position.</summary>
    /// <param name="stream">The readable, seekable stream positioned at the shape; ownership stays with the caller.</param>
    /// <param name="name">The diagnostic and resulting shape name.</param>
    /// <param name="cancellationToken">Observed before reading and throughout geometry parsing.</param>
    /// <returns>The authored geometry without buffering trailing stream content.</returns>
    /// <exception cref="InvalidDataException">A recognized field cannot fit or the shape version is unknown.</exception>
    /// <exception cref="NotSupportedException">The recognized version requires unsupported extra-pass blocks.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before parsing completed.</exception>
    public static OmShape Parse(Stream stream, string name = "shape", CancellationToken cancellationToken = default)
    {
        var payload = new BorrowedBinaryReader(stream, cancellationToken);
        var position = stream.Position;
        try
        {
            return Parse(payload, name);
        }
        finally
        {
            stream.Position = position;
        }
    }

    /// <summary>Parses a bounded borrowed extent through the common span and stream implementation.</summary>
    /// <param name="payload">The candidate shape extent, with caller-managed ownership and position restoration.</param>
    /// <param name="name">The diagnostic and resulting shape name.</param>
    /// <returns>The decoded shape and exact extent consumed within the candidate.</returns>
    internal static OmShape Parse(BorrowedBinaryReader payload, string name)
    {
        payload.CheckCancellation();
        Span<byte> signature = stackalloc byte[4];
        var magic = signature[..(int)Math.Min(signature.Length, payload.Length)];
        payload.Read(0, magic);
        if (!IsShape(magic))
        {
            throw new InvalidDataException(
                $"'{name}': expected a '3DSP' shape, found '{BigEndian.Tag(magic, 0)}'.");
        }

        var p = 4;
        var version = ReadInt32(payload, p);
        p += 4;

        if (version > MaxSupportedVersion)
        {
            throw new InvalidDataException(
                $"'{name}': shape version {version} exceeds the maximum known version {MaxSupportedVersion}.");
        }

        Span<byte> sphere = stackalloc byte[16];
        payload.Read(p, sphere);
        var visualSphere = new Vector4(
            BigEndian.F32(sphere, 0), BigEndian.F32(sphere, 4),
            BigEndian.F32(sphere, 8), BigEndian.F32(sphere, 12));
        p += 16;
        p += 16; // global bounding sphere

        if (version is > 0 and < 3)
        {
            p += 4; // custom far-Z clip
            p += 2; // do-custom-far-Z-clip, stored as a 16-bit bool
        }

        var vertices = ReadVectors(payload, ref p, name, "vertex");

        var polygonCount = ReadInt32(payload, p);
        p += 4;
        var minimumPolygonSize = version > 0 ? 36 : 28;
        if (polygonCount < 0 || !BigEndian.IsRangeWithin(p, (long)polygonCount * minimumPolygonSize, payload.Length))
            throw new InvalidDataException($"'{name}': {polygonCount} polygons do not fit in the chunk.");
        var polygons = new OmPolygon[polygonCount];
        for (var i = 0; i < polygonCount; i++)
        {
            payload.CheckCancellation();
            polygons[i] = ReadPolygon(payload, ref p, version, name, i);
        }

        // Bounding spheres: four floats each, unused when converting.
        var boundingSphereCount = ReadInt32(payload, p);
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

        payload.CheckCancellation();
        return new OmShape
        {
            Name = name,
            Version = version,
            VisualSphere = visualSphere,
            Vertices = vertices,
            Normals = normals,
            Polygons = polygons,
            BytesConsumed = p
        };
    }

    /// <summary>Reads a counted vector array with a fixed buffer and validates its complete encoded extent first.</summary>
    /// <param name="payload">The borrowed candidate shape.</param>
    /// <param name="p">The count offset, advanced through all vectors.</param>
    /// <param name="name">The diagnostic shape name.</param>
    /// <param name="what">The vector kind used in malformed-input diagnostics.</param>
    /// <returns>The decoded vertex or normal array.</returns>
    private static Vector3[] ReadVectors(BorrowedBinaryReader payload, ref int p, string name, string what)
    {
        var count = ReadInt32(payload, p);
        p += 4;

        if (count < 0 || !BigEndian.IsRangeWithin(p, (long)count * 12, payload.Length))
        {
            throw new InvalidDataException($"'{name}': {count} {what} entries do not fit in the chunk.");
        }

        var values = new Vector3[count];
        Span<byte> vector = stackalloc byte[12];
        for (var i = 0; i < count; i++)
        {
            payload.Read(p, vector);
            values[i] = new Vector3(
                BigEndian.F32(vector, 0), BigEndian.F32(vector, 4), BigEndian.F32(vector, 8));
            p += 12;
        }

        return values;
    }

    /// <summary>Reads one legacy polygon, including its version-dependent corner indices and optional material link.</summary>
    /// <param name="payload">The borrowed candidate shape.</param>
    /// <param name="p">The polygon offset, advanced to the next field.</param>
    /// <param name="version">The shape revision controlling corner layout.</param>
    /// <param name="name">The diagnostic shape name.</param>
    /// <param name="index">The polygon index for malformed-input diagnostics.</param>
    /// <returns>The authored corners, face normal, sidedness and material identity.</returns>
    private static OmPolygon ReadPolygon(
        BorrowedBinaryReader payload, ref int p, int version, string name, int index)
    {
        Require(p, 12, payload.Length, name, $"polygon {index} header");

        var twoSided = ReadUInt16(payload, p) != 0;
        p += 2;
        p += 2; // selected
        p += 2; // priority key
        p += 4; // user id

        if (version > 0)
        {
            p += 8; // correctSorting + backCorrectSorting
        }

        p += 2; // sort reference point

        int cornerCount = ReadUInt16(payload, p);
        p += 2;

        // Legacy corner: vertexIndex, u, v, and (version > 1) normalIndex.
        var cornerSize = version > 1 ? 16 : 12;
        Require(p, checked(cornerCount * cornerSize), payload.Length, name, $"polygon {index} corners");

        var corners = new OmPolygonVertex[cornerCount];
        Span<byte> corner = stackalloc byte[16];
        for (var i = 0; i < cornerCount; i++)
        {
            payload.Read(p, corner[..cornerSize]);
            var vertexIndex = BigEndian.I32(corner, 0);
            var u = BigEndian.F32(corner, 4);
            var v = BigEndian.F32(corner, 8);
            p += cornerSize;

            // Before version 2 the normal was implicitly the vertex's own index.
            var normalIndex = vertexIndex;
            if (version > 1)
            {
                normalIndex = BigEndian.I32(corner, 12);
            }

            corners[i] = new OmPolygonVertex(vertexIndex, normalIndex, u, v);
        }

        Require(p, 14, payload.Length, name, $"polygon {index} tail");
        Span<byte> tail = stackalloc byte[14];
        payload.Read(p, tail);
        var normal = new Vector3(
            BigEndian.F32(tail, 0), BigEndian.F32(tail, 4), BigEndian.F32(tail, 8));
        p += 12;

        var materialChunkId = -1;
        var loadMaterial = BigEndian.I16(tail, 12) != 0;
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
            MaterialChunkId = materialChunkId
        };
    }

    /// <summary>
    ///     Reads an <c>OMediaDBObjectStreamLink</c>: a 16-bit "filled" flag, then a chunk type and id.
    ///     The id addresses a chunk in the containing database, not an array index.
    /// </summary>
    /// <param name="payload">The material or shape chunk containing the link.</param>
    /// <param name="p">The flag offset, advanced past the encoded link.</param>
    /// <param name="name">The diagnostic chunk name.</param>
    /// <param name="index">The link index for malformed-input diagnostics.</param>
    /// <returns>The target chunk ID, or -1 for an unfilled link.</returns>
    internal static int ReadStreamLink(ReadOnlySpan<byte> payload, ref int p, string name, int index)
        => ReadStreamLink(new BorrowedBinaryReader(payload), ref p, name, index);

    /// <summary>Reads a material link through the bounded common reader.</summary>
    /// <param name="payload">The borrowed shape or material extent.</param>
    /// <param name="p">The flag offset, advanced through any target identity.</param>
    /// <param name="name">The diagnostic chunk name.</param>
    /// <param name="index">The link index for malformed-input diagnostics.</param>
    /// <returns>The target chunk ID, or -1 for an unfilled link.</returns>
    internal static int ReadStreamLink(BorrowedBinaryReader payload, ref int p, string name, int index)
    {
        Require(p, 2, payload.Length, name, $"stream link {index}");
        var filled = ReadUInt16(payload, p) != 0;
        p += 2;

        if (!filled)
        {
            return -1;
        }

        Require(p, 8, payload.Length, name, $"stream link {index} target");
        p += 4; // chunk type code, e.g. '3DMa' or 'Canv'
        var chunkId = ReadInt32(payload, p);
        p += 4;
        return chunkId;
    }

    /// <summary>Reads a big-endian word, preserving its signed bit representation for legacy indices.</summary>
    /// <param name="payload">The borrowed extent.</param>
    /// <param name="offset">The payload-relative field offset.</param>
    /// <returns>The four-byte field interpreted as a signed integer.</returns>
    private static int ReadInt32(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        payload.Read(offset, bytes);
        return BigEndian.I32(bytes, 0);
    }

    /// <summary>Reads a big-endian unsigned short from a bounded field buffer.</summary>
    /// <param name="payload">The borrowed extent.</param>
    /// <param name="offset">The payload-relative field offset.</param>
    /// <returns>The two-byte field.</returns>
    private static ushort ReadUInt16(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[2];
        payload.Read(offset, bytes);
        return BigEndian.U16(bytes, 0);
    }

    /// <summary>Rejects a required field outside the captured chunk extent.</summary>
    /// <param name="offset">The first required byte.</param>
    /// <param name="length">The required byte count.</param>
    /// <param name="available">The captured chunk extent.</param>
    /// <param name="name">The diagnostic chunk name.</param>
    /// <param name="what">The field description.</param>
    private static void Require(int offset, int length, long available, string name, string what)
    {
        if (!BigEndian.IsRangeWithin(offset, length, available))
        {
            throw new InvalidDataException(
                $"'{name}': {what} needs {length} bytes at {offset} but the chunk is {available} bytes.");
        }
    }

    /// <summary>Skips a validated unused field without reading its payload.</summary>
    /// <param name="p">The input offset advanced by the field length.</param>
    /// <param name="length">The number of bytes to skip.</param>
    /// <param name="available">The captured chunk extent.</param>
    /// <param name="name">The diagnostic chunk name.</param>
    /// <param name="what">The field description.</param>
    private static void Advance(ref int p, int length, long available, string name, string what)
    {
        Require(p, length, available, name, what);
        p += length;
    }
}
