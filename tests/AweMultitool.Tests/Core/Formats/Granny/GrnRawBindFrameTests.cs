// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original bind ownership independently of the established normalized preparation path.</summary>
public sealed class GrnRawBindFrameTests
{
    /// <summary>Parsed raw quaternions and signed shear survive preparation while legacy normalization stays unchanged.</summary>
    /// <param name="zeroRotation">Whether to exercise the existing identity fallback instead of a nonunit quaternion.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParserPreparationRetainsRawBitsWithoutChangingLegacyTransforms(bool zeroRotation)
    {
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        float[] lanes =
        [
            negativeZero, 2.5f, -1.125f,
            zeroRotation ? 0 : .125f, zeroRotation ? negativeZero : -.375f,
            negativeZero, zeroRotation ? 0 : 1.25f,
            -2, .25f, negativeZero, .5f, 3, -.125f, .75f, .375f, -4
        ];
        var bone = GrnModelBuilderTests.BonePayload(0);
        for (var index = 0; index < lanes.Length; index++)
            BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(4 + 4 * index), lanes[index]);
        var bytes = GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([bone]));
        var original = (byte[])bytes.Clone();
        var source = GrannyFile.Parse(bytes, "raw-bind.grn");
        var prepared = Assert.IsType<GrnPreparedModel>(GrnModelBuilder.PrepareModel(source, "raw bind",
            cancellationToken: TestContext.Current.CancellationToken));
        var frames = Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(prepared.Skeleton.RawBindFrames);
        var raw = Assert.Single(frames);
        Assert.Equal(0u, raw.ParentIndex);
        AssertRawLanes(lanes, raw);
        Assert.Equal(original, bytes);

        var expectedRotation = zeroRotation ? Quaternion.Identity : Quaternion.Normalize(raw.Orientation);
        var expectedRt = Matrix4x4.CreateFromQuaternion(expectedRotation) *
                         Matrix4x4.CreateTranslation(raw.Position);
        var rest = Assert.Single(prepared.Skeleton.Rest);
        Assert.Equal(expectedRotation, rest.Rotation);
        Assert.Equal(raw.Position, rest.Translation);
        Assert.Equal(Vector3.One, rest.Scale);
        Assert.Equal(expectedRt, prepared.Skeleton.Nodes[0].Transform);
        Assert.Equal(raw.ScaleShear, prepared.Skeleton.Nodes[1].Transform);
        Assert.Equal(Matrix4x4.Identity.M44, raw.ScaleShear.M44);

        // The prepared model and compatibility copy cannot depend on the borrowed parser buffer.
        bytes.AsSpan().Clear();
        var legacy = prepared.ToLegacyDocument(TestContext.Current.CancellationToken);
        AssertRawLanes(lanes, Assert.Single(frames));
        Assert.Equal(expectedRt, legacy.Nodes[0].Transform);
        Assert.Equal(raw.ScaleShear, legacy.Nodes[1].Transform);
        Assert.Equal(expectedRotation, legacy.Nodes[0].LocalTrs!.Value.Rotation);
        Assert.NotSame(prepared.Skeleton.Nodes[0], legacy.Nodes[0]);
    }

    /// <summary>The raw carrier preserves source parent words independently of existing root and forward-parent handling.</summary>
    [Fact]
    public void OriginalParentsRemainInBoneOrder()
    {
        var source = GrnModelBuilderTests.BoneModel(
        [
            GrnModelBuilderTests.BonePayload(1),
            GrnModelBuilderTests.BonePayload(1),
            GrnModelBuilderTests.BonePayload(uint.MaxValue)
        ]);
        var prepared = GrnModelBuilder.PrepareSkeleton(source.Body!.OfCode(0x0506).ToArray(), null,
            TestContext.Current.CancellationToken);
        var frames = Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(prepared.RawBindFrames);
        Assert.Equal(new uint[] { 1, 1, uint.MaxValue }, frames.Select(frame => frame.ParentIndex));
        Assert.Equal(1, prepared.RootBone);
        Assert.Contains(0, prepared.Nodes[4].ChildNodeIndices);
        Assert.DoesNotContain(1, prepared.Nodes[4].ChildNodeIndices);
    }

    /// <summary>Initializer inputs are copied, record copies share only immutable values, and legacy carriers remain optional.</summary>
    [Fact]
    public void PreparationCopiesOwnRawFrameSnapshot()
    {
        var source = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]);
        var prepared = GrnModelBuilder.PrepareSkeleton(source.Body!.OfCode(0x0506).ToArray(), null,
            TestContext.Current.CancellationToken);
        var original = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(prepared.RawBindFrames));
        GrnRawBindFrame[] callerOwned = [original];
        var replacement = prepared with { RawBindFrames = callerOwned };
        var copy = replacement with { };
        callerOwned[0] = original with { Position = new Vector3(99), ParentIndex = 42 };
        var retained = Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(copy.RawBindFrames);
        Assert.Equal(original, Assert.Single(retained));
        Assert.Same(replacement.RawBindFrames, retained);
        var readOnly = Assert.IsAssignableFrom<IList<GrnRawBindFrame>>(retained);
        Assert.True(readOnly.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => readOnly[0] = callerOwned[0]);
        Assert.Null((prepared with { RawBindFrames = null }).RawBindFrames);
        Assert.Equal(original, Assert.Single(retained));
    }

    /// <summary>Compares the 16 authored Float32 lanes including signed zero, without numeric equality masking lost bits.</summary>
    /// <param name="expected">Original position, quaternion, and row-major scale/shear lanes.</param>
    /// <param name="actual">The source-independent raw frame.</param>
    private static void AssertRawLanes(float[] expected, GrnRawBindFrame actual)
    {
        float[] lanes =
        [
            actual.Position.X, actual.Position.Y, actual.Position.Z,
            actual.Orientation.X, actual.Orientation.Y, actual.Orientation.Z, actual.Orientation.W,
            actual.ScaleShear.M11, actual.ScaleShear.M12, actual.ScaleShear.M13,
            actual.ScaleShear.M21, actual.ScaleShear.M22, actual.ScaleShear.M23,
            actual.ScaleShear.M31, actual.ScaleShear.M32, actual.ScaleShear.M33
        ];
        Assert.Equal(expected.Select(BitConverter.SingleToUInt32Bits), lanes.Select(BitConverter.SingleToUInt32Bits));
    }
}
