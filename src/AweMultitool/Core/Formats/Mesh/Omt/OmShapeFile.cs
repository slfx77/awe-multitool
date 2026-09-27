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
    /// <summary>The largest exact encoded shape extent admitted by strict source parsing.</summary>
    public const int MaximumSourceBytes = 256 * 1024 * 1024;
    /// <summary>The maximum entries in any strict point, normal, polygon or sphere domain.</summary>
    public const int MaximumSourceElements = 4 * 1024 * 1024;
    /// <summary>The maximum aggregate strict polygon corners before allocating further source geometry.</summary>
    public const int MaximumSourceCorners = 16 * 1024 * 1024;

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

    /// <summary>Reads an exact revision-two source chunk without discarding shape or polygon declarations.</summary>
    /// <param name="payload">Exactly one complete shape chunk; trailing bytes are rejected.</param>
    /// <param name="name">The source label used in the result and malformed-input diagnostics.</param>
    /// <param name="cancellationToken">Cancels before parsing and between bounded array entries.</param>
    /// <returns>Original coordinate, polygon and normal values with complete additive source metadata.</returns>
    /// <exception cref="InvalidDataException">Geometry, indices or encoded extent are malformed.</exception>
    /// <exception cref="NotSupportedException">The revision or bounded source domain is unsupported.</exception>
    public static OmShape ParseSource(ReadOnlySpan<byte> payload, string name = "shape",
        CancellationToken cancellationToken = default) => ParseSourceCore(new BorrowedBinaryReader(payload, cancellationToken), name, cancellationToken);

    /// <summary>Reads an exact borrowed revision-two shape extent and restores its original stream position.</summary>
    /// <param name="stream">A caller-owned seekable stream bounded to one complete shape chunk.</param>
    /// <param name="name">The original source label.</param>
    /// <param name="cancellationToken">Cancels reads and source validation without disposing the stream.</param>
    /// <returns>Authored geometry and previously ignored declarations, without normal substitution.</returns>
    /// <exception cref="InvalidDataException">Geometry, indices or encoded extent are malformed.</exception>
    /// <exception cref="NotSupportedException">The revision or bounded source domain is unsupported.</exception>
    public static OmShape ParseSource(Stream stream, string name = "shape", CancellationToken cancellationToken = default)
    {
        var payload = new BorrowedBinaryReader(stream, cancellationToken);
        var position = stream.Position;
        var failed = false;
        try { return ParseSourceCore(payload, name, cancellationToken); }
        catch { failed = true; throw; }
        finally
        {
            if (!failed) stream.Position = position;
            else
            {
                try { stream.Position = position; }
                catch { /* Preserve the parsing or cancellation failure if the borrowed source also fails to seek. */ }
            }
        }
    }

    /// <summary>Turns strict extent arithmetic and truncated reads into explicit malformed-input failures.</summary>
    internal static OmShape ParseSourceCore(BorrowedBinaryReader payload, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (payload.Length < 8)
            throw new InvalidDataException($"'{name}': the shape signature and revision are truncated.");
        if (payload.Length > MaximumSourceBytes)
            throw new NotSupportedException($"'{name}': the exact shape extent exceeds 256 MiB.");
        try { return ParseCore(payload, name, true, cancellationToken); }
        catch (OverflowException exception)
        { throw new InvalidDataException($"'{name}': a shape count or offset overflows its encoded domain.", exception); }
        catch (ArgumentOutOfRangeException exception)
        { throw new InvalidDataException($"'{name}': a required shape field is truncated or outside its extent.", exception); }
        catch (EndOfStreamException exception)
        { throw new InvalidDataException($"'{name}': the borrowed shape stream ended inside a required field.", exception); }
    }

    /// <summary>Parses a bounded borrowed extent through the common span and stream implementation.</summary>
    /// <param name="payload">The candidate shape extent, with caller-managed ownership and position restoration.</param>
    /// <param name="name">The diagnostic and resulting shape name.</param>
    /// <returns>The decoded shape and exact extent consumed within the candidate.</returns>
    internal static OmShape Parse(BorrowedBinaryReader payload, string name) => ParseCore(payload, name, false, payload.CancellationToken);

    /// <summary>Shares field decoding while limiting complete source retention and validation to the opt-in reader.</summary>
    private static OmShape ParseCore(BorrowedBinaryReader payload, string name, bool retainSource,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

        if (retainSource && version != 2)
        {
            if (version < 0) throw new InvalidDataException($"'{name}': negative shape revision {version} is invalid.");
            throw new NotSupportedException($"'{name}': strict source reading supports shape revision 2, not {version}.");
        }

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
        var globalSphere = Vector4.Zero;
        if (retainSource)
        {
            RequireFinite(visualSphere, name, "visual sphere");
            globalSphere = ReadSphere(payload, p, name);
        }
        p += 16;

        var customFarZ = 0f;
        ushort customFarZFlag = 0;

        if (version is > 0 and < 3)
        {
            if (retainSource)
            {
                customFarZ = ReadFloat32(payload, p);
                if (!float.IsFinite(customFarZ)) throw new InvalidDataException($"'{name}': custom far-Z clip is nonfinite.");
                customFarZFlag = ReadUInt16(payload, p + 4);
            }
            p += 6;
        }

        var vertices = ReadVectors(payload, ref p, name, "vertex", retainSource, cancellationToken);

        var polygonCount = ReadInt32(payload, p);
        p += 4;
        // Strict revision two requires at least three 16-byte corners, a 22-byte header and a 14-byte tail.
        var minimumPolygonSize = version > 0 ? 36 : 28;
        if (retainSource) minimumPolygonSize = 84;
        if (polygonCount < 0 || !BigEndian.IsRangeWithin(p, (long)polygonCount * minimumPolygonSize, payload.Length))
            throw new InvalidDataException($"'{name}': {polygonCount} polygons do not fit in the chunk.");
        if (retainSource) RequireCount(polygonCount, name, "polygons");
        var polygons = new OmPolygon[polygonCount];
        var cornerCount = 0;
        for (var i = 0; i < polygonCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            payload.CheckCancellation();
            polygons[i] = ReadPolygon(payload, ref p, version, name, i, retainSource, cancellationToken);
            if (retainSource && (cornerCount = checked(cornerCount + polygons[i].Vertices.Length)) > MaximumSourceCorners)
                throw new NotSupportedException($"'{name}': the aggregate shape corner domain exceeds its limit.");
        }

        // Bounding spheres: four floats each, unused when converting.
        var boundingSphereCount = ReadInt32(payload, p);
        p += 4;
        Vector4[] boundingSpheres = [];
        if (retainSource)
        {
            RequireCount(boundingSphereCount, name, "bounding spheres");
            Require(p, checked(boundingSphereCount * 16), payload.Length, name, "bounding spheres");
            boundingSpheres = new Vector4[boundingSphereCount];
            for (var index = 0; index < boundingSphereCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                boundingSpheres[index] = ReadSphere(payload, p, name);
                p += 16;
            }
        }
        else Advance(ref p, checked(boundingSphereCount * 16), payload.Length, name, "bounding spheres");

        var normals = ReadVectors(payload, ref p, name, "normal", retainSource, cancellationToken);

        // Versions above 2 add vertex colours, flags and extra texture passes. This game ships
        // version 2, so those blocks are absent; refuse rather than mis-parse if one ever appears.
        if (version > 2)
        {
            throw new NotSupportedException(
                $"'{name}': shape version {version} carries vertex colour and extra-pass blocks that are not implemented.");
        }

        payload.CheckCancellation();
        OmShapeSourceMetadata? source = null;
        if (retainSource)
        {
            if (p != payload.Length) throw new InvalidDataException($"'{name}': source shape has {payload.Length - p} unexplained trailing bytes.");
            ValidateSourceIndices(vertices, normals, polygons, name, cancellationToken);
            source = new(globalSphere, customFarZ, customFarZFlag, boundingSpheres,
                SummarizeNormals(normals, polygons, cancellationToken));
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
            Source = source
        };
    }

    /// <summary>Reads a counted vector array with a fixed buffer and validates its complete encoded extent first.</summary>
    /// <param name="payload">The borrowed candidate shape.</param>
    /// <param name="p">The count offset, advanced through all vectors.</param>
    /// <param name="name">The diagnostic shape name.</param>
    /// <param name="what">The vector kind used in malformed-input diagnostics.</param>
    /// <returns>The decoded vertex or normal array.</returns>
    private static Vector3[] ReadVectors(BorrowedBinaryReader payload, ref int p, string name, string what,
        bool retainSource, CancellationToken cancellationToken)
    {
        var count = ReadInt32(payload, p);
        p += 4;

        if (count < 0 || !BigEndian.IsRangeWithin(p, (long)count * 12, payload.Length))
        {
            throw new InvalidDataException($"'{name}': {count} {what} entries do not fit in the chunk.");
        }
        if (retainSource) RequireCount(count, name, what);

        var values = new Vector3[count];
        Span<byte> vector = stackalloc byte[12];
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            payload.Read(p, vector);
            values[i] = new Vector3(
                BigEndian.F32(vector, 0), BigEndian.F32(vector, 4), BigEndian.F32(vector, 8));
            if (retainSource && what == "vertex" && !IsFinite(values[i]))
                throw new InvalidDataException($"'{name}': vertex {i} contains a nonfinite coordinate.");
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
        BorrowedBinaryReader payload, ref int p, int version, string name, int index, bool retainSource,
        CancellationToken cancellationToken)
    {
        Require(p, 12, payload.Length, name, $"polygon {index} header");

        var twoSidedFlag = ReadUInt16(payload, p);
        var twoSided = twoSidedFlag != 0;
        p += 2;
        var selectedFlag = retainSource ? ReadUInt16(payload, p) : (ushort)0;
        p += 2; // selected
        var priorityKey = retainSource ? unchecked((short)ReadUInt16(payload, p)) : (short)0;
        p += 2; // priority key
        var userId = retainSource ? unchecked((uint)ReadInt32(payload, p)) : 0u;
        p += 4; // user id

        var correctSorting = 0f;
        var backCorrectSorting = 0f;

        if (version > 0)
        {
            if (retainSource)
            {
                correctSorting = ReadFloat32(payload, p);
                backCorrectSorting = ReadFloat32(payload, p + 4);
            }
            p += 8; // correctSorting + backCorrectSorting
        }

        var sortReference = retainSource ? unchecked((short)ReadUInt16(payload, p)) : (short)0;
        p += 2; // sort reference point

        int cornerCount = ReadUInt16(payload, p);
        p += 2;
        if (retainSource && cornerCount < 3)
            throw new InvalidDataException($"'{name}': polygon {index} has fewer than three corners.");

        // Legacy corner: vertexIndex, u, v, and (version > 1) normalIndex.
        var cornerSize = version > 1 ? 16 : 12;
        Require(p, checked(cornerCount * cornerSize), payload.Length, name, $"polygon {index} corners");

        var corners = new OmPolygonVertex[cornerCount];
        Span<byte> corner = stackalloc byte[16];
        for (var i = 0; i < cornerCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            payload.Read(p, corner[..cornerSize]);
            var vertexIndex = BigEndian.I32(corner, 0);
            var u = BigEndian.F32(corner, 4);
            var v = BigEndian.F32(corner, 8);
            if (retainSource && (!float.IsFinite(u) || !float.IsFinite(v)))
                throw new InvalidDataException($"'{name}': polygon {index} corner {i} has a nonfinite texture coordinate.");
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
        var loadMaterialFlag = BigEndian.U16(tail, 12);
        var loadMaterial = loadMaterialFlag != 0;
        p += 2;
        OmStreamLinkSource? materialLink = null;
        if (loadMaterial)
        {
            if (retainSource)
            {
                materialLink = OmStreamLinkSource.Read(payload, ref p, name, cancellationToken);
                materialChunkId = materialLink.ChunkId ?? -1;
            }
            else materialChunkId = ReadStreamLink(payload, ref p, name, index);
        }

        return new OmPolygon
        {
            Vertices = corners,
            Normal = normal,
            TwoSided = twoSided,
            MaterialChunkId = materialChunkId,
            Source = retainSource ? new OmPolygonSourceMetadata(twoSidedFlag, selectedFlag, priorityKey, userId,
                correctSorting, backCorrectSorting, sortReference, loadMaterialFlag, materialLink) : null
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

    /// <summary>Rejects excessive source counts before allocating their decoded arrays.</summary>
    private static void RequireCount(int count, string name, string what)
    {
        if (count < 0) throw new InvalidDataException($"'{name}': {what} has a negative count.");
        if (count > MaximumSourceElements)
            throw new NotSupportedException($"'{name}': {what} exceeds the {MaximumSourceElements} source-entry limit.");
    }

    /// <summary>Reads one original sphere without changing center coordinates or radius.</summary>
    private static Vector4 ReadSphere(BorrowedBinaryReader payload, int offset, string name)
    {
        Span<byte> bytes = stackalloc byte[16];
        payload.Read(offset, bytes);
        var sphere = new Vector4(BigEndian.F32(bytes, 0), BigEndian.F32(bytes, 4), BigEndian.F32(bytes, 8), BigEndian.F32(bytes, 12));
        RequireFinite(sphere, name, "bounding sphere");
        return sphere;
    }

    /// <summary>Rejects nonfinite geometric bounds while preserving every finite signed source value.</summary>
    private static void RequireFinite(Vector4 value, string name, string what)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || !float.IsFinite(value.W))
            throw new InvalidDataException($"'{name}': {what} contains nonfinite geometry.");
    }

    /// <summary>Checks only component finiteness, without normalizing directions or collapsing signed zero.</summary>
    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    /// <summary>Validates every exact corner identity after both source point and normal domains are available.</summary>
    private static void ValidateSourceIndices(Vector3[] vertices, Vector3[] normals, OmPolygon[] polygons,
        string name, CancellationToken cancellationToken)
    {
        for (var polygonIndex = 0; polygonIndex < polygons.Length; polygonIndex++)
        {
            foreach (var corner in polygons[polygonIndex].Vertices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)corner.VertexIndex >= (uint)vertices.Length)
                    throw new InvalidDataException($"'{name}': polygon {polygonIndex} references vertex {corner.VertexIndex} outside the source domain.");
                if ((uint)corner.NormalIndex >= (uint)normals.Length)
                    throw new InvalidDataException($"'{name}': polygon {polygonIndex} references normal {corner.NormalIndex} outside the source domain.");
            }
        }
    }

    /// <summary>Reports every zero or nonfinite direction without modifying its original component bits.</summary>
    private static OmShapeNormalSummary SummarizeNormals(Vector3[] normals, OmPolygon[] polygons, CancellationToken cancellationToken)
    {
        var nonFinite = 0;
        var zero = 0;
        var nonFiniteFaces = 0;
        var zeroFaces = 0;
        foreach (var normal in normals)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsFinite(normal)) nonFinite++;
            else if (normal == Vector3.Zero) zero++;
        }
        foreach (var normal in polygons.Select(polygon => polygon.Normal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsFinite(normal)) nonFiniteFaces++;
            else if (normal == Vector3.Zero) zeroFaces++;
        }
        return new(nonFinite, zero, nonFiniteFaces, zeroFaces);
    }

    /// <summary>Reads an original float32 field without numeric conversion or finite-value substitution.</summary>
    private static float ReadFloat32(BorrowedBinaryReader payload, int offset) => BitConverter.Int32BitsToSingle(ReadInt32(payload, offset));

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
