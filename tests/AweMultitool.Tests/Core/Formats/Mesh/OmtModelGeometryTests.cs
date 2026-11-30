// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks source geometry domains and explicit OMT interpretation before any legacy conversion.</summary>
public sealed class OmtModelGeometryTests
{
    /// <summary>Strict source parsing reaches Shared with exact unused points, clockwise corners and indexed directions.</summary>
    [Fact]
    public void StrictShapePreservesPointsCornersNormalsAndRawUvs()
    {
        var shape = OmShapeFile.ParseSource(EncodeShape(), cancellationToken: TestContext.Current.CancellationToken);
        var result = Build(shape, [0]);
        var primitive = Assert.Single(result.Mesh!.Primitives);
        Assert.Equal([3, 2, 1, 0], primitive.PointIndices!.Values);
        Assert.Equal(6, primitive.PointIndices.PointCount);
        Assert.Equal([4], primitive.Faces!.FaceSizes);
        Assert.Equal([0, 1, 2, 3], primitive.Faces.CornerIndices);
        Assert.Equal([0, 1, 2, 0, 2, 3], primitive.Indices);
        Assert.Equal(new Vector3(0, 1, 0), primitive.Vertices[0].Position);
        Assert.Equal(new Vector3(0, 0, 4), primitive.Vertices[0].Normal);
        Assert.Equal(SceneNormalProvenanceKind.Authored, primitive.NormalProvenance!.Kind);
        Assert.Equal(new Vector2(.125f, .75f), primitive.Vertices[1].TexCoord);
        var uv = Assert.Single(primitive.Attributes, value => value.Name == "omt.uv");
        Assert.Equal(SceneAttributeDomain.FaceCorner, uv.Domain);
        Assert.Equal(-.25f, BinaryPrimitives.ReadSingleLittleEndian(uv.GetTupleBytes(1)[4..]));
        var references = Assert.Single(primitive.Attributes, value => value.Name == "omt.normal-indices");
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(references.GetTupleBytes(0)));
        var points = Assert.Single(primitive.Attributes, value => value.Name == "omt.points");
        Assert.Equal(6, points.Count);
        Assert.Equal(9f, BinaryPrimitives.ReadSingleLittleEndian(points.GetTupleBytes(5)));
        Assert.Equal(7f, BinaryPrimitives.ReadSingleLittleEndian(points.GetTupleBytes(5)[8..]));
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(points.GetTupleBytes(4)));
        Validate(result);
    }

    /// <summary>Noncanonical flags and arbitrary float patterns remain exact through JSON and raw normal storage.</summary>
    [Fact]
    public void KeepsSpheresFarClipSortFieldsAndMaterialLink()
    {
        var shape = OmShapeFile.ParseSource(EncodeShape(), cancellationToken: TestContext.Current.CancellationToken);
        var result = Build(shape, [0]);
        var mesh = JsonNode.Parse(Assert.Single(result.NativeStates, row => row.Kind == "awt.omt.shape").PayloadJson)!;
        Assert.Equal(0x8002, mesh["customFarZClipFlag"]!.GetValue<int>());
        Assert.Equal(BitConverter.SingleToInt32Bits(123.5f), mesh["customFarZClipBits"]!.GetValue<int>());
        Assert.Equal(BitConverter.SingleToInt32Bits(40f), mesh["visualSphereBits"]![3]!.GetValue<int>());
        var state = Assert.Single(result.NativeStates, row => row.Kind == "awt.omt.polygon");
        Assert.Equal(new SceneElementRef(SceneElementKind.Primitive, 0, 0), state.Target);
        var polygon = JsonNode.Parse(state.PayloadJson)!;
        Assert.Equal(unchecked((int)0x80000000), polygon["normalBits"]![0]!.GetValue<int>());
        Assert.Equal(0x8001, polygon["twoSidedFlag"]!.GetValue<int>());
        Assert.Equal(0xFFFE, polygon["selectedFlag"]!.GetValue<int>());
        Assert.Equal(-7, polygon["priorityKey"]!.GetValue<int>());
        Assert.Equal(0xFEDCBA98u, polygon["userId"]!.GetValue<uint>());
        Assert.Equal(0x7FC12345, polygon["correctSortingBits"]!.GetValue<int>());
        Assert.Equal(unchecked((int)0x80000000), polygon["backCorrectSortingBits"]!.GetValue<int>());
        Assert.Equal(-2, polygon["sortReferencePoint"]!.GetValue<int>());
        Assert.Equal(0xFFFD, polygon["loadMaterialFlag"]!.GetValue<int>());
        Assert.Equal(0x1234, polygon["materialLink"]!["filledFlag"]!.GetValue<int>());
        Assert.Equal(0x33444D61u, polygon["materialLink"]!["chunkTypeCode"]!.GetValue<uint>());
        Assert.Equal(-1234, polygon["materialLink"]!["chunkId"]!.GetValue<int>());
        var spheres = Assert.Single(result.NativeStates, row => row.Kind == "awt.omt.bounding-spheres").CopyRawContent();
        Assert.Equal(32, spheres.Length);
        Assert.Equal(9f, BinaryPrimitives.ReadSingleLittleEndian(spheres.AsSpan(16)));
        Assert.Equal(6f, BinaryPrimitives.ReadSingleLittleEndian(spheres.AsSpan(28)));
        Validate(result);
    }

    /// <summary>Invalid indexed normals change explicit shading policy while retaining original NaN payloads and signed zero.</summary>
    [Fact]
    public void NonfiniteAndZeroNormalsUseExplicitDerivedFlatPolicy()
    {
        var shape = Shape();
        shape.Normals[0] = new(BitConverter.Int32BitsToSingle(0x7FC12345), 0, 0);
        shape.Normals[1] = new(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)), 0, 0);
        var result = Build(shape, [0]);
        var primitive = Assert.Single(result.Mesh!.Primitives);
        Assert.Equal(SceneNormalMode.Flat, primitive.NormalMode);
        Assert.Equal(SceneNormalProvenanceKind.Flat, primitive.NormalProvenance!.Kind);
        Assert.Equal(Vector3.Zero, primitive.Vertices[1].Normal);
        Assert.Equal(Vector3.Zero, primitive.Vertices[2].Normal);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "awt.omt.derived-flat-normals");
        var normalBytes = Assert.Single(result.NativeStates, row => row.Kind == "awt.omt.normal-table").CopyRawContent();
        Assert.Equal(0x7FC12345, BinaryPrimitives.ReadInt32LittleEndian(normalBytes));
        Assert.Equal(unchecked((int)0x80000000), BinaryPrimitives.ReadInt32LittleEndian(normalBytes.AsSpan(12)));
        var metadata = JsonNode.Parse(Assert.Single(result.NativeStates, row => row.Kind == "awt.omt.polygon").PayloadJson)!;
        Assert.Equal("DerivedFlat", metadata["normalPolicy"]!.GetValue<string>());
        Validate(result);
    }

    /// <summary>Original polygon ordinals remain distinct despite equal materials, and unresolved materials retain no-draw geometry.</summary>
    [Fact]
    public void KeepsMaterialRunsNoDrawAndIndependentOwnedStorage()
    {
        var original = Shape();
        var shape = Copy(original, [original.Polygons[0], original.Polygons[0], original.Polygons[0]]);
        var result = Build(shape, [0, null, 0]);
        Assert.Equal([0, null, 0], result.Mesh!.Primitives.Select(primitive => primitive.MaterialIndex));
        Assert.Equal(ScenePrimitivePurpose.NoDraw, result.Mesh.Primitives[1].Purpose);
        Assert.Equal(6, result.Mesh.Primitives[1].Indices.Count);
        var firstPoints = result.Mesh.Primitives[0].Attributes[0];
        Assert.DoesNotContain(result.Mesh.Primitives[1].Attributes, attribute => attribute.Name == "omt.points");
        Assert.Equal(shape.Vertices.Length, result.Mesh.Primitives[1].PointIndices!.PointCount);
        shape.Vertices[3] = new(100, 200, 300);
        shape.Normals[2] = Vector3.UnitX;
        shape.Polygons[0].Vertices[0] = new(5, 0, 10, 20);
        Assert.Equal(Vector3.UnitY, result.Mesh.Primitives[0].Vertices[0].Position);
        Assert.Equal(new Vector3(0, 0, 4), result.Mesh.Primitives[0].Vertices[0].Normal);
        Assert.Equal(3, result.Mesh.Primitives[0].PointIndices!.Values[0]);
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(firstPoints.GetTupleBytes(3)));
        Validate(result);
    }

    /// <summary>Source shapes without polygons retain a valid node and their full original point and normal pools.</summary>
    [Fact]
    public void EmptyShapeRetainsSourcePoolsWithoutInventingPrimitive()
    {
        var shape = Copy(Shape(), []);
        var result = Build(shape, []);
        Assert.Null(result.Mesh);
        Assert.All(result.NativeStates, state => Assert.Equal(new SceneElementRef(SceneElementKind.Node, 0), state.Target));
        var pointBytes = Assert.Single(result.NativeStates, state => state.Kind == "awt.omt.point-table").CopyRawContent();
        Assert.Equal(shape.Vertices.Length * 12, pointBytes.Length);
        Assert.Equal(9f, BinaryPrimitives.ReadSingleLittleEndian(pointBytes.AsSpan(5 * 12)));
        Assert.Equal(shape.Normals.Length * 12, Assert.Single(result.NativeStates,
            state => state.Kind == "awt.omt.normal-table").RawByteLength);
        Validate(result);
    }

    /// <summary>Concave, crossed and nonplanar source polygons cannot be silently replaced by convex fans.</summary>
    [Theory]
    [InlineData("concave")]
    [InlineData("crossed")]
    [InlineData("nonplanar")]
    public void RejectsUnverifiedPolygonTriangulation(string kind)
    {
        var shape = Shape();
        if (kind == "concave") shape.Vertices[2] = new(.25f, .25f, 0);
        else if (kind == "nonplanar") shape.Vertices[2] = new(1, 1, 1);
        else
        {
            shape.Polygons[0].Vertices[1] = new(1, 1, 0, 0);
            shape.Polygons[0].Vertices[2] = new(2, 0, 0, 0);
        }
        Assert.Throws<NotSupportedException>(() => Build(shape, [0]));
    }

    /// <summary>Invalid source references and caller mappings fail before triangle or native-state publication.</summary>
    [Fact]
    public void RejectsInvalidIndicesAndMaterialDomains()
    {
        var shape = Shape();
        Assert.Throws<InvalidDataException>(() => Build(shape, []));
        Assert.Throws<InvalidDataException>(() => Build(shape, [-1]));
        shape.Polygons[0].Vertices[0] = new(6, 0, 0, 0);
        Assert.Throws<InvalidDataException>(() => Build(shape, [0]));
    }

    /// <summary>Legacy parsing cannot pretend to provide exact flags and native source declarations.</summary>
    [Fact]
    public void RejectsMissingSourceMetadata()
    {
        var legacy = OmShapeFile.Parse(EncodeShape());
        Assert.Throws<NotSupportedException>(() => Build(legacy, [0]));
    }

    /// <summary>Cancellation is observed before retained source construction.</summary>
    [Fact]
    public void CanceledBuildDoesNotPublishGeometry()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var exception = Assert.Throws<OperationCanceledException>(() =>
            OmtModelGeometryBuilder.Build(Shape(), [0], cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    /// <summary>The work limit rejects excessive convexity comparisons without allocating expanded corner output.</summary>
    [Fact]
    public void RejectsAggregateGeometryWorkBeforeExpansion()
    {
        var shape = Shape();
        var polygon = new OmPolygon
        {
            Vertices = new OmPolygonVertex[8193],
            Source = shape.Polygons[0].Source,
            Normal = Vector3.UnitZ
        };
        Assert.Throws<NotSupportedException>(() => Build(Copy(shape, [polygon]), [0]));
    }

    /// <summary>Runs the actual Shared structural contract over the produced native references and geometry domains.</summary>
    private static void Validate(OmtModelGeometryResult result)
    {
        var document = new ModelDocument("omt", "shape", [new("shape", [0])],
            [new("shape", Matrix4x4.Identity, meshIndex: result.Mesh is null ? null : 0)],
            result.Mesh is { } mesh ? [mesh] : [], [new("material", Vector4.One)],
            diagnostics: result.Diagnostics, nativeStates: result.NativeStates, units: SceneUnits.Unknown);
        SceneValidation.ValidateStructure(document, TestContext.Current.CancellationToken);
    }

    /// <summary>Uses the test lifetime token for ordinary conversion.</summary>
    private static OmtModelGeometryResult Build(OmShape shape, IReadOnlyList<int?> materials) =>
        OmtModelGeometryBuilder.Build(shape, materials, TestContext.Current.CancellationToken);

    /// <summary>Returns independently parsed mutable source data for each behavior check.</summary>
    private static OmShape Shape() => OmShapeFile.ParseSource(EncodeShape(), cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Changes only the polygon domain while preserving exact source pools and declarations.</summary>
    private static OmShape Copy(OmShape source, OmPolygon[] polygons) => new()
    {
        Name = source.Name,
        Version = source.Version,
        Vertices = source.Vertices,
        Normals = source.Normals,
        VisualSphere = source.VisualSphere,
        Polygons = polygons,
        Source = source.Source,
        BytesConsumed = source.BytesConsumed
    };

    /// <summary>Encodes a real revision-two shape with a clockwise quad, unused coincident points and complete native declarations.</summary>
    private static byte[] EncodeShape()
    {
        using var stream = new MemoryStream();
        stream.Write("3DSP"u8);
        Word(stream, 2);
        float[] spheres = [10, 20, 30, 40, 50, 60, 70, 80, 123.5f];
        foreach (var value in spheres) Float(stream, value);
        Short(stream, 0x8002);
        Word(stream, 6);
        Vector3[] points = [Vector3.Zero, Vector3.UnitX, new(1, 1, 0), Vector3.UnitY, Vector3.Zero, new(9, 8, 7)];
        foreach (var point in points) Vector(stream, point);
        Word(stream, 1);
        Short(stream, 0x8001); Short(stream, 0xFFFE); Short(stream, unchecked((ushort)-7));
        Word(stream, unchecked((int)0xFEDCBA98));
        Word(stream, 0x7FC12345); Word(stream, unchecked((int)0x80000000));
        Short(stream, unchecked((ushort)-2)); Short(stream, 4);
        int[] pointIndices = [3, 2, 1, 0];
        int[] normalIndices = [2, 1, 0, 2];
        for (var index = 0; index < 4; index++)
        {
            Word(stream, pointIndices[index]); Float(stream, index * .125f); Float(stream, index * -.25f);
            Word(stream, normalIndices[index]);
        }
        Vector(stream, new(-0f, 0, -5));
        Short(stream, 0xFFFD); Short(stream, 0x1234); Word(stream, 0x33444D61); Word(stream, -1234);
        Word(stream, 2);
        float[] bounds = [1, 2, 3, 4, 9, 8, 7, 6];
        foreach (var value in bounds) Float(stream, value);
        Word(stream, 3);
        Vector(stream, new(0, 0, 2)); Vector(stream, new(0, 0, 3)); Vector(stream, new(0, 0, 4));
        return stream.ToArray();
    }

    /// <summary>Writes exact int32 bits in the original source byte order.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Writes a raw short field without canonicalizing flag values.</summary>
    private static void Short(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Writes original float bits, including signed zero.</summary>
    private static void Float(Stream stream, float value) => Word(stream, BitConverter.SingleToInt32Bits(value));

    /// <summary>Writes three original coordinate components in XYZ order.</summary>
    private static void Vector(Stream stream, Vector3 value)
    {
        Float(stream, value.X); Float(stream, value.Y); Float(stream, value.Z);
    }
}
