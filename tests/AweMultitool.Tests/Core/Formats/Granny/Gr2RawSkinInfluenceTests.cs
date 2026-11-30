// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact four-slot source ownership independently of the retained legacy skin projection.</summary>
public sealed class Gr2RawSkinInfluenceTests
{
    /// <summary>The actual reader preserves zero slots, duplicate mapped joints and a non-unit byte sum beside the historical projection.</summary>
    [Fact]
    public void ParsedRowsRetainExactSlotsWithoutChangingLegacyProjection()
    {
        var token = TestContext.Current.CancellationToken;
        var (tree, data) = Create([64, 0, 16, 8], [0, 1, 0, 1]);
        var before = (byte[])data.Clone();
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "raw", cancellationToken: token));
        var primitive = Assert.Single(Assert.Single(parts.Meshes).Primitives);
        var source = Assert.IsType<ModelGranny2SkinSource>(primitive.Granny2SkinSource);
        int[] expectedJoints = [1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0];
        byte[] expectedWeights = [64, 0, 16, 8, 64, 0, 16, 8, 64, 0, 16, 8];
        Assert.Equal(3, source.VertexCount);
        Assert.Equal(expectedJoints, source.JointIndices);
        Assert.Equal(expectedWeights, source.Weights);
        Assert.Equal(before, data);
        var projected = Assert.IsAssignableFrom<IReadOnlyList<ModelVertexSkin>>(primitive.VertexSkin);
        foreach (var row in projected)
        {
            Assert.Equal(new Vector4(1, 0, 0, 0), row.Joints);
            Assert.Equal(10f / 11, row.Weights.X, 6);
            Assert.Equal(1f / 11, row.Weights.Y, 6);
            Assert.Equal(0f, row.Weights.Z);
            Assert.Equal(0f, row.Weights.W);
        }
        var legacy = parts.ToLegacyDocument(token);
        var legacyPrimitive = Assert.Single(Assert.Single(legacy.Meshes).Primitives);
        Assert.Equal(projected, legacyPrimitive.VertexSkin);
        Assert.Null(legacyPrimitive.Granny2SkinSource);
        data.AsSpan().Clear();
        Assert.Equal(expectedJoints, source.JointIndices);
        Assert.Equal(expectedWeights, source.Weights);
        Assert.Equal(projected, Assert.Single(Assert.Single(parts.ToLegacyDocument(token).Meshes).Primitives).VertexSkin);
    }

    /// <summary>Native composition forwards the original byte rows with the explicit policy and exact reciprocal-multiply decoded bits.</summary>
    [Fact]
    public void NativeAppearanceUsesOriginalFourWeightPolicy()
    {
        var token = TestContext.Current.CancellationToken;
        var (tree, data) = Create([64, 0, 16, 8], [0, 1, 0, 1]);
        var scene = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(tree, "raw", cancellationToken: token));
        var influences = Assert.IsType<SceneSkinInfluences>(Assert.Single(Assert.Single(scene.Meshes).Primitives).SkinInfluences);
        Assert.Equal(4, influences.InfluencesPerVertex);
        int[] expectedJoints = [1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0];
        byte[] expectedWeights = [64, 0, 16, 8, 64, 0, 16, 8, 64, 0, 16, 8];
        Assert.Equal(expectedJoints, influences.JointIndices);
        Assert.Equal(expectedWeights, influences.Granny2FourWeightBytes);
        ReadOnlySpan<int> expectedBits = [0x3e808081, 0, 0x3d808081, 0x3d008081];
        for (var index = 0; index < influences.Weights.Count; index++)
            Assert.Equal(expectedBits[index % 4], BitConverter.SingleToInt32Bits(influences.Weights[index]));
        SceneValidation.ValidatePose(scene, token);
        Assert.Contains("prepared policy", scene.ExtrasJson!, StringComparison.Ordinal);
        data.AsSpan().Clear();
        Assert.Equal(expectedWeights, influences.Granny2FourWeightBytes);
        Assert.Equal(expectedJoints, influences.JointIndices);
    }

    /// <summary>Tagged native vertices preserve nonunit, zero and signed-zero normals while the legacy adapter keeps its normalization and repair.</summary>
    [Fact]
    public void OriginalNormalsSurviveNativeCompositionWithoutChangingLegacyPreparation()
    {
        var token = TestContext.Current.CancellationToken;
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        Vector3[] normals = [new(negativeZero, 0, 2), Vector3.Zero, new(-3, 4, negativeZero)];
        var (tree, data) = Create([64, 0, 16, 8], [0, 1, 0, 1], normals);
        var before = (byte[])data.Clone();
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "normals", cancellationToken: token));
        var source = Assert.Single(Assert.Single(parts.Meshes).Primitives);
        var scene = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(tree, "normals", cancellationToken: token));
        var native = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        for (var index = 0; index < normals.Length; index++)
        {
            AssertNormalBits(normals[index], source.Vertices[index].Normal);
            AssertNormalBits(normals[index], native.Vertices[index].Normal);
        }
        var legacy = Assert.Single(Assert.Single(parts.ToLegacyDocument(token).Meshes).Primitives);
        var preparedLegacy = ModelAppearanceGeometry.Vertices(legacy, token);
        Assert.Equal(Vector3.UnitZ, preparedLegacy[0].Normal);
        Assert.Equal(Vector3.UnitZ, preparedLegacy[1].Normal);
        Assert.Equal(new Vector3(-.6f, .8f, 0), preparedLegacy[2].Normal);
        SceneValidation.ValidatePose(scene, token);
        Assert.Equal(before, data);
        data.AsSpan().Clear();
        for (var index = 0; index < normals.Length; index++)
        {
            AssertNormalBits(normals[index], source.Vertices[index].Normal);
            AssertNormalBits(normals[index], native.Vertices[index].Normal);
        }
        var (nonfinite, _) = Create([255, 0, 0, 0], [0, 1, 0, 1],
            [new Vector3(float.NaN, 0, 1), Vector3.UnitZ, Vector3.UnitZ]);
        Assert.Throws<InvalidDataException>(() => Gr2ModelAppearanceBuilder.Build(nonfinite, "invalid", cancellationToken: token));
    }

    /// <summary>An unresolved zero-weight joint is an explicit native limitation while the existing usable legacy projection survives.</summary>
    [Fact]
    public void UnmappedZeroSlotRetainsCompatibilityButRefusesNative()
    {
        var token = TestContext.Current.CancellationToken;
        var (tree, _) = Create([64, 0, 16, 8], [0, 255, 0, 1]);
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "raw", cancellationToken: token));
        Assert.Contains(parts.NativePreviewLimitations, static reason => reason.Contains("zero-weight slots", StringComparison.Ordinal));
        var primitive = Assert.Single(Assert.Single(parts.Meshes).Primitives);
        Assert.Null(primitive.Granny2SkinSource);
        var legacy = Assert.Single(Assert.Single(parts.ToLegacyDocument(token).Meshes).Primitives);
        Assert.Equal(primitive.VertexSkin, legacy.VertexSkin);
        Assert.NotNull(legacy.VertexSkin);
        Assert.Throws<NotSupportedException>(() => Gr2ModelAppearanceBuilder.Build(tree, "raw", cancellationToken: token));
    }

    /// <summary>The new source owner does not expand the historical all-zero-row admission.</summary>
    [Fact]
    public void AllZeroRowsKeepExistingAdmission()
    {
        var (tree, _) = Create([0, 0, 0, 0], [0, 1, 0, 1]);
        Assert.Null(Gr2ModelBuilder.PrepareModel(tree, "raw", cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Source ownership copies caller arrays, validates complete rows and observes cancellation before publication.</summary>
    [Fact]
    public void SourceOwnerValidatesAndCopiesAllSlots()
    {
        int[] joints = [4, 2, 4, 0];
        byte[] weights = [255, 0, 255, 1];
        var source = new ModelGranny2SkinSource(joints, weights, TestContext.Current.CancellationToken);
        joints.AsSpan().Clear();
        weights.AsSpan().Clear();
        Assert.Equal(4, source.JointIndices[0]);
        Assert.Equal(2, source.JointIndices[1]);
        Assert.Equal((byte)255, source.Weights[0]);
        Assert.Equal((byte)1, source.Weights[3]);
        Assert.Throws<ArgumentException>(() => new ModelGranny2SkinSource([0, 1, 2], [1, 2, 3]));
        Assert.Throws<ArgumentException>(() => new ModelGranny2SkinSource([0, 1, 2, 3], [1, 2, 3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelGranny2SkinSource([0, -1, 0, 0], [1, 0, 0, 0]));
        var canceled = new CancellationToken(true);
        Assert.Equal(canceled, Assert.Throws<OperationCanceledException>(() =>
            new ModelGranny2SkinSource([0, 0, 0, 0], [1, 0, 0, 0], canceled)).CancellationToken);
        var (tree, _) = Create([64, 0, 16, 8], [0, 1, 0, 1]);
        Assert.Throws<OperationCanceledException>(() => Gr2ModelBuilder.PrepareModel(tree, "raw", cancellationToken: canceled));
    }

    /// <summary>Changes only synthetic mesh-binding names and original byte lanes in the existing parsed triangle fixture.</summary>
    /// <param name="weights">Four original bytes repeated over the triangle's three vertices.</param>
    /// <param name="indices">Four mesh-local slots, whose mapping is deliberately reversed relative to skeleton order.</param>
    /// <param name="normals">Optional three original source normals, written before parsing without normalization.</param>
    /// <returns>A parsed reflected source and its caller-owned section bytes for ownership checks.</returns>
    private static (Gr2TypeTree Tree, byte[] Data) Create(ReadOnlySpan<byte> weights, ReadOnlySpan<byte> indices,
        ReadOnlySpan<Vector3> normals = default)
    {
        var original = Gr2BindShearFixture.Create(true, Matrix4x4.Identity);
        var section = original.File.Sections[0];
        var data = section.Data.ToArray();
        var relocations = section.Source.Relocations.ToList();
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2244), 2);
        var bindingPointer = relocations.FindIndex(static relocation => relocation.SourceOffset == 2248);
        Assert.InRange(bindingPointer, 0, relocations.Count - 1);
        relocations[bindingPointer] = new Gr2Relocation(2248, new Gr2Address(0, 6200));
        relocations.Add(new Gr2Relocation(6200, section.Relocations[2624]));
        relocations.Add(new Gr2Relocation(6204, section.Relocations[2272]));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6200), 0xbaadf00d);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6204), 0xbaadf00d);
        for (var vertex = 0; vertex < 3; vertex++)
        {
            weights.CopyTo(data.AsSpan(2720 + vertex * 40 + 32, 4));
            indices.CopyTo(data.AsSpan(2720 + vertex * 40 + 36, 4));
            if (!normals.IsEmpty)
            {
                var offset = 2720 + vertex * 40 + 12;
                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), normals[vertex].X);
                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset + 4), normals[vertex].Y);
                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset + 8), normals[vertex].Z);
            }
        }
        var tree = Gr2TypeTree.Parse(new Gr2Container
        {
            Name = "raw-skin.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, 0),
            RootObject = new Gr2Address(0, 2048),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections = [new Gr2Section
            {
                Index = 0, Compression = Gr2Compression.None, DataOffset = 0, DataSize = data.Length,
                ExpandedDataSize = data.Length, Alignment = 4, First16Bit = data.Length, First8Bit = data.Length,
                RelocationsOffset = 0, Relocations = relocations, MarshallingOffset = 0, Marshalling = [], Data = data
            }]
        });
        return (tree, data);
    }

    /// <summary>Checks all original direction bits, including signed zero, without a vector tolerance.</summary>
    /// <param name="expected">The three original source components.</param>
    /// <param name="actual">The retained or composed source normal.</param>
    private static void AssertNormalBits(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.X), BitConverter.SingleToInt32Bits(actual.X));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.Y), BitConverter.SingleToInt32Bits(actual.Y));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.Z), BitConverter.SingleToInt32Bits(actual.Z));
    }
}
