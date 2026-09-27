using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrnModelBuilderTests
{
    private static readonly int[] Reversed = [1, 0];
    private static readonly int[] Identity = [0, 1];
    private static readonly int[] GeometryOnePalette = [3, 1];
    private static readonly int[] SingletonPalette = [3];
    private static readonly Vector3[] Basis = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];

    [Fact]
    public void TrackMatchingUsesTranslationForEquivalentQuaternions()
    {
        var rotation = Quaternion.Normalize(new Quaternion(0.2f, -0.3f, 0.1f, 0.9f));
        var rest = new[]
        {
            new ModelTrs(new Vector3(0, 0, 0), rotation, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), rotation, Vector3.One)
        };
        var tracks = new[]
        {
            Curves(new Vector3(5, 0, 0), rotation),
            // A scaled, sign-flipped quaternion is the same rotation as the first bone's bind.
            Curves(Vector3.Zero, new Quaternion(
                -rotation.X * 2, -rotation.Y * 2, -rotation.Z * 2, -rotation.W * 2))
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void BindRelativeRotationPreservesNonCommutingMatrixOrder()
    {
        var bind = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.37f);
        var start = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.52f);
        var current = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.81f);

        var result = GrnModelBuilder.BindRelativeRotation(bind, start, current);
        var expected = Matrix4x4.CreateFromQuaternion(bind) *
                       Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(start)) *
                       Matrix4x4.CreateFromQuaternion(current);
        var actual = Matrix4x4.CreateFromQuaternion(result);

        foreach (var axis in Basis)
        {
            Assert.InRange(Vector3.Distance(
                Vector3.TransformNormal(axis, expected), Vector3.TransformNormal(axis, actual)), 0f, 1e-5f);
        }

        var first = GrnModelBuilder.BindRelativeRotation(bind, start, start);
        Assert.InRange(MathF.Abs(Quaternion.Dot(bind, first)), 0.99999f, 1f);
    }

    [Fact]
    public void TrackMatchingUsesTheGlobalMinimumInsteadOfAConflictingGreedyPair()
    {
        var rest = new[]
        {
            new ModelTrs(new Vector3(0, 0, 0), Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One)
        };
        var tracks = new[]
        {
            Curves(new Vector3(4, 0, 0), Quaternion.Identity),
            Curves(new Vector3(10, 0, 0), Quaternion.Identity)
        };

        // Cheapest-first takes bone1->track0 (distance 1), stranding bone0 with track1 (distance 10).
        // The global solution is bone0->track0 (distance 4), bone1->track1 (distance 5).
        Assert.Equal(Identity, GrnModelBuilder.MatchTracksToBones(rest, tracks, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TrackMatchingKeepsMalformedPositionsOutOfTheAssignmentArithmetic()
    {
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f);
        var rest = new[]
        {
            new ModelTrs(new Vector3(float.NaN, 0, 0), Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), rotation, Vector3.One)
        };
        var tracks = new[]
        {
            Curves(new Vector3(5, 0, 0), rotation),
            Curves(Vector3.Zero, Quaternion.Identity)
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TrackMatchingCanUseTranslationOnlyTracks()
    {
        var rest = new[]
        {
            new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One)
        };
        var tracks = new[]
        {
            PositionCurves(new Vector3(5, 0, 0)),
            PositionCurves(Vector3.Zero)
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TrackMatchingDoesNotPreferAMissingPositionFingerprint()
    {
        var rest = new[]
        {
            new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One)
        };
        var tracks = new[]
        {
            OrientationCurves(Quaternion.Identity),
            Curves(Vector3.Zero, Quaternion.Identity)
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void SkinBindingsResolveThePaletteAndNormalizeTheStrongestFourInfluences()
    {
        var payload = new byte[12 + 4 + 5 * 8 + 4 + 8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0), 2); // positions
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 4); // maximum palette slot
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), 5); // maximum influences
        var offset = 12;

        WriteU32(5);
        WriteInfluence(0, 0.05f);
        WriteInfluence(1, 0.40f);
        WriteInfluence(2, 0.10f);
        WriteInfluence(3, 0.30f);
        WriteInfluence(4, 0.15f);
        WriteU32(1);
        WriteInfluence(0, 0f); // Explicitly unweighted: must fall back to root joint 0.

        var skin = new GrannyRecord { Tag = 0xca5e0702, Payload = payload, DescendantCount = 0 };
        var bindings = GrnModelBuilder.ParseSkin(skin, 2, 5, [2, 4, 1, 3, 0], TestContext.Current.CancellationToken);

        Assert.Equal(new Vector4(4, 3, 0, 1), bindings[0].Joints);
        Assert.Equal(1f, bindings[0].Weights.X + bindings[0].Weights.Y +
                         bindings[0].Weights.Z + bindings[0].Weights.W, 5);
        Assert.Equal(0.40f / 0.95f, bindings[0].Weights.X, 5);
        Assert.Equal(0.30f / 0.95f, bindings[0].Weights.Y, 5);
        Assert.Equal(0.15f / 0.95f, bindings[0].Weights.Z, 5);
        Assert.Equal(0.10f / 0.95f, bindings[0].Weights.W, 5);
        Assert.Equal(Vector4.Zero, bindings[1].Joints);
        Assert.Equal(new Vector4(1, 0, 0, 0), bindings[1].Weights);

        void WriteU32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(offset), value);
            offset += 4;
        }

        void WriteInfluence(uint paletteSlot, float weight)
        {
            WriteU32(paletteSlot);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(offset), weight);
            offset += 4;
        }
    }

    [Fact]
    public void SkinPaletteIsSelectedByItsOneBasedGeometryReference()
    {
        var body = new GrannySection
        {
            Tag = GrannyFile.BodySectionTag,
            Records =
            [
                Record(0x0c03, 2, 1),
                Record(0x0c0a, 4),
                Record(0x0c03, 1, 2),
                Record(0x0c0a, 3),
                Record(0x0c0a, 1)
            ]
        };

        Assert.Equal(GeometryOnePalette, GrnModelBuilder.ReadSkinBonePalette(body, 1, 5));

        static GrannyRecord Record(int code, uint value, int descendants = 0)
        {
            var payload = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(payload, value);
            return new GrannyRecord
            {
                Tag = 0xca5e0000u | (uint)code,
                Payload = payload,
                DescendantCount = descendants
            };
        }
    }

    [Fact]
    public void RawTextureDecodesStraightTopLeftRgbaAndMeasuresAlpha()
    {
        byte[] rgba =
        [
            255, 0, 0, 255, 0, 255, 0, 127,
            0, 0, 255, 0, 255, 255, 255, 255
        ];
        var texture = GrnModelBuilder.DecodeRawTexture(
            TextureRecord(2, 2, 0, rgba), "corners");

        Assert.NotNull(texture);
        Assert.Equal("corners", texture!.Name);
        Assert.Equal(2, texture.Width);
        Assert.Equal(2, texture.Height);
        Assert.True(texture.HasTransparency);
        Assert.True(texture.HasSoftAlpha);

        var decoded = LooseImageFile.Decode(texture.PngBytes, "corners.png", TestContext.Current.CancellationToken);
        Assert.Equal(2, decoded.Width);
        Assert.Equal(2, decoded.Height);
        Assert.Equal(rgba, decoded.Rgba);
    }

    [Fact]
    public void RawTextureRejectsBinkTruncationAndOverflowWithoutAllocatingFromTheHeader()
    {
        Assert.Null(GrnModelBuilder.DecodeRawTexture(
            TextureRecord(1, 1, 4, [(byte)'B', (byte)'I', (byte)'K', (byte)'i']),
            "bink"));
        Assert.Null(GrnModelBuilder.DecodeRawTexture(
            TextureRecord(2, 2, 0, new byte[15]), "truncated"));
        Assert.Null(GrnModelBuilder.DecodeRawTexture(
            TextureRecord(uint.MaxValue, uint.MaxValue, 0, []), "overflow"));
        Assert.Null(GrnModelBuilder.DecodeRawTexture(
            TextureRecord(0, 1, 0, []), "empty"));
    }

    [Fact]
    public void StringPoolRejectsAnImpossibleCountBeforeAllocatingIt()
    {
        var payload = new byte[9];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0), int.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 1);
        var body = new GrannySection
        {
            Tag = GrannyFile.BodySectionTag,
            Records =
            [
                new GrannyRecord
                {
                    Tag = 0xca5e0200,
                    Payload = payload,
                    DescendantCount = 0
                }
            ]
        };

        Assert.False(GrnModelBuilder.TryReadStrings(body, out var strings));
        Assert.Empty(strings);
    }

    [Fact]
    public void FullModelTablesJoinEachBindingToItsGeometryPaletteSurfaceAndMaterial()
    {
        var body = new GrannySection
        {
            Tag = GrannyFile.BodySectionTag,
            Records =
            [
                Record(0x0506, BonePayload(0)),
                Record(0x0506, BonePayload(0)),

                Record(0x0602, descendants: 9),
                Record(0x0601, descendants: 4),
                Record(0x0801, FloatPayload(10, 0, 0, 11, 0, 0, 10, 1, 0)),
                Record(0x0803, UvPayload((0, 0), (1, 0), (0, 1))),
                Record(0x0901, UIntPayload(0, 1, 2, 0, 1, 2)),
                Record(0x0702, new byte[12]),
                Record(0x0601, descendants: 3),
                Record(0x0801, FloatPayload(20, 0, 0, 21, 0, 0, 20, 1, 0)),
                Record(0x0901, UIntPayload(0, 1, 2, 0, 1, 2)),
                Record(0x0702, new byte[12]),

                Record(0x0d01, descendants: 4),
                Record(0x0d00, descendants: 1),
                Record(0x0d02, FloatPayload(1, 0, 0, 1)),
                Record(0x0d00, descendants: 1),
                Record(0x0d02, FloatPayload(0, 1, 0, 1)),

                // Binding slot zero deliberately references geometry two and bone one.
                Record(0x0c03, UIntPayload(2), 1),
                Record(0x0c0a, UIntPayload(1)),
                Record(0x0c03, UIntPayload(1), 1),
                Record(0x0c0a, UIntPayload(0)),

                // Reverse traversal order proves word0, not encounter order, selects the slot.
                Record(0x0e02, UIntPayload(1, 1), 1),
                Record(0x0e06, UIntPayload(1, 0, 0, 1, 2)),
                Record(0x0e02, UIntPayload(0, 2), 1),
                Record(0x0e06, UIntPayload(1, 0))
            ]
        };
        var file = new GrannyFile { Name = "tables.grn", Sections = [body] };

        var document = GrnModelBuilder.Build(file, "tables");

        Assert.NotNull(document);
        Assert.Equal(2, document!.Meshes.Count);
        Assert.Equal(2, document.TriangleCount);
        Assert.Equal([1, 0], document.Meshes.Select(mesh => mesh.Primitives.Single().MaterialIndex));
        Assert.Equal([20f, 10f], document.Meshes.Select(mesh => mesh.Primitives.Single().Vertices[0].Position.X));
        Assert.Equal([1f, 0f], document.Meshes.Select(mesh => mesh.Primitives.Single().VertexSkin![0].Joints.X));
        Assert.Equal(new Vector4(1, 0, 0, 1), document.Materials[0].BaseColor);
        Assert.Equal(new Vector4(0, 1, 0, 1), document.Materials[1].BaseColor);
        Assert.All(document.Meshes[0].Primitives.Single().Vertices,
            vertex => Assert.Equal(Vector2.Zero, vertex.TexCoord));
        Assert.Equal(
            [Vector2.Zero, Vector2.UnitX, Vector2.UnitY],
            document.Meshes[1].Primitives.Single().Vertices.Select(vertex => vertex.TexCoord));
    }

    /// <summary>Production bone decoding keeps inverse binds exactly affine for scales whose 4x4 inverse rounds M44.</summary>
    [Fact]
    public void BuiltScaledSkeletonRetainsAffineInverseBindsAndNativeAdmission()
    {
        var bone = BonePayload(0);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(4), 2);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(8), 3);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(12), 4);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(32), 0.1f);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(48), 0.1f);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(64), 0.7f);
        var file = BoneModel([bone]);

        var document = GrnModelBuilder.Build(file, "affine-bind");
        Assert.NotNull(document);
        var skin = Assert.Single(document.Skins);
        var inverse = Assert.Single(skin.InverseBindMatrices);
        Assert.Equal(0, inverse.M14);
        Assert.Equal(0, inverse.M24);
        Assert.Equal(0, inverse.M34);
        Assert.Equal(1, inverse.M44);
        var world = document.Nodes[skin.JointNodeIndices[0]].Transform * document.Nodes[0].Transform;
        foreach (var vertex in Assert.Single(Assert.Single(document.Meshes).Primitives).Vertices)
        {
            var restored = Vector3.Transform(Vector3.Transform(vertex.Position, inverse), world);
            Assert.InRange(Vector3.Distance(vertex.Position, restored), 0f, 1e-5f);
        }
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out _, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.All(document.Nodes, static node => Assert.Null(node.LegacyExportTransform));
        Assert.Null(skin.LegacyExportInverseBindMatrices);
    }

    [Fact]
    public void AnEmptySkinIsRigidlyAttachedToItsSingletonPaletteBone()
    {
        var payload = new byte[12];
        var skin = new GrannyRecord { Tag = 0xca5e0702, Payload = payload, DescendantCount = 0 };

        var bindings = GrnModelBuilder.ParseSkin(skin, 2, 5, SingletonPalette, TestContext.Current.CancellationToken);

        Assert.All(bindings, binding =>
        {
            Assert.Equal(new Vector4(3, 0, 0, 0), binding.Joints);
            Assert.Equal(new Vector4(1, 0, 0, 0), binding.Weights);
        });
    }

    private static GrnBoneCurves Curves(Vector3 position, Quaternion orientation)
    {
        return new GrnBoneCurves
        {
            PositionTimes = [0f],
            Positions = [position],
            OrientationTimes = [0f],
            Orientations = [orientation],
            ScaleTimes = [],
            Scales = []
        };
    }

    private static GrnBoneCurves PositionCurves(Vector3 position)
    {
        return new GrnBoneCurves
        {
            PositionTimes = [0f],
            Positions = [position],
            OrientationTimes = [],
            Orientations = [],
            ScaleTimes = [],
            Scales = []
        };
    }

    private static GrnBoneCurves OrientationCurves(Quaternion orientation)
    {
        return new GrnBoneCurves
        {
            PositionTimes = [],
            Positions = [],
            OrientationTimes = [0f],
            Orientations = [orientation],
            ScaleTimes = [],
            Scales = []
        };
    }

    private static GrannyRecord TextureRecord(uint width, uint height, uint format, byte[] pixels)
    {
        var payload = new byte[12 + pixels.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0), width);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), height);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), format);
        pixels.CopyTo(payload, 12);
        return new GrannyRecord { Tag = 0xca5e0303, Payload = payload, DescendantCount = 0 };
    }

    private static GrannyRecord Record(int code, byte[]? payload = null, int descendants = 0)
    {
        return new GrannyRecord
        {
            Tag = 0xca5e0000u | (uint)code,
            Payload = payload ?? Array.Empty<byte>(),
            DescendantCount = descendants
        };
    }

    private static byte[] UIntPayload(params uint[] values)
    {
        var payload = new byte[values.Length * 4];
        for (var index = 0; index < values.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(index * 4), values[index]);
        }

        return payload;
    }

    private static byte[] FloatPayload(params float[] values)
    {
        var payload = new byte[values.Length * 4];
        for (var index = 0; index < values.Length; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(index * 4), values[index]);
        }

        return payload;
    }

    private static byte[] UvPayload(params (float U, float V)[] values)
    {
        var payload = new byte[4 + values.Length * 12];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)values.Length);
        for (var index = 0; index < values.Length; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(4 + index * 12), values[index].U);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8 + index * 12), values[index].V);
        }

        return payload;
    }

    /// <summary>Creates a real-layout bone payload with identity rotation and scale/shear.</summary>
    /// <param name="parent">The source bone's parent index; self references denote roots.</param>
    /// <returns>The mutable 68-byte payload for focused source-record tests.</returns>
    internal static byte[] BonePayload(uint parent)
    {
        var payload = new byte[68];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, parent);
        BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(28), 1); // identity quaternion W
        BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(32), 1); // scale/shear diagonal
        BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(48), 1);
        BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(64), 1);
        return payload;
    }

    /// <summary>Reuses the affine-bind triangle fixture with caller-owned source bones and optional actual animation records.</summary>
    /// <param name="bones">The complete ordered 0506 payloads; the triangle binds to source bone zero.</param>
    /// <param name="animation">Optional already-encoded animation records to append to the model.</param>
    /// <returns>A semantic Granny source consumed by the production model builder.</returns>
    internal static GrannyFile BoneModel(byte[][] bones, GrannyFile? animation = null) => new()
    {
        Name = "affine-bind.grn",
        Sections = [new GrannySection
        {
            Tag = GrannyFile.BodySectionTag,
            Records =
            [
                .. bones.Select(static bone => Record(0x0506, bone)),
                Record(0x0602, descendants: 4),
                Record(0x0601, descendants: 3),
                Record(0x0801, FloatPayload(0, 0, 0, 1, 0, 0, 0, 1, 0)),
                Record(0x0901, UIntPayload(0, 1, 2, 0, 1, 2)),
                Record(0x0702, new byte[12]),
                Record(0x0d01, descendants: 2),
                Record(0x0d00, descendants: 1),
                Record(0x0d02, FloatPayload(1, 1, 1, 1)),
                Record(0x0c03, UIntPayload(1), 1),
                Record(0x0c0a, UIntPayload(0)),
                Record(0x0e02, UIntPayload(0, 1), 1),
                Record(0x0e06, UIntPayload(1, 0)),
                .. (animation?.Body?.Records ?? [])
            ]
        }]
    };
}
