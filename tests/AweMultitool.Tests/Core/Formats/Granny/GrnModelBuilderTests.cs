using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrnModelBuilderTests
{
    private static readonly int[] Reversed = [1, 0];
    private static readonly int[] Identity = [0, 1];
    private static readonly int[] MeshOnePalette = [3, 1];
    private static readonly int[] SingletonPalette = [3];
    private static readonly Vector3[] Basis = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];

    [Fact]
    public void TrackMatchingUsesTranslationForEquivalentQuaternions()
    {
        var rotation = Quaternion.Normalize(new Quaternion(0.2f, -0.3f, 0.1f, 0.9f));
        var rest = new[]
        {
            new ModelTrs(new Vector3(0, 0, 0), rotation, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), rotation, Vector3.One),
        };
        var tracks = new[]
        {
            Curves(new Vector3(5, 0, 0), rotation),
            // A scaled, sign-flipped quaternion is the same rotation as the first bone's bind.
            Curves(Vector3.Zero, new Quaternion(
                -rotation.X * 2, -rotation.Y * 2, -rotation.Z * 2, -rotation.W * 2)),
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks));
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
            new ModelTrs(new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One),
        };
        var tracks = new[]
        {
            Curves(new Vector3(4, 0, 0), Quaternion.Identity),
            Curves(new Vector3(10, 0, 0), Quaternion.Identity),
        };

        // Cheapest-first takes bone1->track0 (distance 1), stranding bone0 with track1 (distance 10).
        // The global solution is bone0->track0 (distance 4), bone1->track1 (distance 5).
        Assert.Equal(Identity, GrnModelBuilder.MatchTracksToBones(rest, tracks));
    }

    [Fact]
    public void TrackMatchingKeepsMalformedPositionsOutOfTheAssignmentArithmetic()
    {
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f);
        var rest = new[]
        {
            new ModelTrs(new Vector3(float.NaN, 0, 0), Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), rotation, Vector3.One),
        };
        var tracks = new[]
        {
            Curves(new Vector3(5, 0, 0), rotation),
            Curves(Vector3.Zero, Quaternion.Identity),
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks));
    }

    [Fact]
    public void TrackMatchingCanUseTranslationOnlyTracks()
    {
        var rest = new[]
        {
            new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One),
        };
        var tracks = new[]
        {
            PositionCurves(new Vector3(5, 0, 0)),
            PositionCurves(Vector3.Zero),
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks));
    }

    [Fact]
    public void TrackMatchingDoesNotPreferAMissingPositionFingerprint()
    {
        var rest = new[]
        {
            new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One),
            new ModelTrs(new Vector3(5, 0, 0), Quaternion.Identity, Vector3.One),
        };
        var tracks = new[]
        {
            OrientationCurves(Quaternion.Identity),
            Curves(Vector3.Zero, Quaternion.Identity),
        };

        Assert.Equal(Reversed, GrnModelBuilder.MatchTracksToBones(rest, tracks));
    }

    [Fact]
    public void SkinBindingsResolveThePaletteAndNormalizeTheStrongestFourInfluences()
    {
        var payload = new byte[12 + 4 + (5 * 8) + 4 + 8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0), 2);  // positions
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 4);  // maximum palette slot
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), 5);  // maximum influences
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
        var bindings = GrnModelBuilder.ParseSkin(skin, positionCount: 2, boneCount: 5, [2, 4, 1, 3, 0]);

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
    public void SkinPaletteIsSelectedByItsOneBasedMeshId()
    {
        var body = new GrannySection
        {
            Tag = GrannyFile.BodySectionTag,
            Records =
            [
                Record(0x0c03, 2, descendants: 1),
                Record(0x0c0a, 4),
                Record(0x0c03, 1, descendants: 2),
                Record(0x0c0a, 3),
                Record(0x0c0a, 1),
            ],
        };

        Assert.Equal(MeshOnePalette, GrnModelBuilder.ReadSkinBonePalette(body, meshId: 1, boneCount: 5));

        static GrannyRecord Record(int code, uint value, int descendants = 0)
        {
            var payload = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(payload, value);
            return new GrannyRecord
            {
                Tag = 0xca5e0000u | (uint)code,
                Payload = payload,
                DescendantCount = descendants,
            };
        }
    }

    [Fact]
    public void AnEmptySkinIsRigidlyAttachedToItsSingletonPaletteBone()
    {
        var payload = new byte[12];
        var skin = new GrannyRecord { Tag = 0xca5e0702, Payload = payload, DescendantCount = 0 };

        var bindings = GrnModelBuilder.ParseSkin(skin, positionCount: 2, boneCount: 5, SingletonPalette);

        Assert.All(bindings, binding =>
        {
            Assert.Equal(new Vector4(3, 0, 0, 0), binding.Joints);
            Assert.Equal(new Vector4(1, 0, 0, 0), binding.Weights);
        });
    }

    private static GrnBoneCurves Curves(Vector3 position, Quaternion orientation) => new()
    {
        PositionTimes = [0f],
        Positions = [position],
        OrientationTimes = [0f],
        Orientations = [orientation],
        ScaleTimes = [],
        Scales = [],
    };

    private static GrnBoneCurves PositionCurves(Vector3 position) => new()
    {
        PositionTimes = [0f],
        Positions = [position],
        OrientationTimes = [],
        Orientations = [],
        ScaleTimes = [],
        Scales = [],
    };

    private static GrnBoneCurves OrientationCurves(Quaternion orientation) => new()
    {
        PositionTimes = [],
        Positions = [],
        OrientationTimes = [0f],
        Orientations = [orientation],
        ScaleTimes = [],
        Scales = [],
    };
}
